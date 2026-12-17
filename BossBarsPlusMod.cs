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

[assembly: MelonInfo(typeof(BossBarsPlusMod), ModHelperData.Name, ModHelperData.Version, ModHelperData.RepoOwner)]
[assembly: MelonGame("Ninja Kiwi", "BloonsTD6")]

namespace BossBarsPlus;

public sealed partial class BossBarsPlusMod : BloonsTD6Mod
{
    private const float RefreshSeconds = 0.2f;
    private readonly List<(Bloon Boss, BossRank Rank)> activeBosses = new();
    private readonly List<Bloon> orderedBosses = new();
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

    public override void OnLateUpdate()
    {
        var toggled = togglePending;
        togglePending = false;
        TraceFrame(toggled);
        NativeBossBar.ObserveLoads();
        var game = InGame.instance;
        if (game != currentGame)
        {
            ResetHud();
            currentGame = game;
        }

        if (!game || !game.isActiveAndEnabled || InGame.Bridge?.Simulation == null ||
            game.quitting || game.MatchLost || game == pendingVictoryGame ||
            (!game.IsFreePlay && game.WaitingForVictoryScreen) ||
            IsMatchSummaryVisible())
        {
            TraceHidden("match inactive or summary visible");
            HideControls();
            return;
        }

        TraceBeforeLayout();
        var now = Time.unscaledTime;
        // A primary death must be resolved before HideControls can discard the
        // surviving bars. Do not wait for the next periodic scan.
        var target = mainBar ? mainBar.TargetBloon : null;
        var lostPrimary = listedPrimaryId.HasValue && !IsActiveBoss(target);
        var lostLeader = !expanded && grid.Displayed.Count > 0 && !grid.Displayed[0].CanPromote;
        // A pending replacement does not invalidate the sorted roster. Check
        // live targets in grid.Prepare and defer only a routine scan, once.
        var urgent = lostPrimary || lostLeader || (!mainBar && fallbackBar?.Ui) ||
            sortMode != (BossSortMode)BossBarSorting;
        var due = now >= nextRefresh;
        scanDeferred = due && !urgent && toggled && !scanDeferred && orderedBosses.Count > 1 &&
            IsActiveBoss(target) && listedPrimaryId == target.Id.Raw;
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
        if (activeBosses.Count == 0 || !mainBar || !mainBar.hpBarImg || controls is not { IsAlive: true })
        {
            if (mainBar && fallbackBar == null) ApplyMainOpacity(opacity);
            TraceHidden(activeBosses.Count == 0 ? "no bosses" : !mainBar ? "no primary UI" :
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
    }

    public override void OnMatchEnd()
    {
        pendingVictoryGame = null;
        ResetHud();
    }

    public override void OnDeinitializeMelon()
    {
        pendingVictoryGame = null;
        ResetHud();
    }

    private void RefreshBosses(InGame game)
    {
        if (sortMode != (BossSortMode)BossBarSorting)
        {
            sortMode = BossBarSorting;
            grid.ResetWait();
            firstRow = 0;
            TraceEvent($"sort mode={sortMode}");
        }
        activeBosses.Clear();
        foreach (var bloon in game.GetBloons())
        {
            if (IsActiveBoss(bloon))
            {
                var id = bloon.Id.Raw;
                var rank = new BossRank(id);
                if (sortMode == BossSortMode.TrackProgress)
                {
                    var path = bloon.path;
                    if (path != null && !path.WasCollected)
                        rank = BossRank.FromPath(id, bloon.DistanceTraveled, path.Length);
                }
                else if (sortMode is BossSortMode.LowestHp or BossSortMode.HighestHp)
                {
                    rank = new BossRank(id, Health: bloon.Health);
                }
                activeBosses.Add((bloon, rank));
            }
        }

        if (activeBosses.Count == 0)
        {
            if (controls != null || fallbackBar != null || mainBar || mainOpacity)
            {
                ResetHud();
            }
            return;
        }

        activeBosses.Sort((left, right) => left.Rank.CompareTo(right.Rank, sortMode));
        TraceAfterScan();
        var standardBar = FindOriginalBossBar();
        TraceAfterFindUi();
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
                var candidates = activeBosses.Select(static entry => entry.Rank.Id);
                var successor = grid.Promote(candidates);
                TracePromotion(successor);
                fallbackBar?.Dispose();
                fallbackBar = successor ?? new NativeBossBar(game, activeBosses[0].Boss, isAdditional: false);
            }
            fallbackBar.EnsureAttached();
            mainBar = fallbackBar.Ui;
        }

        if (mainOpacity && (!mainBar || mainOpacity.gameObject != mainBar.gameObject))
        {
            RestoreMainOpacity();
        }

        if (mainBar && mainBar.hpBarImg)
        {
            var canvas = FindInteractiveCanvas(mainBar);
            if (!canvas)
            {
                if (controls != null) TraceEvent("controls lost interactive canvas");
                controls?.Dispose();
                controls = null;
                return;
            }
            if (controls == null || !controls.IsAlive || controls.Canvas != canvas)
            {
                controls?.Dispose();
                controls = new BossBarControls(canvas, ToggleColumn, ScrollColumn,
                    canvas.transform.IsChildOf(mainBar.transform));
                TraceEvent($"controls created canvas={canvas.GetInstanceID()} main={mainBar.GetInstanceID()} nested={canvas.transform.IsChildOf(mainBar.transform)}");
            }
        }
    }

