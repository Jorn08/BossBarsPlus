using System;
using System.Collections;
using System.Collections.Generic;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

namespace Il2CppAssets.Scripts.Models
{
    public class Model : UnityEngine.Object { }
}

namespace Il2CppAssets.Scripts
{
    public record struct ObjectId(uint Raw);
}

namespace Il2CppAssets.Scripts.Simulation.Bloons
{
    public class Bloon : UnityEngine.Object
    {
        public ObjectId Id;
        public bool IsDestroyed => false;
        public int Health = 20000;
        public void SetHealth(int value)
        {
            BossBarsPlus.BossHealAnimation.RecordHealPatch.Prefix(this, out var before);
            Health = value;
            BossBarsPlus.BossHealAnimation.RecordHealPatch.Postfix(this, before);
        }
        public float DistanceTraveled;
        public BloonModel bloonModel = new();
        public Path path = new();
        public Il2CppSystem.Delegate OnArmourAdded;
    }
    public class BloonModel : Il2CppAssets.Scripts.Models.Model { public bool isBoss = true, isBossSegment; }
    public class Path : UnityEngine.Object { public float Length = 100; }
}

namespace Il2CppAssets.Scripts.Unity.Bridge
{
    public class UnityToSimulation : UnityEngine.Object
    {
        public readonly List<Bloon> Bosses = new();
        public int SimulationReads;
        public UnityToSimulation Simulation { get { SimulationReads++; return this; } }
        public bool IsDestroyed => false;
        public int Lookups;
        public Bloon GetBloonFromId(ObjectId id)
        {
            Lookups++;
            return Bosses.Find(b => b.Id == id);
        }
    }
    public class BloonToSimulation
    {
        public BloonModel Def;
        public BloonToSimulation(UnityToSimulation bridge, ObjectId id, Vector3 position, BloonModel model) => Def = model;
    }
}

namespace Il2CppAssets.Scripts.Unity.UI_New.InGame.Races
{
    public class BossUI : Behaviour
    {
        public static BossUI Original;
        private Bloon target;
        public int TargetReads;
        public Bloon TargetBloon
        {
            get { TargetReads++; return target; }
            set => target = value;
        }
        public ObjectId shownBossId;
        public bool showingBossUI = true;
        public Behaviour healthGainAnimator = new();
        public int HealAmount;
        public void OnTargetHealed(int amount) => HealAmount += amount;
        public bool showingNoBossUI => noBossObj.activeSelf;
        private Image health = new();
        public int ImageReads;
        public Image hpBarImg
        {
            get { ImageReads++; return health; }
            set => health = value;
        }
        public GameObject noBossObj = new();
        public GameObject bossTimerObj, bossSmallTimerObj, bossPenaltyTimerObj, leastCashUsedObj, leastTiersUsedObj;
        public Behaviour bossLeaderboardScorePanel;
        public BossUI() => transform.parent = new RectTransform();
        public BossUI(BossUI source) : base(source) => TargetBloon = source.TargetBloon;
        public IEnumerator Initialise() { yield break; }
        public void FollowRoundBosses() { }
        public void FollowedBoss() { }
        public void Awake() { }
        public void OnDestroy() { }
        public Action DuringUpdate;
        public void Update()
        {
            noBossObj.SetActive(true); // Native code can reset the placeholder on resume.
            DuringUpdate?.Invoke();
        }
        public BloonToSimulation TargetBloonTTS => null;
    }
}

namespace Il2CppAssets.Scripts.Unity.UI_New.InGame
{
    public class InGame : Behaviour
    {
        public static InGame instance;
        public static UnityToSimulation Bridge => instance.bridge;
        public readonly UnityToSimulation bridge = new();
        public bool quitting, MatchLost, IsFreePlay, WaitingForVictoryScreen;
        public int Scans;
        public List<Bloon> FactoryBosses;
        public List<Bloon> GetBloons()
        {
            Scans++;
            return FactoryBosses ?? bridge.Bosses;
        }
        public void StartFreePlay() { }
        public List<Player> playerContexts = new();
        public class Player : Behaviour
        {
            public Player inputManager;
            public Il2CppSystem.Delegate OnHideShowPlacementBlockingUI;
        }
        public class InGameMenuDef { public string id = "BossUI"; }
        public List<InGameMenuDef> inGameMenuDefs = new() { new() };
        public readonly List<BossUI> Spawned = new();
        public readonly Queue<Action> Callbacks = new();
        public bool PreexistingGroup, HoldLoads, CallbackOnly, StallInvalid;
        public readonly List<Il2CppSystem.Collections.IEnumerator> Routines = new();
        public readonly List<AsyncOperationHandle<GameObject>> Handles = new();
        public Il2CppSystem.Collections.IEnumerator InstantiateUiObject(InGameMenuDef menu, Action<GameObject> callback)
        {
            // A C# iterator does not execute its body until the first MoveNext.
            var routine = CallbackOnly ? new Il2CppSystem.Collections.IEnumerator() : new MenuRoutine { Menu = menu };
            Routines.Add(routine);
            routine.Start = () => Spawn(routine, callback);
            return routine;
        }

        private void Spawn(Il2CppSystem.Collections.IEnumerator routine, Action<GameObject> callback)
        {
            if (StallInvalid)
            {
                ((MenuRoutine)routine).Operation = new() { Valid = false, Complete = false };
                return;
            }
            var obj = new GameObject();
            var ui = obj.AddComponent<BossUI>();
            ui.TargetBloon = bridge.Bosses[0];
            ui.hpBarImg.transform = ui.transform;
            if (PreexistingGroup) obj.AddComponent<CanvasGroup>().enabled = false;
            Spawned.Add(ui);
            BossBarsPlus.BossBarsPlusMod.RegisterCandidate(ui);
            // Handle on frame N, callback on N+1 with another wrapper for the same object.
            var handle = new AsyncOperationHandle<GameObject> { Complete = !HoldLoads, Result = obj };
            Handles.Add(handle);
            if (routine is MenuRoutine known) known.Operation = handle;
            // Also simulate a late callback racing cancellation for known loaders.
            Callbacks.Enqueue(() => callback(new GameObject(obj)));
        }
        public class MenuRoutine : Il2CppSystem.Collections.IEnumerator
        {
            public InGameMenuDef Menu { get; set; }
            public AsyncOperationHandle<GameObject> Operation { get; set; }
        }
    }
}

namespace Il2CppAssets.Scripts.Unity.Menu
{
    public class MenuManager : Behaviour
    {
        public static MenuManager instance => null;
        public (int, Behaviour) currMenu;
    }
}
namespace Il2CppAssets.Scripts.Unity.UI_New.GameOver { public class SummaryScreen : Behaviour { } }

namespace Il2CppSystem
{
    public class Delegate : UnityEngine.Object
    {
        public UnityEngine.Object Target;
        public Delegate[] GetInvocationList() => Array.Empty<Delegate>();
        public static Delegate Remove(Delegate source, Delegate _) => source;
        public T Cast<T>() where T : class => this as T;
    }
}
namespace Il2CppSystem.Collections
{
    public class IEnumerator : UnityEngine.Object
    {
        public Action Start;
        public bool Stopped;
        public bool ThrowOnCurrent;
        private UnityEngine.Object current;
        public UnityEngine.Object Current
        {
            get => ThrowOnCurrent ? throw new InvalidOperationException() : current;
            set => current = value;
        }
    }
}
