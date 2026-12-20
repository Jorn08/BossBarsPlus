using System;
using System.Collections.Generic;
using BossBarsPlus;
using static TestSuite;

internal static class MotionTests
{
    internal static void Run()
    {
        Expect("a new order in the same frame invalidates the sampled neighbours", () =>
        {
            var motion = new BossBarMotion();
            motion.Update(new() { 1, 2, 3, 4 }, 1, 0);
            motion.Update(new() { 1, 4, 3, 2 }, 1, 1);
            var now = 1 + BossBarMotion.Duration / 2;
            Check(motion.Sample(4, now).Alpha == 0);
            // Both neighbours disappear while 4 is crossing the third cell.
            motion.Update(new() { 1, 4 }, 1, now);
            Check(motion.Sample(4, now).Alpha == 1);
        });

        Expect("a same-count overtake animates the new leader first and respects the new order", () =>
        {
            var motion = new BossBarMotion();
            var ids = new List<uint> { 1, 2, 3, 4 };
            motion.Update(ids, 2, 0);
            ids = new() { 2, 1, 4, 3 };
            Check(motion.Update(ids, 2, 1));
            Check(motion.Position(2, 1).X == 0.5f && motion.Position(1, 1).X == -0.5f);
            var mid = 1 + BossBarMotion.Duration / 2;
            Check(motion.Visibility(2, mid) == 1 && motion.Visibility(1, mid) < 0.001f);
            Check(!motion.Update(ids, 2, mid));
            for (var i = 0; i < ids.Count; i++)
            {
                Check(motion.Cell(ids[i]) == i && motion.Visibility(ids[i], 2) == 1);
                Check(motion.Position(ids[i], 2) == new BossBarMotion.Point(i % 2 - 0.5f, i / 2));
            }
            motion.Update(new() { 1, 4, 3 }, 2, 3);
            Check(motion.Cell(1) == 0 && motion.Cell(4) == 1 && motion.Cell(3) == 2);
        });

        Expect("another overtake mid-transition starts at the current position", () =>
        {
            var motion = new BossBarMotion();
            motion.Update(new() { 1, 2, 3 }, 1, 0);
            motion.Update(new() { 3, 2, 1 }, 1, 1);
            var point = motion.Position(3, 1.1f);
            motion.Update(new() { 2, 3, 1 }, 1, 1.1f);
            Check(motion.Position(3, 1.1f) == point);
            Check(motion.Position(3, 2).Row == 1 && motion.Position(2, 2).Row == 0);
        });

        Expect("nine bosses can overtake, die and change columns without losing a rank", () =>
        {
            var motion = new BossBarMotion();
            var ranks = new List<BossRank>();
            var visible = new List<uint>();
            var random = new Random(394);
            for (var scan = 0; scan < 100; scan++)
            {
                ranks.Clear();
                for (uint id = 1; id <= 9; id++)
                    if (id == 1 || random.Next(5) != 0)
                        ranks.Add(BossRank.FromPath(id, random.Next(101), 100));
                ranks.Sort((left, right) => left.CompareTo(right, BossSortMode.TrackProgress));
                visible.Clear();
                foreach (var rank in ranks) visible.Add(rank.Id);
                var width = visible.Count > 1 && scan % 10 < 8 ? 2 : 1;
                var now = 0.2f * scan;
                motion.Update(visible, width, now);
                Check(motion.Visibility(visible[0], now) == 1);
                Check(motion.Visibility(visible[0], now + BossBarMotion.Duration / 2) == 1);
                for (var i = 0; i < visible.Count; i++)
                {
                    var id = visible[i];
                    var cell = BossBarLayout.Cell(i, width);
                    Check(motion.Cell(id) == i && motion.Visibility(id, now + 0.3f) == 1);
                    Check(motion.Position(id, now + 0.3f) == new BossBarMotion.Point(
                        cell.Column - (width - 1) * 0.5f, cell.Row));
                }
            }
        });

        Expect("one column slides from the previous row and can retarget mid-slide", () =>
        {
            var motion = new BossBarMotion();
            motion.Update(new() { 1, 2, 3, 4 }, 1, 0);
            motion.Update(new() { 2, 3, 4 }, 1, 1);
            Check(motion.Position(2, 1).Row == 1 && motion.Position(4, 1).Row == 3);
            var half = 1 + BossBarMotion.Duration / 2;
            var mid = motion.Position(3, half);
            Check(Math.Abs(mid.Row - 1.5f) < 0.001f);
            motion.Update(new() { 3, 4 }, 1, half);
            Check(motion.Position(3, half) == mid);
            Check(motion.Position(3, 2) == new BossBarMotion.Point(0, 0));
            Check(motion.Position(4, 2).Row == 1);
        });

        Expect("two-column handoff preserves rank across both columns", () =>
        {
            var motion = new BossBarMotion();
            motion.Update(new() { 1, 2, 3, 4, 5, 6 }, 2, 0);
            motion.Update(new() { 2, 3, 4, 5, 6 }, 2, 1);
            Check(motion.Position(2, 1).X == 0.5f);
            Check(motion.Position(3, 1) == new BossBarMotion.Point(-0.5f, 1));
            Check(motion.Position(3, 2) == new BossBarMotion.Point(0.5f, 0));
            Check(motion.Position(2, 2).X == -0.5f && motion.Position(4, 2).Row == 1);
            Check(motion.Cell(6) == 4 && motion.Cell(1) == -1);
        });

        Expect("one death in a full or partially filled grid leaves space between moving bars", () =>
        {
            for (uint count = 3; count <= 12; count++)
            for (uint dead = 1; dead <= count; dead++)
            {
                var motion = new BossBarMotion();
                var ids = new List<uint>();
                for (uint id = 1; id <= count; id++) ids.Add(id);
                motion.Update(ids, 2, 0);
                ids.Remove(dead);
                motion.Update(ids, 2, 1);
                for (var frame = 0; frame <= 60; frame++)
                {
                    var now = 1 + BossBarMotion.Duration * frame / 60;
                    foreach (var first in ids)
                    foreach (var second in ids)
                    {
                        if (first >= second || motion.Visibility(first, now) == 0 || motion.Visibility(second, now) == 0) continue;
                        var a = motion.Position(first, now);
                        var b = motion.Position(second, now);
                        if (Math.Abs(a.X - b.X) < 0.84f && Math.Abs(a.Row - b.Row) < 0.86f)
                            throw new InvalidOperationException($"Overlap count={count} dead={dead} frame={frame} {first}={a} {second}={b}");
                    }
                }
            }
        });

        Expect("last survivor and button recenter together, toggles stay immediate", () =>
        {
            var motion = new BossBarMotion();
            motion.Update(new() { 1, 2 }, 2, 0);
            motion.Update(new() { 2 }, 1, 1);
            Check(motion.ButtonOffset(1) == 0.5f);
            Check(motion.Position(2, 1.1f).X == motion.ButtonOffset(1.1f));
            Check(motion.Position(2, 2).X == 0 && motion.ButtonOffset(2) == 0);
            motion.Reset();
            motion.Update(new() { 2, 3 }, 2, 3);
            Check(motion.Position(2, 3).X == -0.5f && motion.ButtonOffset(3) == 0.5f);
            motion.Reset();
            motion.Update(new() { 2 }, 1, 3.01f);
            Check(motion.Position(2, 3.01f).X == 0 && motion.ButtonOffset(3.01f) == 0);
        });

        Expect("any subset of a nine-boss grid keeps its start positions and fills distinct final cells", () =>
        {
            var all = new List<uint> { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            for (var mask = 1; mask < 512; mask++)
            {
                var motion = new BossBarMotion();
                motion.Update(all, 2, 0);
                var live = all.FindAll(id => (mask & (1 << (int)(id - 1))) != 0);
                var columns = live.Count == 1 ? 1 : 2;
                motion.Update(live, columns, 1);
                var occupied = new HashSet<BossBarMotion.Point>();
                foreach (var id in live)
                {
                    var original = BossBarLayout.Cell((int)id - 1, 2);
                    Check(motion.Position(id, 1) == new BossBarMotion.Point(original.Column - 0.5f, original.Row));
                    var cell = motion.Cell(id);
                    Check(cell >= 0 && cell < live.Count);
                    var final = BossBarLayout.Cell(cell, columns);
                    Check(motion.Position(id, 2) == new BossBarMotion.Point(final.Column - (columns - 1) * 0.5f, final.Row));
                    Check(occupied.Add(motion.Position(id, 2)));
                }
            }
        });

        Expect("overtakes, logged reorders and new arrivals never cover another visible bar", () =>
        {
            static void CheckMove(int columns, List<uint> before, List<uint> after)
            {
                var motion = new BossBarMotion();
                motion.Update(before, columns, 0);
                motion.Update(after, columns, 1);
                for (var frame = 0; frame <= 100; frame++)
                {
                    var now = 1 + BossBarMotion.Duration * frame / 100;
                    Check(motion.Visibility(after[0], now) == 1);
                    foreach (var a in after)
                    foreach (var b in after)
                    {
                        if (a >= b || motion.Visibility(a, now) == 0 || motion.Visibility(b, now) == 0) continue;
                        var first = motion.Position(a, now);
                        var second = motion.Position(b, now);
                        Check(Math.Abs(first.X - second.X) >= 0.9f || Math.Abs(first.Row - second.Row) >= 0.9f);
                    }
                }
                foreach (var id in after) Check(motion.Visibility(id, 2) == 1);
            }
            CheckMove(1, new() { 1, 2, 3 }, new() { 3, 2, 1 });
            CheckMove(2, new() { 1, 2, 3, 4 }, new() { 1, 3, 2, 4 });
            CheckMove(2, new() { 1, 2, 3, 4 }, new() { 2, 3, 4, 5 });
            CheckMove(2, new() { 10, 3, 5, 14, 6, 1 }, new() { 18, 10 });
            CheckMove(2, new() { 7, 6, 8, 14, 1 }, new() { 9, 13, 6, 3, 12, 8 });
            CheckMove(2, new() { 895, 747, 821, 868, 720, 794 }, new() { 895, 747, 821, 720, 868, 794 });
        });
    }
}