    private void UpdateGrid(InGame game, Bloon target, bool refresh, float opacity, bool toggled)
    {
        controls.SetVisible(true);
        var size = Math.Clamp((int)BossBarSize, MinSize, MaxSize) / 100f;
        var primaryId = target.Id.Raw;
        if (listedPrimaryId != primaryId && fallbackBar == null)
        {
            grid.SwitchToNative(primaryId);
        }
        if (refresh || listedPrimaryId != primaryId)
        {
            listedPrimaryId = primaryId;
            orderedBosses.Clear();
            var included = false;
            foreach (var (bloon, rank) in activeBosses)
            {
                if (!IsActiveBoss(bloon)) continue;
                orderedBosses.Add(bloon);
                included |= rank.Id == primaryId;
            }
            if (!included) orderedBosses.Insert(0, target);
        }

        var correction = mainTransform.Measure(mainBar, size);
        var layout = controls.Measure(mainBar, size, mainTransform.Measured ? orderedBosses.Count : 1, correction);
        var extras = orderedBosses.Count - 1;
        var page = BossBarLayout.Page(extras, layout.Rows, layout.Columns);
        lastPageStart = page.LastStart;
        firstRow = Math.Clamp(firstRow, 0, lastPageStart);
        var first = firstRow * page.Stride;
        TraceAfterMeasure();
        // Once the hidden page is ready, only revisit it on refresh or a toggle.
        if (expanded || refresh || !grid.Ready || toggled)
        {
            grid.Prepare(game, orderedBosses, primaryId, first, page.Capacity + 1, expanded);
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
        if (fallbackBar != null) fallbackBar.SetOpacity(anchorOpacity);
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
                    opacity * motion.Visibility(bar.TargetId, now),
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

    internal static bool IsActiveBoss(Bloon bloon)
    {
        if (bloon == null || bloon.WasCollected || bloon.IsDestroyed)
        {
            return false;
        }

        var model = bloon.bloonModel;
        return model != null && model.isBoss && !model.isBossSegment && bloon.Health > 0;
    }

    private static bool IsMatchSummaryVisible()
    {
        var menuManager = MenuManager.instance;
        var menu = menuManager ? menuManager.currMenu.Item2 : null;
        return menu && menu.isActiveAndEnabled && menu.TryCast<SummaryScreen>();
    }

    private static BossUI FindOriginalBossBar()
    {
        foreach (var ui in Object.FindObjectsByType<BossUI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!NativeBossBar.IsOwned(ui) && ui.isActiveAndEnabled && ui.hpBarImg &&
                IsActiveBoss(ui.TargetBloon))
            {
                return ui;
            }
        }
        return null;
    }

    private static Canvas FindInteractiveCanvas(BossUI bar)
    {
        // Prefer a sibling of the bar so its scale and opacity cannot affect the controls.
        for (var parent = bar.transform.parent; parent; parent = parent.parent)
        {
            var canvas = parent.GetComponent<Canvas>();
            if (canvas && canvas.GetComponent<GraphicRaycaster>())
            {
                return canvas;
            }
        }
        // A nested canvas may render the track while its parent handles input.
        for (var node = bar.hpBarImg.transform; node; node = node.parent)
        {
            var canvas = node.GetComponent<Canvas>();
            if (canvas && canvas.GetComponent<GraphicRaycaster>())
            {
                return canvas;
            }
            if (node == bar.transform)
            {
                break;
            }
        }
        return bar.hpBarImg.GetComponentInParent<Canvas>();
    }

    private void ToggleColumn()
    {
        motion.Reset();
        expanded = !expanded;
        togglePending = true;
        if (orderedBosses.Count <= 1) nextRefresh = 0;
    }

    private void ScrollColumn(float value)
    {
        var row = Mathf.RoundToInt((1 - value) * lastPageStart);
        if (row != firstRow)
        {
            grid.ResetWait();
            scrolling = true;
        }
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
        activeBosses.Clear();
        orderedBosses.Clear();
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
