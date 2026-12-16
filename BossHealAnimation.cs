using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;

namespace BossBarsPlus;

internal sealed class BossHealAnimation
{
    private static readonly Dictionary<int, BossHealAnimation> Bars = new();
    private static readonly Dictionary<IntPtr, List<BossHealAnimation>> BarsByTarget = new();

    private IntPtr target;
    private uint targetId;
    private int lastHealth;
    private long pendingHeal;
    private bool animatingOwnHeal;

    internal static void Untrack(BossUI ui)
    {
        if (Bars.Remove(ui.GetInstanceID(), out var bar))
        {
            bar.DetachTarget();
        }
    }

    private void DetachTarget()
    {
        if (!BarsByTarget.TryGetValue(target, out var bars))
        {
            return;
        }

        bars.Remove(this);
        if (bars.Count == 0)
        {
            BarsByTarget.Remove(target);
        }
    }

    private void Update(BossUI ui, Bloon boss)
    {
        var health = boss.Health;
        var id = boss.Id.Raw;
        if (target != boss.Pointer || targetId != id)
        {
            DetachTarget();
            target = boss.Pointer;
            targetId = id;
            lastHealth = health;
            pendingHeal = 0;
            if (!BarsByTarget.TryGetValue(target, out var bars))
            {
                bars = new List<BossHealAnimation>();
                BarsByTarget.Add(target, bars);
            }
            bars.Add(this);
            return;
        }

        // SetHealth records each heal before other damage can obscure it. The sample
        // also catches health increases written directly by a game behavior.
        var gain = Math.Max((long)health - lastHealth, pendingHeal);
        lastHealth = health;
        pendingHeal = 0;
        if (gain <= 0 || !ui.healthGainAnimator)
        {
            return;
        }

        animatingOwnHeal = true;
        try
        {
            ui.OnTargetHealed((int)Math.Min(int.MaxValue, gain));
        }
        finally
        {
            animatingOwnHeal = false;
        }
    }

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.Update))]
    private static class UpdateBarPatch
    {
        private static void Postfix(BossUI __instance)
        {
            if (!__instance.showingBossUI || InGame.Bridge?.Simulation == null)
            {
                Untrack(__instance);
                return;
            }

            var boss = __instance.TargetBloon;
            if (!BossBarsPlusMod.IsActiveBoss(boss))
            {
                Untrack(__instance);
                return;
            }

            var key = __instance.GetInstanceID();
            if (!Bars.TryGetValue(key, out var bar))
            {
                bar = new BossHealAnimation();
                Bars.Add(key, bar);
            }
            bar.Update(__instance, boss);
        }
    }

    [HarmonyPatch(typeof(Bloon), nameof(Bloon.SetHealth))]
    private static class RecordHealPatch
    {
        private static void Prefix(Bloon __instance, out int __state) =>
            __state = BarsByTarget.ContainsKey(__instance.Pointer) ? __instance.Health : -1;

        private static void Postfix(Bloon __instance, int __state)
        {
            if (__state < 0 || !BarsByTarget.TryGetValue(__instance.Pointer, out var bars))
            {
                return;
            }

            var gain = (long)__instance.Health - __state;
            if (gain <= 0)
            {
                return;
            }

            var id = __instance.Id.Raw;
            foreach (var bar in bars)
            {
                if (bar.targetId == id)
                {
                    bar.pendingHeal += gain;
                }
            }
        }
    }

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.OnTargetHealed))]
    private static class HealAnimationPatch
    {
        private static bool Prefix(BossUI __instance) =>
            !Bars.TryGetValue(__instance.GetInstanceID(), out var bar) || bar.animatingOwnHeal;
    }

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.OnDestroy))]
    private static class DestroyBarPatch
    {
        private static void Prefix(BossUI __instance) => Untrack(__instance);
    }
}
