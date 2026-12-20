using System.Collections.Concurrent;
using System.Collections.Generic;
using BTD_Mod_Helper.Extensions;
using Il2CppAssets.Scripts.Simulation.Bloons;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using ObjectId = Il2CppAssets.Scripts.ObjectId;

namespace BossBarsPlus;

// Model hooks may run before the HUD sees a boss. Only the HUD thread reads
// the simulation and builds the sorted snapshot shared by the grid and logging.
internal sealed class BossRoster
{
    private const float RecoverySeconds = 5f;
    private readonly ConcurrentQueue<ObjectId?> notifications = new();
    private readonly Dictionary<uint, (ObjectId Id, float Deadline)> pending = new();
    private readonly Dictionary<uint, Bloon> known = new();
    private readonly HashSet<uint> seen = new();
    internal readonly List<(Bloon Boss, BossRank Rank)> Active = new();
    private float nextScan;

    internal void Notify(ObjectId? id = null) => notifications.Enqueue(id);
    internal bool IsPending(uint id) => pending.ContainsKey(id);

    // A native target the HUD hasn't seen yet still needs immediate discovery.
    internal bool CanDeferDiscovery(Bloon primary, float now) =>
        (primary == null || Contains(primary)) && (!notifications.IsEmpty || now >= nextScan);

    internal void MissingTarget(Bloon boss, float now)
    {
        var id = boss.Id;
        known.Remove(id.Raw);
        if (pending.TryAdd(id.Raw, (id, now + RecoverySeconds))) nextScan = 0;
    }

    internal void Reset(bool enteringGame)
    {
        // The first spawn hook may precede the first LateUpdate of a match.
        if (!enteringGame) notifications.Clear();
        pending.Clear();
        known.Clear();
        seen.Clear();
        Active.Clear();
        nextScan = 0;
    }

    internal bool Refresh(InGame game, Bloon primary, BossSortMode mode, float now, float nextRefresh)
    {
        var spawned = false;
        while (notifications.TryDequeue(out var signal))
        {
            if (signal is { } id) pending[id.Raw] = (id, now + RecoverySeconds);
            spawned = true;
        }

        var newPrimary = primary != null && !Contains(primary);
        var scan = spawned || newPrimary || now >= nextScan;
        if (scan)
        {
            seen.Clear();
            foreach (var boss in game.GetBloons())
            {
                if (!IsBoss(boss)) continue;
                var id = boss.Id;
                seen.Add(id.Raw);
                // Only the bridge can confirm a new or reused ID. The factory
                // may keep returning an old, apparently healthy instance.
                if (!Contains(boss) || boss.Health <= 0)
                    pending.TryAdd(id.Raw, (id, now + RecoverySeconds));
            }
            // A bridge-confirmed boss can precede the factory by several scans.
            // Recheck missing IDs once without extending existing deadlines.
            foreach (var (boss, rank) in Active)
                if (!seen.Contains(rank.Id) && IsActiveBoss(boss) && boss.Id.Raw == rank.Id)
                    pending.TryAdd(rank.Id, (boss.Id, now));

            // Retry an early notification once, then probe only missing IDs.
            nextScan = spawned || (newPrimary && !seen.Contains(primary.Id.Raw)) ? nextRefresh : now + RecoverySeconds;
        }
        if (primary != null) Register(primary);
        foreach (var (raw, request) in pending)
        {
            var boss = game.bridge.GetBloonFromId(request.Id);
            if (IsActiveBoss(boss)) Register(boss);
            else
            {
                known.Remove(raw);
                if (now >= request.Deadline) pending.Remove(raw);
            }
        }

        RefreshRanks(mode);
        return scan;
    }

    internal void RefreshRanks(BossSortMode mode)
    {
        Active.Clear();
        foreach (var (raw, boss) in known)
        {
            if (IsActiveBoss(boss) && boss.Id.Raw == raw) Active.Add((boss, Rank(boss, raw, mode)));
            else known.Remove(raw);
        }
        Active.Sort((a, b) => a.Rank.CompareTo(b.Rank, mode));
    }

    private void Register(Bloon boss)
    {
        var id = boss.Id.Raw;
        pending.Remove(id);
        known[id] = boss;
    }

    private bool Contains(Bloon boss) => known.TryGetValue(boss.Id.Raw, out var cached) &&
        !cached.WasCollected && cached.Pointer == boss.Pointer;

    private static BossRank Rank(Bloon boss, uint id, BossSortMode mode)
    {
        if (mode is BossSortMode.LowestHp or BossSortMode.HighestHp)
            return new BossRank(id, Health: boss.Health);
        if (mode == BossSortMode.TrackProgress && boss.path is { WasCollected: false } path)
            return BossRank.FromPath(id, boss.DistanceTraveled, path.Length);
        return new BossRank(id);
    }

    private static bool IsBoss(Bloon boss) => boss != null && !boss.WasCollected && !boss.IsDestroyed &&
        boss.bloonModel is { isBoss: true, isBossSegment: false };

    internal static bool IsActiveBoss(Bloon boss) => IsBoss(boss) && boss.Health > 0;
}
