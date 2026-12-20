using System;
using System.Collections.Generic;

namespace BossBarsPlus;

// Coordinates are measured from the unshifted main bar in column and row units.
// This keeps the animation independent of resolution, scale and native HUD motion.
internal sealed class BossBarMotion
{
    internal const float Duration = 0.22f;
    internal readonly record struct Point(float X, float Row);

    private readonly record struct Slide(Point From, Point To, float Start,
        bool Yield = false, bool Wrap = false, bool Arriving = false)
    {
        // While two ranks cross, keep the advancing bar readable. The bar
        // giving way fades out and back in at the user's configured opacity.
        internal float Visibility(float now)
        {
            if ((!Yield && !Wrap) || now >= Start + Duration) return 1f;
            var distanceFromMiddle = Math.Abs(2f * (now - Start) / Duration - 1f);
            return Ease(Wrap ? (distanceFromMiddle - 0.68f) / 0.32f : distanceFromMiddle);
        }

        internal Point At(float now)
        {
            if (From == To || now >= Start + Duration) return To;
            var t = (now - Start) / Duration;
            var progress = Ease(t);
            return new Point(From.X + (To.X - From.X) * progress, From.Row + (To.Row - From.Row) * progress);
        }

        internal int Priority(float now)
        {
            if (now >= Start + Duration) return 0;
            if (Arriving) return 3;
            if (From == To) return 0;
            return Yield || Wrap ? 2 : 1;
        }

        internal static float Ease(float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return t * t * (3 - 2 * t);
        }
    }

    private readonly List<uint> lastOrder = new();
    private Dictionary<uint, Slide> slides = new();
    private Dictionary<uint, Slide> next = new();
    private readonly List<(uint Id, int Priority, Point Position)> obstacles = new();
    private float sampledAt = float.NaN;
    private Slide button, leader;
    private int columns;

    internal Point Position(uint id, float now) => slides[id].At(now);
    internal float Visibility(uint id, float now) => Sample(id, now).Alpha;

    internal (Point Position, float Alpha) Sample(uint id, float now)
    {
        var slide = slides[id];
        var here = slide.At(now);
        // The first bar carries the native timer. Even a stationary row must
        // yield to it, but never needs to check the rest of the grid.
        if (id == lastOrder[0]) return (here, 1);
        var priority = slide.Priority(now);
        if (priority == 0)
            return (here, leader.Priority(now) == 0 ? 1 : Clearance(here, leader.At(now)));
        var alpha = slide.Visibility(now);
        if (alpha == 0) return (here, 0);

        // Only moving rows need collision checks. Sample their neighbours once
        // per frame, even when a large part of the grid changes rank together.
        if (sampledAt != now)
        {
            obstacles.Clear();
            obstacles.Add((lastOrder[0], -1, leader.At(now)));
            foreach (var (otherId, other) in slides)
                if (otherId != lastOrder[0] && other.Visibility(now) != 0)
                    obstacles.Add((otherId, other.Priority(now), other.At(now)));
            sampledAt = now;
        }

        // After the leader, protect stationary neighbours, then advancing bars,
        // then yielding ones. New arrivals wait for an unoccupied cell.
        // Compare actual positions, including interrupted and multi-row moves.
        foreach (var (otherId, otherPriority, there) in obstacles)
        {
            if (otherPriority > priority || (otherPriority == priority && otherId >= id)) continue;
            alpha = Math.Min(alpha, Clearance(here, there));
            if (alpha == 0) break;
        }
        return (here, alpha);
    }

    private static float Clearance(Point here, Point there)
    {
        var separation = Math.Max(Math.Abs(here.X - there.X), Math.Abs(here.Row - there.Row));
        return separation >= 1 ? 1 : Slide.Ease((separation - 0.9f) / 0.1f);
    }

    internal float ButtonOffset(float now) => button.At(now).X;
    internal int Cell(uint id) => lastOrder.IndexOf(id);

    internal void Reset()
    {
        lastOrder.Clear();
        slides.Clear();
        sampledAt = float.NaN;
        button = default;
        columns = 0;
    }

    internal bool Update(List<uint> visible, int width, float now)
    {
        if (visible.Count == 0)
        {
            Reset();
            return false;
        }
        if (width == columns && visible.Count == lastOrder.Count)
        {
            var i = 0;
            while (i < visible.Count && visible[i] == lastOrder[i]) i++;
            if (i == visible.Count) return false;
        }

        // All sort modes use the same reading order, even after a death.
        var animate = columns == width || visible.Count == 1;
        var center = width == 2 ? 0.5f : 0f;
        button = Transition(button, new Point(center, 0), now, animate);
        next.Clear();
        for (var slot = 0; slot < visible.Count; slot++)
        {
            var id = visible[slot];
            var (col, row) = BossBarLayout.Cell(slot, width);
            var to = new Point(col - center, row);
            if (!slides.TryGetValue(id, out var previous))
            {
                next[id] = new Slide(to, to, now, Arriving: animate && lastOrder.Count > 0);
                continue;
            }

            var slide = Transition(previous, to, now, animate);
            if (animate && previous.To != to && slide.From != to && width == columns)
            {
                var oldSlot = Cell(id);
                // When a row closes up, the left bar crosses into the previous
                // row. Fade it while crossing the neighbours sliding left.
                var wrap = visible.Count < lastOrder.Count && width == 2 &&
                           oldSlot > slot && oldSlot % 2 == 0 && col == 1;
                slide = slide with { Yield = oldSlot < slot, Wrap = wrap };
            }
            next[id] = slide;
        }
        leader = next[visible[0]];
        (slides, next) = (next, slides);
        sampledAt = float.NaN;
        lastOrder.Clear();
        lastOrder.AddRange(visible);
        columns = width;
        return true;
    }

    private static Slide Transition(Slide previous, Point to, float now, bool animate)
    {
        if (previous.To == to) return previous;
        return new Slide(animate ? previous.At(now) : to, to, now);
    }
}
