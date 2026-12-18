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

        public void ModelUpdated(int index)
        {
            var bloon = Game.bridge.Bosses[index];
            mod.OnBloonModelUpdated(bloon, bloon.bloonModel);
        }

        public void Restart() => mod.OnRestart();

        public void Step(float seconds = 1f / 60, bool expectButton = true, string warning = null)
        {
            Time.frameCount++;
            Time.unscaledTime += seconds;
            Time.unscaledDeltaTime = seconds;
            if (!Game.HoldLoads)
                while (Game.Callbacks.TryDequeue(out var complete)) complete();
            foreach (var ui in Game.Spawned)
                if (ui.gameObject && ui.enabled) ui.Update();
            mod.OnLateUpdate();
#if !BOSS_BAR_DIAGNOSTICS
            Check(MelonLogger.Messages.Count == 0 && UnityEngine.UI.Renderer.Reads == 0);
#endif
            if (warning != null)
            {
                Check(MelonLogger.Warnings.Single().Contains(warning));
                MelonLogger.Warnings.Clear();
            }
            if (MelonLogger.Warnings.Count > 0) throw new Exception(MelonLogger.Warnings[0]);
            var buttonVisible = BossBarControls.Current is { IsAlive: true } controls &&
                controls.ToggleButton.isActiveAndEnabled;
            Check(buttonVisible == expectButton);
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

    public static void MissingFirstTarget()
    {
        using var match = new Match(2, diagnostics: false);
        var game = match.Game;
        match.Main.enabled = false;
        game.FactoryBosses = new(game.bridge.Bosses);
        game.bridge.Bosses.RemoveAt(0);
        match.Step(expectButton: false);
        Check(game.Spawned.Count == 1);
        match.Step(0.21f);
        match.Step(0.21f);
        Check(Visible(game.Spawned.Single()) && game.Routines.Count == 1);
    }

    public static void BridgeBeforeFactory()
    {
        using var match = new Match(1, diagnostics: false);
        var game = match.Game;
        match.Step();
        game.FactoryBosses = new(game.bridge.Bosses);
        game.bridge.Bosses.Add(new() { Id = new(2) });
        match.ModelUpdated(1);
        match.Step(0.21f);
        var extra = game.Spawned.Single();
        match.Step();
        match.Step();
        BossBarControls.Current.Click();
        match.Step();
        Check(Visible(extra));
        match.Step(0.21f);
        Check(game.Scans == 3 && Visible(extra));
        game.FactoryBosses.Add(game.bridge.Bosses[1]);
        match.Step(5.1f);
        Check(Visible(extra) && game.Routines.Count == 1);
    }

    public static void HealDuringArrival() => HealDuringArrival(false);

    public static void DirectHealDuringArrival() => HealDuringArrival(true);

    private static void HealDuringArrival(bool direct)
    {
        using var match = new Match(2, diagnostics: false);
        var game = match.Game;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        game.bridge.Bosses[0].Health = 1000;
        for (int i = 0; i < 5; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        // The new arrival takes the second slot while its occupant slides away.
        game.bridge.Bosses.Add(new() { Id = new(3), Health = 5000 });
        match.ModelUpdated(2);
        match.Step(0.21f);
        var arrival = game.Spawned[1];
        var boss = arrival.TargetBloon = game.bridge.Bosses[2];
        match.Step();
        match.Step();
        Check(!Visible(arrival) && !BossHealAnimation.AllowNativeHeal(arrival));
        if (direct)
        {
            boss.Health = 4800;
            match.Step();
            boss.Health = 4900;
        }
        else
        {
            boss.SetHealth(5100);
            boss.SetHealth(4900);
        }
        match.Step();
        Check(!Visible(arrival) && arrival.HealAmount == 0);
        match.Step(0.25f);
        Check(Visible(arrival) && arrival.HealAmount == 100);
        match.Step();
        Check(arrival.HealAmount == 100);
    }

    public static void InteractiveCanvas()
    {
        using var match = new Match(2, diagnostics: false);
        var outer = new GameObject();
        var inner = new GameObject();
        var outerCanvas = outer.AddComponent<Canvas>();
        var innerCanvas = inner.AddComponent<Canvas>();
        match.Main.transform.parent.Raycaster = outer.AddComponent<UnityEngine.UI.GraphicRaycaster>();
        match.Main.transform.Raycaster = inner.AddComponent<UnityEngine.UI.GraphicRaycaster>();
        match.Step();
        var originalControls = BossBarControls.Current;
        Check(originalControls.Canvas == outerCanvas);
        match.Main.transform.parent.Raycaster = null;
        match.Step(0.21f);
        Check(!originalControls.IsAlive && BossBarControls.Current.Canvas == innerCanvas);
    }

    public static void ReusedId()
    {
        using var match = new Match(2, diagnostics: false);
        var game = match.Game;
        for (int i = 0; i < 5; i++) match.Step();
        var previous = game.Spawned.Single();
        game.bridge.Bosses[1] = new() { Id = new(2), Health = 5000 };
        match.ModelUpdated(1);
        match.ModelUpdated(1);
        match.Step(0.21f);
        Check(!previous.gameObject && game.Spawned.Count == 2);
        match.Step();
        match.Step();
        BossBarControls.Current.Click();
        match.Step();
        Check(Visible(match.Main) && Visible(game.Spawned[1]) && game.Spawned.Count == 2);
    }

    public static void ReusedIdBehindFactory()
    {
        using var match = new Match(2, diagnostics: false);
        var game = match.Game;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        for (int i = 0; i < 5; i++) match.Step();
        var old = game.Spawned.Single();
        game.FactoryBosses = new(game.bridge.Bosses);
        game.bridge.Bosses[1] = new() { Id = new(2), Health = 5000 };
        match.ModelUpdated(1);
        match.Step(0.21f);
        Check(!old.gameObject && game.Spawned.Count == 2);
        match.Step();
        match.Step();
        for (int i = 0; i < 4; i++) match.Step(0.21f);
        Check(Visible(game.Spawned[1]) && !Visible(match.Main));
        Check(game.Routines.Count == 2 && game.Scans == 3);
    }

    public static void StaleLeader()
    {
        using var match = new Match(3, diagnostics: false);
        var game = match.Game;
        match.Main.TargetBloon = game.bridge.Bosses[2];
        game.FactoryBosses = new(game.bridge.Bosses);
        var leader = game.bridge.Bosses[0];
        game.bridge.Bosses.Remove(leader);
        for (int i = 0; i < 10; i++) match.Step(0.21f);
        Check(Visible(game.Spawned.Single()) && !Visible(match.Main));
        Check(game.Scans <= 2 && game.Routines.Count == 1);
        game.bridge.Bosses.Insert(0, leader);
        match.Step(0.21f);
        match.Step();
        match.Step();
        Check(game.Scans <= 2 && game.Routines.Count == 2);
        Check(Visible(game.Spawned[1]) && !Visible(game.Spawned[0]));

        // Even after the retry window expires, the stale factory entry must
        // never reclaim first place during a periodic recovery scan.
        game.bridge.Bosses.Remove(leader);
        match.Step(0.21f);
        Check(Visible(game.Spawned[0]) && !Visible(match.Main));
        match.Step(0.21f);
        for (int i = 0; i < 3; i++)
        {
            match.Step(5.1f);
            Check(Visible(game.Spawned[0]) && !Visible(match.Main));
        }
        Check(game.Routines.Count == 2);
    }

    public static void NativeHeals()
    {
        using var match = new Match(2, diagnostics: false);
        match.Step();
        var extra = match.Game.Spawned.Single();
        extra.TargetBloon = match.Game.bridge.Bosses[1];
        for (int i = 0; i < 4; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        Check(BossHealAnimation.AllowNativeHeal(match.Main));
        Check(!BossHealAnimation.AllowNativeHeal(extra));
        match.Main.TargetBloon.Health += 100;
        extra.TargetBloon.Health += 50;
        match.Step();
        Check(match.Main.HealAmount == 0 && extra.HealAmount == 50);
        BossBarControls.Current.Click();
        match.Step();
        Check(BossHealAnimation.AllowNativeHeal(extra));
        Check(BossHealAnimation.AllowNativeHeal(match.Main));
    }

    public static void NativeReplacement()
    {
        using var match = new Match(3, diagnostics: false);
        match.Step();
        var searches = UnityEngine.Object.SceneSearches;
        var originalGroup = match.Main.gameObject.GetComponent<CanvasGroup>();
        Check(originalGroup.alpha == 0.7f);
        match.Step(0.21f);
        Check(originalGroup && originalGroup.gameObject == match.Main.gameObject);
        Check(match.Main.gameObject.GetComponent<CanvasGroup>() == originalGroup);
        var replacement = new BossUI { TargetBloon = match.Game.bridge.Bosses[0] };
        replacement.hpBarImg.transform = replacement.transform;
        // A new game UI appears while extra bars await their callbacks.
        BossBarsPlusMod.RegisterCandidate(replacement);
        Check(!replacement.gameObject.GetComponent<CanvasGroup>() && !NativeBossBar.IsOwned(replacement));
        // A seeded UI awakens again. OnDestroy receives another IL2CPP wrapper.
        BossBarsPlusMod.RegisterCandidate(match.Main);
        BossBarsPlusMod.ForgetCandidate(new BossUI(match.Main));
        match.Step(0.21f);
        Check(!originalGroup && originalGroup.alpha == 1);
        Check(replacement.gameObject.GetComponent<CanvasGroup>().alpha == 0.7f);
        Check(UnityEngine.Object.SceneSearches == searches);
        Check(BossHealAnimation.AllowNativeHeal(replacement));
        BossBarsPlusMod.BossBarOpacity.Value = 0;
        match.Step();
        var group = replacement.gameObject.GetComponent<CanvasGroup>();
        Check(group.alpha == 0 && !group.blocksRaycasts);
        match.Game.WaitingForVictoryScreen = true;
        match.Step(0.016f, expectButton: false);
        Check(!group && group.alpha == 1 && group.blocksRaycasts);
    }

    public static void EarlySpawn()
    {
        using var match = new Match(2, diagnostics: false);
        var game = match.Game;
        match.Step();
        game.bridge.Bosses.Add(new() { Id = new(3), Health = 0 });
        match.ModelUpdated(2);
        match.Step(0.21f);
        Check(game.Spawned.Count == 1);
        game.bridge.Bosses[2].Health = 20000;
        match.Step(0.21f);
        Check(game.Spawned.Count == 2 && game.Scans == 3);
        for (int i = 0; i < 10; i++) match.Step(0.21f);
        Check(game.Scans == 3);
    }

    public static void DelayedSpawn(bool registered)
    {
        using var match = new Match(2, diagnostics: false);
        var game = match.Game;
        match.Step();
        game.bridge.Bosses.Add(new() { Id = new(3), Health = 0 });
        var boss = game.bridge.Bosses[2];
        match.ModelUpdated(2);
        if (!registered) game.bridge.Bosses.Remove(boss);
        for (int i = 0; i < 7; i++) match.Step(0.21f);
        Check(game.Scans == 3 && game.Spawned.Count == 1);
        if (!registered) game.bridge.Bosses.Add(boss);
        boss.Health = 5000;
        match.Step(0.21f);
        Check(game.Scans == 3 && game.Spawned.Count == 2);
        match.Step(0.21f);
        Check(game.Scans == 3 && game.Spawned.Count == 2);
    }

    public static void ExpiredSpawn()
    {
        using var match = new Match(2, diagnostics: false);
        var bridge = match.Game.bridge;
        match.ModelUpdated(1);
        bridge.Bosses.RemoveAt(1);
        match.Step();
        Check(bridge.Lookups == 1);
        match.Step(0.21f);
        match.Step(5.1f);
        var lookups = bridge.Lookups;
        for (int i = 0; i < 10; i++) match.Step(0.21f);
        Check(bridge.Lookups == lookups && match.Game.Routines.Count == 0);
    }

    public static void HiddenHeals()
    {
        using var match = new Match(2, diagnostics: false);
        match.Step();
        var extra = match.Game.Spawned.Single();
        extra.TargetBloon = match.Game.bridge.Bosses[1];
        for (int i = 0; i < 4; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        Check(!BossHealAnimation.AllowNativeHeal(extra));
        BossBarsPlusMod.BossBarOpacity.Value = 0;
        match.Step();
        Check(!Visible(extra) && BossHealAnimation.AllowNativeHeal(extra));
        extra.TargetBloon.SetHealth(21000);
        match.Step();
        BossBarsPlusMod.BossBarOpacity.Value = 70;
        match.Step();
        Check(Visible(extra) && extra.HealAmount == 0);
        extra.TargetBloon.SetHealth(21050);
        match.Step();
        Check(extra.HealAmount == 50);
    }

    public static void BrokenCurrent()
    {
        var match = new Match(2, diagnostics: false);
        var game = match.Game;
        game.HoldLoads = true;
        using (match)
        {
            match.Step();
            game.Routines.Single().ThrowOnCurrent = true;
            match.Step();
        }
        Check(game.Routines.Single().Stopped);
        Check(game.Handles.Single().ReleasesOnCompletion == 1);
        Check(MelonLogger.Warnings.Count == 0);
    }

    public static void NewNativeTarget()
    {
        using var match = new Match(2, diagnostics: false);
        var game = match.Game;
        game.bridge.Bosses[1].Health = 100;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        for (int i = 0; i < 6; i++) match.Step();
        var leader = game.Spawned.Single();
        Check(Visible(leader) && !Visible(match.Main));
        match.Main.TargetBloon = new() { Id = new(3), Health = 200 };
        match.Step();
        Check(game.Scans == 2 && Visible(leader) && !Visible(match.Main));
        game.bridge.Bosses.Add(match.Main.TargetBloon);
        match.Step(0.21f);
        Check(game.Scans == 3 && Visible(leader) && !Visible(match.Main));
        match.Main.TargetBloon.Health = 50;
        match.Step(0.21f);
        Check(Visible(match.Main) && !Visible(leader));
    }

    public static void StaleBoss()
    {
        using var match = new Match(3, diagnostics: false);
        var game = match.Game;
        for (int i = 0; i < 6; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        var removed = game.bridge.Bosses[1];
        game.bridge.Bosses.Remove(removed);
        for (int i = 0; i < 60; i++) match.Step();
        Check(removed.Health > 0 && game.Scans == 2);
        Check(game.Routines.Count == 2 && !game.Spawned[0].gameObject);
        Check(Visible(match.Main) && Visible(game.Spawned[1]));
    }

    public static void HealDuringCrossing()
    {
        using var match = new Match(3, diagnostics: false);
        var game = match.Game;
        var boss = game.bridge.Bosses[1];
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.TrackProgress;
        match.Step();
        var yielding = game.Spawned[0];
        yielding.TargetBloon = boss;
        for (int i = 0; i < 5; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        game.bridge.Bosses[0].DistanceTraveled = 90;
        game.bridge.Bosses[2].DistanceTraveled = 80;
        match.Step(0.21f);
        boss.SetHealth(boss.Health + 100);
        boss.SetHealth(boss.Health - 150);
        match.Step(BossBarMotion.Duration / 2);
        Check(!Visible(yielding) && !BossHealAnimation.AllowNativeHeal(yielding));
        Check(yielding.HealAmount == 0);
        match.Step(0.15f);
        Check(Visible(yielding) && yielding.HealAmount == 100);
        match.Step();
        Check(yielding.HealAmount == 100);
        BossBarControls.Current.Click();
        match.Step();
        Check(BossHealAnimation.AllowNativeHeal(yielding));
    }

    public static void CachedLeaderChanges()
    {
        using var match = new Match(3, diagnostics: false);
        var game = match.Game;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        for (int i = 0; i < 6; i++) match.Step();
        var scans = game.Scans;
        Check(Visible(match.Main));
        game.bridge.Bosses[2].Health = 100;
        match.Step(0.21f);
        Check(!Visible(match.Main) && Visible(game.Spawned[1]));
        game.bridge.Bosses[0].DistanceTraveled = 90;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.TrackProgress;
        match.Step();
        Check(Visible(match.Main));
        game.bridge.Bosses[1].DistanceTraveled = 95;
        match.Step(0.21f);
        Check(!Visible(match.Main) && Visible(game.Spawned[0]));
        Check(game.Scans == scans && game.Spawned.Count == 2);
    }

    public static void RosterRefresh()
    {
        using var match = new Match(2, diagnostics: false);
        var game = match.Game;
        var searches = UnityEngine.Object.SceneSearches;
        match.Step();
        for (var i = 0; i < 10; i++) match.Step(0.21f);
        Check(game.Scans == 1);
        Check(UnityEngine.Object.SceneSearches == searches + 1);
        game.bridge.Bosses.Add(new() { Id = new(3) });
        game.bridge.Bosses[2].bloonModel.isBoss = false;
        match.ModelUpdated(2);
        match.Step(0.21f);
        Check(game.Scans == 1 && game.Spawned.Count == 1);

        game.bridge.Bosses[2].bloonModel.isBoss = true;
        match.ModelUpdated(2);
        match.ModelUpdated(2);
        match.Step(0.21f);
        Check(game.Scans == 2 && game.Spawned.Count == 2);
        game.bridge.Bosses[2].bloonModel.isBoss = false;
        match.ModelUpdated(2);
        match.Step(0.21f);
        Check(!game.Spawned[1].gameObject);
        Check(UnityEngine.Object.SceneSearches == searches + 1);

        // A missing model hook must never leave a boss permanently undiscovered.
        game.bridge.Bosses.Add(new() { Id = new(4) });
        match.Step(5.1f);
        Check(game.Spawned.Count == 3);
    }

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

    public static void UnknownLoader()
    {
        using var match = new Match(3, diagnostics: false);
        var game = match.Game;
        game.CallbackOnly = true;
        match.Step(expectButton: false, warning: "cannot monitor");
        Check(game.Spawned.Count == 0 && game.Callbacks.Count == 0);
        Check(Visible(match.Main) && !match.Main.noBossObj.activeSelf && !NativeBossBar.IsOwned(match.Main));
        for (int i = 0; i < 4; i++) match.Step(65, expectButton: false);
        Check(game.Routines.Count == 1 && game.Handles.Count == 0);
        game.CallbackOnly = false;
        match.Restart();
        match.Step();
        Check(game.Spawned.Count == 2);
    }

    public static void FirstFrame()
    {
        using var match = new Match(2, diagnostics: false);
        match.Step();
        var clone = match.Game.Spawned.Single();
        Check(match.Game.Callbacks.Count == 1 && clone.TargetBloon == match.Main.TargetBloon);
        Check(NativeBossBar.IsOwned(clone) && !Visible(clone) && !clone.noBossObj.activeSelf);
        Check(Visible(match.Main) && !NativeBossBar.IsOwned(match.Main));
    }

    public static void InvalidLoads()
    {
        var match = new Match(2, diagnostics: false);
        var game = match.Game;
        game.StallInvalid = true;
        using (match)
        {
            for (int i = 0; i < 6; i++)
            {
                match.Step(65);
                Check(game.Routines.Count == i + 1);
                Check(game.Routines.Count(r => !r.Stopped) == 1);
                Check(Visible(match.Main));
            }
        }
        Check(game.Routines.All(r => r.Stopped));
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

    public static void RestartDuringLoad()
    {
        using var match = new Match(3, diagnostics: false);
        var game = match.Game;
        match.Step();
        var originalControls = BossBarControls.Current;
        var originalGroup = match.Main.gameObject.GetComponent<CanvasGroup>();
        var old = game.Spawned.ToArray();
        Check(game.Callbacks.Count == 2 && old.All(NativeBossBar.IsOwned));
        match.Restart();
        Check(!originalControls.IsAlive && !originalGroup && originalGroup.alpha == 1);
        Check(old.All(ui => !ui.gameObject) && game.Routines.All(r => r.Stopped));
        game.bridge.Bosses.Clear();
        game.bridge.Bosses.Add(new() { Id = new(1) });
        game.bridge.Bosses.Add(new() { Id = new(2) });
        match.Main.TargetBloon = game.bridge.Bosses[0];
        for (int i = 0; i < 5; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        Check(Visible(match.Main) && game.Spawned.Count(Visible) == 1);
        Check(game.Spawned.Count == 3 && Visible(game.Spawned[^1]));
        Check(old.All(ui => !NativeBossBar.IsOwned(ui)));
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
        Check(game.Scans == scans);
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
        Check(game.Scans == scans);
        Check(game.Spawned.Count == 2);
        Check(match.Main.gameObject.GetComponent<CanvasGroup>().alpha == 0);
        Check(game.Spawned[0].gameObject.GetComponent<CanvasGroup>().alpha == 0.7f);
        Check(game.Spawned[1].gameObject.GetComponent<CanvasGroup>().alpha == 0);
        match.Step();
#if BOSS_BAR_DIAGNOSTICS
        Check(MelonLogger.Messages.Any(line => line.Contains("click expanded=False") && line.Contains("scan=urgent discovery=False")));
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
        match.ModelUpdated(0); // A pending discovery must still wait one frame.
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
        if (diagnostics) Time.unscaledTime += 5.1f; // Make a routine scan due on the opening frame.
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
            Check(MelonLogger.Messages[1].Contains("scan=scheduled discovery=True"));
            for (int i = 0; i < 6; i++) CheckTiming(MelonLogger.Messages[i], i % 2 == 0 ? 8 : 0);
#endif
        }
    }
}
