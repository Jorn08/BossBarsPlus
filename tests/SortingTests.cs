using System;
using System.Collections.Generic;
using BossBarsPlus;
using static TestSuite;

internal static class SortingTests
{
    internal static void Run()
    {
        Expect("spawn order is the default and is independent of HP and position", () =>
        {
            Check(default(BossSortMode) == BossSortMode.SpawnOrder);
            var earlier = new BossRank(394, 0.1f, 9000);
            var later = new BossRank(413, 0.8f, 200);
            Check(earlier.CompareTo(later, BossSortMode.SpawnOrder) < 0);
            Check(earlier.CompareTo(later, BossSortMode.TrackProgress) > 0);
            Check(earlier.CompareTo(later, BossSortMode.LowestHp) > 0);
            Check(earlier.CompareTo(later, BossSortMode.HighestHp) < 0);
        });

        Expect("HP ordering handles damage, healing, large amounts and ties without reversing spawn order", () =>
        {
            var first = new BossRank(1, Health: 16777216);
            var second = new BossRank(2, Health: 16777217);
            Check(first.CompareTo(second, BossSortMode.HighestHp) > 0);
            second = second with { Health = 10 };
            Check(first.CompareTo(second, BossSortMode.LowestHp) > 0);
            second = second with { Health = first.Health };
            foreach (var mode in Enum.GetValues<BossSortMode>())
            {
                Check(first.CompareTo(second, mode) < 0);
                Check(second.CompareTo(first, mode) > 0);
                Check(first.CompareTo(first, mode) == 0);
            }
        });

        Expect("changing sort mode updates the ranks and motion targets of the same three bosses", () =>
        {
            var ranks = new List<BossRank> { new(1, 0.1f, 600), new(2, 0.8f, 1000), new(3, 0.5f, 200) };
            var motion = new BossBarMotion();
            var now = 0f;
            foreach (var (mode, expected) in new[]
            {
                (BossSortMode.SpawnOrder, "1,2,3"),
                (BossSortMode.TrackProgress, "2,3,1"),
                (BossSortMode.LowestHp, "3,1,2"),
                (BossSortMode.HighestHp, "2,1,3"),
                (BossSortMode.SpawnOrder, "1,2,3")
            })
            {
                ranks.Sort((left, right) => left.CompareTo(right, mode));
                var ids = ranks.ConvertAll(rank => rank.Id);
                Check(string.Join(",", ids) == expected);
                Check(motion.Update(ids, 2, now));
                for (var i = 0; i < ids.Count; i++)
                    Check(motion.Cell(ids[i]) == i && motion.Visibility(ids[i], now + 0.3f) == 1);
                now += 0.3f;
            }
        });

        Expect("track progress ranks longer and shorter paths by fraction, with stable ties", () =>
        {
            var ranks = new List<BossRank>
            {
                BossRank.FromPath(3, 500, 1000), BossRank.FromPath(2, 75, 100),
                BossRank.FromPath(1, 150, 200), BossRank.FromPath(4, 225, 250)
            };
            ranks.Sort((left, right) => left.CompareTo(right, BossSortMode.TrackProgress));
            Check(ranks[0].Id == 4 && ranks[1].Id == 1 && ranks[2].Id == 2 && ranks[3].Id == 3);
            Check(BossRank.FromPath(1, 3, 0).Progress == 0);
            Check(BossRank.FromPath(1, float.NaN, 1).Progress == 0);
            Check(BossRank.FromPath(1, -5, 200).Progress == 0);
            Check(BossRank.FromPath(1, 210, 200).Progress == 1);
        });

        Expect("the visible leader can differ from the game's anchor even when collapsed or scrolled", () =>
        {
            var ids = new List<uint> { 8 };
            Check(!BossBarLayout.InsertAnchor(ids, 3, -1) && ids.Count == 1 && ids[0] == 8);
            ids.Clear();
            Check(BossBarLayout.InsertAnchor(ids, 3, -1) && ids[0] == 3);
            for (var skip = 0; skip <= 6; skip += 2)
            for (var anchor = 0; anchor < 12; anchor++)
            {
                ids.Clear();
                var cell = -1;
                for (var i = 0; i < 6; i++)
                {
                    var rank = BossBarLayout.RankAt(i, skip);
                    if (rank == anchor) cell = i;
                    else ids.Add((uint)rank);
                }
                Check(BossBarLayout.InsertAnchor(ids, (uint)anchor, cell) == (cell >= 0));
                Check(ids.Count == 6 && ids[0] == 0);
                for (var i = 1; i < 6; i++) Check(ids[i] == skip + i);
            }
        });

        Expect("repeated deaths keep the oldest survivor first in spawn order", () =>
        {
            var motion = new BossBarMotion();
            motion.Update(new() { 1, 2, 3, 4, 5, 6 }, 2, 0);
            motion.Update(new() { 2, 3, 4, 5, 6 }, 2, 1);
            Check(motion.Cell(3) < motion.Cell(4));
            motion.Update(new() { 3, 4, 5, 6 }, 2, 2);
            Check(motion.Position(3, 2) == new BossBarMotion.Point(0.5f, 0));
            Check(motion.Position(3, 3) == new BossBarMotion.Point(-0.5f, 0));
        });
    }
}
