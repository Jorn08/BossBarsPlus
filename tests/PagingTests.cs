using System;
using System.Collections.Generic;
using BossBarsPlus;
using static TestSuite;

internal static class PagingTests
{
    internal static void Run()
    {
        Expect("primary death reuses the next UI and preserves the other visible boss", () =>
        {
            // Recorded handoff from boss 246939 with two live bars at 60% size.
            var next = new object();
            var last = new object();
            var cache = new Dictionary<uint, object> { [246958] = next, [246985] = last };
            var shown = new List<object> { next, last };
            var primary = BossBarRoster.TakePrimary(new uint[] { 246958, 246985 }, cache, shown, _ => true, out _);
            Check(primary == next && !cache.ContainsKey(246958));
            Check(shown.Count == 1 && shown[0] == last && cache[246985] == last);
            Check(BossBarRoster.TakePrimary(new uint[] { 246985 }, cache, shown, _ => true, out _) == last);
            Check(cache.Count == 0 && shown.Count == 0);
            Check(BossBarRoster.TakePrimary(Array.Empty<uint>(), cache, shown, _ => true, out _) == null);
        });

        Expect("full grid keeps 22 visible extras while the one replacement loads", () =>
        {
            var cache = new Dictionary<uint, object>();
            var shown = new List<object>();
            var live = new List<uint>();
            for (uint id = 1; id <= 35; id++)
            {
                live.Add(id);
                if (id <= 23) shown.Add(cache[id] = new object());
            }
            var first = shown[0];
            var second = shown[1];
            Check(BossBarRoster.TakePrimary(live, cache, shown, _ => true, out _) == first);
            Check(shown.Count == 22 && cache.Count == 22 && shown[0] == second);
            Check(!new BossBarPageGate().CanShow(true, shown.Count, 23, 0));
        });

        Expect("collapsed or scrolled grids skip dead, unloaded and unready candidates", () =>
        {
            var dead = new object();
            var loading = new object();
            var ready = new object();
            var cache = new Dictionary<uint, object> { [1] = dead, [3] = loading, [4] = ready };
            var shown = new List<object>();
            var live = new uint[] { 2, 3, 4 };
            Check(BossBarRoster.TakePrimary(live, cache, shown, bar => bar != loading, out _) == ready);
            Check(shown.Count == 0 && cache.Count == 2 && cache[3] == loading);
            Check(BossBarRoster.TakePrimary(live, cache, shown, bar => bar != loading, out _) == null);
            Check(cache.Count == 2);
        });

        Expect("promoting the leader of a retained page replaces an off-page anchor immediately", () =>
        {
            var cache = new Dictionary<uint, object> { [2] = new(), [4] = new(), [5] = new() };
            var shown = new List<object> { cache[2], cache[4], cache[5] };
            var leader = BossBarRoster.TakePrimary(new uint[] { 2, 3, 4, 5 }, cache, shown, _ => true, out var cell);
            Check(leader != null && cell == 0 && shown.Count == 2);
            var ids = new List<uint> { 4, 5 };
            Check(!new BossBarPageGate().CanShow(true, 2, 3, 0));
            Check(BossBarLayout.InsertAnchor(ids, 2, cell) && ids[0] == 2 && ids.Count == 3);
            var group = new UnityEngine.CanvasGroup();
            BossBarVisibility.Apply(group, 0, true);
            BossBarVisibility.Apply(group, 1);
            Check(group.alpha == 1 && group.interactable);
        });

        Expect("native target switch retains the leader until an empty replacement page expires", () =>
        {
            var b = new object();
            var d = new object();
            var shown = new List<object> { b, d };
            var gate = new BossBarPageGate();
            var cell = BossBarRoster.TakeCell(shown, b);
            Check(cell == 0 && shown.Count == 1 && shown[0] == d);
            Check(!gate.CanShow(true, 0, 1, 1));
            var ids = new List<uint> { 4 };
            Check(BossBarLayout.InsertAnchor(ids, 2, cell) && ids[0] == 2 && ids[1] == 4);
            Check(gate.CanShow(true, 0, 1, 1.36f) && !gate.Waiting);
            ids.Clear();
            Check(BossBarLayout.InsertAnchor(ids, 2, 0) && ids.Count == 1 && ids[0] == 2);
            Check(gate.CanShow(true, 1, 1, 2));
            Check(!gate.CanShow(true, 0, 1, 2.01f));
        });

        Expect("a failed promotion stays owned and the next healthy candidate takes over", () =>
        {
            var first = new object();
            var second = new object();
            var cache = new Dictionary<uint, object> { [1] = first, [2] = second };
            var shown = new List<object> { first, second };
            var successor = BossBarRoster.TakePrimary(new uint[] { 1, 2 }, cache, shown, candidate =>
            {
                Check(cache.ContainsValue(candidate) && shown.Contains(candidate));
                return candidate == second;
            }, out var cell);
            Check(successor == second && cell == 1 && cache.Count == 1 && cache[1] == first);
            Check(shown.Count == 1 && shown[0] == first);
        });

        Expect("a failed only extra leaves the other pages reachable", () =>
        {
            var page = BossBarLayout.Page(3, 1, 2);
            var gate = new BossBarPageGate();
            Check(!gate.CanShow(true, 0, 1, 0) && gate.Waiting);
            Check(gate.CanShow(true, 0, 1, 1) && !gate.Waiting);
            Check(BossBarLayout.ScrollRange(true, page.Capacity, page.LastStart) == 2);
            Check(BossBarLayout.ScrollRange(false, page.Capacity, page.LastStart) == 0);
            Check(BossBarLayout.RankAt(1, page.Stride * page.LastStart) == 3);
        });

        Expect("a cold opening waits for a complete page without partial frames", () =>
        {
            var gate = new BossBarPageGate();
            for (var ready = 0; ready < 23; ready++)
            {
                Check(!gate.CanShow(true, ready, 23, ready * 0.01f, opening: ready == 0));
            }
            Check(gate.CanShow(true, 23, 23, 0.23f));
            Check(!gate.CanShow(true, 0, 0, 0.24f));
        });

        Expect("a warm opening fills incrementally until completion or collapse", () =>
        {
            var gate = new BossBarPageGate();
            Check(gate.CanShow(true, 27, 29, 1, opening: true) && !gate.Waiting);
            Check(gate.CanShow(true, 28, 29, 1.01f));
            Check(gate.CanShow(true, 29, 29, 1.02f));
            Check(!gate.CanShow(true, 28, 29, 1.03f) && gate.Waiting);
            Check(!gate.CanShow(false, 28, 29, 1.04f));
            Check(gate.CanShow(true, 28, 29, 1.05f, opening: true));
            Check(!gate.CanShow(false, 0, 29, 1.06f));
            Check(!gate.CanShow(true, 0, 29, 1.07f, opening: true) && gate.Waiting);
        });

        Expect("a prepared page closes and reopens immediately", () =>
        {
            var gate = new BossBarPageGate();
            Check(gate.CanShow(true, 3, 3, 0));
            Check(!gate.CanShow(false, 3, 3, 0.1f));
            Check(gate.CanShow(true, 3, 3, 0.2f));
            Check(!gate.CanShow(false, 1, 3, 0.3f));
        });

        Expect("one stalled row cannot keep an otherwise ready page closed", () =>
        {
            var gate = new BossBarPageGate();
            Check(!gate.CanShow(true, 0, 3, 1));
            Check(!gate.CanShow(true, 2, 3, 1.1f));
            Check(gate.CanShow(true, 2, 3, 1.4f));
            Check(gate.CanShow(true, 3, 3, 2));
            Check(!gate.CanShow(true, 1, 3, 3));
            Check(!gate.CanShow(false, 1, 3, 4));
            Check(!gate.CanShow(true, 1, 3, 5));
            Check(gate.CanShow(true, 0, 3, 6));
        });

        Expect("the resting track keeps its inset while the viewport and bar size change", () =>
        {
            var layout = new BossBarControlLayout();
            Check(layout.ExtraRows(420, -540, 540, 1, 80, 90) == 10);
            Check(layout.ExtraRows(1420, -540, 540, 1, 80, 90) == 10);
            Check(layout.ExtraRows(1420, -450, 450, 1, 80, 90) == 8);
            Check(layout.ExtraRows(210, -270, 270, 0.5f, 40, 45) == 10);
            Check(layout.ExtraRows(210, -270, 270, 0.5f, 80, 90) == 4);
        });

        Expect("compact bars need enough space on both sides for two columns", () =>
        {
            Check(BossBarLayout.Columns(0.5f, 2, 400, 400, 400) == 2);
            Check(BossBarLayout.Columns(0.75f, 3, 400, 500, 500) == 2);
            Check(BossBarLayout.Columns(0.76f, 3, 400, 500, 500) == 1);
            Check(BossBarLayout.Columns(0.5f, 2, 400, 399, 500) == 1);
            Check(BossBarLayout.Columns(0.5f, 2, 400, 500, 399) == 1);
            Check(BossBarLayout.Columns(0.5f, 1, 400, 500, 500) == 1);
        });

        Expect("the primary starts the grid and the second boss completes its row", () =>
        {
            Check(BossBarLayout.Cell(0, 2) == (0, 0));
            Check(BossBarLayout.Cell(1, 2) == (1, 0));
            Check(BossBarLayout.Cell(2, 2) == (0, 1));
            Check(BossBarLayout.Cell(1, 1) == (0, 1));
            Check(BossBarLayout.Cell(6, 2) == (0, 3));
            Check(BossBarLayout.Page(10, 4, 2).Capacity == 7);
            Check(BossBarLayout.Page(10, 4, 1).Capacity == 3);
        });

        Expect("scrolling keeps the primary pinned and the last boss reachable", () =>
        {
            for (var count = 2; count <= 25; count++)
            {
                var page = BossBarLayout.Page(count - 1, 3, 2);
                var lastCell = count - 1 - page.LastStart * page.Stride;
                Check(lastCell >= 1 && lastCell <= page.Capacity);
                Check(BossBarLayout.Cell(lastCell, 2).Row < 3);
            }
        });

        Expect("one spare cell scrolls one boss at a time", () =>
        {
            Check(BossBarLayout.Page(6, 1, 2) == (1, 1, 5));
            Check(BossBarLayout.Page(6, 1, 1) == (0, 1, 0));
        });
    }
}
