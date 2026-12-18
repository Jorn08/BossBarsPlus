using System;
using System.Collections.Generic;
using System.Linq;
using BossBarsPlus;
using BTD_Mod_Helper;
using BTD_Mod_Helper.Extensions;
using HarmonyLib;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Unity.Menu;
using Il2CppAssets.Scripts.Unity.UI_New.GameOver;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static BossBarsPlus.BossRoster;

[assembly: MelonInfo(typeof(BossBarsPlusMod), ModHelperData.Name, ModHelperData.Version, ModHelperData.RepoOwner)]
[assembly: MelonGame("Ninja Kiwi", "BloonsTD6")]

namespace BossBarsPlus;

public sealed partial class BossBarsPlusMod : BloonsTD6Mod
{
    private const float RefreshSeconds = 0.2f;
    private readonly BossRoster roster = new();
    private BossSortMode sortMode;
    private readonly BossBarPage grid = new();
    private readonly BossBarTransform mainTransform = new();
    private InGame currentGame;
    private NativeBossBar fallbackBar;
    private BossUI mainBar;
    private CanvasGroup mainOpacity;
    private static InGame pendingVictoryGame;
    private BossBarControls controls;
    private float nextRefresh;
    private bool scanDeferred;
    private bool expanded;
    private bool togglePending;
    private readonly BossBarMotion motion = new();
    private readonly List<uint> motionIds = new();
    private bool scrolling;
    private int firstRow;
    private int lastPageStart;
    private uint? listedPrimaryId;

    // Mod Helper reports both creation and model changes here. Only signal the
    // HUD thread, coalescing a wave of boss spawns into one roster refresh.
    public override void OnBloonModelUpdated(Bloon bloon, Il2CppAssets.Scripts.Models.Model model)
    {
        if (bloon?.bloonModel is { isBoss: true, isBossSegment: false })
            roster.Notify(bloon.Id);
    }

    public override void OnMatchStart() => roster.Notify();
    public override void OnRestart() => OnMatchEnd();

    public override void OnLateUpdate()
    {
        var toggled = togglePending;
        togglePending = false;
        TraceFrame(toggled);
        NativeBossBar.ObserveLoads();
        var game = InGame.instance;
        if (game != currentGame)
        {
            ResetMatch(enteringGame: !currentGame && game);
            currentGame = game;
        }

        if (!game || !game.isActiveAndEnabled || InGame.Bridge?.Simulation == null ||
            game.quitting || game.MatchLost || game == pendingVictoryGame ||
            (!game.IsFreePlay && game.WaitingForVictoryScreen) ||
            IsMatchSummaryVisible())
        {
            TraceHidden("match inactive or summary visible");
            HideControls();
            RestoreMainOpacity();
            return;
        }

        TraceBeforeLayout();
        var now = Time.unscaledTime;
        // A primary death must be resolved before HideControls can discard the
        // surviving bars. Do not wait for the next periodic scan.
        var target = mainBar ? mainBar.TargetBloon : null;
        var samePrimary = IsActiveBoss(target) && listedPrimaryId == target.Id.Raw;
        var lostLeader = !expanded && grid.Displayed.Count > 0 && !grid.Displayed[0].CanPromote;
        // A pending replacement does not invalidate the sorted roster. Check
        // live targets in grid.Prepare and defer only a routine refresh, once.
        var urgent = (listedPrimaryId.HasValue && !samePrimary) || lostLeader ||
            (!mainBar && fallbackBar?.Ui) || sortMode != (BossSortMode)BossBarSorting;
        var due = now >= nextRefresh;
        scanDeferred = due && !urgent && toggled && !scanDeferred && roster.Active.Count > 1 && samePrimary;
        var refresh = urgent || (due && !scanDeferred);
        TraceScan(urgent, due);
        if (refresh)
        {
            nextRefresh = now + RefreshSeconds;
            RefreshBosses(game);
            target = mainBar ? mainBar.TargetBloon : null;
            if (!IsActiveBoss(target)) listedPrimaryId = null;
        }

        var opacity = BossBarLayout.Opacity(BossBarOpacity);
        if (roster.Active.Count == 0 || !mainBar || !mainBar.hpBarImg || controls is not { IsAlive: true })
        {
            if (mainBar && fallbackBar == null) ApplyMainOpacity(opacity);
            TraceHidden(roster.Active.Count == 0 ? "no bosses" : !mainBar ? "no primary UI" :
                !mainBar.hpBarImg ? "no HP image" : "no controls");
            HideControls();
            return;
        }

        if (!IsActiveBoss(target) || !mainBar.hpBarImg.isActiveAndEnabled)
        {
            TraceHidden(!mainBar.hpBarImg.isActiveAndEnabled ? "primary HP inactive" : "primary target inactive");
            HideControls();
            return;
        }

        TraceAfterPrimary();
        UpdateGrid(game, target, refresh, opacity, toggled);
    }

