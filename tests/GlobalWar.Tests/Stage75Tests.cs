using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.AI;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>7.5: fleet AI commands, station real siege/capture, pirate respawn, IsCritical, Q113.</summary>
public class Stage75Tests
{
    private const ulong Seed = 20261227UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static ShipRecord Ship(int id, int faction, ShipClass cls = ShipClass.Large)
    {
        return new ShipRecord
        {
            Id = id,
            BlueprintId = "bp",
            Role = ShipRole.Combat,
            Class = cls,
            FactionId = faction,
            HealthFraction = 1f,
            Supplies = 100f,
            Crew = 10
        };
    }

    private static FleetRecord Fleet(int id, int faction, WorldVector2 pos, bool pinned = false, FleetKind kind = FleetKind.Small, params int[] shipIds)
    {
        if (shipIds.Length == 0) shipIds = new[] { 100000 + id };
        var fleet = new FleetRecord
        {
            Id = id,
            FactionId = faction,
            Kind = kind,
            Position = pos,
            PatrolCenter = pos,
            HomeStationId = 0,
            State = FleetState.Patrol,
            Ships = shipIds.Select(sid =>
            {
                ShipRecord s = Ship(sid, faction);
                s.IsPinned = pinned;
                return s;
            }).ToList()
        };
        return fleet;
    }

    private static StationRecord Station(int id, int faction, WorldVector2 pos, StrategicPointKind kind = StrategicPointKind.Station)
    {
        return new StationRecord
        {
            Id = id,
            Kind = kind,
            FactionId = faction,
            Position = pos,
            RadiusMeters = 500f,
            Health = 1f,
            Defense = 1f,
            Inventory = new SortedDictionary<string, float>(StringComparer.Ordinal)
        };
    }

    private static StrategyState BaseState()
    {
        var state = new StrategyState { Version = 1, Seed = Seed, Tick = 0 };
        state.Factions = FactionState.CreateInitial();
        state.Tuning = new StrategyTuning { MinCapitulationTick = 1_000_000 };
        return state;
    }

    private static StrategyTickContext Ctx() => new StrategyTickContext { World = World.Value };

    // ---------- unit keys ----------

