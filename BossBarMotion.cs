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
    private Slide button;
    private int columns;

    internal Point Position(uint id, float now) => slides[id].At(now);
    internal float Visibility(uint id, float now)
    {
        var slide = slides[id];
        var priority = slide.Priority(now);
        var alpha = slide.Visibility(now);
        if (priority == 0 || alpha == 0) return alpha;

        // Protect stationary neighbours, then advancing bars, then yielding
        // ones. A new row waits for the previous occupant to leave its cell.
        // Compare actual positions, including interrupted and multi-row moves.
        var here = slide.At(now);
        foreach (var (otherId, other) in slides)
        {
            var otherPriority = other.Priority(now);
            if (otherPriority > priority || (otherPriority == priority && otherId >= id) ||
                other.Visibility(now) == 0) continue;
            var there = other.At(now);
            var separation = Math.Max(Math.Abs(here.X - there.X), Math.Abs(here.Row - there.Row));
            if (separation >= 1) continue;
            alpha = Math.Min(alpha, Slide.Ease((separation - 0.9f) / 0.1f));
            if (alpha == 0) break;
        }
        return alpha;
    }
    internal float ButtonOffset(float now) => button.At(now).X;
    internal int Cell(uint id) => lastOrder.IndexOf(id);

    internal void Reset()
    {
        lastOrder.Clear();
        slides.Clear();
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
        var hasSteadyOrAdvancingBar = false;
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
            hasSteadyOrAdvancingBar |= slide.Priority(now) <= 1;
        }
        // A newly arriving leader can push every survivor backwards. In that
        // case all existing bars fade together, so give the leader precedence.
        if (!hasSteadyOrAdvancingBar)
        {
            var leader = visible[0];
            next[leader] = next[leader] with { Arriving = false, Yield = false, Wrap = false };
        }
        (slides, next) = (next, slides);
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
