using System.Diagnostics;
using static System.FormattableString;

namespace BossBarsPlus;

#if BOSS_BAR_DIAGNOSTICS
// Created only for a toggle with diagnostics enabled. End() accounts for all
// work since the previous boundary. Skipped phases stay at zero.
internal sealed class BossBarToggleTiming
{
    internal enum Stage { Check, Scan, FindUi, Primary, Measure, Page, Layout, Park, Place }

    private readonly long[] ticks = new long[(int)Stage.Place + 1];
    private readonly long start;
    private long previous;
    private long resumeTicks;
    private int resumed;
    private readonly bool wasReady;

    public BossBarToggleTiming(bool wasReady)
    {
        this.wasReady = wasReady;
        previous = start = Stopwatch.GetTimestamp();
    }

    internal bool Discovery { get; set; }
    internal string Scan { get; set; } = "idle";

    internal void End(Stage stage)
    {
        var now = Stopwatch.GetTimestamp();
        ticks[(int)stage] = now - previous;
        previous = now;
    }

    // Resume is nested in Place. Subtract it so all reported phases add up.
    internal void RecordResume(long since)
    {
        resumeTicks += Stopwatch.GetTimestamp() - since;
        resumed++;
    }

    private static double Ms(long duration) => duration * 1000d / Stopwatch.Frequency;
    private double Elapsed(Stage stage) => Ms(ticks[(int)stage]);

    public override string ToString() =>
        Invariant($"hudMs={Ms(previous - start):F2} wasReady={wasReady} scan={Scan} discovery={Discovery}") +
        Invariant($" checkMs={Elapsed(Stage.Check):F2} scanMs={Elapsed(Stage.Scan):F2}") +
        Invariant($" findUiMs={Elapsed(Stage.FindUi):F2} primaryMs={Elapsed(Stage.Primary):F2}") +
        Invariant($" measureMs={Elapsed(Stage.Measure):F2} pageMs={Elapsed(Stage.Page):F2}") +
        Invariant($" layoutMs={Elapsed(Stage.Layout):F2} parkMs={Elapsed(Stage.Park):F2}") +
        Invariant($" resumed={resumed} resumeMs={Ms(resumeTicks):F2} placeMs={Ms(ticks[(int)Stage.Place] - resumeTicks):F2}");
}
#endif
