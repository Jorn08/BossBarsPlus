using System.Collections.Generic;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using UnityEngine;
using static BossBarsPlus.BossRoster;

namespace BossBarsPlus;

// Own the extra bars for one requested page. Keep the currently visible page
// alive during a switch until the replacement is ready or the gate times out.
internal sealed class BossBarPage
{
    private int anchorCell;
    private readonly Dictionary<uint, NativeBossBar> extraBars = new();
    private readonly HashSet<uint> retainedIds = new();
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

    internal void Prepare(InGame game, BossRoster roster, uint primaryId, int first, int capacity, bool expanded)
    {
        var orderedBosses = roster.Active;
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
            var (boss, rank) = orderedBosses[BossBarLayout.RankAt(cell, first)];
            if (!IsActiveBoss(boss) || boss.Id.Raw != rank.Id) continue;
            var id = rank.Id;
            if (id == primaryId)
            {
                // The old page still owns anchorCell until the entire page commits.
                nextAnchor = preparedBars.Count;
                continue;
            }
            if (roster.IsPending(id)) continue;
            if (!extraBars.TryGetValue(id, out var bar) || !bar.Targets(boss))
            {
                if (budget == 0)
                {
                    retainedIds.Add(id);
                    continue;
                }
                budget--;
                bar?.Dispose();
                bar = new NativeBossBar(game, boss, isAdditional: true);
                extraBars[id] = bar;
            }
            // A live-looking wrapper may already be absent from the bridge.
            // Never start a load for it, even on the first frame of a new page.
            if (!bar.HasActiveTarget)
            {
                roster.MissingTarget(boss, Time.unscaledTime);
                continue;
            }
            retainedIds.Add(id);
            if (bar.Prepare())
            {
                preparedBars.Add(bar);
                // If rank one just vanished, use the next live boss immediately.
                // A scrolled page skips ranks, so only its pinned cell qualifies.
                if (cell == 0 || (first == 0 && nextAnchor < 0 && retainedIds.Count == 1)) leader = bar;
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
        foreach (var (id, bar) in extraBars)
        {
            if (retainedIds.Contains(id)) continue;
            bar.Dispose();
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
