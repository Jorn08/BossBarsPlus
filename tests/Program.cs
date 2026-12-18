using System;
using System.Runtime.CompilerServices;
using static TestSuite;

Expect("fallback skips a factory leader absent from the bridge", ExpansionRegression.MissingFirstTarget);
Expect("a bridge-confirmed boss survives scans before factory registration", ExpansionRegression.BridgeBeforeFactory);
Expect("a new bar retains a heal during its first transparent frame", ExpansionRegression.HealDuringArrival);
Expect("direct HP gains across transparent frames play once", ExpansionRegression.DirectHealDuringArrival);
Expect("a reused ID keeps its new target while the factory lags", ExpansionRegression.ReusedIdBehindFactory);
Expect("a stale leader yields its rank without repeated scans and can return", ExpansionRegression.StaleLeader);
Expect("controls prefer the outer input canvas and fall back to the nested canvas", ExpansionRegression.InteractiveCanvas);
Expect("a reused ID replaces the old bar once despite duplicate notifications", ExpansionRegression.ReusedId);
Expect("a late original UI stays independent of loads and regains opacity at victory", ExpansionRegression.NativeReplacement);
Expect("only visible mod-owned bars override healing", ExpansionRegression.NativeHeals);
Expect("HP and track leaders update from cached bosses without a full scan", ExpansionRegression.CachedLeaderChanges);
Expect("only boss changes and recovery trigger roster discovery", ExpansionRegression.RosterRefresh);
Expect("one click reveals all eight preloaded extras and supports repeated toggles",
    () => ExpansionRegression.Run(existingGroup: false, clickWhileLoading: false, sorted: false));
Expect("an early click with existing visibility groups reveals the full page",
    () => ExpansionRegression.Run(existingGroup: true, clickWhileLoading: true, sorted: false));
Expect("a resumed HP leader never displays the 15-round countdown",
    () => ExpansionRegression.Run(existingGroup: false, clickWhileLoading: false, sorted: true));
Expect("prepared toggles skip renderer snapshots and redundant position writes",
    () => ExpansionRegression.Run(existingGroup: false, clickWhileLoading: false, sorted: false, diagnostics: true));
Expect("opening on a replacement's first ready frame defers the map scan",
    () => ExpansionRegression.ToggleAfterReplacement(opening: true));
Expect("closing on a replacement's first ready frame defers the map scan",
    () => ExpansionRegression.ToggleAfterReplacement(opening: false));

Expect("sorting on collapse immediately switches to the correct cached HP leader", ExpansionRegression.SortOnCollapse);
Expect("ending a match between staging and callback leaves no extra bar", ExpansionRegression.EndDuringLoad);
Expect("a full page stays visible while switching to an off-page anchor", ExpansionRegression.SortWithOffPageAnchor);
Expect("an inactive HP image cannot leave a partial row visible", ExpansionRegression.InactiveHpDuringWait);
Expect("opening on primary death promotes a parked survivor without reloading", ExpansionRegression.PromoteOnDeath);
Expect("scrolling keeps the old page until the last two bars are ready", ExpansionRegression.ScrollLastPage);
Expect("an unknown iterator never starts or exposes a placeholder, and restart resets compatibility", ExpansionRegression.UnknownLoader);
Expect("the first frame hides and identifies a clone with a valid native target", ExpansionRegression.FirstFrame);
Expect("invalid handles cannot accumulate coroutines across repeated timeouts", ExpansionRegression.InvalidLoads);
Expect("restart cancels staged loads before the same game reuses boss IDs", ExpansionRegression.RestartDuringLoad);
Expect("a positive-HP boss missing from the bridge cannot trigger repeated loads", ExpansionRegression.StaleBoss);
Expect("early spawn notifications get one bounded second scan", ExpansionRegression.EarlySpawn);
Expect("HP appearing after both scans activates the boss without another map scan", () => ExpansionRegression.DelayedSpawn(true));
Expect("late bridge registration after both scans activates the boss", () => ExpansionRegression.DelayedSpawn(false));
Expect("a spawn before the first HUD frame expires if it never registers", ExpansionRegression.ExpiredSpawn);
Expect("zero opacity discards hidden heals and resumes from current HP", ExpansionRegression.HiddenHeals);
Expect("an unreadable Current still releases the stored operation", ExpansionRegression.BrokenCurrent);
Expect("a new native target gets an immediate scan and respects HP sorting before registration", ExpansionRegression.NewNativeTarget);
Expect("a heal followed by damage survives a temporary fade exactly once", ExpansionRegression.HealDuringCrossing);
Expect("cancelled pending handles release on completion without further polling", ExpansionRegression.HeldLoads);

SortingTests.Run();
MotionTests.Run();
PagingTests.Run();
LoadingTests.Run();
VisibilityTests.Run();

internal static class TestSuite
{
    internal static void Expect(string title, Action run)
    {
        try
        {
            run();
            Console.WriteLine($"PASS: {title}");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"FAIL: {title}", ex);
        }
    }

    internal static void Check(bool condition, [CallerArgumentExpression("condition")] string expression = null)
    {
        if (!condition) throw new InvalidOperationException($"Failed assertion: {expression}");
    }
}
