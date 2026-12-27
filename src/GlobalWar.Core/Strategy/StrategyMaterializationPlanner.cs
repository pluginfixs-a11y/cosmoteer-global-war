using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Strategy;

public enum StrategyRecordKind
{
    Fleet = 0,
    Convoy = 1
}

public sealed class PlannerRecord
{
    public StrategyRecordKind Kind { get; set; }
    public int Id { get; set; }
    public WorldVector2 Position { get; set; }
    public int ShipCount { get; set; }
    public bool IsCritical { get; set; }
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
        float dematerializeRadiusMeters)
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
        var plan = new MaterializationPlan();
        var pinned = new HashSet<long>(pinnedKeys);
        var byKey = new Dictionary<long, PlannerRecord>();
        var distances = new Dictionary<long, float>();
        // De-duplicate in input order first (deterministic winner among duplicates), then sort.
        var seenKeys = new HashSet<long>();
        var recordsSorted = new List<PlannerRecord>(records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            PlannerRecord r = records[i];
            if (r == null || r.ShipCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(records), "Planner record is null or has negative ShipCount");
            }
            if (seenKeys.Add(Key(r.Kind, r.Id))) recordsSorted.Add(r);
        }
        recordsSorted.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Id.CompareTo(b.Id));
        for (int i = 0; i < recordsSorted.Count; i++)
        {
            PlannerRecord r = recordsSorted[i];
            long key = Key(r.Kind, r.Id);
            byKey[key] = r;
            distances[key] = NearestDistance(r.Position, anchors);
        }

        // 1. Dematerialize pinned records beyond the exit radius (hysteresis).
        var keptPinned = new List<PlannerRecord>();
        var dematKeys = new HashSet<long>();
        foreach (PlannerRecord r in recordsSorted)
        {
            long key = Key(r.Kind, r.Id);
            if (!pinned.Contains(key))
            {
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

        // 2. Evict farthest non-critical pinned records until the ship budget fits.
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
            foreach (PlannerRecord r in evictOrder)
            {
                if (pinnedShips <= shipBudget)
                {
                    break;
                }
                long key = Key(r.Kind, r.Id);
                if (r.IsCritical)
                {
                    continue;
                }
                evictSet.Add(key);
                dematKeys.Add(key);
                pinnedShips -= r.ShipCount;
                plan.ToDematerialize.Add(r);
            }
            keptPinned.RemoveAll(r => evictSet.Contains(Key(r.Kind, r.Id)));
        }
        plan.PinnedShipsAfter = pinnedShips;

        // 3. Materialize unpinned records inside the enter radius, whole records only, budget in ships.
        var candidates = new List<PlannerRecord>();
        foreach (PlannerRecord r in recordsSorted)
        {
            long key = Key(r.Kind, r.Id);
            // Pinned records stay materialized; a record evicted this pass must leave, not rematerialize.
            if (pinned.Contains(key) || dematKeys.Contains(key))
            {
                continue;
            }
            if (anchors.Any() && distances[key] <= materializeRadiusMeters && r.ShipCount > 0)
            {
                candidates.Add(r);
            }
        }
        candidates.Sort((a, b) =>
        {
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
            if (total + r.ShipCount > shipBudget)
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
