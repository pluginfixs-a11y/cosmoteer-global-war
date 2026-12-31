using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.Combat;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Territory;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class StrategyTests
{
    // Balance contract (stage 7 may update deliberately): exact expected numbers below depend on current tuning.
    private const ulong Seed = 20261226UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static StrategyState NewState() => StrategyInitializer.Create(Seed, Radius, World.Value);

    private static StrategyTickContext Context(params WorldVector2[] anchors)
    {
        return new StrategyTickContext { World = World.Value, PlayerAnchors = anchors.ToList() };
    }

    [Fact]
    public void Initializer_Deterministic_CountsPerSide_AndWithinDisk()
    {
        StrategyState a = NewState();
        StrategyState b = NewState();
        Assert.Equal(StrategyHash.Compute(a), StrategyHash.Compute(b));
        WorldModel otherWorld = WorldGenerator.Generate(Seed + 1UL, Radius);
        StrategyState otherSeed = StrategyInitializer.Create(Seed + 1UL, Radius, otherWorld);
        Assert.NotEqual(StrategyHash.Compute(a), StrategyHash.Compute(otherSeed));
        Assert.Equal(World.Value.Sectors.Count, a.Sectors.Count);
        float maxR = Radius * StrategyInitializer.MaxPositionFraction + 1f;

        foreach (int faction in new[] { 0, 1 })
        {
            Assert.True(a.Fleets.Count(f => f.FactionId == faction && f.Kind == FleetKind.Large) >= 10);
            Assert.True(a.Fleets.Count(f => f.FactionId == faction && f.Kind == FleetKind.Medium) >= 30);
            Assert.True(a.Fleets.Count(f => f.FactionId == faction && f.Kind == FleetKind.Small) >= 60);
            int stationCount = a.Stations.Count(s => s.FactionId == faction);
            Assert.True(stationCount >= 100, "stations for side " + faction + " = " + stationCount);
            Assert.True(a.Convoys.Count(c => c.FactionId == faction && c.Kind == ConvoyKind.Trade) >= 30);
        }
        Assert.True(a.Fleets.Count(f => f.FactionId == 2) >= 16);
        Assert.True(a.Stations.Count(s => s.FactionId == 2) >= 8);
        Assert.True(a.Convoys.Count(c => c.FactionId == 3) >= 8);

        var shipIds = new HashSet<int>();
        foreach (FleetRecord fleet in a.Fleets)
        {
            Assert.True(fleet.Position.Length <= maxR);
            Assert.NotEmpty(fleet.Ships);
            for (int i = 0; i < fleet.Ships.Count; i++)
            {
                Assert.True(shipIds.Add(fleet.Ships[i].Id));
                if (i > 0) Assert.True(fleet.Ships[i - 1].Id < fleet.Ships[i].Id);
            }
        }
        foreach (ConvoyRecord convoy in a.Convoys)
        {
            Assert.True(convoy.Position.Length <= maxR);
            Assert.NotEmpty(convoy.Ships);
        }
        var stationIds = a.Stations.Select(s => s.Id).ToHashSet();
        foreach (StationRecord station in a.Stations)
        {
            Assert.True(station.Position.Length <= maxR);
        }
        foreach (FleetRecord f in a.Fleets) Assert.Contains(f.HomeStationId, stationIds);
        foreach (ConvoyRecord c in a.Convoys)
        {
            Assert.Contains(c.FromStationId, stationIds);
            Assert.Contains(c.ToStationId, stationIds);
        }
        for (int i = 1; i < a.Fleets.Count; i++) Assert.True(a.Fleets[i - 1].Id < a.Fleets[i].Id);
        for (int i = 1; i < a.Convoys.Count; i++) Assert.True(a.Convoys[i - 1].Id < a.Convoys[i].Id);
        for (int i = 1; i < a.Stations.Count; i++) Assert.True(a.Stations[i - 1].Id < a.Stations[i].Id);

        // Home guard and convoy near HomeSpawn for materialization in a new game.
        Assert.Contains(a.Fleets, f => f.FactionId == 0 && f.Position.DistanceTo(World.Value.HomeSpawn) < 20_000f);
        Assert.Contains(a.Convoys, c => c.FactionId == 0 && c.Position.DistanceTo(World.Value.HomeSpawn) < 25_000f);
    }

    [Theory]
    [InlineData(100_000f)]
    [InlineData(150_000f)]
    [InlineData(300_000f)]
    [InlineData(425_000f)]
    [InlineData(600_000f)]
    public void Initializer_StartsOutsideSunHeatZone(float radius)
    {
        ulong seed = 303_000UL + (ulong)radius;
        WorldModel world = WorldGenerator.Generate(seed, radius);
        StrategyState state = StrategyInitializer.Create(seed, radius, world);
        foreach (StationRecord station in state.Stations)
        {
            Assert.True(station.Position.Length >= WorldGenerator.SunSafeRadiusMeters - 1f,
                "station " + station.Id + " in sun zone: " + station.Position.Length + " radius=" + radius);
        }
        foreach (FleetRecord fleet in state.Fleets)
        {
            Assert.True(fleet.Position.Length > CombatRules.SunHeatMaxRangeMeters,
                "fleet " + fleet.Id + " in sun heat zone: " + fleet.Position.Length + " radius=" + radius);
        }
        foreach (ConvoyRecord convoy in state.Convoys)
        {
            Assert.True(convoy.Position.Length > CombatRules.SunHeatMaxRangeMeters,
                "convoy " + convoy.Id + " in sun heat zone: " + convoy.Position.Length + " radius=" + radius);
        }
    }

    [Fact]
    public void CreateNew_MinRadius100k_ValidAcrossSeeds()
    {
        for (int i = 0; i < 5; i++)
        {
            ulong seed = 9_200_000UL + (ulong)i;
            GlobalWarSaveState state = GlobalWarStateRules.CreateNew(seed, GlobalWarDifficulty.NormalPlus, 100_000f, GlobalWarPlayMode.Main);
            List<string> errors = GlobalWarStateRules.ValidateState(state);
            Assert.Empty(errors);
        }
    }

    [Fact]
    public void LegacyHotFleetAndConvoy_StillValidate()
    {
        // Old saves keep fleet/convoy records inside the 30 km sun heat zone; ValidateState must
        // accept them as-is (new generation avoids the zone; materialization pushes ships out).
        ulong seed = 424243UL;
        WorldModel world = WorldGenerator.Generate(seed, 300_000f);
        StrategyState strategy = StrategyInitializer.Create(seed, 300_000f, world);
        strategy.Fleets[0].Position = new WorldVector2(20_000f, 0f);
        strategy.Convoys[0].Position = new WorldVector2(0f, 25_000f);
        GlobalWarSaveState state = GlobalWarStateRules.CreateNew(seed, GlobalWarDifficulty.NormalPlus, 300_000f, GlobalWarPlayMode.Main);
        state.Strategy = strategy;
        Assert.Empty(GlobalWarStateRules.ValidateState(state));
    }

    [Fact]
    public void Initializer_MinRadius100k_PlacesPirateBasesAcrossSeeds()
    {
        // 7.2 bugfix: SampleBasePosition used to throw on ~28% of 100k seeds.
        for (int i = 0; i < 24; i++)
        {
            ulong seed = 9_100_000UL + (ulong)i;
            WorldModel world = WorldGenerator.Generate(seed, 100_000f);
            StrategyState state = StrategyInitializer.Create(seed, 100_000f, world);
            Assert.Equal(StrategyInitializer.PirateBases, state.Stations.Count(s => s.FactionId == StrategyFactions.Pirates && s.Kind == StrategicPointKind.Base));
        }
    }

    [Theory]
    [InlineData(300_000f)]
    [InlineData(600_000f)]
    public void PirateBases_StayOutsideFieldAndGiantExtent(float radius)
    {
        for (int i = 0; i < 2; i++)
        {
            ulong seed = 7_320_000UL + (ulong)i * 17UL + (ulong)radius;
            WorldModel world = WorldGenerator.Generate(seed, radius);
            StrategyState state = StrategyInitializer.Create(seed, radius, world);
            List<StationRecord> bases = state.Stations
                .Where(s => s.FactionId == StrategyFactions.Pirates && s.Kind == StrategicPointKind.Base)
                .ToList();
            Assert.NotEmpty(bases);
            foreach (StationRecord b in bases)
            {
                foreach (AsteroidFieldRecord field in world.AsteroidFields)
                {
                    Assert.True(b.Position.DistanceTo(field.Position) - field.RadiusMeters >= 1499f,
                        "base " + b.Id + " too close to field " + field.Id + " radius=" + radius);
                    AsteroidRockSpec giant = AsteroidFieldLayout.Generate(seed, field).Single(r => r.IsGiant);
                    var gp = new WorldVector2(field.Position.X + giant.OffsetX, field.Position.Y + giant.OffsetY);
                    Assert.True(b.Position.DistanceTo(gp) - giant.SpawnRadiusMeters >= 1499f,
                        "base " + b.Id + " too close to giant of field " + field.Id + " radius=" + radius);
                }
            }
        }
    }

    [Fact]
    public void Factions_TeamsAndHostility()
    {
        Assert.True(StrategyFactions.AreAlliesByPlayerIndex(0, 300));
        Assert.True(StrategyFactions.AreAlliesByPlayerIndex(300, 301));
        Assert.True(StrategyFactions.AreAlliesByPlayerIndex(200, 201));
        Assert.True(StrategyFactions.AreEnemiesByPlayerIndex(0, 200));
        Assert.True(StrategyFactions.AreEnemiesByPlayerIndex(300, 200));
        Assert.True(StrategyFactions.AreEnemiesByPlayerIndex(-2, 0));
        Assert.True(StrategyFactions.AreEnemiesByPlayerIndex(-2, 101));
        Assert.False(StrategyFactions.AreEnemiesByPlayerIndex(101, 0));
        Assert.False(StrategyFactions.AreEnemiesByPlayerIndex(301, 0));
        Assert.True(StrategyFactions.Hostile(0, 1));
        Assert.True(StrategyFactions.Hostile(2, 3));
        Assert.False(StrategyFactions.Hostile(0, 3));
        Assert.False(StrategyFactions.Hostile(0, 0));
    }

    [Fact]
    public void BlueprintCatalog_CoversAllClasses()
    {
        IReadOnlyList<string> ids = BlueprintCatalog.AllIds();
        Assert.NotEmpty(ids);
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        foreach (string faction in new[] { "imperium", "cabal", "fringe", "monolith" })
        {
            foreach (ShipClass cls in new[] { ShipClass.Small, ShipClass.Medium, ShipClass.Large, ShipClass.Civilian })
            {
                Assert.NotEmpty(BlueprintCatalog.ForClass(faction, cls));
            }
            Assert.NotEmpty(BlueprintCatalog.ForEscort(faction));
        }
    }

    [Fact]
    public void Tick_TravelsToTarget_AndResuppliesAtHome()
    {
        WorldModel world = World.Value;
        var state = new StrategyState { Version = 1, Seed = Seed };
        state.Stations.Add(new StationRecord
        {
            Id = 1,
            Kind = StrategicPointKind.Station,
            FactionId = 0,
            Position = new WorldVector2(0f, 0f),
            RadiusMeters = 500f,
            Health = 1f,
            Inventory = new SortedDictionary<string, float>(StringComparer.Ordinal)
        });
        var fleet = new FleetRecord
        {
            Id = 1,
            FactionId = 0,
            Kind = FleetKind.Small,
            Position = new WorldVector2(1000f, 0f),
            PatrolCenter = new WorldVector2(1000f, 0f),
            HomeStationId = 1,
            State = FleetState.EnRoute,
            TargetPosition = new WorldVector2(1000f + 100f, 0f)
        };
        fleet.Ships.Add(new ShipRecord
        {
            Id = 100000,
            BlueprintId = "Falconet",
            Role = ShipRole.Combat,
            FactionId = 0,
            Class = ShipClass.Small,
            Position = fleet.Position,
            HealthFraction = 0.5f,
            Crew = 6,
            Supplies = 50f,
            Ammo = 50f,
            Fuel = 50f,
            Energy = 50f,
            Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
        });
        state.Fleets.Add(fleet);
        state.NextFleetId = 2;
        state.NextConvoyId = 10000;
        state.NextStationId = 2;
        state.NextShipId = 100001;
        var ctx = new StrategyTickContext { World = world };
        for (int i = 0; i < 3; i++) StrategySim.Tick(state, ctx);
        Assert.Equal(FleetState.Patrol, fleet.State);
        Assert.Equal(1100f, fleet.Position.X, 3);
        for (int i = 0; i < 3; i++)
        {
            fleet.State = FleetState.EnRoute;
            fleet.TargetPosition = new WorldVector2(0f, 0f);
            StrategySim.Tick(state, ctx);
        }
        Assert.True(fleet.Position.Length < 1000f);
        // Move next to home to verify resupply and repair.
        fleet.Position = new WorldVector2(100f, 0f);
        fleet.State = FleetState.Patrol;
        fleet.TargetPosition = null;
        for (int i = 0; i < 60; i++) StrategySim.Tick(state, ctx);
        Assert.True(fleet.Ships[0].HealthFraction > 0.5f);
        Assert.True(fleet.Ships[0].Supplies > 50f);
    }

    [Fact]
    public void Tick_OneHour_Deterministic_NoNegativeNaNAndWithinDisk()
    {
        StrategyState first = NewState();
        StrategyState second = NewState();
        StrategyTickContext ctx = Context();
        float maxR = Radius * StrategyInitializer.MaxPositionFraction + 1f;
        for (int i = 0; i < 3600; i++)
        {
            StrategySim.Tick(first, ctx);
        }
        for (int i = 0; i < 3600; i++)
        {
            StrategySim.Tick(second, ctx);
        }
        Assert.Equal(StrategyHash.Compute(first), StrategyHash.Compute(second));
        Assert.True(first.Events.Count > 0);
        Assert.Contains(first.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.True(first.Fleets.Count > 0);
        Assert.True(first.Stations.Count > 0);
        foreach (FleetRecord fleet in first.Fleets)
        {
            Assert.True(fleet.Position.Length <= maxR + 1f);
            foreach (ShipRecord ship in fleet.Ships)
            {
                AssertFiniteNonNegative(ship);
            }
        }
        foreach (ConvoyRecord convoy in first.Convoys)
        {
            Assert.True(convoy.Position.Length <= maxR + 1f);
            foreach (ShipRecord ship in convoy.Ships) AssertFiniteNonNegative(ship);
            foreach (float v in convoy.Cargo.Values) AssertFiniteNonNegativeFloat(v);
        }
        foreach (StationRecord station in first.Stations)
        {
            foreach (float v in station.Inventory.Values) AssertFiniteNonNegativeFloat(v);
        }
    }

    private static void AssertFiniteNonNegativeFloat(float value)
    {
        Assert.True(value >= 0f && !float.IsNaN(value) && !float.IsInfinity(value));
    }

    private static void AssertFiniteNonNegative(ShipRecord ship)
    {
        Assert.True(ship.HealthFraction >= 0f && ship.HealthFraction <= 1f && !float.IsNaN(ship.HealthFraction));
        Assert.True(ship.Supplies >= 0f && ship.Ammo >= 0f && ship.Fuel >= 0f && ship.Energy >= 0f);
        Assert.True(ship.Crew >= -1); // 7.5: initializer records are blueprint-only (Crew = -1 unknown)
        foreach (float v in ship.Cargo.Values) Assert.True(v >= 0f && !float.IsNaN(v));
    }

    [Fact]
    public void Tick_IndependentOfInputOrder()
    {
        StrategyState ordered = NewState();
        StrategyState shuffled = NewState();
        var rng = new SplitMix64(999UL);
        for (int i = shuffled.Fleets.Count - 1; i > 0; i--)
        {
            int j = rng.NextInt(0, i + 1);
            (shuffled.Fleets[i], shuffled.Fleets[j]) = (shuffled.Fleets[j], shuffled.Fleets[i]);
        }
        for (int i = shuffled.Convoys.Count - 1; i > 0; i--)
        {
            int j = rng.NextInt(0, i + 1);
            (shuffled.Convoys[i], shuffled.Convoys[j]) = (shuffled.Convoys[j], shuffled.Convoys[i]);
        }
        // Stage 6 also iterates stations and sectors (rebuild events, resettlement): shuffle them too.
        for (int i = shuffled.Stations.Count - 1; i > 0; i--)
        {
            int j = rng.NextInt(0, i + 1);
            (shuffled.Stations[i], shuffled.Stations[j]) = (shuffled.Stations[j], shuffled.Stations[i]);
        }
        for (int i = shuffled.Sectors.Count - 1; i > 0; i--)
        {
            int j = rng.NextInt(0, i + 1);
            (shuffled.Sectors[i], shuffled.Sectors[j]) = (shuffled.Sectors[j], shuffled.Sectors[i]);
        }
        StrategyTickContext ctx = Context();
        for (int i = 0; i < 120; i++)
        {
            StrategySim.Tick(ordered, ctx);
            StrategySim.Tick(shuffled, ctx);
        }
        // Canonical serialization sorts? Lists are serialized in list order, so compare per-record hash via normalized copy.
        string a = NormalizedHash(ordered);
        string b = NormalizedHash(shuffled);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Contacts_OneUnitInContactWithTwoEnemies_FightsOncePerTick()
    {
        var state = new StrategyState { Version = 1, Seed = Seed };
        FleetRecord a = AddFleet(state, 1, 0, new WorldVector2(1000f, 1000f));
        FleetRecord b = AddFleet(state, 2, 1, new WorldVector2(1100f, 1000f));
        FleetRecord c = AddFleet(state, 3, 1, new WorldVector2(1200f, 1000f));

        StrategySim.Tick(state, Context());

        // A meets both B and C in one tick, but after the first battle its cooldown moves into the
        // future: only one auto-battle is resolved per unit per cooldown window.
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.BattleResolved));
        Assert.Equal(1, state.War!.Stats.Battles);
        int cooled = (b.NextBattleTick > state.Tick ? 1 : 0) + (c.NextBattleTick > state.Tick ? 1 : 0);
        Assert.Equal(1, cooled);
        Assert.True(a.NextBattleTick > state.Tick);
    }

    [Fact]
    public void AutoBattle_NaNHealth_DoesNotPoisonBattle()
    {
        var a = new List<ShipRecord>
        {
            new ShipRecord
            {
                Id = 1, BlueprintId = "Falconet", Role = ShipRole.Combat, FactionId = 0, Class = ShipClass.Small,
                HealthFraction = float.NaN, Supplies = float.NaN, Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
            }
        };
        var b = new List<ShipRecord>
        {
            new ShipRecord
            {
                Id = 2, BlueprintId = "Falconet", Role = ShipRole.Combat, FactionId = 1, Class = ShipClass.Small,
                HealthFraction = 1f, Supplies = 100f, Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
            }
        };

        Assert.True(float.IsFinite(AutoBattle.RawStrength(a)));
        AutoBattleResult result = AutoBattle.Resolve(a, 0, b, 1, 1UL, 1, 1, 2);

        Assert.True(float.IsFinite(result.RawPowerA));
        Assert.True(float.IsFinite(result.RawPowerB));
        Assert.True(float.IsFinite(result.PowerA));
        Assert.True(float.IsFinite(result.PowerB));
        foreach (ShipRecord ship in a.Concat(b))
        {
            Assert.True(float.IsFinite(ship.HealthFraction));
        }
    }

    [Fact]
    public void Initializer_WorldWithoutAsteroidFields_DoesNotThrow()
    {
        var world = new WorldModel { Seed = Seed, RadiusMeters = Radius, PlayerFactionId = 0, HomeSpawn = new WorldVector2(0f, 0f) };
        StrategyState state = StrategyInitializer.Create(Seed, Radius, world);

        Assert.NotEmpty(state.Fleets);
        Assert.NotEmpty(state.Stations);
        Assert.DoesNotContain(state.Fleets, f => f.FactionId == StrategyFactions.Pirates);
        Assert.DoesNotContain(state.Convoys, c => c.Kind == ConvoyKind.Mining);
    }

    [Fact]
    public void Protocol_ValidateDelta_RejectsMalformedShape()
    {
        Assert.Equal(StrategyRejectReason.InvalidPayload, StrategyAuthority.ValidateDelta(new StrategyDelta { Seq = 2, BaseSeq = 1, Tick = -1 }, 1)!.Reason);
        Assert.Equal(StrategyRejectReason.InvalidPayload, StrategyAuthority.ValidateDelta(new StrategyDelta { Seq = -1, BaseSeq = 0, Tick = 1 }, 0)!.Reason);

        var badEnum = new StrategyDelta { Seq = 2, BaseSeq = 1, Tick = 2 };
        badEnum.Ops.Add(new StrategyDeltaOp { Op = (StrategyDeltaOpKind)99, EntityKind = StrategyEntityKind.Fleet, Id = 1, Json = "x" });
        Assert.Equal(StrategyRejectReason.InvalidPayload, StrategyAuthority.ValidateDelta(badEnum, 1)!.Reason);

        var negativeId = new StrategyDelta { Seq = 2, BaseSeq = 1, Tick = 2 };
        negativeId.Ops.Add(new StrategyDeltaOp { Op = StrategyDeltaOpKind.Replace, EntityKind = StrategyEntityKind.Fleet, Id = -5, Json = "x" });
        Assert.Equal(StrategyRejectReason.InvalidPayload, StrategyAuthority.ValidateDelta(negativeId, 1)!.Reason);

        var tooMany = new StrategyDelta { Seq = 2, BaseSeq = 1, Tick = 2 };
        for (int i = 0; i <= StrategyAuthority.MaxDeltaOps; i++)
        {
            tooMany.Ops.Add(new StrategyDeltaOp { Op = StrategyDeltaOpKind.Remove, EntityKind = StrategyEntityKind.Event, Id = i, Json = "" });
        }
        Assert.Equal(StrategyRejectReason.InvalidPayload, StrategyAuthority.ValidateDelta(tooMany, 1)!.Reason);
    }

    [Fact]
    public void Initializer_ExtraStationsAndPirateBases_RespectFieldAndBodyClearances()
    {
        foreach (ulong seed in new ulong[] { Seed, 123456789UL, 1234UL })
        {
            WorldModel world = WorldGenerator.Generate(seed, Radius);
            StrategyState state = StrategyInitializer.Create(seed, Radius, world);
            float maxR = Radius * StrategyInitializer.MaxPositionFraction + 1f;
            foreach (StationRecord station in state.Stations)
            {
                Assert.True(station.Position.Length <= maxR);
                if (station.FactionId == 2)
                {
                    Assert.Equal(StrategicPointKind.Base, station.Kind);
                    foreach (AsteroidFieldRecord field in world.AsteroidFields)
                    {
                        Assert.True(field.Position.DistanceTo(station.Position) >= field.RadiusMeters + 1500f - 0.5f,
                            "pirate base inside field at seed " + seed);
                    }
                    continue;
                }
                if (station.StrategicPointId != null)
                {
                    continue;
                }
                foreach (CelestialBody body in world.CelestialBodies)
                {
                    Assert.True(body.Position.DistanceTo(station.Position) >= body.RadiusMeters + 3000f - 0.5f,
                        "extra station near body at seed " + seed);
                }
                foreach (AsteroidFieldRecord field in world.AsteroidFields)
                {
                    Assert.True(field.Position.DistanceTo(station.Position) >= field.RadiusMeters + 4000f - 0.5f,
                        "extra station inside field at seed " + seed);
                }
            }
        }
    }

    [Fact]
    public void MaterializationPlanner_NegativeShipCount_Throws()
    {
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(0f, 0f), ShipCount = -1 }
        };
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MaterializationPlanner.Plan(records, Array.Empty<long>(), new List<WorldVector2> { new WorldVector2(0f, 0f) }));
    }

    [Fact]
    public void PairKey_CanonicalOrder_AndParser()
    {
        Assert.Equal("F10:F2", StrategySim.PairKeyFor(StrategyRecordKind.Fleet, 2, StrategyRecordKind.Fleet, 10));
        Assert.Equal("C10001:F1", StrategySim.PairKeyFor(StrategyRecordKind.Fleet, 1, StrategyRecordKind.Convoy, 10001));
        Assert.True(StrategySim.TryParsePairKey("F10:F2", out StrategyRecordKind ka, out int ia, out StrategyRecordKind kb, out int ib));
        Assert.Equal(StrategyRecordKind.Fleet, ka);
        Assert.Equal(10, ia);
        Assert.Equal(StrategyRecordKind.Fleet, kb);
        Assert.Equal(2, ib);
        Assert.False(StrategySim.TryParsePairKey("F2:F10", out _, out _, out _, out _));
        Assert.False(StrategySim.TryParsePairKey("X1:F2", out _, out _, out _, out _));
        Assert.False(StrategySim.TryParsePairKey("F0:F2", out _, out _, out _, out _));
        Assert.False(StrategySim.TryParsePairKey("F1", out _, out _, out _, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => StrategySim.PairKeyFor((StrategyRecordKind)7, 1, StrategyRecordKind.Fleet, 2));
    }

    [Fact]
    public void ResolveRealBattle_UpdatesPendingCooldownEventWarTerritory()
    {
        StrategyState state = NewState();
        FleetRecord a = state.Fleets.First(f => f.FactionId == 0 && f.Kind == FleetKind.Medium);
        FleetRecord b = state.Fleets.First(f => f.FactionId == 1 && f.Kind == FleetKind.Medium);
        string pair = StrategySim.PairKeyFor(StrategyRecordKind.Fleet, a.Id, StrategyRecordKind.Fleet, b.Id);
        state.PendingPairs.Add(pair);
        int battlesBefore = state.War.Stats.Battles;
        long tick = state.Tick + 10;
        var mid = new WorldVector2((a.Position.X + b.Position.X) * 0.5f, (a.Position.Y + b.Position.Y) * 0.5f);
        SectorState? sector = TerritoryState.FindSector(state, World.Value, mid);
        Assert.NotNull(sector);
        int sectorBattlesBefore = sector!.BattleCount;
        float controlABefore = sector.ControlA;
        Assert.True(StrategySim.ResolveRealBattle(state, World.Value, StrategyRecordKind.Fleet, a.Id,
            StrategyRecordKind.Fleet, b.Id, 0, tick, lostA: 1, lostB: 3));
        Assert.Empty(state.PendingPairs);
        // iceman-01: the test name promises territory too: sector battle count/tick and control shift.
        Assert.Equal(sectorBattlesBefore + 1, sector.BattleCount);
        Assert.Equal(tick, sector.LastBattleTick);
        Assert.True(sector.ControlA > controlABefore);
        Assert.Equal(tick + StrategyConstants.RealBattleCooldownTicks, a.NextBattleTick);
        Assert.Equal(tick + StrategyConstants.RealBattleCooldownTicks, b.NextBattleTick);
        StrategyEvent ev = Assert.Single(state.Events, e => e.Kind == StrategyEventKind.RealBattleResolved);
        Assert.Contains("winner=0", ev.Summary);
        Assert.Contains("lostA=1", ev.Summary);
        Assert.Contains("lostB=3", ev.Summary);
        Assert.Equal(battlesBefore + 1, state.War.Stats.Battles);
        // Guard: unknown winner / same pair again (units still exist, but wrong winner) does not mutate.
        long beforeNext = a.NextBattleTick;
        Assert.False(StrategySim.ResolveRealBattle(state, World.Value, StrategyRecordKind.Fleet, a.Id,
            StrategyRecordKind.Fleet, b.Id, 5, tick + 1, 0, 0));
        Assert.Equal(beforeNext, a.NextBattleTick);
        Assert.False(StrategySim.ResolveRealBattle(state, World.Value, StrategyRecordKind.Fleet, a.Id,
            StrategyRecordKind.Fleet, b.Id, 0, -1, 0, 0));
        Assert.False(StrategySim.ResolveRealBattle(state, World.Value, StrategyRecordKind.Fleet, a.Id,
            StrategyRecordKind.Fleet, b.Id, 0, tick, -1, 0));
        Assert.False(StrategySim.ResolveRealBattle(state, World.Value, StrategyRecordKind.Fleet, a.Id,
            StrategyRecordKind.Fleet, b.Id, 0, tick, 0, -1));
        Assert.False(StrategySim.ResolveRealBattle(null!, World.Value, StrategyRecordKind.Fleet, a.Id,
            StrategyRecordKind.Fleet, b.Id, 0, tick, 0, 0));
        Assert.False(StrategySim.ResolveRealBattle(state, null!, StrategyRecordKind.Fleet, a.Id,
            StrategyRecordKind.Fleet, b.Id, 0, tick, 0, 0));
        Assert.False(StrategySim.ResolveRealBattle(state, World.Value, StrategyRecordKind.Fleet, 999999,
            StrategyRecordKind.Fleet, b.Id, 0, tick, 0, 0));
    }

    [Fact]
    public void Plan_CriticalPendingRecord_OutsideRadiusAndOverBudget_Materializes()
    {
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(400_000f, 0f), ShipCount = 4, IsPendingPair = true }
        };
        MaterializationPlan plan = MaterializationPlanner.Plan(records, Array.Empty<long>(), anchors, shipBudget: 2);
        Assert.Contains(plan.ToMaterialize, r => r.Id == 1);

        var pinnedCritical = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 2, Position = new WorldVector2(400_000f, 0f), ShipCount = 4, IsPendingPair = true }
        };
        MaterializationPlan keep = MaterializationPlanner.Plan(pinnedCritical,
            new[] { MaterializationPlanner.Key(StrategyRecordKind.Fleet, 2) }, anchors, shipBudget: 100);
        Assert.Empty(keep.ToDematerialize);
        Assert.Empty(keep.ToMaterialize);
    }

    [Fact]
    public void Plan_PendingPair_NeverDeniedByBudget_NonPendingStaysWithin()
    {
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(0f, 0f), ShipCount = 200, IsPendingPair = false },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 2, Position = new WorldVector2(0f, 0f), ShipCount = 120, IsPendingPair = true }
        };
        MaterializationPlan plan = MaterializationPlanner.Plan(records, Array.Empty<long>(), anchors, shipBudget: 100);
        // Fleet 1 (non-pending 200) does not fit; fleet 2 is pending and always gets real ships.
        Assert.DoesNotContain(plan.ToMaterialize, r => r.Id == 1);
        Assert.Contains(plan.ToMaterialize, r => r.Id == 2);

        // 7.7 G2 anti-deadlock: even a huge pending record is never refused by the planner (Core caps
        // newly opened pending ships at StrategyConstants.MaxPendingShips).
        var tooBig = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 3, Position = new WorldVector2(0f, 0f), ShipCount = 250, IsPendingPair = true }
        };
        MaterializationPlan pending = MaterializationPlanner.Plan(tooBig, Array.Empty<long>(), anchors, shipBudget: 100);
        Assert.Contains(pending.ToMaterialize, r => r.Id == 3);
    }

    private static string NormalizedHash(StrategyState state)
    {
        var copy = StrategyHash.Deserialize(StrategyHash.CanonicalJson(state));
        copy.Fleets.Sort((x, y) => x.Id.CompareTo(y.Id));
        copy.Convoys.Sort((x, y) => x.Id.CompareTo(y.Id));
        copy.Stations.Sort((x, y) => x.Id.CompareTo(y.Id));
        copy.Sectors.Sort((x, y) => x.Q != y.Q ? x.Q.CompareTo(y.Q) : x.R.CompareTo(y.R));
        copy.Events.Sort((x, y) => x.Id.CompareTo(y.Id));
        if (copy.War != null)
        {
            copy.War.News.Sort((x, y) => x.Id.CompareTo(y.Id));
        }
        return StrategyHash.Compute(copy);
    }

    [Fact]
    public void Tick_DeterministicAfterJsonRoundtrip_ContinuationMatches()
    {
        StrategyState continuous = NewState();
        StrategyState restored = NewState();
        StrategyTickContext ctx = Context();
        for (int i = 0; i < 300; i++)
        {
            StrategySim.Tick(continuous, ctx);
            StrategySim.Tick(restored, ctx);
        }
        string json = StrategyHash.CanonicalJson(continuous);
        StrategyState loaded = StrategyHash.Deserialize(json);
        Assert.Equal(StrategyHash.Compute(continuous), StrategyHash.Compute(loaded));
        for (int i = 0; i < 300; i++)
        {
            StrategySim.Tick(continuous, ctx);
            StrategySim.Tick(loaded, ctx);
        }
        Assert.Equal(StrategyHash.Compute(continuous), StrategyHash.Compute(loaded));
    }

    [Fact]
    public void AutoBattle_Deterministic_LossesBounded()
    {
        List<ShipRecord> Make(int faction, int count, ShipRole role)
        {
            var list = new List<ShipRecord>();
            for (int i = 0; i < count; i++)
            {
                list.Add(new ShipRecord
                {
                    Id = faction * 1000 + i,
                    BlueprintId = "Falconet",
                    Role = role,
                    FactionId = faction,
                    Class = ShipClass.Small,
                    HealthFraction = 1f,
                    Supplies = 100f,
                    Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
                });
            }
            return list;
        }
        var a1 = Make(0, 6, ShipRole.Combat);
        var b1 = Make(1, 4, ShipRole.Combat);
        var a2 = Make(0, 6, ShipRole.Combat);
        var b2 = Make(1, 4, ShipRole.Combat);
        AutoBattleResult r1 = AutoBattle.Resolve(a1, 0, b1, 1, Seed, 10, 1, 2);
        AutoBattleResult r2 = AutoBattle.Resolve(a2, 0, b2, 1, Seed, 10, 1, 2);
        Assert.Equal(r1.Winner, r2.Winner);
        Assert.Equal(r1.LostA, r2.LostA);
        Assert.Equal(r1.LostB, r2.LostB);
        Assert.Equal(r1.Summary, r2.Summary);
        Assert.InRange(r1.LostA, 0, 6);
        Assert.InRange(r1.LostB, 0, 4);
        Assert.Equal(a1.Count, a2.Count);
        Assert.Equal(b1.Count, b2.Count);
        Assert.Contains("battle tick=10", r1.Summary);
        AutoBattleResult zero = AutoBattle.Resolve(new List<ShipRecord>(), 0, Make(1, 2, ShipRole.Combat), 1, Seed, 11, 1, 2);
        Assert.Equal(1, zero.Winner);
    }

    [Fact]
    public void Tick_NearPlayer_EmitsPendingReal_ElseResolvesAutobattle()
    {
        WorldModel world = World.Value;
        StrategyState Build(WorldVector2 anchor, out FleetRecord a, out FleetRecord b)
        {
            var state = new StrategyState { Version = 1, Seed = Seed };
            a = new FleetRecord
            {
                Id = 1,
                FactionId = 0,
                Kind = FleetKind.Small,
                Position = anchor,
                PatrolCenter = anchor,
                HomeStationId = 1,
                State = FleetState.Patrol
            };
            b = new FleetRecord
            {
                Id = 2,
                FactionId = 1,
                Kind = FleetKind.Small,
                Position = new WorldVector2(anchor.X + 1000f, anchor.Y),
                PatrolCenter = new WorldVector2(anchor.X + 1000f, anchor.Y),
                HomeStationId = 2,
                State = FleetState.Patrol
            };
            foreach (FleetRecord f in new[] { a, b })
            {
                f.Ships.Add(new ShipRecord
                {
                    Id = 100000 + f.Id,
                    BlueprintId = "Falconet",
                    Role = ShipRole.Combat,
                    FactionId = f.FactionId,
                    Class = ShipClass.Small,
                    Position = f.Position,
                    HealthFraction = 1f,
                    Supplies = 100f,
                    Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
                });
                state.Fleets.Add(f);
            }
            return state;
        }

        StrategyState near = Build(new WorldVector2(1000f, 1000f), out _, out _);
        StrategySim.Tick(near, Context(new WorldVector2(0f, 0f)));
        Assert.Contains(near.Events, e => e.Kind == StrategyEventKind.BattlePendingReal);
        Assert.DoesNotContain(near.Events, e => e.Kind == StrategyEventKind.BattleResolved);

        StrategyState far = Build(new WorldVector2(100_000f, 100_000f), out _, out _);
        StrategySim.Tick(far, Context(new WorldVector2(0f, 0f)));
        Assert.Contains(far.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        // iceman-01: the no-anchor branch must be proven on a fresh state (the second tick on the same
        // state is already under cooldown and could not add a new BattleResolved anyway).
        StrategyState farNoAnchors = Build(new WorldVector2(100_000f, 100_000f), out _, out _);
        StrategySim.Tick(farNoAnchors, Context());
        Assert.Contains(farNoAnchors.Events, e => e.Kind == StrategyEventKind.BattleResolved);
    }

    [Fact]
    public void Tick_HashGridContact_MatchesDirectAutoBattle()
    {
        // A at x=100000 (cell 12) and B at x=107500 (cell 13) are 7.5 km apart across a cell
        // boundary; the 8 km hash grid must find the pair and resolve the same battle as a direct
        // AutoBattle.Resolve call on the same records/seed/tick (brute-force reference).
        var posA = new WorldVector2(100_000f, 100_000f);
        var posB = new WorldVector2(107_500f, 100_000f);
        var state = new StrategyState { Version = 1, Seed = Seed };
        var fleetA = new FleetRecord { Id = 1, FactionId = 0, Kind = FleetKind.Small, Position = posA, PatrolCenter = posA, HomeStationId = 1, State = FleetState.Patrol };
        var fleetB = new FleetRecord { Id = 2, FactionId = 1, Kind = FleetKind.Small, Position = posB, PatrolCenter = posB, HomeStationId = 2, State = FleetState.Patrol };
        foreach (FleetRecord f in new[] { fleetA, fleetB })
        {
            f.Ships.Add(new ShipRecord
            {
                Id = 100000 + f.Id,
                BlueprintId = "Falconet",
                Role = ShipRole.Combat,
                FactionId = f.FactionId,
                Class = ShipClass.Small,
                Position = f.Position,
                HealthFraction = 1f,
                Supplies = 100f,
                Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
            });
            state.Fleets.Add(f);
        }
        var copyA = fleetA.Ships.Select(s => new ShipRecord { Id = s.Id, Role = s.Role, Class = s.Class, HealthFraction = s.HealthFraction, Supplies = s.Supplies }).ToList();
        var copyB = fleetB.Ships.Select(s => new ShipRecord { Id = s.Id, Role = s.Role, Class = s.Class, HealthFraction = s.HealthFraction, Supplies = s.Supplies }).ToList();
        AutoBattleResult expected = AutoBattle.Resolve(copyA, 0, copyB, 1, Seed, 1, 1, 2);

        StrategySim.Tick(state, Context(new WorldVector2(0f, 0f)));
        StrategyEvent resolved = Assert.Single(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.Equal(expected.Summary, resolved.Summary);
        Assert.Equal(expected.LostA, 1 - fleetA.Ships.Count);
        Assert.Equal(expected.LostB, 1 - fleetB.Ships.Count);
    }

    [Fact]
    public void Tick_PinnedRecord_NeverLosesShipsToAutobattle()
    {
        // Far from any anchor (so the normal path would resolve an auto-battle), but fleet A is
        // materialized (pinned): 7.6 never opens a pending pair outside the 35 km zone and never
        // lets the abstract auto-battle touch live ships; the runtime dematerializes the pinned
        // record first, after which the abstract layer resolves the contact.
        var anchor = new WorldVector2(0f, 0f);
        var posA = new WorldVector2(100_000f, 100_000f);
        var posB = new WorldVector2(101_000f, 100_000f);
        var state = new StrategyState { Version = 1, Seed = Seed };
        var fleetA = new FleetRecord { Id = 1, FactionId = 0, Kind = FleetKind.Small, Position = posA, PatrolCenter = posA, HomeStationId = 1, State = FleetState.Patrol };
        var fleetB = new FleetRecord { Id = 2, FactionId = 1, Kind = FleetKind.Small, Position = posB, PatrolCenter = posB, HomeStationId = 2, State = FleetState.Patrol };
        foreach (FleetRecord f in new[] { fleetA, fleetB })
        {
            f.Ships.Add(new ShipRecord
            {
                Id = 100000 + f.Id,
                BlueprintId = "Falconet",
                Role = ShipRole.Combat,
                FactionId = f.FactionId,
                Class = ShipClass.Small,
                Position = f.Position,
                HealthFraction = 1f,
                Supplies = 100f,
                Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
            });
            state.Fleets.Add(f);
        }
        fleetA.Ships[0].IsPinned = true;
        StrategySim.Tick(state, Context(anchor));
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattlePendingReal);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.Empty(state.PendingPairs);
        Assert.Single(fleetA.Ships);
        Assert.Single(fleetB.Ships);
        Assert.Equal(1f, fleetA.Ships[0].HealthFraction);
        // Still untouched after more ticks while the pinned record awaits dematerialization.
        StrategySim.Tick(state, Context(anchor));
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.Equal(1f, fleetA.Ships[0].HealthFraction);
        Assert.Single(fleetB.Ships);
        // Once the runtime dematerializes fleet A (IsPinned=false), the far contact auto-battles.
        fleetA.Ships[0].IsPinned = false;
        for (int i = 0; i < 3; i++) StrategySim.Tick(state, Context(anchor));
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
    }

    [Fact]
    public void NotifyShipLost_RemovesShipAndDestroysEmptyFleet()
    {
        StrategyState state = NewState();
        FleetRecord fleet = state.Fleets.First(f => f.FactionId == 0 && f.Kind == FleetKind.Small);
        int fleetId = fleet.Id;
        var ids = fleet.Ships.Select(s => s.Id).ToList();
        foreach (int id in ids)
        {
            Assert.True(StrategySim.NotifyShipLost(state, id, 50, fleet.Position));
        }
        Assert.DoesNotContain(state.Fleets, f => f.Id == fleetId);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.ShipLost);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.FleetDestroyed);
        Assert.False(StrategySim.NotifyShipLost(state, 999999, 50, new WorldVector2(0f, 0f)));
    }

    [Fact]
    public void Tick_EmptyFleetOrConvoy_SkippedWithoutBattleEvents()
    {
        var state = new StrategyState { Version = 1, Seed = Seed };
        state.Fleets.Add(new FleetRecord { Id = 1, FactionId = 0, Kind = FleetKind.Small, Position = new WorldVector2(1000f, 1000f), PatrolCenter = new WorldVector2(1000f, 1000f), HomeStationId = 1, State = FleetState.Patrol });
        state.Fleets.Add(new FleetRecord { Id = 2, FactionId = 1, Kind = FleetKind.Small, Position = new WorldVector2(1500f, 1000f), PatrolCenter = new WorldVector2(1500f, 1000f), HomeStationId = 2, State = FleetState.Patrol });
        state.Convoys.Add(new ConvoyRecord { Id = 10001, FactionId = 3, Kind = ConvoyKind.Trade, Position = new WorldVector2(1000f, 1000f), FromStationId = 3, ToStationId = 4 });
        StrategySim.Tick(state, Context(new WorldVector2(0f, 0f)));
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattlePendingReal);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.DoesNotContain(state.Fleets, f => f.Id == 1 || f.Id == 2);
        Assert.DoesNotContain(state.Convoys, c => c.Id == 10001);
        Assert.Empty(state.PendingPairs);
        Assert.Equal(2, state.Events.Count(e => e.Kind == StrategyEventKind.FleetDestroyed));
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.ConvoyRaided));
    }

    [Fact]
    public void Tick_PendingPair_RemovedWhenSeparated()
    {
        var state = new StrategyState { Version = 1, Seed = Seed };
        FleetRecord a = AddFleet(state, 1, 0, new WorldVector2(1000f, 1000f));
        FleetRecord b = AddFleet(state, 2, 1, new WorldVector2(2000f, 1000f));
        StrategySim.Tick(state, Context(new WorldVector2(0f, 0f)));
        StrategyEvent pending = Assert.Single(state.Events, e => e.Kind == StrategyEventKind.BattlePendingReal);
        Assert.Contains("pair=" + StrategySim.PairKeyFor(StrategyRecordKind.Fleet, a.Id, StrategyRecordKind.Fleet, b.Id), pending.Summary);
        Assert.Single(state.PendingPairs);
        b.Position = new WorldVector2(100_000f, 100_000f);
        b.PatrolCenter = b.Position;
        StrategySim.Tick(state, Context());
        Assert.Empty(state.PendingPairs);
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.BattlePendingReal));
    }

    [Fact]
    public void PendingPair_SurvivesShipLossWhileFleetHasShips_NoDuplicateEvent()
    {
        var state = new StrategyState { Version = 1, Seed = Seed };
        FleetRecord a = AddFleet(state, 1, 0, new WorldVector2(1000f, 1000f));
        FleetRecord b = AddFleet(state, 2, 1, new WorldVector2(2000f, 1000f));
        a.Ships.Add(new ShipRecord { Id = 100012, BlueprintId = "Falconet", Role = ShipRole.Combat, FactionId = 0, Class = ShipClass.Small, Position = a.Position, HealthFraction = 1f, Supplies = 100f, Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal) });
        StrategySim.Tick(state, Context(new WorldVector2(0f, 0f)));
        Assert.Single(state.PendingPairs);
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.BattlePendingReal));
        Assert.True(StrategySim.NotifyShipLost(state, a.Ships[0].Id, 50, a.Position));
        Assert.Single(state.PendingPairs);
        Assert.NotEmpty(a.Ships);
        StrategySim.Tick(state, Context(new WorldVector2(0f, 0f)));
        Assert.Single(state.PendingPairs);
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.BattlePendingReal));
    }

    [Fact]
    public void NotifyShipLost_CleansPendingPairs_AndUsesPassedTick()
    {
        var state = new StrategyState { Version = 1, Seed = Seed };
        FleetRecord a = AddFleet(state, 1, 0, new WorldVector2(1000f, 1000f));
        FleetRecord b = AddFleet(state, 2, 1, new WorldVector2(2000f, 1000f));
        b.Ships.Add(new ShipRecord { Id = 100002, BlueprintId = "Falconet", Role = ShipRole.Combat, FactionId = 1, Class = ShipClass.Small, Position = b.Position, HealthFraction = 1f, Supplies = 100f, Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal) });
        state.PendingPairs.Add("F1:F2");
        state.Tick = 77;
        Assert.True(StrategySim.NotifyShipLost(state, a.Ships[0].Id, 50, a.Position));
        Assert.Empty(state.PendingPairs);
        StrategyEvent lost = state.Events.Last(e => e.Kind == StrategyEventKind.ShipLost);
        Assert.Equal(50, lost.Tick);
        Assert.Contains("tick=50", lost.Summary);
    }

    [Fact]
    public void Tick_ZeroStrengthRecords_DoNotFight()
    {
        var state = new StrategyState { Version = 1, Seed = Seed };
        FleetRecord a = AddFleet(state, 1, 0, new WorldVector2(1000f, 1000f));
        FleetRecord b = AddFleet(state, 2, 1, new WorldVector2(2000f, 1000f));
        foreach (ShipRecord s in a.Ships.Concat(b.Ships)) s.HealthFraction = 0f;
        StrategySim.Tick(state, Context());
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattlePendingReal);
        Assert.Contains(state.Fleets, f => f.Id == 1);
        Assert.Contains(state.Fleets, f => f.Id == 2);
        Assert.NotEmpty(a.Ships);
        Assert.NotEmpty(b.Ships);
    }

    [Fact]
    public void Planner_DuplicateRecords_Deduplicated()
    {
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 10, Position = new WorldVector2(10_000f, 0f), ShipCount = 4 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 10, Position = new WorldVector2(10_000f, 0f), ShipCount = 4 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 11, Position = new WorldVector2(11_000f, 0f), ShipCount = 2 }
        };
        MaterializationPlan plan = MaterializationPlanner.Plan(records, Array.Empty<long>(), new List<WorldVector2> { new WorldVector2(0f, 0f) }, shipBudget: 60);
        Assert.Single(plan.ToMaterialize, r => r.Id == 10);
        Assert.Equal(2, plan.ToMaterialize.Count);
        Assert.Equal(6, plan.ToMaterialize.Sum(r => r.ShipCount));
    }

    [Fact]
    public void Tick_FleetResuppliedAtHome_EmitsStationResuppliedOncePerCycle()
    {
        var state = new StrategyState { Version = 1, Seed = Seed };
        state.Stations.Add(new StationRecord
        {
            Id = 1,
            Kind = StrategicPointKind.Station,
            FactionId = 0,
            Position = new WorldVector2(0f, 0f),
            RadiusMeters = 500f,
            Health = 1f,
            Inventory = new SortedDictionary<string, float>(StringComparer.Ordinal)
        });
        FleetRecord fleet = AddFleet(state, 1, 0, new WorldVector2(1000f, 0f));
        ShipRecord ship = fleet.Ships[0];
        ship.Supplies = 50f;
        StrategyTickContext ctx = Context();
        for (int i = 0; i < 8; i++) StrategySim.Tick(state, ctx);
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.StationResupplied));
        StrategyEvent ev = state.Events.First(e => e.Kind == StrategyEventKind.StationResupplied);
        Assert.Equal(0, ev.FactionA);
        Assert.Contains("station=1", ev.Summary);
        Assert.Contains("fleet=1", ev.Summary);
        Assert.True(fleet.Ships[0].Supplies > 50f);
        for (int i = 0; i < 5; i++) StrategySim.Tick(state, ctx);
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.StationResupplied));
        // Cooldown: a second depletion inside the cooldown window is silent.
        ship.Supplies = 50f;
        for (int i = 0; i < 30; i++) StrategySim.Tick(state, ctx);
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.StationResupplied));
        // After the cooldown a new depletion at home emits the next event.
        for (int i = 0; i < StrategyConstants.ResupplyEventCooldownTicks; i++) StrategySim.Tick(state, ctx);
        fleet.Position = new WorldVector2(1000f, 0f);
        fleet.State = FleetState.Patrol;
        fleet.TargetPosition = null;
        ship.Supplies = 50f;
        for (int i = 0; i < 30; i++) StrategySim.Tick(state, ctx);
        Assert.Equal(2, state.Events.Count(e => e.Kind == StrategyEventKind.StationResupplied));
    }

    [Fact]
    public void RecordSectorBattle_OnlyCoalitionWinnersFlipOwner()
    {
        HexCoord hex = HexSectors.WorldToHex(new WorldVector2(600f, 0f), HexSectors.HexRadiusMetersFor(Radius));

        // Stage 6c: ownership follows sector control with the 60% threshold. A pirate winner only
        // raids control (-5) and never flips ownership.
        var state = new StrategyState { Version = 1, Seed = Seed };
        FleetRecord weak = AddFleet(state, 1, 0, new WorldVector2(0f, 0f));
        weak.Ships[0].HealthFraction = 0.2f;
        FleetRecord pirates = AddFleet(state, 2, 2, new WorldVector2(1200f, 0f));
        pirates.Ships.Clear();
        for (int i = 0; i < 3; i++)
        {
            pirates.Ships.Add(new ShipRecord
            {
                Id = 100200 + i,
                BlueprintId = "Falconet",
                Role = ShipRole.Combat,
                FactionId = 2,
                Class = ShipClass.Large,
                Position = pirates.Position,
                HealthFraction = 1f,
                Supplies = 100f,
                Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
            });
        }
        state.Sectors.Add(new SectorState { Q = hex.Q, R = hex.R, OwnerFactionId = 0, ControlA = 100f, ControlB = 0f, BattleCount = 0 });
        StrategySim.Tick(state, Context());
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.Equal(1, state.Sectors[0].BattleCount);
        Assert.Equal(0, state.Sectors[0].OwnerFactionId);
        Assert.Equal(95f, state.Sectors[0].ControlA);
        Assert.Equal(0f, state.Sectors[0].ControlB);

        // Coalition B winner: one victory moves control by 10 (100/0 -> 90/10), owner stays A.
        var flip = new StrategyState { Version = 1, Seed = Seed };
        FleetRecord winner = AddFleet(flip, 1, 1, new WorldVector2(0f, 0f));
        FleetRecord loser = AddFleet(flip, 2, 0, new WorldVector2(1200f, 0f));
        loser.Ships[0].HealthFraction = 0.05f;
        flip.Sectors.Add(new SectorState { Q = hex.Q, R = hex.R, OwnerFactionId = 0, ControlA = 100f, ControlB = 0f, BattleCount = 0 });
        StrategySim.Tick(flip, Context());
        Assert.Contains(flip.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.Equal(1, flip.Sectors[0].BattleCount);
        Assert.Equal(0, flip.Sectors[0].OwnerFactionId);
        Assert.Equal(90f, flip.Sectors[0].ControlA);
        Assert.Equal(10f, flip.Sectors[0].ControlB);

        // When control reaches 60% for B (55/45 -> B wins -> 45/55 still A; 40/60 -> B), ownership flips
        // at the threshold and emits SectorCaptured.
        var threshold = new StrategyState { Version = 1, Seed = Seed };
        FleetRecord bWinner = AddFleet(threshold, 1, 1, new WorldVector2(0f, 0f));
        FleetRecord aLoser = AddFleet(threshold, 2, 0, new WorldVector2(1200f, 0f));
        aLoser.Ships[0].HealthFraction = 0.05f;
        threshold.Sectors.Add(new SectorState { Q = hex.Q, R = hex.R, OwnerFactionId = 0, ControlA = 60f, ControlB = 40f, BattleCount = 0 });
        StrategySim.Tick(threshold, Context());
        Assert.Equal(-1, threshold.Sectors[0].OwnerFactionId);
        Assert.Equal(50f, threshold.Sectors[0].ControlA);
        Assert.Equal(50f, threshold.Sectors[0].ControlB);
        Assert.Equal(0, threshold.Sectors[0].FullControlTicks);
        Assert.Contains(threshold.Events, e => e.Kind == StrategyEventKind.SectorCaptured && e.FactionA == -1 && e.FactionB == 0);

        var flip2 = new StrategyState { Version = 1, Seed = Seed };
        FleetRecord bWinner2 = AddFleet(flip2, 1, 1, new WorldVector2(0f, 0f));
        FleetRecord aLoser2 = AddFleet(flip2, 2, 0, new WorldVector2(1200f, 0f));
        aLoser2.Ships[0].HealthFraction = 0.05f;
        flip2.Sectors.Add(new SectorState { Q = hex.Q, R = hex.R, OwnerFactionId = 0, ControlA = 50f, ControlB = 50f, BattleCount = 0 });
        StrategySim.Tick(flip2, Context());
        Assert.Equal(1, flip2.Sectors[0].OwnerFactionId);
        Assert.Equal(40f, flip2.Sectors[0].ControlA);
        Assert.Equal(60f, flip2.Sectors[0].ControlB);
        Assert.Contains(flip2.Events, e => e.Kind == StrategyEventKind.SectorCaptured);
    }

    [Fact]
    public void StrategyEventText_FormatsLegacyAndStage6Kinds()
    {
        static string Fmt(StrategyEvent ev) => StrategyEventText.Format(ev, k => k switch
        {
            StrategyEventKind.BattleResolved => "{0}|{1}|{2}|{3}",
            StrategyEventKind.RealBattleResolved => "{0}|{1}|{2}|{3}",
            StrategyEventKind.BattlePendingReal => "{0}|{1}|{2}",
            StrategyEventKind.StationDestroyed or StrategyEventKind.StationBuilt or StrategyEventKind.StationCaptured
                or StrategyEventKind.SectorCaptured or StrategyEventKind.SectorResettled or StrategyEventKind.Capitulation
                or StrategyEventKind.MotherShipLost or StrategyEventKind.PlayerThreat or StrategyEventKind.PlayerAction => "{0}|{1}|{2}",
            _ => "{0}|{1}"
        }, f => "F" + f);
        Assert.Equal("F1|2|0|9", Fmt(new StrategyEvent { Kind = StrategyEventKind.BattleResolved, Tick = 9, Summary = "winner=1 lostA=2 lostB=0" }));
        Assert.Equal("F0|1|2|15", Fmt(new StrategyEvent { Kind = StrategyEventKind.RealBattleResolved, Tick = 15, Summary = "real-battle tick=15 winner=0 lostA=1 lostB=2" }));
        Assert.Equal("F-1|?|?|9", Fmt(new StrategyEvent { Kind = StrategyEventKind.BattleResolved, Tick = 9, Summary = "" }));
        Assert.Equal("F0|F2|5", Fmt(new StrategyEvent { Kind = StrategyEventKind.BattlePendingReal, FactionA = 0, FactionB = 2, Tick = 5 }));
        Assert.Equal("F0|5", Fmt(new StrategyEvent { Kind = StrategyEventKind.FleetDestroyed, FactionA = 0, Tick = 5 }));
        Assert.Equal("F1|5", Fmt(new StrategyEvent { Kind = StrategyEventKind.ConvoyRaided, FactionA = 1, Tick = 5 }));
        Assert.Equal("F2|5", Fmt(new StrategyEvent { Kind = StrategyEventKind.ShipLost, FactionA = 2, Tick = 5 }));
        Assert.Equal("F0|5", Fmt(new StrategyEvent { Kind = StrategyEventKind.StationResupplied, FactionA = 0, Tick = 5 }));
        Assert.Equal("F0|F1|5", Fmt(new StrategyEvent { Kind = StrategyEventKind.StationDestroyed, FactionA = 0, FactionB = 1, Tick = 5 }));
        Assert.Equal("F2|F1|7", Fmt(new StrategyEvent { Kind = StrategyEventKind.Capitulation, FactionA = 2, FactionB = 1, Tick = 7 }));
    }

    [Fact]
    public void AddEvent_EventCapacity_TrimsOldest()
    {
        var state = new StrategyState { Version = 1, Seed = Seed };
        int total = StrategyConstants.EventCapacity + 10;
        for (int i = 0; i < total; i++)
        {
            StrategySim.AddEvent(state, StrategyEventKind.ShipLost, 0, -1, new WorldVector2(0f, 0f), "e" + i);
        }
        Assert.Equal(StrategyConstants.EventCapacity, state.Events.Count);
        Assert.Equal(total, state.LastEventId);
        Assert.Equal(11, state.Events[0].Id);
        Assert.Equal(total, state.Events[^1].Id);
    }

    private static FleetRecord AddFleet(StrategyState state, int id, int faction, WorldVector2 pos)
    {
        var fleet = new FleetRecord
        {
            Id = id,
            FactionId = faction,
            Kind = FleetKind.Small,
            Position = pos,
            PatrolCenter = pos,
            HomeStationId = id,
            State = FleetState.Patrol
        };
        fleet.Ships.Add(new ShipRecord
        {
            Id = 100000 + id,
            BlueprintId = "Falconet",
            Role = ShipRole.Combat,
            FactionId = faction,
            Class = ShipClass.Small,
            Position = pos,
            HealthFraction = 1f,
            Supplies = 100f,
            Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
        });
        state.Fleets.Add(fleet);
        return fleet;
    }

    [Fact]
    public void Planner_Hysteresis_WholeRecords_ShipBudget_AndEviction()
    {
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 10, Position = new WorldVector2(10_000f, 0f), ShipCount = 10 },
            new PlannerRecord { Kind = StrategyRecordKind.Convoy, Id = 10001, Position = new WorldVector2(20_000f, 0f), ShipCount = 6 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 11, Position = new WorldVector2(25_000f, 0f), ShipCount = 50 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 12, Position = new WorldVector2(31_000f, 0f), ShipCount = 20 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 13, Position = new WorldVector2(40_000f, 0f), ShipCount = 8 }
        };
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        MaterializationPlan plan = MaterializationPlanner.Plan(records, Array.Empty<long>(), anchors, shipBudget: 60);
        Assert.Equal(new[] { 10, 10001 }, plan.ToMaterialize.Select(r => r.Id).ToArray());
        Assert.True(plan.ToMaterialize.Sum(r => r.ShipCount) <= 60);
        Assert.Empty(plan.ToDematerialize);

        // Hysteresis: pinned at 31 km stays, pinned at 40 km leaves; record at 31 km never enters.
        var pinned = new HashSet<long> { MaterializationPlanner.Key(StrategyRecordKind.Fleet, 12), MaterializationPlanner.Key(StrategyRecordKind.Fleet, 13) };
        MaterializationPlan hyst = MaterializationPlanner.Plan(records, pinned, anchors, shipBudget: 200);
        Assert.DoesNotContain(hyst.ToMaterialize, r => r.Id == 12);
        Assert.Contains(hyst.ToDematerialize, r => r.Id == 13);
        Assert.DoesNotContain(hyst.ToDematerialize, r => r.Id == 12);

        // Repeated spawn of the same pinned ID is covered by Plan_RepeatedSpawnSameId_NoDuplicate
        // (iceman-01: this block duplicated that case).

        // Eviction: farthest non-critical pinned first; critical stays.
        var evictRecords = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new Vector2Helper(32_000f).Pos, ShipCount = 80, IsCritical = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 2, Position = new Vector2Helper(33_000f).Pos, ShipCount = 40 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 3, Position = new Vector2Helper(34_000f).Pos, ShipCount = 30 }
        };
        var evictPinned = evictRecords.Select(r => MaterializationPlanner.Key(r.Kind, r.Id)).ToList();
        MaterializationPlan evicted = MaterializationPlanner.Plan(evictRecords, evictPinned, anchors, shipBudget: 100);
        Assert.Contains(evicted.ToDematerialize, r => r.Id == 3);
        Assert.Contains(evicted.ToDematerialize, r => r.Id == 2);
        Assert.DoesNotContain(evicted.ToDematerialize, r => r.Id == 1);
        Assert.True(evicted.PinnedShipsAfter <= 100);
        Assert.DoesNotContain(evicted.ToMaterialize, m => evicted.ToDematerialize.Any(d => d.Kind == m.Kind && d.Id == m.Id));
    }

    [Fact]
    public void Plan_RepeatedSpawnSameId_NoDuplicate()
    {
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 10, Position = new WorldVector2(10_000f, 0f), ShipCount = 10 },
            new PlannerRecord { Kind = StrategyRecordKind.Convoy, Id = 10001, Position = new WorldVector2(20_000f, 0f), ShipCount = 6 }
        };
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        MaterializationPlan first = MaterializationPlanner.Plan(records, Array.Empty<long>(), anchors, shipBudget: 200);
        Assert.Equal(2, first.ToMaterialize.Count);
        Assert.Equal(first.ToMaterialize.Count, first.ToMaterialize.Select(r => MaterializationPlanner.Key(r.Kind, r.Id)).Distinct().Count());

        // Once materialized (pinned), the same IDs never appear in ToMaterialize again.
        var pinned = first.ToMaterialize.Select(r => MaterializationPlanner.Key(r.Kind, r.Id)).ToList();
        MaterializationPlan second = MaterializationPlanner.Plan(records, pinned, anchors, shipBudget: 200);
        Assert.Empty(second.ToMaterialize);
        Assert.Empty(second.ToDematerialize);
        Assert.Equal(16, second.PinnedShipsAfter);

        // Budget is counted in real ships for the whole plan: <= 100 and <= 200, whole records only.
        var budgetRecords = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 21, Position = new WorldVector2(10_000f, 0f), ShipCount = 50 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 22, Position = new WorldVector2(11_000f, 0f), ShipCount = 50 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 23, Position = new WorldVector2(12_000f, 0f), ShipCount = 50 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 24, Position = new WorldVector2(13_000f, 0f), ShipCount = 50 }
        };
        MaterializationPlan budget100 = MaterializationPlanner.Plan(budgetRecords, Array.Empty<long>(), anchors, shipBudget: 100);
        Assert.True(budget100.ToMaterialize.Sum(r => r.ShipCount) <= 100);
        Assert.Equal(2, budget100.ToMaterialize.Count);
        Assert.All(budget100.ToMaterialize, r => Assert.Equal(50, r.ShipCount));
        MaterializationPlan budget200 = MaterializationPlanner.Plan(budgetRecords, Array.Empty<long>(), anchors, shipBudget: 200);
        Assert.True(budget200.ToMaterialize.Sum(r => r.ShipCount) <= 200);
        Assert.Equal(4, budget200.ToMaterialize.Count);
    }

    private readonly struct Vector2Helper
    {
        public readonly WorldVector2 Pos;
        public Vector2Helper(float x) => Pos = new WorldVector2(x, 0f);
    }

    private sealed class FakeShipCodec : IShipStateCodec
    {
        public string Encode(byte[] bytes) => "fake:" + Convert.ToBase64String(bytes);
        public byte[] Decode(string encoded) => Convert.FromBase64String(encoded.Substring(5));
    }

    [Fact]
    public void CanonicalRoundTrip_WithStateBytes_AndPlannerDemat_KeepsState()
    {
        // Core part of the materialize/dematerialize contract (JSON + hash + planner). The
        // game-side ShipAdapter roundtrip lives in Mod/StrategyAdapter and is covered by smoke tests
        // (iceman-01: the old name promised the runtime path this test cannot call).
        var codec = new FakeShipCodec();
        StrategyState state = NewState();
        FleetRecord fleet = state.Fleets.First(f => f.FactionId == 0 && f.Kind == FleetKind.Medium);
        ShipRecord ship = fleet.Ships[0];
        byte[] raw = { 1, 2, 3, 4, 5, 6, 7, 8 };
        ship.StateBytes = codec.Encode(raw);
        ship.StateBytesVersion = 1;
        ship.HealthFraction = 0.73f;
        ship.Crew = 17;
        ship.Supplies = 42f;
        ship.Ammo = 33f;
        ship.Fuel = 21f;
        ship.Energy = 19f;
        ship.Cargo["ore"] = 12.5f;
        string hashBefore = StrategyHash.Compute(state);

        string json = StrategyHash.CanonicalJson(state);
        StrategyState loaded = StrategyHash.Deserialize(json);
        FleetRecord loadedFleet = loaded.Fleets.First(f => f.Id == fleet.Id);
        ShipRecord loadedShip = loadedFleet.Ships.First(s => s.Id == ship.Id);
        Assert.Equal(ship.StateBytes, loadedShip.StateBytes);
        Assert.Equal(raw, codec.Decode(loadedShip.StateBytes!));
        Assert.Equal(0.73f, loadedShip.HealthFraction);
        Assert.Equal(17, loadedShip.Crew);
        Assert.Equal(42f, loadedShip.Supplies);
        Assert.Equal(33f, loadedShip.Ammo);
        Assert.Equal(21f, loadedShip.Fuel);
        Assert.Equal(19f, loadedShip.Energy);
        Assert.Equal(12.5f, loadedShip.Cargo["ore"]);
        Assert.Equal(hashBefore, StrategyHash.Compute(loaded));

        // Dematerialize: move the fleet far and mark pinned; round-trip keeps the record intact.
        loadedFleet.Position = new WorldVector2(200_000f, 200_000f);
        loadedFleet.Ships.ForEach(s => s.IsPinned = true);
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = loadedFleet.Id, Position = loadedFleet.Position, ShipCount = loadedFleet.Ships.Count }
        };
        MaterializationPlan demat = MaterializationPlanner.Plan(records, new[] { MaterializationPlanner.Key(StrategyRecordKind.Fleet, loadedFleet.Id) }, new[] { new WorldVector2(0f, 0f) });
        Assert.Contains(demat.ToDematerialize, r => r.Id == loadedFleet.Id);
        Assert.Equal(ship.StateBytes, loadedFleet.Ships.First(s => s.Id == ship.Id).StateBytes);
    }

    [Fact]
    public void Protocol_Roundtrip_Authority_AndValidation()
    {
        var snapshot = new StrategySnapshot { Seq = 5, Tick = 500, StateJson = "{}" };
        StrategySnapshot snapshotBack = StrategyProtocol.Deserialize<StrategySnapshot>(StrategyProtocol.Serialize(snapshot));
        Assert.Equal(5, snapshotBack.Seq);
        Assert.Equal(500, snapshotBack.Tick);

        var delta = new StrategyDelta { Seq = 6, BaseSeq = 5, Tick = 501 };
        delta.Ops.Add(new StrategyDeltaOp { Op = StrategyDeltaOpKind.Upsert, EntityKind = StrategyEntityKind.Fleet, Id = 7, Json = "{\"id\":7}" });
        StrategyDelta deltaBack = StrategyProtocol.Deserialize<StrategyDelta>(StrategyProtocol.Serialize(delta));
        Assert.Single(deltaBack.Ops);
        Assert.Equal(StrategyEntityKind.Fleet, deltaBack.Ops[0].EntityKind);

        var ack = new StrategyAck { Seq = 6, AppliedTick = 501 };
        Assert.Equal(6, StrategyProtocol.Deserialize<StrategyAck>(StrategyProtocol.Serialize(ack)).Seq);
        var reject = new StrategyReject { Seq = 6, Reason = StrategyRejectReason.UnknownBase, Detail = "x" };
        Assert.Equal(StrategyRejectReason.UnknownBase, StrategyProtocol.Deserialize<StrategyReject>(StrategyProtocol.Serialize(reject)).Reason);

        Assert.True(StrategyAuthority.CanApply(localIsHost: false, StrategyMessageType.Snapshot, out _));
        Assert.True(StrategyAuthority.CanApply(localIsHost: false, StrategyMessageType.Delta, out _));
        Assert.False(StrategyAuthority.CanApply(localIsHost: false, StrategyMessageType.Ack, out StrategyRejectReason clientAckReason));
        Assert.Equal(StrategyRejectReason.InvalidPayload, clientAckReason);
        Assert.True(StrategyAuthority.CanApply(localIsHost: true, StrategyMessageType.Ack, out _));
        Assert.True(StrategyAuthority.CanApply(localIsHost: true, StrategyMessageType.Reject, out _));
        Assert.False(StrategyAuthority.CanApply(localIsHost: true, StrategyMessageType.Delta, out StrategyRejectReason hostDeltaReason));
        Assert.Equal(StrategyRejectReason.NotHost, hostDeltaReason);

        Assert.Equal(StrategyRejectReason.StaleSeq, StrategyAuthority.ValidateDelta(delta, 6)!.Reason);
        Assert.Equal(StrategyRejectReason.UnknownBase, StrategyAuthority.ValidateDelta(delta, 4)!.Reason);
        Assert.Null(StrategyAuthority.ValidateDelta(delta, 5));
        var invalid = new StrategyDelta { Seq = 7, BaseSeq = 6 };
        invalid.Ops.Add(new StrategyDeltaOp { Op = StrategyDeltaOpKind.Replace, EntityKind = StrategyEntityKind.Convoy, Id = 1, Json = "" });
        Assert.Equal(StrategyRejectReason.InvalidPayload, StrategyAuthority.ValidateDelta(invalid, 6)!.Reason);
    }
}
