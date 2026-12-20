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

// The button and bars follow the live HUD. Pagination uses the resting track
// position so sliding the HUD off screen does not create extra rows.
internal sealed class BossBarControlLayout
{
    internal const float ButtonRadius = 19;
    private const float ButtonGap = 14;
    private const float TrackWidth = 12;

    internal readonly record struct Placement(bool Open, float X, float Y, float Scale,
        float TrackX, float TrackY, float Width, float Height);

    private Placement? previous;
    private float? topInset;
    private float lastY = float.NaN;
    internal void Reset() => previous = null;

    internal int ExtraRows(float y, float minY, float maxY, float scale, float rowHeight, float step)
    {
        // The first sample can be taken partway through an entrance animation.
        // Accept a settled on-screen position, never an off-screen plateau.
        var half = rowHeight * 0.5f;
        if (y >= minY + half && y <= maxY - half && (!topInset.HasValue || lastY == y))
            topInset = (maxY - y) / scale;
        lastY = y;
        var inset = topInset * scale ?? half;
        var availableHeight = maxY - minY - inset - half - 16 * scale;
        return System.Math.Max(0, (int)System.Math.Floor(availableHeight / step));
    }

    internal bool TryPosition(bool open, int columns, float rightEdge, float y, float scale,
        float minX, float maxX, float step, int capacity, out Placement position)
    {
        position = default;
        if (scale <= 0) return false;
        var beside = capacity == 0 && columns == 2;
        var offset = beside ? ButtonRadius + 10 : 0;
        var rightMargin = 8 + System.Math.Max(ButtonRadius, offset + TrackWidth / 2);
        var left = minX + ButtonRadius * scale;
        var right = System.Math.Max(left, maxX - rightMargin * scale);
        var x = System.Math.Clamp(rightEdge + (ButtonRadius + ButtonGap) * scale, left, right);
        var trackY = beside ? y + step / 2 : y - System.Math.Max(step / 2, (ButtonRadius + 4) * scale);
        position = new Placement(open, x, y, scale, x + offset * scale, trackY,
            TrackWidth * scale, beside ? step : capacity * step);
        if (previous == position) return false;
        previous = position;
        return true;
    }
}

// Cold openings and page switches wait briefly for a complete page.
internal sealed class BossBarPageGate
{
    private const float MaxWaitSeconds = 0.35f;
    private float? deadline;

    internal bool Waiting { get; private set; }

    public bool CanShow(bool requested, int prepared, int required, float now, bool opening = false)
    {
        if (!requested || required == 0 || prepared == required)
        {
            Reset();
            return requested && prepared > 0;
        }
        // On a warm opening there is no previous grid to preserve. Keep this
        // deadline expired so each replacement can join as soon as it is safe.
        deadline ??= opening && prepared > 0 ? now : now + MaxWaitSeconds;
        Waiting = now < deadline.Value;
        return !Waiting;
    }

    public void Reset()
    {
        deadline = null;
        Waiting = false;
    }
}
