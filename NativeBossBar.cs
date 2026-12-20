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
using UnityEngine.UI;

namespace BossBarsPlus;

internal sealed partial class NativeBossBar : IDisposable
{
    private static readonly Dictionary<int, NativeBossBar> OwnedBars = new();
    private readonly InGame game;
    private readonly Bloon target;
    private readonly uint targetId;
    private readonly BossHealAnimation heals;
    private bool isAdditional;
    private RectTransform root;
    private (Vector3 Scale, Vector3 Position)? nativePose;
    private readonly BossBarTimerMask timers = new();
    private readonly HashSet<GameObject> hiddenScores = new();
    private BloonToSimulation targetInBridge;
    private Bloon resolvedTarget;
    private UnityToSimulation resolvedBridge;
    private bool resuming;
    private (int Frame, IntPtr Bridge, IntPtr Simulation) resolvedAt;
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
        heals = new BossHealAnimation(target.Pointer, targetId);
        this.isAdditional = isAdditional;
    }

    public BossUI Ui { get; private set; }
    public uint TargetId => targetId;
#if BOSS_BAR_DIAGNOSTICS
    public CanvasGroup VisibilityGroup => visibilityGroup;
    public float RequestedAlpha => requestedAlpha;
#endif

    public bool HasActiveTarget => ResolveTarget(out _) != null;
    public bool Targets(Bloon boss) => !target.WasCollected && target.Pointer == boss.Pointer;
    private Image ActiveTrack
    {
        get
        {
            var image = Ui ? Ui.hpBarImg : null;
            return image && image.isActiveAndEnabled ? image : null;
        }
    }
    public bool HasActiveTrack => ActiveTrack is not null;
    internal bool IsParked => parked;
    internal bool CanPark => readyFrame >= 0 && readyFrame != Time.frameCount;
    public bool IsReadyExtra => isAdditional && CanPark && HasActiveTrack && HasActiveTarget;

    public bool Prepare()
    {
        // A ready row is checked below. Avoid reading its HP image twice.
        if (!Ui || readyFrame < 0) EnsureAttached();
        var image = ActiveTrack;
        if (image is null)
        {
            // Restart the initialization timeout once when a ready track disappears.
            if (readyFrame >= 0)
            {
                readyFrame = -1;
                attachedAt = Time.unscaledTime;
            }
            SetOpacity(0);
            if (!parked || !TryResume(out image)) return false;
        }

        if (readyFrame < 0)
        {
            var rect = image.rectTransform.rect;
            if (rect.width <= 0 || rect.height <= 0)
            {
                return false;
            }
            root = Ui.GetComponent<RectTransform>();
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
        if (!isAdditional || !CanPark || !Ui.enabled) return;
        // Prepare the masks while warming the page, outside the opening click.
        timers.Hide(Ui);
        Ui.enabled = false;
        parked = true;
    }

    internal bool TryResume(out Image image)
    {
        if (!parked)
        {
            image = ActiveTrack;
            return image is not null;
        }
        image = null;
#if BOSS_BAR_DIAGNOSTICS
        var timing = BossBarTrace.Timing;
        var started = timing == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        try
        {
            parked = false;
            Ui.enabled = true;
            // LateUpdate runs after Unity dispatched this frame's Update.
            // Share the page's validated target only inside this synchronous call.
            resuming = true;
            try { Ui.Update(); }
            finally { resuming = false; }
            image = ActiveTrack;
            if (image is not null && BossRoster.IsActiveBoss(target) && target.Id.Raw == targetId) return true;
            readyFrame = -1;
            attachedAt = Time.unscaledTime;
            return false;
        }
        catch (Exception ex)
        {
            HandleInitializationFailure(ex);
            return false;
        }
#if BOSS_BAR_DIAGNOSTICS
        finally { timing?.RecordResume(started); }
#endif
    }

    public void Place(Vector3 desiredCenter, Vector3 scale, float opacity, float visibility,
        bool showTimer, bool showScores)
    {
        var image = ActiveTrack;
        if (image is null)
        {
            SetOpacity(0);
            return;
        }
        if (!root) root = Ui.GetComponent<RectTransform>();
        var currentScale = root.localScale;
        nativePose ??= (currentScale, root.anchoredPosition3D);
        var rowTrack = image.rectTransform;
        if (showTimer) timers.Clear();
        else timers.Hide(Ui);
        if (showScores) RestoreScores();
        else HideScores();
        if (currentScale != scale) root.localScale = scale;
        var currentCenter = rowTrack.TransformPoint(rowTrack.rect.center);
        if (desiredCenter != currentCenter)
            root.position += desiredCenter - currentCenter;
        SetOpacity(opacity * visibility, displaying: opacity > 0);
    }

    public bool TryPromote()
    {
        try
        {
            if (!IsReadyExtra || !TryResume(out _)) return false;
            if (nativePose is { } pose)
            {
                root.localScale = pose.Scale;
                root.anchoredPosition3D = pose.Position;
                nativePose = null;
            }
            timers.Clear();
            RestoreScores();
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

    private void RestoreScores()
    {
        foreach (var metric in hiddenScores)
        {
            if (metric) metric.SetActive(true);
        }
        hiddenScores.Clear();
    }

    public void SetOpacity(float alpha, bool displaying = false)
    {
        if (!Ui) return;
        HideCountdown(Ui);
        // Keep pending heals until the first visible frame after a crossing.
        if (!displaying || parked) heals.Untrack();
        else if (readyFrame != Time.frameCount)
        {
            // Extras have already passed the grid's bridge check this frame.
            var boss = isAdditional && resolvedAt.Frame == Time.frameCount ? resolvedTarget : ResolveTarget(out _);
            heals.Observe(Ui, boss, visible: alpha > 0);
        }
        var missing = !visibilityGroup;
        if (missing) visibilityGroup = BossBarVisibility.ForOwnedBar(Ui.gameObject);
        var previous = BossBarVisibility.Apply(visibilityGroup, alpha, isAdditional);
#if BOSS_BAR_DIAGNOSTICS
        if (!reportedDrift && (missing || !previous.Enabled || previous.Alpha != requestedAlpha))
        {
            reportedDrift = true;
            BossBarTrace.Event(FormattableString.Invariant($"visibility-changed target={targetId} ui={Ui.GetInstanceID()} expected={requestedAlpha:F2} actual={previous.Alpha:F2} enabled={previous.Enabled} missing={missing} restoring={alpha:F2}"), important: true);
        }
        requestedAlpha = alpha;
#endif
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        resolvedTarget = null;
        StopCreation();
        DestroyUi();
    }

    private Bloon ResolveTarget(out UnityToSimulation bridge)
    {
        bridge = null;
        if (resuming && !disposed && resolvedAt.Frame == Time.frameCount &&
            resolvedBridge != null && !resolvedBridge.WasCollected)
        {
            // The bridge lookup is reusable, but Update can change the model.
            if (!BossRoster.IsActiveBoss(resolvedTarget) || resolvedTarget.Id.Raw != targetId) return null;
            bridge = resolvedBridge;
            return resolvedTarget;
        }
        if (disposed || !game || !BossRoster.IsActiveBoss(target)) return null;

        var id = target.Id;
        bridge = game.bridge;
        if (id.Raw != targetId || bridge == null || bridge.WasCollected) return null;
        var simulation = bridge.Simulation;
        if (simulation == null || simulation.IsDestroyed) return null;

        // Native getters share one lookup in the same frame and simulation.
        var context = (Time.frameCount, bridge.Pointer, simulation.Pointer);
        if (resolvedAt != context)
        {
            if (resolvedAt.Bridge != bridge.Pointer || resolvedAt.Simulation != simulation.Pointer)
                targetInBridge = null;
            var registered = bridge.GetBloonFromId(id);
            resolvedTarget = registered?.Pointer == target.Pointer ? registered : null;
            resolvedBridge = bridge;
            resolvedAt = context;
        }
        return resolvedTarget;
    }

    private void Unbind(BossUI ui)
    {
        Ui = null;
        root = null;
        resolvedBridge = null;
        resolvedTarget = null;
        resolvedAt = default;
        parked = false;
        nativePose = null;
        timers.Clear();
        hiddenScores.Clear();
        visibilityGroup = null;
        targetInBridge = null;
        if (initialization != null)
        {
            MelonCoroutines.Stop(initialization);
            initialization = null;
        }

        heals.Untrack();
        if (ui is null || ui.WasCollected) return;
#if BOSS_BAR_DIAGNOSTICS
        if (ui) BossBarTrace.Event($"unbind target={targetId} ui={ui.GetInstanceID()} disposed={disposed}");
#endif
        var owner = ui.Pointer;
        if (!target.WasCollected)
        {
            var callbacks = target.OnArmourAdded;
            var remaining = RemoveCallbacks(callbacks, owner);
            if (!ReferenceEquals(remaining, callbacks)) target.OnArmourAdded = remaining;
        }
        UnsubscribePlacementCallbacks(owner);
    }

    private void UnsubscribePlacementCallbacks(IntPtr owner)
    {
        var players = game ? game.playerContexts : null;
        if (players == null) return;

        for (var index = 0; index < players.Count; index++)
        {
            var player = players[index];
            var input = player ? player.inputManager : null;
            var callbacks = input?.OnHideShowPlacementBlockingUI;
            var remaining = RemoveCallbacks(callbacks, owner);
            if (!ReferenceEquals(remaining, callbacks)) input.OnHideShowPlacementBlockingUI = remaining;
        }
    }

    private static T RemoveCallbacks<T>(T callbacks, IntPtr owner) where T : Il2CppSystem.Delegate
    {
        if (callbacks == null) return null;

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

    private void HideScores()
    {
        Hide(Ui.leastCashUsedObj);
        Hide(Ui.leastTiersUsedObj);
        var panel = Ui.bossLeaderboardScorePanel;
        if (panel) Hide(panel.gameObject);
    }

    private void Hide(GameObject node)
    {
        if (node && node.activeSelf)
        {
            hiddenScores.Add(node);
            node.SetActive(false);
        }
    }

    internal static bool UseOriginalTarget(BossUI ui, ref Bloon result)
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

    private BloonToSimulation ResolveBridgeTarget()
    {
        var boss = ResolveTarget(out var bridge);
        if (boss == null)
        {
            targetInBridge = null;
            return null;
        }

        var model = boss.bloonModel;
        if (targetInBridge?.Def?.Pointer != model.Pointer)
            targetInBridge = new BloonToSimulation(bridge, boss.Id, Vector3.zero, model);
        return targetInBridge;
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

            __result = bar.Ui == __instance ? bar.ResolveBridgeTarget() : null;
            return false;
        }
    }

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.OnDestroy))]
    internal static class NativeBarDestroyedPatch
    {
        internal static void Prefix(BossUI __instance)
        {
            BossBarsPlusMod.ForgetCandidate(__instance);
            if (OwnedBars.TryGetValue(__instance.GetInstanceID(), out var bar) && bar.Ui == __instance)
            {
                bar.Unbind(__instance);
                bar.attachment.LoseUi(Time.unscaledTime);
            }
        }

        internal static void Postfix(BossUI __instance) => OwnedBars.Remove(__instance.GetInstanceID());
    }
}
