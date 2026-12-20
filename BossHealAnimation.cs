using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;

namespace BossBarsPlus;

internal sealed class BossHealAnimation
{
    private static readonly Dictionary<int, BossHealAnimation> Bars = new();
    private static readonly Dictionary<IntPtr, List<BossHealAnimation>> BarsByTarget = new();

    private readonly IntPtr target;
    private readonly uint targetId;
    private int? uiId;
    private List<BossHealAnimation> listeners;
    private int lastHealth;
    private long pendingHeal;
    private long deferredGain;
    private bool animatingOwnHeal;

    internal BossHealAnimation(IntPtr target, uint targetId)
    {
        this.target = target;
        this.targetId = targetId;
    }

    internal void Untrack()
    {
        if (uiId is not { } key) return;
        uiId = null;
        Bars.Remove(key);
        listeners.Remove(this);
        // Only keep the empty list for the next opening. Never retain siblings.
        if (listeners.Count == 0) BarsByTarget.Remove(target);
        else listeners = null;
        pendingHeal = deferredGain = 0;
    }

    // Sample a new arrival immediately, even while another bar occupies its cell.
    internal void Observe(BossUI ui, Bloon boss, bool visible)
    {
        if (!ui.showingBossUI || !BossRoster.IsActiveBoss(boss) ||
            boss.Pointer != target || boss.Id.Raw != targetId)
        {
            Untrack();
            return;
        }

        if (uiId.HasValue)
        {
            Sample(ui, boss.Health, visible);
            return;
        }
        lastHealth = boss.Health;
        var key = ui.GetInstanceID();
        uiId = key;
        Bars[key] = this;
        if (BarsByTarget.TryGetValue(target, out var existing)) listeners = existing;
        else BarsByTarget[target] = listeners ??= new List<BossHealAnimation>(1);
        listeners.Add(this);
    }

    private void Sample(BossUI ui, int health, bool visible)
    {
        // SetHealth records each heal before other damage can obscure it. The sample
        // also catches health increases written directly by a game behavior.
        deferredGain += Math.Max((long)health - lastHealth, pendingHeal);
        lastHealth = health;
        pendingHeal = 0;
        if (!visible) return;
        var gain = deferredGain;
        deferredGain = 0;
        if (gain <= 0 || !ui.healthGainAnimator) return;

        animatingOwnHeal = true;
        try { ui.OnTargetHealed((int)Math.Min(int.MaxValue, gain)); }
        finally { animatingOwnHeal = false; }
    }

    [HarmonyPatch(typeof(Bloon), nameof(Bloon.SetHealth))]
    internal static class RecordHealPatch
    {
        internal static void Prefix(Bloon __instance, out int __state) =>
            __state = BarsByTarget.Count > 0 && BarsByTarget.ContainsKey(__instance.Pointer) ? __instance.Health : -1;

        internal static void Postfix(Bloon __instance, int __state)
        {
            if (__state < 0 || !BarsByTarget.TryGetValue(__instance.Pointer, out var bars)) return;
            var gain = (long)__instance.Health - __state;
            if (gain <= 0) return;

            var id = __instance.Id.Raw;
            foreach (var bar in bars)
                if (bar.targetId == id) bar.pendingHeal += gain;
        }
    }

    internal static bool AllowNativeHeal(BossUI ui) =>
        !Bars.TryGetValue(ui.GetInstanceID(), out var bar) || bar.animatingOwnHeal;

    [HarmonyPatch(typeof(BossUI), nameof(BossUI.OnTargetHealed))]
    private static class HealAnimationPatch
    {
        private static bool Prefix(BossUI __instance) => AllowNativeHeal(__instance);
    }
}
