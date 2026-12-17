using System;
using System.Runtime.CompilerServices;
using static TestSuite;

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
