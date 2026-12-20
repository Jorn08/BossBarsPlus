using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;
using static System.FormattableString;
#if BOSS_BAR_DIAGNOSTICS
using Stage = BossBarsPlus.BossBarToggleTiming.Stage;
#endif

namespace BossBarsPlus;

// C# removes calls to unimplemented partial methods, including their arguments.
// Keep gameplay updates outside these calls.
public sealed partial class BossBarsPlusMod
{
    partial void TraceFrame(bool toggled);
    partial void TraceBeforeLayout();
    partial void TraceScan(bool urgent, bool due);
    partial void TraceAfterPrimary();
    partial void TraceAfterScan(bool discover);
    partial void TraceAfterFindUi();
    partial void TraceAfterMeasure();
    partial void TraceAfterPage();
    partial void TraceAfterLayout();
    partial void TraceAfterPark();
    partial void TracePromotion(NativeBossBar successor);
    partial void TraceOrder(bool changed, bool toggled, uint primaryId, int first);
    partial void TraceLayout(uint primaryId, int columns);
    partial void TraceHidden(string reason);
    partial void TraceEvent(string message);

#if BOSS_BAR_DIAGNOSTICS
    private readonly BossBarTrace trace = new();

    partial void TraceFrame(bool toggled)
    {
        BossBarTrace.Enabled = BossBarDiagnostics;
        trace.BeginFrame(toggled, grid.Ready);
    }

    partial void TraceBeforeLayout()
    {
        if (trace.ShouldSample) Snapshot("before");
    }

    partial void TraceScan(bool urgent, bool due)
    {
        if (BossBarTrace.Timing is not { } timing) return;
        timing.Scan = urgent ? "urgent" : scanDeferred ? "deferred" : due ? "scheduled" : "idle";
        timing.End(Stage.Check);
    }

    partial void TraceAfterPrimary() => BossBarTrace.Timing?.End(Stage.Primary);
    partial void TraceAfterScan(bool discover)
    {
        if (BossBarTrace.Timing is not { } timing) return;
        timing.Discovery = discover;
        timing.End(Stage.Scan);
    }

    partial void TraceAfterFindUi() => BossBarTrace.Timing?.End(Stage.FindUi);
    partial void TraceAfterMeasure() => BossBarTrace.Timing?.End(Stage.Measure);
    partial void TraceAfterPage() => BossBarTrace.Timing?.End(Stage.Page);
    partial void TraceAfterLayout() => BossBarTrace.Timing?.End(Stage.Layout);
    partial void TraceAfterPark()
    {
        if (BossBarTrace.Timing is not { } timing) return;
        timing.Retiring = grid.RetiringCount;
        timing.End(Stage.Park);
    }
    partial void TraceHidden(string reason) => trace.Hidden(reason);
    partial void TraceEvent(string message) => BossBarTrace.Event(message);

    partial void TracePromotion(NativeBossBar successor)
    {
        if (successor != null && BossBarTrace.TryReserve(important: true))
            BossBarTrace.WriteReserved($"promote from={listedPrimaryId} target={successor.TargetId} ui={successor.Ui.GetInstanceID()} retained={grid.Displayed.Count} cached={grid.Count} discoveryDeferred={scanDeferred}");
    }

    partial void TraceOrder(bool changed, bool toggled, uint primaryId, int first)
    {
        if (changed && !toggled && BossBarTrace.Enabled)
            trace.Order(roster.Active, motionIds, sortMode, primaryId, first);
    }

    partial void TraceLayout(uint primaryId, int columns)
    {
        if (BossBarTrace.Enabled && trace.Changed(new BossBarTrace.State(mainBar.GetInstanceID(),
                primaryId, motionIds[0], roster.Active.Count, expanded, grid.Ready, motionIds.Count - 1, columns,
                firstRow, BossBarSize, BossBarOpacity, controls.ToggleButton.GetInstanceID(),
                controls.ToggleButton.isActiveAndEnabled), grid.RetiringCount))
        {
            Snapshot("applied");
        }
    }

    private void Snapshot(string phase) => BossBarTrace.Snapshot(phase, controls, mainBar,
        fallbackBar?.VisibilityGroup ?? mainOpacity, grid.Cached, motion);
#endif
}

#if BOSS_BAR_DIAGNOSTICS
internal sealed class BossBarTrace
{
    internal readonly record struct State(int MainUi, uint Target, uint TimerOwner, int Bosses, bool Expanded,
        bool Ready, int Displayed, int Columns, int FirstRow, int Size, int Opacity, int Button, bool ButtonActive);

    private readonly Dictionary<uint, BossRank> ranks = new();
    private State? previous;
    private string hiddenReason;
    private int changedFrame = -1;
    private float? settingsChangedAt;
    internal static BossBarToggleTiming Timing { get; private set; }
    private (int Frame, State Layout, BossBarToggleTiming Timing)? lastToggle;
    private static readonly BossBarLogBudget Budget = new();
    internal static bool Enabled { get; set; }

    internal static bool TryReserve(bool important = false) =>
        Enabled && Budget.TryReserve(Time.unscaledTime, important);

    internal static void WriteReserved(string message) =>
        MelonLogger.Msg(Invariant($"[BB+] f={Time.frameCount} t={Time.unscaledTime:F3} {message}"));

    internal static void Event(string message, bool important = false)
    {
        if (TryReserve(important)) WriteReserved(message);
    }

