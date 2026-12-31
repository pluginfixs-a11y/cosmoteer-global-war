using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Strategy;

public enum StrategyRecordKind
{
    Fleet = 0,
    Convoy = 1,
    /// <summary>H1-M6: strategic station record kind (no physical materialization until stage 7.1/8; never part of a pending pair).</summary>
    Station = 2
}

public sealed class PlannerRecord
{
    public StrategyRecordKind Kind { get; set; }
    public int Id { get; set; }
    public WorldVector2 Position { get; set; }
    public int ShipCount { get; set; }
    /// <summary>High-priority eviction protection (CoalitionA/CoalitionB, StrategyRules.IsCritical): evicted only after all non-critical records.</summary>
    public bool IsCritical { get; set; }
    /// <summary>Unit is part of an active pending real-battle pair: never dematerialized, materialized out-of-radius/over-budget.</summary>
    public bool IsPendingPair { get; set; }
    /// <summary>7.6: pair exceeded the out-of-zone grace window (PendingBreaks): force-dematerialize pinned records even inside a pending pair; never materialize.</summary>
    public bool IsBreaking { get; set; }
}

public sealed class MaterializationPlan
{
    public List<PlannerRecord> ToMaterialize { get; } = new List<PlannerRecord>();
    public List<PlannerRecord> ToDematerialize { get; } = new List<PlannerRecord>();
    public int PinnedShipsBefore { get; set; }
    public int PinnedShipsAfter { get; set; }
}

/// <summary>
/// Pure, testable materialization policy: 30 km enter, 35 km exit hysteresis, whole records only,
/// budget counted in real ships (100-200), farthest non-critical records evicted first.
/// </summary>
public static class MaterializationPlanner
{
    public static MaterializationPlan Plan(
        IReadOnlyList<PlannerRecord> records,
        IReadOnlyCollection<long> pinnedKeys,
        IReadOnlyList<WorldVector2> anchors,
        int shipBudget = StrategyConstants.RealShipBudget)
    {
        return Plan(
            records,
            pinnedKeys,
            anchors,
            shipBudget,
            StrategyConstants.MaterializeRadiusMeters,
            StrategyConstants.DematerializeRadiusMeters);
    }

