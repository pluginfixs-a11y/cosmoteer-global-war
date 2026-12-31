using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>7.7 G2: perf metrics, pending cap and anti-deadlock budget guarantees.</summary>
public class Stage77Tests
{
    private const ulong Seed = 20261231UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    // ---------- PerfMetrics ----------

    [Fact]
    public void PerfMetrics_Compute_AvgMinP5P95Max()
    {
        PerfMetrics empty = PerfMetrics.Compute(Array.Empty<double>());
        Assert.Equal(0, empty.Frames);
        Assert.Equal(0.0, empty.FpsAvg);
        Assert.Equal(0.0, empty.FpsP5);

        PerfMetrics nullMetrics = PerfMetrics.Compute(null!);
        Assert.Equal(0, nullMetrics.Frames);

        PerfMetrics m = PerfMetrics.Compute(new[] { 10.0, 20.0, 30.0, 40.0, 50.0 });
        Assert.Equal(5, m.Frames);
        Assert.Equal(30.0, m.FrameMsAvg, 3);
        Assert.Equal(50.0, m.FrameMsMax, 3);
        Assert.Equal(48.0, m.FrameMsP95, 3);
        Assert.Equal(1000.0 / 30.0, m.FpsAvg, 3);
        Assert.Equal(1000.0 / 50.0, m.FpsMin, 3);
        Assert.Equal(1000.0 / 48.0, m.FpsP5, 3);

        // Invalid samples are ignored: p5 = 1000 / p95, fpsAvg = 1000 / avg(frameMs).
        PerfMetrics filtered = PerfMetrics.Compute(new[] { double.NaN, -5.0, 10.0, double.PositiveInfinity, double.NegativeInfinity });
        Assert.Equal(1, filtered.Frames);
        Assert.Equal(10.0, filtered.FrameMsAvg, 3);
        Assert.Equal(100.0, filtered.FpsAvg, 3);
        Assert.Equal(100.0, filtered.FpsMin, 3);
        Assert.Equal(100.0, filtered.FpsP5, 3);
        Assert.Equal(0.0, PerfMetrics.Compute(new[] { double.NaN, -1.0 }).Frames);
    }

    [Fact]
    public void DematFailureStreak_AccumulatesAcrossBackoff_AndFailsClosedOnlyWhenBreaking()
    {
        // iceman-08/12: consecutive failures accumulate across backoff windows.
        Assert.Equal(1, StrategyRuntimeRules.NextDematFailureCount(-1));
        Assert.Equal(1, StrategyRuntimeRules.NextDematFailureCount(0));
        Assert.Equal(2, StrategyRuntimeRules.NextDematFailureCount(1));
        Assert.Equal(3, StrategyRuntimeRules.NextDematFailureCount(2));
        Assert.False(StrategyRuntimeRules.ShouldFailClosedBreakingDemat(2, inPendingBreak: true, maxAttempts: 3));
        Assert.True(StrategyRuntimeRules.ShouldFailClosedBreakingDemat(3, inPendingBreak: true, maxAttempts: 3));
        Assert.False(StrategyRuntimeRules.ShouldFailClosedBreakingDemat(5, inPendingBreak: false, maxAttempts: 3));
        Assert.False(StrategyRuntimeRules.ShouldFailClosedBreakingDemat(5, inPendingBreak: true, maxAttempts: 0));
    }

    // ---------- planner anti-deadlock at the Q143 A budget (100) ----------

