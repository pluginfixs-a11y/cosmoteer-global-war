using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Territory;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class TerritoryTests
{
    // Balance contract (stage 7 may update deliberately): exact expected numbers below depend on current tuning.
    private const ulong Seed = 20261227UL;
    private const float Radius = 425_000f;
    private const float HexRadius = Radius / 10f;

    private static WorldModel MinimalWorld()
    {
        return new WorldModel { Seed = Seed, RadiusMeters = Radius, PlayerFactionId = 0, HomeSpawn = new WorldVector2(0f, 0f) };
    }

    private static StrategyState NewState()
    {
        return new StrategyState
        {
            Version = 1,
            Seed = Seed,
            Factions = FactionState.CreateInitial(),
            Tuning = new StrategyTuning(),
            War = new WarState()
        };
    }

    private static StrategyTickContext Context()
    {
        return new StrategyTickContext { World = MinimalWorld() };
    }

    private static SectorState AddSector(StrategyState state, WorldVector2 pos, int owner, float controlA, float controlB)
    {
        HexCoord hex = HexSectors.WorldToHex(pos, HexRadius);
        var sector = new SectorState { Q = hex.Q, R = hex.R, OwnerFactionId = owner, ControlA = controlA, ControlB = controlB };
        state.Sectors.Add(sector);
        state.Sectors.Sort((a, b) => a.Q != b.Q ? a.Q.CompareTo(b.Q) : a.R.CompareTo(b.R));
        return sector;
    }

    private static StationRecord AddStation(StrategyState state, int id, int faction, WorldVector2 pos, float health = 1f, float defense = 1f)
    {
        var station = new StationRecord
        {
            Id = id,
            FactionId = faction,
            Position = pos,
            RadiusMeters = 800f,
            Health = health,
            Defense = defense
        };
        state.Stations.Add(station);
        state.Stations.Sort((a, b) => a.Id.CompareTo(b.Id));
        return station;
    }

    private static FleetRecord AddFleet(StrategyState state, int id, int faction, FleetKind kind, WorldVector2 pos, int homeStationId, int ships = 1, ShipClass cls = ShipClass.Large, bool pinned = false)
    {
        var fleet = new FleetRecord
        {
            Id = id,
            FactionId = faction,
            Kind = kind,
            Position = pos,
            PatrolCenter = pos,
            HomeStationId = homeStationId,
            State = FleetState.Patrol
        };
        for (int i = 0; i < ships; i++)
        {
            fleet.Ships.Add(new ShipRecord
            {
                Id = 100000 + id * 100 + i,
                BlueprintId = "Falconet",
                Role = ShipRole.Combat,
                FactionId = faction,
                Class = cls,
                Position = pos,
                HealthFraction = 1f,
                Supplies = 100f,
                Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal),
                IsPinned = pinned
            });
        }
        state.Fleets.Add(fleet);
        state.Fleets.Sort((a, b) => a.Id.CompareTo(b.Id));
        return fleet;
    }

    [Fact]
    public void Territory_Defaults_MatchOwnerDecisions()
    {
        var t = new StrategyTuning();
        Assert.Equal(0.40f, t.CapitulationControlShare);
        Assert.Equal(7200, t.CapitulationHoldTicks);
        Assert.Equal(36000, t.MinCapitulationTick);
        Assert.Equal(0.15f, t.MotherShipLossPenalty);
        Assert.Equal(7200, t.FullControlResettleTicks);
        Assert.Equal(25f, t.ResettlementMinorShare);
        Assert.Equal(10800, t.StationRebuildTicks);
        Assert.Equal(0.5f, t.StationRebuildDefenseBonus);
        Assert.Equal(3f, t.MaxStationDefense);
        Assert.Equal(0.35f, t.StationCaptureHealth);
        Assert.Equal(0.002f, t.StationSiegeDamagePerPower);
        Assert.Equal(10f, t.BattleControlShift);
        Assert.Equal(8f, t.PlayerBattleAidControlShift);
        Assert.Equal(15f, t.StationCaptureControlShift);
        Assert.Equal(5f, t.PirateRaidControlShift);
        Assert.Equal(60f, t.OwnerControlThreshold);
        Assert.Equal(10f, t.PlayerThreatThresholdPower);
        Assert.Equal(1800, t.PlayerThreatCooldownTicks);
    }

    [Fact]
    public void Territory_InitialControlFromWorld_MatchesOwnerThreshold()
    {
        var world = MinimalWorld();
        world.Sectors.Add(new HexSectorState { Q = 0, R = 0, ControlByFaction = new SortedDictionary<int, float> { [0] = 0.75f, [1] = 0.25f } });
        world.Sectors.Add(new HexSectorState { Q = 1, R = 0, ControlByFaction = new SortedDictionary<int, float> { [0] = 0.5f } });
        world.Sectors.Add(new HexSectorState { Q = 0, R = 1, ControlByFaction = new SortedDictionary<int, float> { [1] = 0.8f } });
        world.Sectors.Add(new HexSectorState { Q = 1, R = 1 });
        world.Sectors.Add(new HexSectorState { Q = 2, R = 1, ControlByFaction = new SortedDictionary<int, float> { [0] = 0.3f, [1] = 0.2f, [-1] = 0.5f } });
        StrategyState state = NewState();
        foreach (HexSectorState ws in world.Sectors)
        {
            state.Sectors.Add(new SectorState { Q = ws.Q, R = ws.R, OwnerFactionId = 0, ControlA = 100f, ControlB = 100f });
        }

        TerritoryState.Initialize(state, world);

        SectorState s00 = state.Sectors.First(s => s.Q == 0 && s.R == 0);
        Assert.Equal(75f, s00.ControlA, 3);
        Assert.Equal(25f, s00.ControlB, 3);
        Assert.Equal(0, s00.OwnerFactionId);
        Assert.Equal(0, s00.FullControlTicks);
        Assert.Equal(0, s00.OwnerSinceTick);

        SectorState s10 = state.Sectors.First(s => s.Q == 1 && s.R == 0);
        Assert.Equal(50f, s10.ControlA, 3);
        Assert.Equal(0f, s10.ControlB, 3);
        Assert.Equal(-1, s10.OwnerFactionId);

        SectorState s01 = state.Sectors.First(s => s.Q == 0 && s.R == 1);
        Assert.Equal(0f, s01.ControlA, 3);
        Assert.Equal(80f, s01.ControlB, 3);
        Assert.Equal(1, s01.OwnerFactionId);

        SectorState s11 = state.Sectors.First(s => s.Q == 1 && s.R == 1);
        Assert.Equal(0f, s11.ControlA, 3);
        Assert.Equal(0f, s11.ControlB, 3);
        Assert.Equal(-1, s11.OwnerFactionId);

        SectorState s21 = state.Sectors.First(s => s.Q == 2 && s.R == 1);
        Assert.Equal(30f, s21.ControlA, 3);
        Assert.Equal(20f, s21.ControlB, 3);
        Assert.Equal(50f, s21.ControlA + s21.ControlB, 3);
        Assert.Equal(-1, s21.OwnerFactionId);
        Assert.True(TerritoryState.IsFront(s21));
        Assert.False(TerritoryState.IsFront(s00));
        Assert.False(TerritoryState.IsFront(s10));
    }

    [Fact]
    public void Territory_BattleControlFlow_OwnerFlipsAtThreshold()
    {
        StrategyState state = NewState();
        WorldModel world = MinimalWorld();
        SectorState sector = AddSector(state, new WorldVector2(0f, 0f), 0, 100f, 0f);

        TerritoryState.OnBattle(state, world, new WorldVector2(0f, 0f), 5, 1, 0);
        Assert.Equal(90f, sector.ControlA, 3);
        Assert.Equal(10f, sector.ControlB, 3);
        Assert.Equal(0, sector.OwnerFactionId);
        Assert.Equal(1, sector.BattleCount);
        Assert.Equal(5, sector.LastBattleTick);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.SectorCaptured);

        for (int i = 0; i < 4; i++)
        {
            TerritoryState.OnBattle(state, world, new WorldVector2(0f, 0f), 6 + i, 1, 0);
        }
        // 100/0 -> 90/10 -> 80/20 -> 70/30 -> 60/40 -> 50/50: owner becomes neutral (-1).
        Assert.Equal(50f, sector.ControlA, 3);
        Assert.Equal(50f, sector.ControlB, 3);
        Assert.Equal(-1, sector.OwnerFactionId);
        Assert.Single(state.Events, e => e.Kind == StrategyEventKind.SectorCaptured && e.FactionA == -1 && e.FactionB == 0);

        TerritoryState.OnBattle(state, world, new WorldVector2(0f, 0f), 10, 1, 0);
        Assert.Equal(40f, sector.ControlA, 3);
        Assert.Equal(60f, sector.ControlB, 3);
        Assert.Equal(1, sector.OwnerFactionId);
        Assert.Equal(10, sector.OwnerSinceTick);
        Assert.Equal(2, state.War.Stats.SectorCaptures);
        Assert.Equal(2, state.Events.Count(e => e.Kind == StrategyEventKind.SectorCaptured));
        Assert.Equal(2, state.War.News.Count(n => n.Kind == WarNewsKind.SectorCaptured));

        // Pirate winner only raids control; no ownership change.
        StrategyState pirateState = NewState();
        SectorState pirateSector = AddSector(pirateState, new WorldVector2(0f, 0f), 0, 100f, 0f);
        TerritoryState.OnBattle(pirateState, world, new WorldVector2(0f, 0f), 3, 2, 0);
        Assert.Equal(95f, pirateSector.ControlA, 3);
        Assert.Equal(0f, pirateSector.ControlB, 3);
        Assert.Equal(0, pirateSector.OwnerFactionId);
        Assert.DoesNotContain(pirateState.Events, e => e.Kind == StrategyEventKind.SectorCaptured);

        // ClampPair keeps the pair sum within 100 after mixed shifts.
        StrategyState clampState = NewState();
        SectorState clampSector = AddSector(clampState, new WorldVector2(0f, 0f), 0, 80f, 0f);
        clampSector.ControlB = 60f;
        TerritoryState.OnBattle(clampState, world, new WorldVector2(0f, 0f), 4, 0, 2);
        Assert.True(clampSector.ControlA + clampSector.ControlB <= 100.01f, "sum=" + (clampSector.ControlA + clampSector.ControlB));
        Assert.Equal(100f, clampSector.ControlA + clampSector.ControlB, 2);
        Assert.Equal(clampSector.OwnerFactionId, TerritoryState.ComputeOwner(clampSector, 60f));
    }

    [Fact]
    public void StationCaptureHealth_HighThreshold_NoInstantRecapture()
    {
        StrategyState state = NewState();
        state.Tuning!.StationCaptureHealth = 0.8f;
        WorldModel world = MinimalWorld();
        var targetPos = new WorldVector2(100_000f, 0f);
        AddSector(state, targetPos, 1, 0f, 100f);
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        StationRecord target = AddStation(state, 10, 1, targetPos);
        AddStation(state, 2, 1, new WorldVector2(200_000f, 0f));
        FleetRecord attacker = AddFleet(state, 1, 0, FleetKind.Large, targetPos, 1, ships: 5);
        AddFleet(state, 5, 1, FleetKind.Large, new WorldVector2(0f, 300_000f), 10, ships: 1);

        // 50 power * 0.002 / defense 1 = 0.1 per tick; with threshold 0.8 capture happens on tick 2.
        for (int i = 0; i < 10 && target.FactionId == 1; i++)
        {
            StrategySim.Tick(state, Context());
        }
        Assert.Equal(0, target.FactionId);
        // Recheck 018 (F42): capture restores full health and starts a capture-immunity window.
        Assert.Equal(1f, target.Health);
        Assert.True(target.CaptureImmuneUntilTick > state.Tick);
        // A fresh full Large fleet (12 ships, ~0.25 damage per tick) adjacent to the captured station
        // must not instantly re-capture it on the next tick while the immunity window is active.
        state.Fleets.Remove(attacker);
        FleetRecord reattacker = AddFleet(state, 6, 1, FleetKind.Large, targetPos, 2, ships: 12);
        reattacker.State = FleetState.Attack;
        reattacker.TargetStationId = target.Id;
        StrategySim.Tick(state, Context());
        Assert.Equal(0, target.FactionId);
        Assert.True(target.Health > 0.7f, "health=" + target.Health);
        // Once the immunity window expires the sieging fleet captures the undefended station.
        target.CaptureImmuneUntilTick = state.Tick - 1;
        target.Health = 0.1f;
        StrategySim.Tick(state, Context());
        Assert.Equal(1, target.FactionId);
        Assert.NotNull(reattacker);
        Assert.NotNull(attacker);
    }

    [Fact]
    public void Territory_StationSiege_CapturedByCoalition()
    {
        StrategyState state = NewState();
        WorldModel world = MinimalWorld();
        var targetPos = new WorldVector2(100_000f, 0f);
        SectorState sector = AddSector(state, targetPos, 1, 0f, 100f);
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 10, 1, targetPos);
        AddStation(state, 11, 0, new WorldVector2(300_000f, 0f));
        AddStation(state, 2, 1, new WorldVector2(200_000f, 0f));
        FleetRecord attacker = AddFleet(state, 1, 0, FleetKind.Large, targetPos, 1, ships: 5);
        FleetRecord defender = AddFleet(state, 5, 1, FleetKind.Large, new WorldVector2(0f, 300_000f), 10, ships: 1);
        var convoy = new ConvoyRecord
        {
            Id = 100,
            FactionId = FactionModel.Traders,
            Kind = ConvoyKind.Trade,
            Position = new WorldVector2(0f, 0f),
            FromStationId = 10,
            ToStationId = 2,
            State = ConvoyState.Loading
        };
        convoy.Ships.Add(new ShipRecord { Id = 300001, BlueprintId = "Courier", Role = ShipRole.Transport, FactionId = FactionModel.Traders, Class = ShipClass.Civilian, Position = convoy.Position, HealthFraction = 1f, Supplies = 100f, Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal) });
        state.Convoys.Add(convoy);

        // 50 power * 0.002 / defense 1 = 0.1 health per tick; capture threshold 0.35 -> tick 7.
        for (int i = 0; i < 6; i++)
        {
            StrategySim.Tick(state, Context());
        }
        StationRecord station10 = state.Stations.First(s => s.Id == 10);
        Assert.Equal(1, station10.FactionId);
        Assert.Equal(0.4f, station10.Health, 3);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.StationCaptured);

        StrategySim.Tick(state, Context());
        Assert.Equal(7, state.Tick);
        Assert.Equal(0, station10.FactionId);
        // Recheck 018 (F42): capture restores full health and starts a capture-immunity window.
        Assert.Equal(1f, station10.Health, 3);
        Assert.Equal(state.Tick + StrategySim.StationCaptureImmunityTicks, station10.CaptureImmuneUntilTick);
        Assert.Equal(0, station10.DestroyedAtTick);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.StationCaptured && e.FactionA == 0 && e.FactionB == 1);
        Assert.Contains(state.War.News, n => n.Kind == WarNewsKind.StationCaptured && n.FactionA == 0 && n.FactionB == 1);
        Assert.Equal(1, state.War.Stats.StationsCaptured);

        // Fleet references move to the old owner's nearest living station; the attacker docks at the
        // captured station. The convoy keeps From=10 because moving it to station 2 would collapse From==To
        // (trader keeps trading between the captured station and station 2).
        Assert.Equal(2, defender.HomeStationId);
        Assert.Equal(10, convoy.FromStationId);
        Assert.Equal(2, convoy.ToStationId);
        Assert.Equal(10, attacker.HomeStationId);
        Assert.Equal(FleetState.Patrol, attacker.State);
        Assert.Equal(0, attacker.TargetStationId);

        // Sector control: B 100 -> 85, A 0 -> 15; owner stays B.
        Assert.Equal(15f, sector.ControlA, 3);
        Assert.Equal(85f, sector.ControlB, 3);
        Assert.Equal(1, sector.OwnerFactionId);

        // Pinned (materialized) defender within 4 km of the station blocks the siege.
        StrategyState blocked = NewState();
        WorldModel blockedWorld = MinimalWorld();
        AddSector(blocked, targetPos, 1, 0f, 100f);
        AddStation(blocked, 1, 0, new WorldVector2(0f, 0f));
        StationRecord blockedStation = AddStation(blocked, 10, 1, targetPos);
        AddStation(blocked, 2, 1, new WorldVector2(200_000f, 0f));
        AddFleet(blocked, 1, 0, FleetKind.Large, targetPos, 1, ships: 5);
        AddFleet(blocked, 5, 1, FleetKind.Large, new WorldVector2(102_000f, 0f), 10, ships: 1, pinned: true);
        for (int i = 0; i < 10; i++)
        {
            StrategySim.Tick(blocked, Context());
        }
        Assert.Equal(1, blockedStation.FactionId);
        Assert.Equal(1f, blockedStation.Health, 3);
        Assert.Equal(0, blocked.War.Stats.StationsCaptured);
    }

    [Fact]
    public void Territory_PirateSiege_DestroysStation_RebuildsAfter3hWithBetterDefense()
    {
        StrategyState state = NewState();
        state.Tuning.StationRebuildTicks = 40;
        WorldModel world = MinimalWorld();
        var targetPos = new WorldVector2(100_000f, 0f);
        SectorState sector = AddSector(state, targetPos, 0, 100f, 0f);
        AddStation(state, 10, 0, targetPos);
        AddStation(state, 11, 0, new WorldVector2(150_000f, 0f));
        AddStation(state, 20, 2, new WorldVector2(50_000f, 0f));
        FleetRecord pirate = AddFleet(state, 1, 2, FleetKind.Pirate, targetPos, 20, ships: 5);
        FleetRecord weakFleet = AddFleet(state, 5, 0, FleetKind.Medium, new WorldVector2(120_000f, 0f), 10, ships: 1, cls: ShipClass.Medium);
        var convoy = new ConvoyRecord
        {
            Id = 100,
            FactionId = 0,
            Kind = ConvoyKind.Trade,
            Position = new WorldVector2(120_000f, 0f),
            FromStationId = 10,
            ToStationId = 11,
            State = ConvoyState.Loading
        };
        convoy.Ships.Add(new ShipRecord { Id = 300001, BlueprintId = "Auklet", Role = ShipRole.Transport, FactionId = 0, Class = ShipClass.Civilian, Position = convoy.Position, HealthFraction = 1f, Supplies = 100f, Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal) });
        state.Convoys.Add(convoy);

        for (int i = 0; i < 10; i++)
        {
            StrategySim.Tick(state, Context());
        }
        StationRecord station10 = state.Stations.First(s => s.Id == 10);
        Assert.Equal(10, state.Tick);
        Assert.Equal(0f, station10.Health, 3);
        Assert.Equal(10, station10.DestroyedAtTick);
        Assert.Equal(0, station10.FactionId);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.StationDestroyed && e.FactionA == 0 && e.FactionB == 2);
        Assert.Contains(state.War.News, n => n.Kind == WarNewsKind.StationDestroyed && n.FactionA == 0 && n.FactionB == 2);
        Assert.Equal(1, state.War.Stats.StationsDestroyed);
        Assert.Equal(FleetState.Patrol, pirate.State);
        Assert.Equal(11, weakFleet.HomeStationId);
        // The only living station (11) is already the convoy's To: From stays on the destroyed station
        // (convoy pauses until rebuild) instead of looping From == To == 11.
        Assert.Equal(10, convoy.FromStationId);
        Assert.Equal(11, convoy.ToStationId);
        Assert.Equal(95f, sector.ControlA, 3); // destroyed station: owner lost 5 control

        // Rebuild after StationRebuildTicks (40): Health 1, Defense 1 + 0.5.
        for (int i = 0; i < 40; i++)
        {
            StrategySim.Tick(state, Context());
        }
        Assert.Equal(50, state.Tick);
        Assert.Equal(0, station10.DestroyedAtTick);
        Assert.Equal(1f, station10.Health, 3);
        Assert.Equal(1.5f, station10.Defense, 3);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.StationBuilt && e.FactionA == 0);
        Assert.Contains(state.War.News, n => n.Kind == WarNewsKind.StationBuilt && n.FactionA == 0);
        Assert.Equal(1, state.War.Stats.StationsBuilt);

        // Defense is capped at MaxStationDefense (3) across repeated rebuild cycles.
        StrategyState capState = NewState();
        capState.Tuning.StationRebuildTicks = 5;
        StationRecord capStation = AddStation(capState, 1, 0, new WorldVector2(0f, 0f), health: 0f, defense: 2.9f);
        capStation.DestroyedAtTick = 1;
        for (int i = 0; i < 6; i++)
        {
            StrategySim.Tick(capState, Context());
        }
        Assert.Equal(0, capStation.DestroyedAtTick);
        Assert.Equal(1f, capStation.Health, 3);
        Assert.Equal(3f, capStation.Defense, 3);
    }

    [Fact]
    public void Territory_FullControl_ResettlesAtN()
    {
        StrategyState state = NewState();
        state.Tuning.FullControlResettleTicks = 5;
        WorldModel world = MinimalWorld();
        SectorState sector = AddSector(state, new WorldVector2(0f, 0f), 0, 100f, 0f);

        for (int i = 0; i < 4; i++)
        {
            StrategySim.Tick(state, Context());
        }
        Assert.Equal(4, sector.FullControlTicks);
        Assert.Equal(4, state.War.Stats.MaxFullControlTicks);
        Assert.Equal(0, state.War.Stats.SectorResettles);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.SectorResettled);

        StrategySim.Tick(state, Context());
        Assert.Equal(5, state.Tick);
        Assert.Equal(75f, sector.ControlA, 3);
        Assert.Equal(25f, sector.ControlB, 3);
        Assert.Equal(0, sector.OwnerFactionId);
        Assert.Equal(0, sector.FullControlTicks);
        Assert.Equal(5, state.War.Stats.MaxFullControlTicks);
        Assert.Equal(1, state.War.Stats.SectorResettles);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.SectorResettled && e.FactionA == 0 && e.FactionB == 1);
        Assert.Contains(state.War.News, n => n.Kind == WarNewsKind.SectorResettled && n.FactionA == 0 && n.FactionB == 1);
        for (int i = 0; i < 5; i++)
        {
            StrategySim.Tick(state, Context());
        }
        Assert.Equal(1, state.War.Stats.SectorResettles);
        Assert.Equal(5, state.War.Stats.MaxFullControlTicks);

        // A control drop before N resets the streak; MaxFullControlTicks remembers the peak.
        StrategyState dropState = NewState();
        dropState.Tuning.FullControlResettleTicks = 5;
        SectorState dropSector = AddSector(dropState, new WorldVector2(0f, 0f), 0, 100f, 0f);
        StrategySim.Tick(dropState, Context());
        StrategySim.Tick(dropState, Context());
        Assert.Equal(2, dropSector.FullControlTicks);
        dropSector.ControlB = 10f;
        StrategySim.Tick(dropState, Context());
        Assert.Equal(0, dropSector.FullControlTicks);
        Assert.Equal(2, dropState.War.Stats.MaxFullControlTicks);
        Assert.Equal(0, dropState.War.Stats.SectorResettles);

        // At the maximal valid threshold (75) resettlement keeps the owner consistent with control (75/25, owner 0).
        StrategyState edge = NewState();
        edge.Tuning.FullControlResettleTicks = 3;
        edge.Tuning.OwnerControlThreshold = 75f;
        SectorState edgeSector = AddSector(edge, new WorldVector2(0f, 0f), 0, 100f, 0f);
        for (int i = 0; i < 3; i++)
        {
            StrategySim.Tick(edge, Context());
        }
        Assert.Equal(75f, edgeSector.ControlA, 3);
        Assert.Equal(25f, edgeSector.ControlB, 3);
        Assert.Equal(0, edgeSector.OwnerFactionId);
        Assert.Equal(TerritoryState.ComputeOwner(edgeSector, 75f), edgeSector.OwnerFactionId);
        Assert.Equal(1, edge.War.Stats.SectorResettles);

        // After the rival coalition capitulated the owner drops to 75/0: the loser gets no free sectors back.
        StrategyState sandbox = NewState();
        sandbox.Tuning.FullControlResettleTicks = 3;
        sandbox.War.WinnerFactionId = 0;
        sandbox.War.CoalitionBCapitulated = true;
        SectorState sandboxSector = AddSector(sandbox, new WorldVector2(0f, 0f), 0, 100f, 0f);
        for (int i = 0; i < 3; i++)
        {
            StrategySim.Tick(sandbox, Context());
        }
        Assert.Equal(75f, sandboxSector.ControlA, 3);
        Assert.Equal(0f, sandboxSector.ControlB, 3);
        Assert.Equal(0, sandboxSector.OwnerFactionId);
        Assert.Equal(1, sandbox.War.Stats.SectorResettles);
    }

    [Fact]
    public void Territory_SimultaneousSiege_ResolvedByFleetIdOrder()
    {
        var targetPos = new WorldVector2(100_000f, 0f);
        // Lower Id coalition fleet captures before the pirate fleet acts.
        StrategyState capture = NewState();
        WorldModel world = MinimalWorld();
        AddSector(capture, targetPos, 0, 100f, 0f);
        AddStation(capture, 11, 1, new WorldVector2(300_000f, 0f));
        AddStation(capture, 20, 2, new WorldVector2(50_000f, 0f));
        StationRecord captured = AddStation(capture, 10, 0, targetPos, health: 0.1f);
        AddFleet(capture, 1, 1, FleetKind.Large, targetPos, 11, ships: 5);
        AddFleet(capture, 2, 2, FleetKind.Pirate, targetPos, 20, ships: 5);
        StrategySim.Tick(capture, Context());
        Assert.Equal(1, captured.FactionId);
        Assert.Equal(0, captured.DestroyedAtTick);
        Assert.Contains(capture.Events, e => e.Kind == StrategyEventKind.StationCaptured);
        Assert.DoesNotContain(capture.Events, e => e.Kind == StrategyEventKind.StationDestroyed);

        // Lower Id pirate fleet destroys the station before the coalition fleet can capture it.
        StrategyState destroy = NewState();
        AddSector(destroy, targetPos, 0, 100f, 0f);
        AddStation(destroy, 11, 1, new WorldVector2(300_000f, 0f));
        AddStation(destroy, 20, 2, new WorldVector2(50_000f, 0f));
        StationRecord destroyed = AddStation(destroy, 10, 0, targetPos, health: 0.01f);
        AddFleet(destroy, 1, 2, FleetKind.Pirate, targetPos, 20, ships: 5);
        AddFleet(destroy, 2, 1, FleetKind.Large, targetPos, 11, ships: 5);
        StrategySim.Tick(destroy, Context());
        Assert.Equal(0f, destroyed.Health, 3);
        Assert.Equal(1, destroyed.DestroyedAtTick);
        Assert.Equal(0, destroyed.FactionId);
        Assert.Contains(destroy.Events, e => e.Kind == StrategyEventKind.StationDestroyed);
        Assert.DoesNotContain(destroy.Events, e => e.Kind == StrategyEventKind.StationCaptured);
    }

    [Fact]
    public void Territory_SimultaneousSiege_IndependentOfFleetListOrder()
    {
        var targetPos = new WorldVector2(100_000f, 0f);
        StrategyState Run(bool reverseFleets)
        {
            StrategyState state = NewState();
            AddSector(state, targetPos, 0, 100f, 0f);
            AddStation(state, 11, 1, new WorldVector2(300_000f, 0f));
            AddStation(state, 20, 2, new WorldVector2(50_000f, 0f));
            AddStation(state, 10, 0, targetPos, health: 0.1f);
            AddFleet(state, 1, 1, FleetKind.Large, targetPos, 11, ships: 5);
            AddFleet(state, 2, 2, FleetKind.Pirate, targetPos, 20, ships: 5);
            if (reverseFleets)
            {
                state.Fleets.Reverse();
            }
            StrategySim.Tick(state, Context());
            return state;
        }

        StrategyState normal = Run(false);
        StrategyState reversed = Run(true);
        Assert.Equal(normal.Fleets.Count, reversed.Fleets.Count);
        StationRecord a = normal.Stations.First(s => s.Id == 10);
        StationRecord b = reversed.Stations.First(s => s.Id == 10);
        Assert.Equal(1, a.FactionId);
        Assert.Equal(a.FactionId, b.FactionId);
        Assert.Equal(a.Health, b.Health, 3);
        Assert.Equal(normal.Events.Select(e => e.Kind).ToArray(), reversed.Events.Select(e => e.Kind).ToArray());
        Assert.Equal(normal.War.News.Select(n => n.Kind).ToArray(), reversed.War.News.Select(n => n.Kind).ToArray());
        Assert.Equal(normal.War.Stats.StationsCaptured, reversed.War.Stats.StationsCaptured);
        Assert.Equal(normal.War.Stats.StationsDestroyed, reversed.War.Stats.StationsDestroyed);
    }

    [Fact]
    public void Territory_PlayerAction_NonCoalition_DoesNotMoveCoalitionControl()
    {
        StrategyState state = NewState();
        WorldModel world = MinimalWorld();
        SectorState sector = AddSector(state, new WorldVector2(0f, 0f), 0, 60f, 40f);
        float a = sector.ControlA;
        float b = sector.ControlB;

        // Helping pirates changes reputation (all factions except pirates get -5) but never coalition control.
        StrategySim.RecordPlayerAction(state, world, PlayerActionKind.BattleAid, 2, new WorldVector2(0f, 0f), 5);
        Assert.Equal(a, sector.ControlA);
        Assert.Equal(b, sector.ControlB);
        Assert.Equal(0, sector.OwnerFactionId);
        Assert.Equal(5f, FactionModel.GetReputation(state.Factions, 2));
        Assert.Equal(-5f, FactionModel.GetReputation(state.Factions, 0));
        Assert.Equal(-5f, FactionModel.GetReputation(state.Factions, 1));

        // Capturing a pirate station in a full 60/40 sector cannot push the pair over 100 (room = 0).
        var station = new StationRecord { Id = 50, FactionId = 2, Position = new WorldVector2(0f, 0f), RadiusMeters = 800f, Health = 0.5f, Defense = 1f };
        TerritoryState.OnStationCaptured(state, world, station, 2, 0, 6);
        Assert.True(sector.ControlA + sector.ControlB <= 100.01f);
        Assert.Equal(100f, sector.ControlA + sector.ControlB, 2);
        Assert.Equal(0, sector.OwnerFactionId);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.SectorCaptured);
    }

    [Fact]
    public void Territory_StationDestroyed_WithSingleLivingStation_ConvoyDoesNotCollapseEndpoints()
    {
        StrategyState state = NewState();
        StationRecord lost = AddStation(state, 1, 0, new WorldVector2(0f, 0f), health: 0.001f);
        StationRecord living = AddStation(state, 2, 0, new WorldVector2(100_000f, 0f));
        FleetRecord raider = AddFleet(state, 1, 2, FleetKind.Large, new WorldVector2(0f, 0f), 0);
        raider.State = FleetState.Attack;
        raider.TargetStationId = lost.Id;
        var convoy = new ConvoyRecord
        {
            Id = 1,
            FactionId = 0,
            Kind = ConvoyKind.Trade,
            Position = new WorldVector2(0f, 0f),
            FromStationId = living.Id,
            ToStationId = lost.Id,
            State = ConvoyState.Loading
        };
        convoy.Ships.Add(new ShipRecord
        {
            Id = 500001,
            BlueprintId = "Falconet",
            Role = ShipRole.Combat,
            FactionId = 0,
            Class = ShipClass.Small,
            Position = convoy.Position,
            HealthFraction = 1f,
            Supplies = 100f,
            Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
        });
        state.Convoys.Add(convoy);

        StrategySim.Tick(state, Context());

        Assert.True(lost.DestroyedAtTick > 0);
        Assert.Equal(living.Id, convoy.FromStationId);
        // The only living station is already the From endpoint: To must not collapse onto it
        // (From == To would make the convoy spin cargo forever instead of pausing on the lost station).
        Assert.NotEqual(convoy.FromStationId, convoy.ToStationId);
        Assert.Equal(lost.Id, convoy.ToStationId);
    }

    [Fact]
    public void Territory_StationDestroyed_FromLost_DoesNotCollapseOntoTo()
    {
        StrategyState state = NewState();
        StationRecord lost = AddStation(state, 1, 0, new WorldVector2(0f, 0f), health: 0.001f);
        StationRecord living = AddStation(state, 2, 0, new WorldVector2(100_000f, 0f));
        FleetRecord raider = AddFleet(state, 1, 2, FleetKind.Large, new WorldVector2(0f, 0f), 0);
        raider.State = FleetState.Attack;
        raider.TargetStationId = lost.Id;
        var convoy = new ConvoyRecord
        {
            Id = 1,
            FactionId = 0,
            Kind = ConvoyKind.Trade,
            Position = new WorldVector2(0f, 0f),
            FromStationId = lost.Id,
            ToStationId = living.Id,
            State = ConvoyState.Loading
        };
        convoy.Ships.Add(new ShipRecord
        {
            Id = 500002,
            BlueprintId = "Falconet",
            Role = ShipRole.Combat,
            FactionId = 0,
            Class = ShipClass.Small,
            Position = convoy.Position,
            HealthFraction = 1f,
            Supplies = 100f,
            Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal)
        });
        state.Convoys.Add(convoy);

        StrategySim.Tick(state, Context());

        Assert.True(lost.DestroyedAtTick > 0);
        Assert.Equal(living.Id, convoy.ToStationId);
        // Symmetric case: the only living station is already To, so From must not move onto it.
        Assert.NotEqual(convoy.FromStationId, convoy.ToStationId);
        Assert.Equal(lost.Id, convoy.FromStationId);
    }
}