    public static MaterializationPlan Plan(
        IReadOnlyList<PlannerRecord> records,
        IReadOnlyCollection<long> pinnedKeys,
        IReadOnlyList<WorldVector2> anchors,
        int shipBudget,
        float materializeRadiusMeters,
        float dematerializeRadiusMeters,
        IReadOnlyCollection<long>? busyKeys = null)
    {
        if (records == null)
        {
            throw new ArgumentNullException(nameof(records));
        }
        if (pinnedKeys == null)
        {
            throw new ArgumentNullException(nameof(pinnedKeys));
        }
        if (anchors == null)
        {
            throw new ArgumentNullException(nameof(anchors));
        }
        if (shipBudget < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(shipBudget));
        }
        if (!float.IsFinite(materializeRadiusMeters) || !float.IsFinite(dematerializeRadiusMeters)
            || materializeRadiusMeters < 0f || dematerializeRadiusMeters < 0f
            || materializeRadiusMeters > dematerializeRadiusMeters)
        {
            throw new ArgumentOutOfRangeException(nameof(materializeRadiusMeters), "Materialization radii must be finite, non-negative and materialize <= dematerialize");
        }
        var plan = new MaterializationPlan();
        var pinned = new HashSet<long>(pinnedKeys);
        // H1-M1: records with an active materialization/dematerialization job are neither
        // dematerialized nor re-materialized; they still reserve their ship budget like pinned records.
        var busy = busyKeys == null ? new HashSet<long>() : new HashSet<long>(busyKeys);
        var byKey = new Dictionary<long, PlannerRecord>();
        var distances = new Dictionary<long, float>();
        // T27: canonical order BEFORE de-duplication so the duplicate winner never depends on input order.
        var recordsSorted = new List<PlannerRecord>(records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            PlannerRecord r = records[i];
            if (r == null || r.ShipCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(records), "Planner record is null or has negative ShipCount");
            }
            recordsSorted.Add(r);
        }
        recordsSorted.Sort((a, b) =>
        {
            int c = a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Id.CompareTo(b.Id);
            if (c != 0) return c;
            c = a.Position.X.CompareTo(b.Position.X);
            if (c != 0) return c;
            c = a.Position.Y.CompareTo(b.Position.Y);
            if (c != 0) return c;
            c = a.ShipCount.CompareTo(b.ShipCount);
            if (c != 0) return c;
            c = a.IsCritical.CompareTo(b.IsCritical);
            if (c != 0) return c;
            return a.IsPendingPair.CompareTo(b.IsPendingPair);
        });
        var seenKeys = new HashSet<long>();
        int write = 0;
        for (int i = 0; i < recordsSorted.Count; i++)
        {
            PlannerRecord r = recordsSorted[i];
            if (seenKeys.Add(Key(r.Kind, r.Id)))
            {
                recordsSorted[write++] = r;
            }
        }
        if (write < recordsSorted.Count)
        {
            recordsSorted.RemoveRange(write, recordsSorted.Count - write);
        }
        for (int i = 0; i < recordsSorted.Count; i++)
        {
            PlannerRecord r = recordsSorted[i];
            long key = Key(r.Kind, r.Id);
            byKey[key] = r;
            distances[key] = NearestDistance(r.Position, anchors);
        }

        // 1. Dematerialize pinned records beyond the exit radius (hysteresis).
        // Critical records (units in an active pending battle pair) are never dematerialized out
        // from under the real-battle contract: the pair must keep both sides materialized.
        var keptPinned = new List<PlannerRecord>();
        var dematKeys = new HashSet<long>();
        foreach (PlannerRecord r in recordsSorted)
        {
            long key = Key(r.Kind, r.Id);
            if (busy.Contains(key))
            {
                // A job in flight keeps its ships reserved (and is never dematerialized mid-flight).
                keptPinned.Add(r);
                continue;
            }
            if (!pinned.Contains(key))
            {
                continue;
            }
            // 7.6: a zone-broken pending pair is force-dematerialized bypassing IsPendingPair protection.
            if (r.IsBreaking)
            {
                plan.ToDematerialize.Add(r);
                dematKeys.Add(key);
                continue;
            }
            if (r.IsPendingPair)
            {
                keptPinned.Add(r);
                continue;
            }
            if (!anchors.Any() || distances[key] > dematerializeRadiusMeters)
            {
                plan.ToDematerialize.Add(r);
                dematKeys.Add(key);
            }
            else
            {
                keptPinned.Add(r);
            }
        }

        // 2. Evict farthest pinned records until the ship budget fits: non-critical first, then
        // critical (CoalitionA/CoalitionB) only if the budget still overflows. Pending pairs and
        // busy jobs are never evicted.
        int pinnedShips = 0;
        for (int i = 0; i < keptPinned.Count; i++)
        {
            pinnedShips += keptPinned[i].ShipCount;
        }
        plan.PinnedShipsBefore = pinnedShips;
        if (pinnedShips > shipBudget)
        {
            var evictOrder = new List<PlannerRecord>(keptPinned);
            evictOrder.Sort((a, b) =>
            {
                long ka = Key(a.Kind, a.Id);
                long kb = Key(b.Kind, b.Id);
                int da = distances[ka].CompareTo(distances[kb]);
                if (da != 0)
                {
                    return -da;
                }
                return ka.CompareTo(kb);
            });
            var evictSet = new HashSet<long>();
            for (int phase = 0; phase < 2 && pinnedShips > shipBudget; phase++)
            {
                bool criticalPhase = phase == 1;
                foreach (PlannerRecord r in evictOrder)
                {
                    if (pinnedShips <= shipBudget)
                    {
                        break;
                    }
                    if (r.IsCritical != criticalPhase)
                    {
                        continue;
                    }
                    long key = Key(r.Kind, r.Id);
                    if (r.IsPendingPair || busy.Contains(key) || evictSet.Contains(key))
                    {
                        continue;
                    }
                    evictSet.Add(key);
                    dematKeys.Add(key);
                    pinnedShips -= r.ShipCount;
                    plan.ToDematerialize.Add(r);
                }
            }
            keptPinned.RemoveAll(r => evictSet.Contains(Key(r.Kind, r.Id)));
        }
        plan.PinnedShipsAfter = pinnedShips;

        // 3. Materialize unpinned records inside the enter radius, whole records only, budget in ships.
        // 7.7 G2 anti-deadlock: pending-pair records are prioritized and always materialized, even
        // outside the enter radius and over shipBudget (Core caps them at MaxPendingShips), so the
        // other side of a pinned-vs-unpinned contact always gets real ships.
        // IsCritical (CoalitionA/CoalitionB) does NOT bypass the enter radius or the budget here: it only
        // makes already-pinned critical records evicted after all non-critical records in step 2.
        var candidates = new List<PlannerRecord>();
        foreach (PlannerRecord r in recordsSorted)
        {
            long key = Key(r.Kind, r.Id);
            // Pinned records stay materialized; a record evicted this pass must leave, not rematerialize.
            // 7.6: breaking records are never (re)materialized, even when unpinned.
            if (pinned.Contains(key) || dematKeys.Contains(key) || busy.Contains(key) || r.IsBreaking)
            {
                continue;
            }
            if (r.ShipCount <= 0)
            {
                continue;
            }
            if (r.IsPendingPair || (anchors.Any() && distances[key] <= materializeRadiusMeters))
            {
                candidates.Add(r);
            }
        }
        candidates.Sort((a, b) =>
        {
            if (a.IsPendingPair != b.IsPendingPair)
            {
                return a.IsPendingPair ? -1 : 1;
            }
            long ka = Key(a.Kind, a.Id);
            long kb = Key(b.Kind, b.Id);
            int d = distances[ka].CompareTo(distances[kb]);
            if (d != 0)
            {
                return d;
            }
            return ka.CompareTo(kb);
        });
        int total = pinnedShips;
        foreach (PlannerRecord r in candidates)
        {
            // 7.7 G2 anti-deadlock: a pending pair opened by Core must always get real ships for both
            // sides (Core caps pending ships at StrategyConstants.MaxPendingShips); non-pending records
            // stay strictly within shipBudget. Pending records are sorted first (see candidates.Sort).
            if (!r.IsPendingPair && total + r.ShipCount > shipBudget)
            {
                continue;
            }
            total += r.ShipCount;
            plan.ToMaterialize.Add(r);
        }
        plan.PinnedShipsAfter = total;
        return plan;
    }

    private static float NearestDistance(WorldVector2 pos, IReadOnlyList<WorldVector2> anchors)
    {
        float best = float.MaxValue;
        for (int i = 0; i < anchors.Count; i++)
        {
            float d = pos.DistanceSquaredTo(anchors[i]);
            if (d < best)
            {
                best = d;
            }
        }
        return best == float.MaxValue ? float.MaxValue : MathF.Sqrt(best);
    }

    public static long Key(StrategyRecordKind kind, int id)
    {
        return ((long)(int)kind << 32) | (uint)id;
    }

    public static long Key(FleetRecord fleet)
    {
        return Key(StrategyRecordKind.Fleet, fleet.Id);
    }

    public static long Key(ConvoyRecord convoy)
    {
        return Key(StrategyRecordKind.Convoy, convoy.Id);
    }
}