    public override void OnVictory()
    {
        pendingVictoryGame = InGame.instance;
        TraceHidden("victory");
        HideControls();
        RestoreMainOpacity();
    }

    public override void OnMatchEnd()
    {
        pendingVictoryGame = null;
        ResetMatch();
    }

    public override void OnDeinitializeMelon() => OnMatchEnd();

    private void RefreshBosses(InGame game)
    {
        if (sortMode != (BossSortMode)BossBarSorting)
        {
            sortMode = BossBarSorting;
            grid.ResetWait();
            firstRow = 0;
            TraceEvent($"sort mode={sortMode}");
        }
        var (standardBar, nativeTarget) = FindOriginalBossBar();
        TraceAfterFindUi();
        var scanned = roster.Refresh(game, nativeTarget, sortMode, Time.unscaledTime, nextRefresh);
        TraceAfterScan(scanned);
        if (roster.Active.Count == 0)
        {
            if (controls != null || fallbackBar != null || mainBar || mainOpacity) ResetHud();
            return;
        }

        if (standardBar)
        {
            fallbackBar?.Dispose();
            fallbackBar = null;
            mainBar = standardBar;
        }
        else
        {
            if (fallbackBar == null || !fallbackBar.HasActiveTarget)
            {
                var candidates = roster.Active.Select(static entry => entry.Rank.Id);
                var successor = grid.Promote(candidates);
                TracePromotion(successor);
                fallbackBar?.Dispose();
                fallbackBar = successor;
                if (fallbackBar == null)
                {
                    // The factory can still list a boss after the bridge loses it.
                    foreach (var (boss, _) in roster.Active)
                    {
                        if (game.bridge.GetBloonFromId(boss.Id)?.Pointer == boss.Pointer)
                        {
                            fallbackBar = new NativeBossBar(game, boss, isAdditional: false);
                            break;
                        }
                        roster.MissingTarget(boss, Time.unscaledTime);
                    }
                }
            }
            fallbackBar?.EnsureAttached();
            mainBar = fallbackBar?.Ui;
        }

        if (mainOpacity && (!mainBar || mainOpacity.gameObject != mainBar.gameObject))
            RestoreMainOpacity();
        if (!mainBar || !mainBar.hpBarImg) return;

        var canvas = FindInteractiveCanvas(mainBar);
        if (canvas && controls is { IsAlive: true } && controls.Canvas == canvas) return;
        controls?.Dispose();
        controls = canvas ? new BossBarControls(canvas, ToggleColumn, ScrollColumn,
            canvas.transform.IsChildOf(mainBar.transform)) : null;
        TraceEvent(canvas ? $"controls created canvas={canvas.GetInstanceID()} main={mainBar.GetInstanceID()}"
            : "controls lost interactive canvas");
    }

