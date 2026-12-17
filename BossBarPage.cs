using System.Collections.Generic;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using UnityEngine;
using static BossBarsPlus.BossBarsPlusMod;

namespace BossBarsPlus;

// Own the extra bars for one requested page. Keep the currently visible page
// alive during a switch until the replacement is ready or the gate times out.
internal sealed class BossBarPage
{
    private int anchorCell;
    private readonly Dictionary<uint, NativeBossBar> extraBars = new();
    private readonly HashSet<uint> retainedIds = new();
    private readonly List<uint> obsoleteIds = new();
    private List<NativeBossBar> preparedBars = new();
    private List<NativeBossBar> displayedBars = new();
    internal bool Ready { get; private set; }
    private readonly BossBarPageGate pageGate = new();

    internal bool Waiting => pageGate.Waiting;
    internal IReadOnlyList<NativeBossBar> Displayed => displayedBars;
#if BOSS_BAR_DIAGNOSTICS
    internal IEnumerable<NativeBossBar> Cached => extraBars.Values;
    internal int Count => extraBars.Count;
#endif

    internal void ResetWait() => pageGate.Reset();

    internal NativeBossBar Promote(IEnumerable<uint> candidates)
    {
        var next = BossBarRoster.TakePrimary(candidates, extraBars, displayedBars,
            static bar => bar.TryPromote(), out anchorCell);
        if (next != null) pageGate.Reset();
        return next;
    }

    internal void SwitchToNative(uint id)
    {
        extraBars.TryGetValue(id, out var previousExtra);
        anchorCell = BossBarRoster.TakeCell(displayedBars, previousExtra);
        Ready = false;
        pageGate.Reset();
    }

    internal bool BuildOrder(List<uint> ids, uint primaryId)
    {
        ids.Clear();
        foreach (var bar in displayedBars) ids.Add(bar.TargetId);
        return BossBarLayout.InsertAnchor(ids, primaryId, anchorCell);
    }

    internal void ParkHidden()
    {
        if (extraBars.Count <= displayedBars.Count) return;
        foreach (var bar in extraBars.Values)
        {
            if (!displayedBars.Contains(bar)) bar.Park();
        }
    }

    internal void Prepare(InGame game, List<Bloon> orderedBosses, uint primaryId, int first,
        int capacity, bool expanded)
    {
        var count = System.Math.Min(orderedBosses.Count - first, capacity);
        // Keep only one page warm. Spread native instantiation over frames, never
        // allocating an entire page in the button callback.
        retainedIds.Clear();
        preparedBars.Clear();
        var budget = expanded ? 4 : 2;
        var nextAnchor = -1;
        NativeBossBar leader = null;
        for (var cell = 0; cell < count; cell++)
        {
            var boss = orderedBosses[BossBarLayout.RankAt(cell, first)];
            if (!IsActiveBoss(boss)) continue;
            var id = boss.Id.Raw;
            if (id == primaryId)
            {
                // The old page still owns anchorCell until the entire page commits.
                nextAnchor = preparedBars.Count;
                continue;
            }
            retainedIds.Add(id);
            if (!extraBars.TryGetValue(id, out var bar) || !bar.HasActiveTarget)
            {
                if (budget == 0) continue;
                budget--;
                bar?.Dispose();
                bar = new NativeBossBar(game, boss, isAdditional: true);
                extraBars[id] = bar;
            }
            if (bar.Prepare())
            {
                preparedBars.Add(bar);
                if (cell == 0) leader = bar;
            }
        }

        // Retain the previous page while scrolling until all replacements are ready.
        Ready = preparedBars.Count == retainedIds.Count;
        if (pageGate.CanShow(expanded, preparedBars.Count, retainedIds.Count, Time.unscaledTime))
        {
            anchorCell = nextAnchor;
            (displayedBars, preparedBars) = (preparedBars, displayedBars);
        }
        else if (!expanded || retainedIds.Count == 0 || displayedBars.Count + (anchorCell >= 0 ? 1 : 0) > capacity)
        {
            displayedBars.Clear();
            anchorCell = 0;
            if (!expanded && leader != null)
            {
                displayedBars.Add(leader);
                anchorCell = -1;
            }
        }
        else
        {
            for (var i = displayedBars.Count - 1; i >= 0; i--)
            {
                var previous = displayedBars[i];
                if (!previous.HasActiveTrack || !previous.HasActiveTarget ||
                    previous.TargetId == primaryId)
                {
                    if (i < anchorCell) anchorCell--;
                    displayedBars.RemoveAt(i);
                }
                else
                {
                    retainedIds.Add(previous.TargetId);
                }
            }
        }
        preparedBars.Clear();
        obsoleteIds.Clear();
        foreach (var id in extraBars.Keys)
        {
            if (!retainedIds.Contains(id)) obsoleteIds.Add(id);
        }
        foreach (var id in obsoleteIds)
        {
            extraBars[id].Dispose();
            extraBars.Remove(id);
        }
    }

    internal void Clear()
    {
        foreach (var bar in extraBars.Values)
        {
            bar.Dispose();
        }
        extraBars.Clear();
        anchorCell = 0;
        Ready = false;
        pageGate.Reset();
        preparedBars.Clear();
        displayedBars.Clear();
    }
}