    [Fact]
    public void StrategyUnitKey_TextParse_FCs()
    {
        Assert.Equal("F1", StrategyUnitKey.Text(StrategyRecordKind.Fleet, 1));
        Assert.Equal("C2", StrategyUnitKey.Text(StrategyRecordKind.Convoy, 2));
        Assert.Equal("S20003", StrategyUnitKey.Text(StrategyRecordKind.Station, 20003));
        Assert.True(StrategyUnitKey.TryParse("S20003", out StrategyRecordKind kind, out int id));
        Assert.Equal(StrategyRecordKind.Station, kind);
        Assert.Equal(20003, id);
        Assert.True(StrategyUnitKey.IsStation("S20003"));
        Assert.False(StrategyUnitKey.IsStation("F1"));
        foreach (string bad in new[] { "", "F", "F0", "S-1", "X1", "F1x", "F12345678901" })
        {
            Assert.False(StrategyUnitKey.TryParse(bad, out _, out _), bad);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => StrategyUnitKey.Text(StrategyRecordKind.Station, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => StrategyUnitKey.Text((StrategyRecordKind)7, 1));
        Assert.Equal("F1:S7", StrategySim.PairKeyFor(StrategyRecordKind.Station, 7, StrategyRecordKind.Fleet, 1));
        Assert.True(StrategySim.TryParsePairKey("F1:S7", out StrategyRecordKind a, out int ia, out StrategyRecordKind b, out int ib));
        Assert.Equal(StrategyRecordKind.Fleet, a);
        Assert.Equal(1, ia);
        Assert.Equal(StrategyRecordKind.Station, b);
        Assert.Equal(7, ib);
        Assert.False(StrategySim.TryParsePairKey("S7:F1", out _, out _, out _, out _));
    }

    // ---------- FleetCommandRules ----------

    [Fact]
    public void FleetCommandRules_PendingPairTargetSelection()
    {
        StrategyState state = BaseState();
        state.Fleets.Add(Fleet(1, 0, new WorldVector2(0f, 0f)));
        state.Fleets.Add(Fleet(2, 1, new WorldVector2(1000f, 0f)));
        state.Stations.Add(Station(20003, 1, new WorldVector2(2000f, 0f)));
        state.PendingPairs.Add("F1:F2");
        Assert.True(FleetCommandRules.IsUnitInPendingPair(state, "F1"));
        Assert.False(FleetCommandRules.IsUnitInPendingPair(state, "F3"));
        Assert.True(FleetCommandRules.HasPendingPair(state, "F1", "F2"));
        Assert.True(FleetCommandRules.HasPendingPair(state, "F2", "F1"));
        Assert.False(FleetCommandRules.HasPendingPair(state, "F1", "S20003"));
        Assert.Equal("F2", FleetCommandRules.FindHostileTargetUnitKey(state, "F1", preferredStationId: 20003));

        state.PendingPairs.Add("F1:S20003");
        state.PendingPairs.Sort(StringComparer.Ordinal);
        Assert.Equal("S20003", FleetCommandRules.FindHostileTargetUnitKey(state, "F1", preferredStationId: 20003));
        Assert.Equal("F2", FleetCommandRules.FindHostileTargetUnitKey(state, "F1", preferredStationId: 0));
        Assert.Null(FleetCommandRules.FindHostileTargetUnitKey(state, "F3", preferredStationId: 0));

        // Same-faction pair is not a hostile target.
        StrategyState same = BaseState();
        same.Fleets.Add(Fleet(1, 0, new WorldVector2(0f, 0f)));
        same.Fleets.Add(Fleet(2, 0, new WorldVector2(1000f, 0f)));
        same.PendingPairs.Add("F1:F2");
        Assert.Null(FleetCommandRules.FindHostileTargetUnitKey(same, "F1", 0));

        string moveKey = FleetCommandRules.BuildCacheKey("move", new WorldVector2(100f, 200f), null, null, false);
        string attackKey = FleetCommandRules.BuildCacheKey("move", new WorldVector2(100f, 200f), "F2", "100002", true);
        Assert.NotEqual(moveKey, attackKey);
        Assert.False(FleetCommandRules.NeedsCommand(cacheChanged: false, currentMatches: true));
        Assert.True(FleetCommandRules.NeedsCommand(cacheChanged: true, currentMatches: true));
        Assert.True(FleetCommandRules.NeedsCommand(cacheChanged: false, currentMatches: false));
        Assert.True(FleetCommandRules.PreferAttack(hasTarget: true, attackValid: true));
        Assert.False(FleetCommandRules.PreferAttack(hasTarget: true, attackValid: false));
        Assert.False(FleetCommandRules.PreferAttack(hasTarget: false, attackValid: true));
    }

    // ---------- station pairs in TickContacts ----------

    [Fact]
    public void TickContacts_MaterializedStationPairsOnlyAttackingFleets_NoAbstractBattle()
    {
        StrategyState state = BaseState();
        state.Tick = 10;
        StationRecord station = Station(1, 1, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        state.Stations.Add(station);
        FleetRecord attacker = Fleet(1, 0, new WorldVector2(3000f, 0f), pinned: true);
        attacker.State = FleetState.Attack;
        attacker.TargetStationId = 1;
        attacker.TargetPosition = new WorldVector2(0f, 0f);
        state.Fleets.Add(attacker);
        FleetRecord patrol = Fleet(2, 0, new WorldVector2(2000f, 0f));
        state.Fleets.Add(patrol);
        state.Convoys.Add(new ConvoyRecord
        {
            Id = 10001,
            Kind = ConvoyKind.Trade,
            FactionId = 0,
            FromStationId = 1,
            ToStationId = 1,
            State = ConvoyState.EnRoute,
            Position = new WorldVector2(2500f, 0f),
            Ships = { Ship(100050, 0, ShipClass.Small) }
        });

        StrategySim.Tick(state, Ctx());

        Assert.Contains("F1:S1", state.PendingPairs);
        Assert.DoesNotContain(state.PendingPairs, p => p.Contains("F2"));
        Assert.DoesNotContain(state.PendingPairs, p => p.Contains("C10001"));
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.BattlePendingReal);
        Assert.Equal(1f, station.Health); // no abstract damage under the live station
        Assert.Equal(FleetState.Attack, attacker.State);

        // Keep: inside 30 km and still attacking -> pair survives beyond the 8 km contact radius.
        state.Tick = 11;
        attacker.Position = new WorldVector2(12_000f, 0f);
        StrategySim.Tick(state, Ctx());
        Assert.Contains("F1:S1", state.PendingPairs);

        // Fleet stops attacking (retreat/patrol) -> station pair drops on the next tick.
        state.Tick = 12;
        attacker.State = FleetState.Patrol;
        StrategySim.Tick(state, Ctx());
        Assert.DoesNotContain("F1:S1", state.PendingPairs);
    }

    // ---------- station siege: pending skip + real capture ----------

    [Fact]
    public void TickStationSieges_PendingPairSkipsAbstractSiege()
    {
        StrategyState state = BaseState();
        state.Tick = 10;
        StationRecord station = Station(1, 1, new WorldVector2(0f, 0f));
        station.Health = 0.5f;
        state.Stations.Add(station);
        FleetRecord pinned = Fleet(1, 0, new WorldVector2(1000f, 0f), pinned: true);
        pinned.State = FleetState.Attack;
        pinned.TargetStationId = 1;
        pinned.TargetPosition = new WorldVector2(0f, 0f);
        state.Fleets.Add(pinned);
        FleetRecord enemy = Fleet(2, 1, new WorldVector2(2000f, 0f), pinned: true);
        state.Fleets.Add(enemy);
        state.PendingPairs.Add("F1:F2"); // F1 is in a real battle with F2, not with the station

        StrategySim.Tick(state, Ctx());

        Assert.Equal(0.5f, station.Health); // no abstract siege while the fleet is in a pending real battle
        Assert.Equal(FleetState.Attack, pinned.State);
        Assert.Equal(1, pinned.TargetStationId);
    }

    [Fact]
    public void TickStationSieges_MaterializedStation_RealCaptureByCoalitionFleet()
    {
        StrategyState state = BaseState();
        state.Tick = 10;
        StationRecord station = Station(1, 1, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        station.Health = 0.3f;
        state.Stations.Add(station);
        FleetRecord attacker = Fleet(1, 0, new WorldVector2(3000f, 0f), pinned: true);
        attacker.State = FleetState.Attack;
        attacker.TargetStationId = 1;
        attacker.TargetPosition = new WorldVector2(0f, 0f);
        state.Fleets.Add(attacker);

        StrategySim.Tick(state, Ctx());

        Assert.Equal(FactionModel.CoalitionA, station.FactionId);
        Assert.Equal(1f, station.Health);
        Assert.Equal(11 + StrategySim.StationCaptureImmunityTicks, station.CaptureImmuneUntilTick);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.StationCaptured);
        Assert.DoesNotContain(state.PendingPairs, p => p.Contains(":S1"));
        Assert.Equal(FleetState.Patrol, attacker.State);
        Assert.Equal(1, attacker.HomeStationId);
    }

    [Fact]
    public void TickStationSieges_MaterializedStation_ImmuneAndPiratesCannotCapture()
    {
        StrategyState state = BaseState();
        state.Tick = 10;
        StationRecord station = Station(1, 1, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        station.Health = 0.2f;
        station.CaptureImmuneUntilTick = 100;
        state.Stations.Add(station);
        FleetRecord attacker = Fleet(1, 0, new WorldVector2(3000f, 0f), pinned: true);
        attacker.State = FleetState.Attack;
        attacker.TargetStationId = 1;
        state.Fleets.Add(attacker);
        StrategySim.Tick(state, Ctx());
        Assert.Equal(FactionModel.CoalitionB, station.FactionId); // immune window blocks capture

        StrategyState pirateState = BaseState();
        pirateState.Tick = 10;
        StationRecord pirateTarget = Station(1, 1, new WorldVector2(0f, 0f));
        pirateTarget.IsMaterialized = true;
        pirateTarget.Health = 0.1f;
        pirateState.Stations.Add(pirateTarget);
        FleetRecord pirate = Fleet(1, FactionModel.Pirates, new WorldVector2(3000f, 0f), pinned: true);
        pirate.State = FleetState.Attack;
        pirate.TargetStationId = 1;
        pirateState.Fleets.Add(pirate);
        StrategySim.Tick(pirateState, Ctx());
        Assert.Equal(FactionModel.CoalitionB, pirateTarget.FactionId);
        Assert.Equal(0.1f, pirateTarget.Health);
    }

    [Fact]
    public void CaptureStationByShip_RequiresPendingPairAndCoalition()
    {
        StrategyState state = BaseState();
        state.Tick = 20;
        StationRecord station = Station(1, 1, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        station.Health = 0.2f;
        state.Stations.Add(station);
        FleetRecord fleet = Fleet(1, 0, new WorldVector2(1000f, 0f));
        fleet.State = FleetState.Attack;
        fleet.TargetStationId = 1;
        state.Fleets.Add(fleet);
        FleetRecord pirate = Fleet(2, FactionModel.Pirates, new WorldVector2(1000f, 0f));
        pirate.State = FleetState.Attack;
        pirate.TargetStationId = 1;
        state.Fleets.Add(pirate);

        Assert.False(StrategySim.CaptureStationByShip(state, World.Value, station, fleet, 20)); // no pending pair
        Assert.False(StrategySim.CaptureStationByShip(state, World.Value, station, pirate, 20));
        state.PendingPairs.Add("F1:S1");
        Assert.False(StrategySim.CaptureStationByShip(state, World.Value, station, pirate, 20)); // pirates never capture
        Assert.True(StrategySim.CaptureStationByShip(state, World.Value, station, fleet, 20));
        Assert.Equal(FactionModel.CoalitionA, station.FactionId);
        Assert.Equal(1f, station.Health);
        Assert.Equal(20 + StrategySim.StationCaptureImmunityTicks, station.CaptureImmuneUntilTick);
        Assert.DoesNotContain("F1:S1", state.PendingPairs);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.StationCaptured && e.FactionA == 0 && e.FactionB == 1);
        Assert.Equal(1, fleet.HomeStationId);
        Assert.Equal(station.Position, fleet.PatrolCenter);
        Assert.Equal(1, state.War.Stats.StationsCaptured);
    }

    // ---------- station destroyed -> real battle closes ----------

    [Fact]
    public void DestroyStation_ClearsPendingPair_AndRealBattleResolves()
    {
        StrategyState state = BaseState();
        state.Tick = 10;
        StationRecord station = Station(1, 1, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        state.Stations.Add(station);
        FleetRecord attacker = Fleet(1, 0, new WorldVector2(3000f, 0f), pinned: true);
        attacker.State = FleetState.Attack;
        attacker.TargetStationId = 1;
        state.Fleets.Add(attacker);
        StrategySim.Tick(state, Ctx());
        Assert.Contains("F1:S1", state.PendingPairs);

        var tracker = new RealBattleTracker();
        var materialized = new List<string> { "F1", "S1" };
        Func<string, float> strengthOf = key => key == "S1"
            ? StrategyRuntimeRules.StationBattleStrength(station.Health, station.DestroyedAtTick)
            : AutoBattle.RawStrength(attacker.Ships);
        Func<string, int> factionOf = key => key == "S1" ? station.FactionId : attacker.FactionId;
        List<RealBattleResolution> opened = tracker.Sync(state, materialized, strengthOf, factionOf);
        Assert.Empty(opened);
        Assert.Equal(1, tracker.ActiveCount);

        long tick = 12;
        StrategySim.MarkStationDestroyedByShip(state, World.Value, station, 0, tick);
        Assert.Equal(0f, station.Health);
        Assert.True(station.DestroyedAtTick > 0);
        Assert.False(station.IsMaterialized);
        Assert.DoesNotContain("F1:S1", state.PendingPairs);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.StationDestroyed && e.FactionB == 0);

        List<RealBattleResolution> resolutions = tracker.Sync(state, materialized, strengthOf, factionOf);
        Assert.Single(resolutions);
        RealBattleResolution r = resolutions[0];
        Assert.Equal("F1:S1", r.PairKey);
        Assert.Equal(FactionModel.CoalitionA, r.WinnerFaction);
        Assert.True(StrategySim.ResolveRealBattle(state, World.Value, r.KindA, r.IdA, r.KindB, r.IdB, r.WinnerFaction, tick, r.LostA, r.LostB));
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.RealBattleResolved);
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public void CaptureStationByShip_ThenRealBattleResolvesWithOriginalFactions()
    {
        StrategyState state = BaseState();
        state.Tick = 20;
        StationRecord station = Station(1, FactionModel.CoalitionB, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        station.Health = 0.2f;
        state.Stations.Add(station);
        FleetRecord fleet = Fleet(1, FactionModel.CoalitionA, new WorldVector2(3000f, 0f), pinned: true);
        fleet.State = FleetState.Attack;
        fleet.TargetStationId = 1;
        state.Fleets.Add(fleet);
        state.PendingPairs.Add("F1:S1");

        var tracker = new RealBattleTracker();
        var materialized = new List<string> { "F1", "S1" };
        Func<string, float> strengthOf = key => key == "S1"
            ? StrategyRuntimeRules.StationBattleStrength(station.Health, station.DestroyedAtTick)
            : AutoBattle.RawStrength(fleet.Ships);
        Func<string, int> factionOf = key => key == "S1" ? station.FactionId : fleet.FactionId;
        Assert.Empty(tracker.Sync(state, materialized, strengthOf, factionOf));
        Assert.Equal(1, tracker.ActiveCount);

        long tick = 22;
        Assert.True(StrategySim.CaptureStationByShip(state, World.Value, station, fleet, tick));
        Assert.Equal(FactionModel.CoalitionA, station.FactionId);
        Assert.Equal(1f, station.Health);
        Assert.DoesNotContain("F1:S1", state.PendingPairs);

        List<RealBattleResolution> resolutions = tracker.Sync(state, materialized, strengthOf, factionOf);
        Assert.Single(resolutions);
        RealBattleResolution r = resolutions[0];
        Assert.Equal("F1:S1", r.PairKey);
        Assert.Equal("captured", r.Reason);
        Assert.Equal(FactionModel.CoalitionA, r.WinnerFaction);
        Assert.Equal(FactionModel.CoalitionA, r.FactionA);
        Assert.Equal(FactionModel.CoalitionB, r.FactionB); // original station owner before the capture
        Assert.True(StrategySim.ResolveRealBattle(state, World.Value, r.KindA, r.IdA, r.KindB, r.IdB, r.WinnerFaction, tick, r.LostA, r.LostB, r.FactionA, r.FactionB));
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.RealBattleResolved
            && e.FactionA == FactionModel.CoalitionA && e.FactionB == FactionModel.CoalitionB);
        Assert.Equal(0, tracker.ActiveCount);
    }

    // ---------- real battle closing after capitulation ----------

    [Fact]
    public void ResolveRealBattle_NonHostileCapitulatedCoalitions_StillCloses()
    {
        StrategyState state = BaseState();
        state.War = new WarState { CoalitionACapitulated = true, WinnerFactionId = 1, CapitulatedTick = 5 };
        FleetRecord a = Fleet(1, 0, new WorldVector2(0f, 0f));
        FleetRecord b = Fleet(2, 1, new WorldVector2(1000f, 0f));
        state.Fleets.Add(a);
        state.Fleets.Add(b);
        state.PendingPairs.Add("F1:F2");
        Assert.False(WarSystem.IsHostile(state, 0, 1));

        long tick = 20;
        Assert.True(StrategySim.ResolveRealBattle(state, World.Value, StrategyRecordKind.Fleet, 1, StrategyRecordKind.Fleet, 2, winnerFaction: 1, tick, 1, 0));
        Assert.DoesNotContain("F1:F2", state.PendingPairs);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.RealBattleResolved);
        Assert.Equal(tick + StrategyConstants.RealBattleCooldownTicks, a.NextBattleTick);
        Assert.Equal(tick + StrategyConstants.RealBattleCooldownTicks, b.NextBattleTick);
        Assert.Equal(1, state.War.Stats.Battles);

        // Same-faction pair is still rejected.
        state.Fleets[1].FactionId = 0;
        Assert.False(StrategySim.ResolveRealBattle(state, World.Value, StrategyRecordKind.Fleet, 1, StrategyRecordKind.Fleet, 2, winnerFaction: 0, tick, 0, 0));
    }

    // ---------- pirate respawn ----------

    private static StrategyState PirateState(out StationRecord baseA, out StationRecord baseB)
    {
        WorldModel world = World.Value;
        StrategyState state = BaseState();
        state.NextFleetId = 100;
        state.NextShipId = 200000;
        baseA = Station(1, FactionModel.Pirates, world.AsteroidFields[0].Position, StrategicPointKind.Base);
        baseB = Station(2, FactionModel.Pirates, world.AsteroidFields[1].Position, StrategicPointKind.Base);
        state.Stations.Add(baseA);
        state.Stations.Add(baseB);
        return state;
    }

    [Fact]
    public void PirateRespawnRules_RespawnsFromLivingBaseNearField_AndDistributes()
    {
        WorldModel world = World.Value;
        StrategyState state = PirateState(out StationRecord baseA, out StationRecord baseB);
        Assert.False(PirateRespawnRules.Tick(state, world, 1799));
        Assert.True(PirateRespawnRules.Tick(state, world, 1800));
        Assert.Single(state.Fleets);
        FleetRecord first = state.Fleets[0];
        Assert.Equal(FactionModel.Pirates, first.FactionId);
        Assert.Equal(FleetKind.Pirate, first.Kind);
        Assert.Equal(baseA.Id, first.HomeStationId); // NextFleetId 100 % 2 = 0
        Assert.Equal(first.Position, first.PatrolCenter);
        Assert.InRange(first.Ships.Count, 4, 8);
        Assert.All(first.Ships, s => Assert.True(s.Id >= 200000));
        Assert.True(FieldDistanceInRange(first.Position, world));

        Assert.True(PirateRespawnRules.Tick(state, world, 3600));
        Assert.Equal(2, state.Fleets.Count);
        Assert.Equal(baseB.Id, state.Fleets[1].HomeStationId); // round-robin over living bases
        Assert.NotEqual(first.Position, state.Fleets[1].Position);

        // Determinism: identical state gives identical fleets.
        StrategyState again = PirateState(out _, out _);
        PirateRespawnRules.Tick(again, world, 1800);
        PirateRespawnRules.Tick(again, world, 3600);
        Assert.Equal(state.Fleets.Count, again.Fleets.Count);
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            Assert.Equal(state.Fleets[i].Id, again.Fleets[i].Id);
            Assert.Equal(state.Fleets[i].HomeStationId, again.Fleets[i].HomeStationId);
            Assert.Equal(state.Fleets[i].Position, again.Fleets[i].Position);
            Assert.Equal(state.Fleets[i].Ships.Select(s => s.Id), again.Fleets[i].Ships.Select(s => s.Id));
        }
    }