    private void UpdateGrid(InGame game, Bloon target, bool refresh, float opacity, bool toggled)
    {
        var size = Math.Clamp((int)BossBarSize, MinSize, MaxSize) / 100f;
        var primaryId = target.Id.Raw;
        if (listedPrimaryId != primaryId && fallbackBar == null) grid.SwitchToNative(primaryId);
        listedPrimaryId = primaryId;

        var correction = mainTransform.Measure(mainBar, size);
        var layout = controls.Measure(mainBar, size, mainTransform.Measured ? roster.Active.Count : 1, correction);
        var extras = roster.Active.Count - 1;
        var page = BossBarLayout.Page(extras, layout.Rows, layout.Columns);
        lastPageStart = page.LastStart;
        firstRow = Math.Clamp(firstRow, 0, lastPageStart);
        var first = firstRow * page.Stride;
        TraceAfterMeasure();
        // Once the hidden page is ready, only revisit it on refresh or a toggle.
        if (!NativeBossBar.UnsupportedLoader && (expanded || refresh || !grid.Ready || toggled))
        {
            grid.Prepare(game, roster, primaryId, first, page.Capacity + 1, expanded);
        }
        controls.SetVisible(!NativeBossBar.UnsupportedLoader);
        if (NativeBossBar.UnsupportedLoader)
        {
            grid.Clear();
            mainTransform.Position(Vector3.zero);
            if (fallbackBar == null) ApplyMainOpacity(opacity);
            else fallbackBar.SetOpacity(opacity, displaying: opacity > 0);
            return;
        }

        TraceAfterPage();
        // Commit the primary, button and every prepared row in the same LateUpdate.
        var now = Time.unscaledTime;
        if (scrolling)
        {
            motion.Reset();
            scrolling = grid.Waiting;
        }
        var anchorVisible = grid.BuildOrder(motionIds, primaryId);
        var show = motionIds.Count > 1;
        var changed = motion.Update(motionIds, show ? layout.Columns : 1, now);
        TraceOrder(changed, toggled, primaryId, first);
        var primary = anchorVisible ? motion.Position(primaryId, now) : default;
        controls.Position(expanded, layout.Columns, motion.ButtonOffset(now));
        controls.SetScrollRange(BossBarLayout.ScrollRange(expanded, page.Capacity, lastPageStart),
            firstRow, page.Capacity, extras);
        mainTransform.Position(layout.Across * primary.X + layout.Down * primary.Row);
        var anchorOpacity = anchorVisible ? opacity * motion.Visibility(primaryId, now) : 0;
        if (fallbackBar != null) fallbackBar.SetOpacity(anchorOpacity, displaying: anchorVisible && opacity > 0);
        else ApplyMainOpacity(anchorOpacity);
        TraceAfterLayout();
        grid.ParkHidden();
        TraceAfterPark();
        if (grid.Displayed.Count > 0)
        {
            // Read the moving main track only once and cancel its displacement.
            var track = mainBar.hpBarImg.rectTransform;
            var origin = track.TransformPoint(track.rect.center) - layout.Across * primary.X - layout.Down * primary.Row;
            var scale = mainBar.transform.localScale;
            for (var i = 0; i < grid.Displayed.Count; i++)
            {
                var bar = grid.Displayed[i];
                var point = motion.Position(bar.TargetId, now);
                bar.Place(origin + layout.Across * point.X + layout.Down * point.Row, scale,
                    opacity, motion.Visibility(bar.TargetId, now),
#if BOSS_BAR_DIAGNOSTICS
                    trace.Timing,
#endif
                    showMetrics: !anchorVisible && i == 0);
            }
        }
        TraceLayout(primaryId, layout.Columns);
    }

    private void ApplyMainOpacity(float opacity)
    {
        if (opacity == 1f && !mainOpacity) return;
        // Use a separate group so native fades keep their own alpha.
        mainOpacity = BossBarVisibility.Maintain(mainBar.gameObject, mainOpacity, opacity, false);
    }

