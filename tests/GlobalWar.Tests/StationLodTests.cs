using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class StationLodTests
{
    private const ulong Seed = 20261226UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    [Fact]
    public void TagRules_OnlyStationSuffixParses()
    {
        string tag = StationTagRules.TagFor(20042);
        Assert.Equal("globalwar.strat.S20042", tag);
        Assert.True(StationTagRules.TryParse(tag, out int id));
        Assert.Equal(20042, id);
        Assert.False(StationTagRules.TryParse("globalwar.strat.20042", out _));
        Assert.False(StationTagRules.TryParse("globalwar.strat.S", out _));
        Assert.False(StationTagRules.TryParse("globalwar.strat.S12x", out _));
        Assert.False(StationTagRules.TryParse("globalwar.strat.S-5", out _));
        Assert.False(StationTagRules.TryParse("globalwar.strat.S0", out _));
        Assert.False(StationTagRules.TryParse(null, out _));
    }

    [Fact]
    public void BlueprintCatalog_CoversAllKindsAndFactions()
    {
        foreach (StrategicPointKind kind in Enum.GetValues<StrategicPointKind>())
        {
            for (int faction = 0; faction <= StrategyFactions.Mercenaries; faction++)
            {
                string id = StationBlueprintCatalog.BlueprintFor(faction, kind);
                Assert.False(string.IsNullOrWhiteSpace(id), "missing blueprint for " + faction + "/" + kind);
                Assert.Contains(id, StationBlueprintCatalog.AllIds());
            }
        }
        Assert.Equal("Med Imperium Trade Station", StationBlueprintCatalog.BlueprintFor(StrategyFactions.CoalitionA, StrategicPointKind.Station));
        Assert.Equal("Small Cabal Trade Station", StationBlueprintCatalog.BlueprintFor(StrategyFactions.CoalitionB, StrategicPointKind.Deposit));
        Assert.Equal("Inconspicuous Wreckage", StationBlueprintCatalog.BlueprintFor(StrategyFactions.Pirates, StrategicPointKind.Base));
        Assert.Equal("Promise of Providence", StationBlueprintCatalog.BlueprintFor(StrategyFactions.Pirates, StrategicPointKind.Shipyard));
        Assert.Equal("Promise of Providence", StationBlueprintCatalog.BlueprintFor(StrategyFactions.Pirates, StrategicPointKind.RadarTower));
        Assert.True(StationBlueprintCatalog.IsCivilian(StrategicPointKind.Hub));
        Assert.False(StationBlueprintCatalog.IsCivilian(StrategicPointKind.RadarTower));
        Assert.Throws<ArgumentOutOfRangeException>(() => StationBlueprintCatalog.BlueprintFor(99, StrategicPointKind.Station));
        Assert.Equal(16, StationBlueprintCatalog.AllIds().Count);
        Assert.Equal(16, StationBlueprintCatalog.AllIds().Distinct().Count());
    }

    [Fact]
    public void Planner_EnterExitHysteresis_AndBudget()
    {
        var anchors = new[] { new WorldVector2(0f, 0f) };
        StationRecord Make(int id, float x, bool materialized = false)
        {
            return new StationRecord
            {
                Id = id,
                Kind = StrategicPointKind.Station,
                FactionId = 0,
                Position = new WorldVector2(x, 0f),
                RadiusMeters = 800f,
                Health = 1f,
                IsMaterialized = materialized
            };
        }
        // Enter 30 km, exit 35 km: 32 km is not materialized, an already materialized one stays.
        StationRecord near = Make(1, 20_000f);
        StationRecord midOff = Make(2, 32_000f);
        StationRecord midOn = Make(3, 32_000f, materialized: true);
        StationRecord far = Make(4, 40_000f, materialized: true);
        StationMaterializationPlan plan = StationMaterializationPlanner.Plan(new[] { near, midOff, midOn, far }, anchors);
        Assert.Equal(new[] { 1 }, plan.ToMaterialize.Select(s => s.Id).ToArray());
        Assert.Equal(new[] { 4 }, plan.ToDematerialize.Select(s => s.Id).ToArray());

        // Empty anchors dematerialize everything materialized.
        StationMaterializationPlan noAnchors = StationMaterializationPlanner.Plan(new[] { near, midOn }, Array.Empty<WorldVector2>());
        Assert.Empty(noAnchors.ToMaterialize);
        Assert.Equal(new[] { 3 }, noAnchors.ToDematerialize.Select(s => s.Id).ToArray());
    }

    [Fact]
    public void Planner_BudgetEvictsFarthest_DeterministicTie()
    {
        var anchors = new[] { new WorldVector2(0f, 0f) };
        var stations = new List<StationRecord>();
        for (int i = 1; i <= 18; i++)
        {
            stations.Add(new StationRecord
            {
                Id = 100 + i,
                Kind = StrategicPointKind.Station,
                FactionId = 0,
                Position = new WorldVector2(i == 18 ? 1000f : i * 1000f, 0f),
                RadiusMeters = 800f,
                Health = 1f,
                IsMaterialized = i == 18
            });
        }
        // 18 alive stations inside 30 km, budget 16: 118 (id 118 at 1000 m) is already materialized and kept; 16 of the 17 candidates 101..117 fit, so the plan materializes 16 and keeps 16 total.
        StationMaterializationPlan plan = StationMaterializationPlanner.Plan(stations, anchors);
        int total = stations.Count(s => s.IsMaterialized) - plan.ToDematerialize.Count + plan.ToMaterialize.Count;
        Assert.Equal(StrategyConstants.StationSlotBudget, total);
        // iceman-05: exact IDs - pinned 118 (tie at 1000 m) stays, nearest 101..115 fill the budget,
        // farther 116/117 wait.
        Assert.Empty(plan.ToDematerialize);
        Assert.Equal(Enumerable.Range(101, 15).ToArray(), plan.ToMaterialize.Select(s => s.Id).ToArray());

        // Explicit eviction: budget 2 with 2 materialized far and 1 near candidate.
        var evict = new[]
        {
            new StationRecord { Id = 1, Position = new WorldVector2(10_000f, 0f), Health = 1f, IsMaterialized = true, Kind = StrategicPointKind.Station },
            new StationRecord { Id = 2, Position = new WorldVector2(12_000f, 0f), Health = 1f, IsMaterialized = true, Kind = StrategicPointKind.Station },
            new StationRecord { Id = 3, Position = new WorldVector2(100f, 0f), Health = 1f, Kind = StrategicPointKind.Station }
        };
        StationMaterializationPlan small = StationMaterializationPlanner.Plan(evict, anchors, budget: 2);
        Assert.Equal(new[] { 2 }, small.ToDematerialize.Select(s => s.Id).ToArray());
        Assert.Equal(new[] { 3 }, small.ToMaterialize.Select(s => s.Id).ToArray());

        // Busy station is never evicted: with the only kept station busy the nearby candidate waits.
        StationMaterializationPlan busyPlan = StationMaterializationPlanner.Plan(evict, anchors, new[] { 1 }, budget: 1);
        Assert.DoesNotContain(busyPlan.ToDematerialize, s => s.Id == 1);
        Assert.Empty(busyPlan.ToMaterialize);
    }

    [Fact]
    public void Planner_SkipsDeadAndBusy_AndRematAfterRebuild()
    {
        var anchors = new[] { new WorldVector2(0f, 0f) };
        var dead = new StationRecord { Id = 1, Position = new WorldVector2(1000f, 0f), Health = 0f, IsMaterialized = true, Kind = StrategicPointKind.Station };
        var zeroHealth = new StationRecord { Id = 2, Position = new WorldVector2(1000f, 0f), Health = 0f, IsMaterialized = false, Kind = StrategicPointKind.Station };
        var busy = new StationRecord { Id = 3, Position = new WorldVector2(1000f, 0f), Health = 1f, IsMaterialized = true, Kind = StrategicPointKind.Station };
        var candidate = new StationRecord { Id = 4, Position = new WorldVector2(1000f, 0f), Health = 1f, IsMaterialized = false, Kind = StrategicPointKind.Station };
        StationMaterializationPlan plan = StationMaterializationPlanner.Plan(new[] { dead, zeroHealth, busy, candidate }, anchors, new[] { 3 });
        Assert.Contains(plan.ToDematerialize, s => s.Id == 1);
        Assert.DoesNotContain(plan.ToMaterialize, s => s.Id == 2);
        Assert.DoesNotContain(plan.ToDematerialize, s => s.Id == 3);
        Assert.Contains(plan.ToMaterialize, s => s.Id == 4);

        // Destroyed -> rebuilt (StationBuilt: DestroyedAtTick=0, Health=1) -> candidate again.
        dead.IsMaterialized = false;
        dead.DestroyedAtTick = 500;
        plan = StationMaterializationPlanner.Plan(new[] { dead }, anchors);
        Assert.Empty(plan.ToMaterialize);
        dead.DestroyedAtTick = 0;
        dead.Health = 1f;
        plan = StationMaterializationPlanner.Plan(new[] { dead }, anchors);
        Assert.Equal(new[] { 1 }, plan.ToMaterialize.Select(s => s.Id).ToArray());
    }

    [Fact]
    public void TickStationSieges_SuppressedForMaterializedStation()
    {
        StrategyState Build(out StationRecord station, out FleetRecord attacker)
        {
            var state = new StrategyState { Version = 1, Seed = Seed, Tick = 2 };
            station = new StationRecord
            {
                Id = 1,
                Kind = StrategicPointKind.Station,
                FactionId = StrategyFactions.CoalitionA,
                Position = new WorldVector2(50_000f, 0f),
                RadiusMeters = 800f,
                Health = 0.9f,
                Defense = 1f
            };
            attacker = new FleetRecord
            {
                Id = 10,
                FactionId = StrategyFactions.Pirates,
                Kind = FleetKind.Large,
                Position = station.Position,
                PatrolCenter = station.Position,
                HomeStationId = 1,
                State = FleetState.Attack,
                TargetStationId = 1
            };
            for (int i = 0; i < 4; i++)
            {
                attacker.Ships.Add(new ShipRecord
                {
                    Id = 1000 + i,
                    BlueprintId = "Marauder",
                    Role = ShipRole.Combat,
                    FactionId = attacker.FactionId,
                    Class = ShipClass.Large,
                    Position = station.Position,
                    HealthFraction = 1f,
                    Supplies = 100f,
                    Ammo = 100f,
                    Fuel = 100f
                });
            }
            state.Stations.Add(station);
            state.Fleets.Add(attacker);
            return state;
        }

        var ctx = new StrategyTickContext { World = World.Value, PlayerAnchors = new List<WorldVector2>() };
        // Materialized: the abstract siege must not touch Health/ownership/destruction for 10 ticks.
        StrategyState mat = Build(out StationRecord matStation, out _);
        matStation.IsMaterialized = true;
        for (int i = 0; i < 10; i++) StrategySim.Tick(mat, ctx);
        Assert.Equal(0.9f, matStation.Health, 4);
        Assert.Equal(StrategyFactions.CoalitionA, matStation.FactionId);
        Assert.Equal(0, matStation.DestroyedAtTick);
        Assert.DoesNotContain(mat.Events, e => e.Kind == StrategyEventKind.StationCaptured || e.Kind == StrategyEventKind.StationDestroyed);

        // Control: non-materialized station takes pirate siege damage / destruction.
        StrategyState ctrl = Build(out StationRecord ctrlStation, out _);
        for (int i = 0; i < 10 && ctrlStation.DestroyedAtTick == 0; i++) StrategySim.Tick(ctrl, ctx);
        Assert.True(ctrlStation.Health < 0.9f || ctrlStation.DestroyedAtTick > 0);
    }

    [Fact]
    public void MarkStationDestroyedByShip_EmitsEventAndIsIdempotent()
    {
        StrategyState state = GlobalWar.Core.Strategy.StrategyInitializer.Create(Seed, Radius, World.Value);
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA);
        WorldModel world = World.Value;
        long tick = state.Tick + 1;
        StrategySim.MarkStationDestroyedByShip(state, world, station, StrategyFactions.Pirates, tick);
        Assert.Equal(0f, station.Health);
        Assert.Equal(tick, station.DestroyedAtTick);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.StationDestroyed);
        int destroyedCount = state.War!.Stats!.StationsDestroyed;
        StrategySim.MarkStationDestroyedByShip(state, world, station, StrategyFactions.Pirates, tick + 5);
        Assert.Equal(tick, station.DestroyedAtTick);
        Assert.Equal(destroyedCount, state.War!.Stats!.StationsDestroyed);
    }

    [Fact]
    public void Save_Roundtrip_PreservesStationState_AndDropsMaterializedFlag()
    {
        GlobalWarSaveState save = GlobalWarStateRules.CreateNew(123456789UL, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);
        StationRecord station = save.Strategy!.Stations[0];
        StationRecord other = save.Strategy.Stations[1];
        station.Health = 0.43f;
        station.IsMaterialized = true;
        station.Defense = 2.5f;
        other.Health = 0f;
        other.DestroyedAtTick = 123;
        other.FactionId = StrategyFactions.Pirates;

        StrategyState clone = save.Strategy.CloneForSave();
        Assert.False(clone.Stations[0].IsMaterialized);
        Assert.Equal(0.43f, clone.Stations[0].Health);

        string json = GlobalWarStateCodec.Serialize(save);
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(json, out _);
        Assert.Equal(6, GlobalWarStateCodec.CurrentSchemaVersion);
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        StationRecord loadedStation = loaded.Strategy!.Stations[0];
        Assert.Equal(0.43f, loadedStation.Health);
        Assert.Equal(2.5f, loadedStation.Defense);
        Assert.False(loadedStation.IsMaterialized);
        StationRecord loadedOther = loaded.Strategy.Stations[1];
        Assert.Equal(0, loadedOther.Health);
        Assert.Equal(123, loadedOther.DestroyedAtTick);
        Assert.Equal(StrategyFactions.Pirates, loadedOther.FactionId);

        // Schema v5 (7.6): IsMaterialized is still not serialized.
        Assert.DoesNotContain("isMaterialized", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(100_000f)]
    [InlineData(300_000f)]
    [InlineData(425_000f)]
    [InlineData(600_000f)]
    public void PirateBases_AndStations_ClearGiantExtent(float radius)
    {
        foreach (ulong seed in new[] { 123456789UL, 20261226UL, 42UL })
        {
            WorldModel world = WorldGenerator.Generate(seed, radius);
            StrategyState strategy = StrategyInitializer.Create(seed, radius, world);
            foreach (AsteroidFieldRecord field in world.AsteroidFields)
            {
                if (AsteroidFieldLayout.GiantFitsField(field))
                {
                    float giantExtent = AsteroidFieldLayout.GiantMaxOffset(field) + AsteroidFieldLayout.GiantSpawnRadiusMeters;
                    Assert.True(giantExtent <= field.RadiusMeters + 0.01f,
                        "giant extent " + giantExtent + " > field radius " + field.RadiusMeters);
                }
            }
            foreach (StationRecord station in strategy.Stations)
            {
                AsteroidFieldRecord near = world.AsteroidFields
                    .OrderBy(f => f.Position.DistanceSquaredTo(station.Position))
                    .First();
                float dist = near.Position.DistanceTo(station.Position);
                if (station.StrategicPointId.HasValue)
                {
                    // World strategic point: placed before fields, fields avoid points by fieldRadius + pointRadius + margin.
                    Assert.True(dist >= near.RadiusMeters + station.RadiusMeters,
                        "world station inside field " + near.Id + ": " + dist);
                }
                else if (station.FactionId == StrategyFactions.Pirates && station.Kind == StrategicPointKind.Base)
                {
                    Assert.True(dist >= near.RadiusMeters + 1500f - 0.5f,
                        "pirate base too close to field " + near.Id + ": " + dist + " < " + (near.RadiusMeters + 1500f));
                }
                else
                {
                    Assert.True(dist >= near.RadiusMeters + 4000f - 0.5f,
                        "station too close to field " + near.Id + ": " + dist);
                }
            }
        }
    }

    [Fact]
    public void PermanentFailure_IncludesAiMissing()
    {
        Assert.True(StrategyLifecycleRules.IsPermanentMaterializeFailure("ai missing: DefensePlatform"));
        Assert.True(StrategyLifecycleRules.IsPermanentMaterializeFailure("blueprint missing: X"));
        Assert.False(StrategyLifecycleRules.IsPermanentMaterializeFailure("record missing"));
    }

    [Fact]
    public void Planner_Validation_RejectsBadInputAndBoundaries()
    {
        var anchors = new[] { new WorldVector2(0f, 0f) };
        var one = new[]
        {
            new StationRecord { Id = 1, Position = new WorldVector2(1000f, 0f), Health = 1f, IsMaterialized = true, Kind = StrategicPointKind.Station },
            new StationRecord { Id = 2, Position = new WorldVector2(2000f, 0f), Health = 1f, Kind = StrategicPointKind.Station }
        };
        Assert.Throws<ArgumentNullException>(() => StationMaterializationPlanner.Plan(null!, anchors));
        Assert.Throws<ArgumentNullException>(() => StationMaterializationPlanner.Plan(one, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => StationMaterializationPlanner.Plan(one, anchors, budget: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => StationMaterializationPlanner.Plan(one, anchors, materializeRadiusMeters: -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => StationMaterializationPlanner.Plan(one, anchors, dematerializeRadiusMeters: float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => StationMaterializationPlanner.Plan(one, anchors, materializeRadiusMeters: 40_000f, dematerializeRadiusMeters: 30_000f));
        var dup = new[]
        {
            new StationRecord { Id = 1, Position = new WorldVector2(1000f, 0f), Health = 1f, Kind = StrategicPointKind.Station },
            new StationRecord { Id = 1, Position = new WorldVector2(2000f, 0f), Health = 1f, Kind = StrategicPointKind.Station }
        };
        Assert.Throws<ArgumentException>(() => StationMaterializationPlanner.Plan(dup, anchors));

        // budget 0: everything materialized is evicted, nothing new is materialized.
        StationMaterializationPlan zeroBudget = StationMaterializationPlanner.Plan(one, anchors, budget: 0);
        Assert.Equal(new[] { 1 }, zeroBudget.ToDematerialize.Select(s => s.Id).ToArray());
        Assert.Empty(zeroBudget.ToMaterialize);

        // Negative health counts as dead: materialized one is evicted, unmaterialized one is never a candidate.
        var negative = new[]
        {
            new StationRecord { Id = 1, Position = new WorldVector2(1000f, 0f), Health = -0.5f, IsMaterialized = true, Kind = StrategicPointKind.Station },
            new StationRecord { Id = 2, Position = new WorldVector2(1000f, 0f), Health = -0.5f, Kind = StrategicPointKind.Station }
        };
        StationMaterializationPlan negPlan = StationMaterializationPlanner.Plan(negative, anchors);
        Assert.Contains(negPlan.ToDematerialize, s => s.Id == 1);
        Assert.Empty(negPlan.ToMaterialize);

        // No anchors with a busy materialized station: only the non-busy materialized one is dematerialized.
        var busy = new[]
        {
            new StationRecord { Id = 1, Position = new WorldVector2(1000f, 0f), Health = 1f, IsMaterialized = true, Kind = StrategicPointKind.Station },
            new StationRecord { Id = 2, Position = new WorldVector2(1000f, 0f), Health = 1f, IsMaterialized = true, Kind = StrategicPointKind.Station },
            new StationRecord { Id = 3, Position = new WorldVector2(1000f, 0f), Health = 1f, Kind = StrategicPointKind.Station }
        };
        StationMaterializationPlan emptyBusy = StationMaterializationPlanner.Plan(busy, Array.Empty<WorldVector2>(), new[] { 1 });
        Assert.Equal(new[] { 2 }, emptyBusy.ToDematerialize.Select(s => s.Id).ToArray());
        Assert.Empty(emptyBusy.ToMaterialize);

        // Equal radii (enter == exit): at exactly the radius the station materializes; materialized stays.
        var edge = new[]
        {
            new StationRecord { Id = 1, Position = new WorldVector2(30_000f, 0f), Health = 1f, Kind = StrategicPointKind.Station },
            new StationRecord { Id = 2, Position = new WorldVector2(30_000f, 0f), Health = 1f, IsMaterialized = true, Kind = StrategicPointKind.Station },
            new StationRecord { Id = 3, Position = new WorldVector2(30_001f, 0f), Health = 1f, IsMaterialized = true, Kind = StrategicPointKind.Station }
        };
        StationMaterializationPlan chain = StationMaterializationPlanner.Plan(edge, anchors, materializeRadiusMeters: 30_000f, dematerializeRadiusMeters: 30_000f);
        Assert.Equal(new[] { 1 }, chain.ToMaterialize.Select(s => s.Id).ToArray());
        Assert.Equal(new[] { 3 }, chain.ToDematerialize.Select(s => s.Id).ToArray());
    }

    [Fact]
    public void MarkStationDestroyedByShip_ZeroTickAndUnknownAttacker_StillDestroyed()
    {
        StrategyState state = GlobalWar.Core.Strategy.StrategyInitializer.Create(Seed, Radius, World.Value);
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        WorldModel world = World.Value;
        // The mod passes byFaction=-1 in 7.4; tick 0 (paused/first second) must still mean destroyed, never alive.
        StrategySim.MarkStationDestroyedByShip(state, world, station, -1, 0);
        Assert.Equal(0f, station.Health);
        Assert.Equal(1, station.DestroyedAtTick);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.StationDestroyed && e.FactionB == -1);
        int destroyed = state.War!.Stats!.StationsDestroyed;
        StrategySim.MarkStationDestroyedByShip(state, world, station, -1, 0);
        Assert.Equal(1, station.DestroyedAtTick);
        Assert.Equal(destroyed, state.War!.Stats!.StationsDestroyed);
    }
}
