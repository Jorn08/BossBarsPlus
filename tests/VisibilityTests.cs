using System;
using BossBarsPlus;
using static TestSuite;

internal static class VisibilityTests
{
    internal static void Run()
    {
        Expect("timer masks preserve native groups and release before deferred destruction", () =>
        {
            var ui = new Il2CppAssets.Scripts.Unity.UI_New.InGame.Races.BossUI();
            var root = ui.gameObject.AddComponent<UnityEngine.CanvasGroup>();
            root.alpha = 0.7f;
            var timer = ui.bossTimerObj = new UnityEngine.GameObject { Parent = ui.gameObject };
            var native = timer.AddComponent<UnityEngine.CanvasGroup>();
            native.alpha = 0.5f;
            var masks = new BossBarTimerMask();
            masks.Hide(ui);
            Check(timer.EffectiveAlpha == 0 && native.alpha == 0.5f);
            masks.Clear();
            Check(timer.EffectiveAlpha == 0.35f);
            masks.Hide(ui);
            Check(timer.EffectiveAlpha == 0);
            UnityEngine.Object.EndFrame();
            Check(timer.EffectiveAlpha == 0);
            masks.Clear();
            UnityEngine.Object.EndFrame();
            Check(timer.EffectiveAlpha == 0.35f && native && native.alpha == 0.5f);
        });

        Expect("a disturbed timer mask recovers immediately and leaves the game timer intact", () =>
        {
            var ui = new Il2CppAssets.Scripts.Unity.UI_New.InGame.Races.BossUI();
            var timer = ui.bossTimerObj = new UnityEngine.GameObject();
            var masks = new BossBarTimerMask();
            masks.Hide(ui);
            var group = timer.GetComponent<UnityEngine.CanvasGroup>();
            group.enabled = false;
            group.alpha = 1;
            masks.Hide(ui);
            Check(timer.EffectiveAlpha == 0 && group.enabled);
            masks.Clear();
            Check(group && timer.EffectiveAlpha == 1);
            UnityEngine.Object.EndFrame();
            Check(!group && timer.activeSelf);
        });

#if BOSS_BAR_DIAGNOSTICS
        Expect("normal and important diagnostics have separate finite budgets", () =>
        {
            var budget = new BossBarLogBudget();
            for (var i = 0; i < 100; i++) Check(budget.TryReserve(1, false));
            Check(!budget.TryReserve(1, false));
            for (var i = 0; i < 20; i++) Check(budget.TryReserve(1, true));
            Check(!budget.TryReserve(1.9f, true));
            Check(budget.TryReserve(2, true) && budget.TryReserve(2, false));
        });
#else
        Expect("the standard build has no diagnostics setting, trace or timing implementation", () =>
        {
            var mod = typeof(BossBarsPlusMod);
            Check(mod.GetField("BossBarDiagnostics") == null);
            foreach (var type in new[] { "BossBarTrace", "BossBarToggleTiming", "BossBarLogBudget" })
                Check(mod.Assembly.GetType("BossBarsPlus." + type) == null);
        });
#endif

        Expect("collapsed extra stays hidden after an external alpha reset or removal of its group", () =>
        {
            var owner = new UnityEngine.GameObject();
            var group = BossBarVisibility.Maintain(owner, null, 0.6f, true);
            for (var cycle = 0; cycle < 4; cycle++)
            {
                group = BossBarVisibility.Maintain(owner, group, 0, true);
                Check(group.alpha == 0 && !group.blocksRaycasts && !group.interactable);
                group.alpha = 1;
                group.enabled = false;
                group.blocksRaycasts = true;
                var restored = BossBarVisibility.Maintain(owner, group, 0, true);
                Check(restored == group && group.enabled && group.alpha == 0 && !group.blocksRaycasts);
                group.destroyed = true;
                var replacement = BossBarVisibility.Maintain(owner, group, 0, true);
                Check(replacement != group && replacement.alpha == 0 && !replacement.blocksRaycasts);
                group = BossBarVisibility.Maintain(owner, replacement, 0.6f, true);
                Check(group == replacement && group.alpha == 0.6f && !group.interactable);
            }
        });

        Expect("primary bars restore mouse and controller input after zero opacity", () =>
        {
            var group = new UnityEngine.CanvasGroup();
            foreach (var percent in new[] { 100, 65, 0, 0, 50, 0, 100 })
            {
                BossBarVisibility.Apply(group, BossBarLayout.Opacity(percent));
                Check(group.alpha == percent / 100f);
                Check(group.blocksRaycasts == (percent > 0));
                Check(group.interactable == (percent > 0));
            }
        });

        Expect("extra bars remain non-interactive when revealed after placement", () =>
        {
            var group = new UnityEngine.CanvasGroup();
            BossBarVisibility.Apply(group, 0, true);
            Check(group.alpha == 0 && !group.interactable && !group.blocksRaycasts);
            BossBarVisibility.Apply(group, 0.65f, true);
            Check(group.alpha == 0.65f && !group.interactable && !group.blocksRaycasts);
        });

        Expect("opacity supports hidden, translucent and opaque bars", () =>
        {
            Check(BossBarLayout.Opacity(-1) == 0f);
            Check(BossBarLayout.Opacity(0) == 0f);
            Check(BossBarLayout.Opacity(65) == 0.65f);
            Check(BossBarLayout.Opacity(100) == 1f);
            Check(BossBarLayout.Opacity(125) == 1f);
        });

        Expect("50% preserves the center when the track settles after spawning", () =>
        {
            Check(BossBarLayout.Adjustment(0, 0, 1, 0.5f) == 0);
            Check(BossBarLayout.Adjustment(0, 1, 1, 0.5f) == 0);
            // The native layout moves the track 400 units from the pivot after scaling.
            var correction = BossBarLayout.Adjustment(200, 0.5f, 1, 0.5f);
            Check(correction + 200 == 400);
            Check(BossBarLayout.Adjustment(400, 1, 1, 0.5f) == correction);
            Check(BossBarLayout.Adjustment(-200, 0.5f, 1, 0.75f) == -100);
            Check(BossBarLayout.Adjustment(400, 1, 2, 0.5f) == 400);
        });
    }
}
