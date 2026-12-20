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
Expect("opening during mass deaths shows ready bars and adds each safe replacement", ExpansionRegression.OpenDuringDeaths);
Expect("scrolling during a partial opening keeps the sorted leader and previous page", ExpansionRegression.ScrollDuringOpening);

Expect("sorting on collapse immediately switches to the correct cached HP leader", ExpansionRegression.SortOnCollapse);
Expect("collapse skips a full scan when the first extra dies", () => ExpansionRegression.DeathOnCollapse(false));
Expect("collapse replaces a dead sorted leader before the deferred scan", () => ExpansionRegression.DeathOnCollapse(true));
Expect("collapse during a page switch spreads disposal across frames", () => ExpansionRegression.CollapseDuringScroll(false));
Expect("reopening reclaims retiring bars before disposal", () => ExpansionRegression.CollapseDuringScroll(true));
Expect("restart clears retiring bars and pending callbacks", ExpansionRegression.RestartDuringDisposal);
Expect("native timers follow the sorted leader on toggles, overtakes and reset", () => ExpansionRegression.LeaderTimer(false));
Expect("fallback timers follow the sorted leader on toggles, overtakes and promotion", () => ExpansionRegression.LeaderTimer(true));
Expect("scrolling the primary off screen keeps one timer on the pinned leader", ExpansionRegression.ScrollTimer);
Expect("control positioning follows the viewport, scale and column count without repeated writes", ExpansionRegression.ControlPosition);
Expect("the timer stays visible throughout a crossing with a stationary middle bar", ExpansionRegression.CrossingTimer);
Expect("ending a match between staging and callback leaves no extra bar", ExpansionRegression.EndDuringLoad);
Expect("a full page stays visible while switching to an off-page anchor", ExpansionRegression.SortWithOffPageAnchor);
Expect("an inactive HP image cannot leave a partial row visible", ExpansionRegression.InactiveHpDuringWait);
Expect("opening on primary death promotes a parked survivor without reloading", ExpansionRegression.PromoteOnDeath);
Expect("primary death on opening defers discovery until after promotion", () => ExpansionRegression.PromoteBeforeScan(true));
Expect("primary death without a click defers discovery only one frame", () => ExpansionRegression.PromoteBeforeScan(false));
Expect("failed promotion still discovers a new boss on the death frame", ExpansionRegression.DiscoverAfterFailedPromotion);
Expect("a known native successor takes over before the pending scan", ExpansionRegression.KnownNativeSuccessor);
Expect("an inactive native successor keeps surviving rows ready for the first usable frame", ExpansionRegression.InactiveNativeSuccessor);
Expect("a scrolled leader death moves the timer to the next ranked boss immediately", ExpansionRegression.ScrolledLeaderDeath);
Expect("a promotion resume is counted alongside the other rows on expansion", ExpansionRegression.PromotionResume);
Expect("large scroll releases at most four prepared bars per frame", () => ExpansionRegression.LargeScroll(false));
Expect("reversing a large scroll reclaims parked survivors", () => ExpansionRegression.LargeScroll(true));
Expect("slow scroll spreads disposal even if page loading times out", ExpansionRegression.SlowScroll);
Expect("scrolling waits for new rows and reuses adjacent rows immediately", ExpansionRegression.ScrollLastPage);
Expect("two promotions preserve scroll position up to the new last row", ExpansionRegression.ScrolledPromotions);
Expect("native HUD motion leaves a hidden page of 42 bosses loaded", ExpansionRegression.HiddenPageMotion);
Expect("only adjacent rows stay parked and reused IDs get fresh native bars", ExpansionRegression.ScrollCacheBounds);
Expect("hidden bars recover on the first frame without new target lookups", ExpansionRegression.ParkedWork);
Expect("transparent parked bars immediately reject stray input and stop native updates", ExpansionRegression.ParkedInput);
Expect("parked scroll neighbours also recover before the next refresh", ExpansionRegression.ParkedScrollRow);
Expect("a settled visible page drops a lost bridge target before the next refresh", ExpansionRegression.VisibleTargetLost);
Expect("a full page reuses validated targets during resume and reads fresh HP on the click", ExpansionRegression.ResumeWork);
Expect("a cached target must still be a boss during the native update", ExpansionRegression.ResumeModelChange);
Expect("a failed leader resume keeps the collapsed timer and bar visible", () => ExpansionRegression.ResumeLeader(false));
Expect("a failed leader resume transfers the timer on the opening frame", () => ExpansionRegression.ResumeLeader(true));
Expect("two failed resumes pass the timer to the first healthy extra in the same frame", ExpansionRegression.ResumeNextExtra);
Expect("resuming rechecks the native HP image and repairs the countdown", ExpansionRegression.ResumeTrack);
Expect("reused heal tracking forgets parked gains and removes its subscription on reset", ExpansionRegression.ResumeHeals);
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
