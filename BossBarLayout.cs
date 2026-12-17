using System.Collections.Generic;

namespace BossBarsPlus;

public enum BossSortMode
{
    SpawnOrder,
    TrackProgress,
    LowestHp,
    HighestHp
}

// Snapshot values once per scan so movement or damage cannot change the
// comparison while sorting. The native round-boss UI prefers the lowest ID.
internal readonly record struct BossRank(uint Id, float Progress = 0, int Health = 0)
{
    internal static BossRank FromPath(uint id, float distance, float length)
    {
        var fraction = length > 0 && float.IsFinite(length) && float.IsFinite(distance)
            ? System.Math.Clamp(distance / length, 0f, 1f) : 0f;
        return new BossRank(id, fraction);
    }

    internal int CompareTo(BossRank other, BossSortMode mode)
    {
        var result = mode switch
        {
            BossSortMode.TrackProgress => other.Progress.CompareTo(Progress),
            BossSortMode.LowestHp => Health.CompareTo(other.Health),
            BossSortMode.HighestHp => other.Health.CompareTo(Health),
            _ => 0
        };
        return result != 0 ? result : Id.CompareTo(other.Id);
    }

#if BOSS_BAR_DIAGNOSTICS
    internal string Describe(BossSortMode mode) => mode switch
    {
        BossSortMode.TrackProgress => System.FormattableString.Invariant($"{Id}={Progress * 100:F3}%"),
        BossSortMode.LowestHp or BossSortMode.HighestHp => $"{Id}={Health}HP",
        _ => Id.ToString()
    };
#endif
}

internal static class BossBarRoster
{
    // The old anchor is not in displayed. Its replacement keeps the position
    // of its former extra, whether the game or the mod switched targets.
    internal static int TakeCell<T>(List<T> displayed, T bar) where T : class
    {
        var cell = bar == null ? -1 : displayed.IndexOf(bar);
        if (cell >= 0) displayed.RemoveAt(cell);
        return cell;
    }

    // Only remove the candidate after native promotion succeeded.
    internal static T TakePrimary<T>(IEnumerable<uint> liveIds, Dictionary<uint, T> cached,
        List<T> displayed, System.Predicate<T> tryPromote, out int retainedCell) where T : class
    {
        retainedCell = 0;
        foreach (var id in liveIds)
        {
            if (!cached.TryGetValue(id, out var bar) || !tryPromote(bar)) continue;
            cached.Remove(id);
            retainedCell = TakeCell(displayed, bar);
            return bar;
        }
        return null;
    }
}

internal static class BossBarLayout
{
    public static float Opacity(int percent) => System.Math.Clamp(percent, 0, 100) / 100f;

    public static int Columns(float size, int count, float pitch, float spaceLeft, float spaceRight) =>
        size <= 0.75f && count >= 2 && pitch > 0 && spaceLeft >= pitch && spaceRight >= pitch ? 2 : 1;

    public static (int Column, int Row) Cell(int index, int columns) =>
        (index % columns, index / columns);

    // Keep rank one visible when scrolling the remaining rows.
    public static int RankAt(int cell, int skipped) => cell == 0 ? 0 : skipped + cell;

    // The game's BossUI supplies the layout origin, even when it isn't leading.
    // Keep it visible as a fallback only if the requested page is still empty.
    internal static bool InsertAnchor(List<uint> visible, uint id, int cell)
    {
        if (cell < 0 && visible.Count > 0) return false;
        visible.Insert(System.Math.Clamp(cell, 0, visible.Count), id);
        return true;
    }

    internal static int ScrollRange(bool expanded, int capacity, int lastStart) =>
        expanded && capacity > 0 ? lastStart : 0;

    public static (int Capacity, int Stride, int LastStart) Page(int extras, int rows, int columns)
    {
        var capacity = System.Math.Max(0, rows * columns - 1);
        // With just one free cell, advance one boss at a time to avoid skipping any.
        var stride = capacity < columns ? 1 : columns;
        var overflow = capacity == 0 ? 0 : System.Math.Max(0, extras - capacity);
        return (capacity, stride, (overflow + stride - 1) / stride);
    }

    // Measure the pivot-to-track distance again after native layout or animation changes.
    public static float Adjustment(float distance, float currentScale, float originalScale, float size) =>
        currentScale == 0 ? 0 : distance * (originalScale / currentScale) * (1 - size);
}

// Keep normal openings atomic, but never let a stalled prefab block healthy bars.
internal sealed class BossBarPageGate
{
    private const float MaxWaitSeconds = 0.35f;
    private float? waitingSince;

    internal bool Waiting { get; private set; }

    public bool CanShow(bool requested, int prepared, int required, float now)
    {
        if (!requested || required == 0 || prepared == required)
        {
            Reset();
            return requested && prepared > 0;
        }
        waitingSince ??= now;
        // Expire the old page even if every requested extra failed.
        Waiting = now - waitingSince.Value < MaxWaitSeconds;
        return !Waiting;
    }

    public void Reset()
    {
        waitingSince = null;
        Waiting = false;
    }
}
