using System;
using System.Collections;
using System.Collections.Generic;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

namespace Il2CppAssets.Scripts.Simulation.Bloons
{
    public record struct ObjectId(uint Raw);
    public class Bloon : UnityEngine.Object
    {
        public ObjectId Id;
        public bool IsDestroyed => false;
        public int Health = 20000;
        public float DistanceTraveled;
        public BloonModel bloonModel = new();
        public Path path = new();
        public Il2CppSystem.Delegate OnArmourAdded;
    }
    public class BloonModel : UnityEngine.Object { public bool isBoss = true, isBossSegment; }
    public class Path : UnityEngine.Object { public float Length = 100; }
}

namespace Il2CppAssets.Scripts.Unity.Bridge
{
    public class UnityToSimulation : UnityEngine.Object
    {
        public readonly List<Bloon> Bosses = new();
        public UnityToSimulation Simulation => this;
        public bool IsDestroyed => false;
        public Bloon GetBloonFromId(ObjectId id) => Bosses.Find(b => b.Id == id);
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
        public Bloon TargetBloon;
        public ObjectId shownBossId;
        public bool showingNoBossUI => noBossObj.activeSelf;
        public Image hpBarImg = new();
        public GameObject noBossObj = new();
        public GameObject bossTimerObj, bossSmallTimerObj, bossPenaltyTimerObj, leastCashUsedObj, leastTiersUsedObj;
        public Behaviour bossLeaderboardScorePanel;
        public BossUI() => transform.parent = new RectTransform();
        public IEnumerator Initialise() { yield break; }
        public void FollowRoundBosses() { }
        public void FollowedBoss() { }
        public void OnDestroy() { }
        public void Update() => noBossObj.SetActive(true); // Native code can reset the placeholder on resume.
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
        public List<Bloon> GetBloons()
        {
            Scans++;
            return bridge.Bosses;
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
        public bool PreexistingGroup, HoldLoads;
        public readonly List<AsyncOperationHandle<GameObject>> Handles = new();
        public _InstantiateUiObject_d__189 InstantiateUiObject(InGameMenuDef menu, Action<GameObject> callback)
        {
            var obj = new GameObject();
            var ui = obj.AddComponent<BossUI>();
            ui.gameObject = obj;
            ui.hpBarImg.transform = ui.transform;
            if (PreexistingGroup) obj.AddComponent<CanvasGroup>().enabled = false;
            Spawned.Add(ui);
            // Handle on frame N, callback on N+1 with another wrapper for the same object.
            Callbacks.Enqueue(() => callback(new GameObject(obj)));
            var handle = new AsyncOperationHandle<GameObject> { Complete = !HoldLoads, Result = obj };
            Handles.Add(handle);
            return new _InstantiateUiObject_d__189 { _uiObjectHandle_5__7 = handle };
        }
        public class _InstantiateUiObject_d__189 : Il2CppSystem.Collections.IEnumerator
        {
            public AsyncOperationHandle<GameObject> _uiObjectHandle_5__7;
            public T Cast<T>() where T : class => this as T;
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
namespace Il2CppSystem.Collections { public interface IEnumerator { } }
