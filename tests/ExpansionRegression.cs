using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BossBarsPlus;
using static TestSuite;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using MelonLoader;
using UnityEngine;

internal static class ExpansionRegression
{
    private sealed class Match : IDisposable
    {
        private readonly BossBarsPlusMod mod = new();
        public readonly InGame Game;
        public readonly BossUI Main;

        public Match(uint count, bool diagnostics, bool existingGroup = false)
        {
            Game = InGame.instance = new InGame { PreexistingGroup = existingGroup };
            for (uint id = 1; id <= count; id++) Game.bridge.Bosses.Add(new() { Id = new(id) });
            Main = BossUI.Original = new BossUI { TargetBloon = Game.bridge.Bosses[0] };
            Main.hpBarImg.transform = Main.transform;
            Main.noBossObj.SetActive(false);
            BossBarsPlusMod.BossBarSize.Value = 60;
            BossBarsPlusMod.BossBarOpacity.Value = 70;
#if BOSS_BAR_DIAGNOSTICS
            BossBarsPlusMod.BossBarDiagnostics.Value = diagnostics;
#endif
            MelonLogger.Warnings.Clear();
            MelonLogger.Messages.Clear();
            UnityEngine.UI.Renderer.Reads = 0;
        }

        public void Step(float seconds = 1f / 60)
        {
            Time.frameCount++;
            Time.unscaledTime += seconds;
            Time.unscaledDeltaTime = seconds;
            while (Game.Callbacks.TryDequeue(out var complete)) complete();
            foreach (var ui in Game.Spawned)
                if (ui.gameObject && ui.enabled) ui.Update();
            mod.OnLateUpdate();
#if !BOSS_BAR_DIAGNOSTICS
            Check(MelonLogger.Messages.Count == 0 && UnityEngine.UI.Renderer.Reads == 0);
#endif
            if (MelonLogger.Warnings.Count > 0) throw new Exception(MelonLogger.Warnings[0]);
            Check(BossBarControls.Current.ToggleButton.isActiveAndEnabled);
        }

        public void Dispose()
        {
            mod.OnMatchEnd();
            BossBarsPlusMod.BossBarSize.Value = BossBarsPlusMod.BossBarOpacity.Value = 100;
            BossBarsPlusMod.BossBarSorting.Value = BossSortMode.SpawnOrder;
#if BOSS_BAR_DIAGNOSTICS
            BossBarsPlusMod.BossBarDiagnostics.Value = false;
#endif
        }
    }

    private static bool Visible(BossUI ui) =>
        ui.gameObject && ui.gameObject.GetComponent<CanvasGroup>().alpha > 0;

