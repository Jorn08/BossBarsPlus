using System;
using System.Collections.Generic;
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

public sealed class BossBarsPlusMod : BloonsTD6Mod
{
    private const float RefreshSeconds = 0.2f;
    private readonly List<Bloon> activeBosses = new();
    private readonly List<Bloon> otherBosses = new();
    private readonly Dictionary<uint, NativeBossBar> extraBars = new();
    private readonly HashSet<uint> visibleBars = new();
    private readonly List<uint> obsoleteBars = new();
    private InGame currentGame;
    private NativeBossBar fallbackBar;
    private BossUI mainBar;
    private static InGame pendingVictoryGame;
    private BossBarControls controls;
    private float nextRefresh;
    private bool expanded;
    private int firstVisible;
    private int lastPageStart;
    private uint? listedPrimaryId;

    public override void OnLateUpdate()
    {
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
            HideControls();
            return;
        }

        var now = Time.unscaledTime;
        var refresh = now >= nextRefresh;
        if (refresh)
        {
            nextRefresh = now + RefreshSeconds;
            RefreshBosses(game);
        }

        if (activeBosses.Count == 0 || !mainBar || !mainBar.hpBarImg || controls is not { IsAlive: true })
        {
            HideControls();
            return;
        }

        var target = mainBar.TargetBloon;
        if (!IsActiveBoss(target) || !mainBar.hpBarImg.isActiveAndEnabled)
        {
            HideControls();
            return;
        }

        UpdateColumn(game, target, refresh);
    }

    public override void OnVictory()
    {
        pendingVictoryGame = InGame.instance;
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
        activeBosses.Clear();
        foreach (var bloon in game.GetBloons())
        {
            if (IsActiveBoss(bloon))
            {
                activeBosses.Add(bloon);
            }
        }

        if (activeBosses.Count == 0)
        {
            if (controls != null || fallbackBar != null)
            {
                ResetHud();
            }
            return;
        }

        activeBosses.Sort(static (left, right) => left.Id.Raw.CompareTo(right.Id.Raw));
        var standardBar = FindOriginalBossBar();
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
                fallbackBar?.Dispose();
                fallbackBar = new NativeBossBar(game, activeBosses[0], isAdditional: false);
            }
            fallbackBar.EnsureAttached();
            mainBar = fallbackBar.Ui;
        }

        if (mainBar && mainBar.hpBarImg)
        {
            var canvas = FindInteractiveCanvas(mainBar.hpBarImg);
            if (canvas && (controls == null || !controls.IsAlive || controls.Canvas != canvas))
            {
                controls?.Dispose();
                controls = new BossBarControls(canvas, ToggleColumn, ScrollColumn);
                controls.SetExpanded(expanded);
            }
        }
    }

    private void UpdateColumn(InGame game, Bloon target, bool refresh)
    {
        controls.SetVisible(true);
        fallbackBar?.SetVisible(true);
        var layout = controls.Position(mainBar);
        var primaryId = target.Id.Raw;
        if (refresh || listedPrimaryId != primaryId)
        {
            listedPrimaryId = primaryId;
            otherBosses.Clear();
            foreach (var bloon in activeBosses)
            {
                if (IsActiveBoss(bloon) && bloon.Id.Raw != primaryId)
                {
                    otherBosses.Add(bloon);
                }
            }
        }

        var visibleCount = expanded ? Math.Min(layout.Capacity, otherBosses.Count) : 0;
        lastPageStart = expanded ? Math.Max(0, otherBosses.Count - visibleCount) : 0;
        firstVisible = Math.Clamp(firstVisible, 0, lastPageStart);
        controls.SetScrollRange(lastPageStart, firstVisible, visibleCount, otherBosses.Count);

        visibleBars.Clear();
        var end = firstVisible + visibleCount;
        for (var index = firstVisible; index < end; index++)
        {
            var boss = otherBosses[index];
            if (IsActiveBoss(boss))
            {
                visibleBars.Add(boss.Id.Raw);
            }
        }

        // Release off-page rows before making new ones. Only current rows
        // should run native BossUI updates or resolve their simulation target.
        obsoleteBars.Clear();
        foreach (var id in extraBars.Keys)
        {
            if (!visibleBars.Contains(id))
            {
                obsoleteBars.Add(id);
            }
        }
        foreach (var id in obsoleteBars)
        {
            extraBars[id].Dispose();
            extraBars.Remove(id);
        }

        var row = 0;
        for (var index = firstVisible; index < end; index++)
        {
            var boss = otherBosses[index];
            if (!IsActiveBoss(boss))
            {
                continue;
            }

            var id = boss.Id.Raw;
            if (!extraBars.TryGetValue(id, out var bar) || !bar.HasActiveTarget)
            {
                bar?.Dispose();
                bar = new NativeBossBar(game, boss, isAdditional: true);
                extraBars[id] = bar;
            }
            bar.Place(mainBar, layout.Offset * ++row);
        }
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

    private static Canvas FindInteractiveCanvas(Component child)
    {
        var nearest = child.GetComponentInParent<Canvas>();
        for (var parent = child.transform; parent; parent = parent.parent)
        {
            var canvas = parent.GetComponent<Canvas>();
            if (canvas && canvas.GetComponent<GraphicRaycaster>())
            {
                return canvas;
            }
        }
        return nearest;
    }

    private void ToggleColumn()
    {
        expanded = !expanded;
        firstVisible = 0;
        controls?.SetExpanded(expanded);
        nextRefresh = 0;
    }

    private void ScrollColumn(float value) =>
        firstVisible = Mathf.RoundToInt((1 - value) * lastPageStart);

    private void HideControls()
    {
        controls?.SetVisible(false);
        fallbackBar?.SetVisible(false);
        DisposeExtraBars();
    }

    private void DisposeExtraBars()
    {
        foreach (var bar in extraBars.Values)
        {
            bar.Dispose();
        }
        extraBars.Clear();
    }

    private void ResetHud()
    {
        HideControls();
        controls?.Dispose();
        controls = null;
        fallbackBar?.Dispose();
        fallbackBar = null;
        mainBar = null;
        activeBosses.Clear();
        otherBosses.Clear();
        listedPrimaryId = null;
        nextRefresh = 0;
        expanded = false;
        firstVisible = 0;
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
