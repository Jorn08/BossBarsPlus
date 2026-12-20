using System.Collections.Generic;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using UnityEngine;
using static BossBarsPlus.BossRoster;

namespace BossBarsPlus;

// Own the extra bars for one requested page. Keep the currently visible page
// alive during a switch until the replacement is ready or the gate times out.
internal sealed class BossBarPage
{
    private const int MaxBarsPerFrame = 4;
    private int anchorCell;
    private readonly Dictionary<uint, NativeBossBar> extraBars = new();
    private readonly HashSet<uint> retainedIds = new();
    private readonly HashSet<uint> retiring = new();
    private List<NativeBossBar> preparedBars = new();
    private List<NativeBossBar> displayedBars = new();
    internal bool Ready { get; private set; }
    private (int First, int Capacity, int Stride, bool Expanded) preparedPage;
    private readonly BossBarPageGate pageGate = new();

    internal bool Waiting => pageGate.Waiting;
    internal bool LostLeader => anchorCell != 0 && displayedBars.Count > 0 && !displayedBars[0].IsReadyExtra;
    internal IReadOnlyList<NativeBossBar> Displayed => displayedBars;
#if BOSS_BAR_DIAGNOSTICS
    internal IEnumerable<NativeBossBar> Cached => extraBars.Values;
    internal int Count => extraBars.Count;
    internal int RetiringCount => retiring.Count;
#endif

    internal void ResetWait() => pageGate.Reset();

    internal NativeBossBar Promote(IEnumerable<uint> candidates)
    {
        var next = BossBarRoster.TakePrimary(candidates, extraBars, displayedBars,
            static bar => bar.TryPromote(), out anchorCell);
        if (next != null)
        {
            retiring.Remove(next.TargetId);
            pageGate.Reset();
        }
        return next;
    }

    internal void SwitchToNative(uint id)
    {
        extraBars.TryGetValue(id, out var previousExtra);
        anchorCell = BossBarRoster.TakeCell(displayedBars, previousExtra);
        Ready = false;
        pageGate.Reset();
    }

    // The first native Update can invalidate a parked row's HP image. Resolve
    // that before assigning cells, masking timers or hiding the original bar.
    internal void ResumeDisplayed()
    {
        for (var i = 0; i < displayedBars.Count; i++)
        {
            var bar = displayedBars[i];
            if (!bar.IsParked) continue;
            if (bar.TryResume(out _)) continue;
            Ready = false;
            if (i < anchorCell) anchorCell--;
            displayedBars.RemoveAt(i--);
        }
    }

    internal bool BuildOrder(List<uint> ids, uint primaryId)
    {
        ids.Clear();
        foreach (var bar in displayedBars) ids.Add(bar.TargetId);
        return BossBarLayout.InsertAnchor(ids, primaryId, anchorCell);
    }

    internal void ParkHidden(bool pageUpdated)
    {
        if (extraBars.Count <= displayedBars.Count) return;
        // A scroll, sort or collapse can release a whole page. Hide it now,
        // then dispose at the maximum rate at which the grid can create bars.
        var budget = MaxBarsPerFrame;
        foreach (var id in retiring)
        {
            var bar = extraBars[id];
            if (budget == 0)
            {
                bar.Park();
                continue;
            }
            budget--;
            bar.Dispose();
            extraBars.Remove(id);
            retiring.Remove(id);
        }
        // A hidden row can regain input or native updates even at zero alpha.
        // Park checks all three without looking up targets or rebuilding the page.
        if (pageUpdated)
            foreach (var bar in displayedBars) retainedIds.Remove(bar.TargetId);
        foreach (var id in retainedIds)
            if (extraBars.TryGetValue(id, out var bar))
                bar.Park();
    }

    private bool FollowersReady()
    {
        // LostLeader already checked the pinned row unless it was the primary.
        for (var i = anchorCell == 0 ? 0 : 1; i < displayedBars.Count; i++)
            if (!displayedBars[i].IsReadyExtra) return false;
        return true;
    }

    // A settled page still follows live targets every frame. Rebuild membership
    // on roster/viewport changes or immediately when a visible target disappears.
    internal bool RefreshIfNeeded(InGame game, BossRoster roster, uint primaryId, int first, int capacity,
        int stride, bool expanded, bool refresh)
    {
        var page = (first, capacity, stride, expanded);
        if (!refresh && Ready && preparedPage == page && (!expanded || FollowersReady())) return false;
        var opening = expanded && !preparedPage.Expanded;
        preparedPage = page;
        Ready = false;
        var orderedBosses = roster.Active;
        var count = System.Math.Min(orderedBosses.Count - first, capacity);
        // Only load the requested page, spreading native instantiation over frames.
        retainedIds.Clear();
        preparedBars.Clear();
        var budget = expanded ? MaxBarsPerFrame : 2;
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
        if (pageGate.CanShow(expanded, preparedBars.Count, retainedIds.Count, Time.unscaledTime, opening))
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
        // Keep at most one previously loaded row on either side. Rank zero is
        // pinned. Neighbours never start loads or count towards the page gate.
        if (expanded && capacity > 1)
        {
            for (var offset = 0; offset < stride; offset++)
            {
                RetainNeighbour(first - offset);
                RetainNeighbour(first + capacity + offset);
            }
        }
        // Reclaim rows needed again before disposal. Pending loads still
        // cancel immediately and Clear always disposes every remaining bar.
        if (retiring.Count > 0) retiring.ExceptWith(retainedIds);
        foreach (var (id, bar) in extraBars)
        {
            if (retainedIds.Contains(id)) continue;
            if (bar.CanPark)
            {
                retiring.Add(id);
                continue;
            }
            retiring.Remove(id);
            bar.Dispose();
            extraBars.Remove(id);
        }
        return true;

        void RetainNeighbour(int index)
        {
            if (index <= 0 || index >= orderedBosses.Count) return;
            var (boss, rank) = orderedBosses[index];
            if (rank.Id != primaryId && !roster.IsPending(rank.Id) &&
                extraBars.TryGetValue(rank.Id, out var bar) && bar.Targets(boss) && bar.IsReadyExtra)
                retainedIds.Add(rank.Id);
        }
    }

    internal void Suspend()
    {
        Ready = false;
        pageGate.Reset();
        foreach (var bar in extraBars.Values) bar.Park();
    }

    internal void Clear()
    {
        foreach (var bar in extraBars.Values)
        {
            bar.Dispose();
        }
        extraBars.Clear();
        retiring.Clear();
        retainedIds.Clear();
        anchorCell = 0;
        preparedPage = default;
        Ready = false;
        pageGate.Reset();
        preparedBars.Clear();
        displayedBars.Clear();
    }
}