    public static void SortWithOffPageAnchor()
    {
        using var match = new Match(26, diagnostics: false);
        var game = match.Game;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        game.bridge.Bosses[0].Health = game.bridge.Bosses[1].Health = 30000;
        for (int i = 0; i < 16; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        Check(!Visible(match.Main) && game.Spawned.Count(Visible) == 24);

        // Bosses 3–26 already fill the page. The new page needs boss 2 to load.
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.SpawnOrder;
        match.Step();
        Check(game.Callbacks.Count == 1);
        Check(!Visible(match.Main) && game.Spawned.Count(Visible) == 24);
        match.Step();
        Check(!Visible(match.Main) && game.Spawned.Count(Visible) == 24);
        match.Step();
        match.Step(0.3f);
        Check(Visible(match.Main) && game.Spawned.Count(Visible) == 23);
        Check(Visible(game.Spawned[^1]));
        Check(!game.Spawned[22].gameObject && !game.Spawned[23].gameObject);
    }

    public static void InactiveHpDuringWait()
    {
        using var match = new Match(4, diagnostics: false);
        for (int i = 0; i < 6; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        var rows = match.Game.Spawned;
        Check(rows.Count(Visible) == 3);
        rows[2].hpBarImg.enabled = false;
        match.Step();
        Check(!Visible(rows[2]));
        Check(Visible(match.Main) && rows.Count(Visible) == 2);
        rows[2].hpBarImg.enabled = true;
        match.Step();
        match.Step(0.3f);
        Check(rows.Count(Visible) == 3 && rows.Count == 3);
    }

    public static void HeldLoads()
    {
        var match = new Match(3, diagnostics: false);
        var game = match.Game;
        game.HoldLoads = true;
        using (match) match.Step();
        Check(game.Handles.Count == 2);
        var polls = game.Handles.Sum(handle => handle.Polls);
        for (int i = 0; i < 100; i++) NativeBossBar.ObserveLoads();
        Check(game.Handles.Sum(handle => handle.Polls) == polls);
        Check(game.Handles.All(handle => handle.ReleasesOnCompletion == 1));

        // Even a stale game callback racing cancellation cannot adopt a bar.
        foreach (var handle in game.Handles) handle.Complete = true;
        while (game.Callbacks.TryDequeue(out var complete)) complete();
        Check(game.Spawned.TrueForAll(ui => !ui.gameObject));
    }

    public static void PromoteOnDeath()
    {
        using var match = new Match(4, diagnostics: false);
        var game = match.Game;
        for (int i = 0; i < 6; i++) match.Step();
        // Simulate the target normally supplied by the TargetBloon Harmony patch.
        var promoted = game.Spawned[0];
        promoted.TargetBloon = game.bridge.Bosses[1];
        game.bridge.Bosses[0].Health = 0;
        var scans = game.Scans;
        BossBarControls.Current.Click();
        match.Step();
        Check(game.Scans == scans + 1);
        Check(promoted.gameObject.name == "Boss Bars+ - Main bar");
        Check(promoted.enabled && !promoted.noBossObj.activeSelf);
        Check(game.Spawned.Count == 3 && game.Spawned.All(Visible));
        BossBarControls.Current.Click();
        match.Step();
        Check(Visible(promoted) && game.Spawned.Count(Visible) == 1);
    }

    public static void ScrollLastPage()
    {
        using var match = new Match(26, diagnostics: false);
        var rows = match.Game.Spawned;
        for (int i = 0; i < 16; i++) match.Step();
        var controls = BossBarControls.Current;
        controls.Click();
        match.Step();
        Check(controls.LastStart == 1 && controls.Start == 0);
        controls.Scroll(0);
        match.Step();
        Check(controls.Start == 1 && match.Game.Callbacks.Count == 2);
        Check(Visible(match.Main) && rows.Count(Visible) == 23);
        match.Step();
        match.Step();
        Check(rows.Count == 25 && !rows[0].gameObject && !rows[1].gameObject);
        Check(Visible(match.Main) && rows.Skip(2).All(Visible));
        controls.Click();
        match.Step();
        Check(controls.LastStart == 0 && rows.Count(Visible) == 0);
    }

    public static void EndDuringLoad()
    {
        var match = new Match(3, diagnostics: false);
        var game = match.Game;
        using (match)
        {
            match.Step();
            Check(game.Callbacks.Count == 2);
            Check(game.Spawned.TrueForAll(ui => ui.gameObject.GetComponent<CanvasGroup>().alpha == 0));
        }

        Check(game.Spawned.TrueForAll(ui => !ui.gameObject && !ui.gameObject.activeSelf));
        while (game.Callbacks.TryDequeue(out var complete)) complete();
        Check(game.Spawned.TrueForAll(ui => !ui.gameObject && !NativeBossBar.IsOwned(ui)));
        Check(match.Main.gameObject && match.Main.gameObject.activeSelf);
        Check(MelonLogger.Warnings.Count == 0);
    }

    public static void SortOnCollapse()
    {
        using var match = new Match(3, diagnostics: true);
        var game = match.Game;
        game.bridge.Bosses[1].Health = 100;
        for (int i = 0; i < 6; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        var scans = game.Scans;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        BossBarControls.Current.Click();
        match.Step(0.21f);
        Check(game.Scans == scans + 1);
        Check(game.Spawned.Count == 2);
        Check(match.Main.gameObject.GetComponent<CanvasGroup>().alpha == 0);
        Check(game.Spawned[0].gameObject.GetComponent<CanvasGroup>().alpha == 0.7f);
        Check(game.Spawned[1].gameObject.GetComponent<CanvasGroup>().alpha == 0);
        match.Step();
#if BOSS_BAR_DIAGNOSTICS
        Check(MelonLogger.Messages.Any(line => line.Contains("click expanded=False") && line.Contains("scan=urgent")));
#endif
    }

#if BOSS_BAR_DIAGNOSTICS
    private static void CheckTiming(string line, int resumed)
    {
        var fields = line.Split(' ').Where(part => part.Contains('='))
            .Select(part => part.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]);
        double Ms(string name) => double.Parse(fields[name + "Ms"], CultureInfo.InvariantCulture);
        var stages = new[] { "check", "scan", "findUi", "primary", "measure", "page", "layout", "park", "resume", "place" };
        Check(stages.All(stage => Ms(stage) >= 0));
        Check(Math.Abs(stages.Sum(Ms) - Ms("hud")) <= 0.056); // Eleven values rounded to 0.01 ms.
        Check(int.Parse(fields["resumed"]) == resumed);
    }
#endif

    // At low FPS the next scan can fall exactly on the frame that a replacement
    // becomes ready. Reproduce this for both directions of the blue button.
    public static void ToggleAfterReplacement(bool opening)
    {
        using var match = new Match(40, diagnostics: true);
        var game = match.Game;
        for (int i = 0; i < 16; i++) match.Step(0.016f);
        var click = BossBarControls.Current.Click;
        if (!opening)
        {
            click();
            match.Step(0.016f);
        }
        MelonLogger.Messages.Clear();
        game.bridge.Bosses[1].Health = 0;
        match.Step(0.21f); // Request the next boss beyond the full page.
        Check(MelonLogger.Messages.Count(line => line.Contains("applied extra=")) <= 3);
        if (game.Callbacks.Count != 1) throw new Exception("Expected exactly one replacement");
        match.Step(0.09f); // Attached but not yet eligible for display.
        MelonLogger.Messages.Clear();
        var scans = game.Scans;
        click();
        match.Step(0.12f);
        if (game.Scans != scans) throw new Exception("A replacement forced a full scan on the click frame");
        var visible = game.Spawned.FindAll(Visible);
        if (visible.Count != (opening ? 23 : 0)) throw new Exception($"Unexpected extra count {visible.Count}");
        match.Step(0.01f);
        if (game.Scans != scans + 1) throw new Exception("Missed the deferred scan");
#if BOSS_BAR_DIAGNOSTICS
        var summary = MelonLogger.Messages.Find(line => line.Contains("click expanded="));
        if (summary == null || !summary.Contains("wasReady=False") || !summary.Contains("scan=deferred") ||
            !summary.Contains("ready=True")) throw new Exception($"Missing replacement timing: {summary}");
#endif
    }

    // Reproduce the nine-boss session at 60% size and 70% opacity. The eight
    // extra BossUIs finish asynchronously, two per frame while collapsed.
    public static void Run(bool existingGroup, bool clickWhileLoading, bool sorted, bool diagnostics = false)
    {
        using var match = new Match(9, diagnostics, existingGroup);
        var game = match.Game;
        game.bridge.Bosses[1].Health = 14000;
        BossBarsPlusMod.BossBarSorting.Value = sorted ? BossSortMode.LowestHp : BossSortMode.SpawnOrder;

        int Frame()
        {
            match.Step();
            var positions = new HashSet<Vector3>();
            void Inspect(BossUI ui)
            {
                if (!ui.gameObject || !ui.gameObject.activeSelf) throw new Exception("Unexpected UI disposal");
                var group = ui.gameObject.GetComponent<CanvasGroup>();
                if (!group || !group.enabled) throw new Exception("Missing visibility group");
                if (group.alpha == 0) return;
                if (ui.noBossObj.activeSelf) throw new Exception("Visible 15-round placeholder");
                if (!ui.enabled || group.alpha != 0.7f) throw new Exception("Wrong visibility after click");
                if (!positions.Add(ui.transform.position)) throw new Exception("Duplicate grid cell");
            }
            Inspect(match.Main);
            foreach (var ui in game.Spawned) Inspect(ui);
            return positions.Count;
        }

        if (Frame() != 1) throw new Exception("Initial page was visible");
        var button = BossBarControls.Current.Click;
        if (clickWhileLoading) button();
        for (int i = 0; i < 10; i++)
        {
            var count = Frame();
            if (count != 1 && (!clickWhileLoading || count != 9)) throw new Exception($"Unexpected grid: {count}");
        }
        MelonLogger.Messages.Clear();
        UnityEngine.UI.Renderer.Reads = 0;
        var scans = game.Scans;
        if (diagnostics) Time.unscaledTime += 0.21f; // Make a routine scan due on the opening frame.
        if (!clickWhileLoading) button();
        for (int cycle = 0; cycle < 3; cycle++)
        {
            if (Frame() != 9) throw new Exception("Click did not reveal eight extra bars");
            if (game.Spawned.Count != 8) throw new Exception("Click recreated the cache");
            if (diagnostics && cycle == 0 && MelonLogger.Messages.Count != 0)
                throw new Exception($"Opening wrote {MelonLogger.Messages.Count} synchronous log messages");
            if (diagnostics && cycle == 0 && game.Scans != scans)
                throw new Exception("A warm toggle ran the scheduled map scan");
            if (diagnostics && cycle > 0 && RectTransform.PositionWrites != 0)
                throw new Exception("Reopening rewrote unchanged positions");
            RectTransform.PositionWrites = 0;
            button();
            if (Frame() != 1) throw new Exception("Click did not collapse to the leader");
            if (diagnostics && cycle == 0 && game.Scans != scans + 1)
                throw new Exception("Rapid toggles starved the deferred scan");
            if (cycle < 2) button();
        }
        if (diagnostics)
        {
            for (int i = 0; i < 31; i++) Frame();
            Check(UnityEngine.UI.Renderer.Reads == 0);
#if BOSS_BAR_DIAGNOSTICS
            if (MelonLogger.Messages.Count != 6 ||
                MelonLogger.Messages.Exists(line => !line.Contains("click expanded=") || !line.Contains("hudMs=")))
                throw new Exception("Expected one compact timing per toggle and no renderer snapshots");
            Check(MelonLogger.Messages[0].Contains("scan=deferred"));
            Check(MelonLogger.Messages[1].Contains("scan=scheduled"));
            for (int i = 0; i < 6; i++) CheckTiming(MelonLogger.Messages[i], i % 2 == 0 ? 8 : 0);
#endif
        }
    }
}
