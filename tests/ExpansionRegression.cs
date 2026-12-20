using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BossBarsPlus;
using static TestSuite;
using Il2CppAssets.Scripts.Simulation.Bloons;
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

        public void Restart()
        {
            mod.OnRestart();
            UnityEngine.Object.EndFrame();
        }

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
            UnityEngine.Object.EndFrame();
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
            UnityEngine.Object.EndFrame();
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
        Check(game.Spawned.Skip(22).Take(2).All(ui => !Visible(ui) && !ui.enabled));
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
        Check(game.Spawned.TrueForAll(ui => !ui.gameObject.activeSelf));
        UnityEngine.Object.EndFrame();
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

    // Recorded grid at 50%, with room for 15 rows of two.
    private static BossBarControls PrepareLargeGrid(Match match)
    {
        BossBarsPlusMod.BossBarSize.Value = 50;
        BossBarsPlusMod.BossBarOpacity.Value = 80;
        match.Step();
        var controls = BossBarControls.Current;
        controls.Rows = 15;
        controls.RowStep = 162;
        for (int i = 0; i < 18; i++) match.Step();
        return controls;
    }

    public static void PromoteBeforeScan(bool opening)
    {
        using var match = new Match(54, diagnostics: true);
        var game = match.Game;
        var controls = PrepareLargeGrid(match);
        var successor = game.Spawned[0];
        successor.TargetBloon = game.bridge.Bosses[1];
        successor.bossTimerObj = new GameObject { Parent = successor.gameObject };
        game.bridge.Bosses[0].Health = 0;
        var scans = game.Scans;
        if (opening) controls.Click();
        else match.ModelUpdated(2);
        match.Step(opening ? 5.1f : 0.01f);
        Check(game.Scans == scans);
        Check(successor.gameObject.name == "Boss Bars+ - Main bar" && successor.enabled);
        Check(successor.bossTimerObj.EffectiveAlpha == 0.8f);
        Check(game.Spawned.Count(Visible) == (opening ? 29 : 1));
        if (!opening) controls.Click();
        match.Step();
        Check(game.Scans == scans + 1);
        match.Step();
        Check(game.Spawned.Count(Visible) == 30);
#if BOSS_BAR_DIAGNOSTICS
        Check(MelonLogger.Messages.Any(line => line.Contains("promote from=1 target=2") &&
            line.Contains("discoveryDeferred=True")));
        if (opening)
        {
            var click = MelonLogger.Messages.Single(line => line.Contains("click expanded=True"));
            Check(click.Contains("displayed=28") && click.Contains("timerOwner=2") && click.Contains("discovery=False"));
            CheckTiming(click, 29); // The promoted bar resumed inside the deferred discovery path.
        }
#endif
    }

    public static void DiscoverAfterFailedPromotion()
    {
        using var match = new Match(2, diagnostics: false);
        var game = match.Game;
        for (int i = 0; i < 6; i++) match.Step();
        var stale = game.Spawned.Single();
        stale.DuringUpdate = () => stale.hpBarImg.enabled = false;
        game.bridge.Bosses[0].Health = 0;
        game.bridge.Bosses.Add(new() { Id = new(3) });
        game.bridge.Bosses[2].Health = 100;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        match.ModelUpdated(2);
        var scans = game.Scans;
        BossBarControls.Current.Click();
        match.Step(expectButton: false);
        Check(game.Scans == scans + 1 && game.Callbacks.Count == 1);
        var next = game.Spawned[^1];
        next.TargetBloon = game.bridge.Bosses[2];
        match.Step(0.21f);
        Bloon target = null;
        Check(!NativeBossBar.UseOriginalTarget(next, ref target) && target == game.bridge.Bosses[2]);
        Check(Visible(next));
    }

    public static void InactiveNativeSuccessor()
    {
        using var match = new Match(3, diagnostics: false);
        for (int i = 0; i < 6; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step();
        var game = match.Game;
        var survivor = game.Spawned[1];
        Check(Visible(survivor));
        var loads = game.Routines.Count;
        var scans = game.Scans;
        game.bridge.Bosses[0].Health = 0;
        match.Main.TargetBloon = game.bridge.Bosses[1];
        match.Main.hpBarImg.enabled = false;
        match.ModelUpdated(2);
        match.Step(expectButton: false);
        Check(survivor.gameObject && !survivor.enabled && !Visible(survivor));
        Check(game.Scans == scans + 1);
        match.Main.hpBarImg.enabled = true;
        match.Step();
        Check(Visible(match.Main) && Visible(survivor) && game.Spawned.Count(Visible) == 1);
        Check(game.Routines.Count == loads && !game.Spawned[0].gameObject);
        match.Main.hpBarImg.enabled = false;
        match.Step(expectButton: false);
        Check(survivor.gameObject && !Visible(survivor));
        match.Restart();
        Check(!survivor.gameObject);
    }

    public static void ScrolledLeaderDeath()
    {
        using var match = new Match(4, diagnostics: false);
        var game = match.Game;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        var bosses = game.bridge.Bosses;
        bosses[0].Health = 300;
        bosses[1].Health = 100;
        bosses[2].Health = 200;
        bosses[3].Health = 400;
        match.Main.bossTimerObj = new GameObject { Parent = match.Main.gameObject };
        match.Step();
        var controls = BossBarControls.Current;
        controls.Columns = 1;
        controls.Rows = 3;
        for (int i = 0; i < 6; i++) match.Step();
        foreach (var ui in game.Spawned) ui.bossTimerObj = new GameObject { Parent = ui.gameObject };
        controls.Click();
        match.Step();
        controls.Scroll(0);
        for (int i = 0; i < 5; i++) match.Step();
        match.Step(0.21f);
        var third = game.Spawned[1];
        Check(controls.Start == 1 && game.Spawned[0].bossTimerObj.EffectiveAlpha == 0.7f && !Visible(third));
        var scans = game.Scans;
        bosses[1].Health = 0;
        match.ModelUpdated(2);
        match.Step();
        Check(game.Scans == scans && controls.Start == 0 && match.Main.bossTimerObj.EffectiveAlpha == 0);
        Check(third.bossTimerObj.EffectiveAlpha == 0.7f);
        match.Step();
        Check(game.Scans == scans + 1 && third.bossTimerObj.EffectiveAlpha == 0.7f);
    }

    public static void PromotionResume()
    {
        using var match = new Match(4, diagnostics: true);
        var game = match.Game;
        for (int i = 0; i < 6; i++) match.Step();
        var calls = 0;
        foreach (var ui in game.Spawned) ui.DuringUpdate = () => calls++;
        game.Spawned[0].TargetBloon = game.bridge.Bosses[1];
        game.bridge.Bosses[0].Health = 0;
        BossBarControls.Current.Click();
        match.Step();
        Check(calls == 3 && game.Spawned.All(Visible));
        match.Step();
#if BOSS_BAR_DIAGNOSTICS
        CheckTiming(MelonLogger.Messages.Single(line => line.Contains("click expanded=True")), 3);
#endif
    }

    public static void KnownNativeSuccessor()
    {
        using var match = new Match(3, diagnostics: false);
        for (int i = 0; i < 6; i++) match.Step();
        var game = match.Game;
        var scans = game.Scans;
        game.bridge.Bosses[0].Health = 0;
        match.Main.TargetBloon = game.bridge.Bosses[1];
        match.ModelUpdated(2);
        BossBarControls.Current.Click();
        match.Step();
        Check(game.Scans == scans && Visible(match.Main));
        Check(!game.Spawned[0].gameObject && Visible(game.Spawned[1]));
        match.Step();
        Check(game.Scans == scans + 1 && game.Spawned.Count == 2);
    }

    public static void SlowScroll()
    {
        using var match = new Match(54, diagnostics: true);
        var controls = PrepareLargeGrid(match);
        var rows = match.Game.Spawned;
        controls.Click();
        match.Step();
        var previous = rows.Take(22).ToArray();
        controls.Scroll(0);
        match.Step(0.38f);
        Check(previous.All(Visible));
        // A 400 ms frame exceeds the page deadline before the first batch is safe.
        match.Step(0.4f);
        Check(previous.Count(ui => ui.gameObject) == 18);
        Check(previous.All(ui => !ui.gameObject || (!Visible(ui) && !ui.enabled)));
#if BOSS_BAR_DIAGNOSTICS
        Check(MelonLogger.Messages.Any(line => line.Contains("layout State") && line.Contains("retiring=18")));
#endif
        for (int i = 0; i < 7; i++)
        {
            Check(Visible(match.Main) && rows.Any(Visible));
            match.Step(0.4f);
        }
        Check(previous.All(ui => !ui.gameObject) && rows.Count(Visible) == 29);
    }

    public static void LargeScroll(bool reverse)
    {
        using var match = new Match(54, diagnostics: true);
        var controls = PrepareLargeGrid(match);
        var rows = match.Game.Spawned;
        controls.Click();
        match.Step();
        var firstPage = rows.Where(Visible).ToArray();
        Check(firstPage.Length == 29 && controls.LastStart == 12);
        controls.Scroll(0);
        // Six batches of four, plus attachment and the countdown guard.
        for (int i = 0; i < 7; i++)
        {
            match.Step();
            Check(firstPage.All(Visible));
        }
        match.Step();
        Check(controls.Start == 12 && rows.Count(Visible) == 29);
        var parked = firstPage.Take(22).Where(ui => ui.gameObject).ToArray();
        Check(parked.Length == 18 && parked.All(ui => !ui.enabled && !Visible(ui)));
        if (reverse) controls.Scroll(1);
        for (int i = 0; i < 9; i++)
        {
            var before = rows.Where(ui => ui.gameObject).ToArray();
            match.Step();
            Check(before.Count(ui => !ui.gameObject) <= 4);
            Check(Visible(match.Main) && rows.Count(Visible) == 29);
        }
        Check(rows.Count(ui => ui.gameObject) == 31);
        if (reverse) Check(controls.Start == 0 && parked.All(Visible));
        else Check(parked.All(ui => !ui.gameObject));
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
        Check(rows.Count == 25 && rows.Take(2).All(ui => ui.gameObject && !Visible(ui) && !ui.enabled));
        Check(Visible(match.Main) && rows.Skip(2).All(Visible));
        for (int i = 0; i < 3; i++)
        {
            controls.Scroll(1);
            match.Step();
            Check(rows.Take(23).All(ui => Visible(ui) && ui.enabled && !ui.noBossObj.activeSelf));
            Check(rows.Skip(23).All(ui => !Visible(ui) && !ui.enabled));
            controls.Scroll(0);
            match.Step();
            Check(rows.Skip(2).All(Visible) && rows.Count(Visible) == 23);
            Check(match.Game.Routines.Count == 25 && match.Game.Callbacks.Count == 0);
        }
        controls.Click();
        match.Step();
        Check(controls.LastStart == 0 && rows.Count(Visible) == 0);
        Check(rows.Take(2).All(ui => !ui.gameObject));
    }

    // At 50% the recorded 42-boss session had 15 rows and six scroll steps.
    private static BossBarControls OpenLastRow(Match match)
    {
        BossBarsPlusMod.BossBarSize.Value = 50;
        match.Step();
        var controls = BossBarControls.Current;
        controls.Rows = 15;
        controls.RowStep = 162;
        for (int i = 0; i < 18; i++) match.Step();
        controls.Click();
        match.Step();
        Check(controls.LastStart == 6);
        controls.Scroll(0);
        for (int i = 0; i < 6; i++) match.Step();
        Check(controls.Start == 6 && match.Game.Spawned.Count(Visible) == 29);
        return controls;
    }

    public static void HiddenPageMotion()
    {
        using var match = new Match(42, diagnostics: false);
        var controls = OpenLastRow(match);
        controls.Click();
        match.Step();
        var loads = match.Game.Routines.Count;
        var cached = match.Game.Spawned.Where(ui => ui.gameObject).ToArray();
        Check(cached.Length == 29);
        foreach (var y in new[] { 1302.7f, 1604.4f, 2017f, 2017f, 1336.5f, 1084f, 1073.7f, 1127f })
        {
            controls.TrackY = y;
            match.Step(0.1f);
            Check(controls.LastPosition.Y == y);
            Check(match.Game.Routines.Count == loads && match.Game.Callbacks.Count == 0);
            Check(cached.All(ui => ui.gameObject && !ui.enabled && !Visible(ui)));
        }
        controls.Click();
        match.Step();
        Check(controls.Start == 6 && cached.All(Visible));
    }

    public static void ScrolledPromotions()
    {
        using var match = new Match(42, diagnostics: false);
        var controls = OpenLastRow(match);
        var game = match.Game;
        // The game normally obtains each clone's target through Harmony.
        foreach (var ui in game.Spawned.Where(ui => ui.gameObject))
        {
            Bloon target = null;
            Check(!NativeBossBar.UseOriginalTarget(ui, ref target) && target != null);
            ui.TargetBloon = target;
        }
        game.bridge.Bosses[0].Health = 0;
        match.Step();
        Check(controls.Start == 6 && controls.LastStart == 6);
        var promoted = game.Spawned.Single(ui => ui.gameObject && ui.gameObject.name == "Boss Bars+ - Main bar");
        promoted.TargetBloon.Health = 0;
        foreach (var y in new[] { 2017f, 1818.8f, 1336.5f, 1084f, 1073.7f, 1127f })
        {
            controls.TrackY = y;
            match.Step(0.1f);
            Check(controls.Start == 5 && controls.LastStart == 5);
            Check(controls.LastPosition.Height == 14 * 162);
        }
        Check(game.Spawned.Count(Visible) == 30);
    }

    public static void ScrollCacheBounds()
    {
        using var match = new Match(30, diagnostics: false);
        var game = match.Game;
        var rows = game.Spawned;
        for (int i = 0; i < 16; i++) match.Step();
        var controls = BossBarControls.Current;
        controls.Click();
        match.Step();
        Check(controls.LastStart == 3 && rows.Count == 23);
        foreach (var value in new[] { 2f/3, 1f/3, 0f, 1f/3 })
        {
            controls.Scroll(value);
            for (int i = 0; i < 3; i++) match.Step();
            Check(rows.Count(Visible) == 23 && rows.Count(ui => ui.enabled && ui.gameObject) == 23);
        }
        Check(rows.Count == 29 && rows.Take(4).All(ui => !ui.gameObject));
        Check(rows.Skip(4).Take(23).All(Visible));
        Check(rows.Skip(27).All(ui => ui.gameObject && !ui.enabled && !Visible(ui)));
        // A reused ID must never revive the parked prefab of its predecessor.
        game.bridge.Bosses[28] = new() { Id = new(29) };
        match.ModelUpdated(28);
        match.Step(0.21f);
        Check(!rows[27].gameObject);
        controls.Scroll(0);
        match.Step();
        Check(game.Callbacks.Count == 1 && rows.Count == 30);
        match.Step();
        match.Step();
        Check(Visible(rows[^1]) && Visible(rows[28]) && rows.Count(Visible) == 23);
        match.Restart();
        Check(rows.All(ui => !ui.gameObject));
    }

    public static void ParkedWork()
    {
        using var match = new Match(9, diagnostics: false);
        for (int i = 0; i < 10; i++) match.Step();
        match.Step(0.21f);
        var groups = match.Game.Spawned.Select(ui => ui.gameObject.GetComponent<CanvasGroup>()).ToArray();
        var bridge = match.Game.bridge;
        var lookups = bridge.Lookups;
        var reads = groups.Sum(group => group.AlphaReads);
        for (int i = 0; i < 5; i++) match.Step();
        Check(groups.Sum(group => group.AlphaReads) <= reads + 5 * groups.Length);
        Check(bridge.Lookups == lookups);
        groups[0].alpha = 1;
        groups[1].enabled = false;
        groups[2].destroyed = true;
        match.Step();
        Check(match.Game.Spawned.All(ui => !ui.enabled && ui.gameObject.EffectiveAlpha == 0));
        Check(bridge.Lookups == lookups);
        BossBarControls.Current.Click();
        match.Step();
        Check(match.Game.Spawned.All(ui => ui.enabled && ui.gameObject.EffectiveAlpha == 0.7f));
    }

    public static void ParkedInput()
    {
        using var match = new Match(4, diagnostics: false);
        for (int i = 0; i < 7; i++) match.Step();
        match.Step(0.21f);
        var rows = match.Game.Spawned;
        var bridge = match.Game.bridge;
        var lookups = bridge.Lookups;
        var updates = 0;
        var raycast = rows[1].gameObject.GetComponent<CanvasGroup>();
        var input = rows[2].gameObject.GetComponent<CanvasGroup>();
        Check(rows.All(ui => !ui.enabled && !Visible(ui)));
        rows[0].DuringUpdate = () => updates++;
        rows[0].enabled = true;
        raycast.blocksRaycasts = true;
        input.interactable = true;
        match.Step();
        Check(!rows[0].enabled && !raycast.blocksRaycasts && !input.interactable);
        match.Step();
        Check(updates == 1 && bridge.Lookups == lookups && rows.All(ui => !Visible(ui)));
        BossBarControls.Current.Click();
        match.Step();
        Check(updates == 2 && rows.All(ui => ui.enabled && Visible(ui) && !ui.noBossObj.activeSelf));
    }

    public static void ParkedScrollRow()
    {
        using var match = new Match(26, diagnostics: false);
        for (int i = 0; i < 16; i++) match.Step();
        var controls = BossBarControls.Current;
        controls.Click();
        match.Step();
        controls.Scroll(0);
        for (int i = 0; i < 3; i++) match.Step();
        var rows = match.Game.Spawned;
        Check(!rows[0].enabled && !rows[1].enabled);
        rows[0].gameObject.GetComponent<CanvasGroup>().alpha = 1;
        rows[1].gameObject.GetComponent<CanvasGroup>().enabled = false;
        match.Step();
        Check(rows.Take(2).All(ui => ui.gameObject.EffectiveAlpha == 0));
        controls.Scroll(1);
        match.Step();
        Check(rows.Count == 25 && rows.Take(2).All(ui => ui.gameObject.EffectiveAlpha == 0.7f));
    }

    public static void VisibleTargetLost()
    {
        using var match = new Match(4, diagnostics: false);
        for (int i = 0; i < 6; i++) match.Step();
        BossBarControls.Current.Click();
        match.Step(0.21f);
        match.Step();
        var game = match.Game;
        var rows = game.Spawned;
        Check(rows.Count == 3 && rows.All(Visible));
        game.bridge.Bosses.RemoveAt(2);
        match.Step();
        Check(!rows[1].gameObject && Visible(match.Main) && Visible(rows[0]) && Visible(rows[2]));
        Check(game.Routines.Count == 3);
    }

    public static void ResumeWork()
    {
        using var match = new Match(24, diagnostics: false);
        for (int i = 0; i < 16; i++) match.Step();
        var game = match.Game;
        var bridge = game.bridge;
        var rows = game.Spawned;
        Check(rows.Count == 23 && rows.All(ui => !ui.enabled));
        var resumes = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            var ui = rows[i];
            var boss = bridge.Bosses[i + 1];
            boss.Health = 5000 + i;
            ui.ImageReads = ui.TargetReads = 0;
            ui.gameObject.GetComponent<CanvasGroup>().AlphaReads = 0;
            ui.DuringUpdate = () =>
            {
                resumes++;
                var reads = bridge.SimulationReads;
                for (int n = 0; n < 3; n++)
                {
                    Bloon result = null;
                    Check(!NativeBossBar.UseOriginalTarget(ui, ref result) && result == boss);
                }
                Check(bridge.SimulationReads == reads);
            };
        }
        var lookups = bridge.Lookups;
        BossBarControls.Current.Click();
        match.Step();
        Check(resumes == 23 && bridge.Lookups == lookups + 23);
        Check(rows.All(ui => ui.gameObject.GetComponent<CanvasGroup>().AlphaReads == 1));
        Check(rows.All(ui => Visible(ui) && ui.ImageReads <= 3 && ui.TargetReads == 0));
        foreach (var row in rows) row.DuringUpdate = null;
        // Still in the click frame, a live target must go through the normal
        // simulation check again, including changes to the bloon model.
        var first = bridge.Bosses[1];
        Bloon after = null;
        var readsAfterResume = bridge.SimulationReads;
        Check(!NativeBossBar.UseOriginalTarget(rows[0], ref after) && after == first);
        Check(bridge.SimulationReads > readsAfterResume);
        first.bloonModel.isBoss = false;
        Check(!NativeBossBar.UseOriginalTarget(rows[0], ref after) && after == null);
        first.bloonModel.isBoss = true;
        first.Health = 0;
        after = first;
        Check(!NativeBossBar.UseOriginalTarget(rows[0], ref after) && after == null);
        bridge.Bosses[2].SetHealth(5051);
        match.Step();
        Check(rows[1].HealAmount == 50);
    }

    public static void ResumeModelChange()
    {
        using var match = new Match(2, diagnostics: false);
        for (int i = 0; i < 6; i++) match.Step();
        var row = match.Game.Spawned.Single();
        var bridge = match.Game.bridge;
        var boss = bridge.Bosses[1];
        var checkedModel = false;
        row.DuringUpdate = () =>
        {
            var reads = bridge.SimulationReads;
            Bloon result = null;
            Check(!NativeBossBar.UseOriginalTarget(row, ref result) && result == boss);
            boss.bloonModel.isBoss = false;
            Check(!NativeBossBar.UseOriginalTarget(row, ref result) && result == null);
            boss.bloonModel.isBoss = true;
            boss.bloonModel.isBossSegment = true;
            Check(!NativeBossBar.UseOriginalTarget(row, ref result) && result == null);
            boss.bloonModel.isBossSegment = false;
            Check(!NativeBossBar.UseOriginalTarget(row, ref result) && result == boss);
            Check(bridge.SimulationReads == reads);
            checkedModel = true;
        };
        BossBarControls.Current.Click();
        match.Step();
        Check(checkedModel && Visible(row));
    }

    public static void ResumeLeader(bool opening)
    {
        using var match = new Match(3, diagnostics: false);
        for (int i = 0; i < 7; i++) match.Step();
        var rows = match.Game.Spawned.Prepend(match.Main).ToArray();
        foreach (var row in rows) row.bossTimerObj = new GameObject { Parent = row.gameObject };
        match.Step();
        Check(rows[0].bossTimerObj.EffectiveAlpha == 0.7f && !rows[1].enabled);

        match.Game.bridge.Bosses[1].Health = 5000;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        rows[1].DuringUpdate = () => rows[1].hpBarImg.enabled = false;
        if (opening) BossBarControls.Current.Click();
        match.Step();
        Check(rows[0].bossTimerObj.EffectiveAlpha == 0.7f);
        Check(!Visible(rows[1]) && Visible(rows[2]) == opening);
        Check(rows.Skip(1).All(row => row.bossTimerObj.EffectiveAlpha == 0));

        rows[1].DuringUpdate = null;
        rows[1].hpBarImg.enabled = true;
        for (int i = 0; i < 20; i++)
        {
            match.Step();
            Check(rows.Count(row => row.bossTimerObj.EffectiveAlpha == 0.7f) == 1);
        }
        Check(rows[1].bossTimerObj.EffectiveAlpha == 0.7f && match.Game.Spawned.Count == 2);
    }

    public static void ResumeNextExtra()
    {
        using var match = new Match(4, diagnostics: false);
        for (int i = 0; i < 7; i++) match.Step();
        var rows = match.Game.Spawned.Prepend(match.Main).ToArray();
        foreach (var row in rows) row.bossTimerObj = new GameObject { Parent = row.gameObject };
        for (int i = 1; i < rows.Length; i++) match.Game.bridge.Bosses[i].Health = 1000 * i;
        rows[1].DuringUpdate = () => rows[1].hpBarImg.enabled = false;
        rows[2].DuringUpdate = () => rows[2].hpBarImg.enabled = false;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        BossBarControls.Current.Click();
        match.Step();
        Check(rows[3].bossTimerObj.EffectiveAlpha == 0.7f && Visible(match.Main));
        Check(rows.Take(3).All(row => row.bossTimerObj.EffectiveAlpha == 0));
        Check(!Visible(rows[1]) && !Visible(rows[2]) && !rows[3].noBossObj.activeSelf);
    }

    public static void ResumeTrack()
    {
        using var match = new Match(3, diagnostics: false);
        for (int i = 0; i < 6; i++) match.Step();
        var rows = match.Game.Spawned;
        rows[0].DuringUpdate = () => rows[0].hpBarImg.enabled = false;
        BossBarControls.Current.Click();
        match.Step();
        Check(!Visible(rows[0]) && Visible(rows[1]) && !rows[1].noBossObj.activeSelf);
        rows[0].DuringUpdate = null;
        rows[0].hpBarImg.enabled = true;
        for (int i = 0; i < 4; i++) match.Step(0.1f);
        Check(rows.Count == 2 && rows.All(ui => Visible(ui) && !ui.noBossObj.activeSelf));
    }

    public static void ResumeHeals()
    {
        using var match = new Match(2, diagnostics: false);
        for (int i = 0; i < 6; i++) match.Step();
        var ui = match.Game.Spawned.Single();
        var boss = match.Game.bridge.Bosses[1];
        for (int cycle = 0; cycle < 3; cycle++)
        {
            boss.SetHealth(boss.Health + 100);
            BossBarControls.Current.Click();
            match.Step();
            Check(ui.HealAmount == cycle * 10 && !BossHealAnimation.AllowNativeHeal(ui));
            boss.SetHealth(boss.Health + 10);
            boss.SetHealth(boss.Health - 50);
            match.Step();
            Check(ui.HealAmount == (cycle + 1) * 10);
            boss.SetHealth(boss.Health + 30);
            BossBarControls.Current.Click();
            match.Step();
            Check(BossHealAnimation.AllowNativeHeal(ui));
        }
        match.Restart();
        BossHealAnimation.RecordHealPatch.Prefix(boss, out var before);
        Check(before == -1);
    }

    public static void ControlPosition()
    {
        using var match = new Match(3, diagnostics: false);
        for (int i = 0; i < 6; i++) match.Step();
        var controls = BossBarControls.Current;
        controls.Click();
        match.Step();
        var p = controls.LastPosition;
        Check(p.Open && p.X == 583 && p.TrackX == p.X && p.Height == 11 * 90);
        var writes = controls.PositionWrites;
        match.Step();
        Check(controls.PositionWrites == writes);
        controls.HalfWidth = 480;
        match.Step();
        Check(controls.LastPosition.X == 453);
        controls.Scale = 0.5f;
        match.Step();
        p = controls.LastPosition;
        Check(p.Scale == 0.5f && p.X == 466.5f && p.Width == 6);
        controls.Rows = 1;
        match.Step();
        p = controls.LastPosition;
        Check(p.TrackX > p.X && p.TrackX + p.Width / 2 <= controls.HalfWidth && p.Height == 90);
        controls.Columns = 1;
        controls.Rows = 3;
        match.Step();
        p = controls.LastPosition;
        Check(p.X == 266.5f && p.TrackX == p.X && p.TrackY == p.Y - 45 && p.Height == 180);
        writes = controls.PositionWrites;
        controls.SetVisible(false);
        match.Step();
        Check(controls.PositionWrites == writes + 1);
    }

    public static void CrossingTimer()
    {
        using var match = new Match(3, diagnostics: false);
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.TrackProgress;
        for (int i = 0; i < 6; i++) match.Step();
        var rows = match.Game.Spawned.Prepend(match.Main).ToArray();
        foreach (var ui in rows) ui.bossTimerObj = new GameObject { Parent = ui.gameObject };
        var controls = BossBarControls.Current;
        controls.Columns = 1;
        controls.Click();
        match.Step();
        Check(rows[0].bossTimerObj.EffectiveAlpha == 0.7f);
        match.Game.bridge.Bosses[2].DistanceTraveled = 90;
        match.Game.bridge.Bosses[1].DistanceTraveled = 60;
        match.Step(0.21f);
        for (int frame = 0; frame <= 60; frame++)
        {
            if (frame > 0) match.Step(BossBarMotion.Duration / 60);
            Check(rows[2].bossTimerObj.EffectiveAlpha == 0.7f);
            Check(rows[0].bossTimerObj.EffectiveAlpha == 0 && rows[1].bossTimerObj.EffectiveAlpha == 0);
            if (frame == 30) Check(rows[1].gameObject.EffectiveAlpha == 0);
        }
        BossBarsPlusMod.BossBarOpacity.Value = 0;
        match.Step();
        Check(rows.All(ui => ui.bossTimerObj.EffectiveAlpha == 0));
    }

    public static void LeaderTimer(bool fallback)
    {
        using var match = new Match(3, diagnostics: true);
        match.Main.enabled = !fallback;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.TrackProgress;
        BossBarsPlusMod.BossBarSize.Value = 50;
        var bosses = match.Game.bridge.Bosses;
        bosses[0].Id = new(552);
        bosses[1].Id = new(571);
        bosses[2].Id = new(719);
        for (int i = 0; i < 10; i++) match.Step(expectButton: !fallback || i != 0);
        var rows = fallback ? match.Game.Spawned.ToArray() : match.Game.Spawned.Prepend(match.Main).ToArray();
        Check(rows.Length == 3);
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i].TargetBloon = bosses[i];
            rows[i].bossTimerObj = new GameObject { Parent = rows[i].gameObject };
            rows[i].bossSmallTimerObj = new GameObject { Parent = rows[i].gameObject };
            rows[i].bossSmallTimerObj.SetActive(false);
            rows[i].bossPenaltyTimerObj = new GameObject { Parent = rows[i].gameObject };
            rows[i].leastCashUsedObj = new GameObject();
        }
        bool Shown(GameObject node) => node.EffectiveAlpha > 0;
        void CheckTimer(int index)
        {
            foreach (var row in rows.Where(row => row.gameObject && Visible(row)))
            {
                var small = row == rows[2];
                Check(Shown(row.bossTimerObj) == (row == rows[index] && !small));
                Check(Shown(row.bossPenaltyTimerObj) == (row == rows[index]));
                Check(Shown(row.bossSmallTimerObj) == (row == rows[index] && small));
            }
            Check(Visible(rows[index]));
        }
        var click = BossBarControls.Current.Click;
        bosses[0].DistanceTraveled = 38.096f;
        bosses[1].DistanceTraveled = 69.744f;
        bosses[2].DistanceTraveled = 69.514f;
        match.Step(0.25f);
        CheckTimer(1);
        click();
        match.Step();
        CheckTimer(1);
        Check(rows[0].leastCashUsedObj.activeSelf && !rows[1].leastCashUsedObj.activeSelf);
        // BTD6 switches timer variants while 719 is behind 571.
        rows[2].bossTimerObj.SetActive(false);
        rows[2].bossSmallTimerObj.SetActive(true);
        match.Step();
        CheckTimer(1);
        click();
        match.Step();
        CheckTimer(1);
        bosses[2].DistanceTraveled = 74.026f;
        match.Step(0.25f);
        CheckTimer(2);
        click();
        match.Step();
        CheckTimer(2);
        match.Step();