    [Fact]
    public void PirateRespawnRules_RepeatedRespawnsFromSameBase_DoNotStack()
    {
        WorldModel world = World.Value;
        StrategyState state = PirateState(out StationRecord baseA, out StationRecord baseB);
        state.Stations.Remove(baseB);
        var positions = new List<WorldVector2>();
        for (int i = 0; i < 4; i++)
        {
            Assert.True(PirateRespawnRules.Tick(state, world, 1800 * (i + 1)));
            FleetRecord fleet = state.Fleets[state.Fleets.Count - 1];
            Assert.Equal(baseA.Id, fleet.HomeStationId);
            positions.Add(fleet.Position);
        }
        for (int i = 0; i < positions.Count; i++)
        {
            for (int j = i + 1; j < positions.Count; j++)
            {
                Assert.True(positions[i].DistanceSquaredTo(positions[j]) > 1f,
                    "respawned pirate fleets stacked at " + positions[i].X + "," + positions[i].Y);
            }
        }
    }

    private static bool FieldDistanceInRange(WorldVector2 pos, WorldModel world)
    {
        float best = float.MaxValue;
        AsteroidFieldRecord? nearest = null;
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            float d = world.AsteroidFields[i].Position.DistanceSquaredTo(pos);
            if (d < best)
            {
                best = d;
                nearest = world.AsteroidFields[i];
            }
        }
        if (nearest == null) return false;
        float minDist = MathF.Max(2000f, AsteroidFieldLayout.GiantMaxOffset(nearest) + AsteroidFieldLayout.GiantSpawnRadiusMeters + 1600f);
        float maxDist = MathF.Max(minDist + 500f, 4000f);
        float dist = nearest.Position.DistanceTo(pos);
        return dist >= minDist - 0.1f && dist <= maxDist + 0.1f;
    }

    [Fact]
    public void PirateRespawnRules_LimitDeadBases_NoFields()
    {
        WorldModel world = World.Value;
        StrategyState state = PirateState(out StationRecord baseA, out StationRecord baseB);
        for (int i = 0; i < PirateRespawnRules.MaxPirateFleets; i++)
        {
            state.Fleets.Add(Fleet(1000 + i, FactionModel.Pirates, new WorldVector2(50_000f, 0f), kind: FleetKind.Pirate));
        }
        Assert.False(PirateRespawnRules.Tick(state, world, 1800)); // limit 16

        StrategyState dead = PirateState(out StationRecord deadA, out StationRecord deadB);
        deadA.DestroyedAtTick = 5;
        deadB.Health = 0f;
        Assert.False(PirateRespawnRules.Tick(dead, world, 1800)); // no living base

        StrategyState noFields = PirateState(out _, out _);
        var emptyWorld = new WorldModel { Seed = Seed, RadiusMeters = Radius, PlayerFactionId = 0, HomeSpawn = new WorldVector2(0f, 0f) };
        Assert.False(PirateRespawnRules.Tick(noFields, emptyWorld, 1800));
    }

    [Fact]
    public void StrategySim_Tick_CallsPirateRespawn()
    {
        WorldModel world = World.Value;
        StrategyState state = PirateState(out StationRecord baseA, out _);
        state.Tick = 1799;
        StrategySim.Tick(state, new StrategyTickContext { World = world });
        Assert.Equal(1800, state.Tick);
        Assert.Single(state.Fleets);
        Assert.Equal(baseA.Id, state.Fleets[0].HomeStationId);
    }

    // ---------- StrategicAI pinned fleets ----------

    [Fact]
    public void StrategicAI_PinnedCoalitionFleet_GetsAttackOrder()
    {
        StrategyState state = BaseState();
        state.Stations.Add(Station(1, 0, new WorldVector2(0f, 0f)));
        state.Stations.Add(Station(2, 1, new WorldVector2(100_000f, 0f)));
        FleetRecord pinned = Fleet(1, 0, new WorldVector2(50_000f, 0f), pinned: true, kind: FleetKind.Large);
        state.Fleets.Add(pinned);
        StrategySim.Tick(state, Ctx()); // tick 1: AI decision
        Assert.Equal(FleetState.Attack, pinned.State);
        Assert.Equal(2, pinned.TargetStationId);
    }

    [Fact]
    public void StrategicAI_SkipsFleetInPendingPair()
    {
        StrategyState state = BaseState();
        state.Stations.Add(Station(1, 0, new WorldVector2(0f, 0f)));
        state.Stations.Add(Station(2, 1, new WorldVector2(100_000f, 0f)));
        FleetRecord pinned = Fleet(1, 0, new WorldVector2(50_000f, 0f), pinned: true, kind: FleetKind.Large);
        FleetRecord enemy = Fleet(9, 1, new WorldVector2(50_500f, 0f), pinned: true, kind: FleetKind.Large);
        state.Fleets.Add(pinned);
        state.Fleets.Add(enemy);
        state.PendingPairs.Add("F1:F9");
        StrategySim.Tick(state, Ctx());
        Assert.Equal(FleetState.Patrol, pinned.State);
        Assert.Equal(0, pinned.TargetStationId);
    }

    [Fact]
    public void StrategicAI_PinnedPirateFleet_GetsRaidOrder()
    {
        StrategyState state = BaseState();
        state.Stations.Add(Station(2, 1, new WorldVector2(100_000f, 0f)));
        FleetRecord pirate = Fleet(1, FactionModel.Pirates, new WorldVector2(50_000f, 0f), pinned: true, kind: FleetKind.Pirate);
        state.Fleets.Add(pirate);
        StrategySim.Tick(state, Ctx()); // tick 1: pirate decision
        Assert.Equal(FleetState.Attack, pirate.State);
        Assert.Equal(2, pirate.TargetStationId);
    }

    // ---------- IsCritical + planner ----------

    [Fact]
    public void IsCritical_BothCoalitions()
    {
        Assert.True(StrategyRules.IsCritical(FactionModel.CoalitionA));
        Assert.True(StrategyRules.IsCritical(FactionModel.CoalitionB));
        Assert.False(StrategyRules.IsCritical(FactionModel.Pirates));
        Assert.False(StrategyRules.IsCritical(FactionModel.Traders));
        Assert.False(StrategyRules.IsCritical(FactionModel.Neutral));
    }

    [Fact]
    public void MaterializationPlanner_CriticalOverflow_EvictsNonCriticalFirstThenCritical()
    {
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(32_000f, 0f), ShipCount = 80, IsCritical = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 2, Position = new WorldVector2(33_000f, 0f), ShipCount = 80, IsCritical = true },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 3, Position = new WorldVector2(34_000f, 0f), ShipCount = 30, IsCritical = false },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 4, Position = new WorldVector2(35_000f, 0f), ShipCount = 70, IsCritical = true }
        };
        var pinned = records.Select(r => MaterializationPlanner.Key(r.Kind, r.Id)).ToList();
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        MaterializationPlan plan = MaterializationPlanner.Plan(records, pinned, anchors, shipBudget: 100);
        // Non-critical fleet 3 is evicted first, then critical fleets farthest-first (4, then 2); fleet 1 stays.
        Assert.Contains(plan.ToDematerialize, r => r.Id == 3);
        Assert.Contains(plan.ToDematerialize, r => r.Id == 4);
        Assert.Contains(plan.ToDematerialize, r => r.Id == 2);
        Assert.DoesNotContain(plan.ToDematerialize, r => r.Id == 1);
        Assert.Equal(80, plan.PinnedShipsAfter);

        // >200 critical ships: the budget still holds, farthest critical records are evicted.
        var many = new List<PlannerRecord>();
        for (int i = 0; i < 10; i++)
        {
            many.Add(new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = i + 1, Position = new WorldVector2(31_000f + i * 100f, 0f), ShipCount = 25, IsCritical = true });
        }
        var manyPinned = many.Select(r => MaterializationPlanner.Key(r.Kind, r.Id)).ToList();
        MaterializationPlan manyPlan = MaterializationPlanner.Plan(many, manyPinned, anchors, shipBudget: 200);
        Assert.True(manyPlan.PinnedShipsAfter <= 200);
        Assert.NotEmpty(manyPlan.ToDematerialize);
    }

    [Fact]
    public void MaterializationPlanner_RejectsInvalidRadii()
    {
        var records = new List<PlannerRecord> { new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(0f, 0f), ShipCount = 10 } };
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        Assert.Throws<ArgumentOutOfRangeException>(() => MaterializationPlanner.Plan(records, Array.Empty<long>(), anchors, 100, float.NaN, 35_000f));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaterializationPlanner.Plan(records, Array.Empty<long>(), anchors, 100, -1f, 35_000f));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaterializationPlanner.Plan(records, Array.Empty<long>(), anchors, 100, 40_000f, 35_000f));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaterializationPlanner.Plan(records, Array.Empty<long>(), anchors, 100, 30_000f, float.PositiveInfinity));
    }

    // ---------- RetargetStationReferences / ConvertToPirates ----------

    [Fact]
    public void RetargetStationReferences_UpdatesPatrolCenter()
    {
        StrategyState state = BaseState();
        StationRecord home = Station(1, 0, new WorldVector2(0f, 0f));
        StationRecord next = Station(2, 0, new WorldVector2(100_000f, 0f));
        state.Stations.Add(home);
        state.Stations.Add(next);
        FleetRecord fleet = Fleet(1, 0, new WorldVector2(10_000f, 0f));
        fleet.HomeStationId = 1;
        state.Fleets.Add(fleet);
        StrategySim.MarkStationDestroyedByShip(state, World.Value, home, 2, 5);
        Assert.Equal(2, fleet.HomeStationId);
        Assert.Equal(next.Position, fleet.PatrolCenter);
    }

    [Fact]
    public void ConvertToPirates_RetargetsNonPinnedHomeAndConvoyToPirateStations()
    {
        var state = new StrategyState
        {
            Version = 1,
            Seed = Seed,
            Factions = FactionState.CreateInitial(),
            Tuning = new StrategyTuning { CapitulationHoldTicks = 1, MinCapitulationTick = 0 },
            War = new WarState()
        };
        int q = 0;
        for (int i = 0; i < 2; i++) state.Sectors.Add(new SectorState { Q = q++, R = 0, OwnerFactionId = 0, ControlA = 100f, ControlB = 0f });
        for (int i = 0; i < 8; i++) state.Sectors.Add(new SectorState { Q = q++, R = 0, OwnerFactionId = 1, ControlA = 0f, ControlB = 100f });
        StationRecord pinnedHome = Station(1, 0, new WorldVector2(0f, 0f));
        StationRecord convertedA = Station(3, 0, new WorldVector2(50_000f, 0f));
        StationRecord convertedB = Station(4, 0, new WorldVector2(60_000f, 0f));
        state.Stations.Add(pinnedHome);
        state.Stations.Add(Station(2, 1, new WorldVector2(200_000f, 0f)));
        state.Stations.Add(convertedA);
        state.Stations.Add(convertedB);
        FleetRecord pinned = Fleet(1, 0, new WorldVector2(1_000f, 0f), pinned: true, kind: FleetKind.Large);
        pinned.HomeStationId = 1;
        state.Fleets.Add(pinned);
        FleetRecord unpinned = Fleet(2, 0, new WorldVector2(2_000f, 0f), kind: FleetKind.Medium);
        unpinned.HomeStationId = 1;
        state.Fleets.Add(unpinned);
        state.Convoys.Add(new ConvoyRecord
        {
            Id = 10000,
            Kind = ConvoyKind.Trade,
            FactionId = 0,
            FromStationId = 1,
            ToStationId = 4,
            State = ConvoyState.EnRoute,
            Position = new WorldVector2(3_000f, 0f),
            Ships = { Ship(100500, 0, ShipClass.Small) }
        });

        StrategySim.Tick(state, new StrategyTickContext { World = World.Value });

        Assert.True(state.War.CoalitionACapitulated);
        Assert.Equal(FactionModel.CoalitionA, pinnedHome.FactionId);
        Assert.Equal(FactionModel.CoalitionA, pinned.FactionId);
        Assert.Equal(1, pinned.HomeStationId);
        Assert.Equal(FactionModel.Pirates, unpinned.FactionId);
        Assert.Equal(convertedA.Id, unpinned.HomeStationId);
        ConvoyRecord convoy = state.Convoys[0];
        Assert.Equal(FactionModel.Pirates, convoy.FactionId);
        Assert.Equal(convertedA.Id, convoy.FromStationId);
        Assert.Equal(convertedB.Id, convoy.ToStationId);
    }

    [Theory]
    [InlineData(100_000f)]
    [InlineData(300_000f)]
    [InlineData(425_000f)]
    [InlineData(600_000f)]
    public void PirateFleets_16Of16_BoundToFields_AndClearOfGiant(float radius)
    {
        foreach (ulong seed in new[] { 123456789UL, 20261226UL, 42UL })
        {
            WorldModel world = WorldGenerator.Generate(seed, radius);
            StrategyState state = StrategyInitializer.Create(seed, radius, world);
            var pirateBases = new HashSet<int>(state.Stations
                .Where(s => s.FactionId == FactionModel.Pirates && s.Kind == StrategicPointKind.Base)
                .Select(s => s.Id));
            List<FleetRecord> pirates = state.Fleets.Where(f => f.FactionId == FactionModel.Pirates).ToList();
            Assert.Equal(StrategyInitializer.PirateFleets, pirates.Count);
            var usedFields = new HashSet<int>();
            foreach (FleetRecord fleet in pirates)
            {
                Assert.Equal(FleetKind.Pirate, fleet.Kind);
                Assert.Contains(fleet.HomeStationId, pirateBases);
                AsteroidFieldRecord? nearest = null;
                float best = float.MaxValue;
                for (int i = 0; i < world.AsteroidFields.Count; i++)
                {
                    float d = world.AsteroidFields[i].Position.DistanceSquaredTo(fleet.Position);
                    if (d < best)
                    {
                        best = d;
                        nearest = world.AsteroidFields[i];
                    }
                }
                Assert.NotNull(nearest);
                float minDist = MathF.Max(2000f, AsteroidFieldLayout.GiantMaxOffset(nearest!) + AsteroidFieldLayout.GiantSpawnRadiusMeters + 1600f);
                float maxDist = MathF.Max(minDist + 500f, 4000f);
                float dist = nearest!.Position.DistanceTo(fleet.Position);
                Assert.InRange(dist, minDist - 0.5f, maxDist + 0.5f); // near its field, clear of the giant slot
                Assert.True(fleet.Position.Length >= WorldGenerator.SunSafeRadiusMeters - 0.5f, "pirate inside sun-safe radius: " + fleet.Position.Length);
                foreach (StationRecord st in state.Stations)
                {
                    Assert.True(st.Position.DistanceTo(fleet.Position) >= StrategyInitializer.PirateStationGapMeters - 0.5f,
                        "pirate fleet too close to station " + st.Id + " dist=" + st.Position.DistanceTo(fleet.Position) + " radius=" + radius);
                }
                Assert.True(usedFields.Add(nearest.Id), "two pirate fleets share field " + nearest.Id);
            }
            Assert.Equal(StrategyInitializer.PirateFleets, usedFields.Count);
            float maxR = radius * StrategyInitializer.MaxPositionFraction;
            for (int i = 0; i < world.AsteroidFields.Count; i++)
            {
                Assert.True(StrategyInitializer.TryFindPirateFleetPosition(world.AsteroidFields[i], world, maxR, out _, 0, state.Stations),
                    "no pirate fleet slot for field " + world.AsteroidFields[i].Id + " radius=" + radius);
            }
        }
    }

    // ---------- 7.5.1 regression fixes ----------

    [Fact]
    public void TickContacts_StationPairRespectsFleetCooldown()
    {
        StrategyState state = BaseState();
        state.Tick = 10;
        StationRecord station = Station(1, FactionModel.CoalitionB, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        state.Stations.Add(station);
        FleetRecord fleet = Fleet(1, FactionModel.CoalitionA, new WorldVector2(3000f, 0f), pinned: true);
        fleet.State = FleetState.Attack;
        fleet.TargetStationId = 1;
        fleet.NextBattleTick = 50;
        state.Fleets.Add(fleet);
        StrategySim.Tick(state, Ctx());
        Assert.DoesNotContain("F1:S1", state.PendingPairs);

        fleet.NextBattleTick = 0;
        state.Tick = 10;
        StrategySim.Tick(state, Ctx());
        Assert.Contains("F1:S1", state.PendingPairs);
    }

    [Fact]
    public void TickStationSieges_MaterializedStation_SkipsCaptureWhenFleetInOtherPendingPair()
    {
        StrategyState state = BaseState();
        state.Tick = 20;
        StationRecord station = Station(1, FactionModel.CoalitionB, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        station.Health = 0.2f;
        state.Stations.Add(station);
        FleetRecord fleet = Fleet(1, FactionModel.CoalitionA, new WorldVector2(1000f, 0f), pinned: true);
        fleet.State = FleetState.Attack;
        fleet.TargetStationId = 1;
        state.Fleets.Add(fleet);
        FleetRecord other = Fleet(2, FactionModel.CoalitionB, new WorldVector2(2000f, 0f), pinned: true);
        state.Fleets.Add(other);
        state.PendingPairs.Add("F1:F2");
        state.PendingPairs.Add("F1:S1");

        StrategySim.Tick(state, Ctx());

        Assert.Equal(FactionModel.CoalitionB, station.FactionId);
        Assert.Equal(0.2f, station.Health);
        Assert.Contains("F1:F2", state.PendingPairs);
        Assert.DoesNotContain("F1:S1", state.PendingPairs);
    }

    [Fact]
    public void RealBattleTracker_CapturedSiblingFleets_SingleResolution()
    {
        StrategyState state = BaseState();
        state.Tick = 20;
        StationRecord station = Station(1, FactionModel.Pirates, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        station.Health = 0.2f;
        state.Stations.Add(station);
        FleetRecord f1 = Fleet(1, FactionModel.CoalitionA, new WorldVector2(3000f, 0f), pinned: true);
        f1.State = FleetState.Attack;
        f1.TargetStationId = 1;
        state.Fleets.Add(f1);
        FleetRecord f2 = Fleet(2, FactionModel.CoalitionA, new WorldVector2(4000f, 0f), pinned: true);
        f2.State = FleetState.Attack;
        f2.TargetStationId = 1;
        state.Fleets.Add(f2);
        state.PendingPairs.Add("F1:S1");
        state.PendingPairs.Add("F2:S1");

        var tracker = new RealBattleTracker();
        var materialized = new List<string> { "F1", "F2", "S1" };
        Func<string, float> strengthOf = key => key == "S1"
            ? StrategyRuntimeRules.StationBattleStrength(station.Health, station.DestroyedAtTick)
            : AutoBattle.RawStrength(key == "F1" ? f1.Ships : f2.Ships);
        Func<string, int> factionOf = key => key == "S1" ? station.FactionId : key == "F1" ? f1.FactionId : f2.FactionId;
        Assert.Empty(tracker.Sync(state, materialized, strengthOf, factionOf));
        Assert.Equal(2, tracker.ActiveCount);

        long tick = 22;
        Assert.True(StrategySim.CaptureStationByShip(state, World.Value, station, f1, tick));
        Assert.Equal(FactionModel.CoalitionA, station.FactionId);

        List<RealBattleResolution> resolutions = tracker.Sync(state, materialized, strengthOf, factionOf);
        Assert.Single(resolutions);
        RealBattleResolution r = resolutions[0];
        Assert.Equal("F1:S1", r.PairKey);
        Assert.Equal("captured", r.Reason);
        Assert.Equal(FactionModel.CoalitionA, r.WinnerFaction);
        Assert.Equal(FactionModel.Pirates, r.FactionB);
        Assert.True(StrategySim.ResolveRealBattle(state, World.Value, r.KindA, r.IdA, r.KindB, r.IdB, r.WinnerFaction, tick, r.LostA, r.LostB, r.FactionA, r.FactionB));
        Assert.Single(state.Events, e => e.Kind == StrategyEventKind.RealBattleResolved);
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public void RealBattleTracker_StationOwnerChangeToThirdParty_NotCaptured()
    {
        StrategyState state = BaseState();
        state.Tick = 20;
        StationRecord station = Station(1, FactionModel.Pirates, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        station.Health = 0.2f;
        state.Stations.Add(station);
        FleetRecord f1 = Fleet(1, FactionModel.CoalitionA, new WorldVector2(3000f, 0f), pinned: true);
        f1.State = FleetState.Attack;
        f1.TargetStationId = 1;
        state.Fleets.Add(f1);
        state.PendingPairs.Add("F1:S1");
        var tracker = new RealBattleTracker();
        var materialized = new List<string> { "F1", "S1" };
        Func<string, float> strengthOf = key => key == "S1"
            ? StrategyRuntimeRules.StationBattleStrength(station.Health, station.DestroyedAtTick)
            : AutoBattle.RawStrength(f1.Ships);
        Func<string, int> factionOf = key => key == "S1" ? station.FactionId : f1.FactionId;
        Assert.Empty(tracker.Sync(state, materialized, strengthOf, factionOf));
        Assert.Equal(1, tracker.ActiveCount);

        // A third party (CoalitionB) takes the station: not a victory of the original pair sides (Pirates vs A).
        station.FactionId = FactionModel.CoalitionB;
        station.Health = 1f;
        state.PendingPairs.Remove("F1:S1");
        List<RealBattleResolution> resolutions = tracker.Sync(state, materialized, strengthOf, factionOf);
        Assert.Empty(resolutions);
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public void RealBattleTracker_CapitulationStationConvertedToPirates_NotCaptured()
    {
        StrategyState state = BaseState();
        state.Tick = 20;
        StationRecord station = Station(1, FactionModel.CoalitionB, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        state.Stations.Add(station);
        FleetRecord f1 = Fleet(1, FactionModel.CoalitionA, new WorldVector2(3000f, 0f), pinned: true);
        f1.State = FleetState.Attack;
        f1.TargetStationId = 1;
        state.Fleets.Add(f1);
        state.PendingPairs.Add("F1:S1");
        var tracker = new RealBattleTracker();
        var materialized = new List<string> { "F1", "S1" };
        Func<string, float> strengthOf = key => key == "S1"
            ? StrategyRuntimeRules.StationBattleStrength(station.Health, station.DestroyedAtTick)
            : AutoBattle.RawStrength(f1.Ships);
        Func<string, int> factionOf = key => key == "S1" ? station.FactionId : f1.FactionId;
        Assert.Empty(tracker.Sync(state, materialized, strengthOf, factionOf));
        Assert.Equal(1, tracker.ActiveCount);

        station.FactionId = FactionModel.Pirates;
        state.PendingPairs.Remove("F1:S1");
        List<RealBattleResolution> resolutions = tracker.Sync(state, materialized, strengthOf, factionOf);
        Assert.Empty(resolutions);
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public void StationMaterializationPlanner_PendingStationBusy_NotEvicted()
    {
        var stations = new List<StationRecord>();
        for (int i = 1; i <= 17; i++)
        {
            StationRecord st = Station(i, FactionModel.CoalitionA, new WorldVector2(i * 1000f, 0f));
            st.IsMaterialized = true;
            stations.Add(st);
        }
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        StationMaterializationPlan plan = StationMaterializationPlanner.Plan(stations, anchors, new[] { 17 });
        Assert.DoesNotContain(plan.ToDematerialize, s => s.Id == 17);
        Assert.Contains(plan.ToDematerialize, s => s.Id == 16);
    }

    [Fact]
    public void RemovePendingPairsForStation_ClearsOnlyStationPairs()
    {
        StrategyState state = BaseState();
        state.PendingPairs.Add("F1:F2");
        state.PendingPairs.Add("F1:S1");
        state.PendingPairs.Add("F2:S1");
        StrategySim.RemovePendingPairsForStation(state, 1);
        Assert.Equal(new[] { "F1:F2" }, state.PendingPairs);
    }

    [Fact]
    public void ConvertToPirates_DeadPirateStation_NotUsedAsHomeOrEndpoint()
    {
        var state = new StrategyState
        {
            Version = 1,
            Seed = Seed,
            Factions = FactionState.CreateInitial(),
            Tuning = new StrategyTuning { CapitulationHoldTicks = 1, MinCapitulationTick = 0 },
            War = new WarState()
        };
        int q = 0;
        for (int i = 0; i < 2; i++) state.Sectors.Add(new SectorState { Q = q++, R = 0, OwnerFactionId = 0, ControlA = 100f, ControlB = 0f });
        for (int i = 0; i < 8; i++) state.Sectors.Add(new SectorState { Q = q++, R = 0, OwnerFactionId = 1, ControlA = 0f, ControlB = 100f });
        StationRecord pinnedHome = Station(1, FactionModel.CoalitionA, new WorldVector2(0f, 0f));
        StationRecord convertedA = Station(3, FactionModel.CoalitionA, new WorldVector2(50_000f, 0f));
        StationRecord convertedB = Station(4, FactionModel.CoalitionA, new WorldVector2(60_000f, 0f));
        StationRecord deadPirate = Station(5, FactionModel.Pirates, new WorldVector2(2500f, 0f));
        deadPirate.DestroyedAtTick = 5;
        deadPirate.Health = 0f;
        state.Stations.Add(pinnedHome);
        state.Stations.Add(Station(2, FactionModel.CoalitionB, new WorldVector2(200_000f, 0f)));
        state.Stations.Add(convertedA);
        state.Stations.Add(convertedB);
        state.Stations.Add(deadPirate);
        FleetRecord pinned = Fleet(1, FactionModel.CoalitionA, new WorldVector2(1000f, 0f), pinned: true, kind: FleetKind.Large);
        pinned.HomeStationId = 1;
        state.Fleets.Add(pinned);
        FleetRecord unpinned = Fleet(2, FactionModel.CoalitionA, new WorldVector2(2_000f, 0f), kind: FleetKind.Medium);
        unpinned.HomeStationId = 1;
        state.Fleets.Add(unpinned);
        state.Convoys.Add(new ConvoyRecord
        {
            Id = 10000,
            Kind = ConvoyKind.Trade,
            FactionId = FactionModel.CoalitionA,
            FromStationId = 1,
            ToStationId = 5,
            State = ConvoyState.EnRoute,
            Position = new WorldVector2(3_000f, 0f),
            Ships = { Ship(100500, FactionModel.CoalitionA, ShipClass.Small) }
        });

        StrategySim.Tick(state, new StrategyTickContext { World = World.Value });

        Assert.True(state.War.CoalitionACapitulated);
        Assert.Equal(FactionModel.Pirates, unpinned.FactionId);
        Assert.Equal(convertedA.Id, unpinned.HomeStationId);
        ConvoyRecord convoy = state.Convoys[0];
        Assert.Equal(FactionModel.Pirates, convoy.FactionId);
        Assert.Equal(convertedA.Id, convoy.FromStationId);
        Assert.NotEqual(deadPirate.Id, convoy.ToStationId);
        Assert.Equal(convertedB.Id, convoy.ToStationId);
    }

    [Fact]
    public void PirateRespawnRules_CapturedBaseExcluded()
    {
        WorldModel world = World.Value;
        StrategyState state = PirateState(out StationRecord baseA, out StationRecord baseB);
        baseA.FactionId = FactionModel.CoalitionA;
        baseB.DestroyedAtTick = 5;
        Assert.False(PirateRespawnRules.Tick(state, world, 1800));
    }

    [Fact]
    public void PirateRespawnRules_PrefersUnoccupiedField()
    {
        WorldModel world = World.Value;
        StrategyState state = PirateState(out StationRecord baseA, out StationRecord baseB);
        state.Stations.Remove(baseB);
        AsteroidFieldRecord field0 = world.AsteroidFields[0];
        FleetRecord existing = Fleet(1000, FactionModel.Pirates, field0.Position, kind: FleetKind.Pirate);
        state.Fleets.Add(existing);
        Assert.True(PirateRespawnRules.Tick(state, world, 1800));
        FleetRecord spawned = state.Fleets.First(f => f.Id != existing.Id);
        AsteroidFieldRecord? nearest = null;
        float best = float.MaxValue;
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            float d = world.AsteroidFields[i].Position.DistanceSquaredTo(spawned.Position);
            if (d < best) { best = d; nearest = world.AsteroidFields[i]; }
        }
        Assert.NotNull(nearest);
        Assert.NotEqual(field0.Id, nearest!.Id);
        Assert.Equal(baseA.Id, spawned.HomeStationId);
    }
}
