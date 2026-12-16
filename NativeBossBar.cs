using System;
using System.Collections.Generic;
using BTD_Mod_Helper.Extensions;
using HarmonyLib;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BossBarsPlus;

internal sealed class NativeBossBar : IDisposable
{
    private static readonly Dictionary<int, NativeBossBar> OwnedBars = new();
    private readonly InGame game;
    private readonly Bloon target;
    private readonly uint targetId;
    private readonly bool isAdditional;
    private BloonToSimulation targetInBridge;
    private Bloon resolvedTarget;
    private IntPtr resolvedBridge;
    private IntPtr resolvedSimulation;
    private int resolvedFrame = -1;
    private object creation;
    private object initialization;
    private readonly BossBarAttachmentRetry attachment = new();
    private float attachedAt;
    private CanvasGroup visibilityGroup;
    private BossUI anchor;
    private Vector3 offset;
    private bool visible;
    private bool disposed;

    public NativeBossBar(InGame game, Bloon target, bool isAdditional)
    {
        this.game = game;
        this.target = target;
        targetId = target.Id.Raw;
        this.isAdditional = isAdditional;
    }

    public BossUI Ui { get; private set; }

    public bool HasActiveTarget => ResolveTarget(out _) != null;

    public static bool IsOwned(BossUI ui) => OwnedBars.ContainsKey(ui.GetInstanceID());

    public void EnsureAttached()
    {
        if (disposed)
        {
            return;
        }

        var now = Time.unscaledTime;
        if (Ui)
        {
            if (Ui.hpBarImg || now - attachedAt < 15f)
            {
                return;
            }

            // Give native initialization time to populate the health image.
            // If it never does, retire this instance and retry like a failed load.
            DestroyUi();
            attachment.LoseUi(now);
        }

        if (!attachment.TryBegin(now, out var attempt))
        {
            return;
        }

        try
        {
            // An expired request may still be waiting on its prefab. Do not
            // accumulate creation coroutines across repeated timeouts.
            StopCreation();
            var token = game.InstantiateUiObject("BossUI", new Action<GameObject>(instance => Attach(attempt, instance)))
                .StartCoroutine();
            // The callback can finish synchronously before StartCoroutine returns.
            if (attachment.IsCurrent(attempt))
            {
                creation = token;
            }
        }
        catch (Exception ex)
        {
            if (attachment.IsCurrent(attempt))
            {
                attachment.Complete(attempt, success: false, Time.unscaledTime);
            }
            MelonLogger.Warning($"Boss Bars+ could not instantiate a boss bar: {ex.Message}");
        }
    }

    public void Place(BossUI primary, Vector3 rowOffset)
    {
        anchor = primary;
        offset = rowOffset;
        visible = true;
        EnsureAttached();
        if (!Ui || !Ui.hpBarImg || !primary || !primary.hpBarImg)
        {
            return;
        }

        var primaryTrack = primary.hpBarImg.rectTransform;
        var rowTrack = Ui.hpBarImg.rectTransform;
        var desiredCenter = primaryTrack.TransformPoint(primaryTrack.rect.center) + rowOffset;
        var currentCenter = rowTrack.TransformPoint(rowTrack.rect.center);
        Ui.transform.position += desiredCenter - currentCenter;
        HideMatchMetrics();
        SetVisible(true);
    }