#if BOSS_BAR_DIAGNOSTICS
        Check(MelonLogger.Messages.Any(line => line.Contains("click expanded=True") && line.Contains("timerOwner=719")));
#endif
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.SpawnOrder;
        match.Step();
        match.Step(0.25f);
        CheckTimer(0);
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.TrackProgress;
        match.Step();
        match.Step(0.25f);
        CheckTimer(2);
        if (fallback)
        {
            bosses[0].Health = 0;
            match.Step();
            match.Step(0.25f);
            CheckTimer(2);
        }
        else
        {
            Check(match.Main.bossTimerObj.activeSelf);
            match.Restart();
            Check(Shown(match.Main.bossTimerObj) && !Shown(match.Main.bossSmallTimerObj));
        }
    }

    public static void ScrollTimer()
    {
        using var match = new Match(26, diagnostics: false);
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        match.Game.bridge.Bosses[1].Health = 100;
        match.Main.bossTimerObj = new GameObject();
        for (int i = 0; i < 16; i++) match.Step();
        var leader = match.Game.Spawned[0];
        leader.bossTimerObj = new GameObject();
        var controls = BossBarControls.Current;
        controls.Click();
        match.Step();
        foreach (var value in new[] { 0f, 1f })
        {
            controls.Scroll(value);
            for (int i = 0; i < 4; i++)
            {
                match.Step();
                Check(Visible(leader) && leader.bossTimerObj.activeSelf);
                Check(!leader.bossTimerObj.GetComponent<CanvasGroup>());
                Check(match.Main.bossTimerObj.GetComponent<CanvasGroup>().alpha == 0);
            }
            Check(Visible(match.Main) == (value == 1));
        }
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

    public static void DeathOnCollapse(bool sorted)
    {
        using var match = new Match(55, diagnostics: true);
        var game = match.Game;
        if (sorted)
        {
            BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
            game.bridge.Bosses[1].Health = 100;
            game.bridge.Bosses[2].Health = 200;
        }
        for (int i = 0; i < 16; i++) match.Step();
        var controls = BossBarControls.Current;
        controls.Click();
        match.Step();
        var scans = game.Scans;
        game.bridge.Bosses[1].Health = 0;
        match.ModelUpdated(3);
        controls.Click();
        match.Step(0.21f);
        Check(game.Scans == scans);
        Check(Visible(match.Main) == !sorted);
        Check(game.Spawned.Count(Visible) == (sorted ? 1 : 0));
        if (sorted) Check(Visible(game.Spawned[1]));
        match.Step();
        Check(game.Scans == scans + 1);
#if BOSS_BAR_DIAGNOSTICS
        var click = MelonLogger.Messages.Single(line => line.Contains("click expanded=False"));
        Check(click.Contains(sorted ? "scan=urgent discovery=False" : "scan=deferred discovery=False"));
#endif
    }

    private static BossUI[] CollapseDuringScroll(Match match)
    {
        var game = match.Game;
        var controls = PrepareLargeGrid(match);
        controls.Click();
        match.Step();
        var previous = game.Spawned.Where(Visible).ToArray();
        Check(previous.Length == 29);
        controls.Scroll(0);
        match.Step();
        Check(previous.All(Visible) && game.Callbacks.Count == 4);
        controls.Click();
        match.Step();
        Check(Visible(match.Main) && game.Spawned.Count(Visible) == 0);
        var remaining = previous.Take(28).Where(ui => ui.gameObject).ToArray();
        Check(remaining.Length >= 24 && remaining.All(ui => !ui.enabled));
        return remaining;
    }

    public static void RestartDuringDisposal()
    {
        using var match = new Match(58, diagnostics: false);
        CollapseDuringScroll(match);
        match.Restart();
        while (match.Game.Callbacks.TryDequeue(out var complete)) complete();
        UnityEngine.Object.EndFrame();
        Check(match.Game.Spawned.All(ui => !ui.gameObject && !NativeBossBar.IsOwned(ui)));
    }

    public static void CollapseDuringScroll(bool reopen)
    {
        using var match = new Match(58, diagnostics: true);
        var remaining = CollapseDuringScroll(match);
        var game = match.Game;
        var controls = BossBarControls.Current;
        if (reopen)
        {
            controls.Click();
            controls.Scroll(1);
            match.Step();
            Check(remaining.All(Visible));
            for (int i = 0; i < 16; i++) match.Step();
            Check(remaining.All(Visible) && game.Spawned.Count(Visible) == 29);
        }
        else
        {
            var count = remaining.Length;
            for (int i = 0; i < 18; i++)
            {
                match.Step();
                var next = remaining.Count(ui => ui.gameObject);
                Check(count - next <= 4 && game.Spawned.Count(Visible) == 0);
                count = next;
            }
            Check(count == 0 && game.Spawned.Count(ui => ui.gameObject) == 29);
        }
#if BOSS_BAR_DIAGNOSTICS
        Check(MelonLogger.Messages.Any(line => line.Contains("click expanded=False") &&
            line.Contains($"retiring={remaining.Length}")));
#endif
        match.Restart();
        Check(game.Spawned.All(ui => !ui.gameObject));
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

    // Two deaths straddle the click. Both replacements must still spend their
    // attachment frame hidden, even though the other rows can already resume.
    public static void OpenDuringDeaths()
    {
        using var match = new Match(49, diagnostics: true);
        var game = match.Game;
        var controls = PrepareLargeGrid(match);
        game.bridge.Bosses[1].Health = 0;
        match.Step(0.21f);
        Check(game.Callbacks.Count == 1);
        var first = game.Spawned[^1];
        game.bridge.Bosses[2].Health = 0;
        controls.Click();
        match.Step(0.11f);
        Check(Visible(match.Main) && game.Spawned.Count(Visible) == 27);
        Check(!Visible(first));
        Check(game.Spawned.Where(Visible).All(ui => ui.enabled && !ui.noBossObj.activeSelf &&
            ui.gameObject.EffectiveAlpha == 0.8f));

        match.Step(0.13f);
        Check(Visible(first) && game.Spawned.Count(Visible) == 28 && game.Callbacks.Count == 1);
#if BOSS_BAR_DIAGNOSTICS
        Check(MelonLogger.Messages.Any(line => line.Contains("click expanded=True") &&
            line.Contains("displayed=27 ready=False")));
#endif
        var second = game.Spawned[^1];
        match.Step(0.05f);
        Check(!Visible(second) && game.Spawned.Count(Visible) == 28);
        match.Step(0.05f);
        Check(Visible(second) && game.Spawned.Count(Visible) == 29);
    }

    public static void ScrollDuringOpening()
    {
        using var match = new Match(30, diagnostics: false);
        var game = match.Game;
        BossBarsPlusMod.BossBarSorting.Value = BossSortMode.LowestHp;
        game.bridge.Bosses[1].Health = 100;
        match.Main.bossTimerObj = new GameObject { Parent = match.Main.gameObject };
        for (int i = 0; i < 16; i++) match.Step();
        var leader = game.Spawned[0];
        leader.bossTimerObj = new GameObject { Parent = leader.gameObject };
        var controls = BossBarControls.Current;
        game.bridge.Bosses[2].Health = 0;
        match.Step(0.21f);
        controls.Click();
        match.Step();
        Check(Visible(match.Main) && game.Spawned.Count(Visible) == 22);
        Check(leader.bossTimerObj.EffectiveAlpha == 0.7f && match.Main.bossTimerObj.EffectiveAlpha == 0);
        controls.Scroll(0);
        match.Step();
        Check(Visible(match.Main) && game.Spawned.Count(Visible) == 22);
        for (int i = 0; i < 5; i++) match.Step();
        Check(!Visible(match.Main) && game.Spawned.Count(Visible) == 23);
        Check(leader.bossTimerObj.EffectiveAlpha == 0.7f);
    }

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