    [Fact]
    public void Plan_TwoPendingPairs_AtBudget100_AllSidesMaterialized_NoDeadlock()
    {
        Assert.Equal(StrategyConstants.RealShipBudget + StrategyConstants.CriticalOverBudgetShips, StrategyConstants.MaxPendingShips);
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(1000f, 0f), ShipCount = 50, IsPendingPair = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 2, Position = new WorldVector2(1000f, 0f), ShipCount = 50, IsPendingPair = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 3, Position = new WorldVector2(2000f, 0f), ShipCount = 30, IsPendingPair = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 4, Position = new WorldVector2(2000f, 0f), ShipCount = 30, IsPendingPair = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 5, Position = new WorldVector2(3000f, 0f), ShipCount = 50, IsCritical = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 6, Position = new WorldVector2(4000f, 0f), ShipCount = 10 }
        };
        var pinned = new HashSet<long>
        {
            MaterializationPlanner.Key(StrategyRecordKind.Fleet, 5)
        };
        MaterializationPlan plan = MaterializationPlanner.Plan(records, pinned, anchors, shipBudget: 100);
        // All four pending-pair sides are materialized (anti-deadlock), pinned critical 50 stays too;
        // non-pending 10 fits? total after pending = 210 > 100, so it must NOT be materialized.
        Assert.Contains(plan.ToMaterialize, r => r.Id == 1);
        Assert.Contains(plan.ToMaterialize, r => r.Id == 2);
        Assert.Contains(plan.ToMaterialize, r => r.Id == 3);
        Assert.Contains(plan.ToMaterialize, r => r.Id == 4);
        Assert.DoesNotContain(plan.ToMaterialize, r => r.Id == 6);
        Assert.DoesNotContain(plan.ToDematerialize, r => r.Id >= 1 && r.Id <= 4);
        Assert.Equal(210, plan.PinnedShipsAfter);
    }

    [Fact]
    public void Plan_PinnedVsUnpinned_PendingSideAlwaysGetsRealShips()
    {
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 10, Position = new WorldVector2(1000f, 0f), ShipCount = 80, IsCritical = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(20_000f, 0f), ShipCount = 50, IsPendingPair = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 2, Position = new WorldVector2(20_000f, 0f), ShipCount = 50, IsPendingPair = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 11, Position = new WorldVector2(1000f, 0f), ShipCount = 10 }
        };
        var pinned = new HashSet<long> { MaterializationPlanner.Key(StrategyRecordKind.Fleet, 10) };
        MaterializationPlan plan = MaterializationPlanner.Plan(records, pinned, anchors, shipBudget: 100);
        Assert.Contains(plan.ToMaterialize, r => r.Id == 1);
        Assert.Contains(plan.ToMaterialize, r => r.Id == 2);
        Assert.DoesNotContain(plan.ToMaterialize, r => r.Id == 11);
    }

    // ---------- Core pending caps (MaxPendingPairs / MaxPendingShips) ----------

    private static StrategyState BaseState()
    {
        var state = new StrategyState { Version = 1, Seed = Seed, Tick = 0 };
        state.Factions = FactionState.CreateInitial();
        state.Tuning = new StrategyTuning { MinCapitulationTick = 1_000_000 };
        return state;
    }

    private static FleetRecord Fleet(int id, int faction, WorldVector2 pos, int ships)
    {
        var fleet = new FleetRecord
        {
            Id = id,
            FactionId = faction,
            Kind = FleetKind.Large,
            Position = pos,
            PatrolCenter = pos,
            HomeStationId = 0,
            State = FleetState.Patrol
        };
        for (int i = 0; i < ships; i++)
        {
            fleet.Ships.Add(new ShipRecord
            {
                Id = 100000 + id * 1000 + i,
                BlueprintId = "Falconet",
                Role = ShipRole.Combat,
                FactionId = faction,
                Class = ShipClass.Small,
                Position = pos,
                HealthFraction = 1f,
                Supplies = 100f
            });
        }
        return fleet;
    }

    private static StrategyTickContext Context(WorldVector2 anchor)
    {
        var ctx = new StrategyTickContext { World = World.Value };
        ctx.PlayerAnchors.Add(anchor);
        return ctx;
    }

    [Fact]
    public void TickContacts_PendingPairCap_CapsNewPairs_AndSkipsAutoBattle()
    {
        StrategyState state = BaseState();
        int pairs = StrategyConstants.MaxPendingPairs + 1;
        float ringRadius = 25_000f;
        for (int i = 0; i < pairs; i++)
        {
            float angle = i * 2f * MathF.PI / pairs;
            var center = new WorldVector2(MathF.Cos(angle) * ringRadius, MathF.Sin(angle) * ringRadius);
            state.Fleets.Add(Fleet(1 + i * 2, 0, new WorldVector2(center.X - 400f, center.Y), 1));
            state.Fleets.Add(Fleet(2 + i * 2, 1, new WorldVector2(center.X + 400f, center.Y), 1));
        }
        var ctx = Context(new WorldVector2(0f, 0f));
        StrategySim.Tick(state, ctx);
        Assert.Equal(StrategyConstants.MaxPendingPairs, state.PendingPairs.Count);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        string[] first = state.PendingPairs.ToArray();
        // Existing pairs survive; no new pair opens above the cap and nothing falls into auto-battle.
        StrategySim.Tick(state, ctx);
        Assert.Equal(StrategyConstants.MaxPendingPairs, state.PendingPairs.Count);
        Assert.Equal(first, state.PendingPairs.ToArray());
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
    }

    [Fact]
    public void TickContacts_PendingShipCap_NewPairAboveLimitDoesNotOpen()
    {
        StrategyState state = BaseState();
        int heavyShips = StrategyConstants.MaxPendingShips / 2;
        // Pair 1 at x=-10km (fills MaxPendingShips = 300 ships), pair 2 at x=+10km (2 ships) must wait.
        state.Fleets.Add(Fleet(1, 0, new WorldVector2(-10_000f - 400f, 0f), heavyShips));
        state.Fleets.Add(Fleet(2, 1, new WorldVector2(-10_000f + 400f, 0f), heavyShips));
        state.Fleets.Add(Fleet(3, 0, new WorldVector2(10_000f - 400f, 0f), 1));
        state.Fleets.Add(Fleet(4, 1, new WorldVector2(10_000f + 400f, 0f), 1));
        var ctx = Context(new WorldVector2(0f, 0f));
        StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:F2" }, state.PendingPairs.ToArray());
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
    }

    private static StationRecord Station(int id, int faction, WorldVector2 pos)
    {
        return new StationRecord
        {
            Id = id,
            FactionId = faction,
            Kind = StrategicPointKind.Station,
            Position = pos,
            RadiusMeters = 500f,
            Health = 1f,
            Defense = 1f,
            IsMaterialized = true,
            Inventory = new SortedDictionary<string, float>(StringComparer.Ordinal)
        };
    }

    [Fact]
    public void TickContacts_StationFleetCap_EqualityOpens_AboveLimitWaits_AndPairSurvives()
    {
        StrategyState state = BaseState();
        int cap = StrategyConstants.MaxPendingShips;
        state.Stations.Add(Station(10, 1, new WorldVector2(0f, 0f)));
        state.Stations.Add(Station(11, 1, new WorldVector2(20_000f, 0f)));
        FleetRecord first = Fleet(1, 0, new WorldVector2(-400f, 0f), cap);
        first.State = FleetState.Attack;
        first.TargetStationId = 10;
        FleetRecord extra = Fleet(2, 0, new WorldVector2(20_000f - 400f, 0f), 1);
        extra.State = FleetState.Attack;
        extra.TargetStationId = 11;
        state.Fleets.Add(first);
        state.Fleets.Add(extra);
        var ctx = Context(new WorldVector2(0f, 0f));
        StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:S10" }, state.PendingPairs.ToArray());
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        // Existing station pair survives on the next tick while the ship cap is full.
        StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:S10" }, state.PendingPairs.ToArray());
    }

    [Fact]
    public void TickContacts_PendingShipCap_SharedFleetInTwoPairs_DeduplicatesUnitShips()
    {
        StrategyState state = BaseState();
        // F1 (100) in contact with F2 (100) and F3 (100): 300 distinct ships == MaxPendingShips.
        // Double-counting the shared F1 would sum to 400 and wrongly block the second pair.
        state.Fleets.Add(Fleet(1, 0, new WorldVector2(0f, 0f), 100));
        state.Fleets.Add(Fleet(2, 1, new WorldVector2(-400f, 0f), 100));
        state.Fleets.Add(Fleet(3, 1, new WorldVector2(400f, 0f), 100));
        var ctx = Context(new WorldVector2(0f, 0f));
        StrategySim.Tick(state, ctx);
        Assert.Equal(2, state.PendingPairs.Count);
        Assert.Contains("F1:F2", state.PendingPairs);
        Assert.Contains("F1:F3", state.PendingPairs);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
    }

    [Fact]
    public void TickContacts_PendingShipCap_EqualityBoundaryOpens_AndSurvivesNextTick()
    {
        StrategyState state = BaseState();
        int half = StrategyConstants.MaxPendingShips / 2;
        state.Fleets.Add(Fleet(1, 0, new WorldVector2(-400f, 0f), half));
        state.Fleets.Add(Fleet(2, 1, new WorldVector2(400f, 0f), half));
        var ctx = Context(new WorldVector2(0f, 0f));
        StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:F2" }, state.PendingPairs.ToArray());
        StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:F2" }, state.PendingPairs.ToArray());
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
    }

    [Fact]
    public void TickContacts_PendingShipCap_SingleOversizedPairOpens_NoHang_AndExtraHeavyPairStaysCapped()
    {
        StrategyState state = BaseState();
        int aShips = StrategyConstants.MaxPendingShips / 2 + 1;
        int bShips = StrategyConstants.MaxPendingShips - aShips + 1;
        state.Fleets.Add(Fleet(1, 0, new WorldVector2(-400f, 0f), aShips));
        state.Fleets.Add(Fleet(2, 1, new WorldVector2(400f, 0f), bShips));
        var ctx = Context(new WorldVector2(0f, 0f));
        StrategySim.Tick(state, ctx);
        // A single pair above MaxPendingShips cannot auto-battle (nearPlayer), so the cap must not strand it.
        Assert.Equal(new[] { "F1:F2" }, state.PendingPairs.ToArray());
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        // Once that heavy pair is pending, a second heavy pair is still blocked by the cap.
        state.Fleets.Add(Fleet(3, 0, new WorldVector2(10_000f - 400f, 0f), 150));
        state.Fleets.Add(Fleet(4, 1, new WorldVector2(10_000f + 400f, 0f), 150));
        StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:F2" }, state.PendingPairs.ToArray());
    }

    [Fact]
    public void TickContacts_PendingShipCap_TwoAlreadyPinnedSides_AllowOversizedPairWithOtherPending()
    {
        StrategyState state = BaseState();
        state.Fleets.Add(Fleet(1, 0, new WorldVector2(-400f, 0f), 1));
        state.Fleets.Add(Fleet(2, 1, new WorldVector2(400f, 0f), 1));
        FleetRecord heavyA = Fleet(3, 0, new WorldVector2(20_000f - 400f, 0f), 200);
        FleetRecord heavyB = Fleet(4, 1, new WorldVector2(20_000f + 400f, 0f), 200);
        heavyA.Ships[0].IsPinned = true;
        heavyB.Ships[0].IsPinned = true;
        state.Fleets.Add(heavyA);
        state.Fleets.Add(heavyB);
        var ctx = Context(new WorldVector2(0f, 0f));
        StrategySim.Tick(state, ctx);
        Assert.Equal(2, state.PendingPairs.Count);
        Assert.Contains("F1:F2", state.PendingPairs);
        Assert.Contains("F3:F4", state.PendingPairs);
    }

    [Fact]
    public void Plan_PendingOutsideEnterRadius_NotEvicted_AndBusyRecordProtected()
    {
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(60_000f, 0f), ShipCount = 10, IsPendingPair = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 2, Position = new WorldVector2(41_000f, 0f), ShipCount = 10, IsPendingPair = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 3, Position = new WorldVector2(41_000f, 0f), ShipCount = 10 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 4, Position = new WorldVector2(42_000f, 0f), ShipCount = 10 }
        };
        var pinned = new HashSet<long>
        {
            MaterializationPlanner.Key(StrategyRecordKind.Fleet, 2),
            MaterializationPlanner.Key(StrategyRecordKind.Fleet, 3),
            MaterializationPlanner.Key(StrategyRecordKind.Fleet, 4)
        };
        var busy = new HashSet<long> { MaterializationPlanner.Key(StrategyRecordKind.Fleet, 3) };
        MaterializationPlan plan = MaterializationPlanner.Plan(records, pinned, anchors, shipBudget: 30,
            materializeRadiusMeters: 30_000f, dematerializeRadiusMeters: 35_000f, busyKeys: busy);
        Assert.Contains(plan.ToMaterialize, r => r.Id == 1);
        Assert.Equal(new[] { 4 }, plan.ToDematerialize.Select(r => r.Id).ToArray());
    }
}
