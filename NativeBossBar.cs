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

namespace BossBarsPlus;

internal sealed partial class NativeBossBar : IDisposable
{
    private static readonly Dictionary<int, NativeBossBar> OwnedBars = new();
    private readonly InGame game;
    private readonly Bloon target;
    private readonly uint targetId;
    private bool isAdditional;
    private (Vector3 Scale, Vector3 Position)? nativePose;
    private readonly HashSet<GameObject> hiddenMetrics = new();
    private BloonToSimulation targetInBridge;
    private Bloon resolvedTarget;
    private IntPtr resolvedBridge;
    private IntPtr resolvedSimulation;
    private int resolvedFrame = -1;
    private CanvasGroup visibilityGroup;
#if BOSS_BAR_DIAGNOSTICS
    private float requestedAlpha;
    private bool reportedDrift;
#endif
    private bool disposed;
    private bool parked;

    public NativeBossBar(InGame game, Bloon target, bool isAdditional)
    {
        this.game = game;
        this.target = target;
        targetId = target.Id.Raw;
        this.isAdditional = isAdditional;
    }

    public BossUI Ui { get; private set; }
    public uint TargetId => targetId;
#if BOSS_BAR_DIAGNOSTICS
    public CanvasGroup VisibilityGroup => visibilityGroup;
    public float RequestedAlpha => requestedAlpha;
#endif

    public bool HasActiveTarget => ResolveTarget(out _) != null;
    public bool HasActiveTrack => Ui && Ui.hpBarImg && Ui.hpBarImg.isActiveAndEnabled;
    public bool CanPromote => isAdditional && HasActiveTrack &&
        readyFrame >= 0 && readyFrame != Time.frameCount && HasActiveTarget;

    public bool Prepare()
    {
        EnsureAttached();
        if (!HasActiveTrack)
        {
            // Restart the initialization timeout once when a ready track disappears.
            if (readyFrame >= 0)
            {
                readyFrame = -1;
                attachedAt = Time.unscaledTime;
            }
            SetOpacity(0);
            if (!parked || !TryResume()) return false;
        }

        if (readyFrame < 0)
        {
            var rect = Ui.hpBarImg.rectTransform.rect;
            if (rect.width <= 0 || rect.height <= 0)
            {
                return false;
            }
            readyFrame = Time.frameCount;
#if BOSS_BAR_DIAGNOSTICS
            BossBarTrace.Event($"track-ready target={targetId} ui={Ui.GetInstanceID()}");
#endif
        }
        return readyFrame != Time.frameCount;
    }

    // Keep the prepared hierarchy for instant toggles. Disable only our
    // BossUI behaviour, so its native Update and target lookups stop while hidden.
    public void Park()
    {
        if (!Ui) return;
        if (parked && visibilityGroup && visibilityGroup.enabled && visibilityGroup.alpha == 0 &&
            !visibilityGroup.blocksRaycasts && !visibilityGroup.interactable && !Ui.enabled) return;
        SetOpacity(0);
        if (!isAdditional || readyFrame < 0 || readyFrame == Time.frameCount || !Ui.enabled) return;
        BossHealAnimation.Untrack(Ui);
        Ui.enabled = false;
        parked = true;
    }

    private bool TryResume()
    {
        if (!parked) return Ui;
        try
        {
            parked = false;
            Ui.enabled = true;
            // LateUpdate runs after Unity dispatched this frame's Update.
            Ui.Update();
            if (HasActiveTrack) return true;
            readyFrame = -1;
            attachedAt = Time.unscaledTime;
            return false;
        }
        catch (Exception ex)
        {
            HandleInitializationFailure(ex);
            return false;
        }
    }

    public void Place(Vector3 desiredCenter, Vector3 scale, float opacity,
#if BOSS_BAR_DIAGNOSTICS
        BossBarToggleTiming timing,
#endif
        bool showMetrics)
    {
#if BOSS_BAR_DIAGNOSTICS
        var measure = parked && timing != null;
        var start = measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#endif
        var resumed = TryResume();
#if BOSS_BAR_DIAGNOSTICS
        if (measure) timing.RecordResume(start);
#endif
        if (!resumed || !HasActiveTrack)
        {
            SetOpacity(0);
            return;
        }
        if (nativePose == null)
        {
            var root = Ui.GetComponent<RectTransform>();
            nativePose = (root.localScale, root.anchoredPosition3D);
        }
        var rowTrack = Ui.hpBarImg.rectTransform;
        var rootTransform = Ui.transform;
        if (showMetrics) RestoreMetrics();
        else HideMatchMetrics();
        if (rootTransform.localScale != scale)
        {
            rootTransform.localScale = scale;
        }
        var currentCenter = rowTrack.TransformPoint(rowTrack.rect.center);
        if (desiredCenter != currentCenter)
            rootTransform.position += desiredCenter - currentCenter;
        SetOpacity(opacity);
    }

    public bool TryPromote()
    {
        try
        {
            if (!CanPromote || !TryResume()) return false;
            if (nativePose is { } pose)
            {
                var root = Ui.GetComponent<RectTransform>();
                root.localScale = pose.Scale;
                root.anchoredPosition3D = pose.Position;
                nativePose = null;
            }
            RestoreMetrics();
            Ui.gameObject.name = "Boss Bars+ - Main bar";
            isAdditional = false;
            return true;
        }
        catch (Exception ex)
        {
            HandleInitializationFailure(ex);
            return false;
        }
    }

    private void RestoreMetrics()
    {
        foreach (var metric in hiddenMetrics)
        {
            if (metric) metric.SetActive(true);
        }
        hiddenMetrics.Clear();
    }

    public void SetOpacity(float alpha)
    {
        if (!Ui) return;
        HideCountdown(Ui);
#if BOSS_BAR_DIAGNOSTICS
        if (!reportedDrift && (!visibilityGroup || !visibilityGroup.enabled || visibilityGroup.alpha != requestedAlpha))
        {
            reportedDrift = true;
            BossBarTrace.Event(FormattableString.Invariant($"visibility-changed target={targetId} ui={Ui.GetInstanceID()} expected={requestedAlpha:F2} actual={BossBarTrace.Group(visibilityGroup)} restoring={alpha:F2}"), important: true);
        }
#endif
        if (!visibilityGroup) visibilityGroup = BossBarVisibility.ForOwnedBar(Ui.gameObject);
        visibilityGroup = BossBarVisibility.Maintain(Ui.gameObject, visibilityGroup, alpha, isAdditional);
#if BOSS_BAR_DIAGNOSTICS
        requestedAlpha = alpha;
#endif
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
        parked = false;
        nativePose = null;
        hiddenMetrics.Clear();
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
#if BOSS_BAR_DIAGNOSTICS
        if (ui) BossBarTrace.Event($"unbind target={targetId} ui={ui.GetInstanceID()} disposed={disposed}");
#endif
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

    private void Hide(GameObject node)
    {
        if (node && node.activeSelf)
        {
            hiddenMetrics.Add(node);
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