    private void RestoreMainOpacity()
    {
        if (mainOpacity)
        {
            BossBarVisibility.Apply(mainOpacity, 1f);
            Object.Destroy(mainOpacity);
        }
        mainOpacity = null;
    }

    private static bool IsMatchSummaryVisible()
    {
        var menuManager = MenuManager.instance;
        var menu = menuManager ? menuManager.currMenu.Item2 : null;
        return menu && menu.isActiveAndEnabled && menu.TryCast<SummaryScreen>();
    }

    // Seed once, including HUDs already created when a save is loaded. Later
    // Awake calls only register candidates. They never hide or claim a bar.
    private static readonly Dictionary<int, BossUI> nativeCandidates = new();
    private static bool candidatesSeeded;

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.Awake))]
    private static class BossBarCreatedPatch
    {
        private static void Postfix(BossUI __instance) => RegisterCandidate(__instance);
    }

    internal static void RegisterCandidate(BossUI ui)
    {
        if (candidatesSeeded && ui) nativeCandidates[ui.GetInstanceID()] = ui;
    }

    internal static void ForgetCandidate(BossUI ui) => nativeCandidates.Remove(ui.GetInstanceID());

    private static (BossUI Bar, Bloon Target) FindOriginalBossBar()
    {
        if (!candidatesSeeded)
        {
            candidatesSeeded = true;
            foreach (var ui in Object.FindObjectsByType<BossUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                RegisterCandidate(ui);
        }

        foreach (var ui in nativeCandidates.Values)
        {
            if (!ui || !ui.isActiveAndEnabled || !ui.hpBarImg || NativeBossBar.IsOwned(ui)) continue;
            var target = ui.TargetBloon;
            if (IsActiveBoss(target)) return (ui, target);
        }
        return default;
    }

    private static Canvas FindInteractiveCanvas(BossUI bar)
    {
        // Prefer a sibling so scaling and opacity do not affect the controls.
        // On nested HUDs the canvas rendering the track may have no raycaster.
        var parent = bar.transform.parent;
        var input = parent ? parent.GetComponentInParent<GraphicRaycaster>(true) : null;
        if (!input) input = bar.hpBarImg.GetComponentInParent<GraphicRaycaster>(true);
        return input ? input.GetComponent<Canvas>() : bar.hpBarImg.GetComponentInParent<Canvas>();
    }

    private void ToggleColumn()
    {
        motion.Reset();
        expanded = !expanded;
        togglePending = true;
        if (roster.Active.Count <= 1) nextRefresh = 0;
    }

    private void ScrollColumn(float value)
    {
        var row = Mathf.RoundToInt((1 - value) * lastPageStart);
        if (row == firstRow) return;
        grid.ResetWait();
        scrolling = true;
        firstRow = row;
    }

    private void HideControls()
    {
        motion.Reset();
        scrolling = false;
        mainTransform.Restore();
        controls?.SetVisible(false);
        fallbackBar?.SetOpacity(0);
        grid.Clear();
    }

    private void ResetMatch(bool enteringGame = false)
    {
        ResetHud();
        nativeCandidates.Clear();
        candidatesSeeded = false;
        NativeBossBar.ResetCompatibility();
        roster.Reset(enteringGame);
        currentGame = null;
    }

    private void ResetHud()
    {
        TraceHidden("HUD reset");
        HideControls();
        RestoreMainOpacity();
        controls?.Dispose();
        controls = null;
        fallbackBar?.Dispose();
        fallbackBar = null;
        mainBar = null;
        listedPrimaryId = null;
        nextRefresh = 0;
        scanDeferred = false;
        expanded = false;
        togglePending = false;
        firstRow = 0;
        lastPageStart = 0;
    }

    [HarmonyPatch(typeof(InGame), nameof(InGame.StartFreePlay))]
    private static class StartFreePlayPatch
    {
        private static void Postfix(InGame __instance)
        {
            if (pendingVictoryGame == __instance)
            {
                pendingVictoryGame = null;
            }
        }
    }
}