    // Keep console I/O and renderer queries off the frame that reveals the grid.
    // Report the HUD work separately from Unity's next frame interval.
    internal void BeginFrame(bool toggled, bool wasReady)
    {
        if (lastToggle is { } result && TryReserve(important: true))
        {
            var state = result.Layout;
            WriteReserved(Invariant($"click expanded={state.Expanded} appliedFrame={result.Frame} bosses={state.Bosses} displayed={state.Displayed} ready={state.Ready} columns={state.Columns} anchor={state.Target} timerOwner={state.TimerOwner} {result.Timing} nextDeltaMs={Time.unscaledDeltaTime * 1000:F2}"));
        }
        lastToggle = null;
        Timing = toggled && Enabled ? new BossBarToggleTiming(wasReady) : null;
        if (toggled) changedFrame = -1;
    }

    internal void Hidden(string reason)
    {
        Timing = null;
        if (reason != hiddenReason) Event($"hide reason={reason}");
        previous = null;
        settingsChangedAt = null;
        hiddenReason = reason;
        changedFrame = -1;
    }

    internal bool Changed(State state, int retiring)
    {
        if (!Enabled) return false;
        if (Timing != null)
        {
            Timing.End(Stage.Place);
            lastToggle = (Time.frameCount, state, Timing);
            Timing = null;
            previous = state;
            hiddenReason = null;
            settingsChangedAt = null;
            return false;
        }
        // A slider can change every frame. Record one complete sample after
        // settling, leaving room in the log for actual lifecycle events.
        if (previous is { } last && (last with { Size = state.Size, Opacity = state.Opacity }) == state)
        {
            if (last != state)
            {
                previous = state;
                settingsChangedAt = Time.unscaledTime;
                changedFrame = -1;
            }
            if (!settingsChangedAt.HasValue || Time.unscaledTime - settingsChangedAt.Value < 0.15f)
                return false;
        }
        settingsChangedAt = null;
        previous = state;
        hiddenReason = null;
        changedFrame = Time.frameCount;
        Event($"layout {state} retiring={retiring}", important: true);
        return true;
    }

    // Sample before LateUpdate writes anything, so external changes survive in the log.
    internal bool ShouldSample => Enabled && changedFrame >= 0 &&
        Time.frameCount - changedFrame is 1 or 3 or 12 or 30;

    internal void Order(List<(Bloon Boss, BossRank Rank)> roster, List<uint> ids, BossSortMode mode,
        uint primaryId, int skipped)
    {
        if (!TryReserve()) return;
        ranks.Clear();
        foreach (var entry in roster) ranks[entry.Rank.Id] = entry.Rank;
        var order = ids.Select(id => ranks.TryGetValue(id, out var rank) ? rank.Describe(mode) : $"{id}=?");
        WriteReserved($"sort mode={mode} order={string.Join(",", order)} anchor={primaryId} skipped={skipped}");
    }

    internal static string Group(CanvasGroup group) => group
        ? Invariant($"{group.GetInstanceID()}/alpha={group.alpha:F2}/enabled={group.enabled}/blocks={group.blocksRaycasts}")
        : "none";

    internal static void Snapshot(string phase, BossBarControls controls, BossUI main,
        CanvasGroup mainGroup, IEnumerable<NativeBossBar> extras, BossBarMotion motion)
    {
        if (!TryReserve()) return;
        if (controls is not { IsAlive: true })
        {
            WriteReserved($"{phase} controls missing or destroyed");
            return;
        }
        try
        {
            var button = controls.ToggleButton;
            WriteReserved(button && button.targetGraphic
                ? $"{phase} canvas={controls.Canvas.GetInstanceID()} button={button.GetInstanceID()} active={button.isActiveAndEnabled} interactable={button.IsInteractable()} raycast={button.targetGraphic.raycastTarget} {GraphicInfo(controls, button.targetGraphic)}"
                : $"{phase} button missing");
            if (!TryReserve()) return;
            Bar(phase, controls, "main", main, mainGroup);
            // A replacement can change the layout twice in consecutive frames.
            // Bound renderer calls per snapshot even with a full page.
            var sampled = 0;
            foreach (var bar in extras)
            {
                if (sampled++ >= 3) break;
                if (!TryReserve()) break;
                var cell = motion.Cell(bar.TargetId);
                Bar(phase, controls, Invariant($"extra={bar.TargetId} cell={cell} requested={bar.RequestedAlpha:F2}"), bar.Ui, bar.VisibilityGroup);
            }
        }
        catch (Exception error)
        {
            Event($"snapshot unavailable: {error.Message}");
        }
    }

    private static void Bar(string phase, BossBarControls controls, string role, BossUI ui, CanvasGroup group)
    {
        if (!ui || !ui.hpBarImg)
        {
            WriteReserved($"{phase} {role} waiting for UI or HP image");
            return;
        }
        WriteReserved(Invariant($"{phase} {role} ui={ui.GetInstanceID()} nativeBoss={ui.shownBossId.Raw} active={ui.hpBarImg.isActiveAndEnabled} countdown={ui.showingNoBossUI} scale={ui.transform.localScale.x:F2} group={Group(group)} {GraphicInfo(controls, ui.hpBarImg)}"));
    }

    private static string GraphicInfo(BossBarControls controls, Graphic graphic)
    {
        var center = controls.CenterOf(graphic.rectTransform);
        var position = Invariant($"center=({center.x:F1},{center.y:F1})");
        try
        {
            var renderer = graphic.canvasRenderer;
            return Invariant($"{position} inheritedAlpha={renderer.GetInheritedAlpha():F2} rendererAlpha={renderer.GetAlpha():F2} culled={renderer.cull}");
        }
        catch (Exception error)
        {
            return $"{position} renderer unavailable ({error.GetType().Name})";
        }
    }
}
#endif