    public void SetVisible(bool show)
    {
        visible = show;
        if (visibilityGroup)
        {
            var alpha = show ? 1f : 0f;
            var interactive = show && !isAdditional;
            if (visibilityGroup.blocksRaycasts != interactive)
            {
                visibilityGroup.blocksRaycasts = interactive;
                visibilityGroup.interactable = interactive;
            }
            if (visibilityGroup.alpha != alpha)
            {
                visibilityGroup.alpha = alpha;
            }
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        resolvedTarget = null;
        StopCreation();
        DestroyUi();
    }

    private void StopCreation()
    {
        if (creation != null)
        {
            var token = creation;
            creation = null;
            MelonCoroutines.Stop(token);
        }
    }

    private void Attach(int attempt, GameObject instance)
    {
        if (disposed || !attachment.IsCurrent(attempt))
        {
            DestroyInstance(instance);
            return;
        }

        creation = null;
        if (!instance || !HasActiveTarget || !instance.TryGetComponent(out BossUI ui) || !ui)
        {
            DestroyInstance(instance);
            attachment.Complete(attempt, success: false, Time.unscaledTime);
            return;
        }

        Ui = ui;
        attachedAt = Time.unscaledTime;
        try
        {
            instance.name = isAdditional ? "Boss Bars+ - Extra bar" : "Boss Bars+ - Main bar";
            visibilityGroup = instance.AddComponent<CanvasGroup>();
            visibilityGroup.blocksRaycasts = false;
            visibilityGroup.interactable = false;
            visibilityGroup.alpha = 0;

            OwnedBars.Add(ui.GetInstanceID(), this);
            ui.FollowRoundBosses();
            initialization = ui.Initialise().StartCoroutine();
            attachment.Complete(attempt, success: true, Time.unscaledTime);
            if (isAdditional && visible && anchor)
            {
                Place(anchor, offset);
            }
        }
        catch (Exception ex)
        {
            attachment.LoseUi(Time.unscaledTime);
            DestroyUi();
            MelonLogger.Warning($"Boss Bars+ could not initialize a boss bar: {ex.Message}");
        }
    }

    private static void DestroyInstance(GameObject instance)
    {
        if (instance)
        {
            instance.SetActive(false);
            Object.Destroy(instance);
        }
    }

    private void DestroyUi()
    {
        var ui = Ui;
        Unbind(ui);
        if (ui)
        {
            DestroyInstance(ui.gameObject);
        }
    }

    private Bloon ResolveTarget(out UnityToSimulation bridge)
    {
        bridge = null;
        if (disposed || !game || !BossBarsPlusMod.IsActiveBoss(target))
        {
            return null;
        }

        var id = target.Id;
        bridge = game.bridge;
        if (id.Raw != targetId || bridge == null || bridge.WasCollected)
        {
            return null;
        }

        var simulation = bridge.Simulation;
        if (simulation == null || simulation.IsDestroyed)
        {
            return null;
        }

        // The native lookup walks the bloon list. Share its result between the
        // getters for this frame, while checking the target's lifetime above.
        if (resolvedFrame != Time.frameCount || resolvedBridge != bridge.Pointer ||
            resolvedSimulation != simulation.Pointer)
        {
            var registered = bridge.GetBloonFromId(id);
            resolvedTarget = registered?.Pointer == target.Pointer ? registered : null;
            resolvedFrame = Time.frameCount;
            resolvedBridge = bridge.Pointer;
            resolvedSimulation = simulation.Pointer;
        }
        return resolvedTarget;
    }

    private void Unbind(BossUI ui)
    {
        Ui = null;
        visibilityGroup = null;
        targetInBridge = null;
        if (initialization != null)
        {
            MelonCoroutines.Stop(initialization);
            initialization = null;
        }

        if (ui is null || ui.WasCollected)
        {
            return;
        }

        BossHealAnimation.Untrack(ui);
        var owner = ui.Pointer;
        if (!target.WasCollected)
        {
            var callbacks = target.OnArmourAdded;
            var remaining = RemoveCallbacks(callbacks, owner);
            if (!ReferenceEquals(remaining, callbacks))
            {
                target.OnArmourAdded = remaining;
            }
        }
        UnsubscribePlacementCallbacks(owner);
    }

    private void UnsubscribePlacementCallbacks(IntPtr owner)
    {
        var players = game ? game.playerContexts : null;
        if (players == null)
        {
            return;
        }

        for (var index = 0; index < players.Count; index++)
        {
            var player = players[index];
            var input = player ? player.inputManager : null;
            var callbacks = input?.OnHideShowPlacementBlockingUI;
            var remaining = RemoveCallbacks(callbacks, owner);
            if (!ReferenceEquals(remaining, callbacks))
            {
                input.OnHideShowPlacementBlockingUI = remaining;
            }
        }
    }

    private static T RemoveCallbacks<T>(T callbacks, IntPtr owner) where T : Il2CppSystem.Delegate
    {
        if (callbacks == null)
        {
            return null;
        }

        Il2CppSystem.Delegate remaining = callbacks;
        foreach (var callback in callbacks.GetInvocationList())
        {
            if (callback.Target?.Pointer == owner)
            {
                remaining = Il2CppSystem.Delegate.Remove(remaining, callback);
            }
        }
        return remaining?.Pointer == callbacks.Pointer ? callbacks : remaining?.Cast<T>();
    }

    private void HideMatchMetrics()
    {
        // These indicators belong to the match or the primary boss, not to an extra health bar.
        Hide(Ui.bossTimerObj);
        Hide(Ui.bossSmallTimerObj);
        Hide(Ui.bossPenaltyTimerObj);
        Hide(Ui.leastCashUsedObj);
        Hide(Ui.leastTiersUsedObj);
        if (Ui.bossLeaderboardScorePanel)
        {
            Hide(Ui.bossLeaderboardScorePanel.gameObject);
        }
    }

    private static void Hide(GameObject node)
    {
        if (node && node.activeSelf)
        {
            node.SetActive(false);
        }
    }

    private static bool UseOriginalTarget(BossUI ui, ref Bloon result)
    {
        if (!OwnedBars.TryGetValue(ui.GetInstanceID(), out var bar))
        {
            return true;
        }
        result = bar.Ui == ui ? bar.ResolveTarget(out _) : null;
        return false;
    }

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.FollowedBoss))]
    private static class FollowedBossPatch
    {
        private static bool Prefix(BossUI __instance, ref Bloon __result) =>
            UseOriginalTarget(__instance, ref __result);
    }

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.TargetBloon), MethodType.Getter)]
    private static class TargetBossPatch
    {
        private static bool Prefix(BossUI __instance, ref Bloon __result) =>
            UseOriginalTarget(__instance, ref __result);
    }

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.TargetBloonTTS), MethodType.Getter)]
    private static class TargetInBridgePatch
    {
        private static bool Prefix(BossUI __instance, ref BloonToSimulation __result)
        {
            if (!OwnedBars.TryGetValue(__instance.GetInstanceID(), out var bar))
            {
                return true;
            }

            if (bar.Ui != __instance)
            {
                __result = null;
                return false;
            }

            var target = bar.ResolveTarget(out var bridge);
            if (target == null)
            {
                bar.targetInBridge = null;
                __result = null;
                return false;
            }

            var model = target.bloonModel;
            if (bar.targetInBridge?.Def?.Pointer != model.Pointer)
            {
                bar.targetInBridge = new BloonToSimulation(bridge, target.Id, Vector3.zero, model);
            }
            __result = bar.targetInBridge;
            return false;
        }
    }

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.OnDestroy))]
    private static class NativeBarDestroyedPatch
    {
        private static void Prefix(BossUI __instance)
        {
            if (OwnedBars.TryGetValue(__instance.GetInstanceID(), out var bar) && bar.Ui == __instance)
            {
                bar.Unbind(__instance);
                bar.attachment.LoseUi(Time.unscaledTime);
            }
        }

        private static void Postfix(BossUI __instance) => OwnedBars.Remove(__instance.GetInstanceID());
    }
}
