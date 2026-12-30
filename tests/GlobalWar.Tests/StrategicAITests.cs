using System;
using System.Collections.Generic;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Territory;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class StrategicAITests
{
    // Balance contract (stage 7 may update deliberately): exact expected numbers below depend on current tuning.
    private const ulong Seed = 20261227UL;
    private const float Radius = 425_000f;

    private static WorldModel MinimalWorld()
    {
        return new WorldModel { Seed = Seed, RadiusMeters = Radius, PlayerFactionId = FactionModel.CoalitionA, HomeSpawn = new WorldVector2(0f, 0f) };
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

    private static StationRecord AddStation(StrategyState state, int id, int faction, WorldVector2 pos)
    {
        var station = new StationRecord
        {
            Id = id,
            FactionId = faction,
            Position = pos,
            RadiusMeters = 800f,
            Health = 1f,
            Defense = 1f,
            DestroyedAtTick = 0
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

    private static StrategyTickContext Context(List<PlayerAssetInfo>? assets = null)
    {
        return new StrategyTickContext { World = MinimalWorld(), PlayerAssets = assets ?? new List<PlayerAssetInfo>() };
    }

    [Fact]
    public void AI_Capitulation_ClearsExistingWinnerHunter()
    {
        StrategyState state = NewState();
        state.War!.CoalitionACapitulated = true;
        state.War.WinnerFactionId = FactionModel.CoalitionB;
        state.War.CapitulatedTick = 10;
        AddStation(state, 2, FactionModel.CoalitionB, new WorldVector2(0f, 0f));
        FleetRecord hunter = AddFleet(state, 5, FactionModel.CoalitionB, FleetKind.Large, new WorldVector2(50_000f, 0f), 2);
        hunter.HuntPlayer = true;
        hunter.State = FleetState.Attack;
        hunter.TargetPosition = new WorldVector2(300_000f, 200_000f);
        state.Tick = 300; // next tick 301 -> AI decision tick

        StrategySim.Tick(state, Context());

        Assert.False(hunter.HuntPlayer);
        Assert.Equal(FleetState.Patrol, hunter.State);
        Assert.Null(hunter.TargetPosition);
    }

    [Fact]
    public void AI_ReputationRestored_ClearsHuntPlayer()
    {
        StrategyState state = NewState();
        // Player faction is CoalitionA (MinimalWorld), no capitulation: hostility only via reputation.
        // A non-hostile reputation must clear an existing O-10 hunter of that coalition.
        FleetRecord hunter = AddFleet(state, 1, FactionModel.CoalitionA, FleetKind.Large, new WorldVector2(50_000f, 0f), 0);
        hunter.HuntPlayer = true;
        hunter.State = FleetState.Attack;
        hunter.TargetPosition = new WorldVector2(10_000f, 0f);
        state.Tick = 300;
        state.Factions!.Reputation[FactionModel.CoalitionA] = 0;

        StrategySim.Tick(state, Context());

        Assert.False(hunter.HuntPlayer);
        Assert.Null(hunter.TargetPosition);
    }

    [Fact]
    public void AI_StationUnderThreat_IgnoresRetreatingFleet()
    {
        StrategyState state = NewState();
        AddStation(state, 1, FactionModel.CoalitionA, new WorldVector2(0f, 0f));
        AddStation(state, 2, FactionModel.CoalitionB, new WorldVector2(200_000f, 0f));
        FleetRecord defender = AddFleet(state, 1, FactionModel.CoalitionA, FleetKind.Large, new WorldVector2(60_000f, 0f), 1);
        FleetRecord attacker = AddFleet(state, 2, FactionModel.CoalitionB, FleetKind.Medium, new WorldVector2(5_000f, 0f), 2, ships: 2, cls: ShipClass.Medium);
        attacker.State = FleetState.Retreat;

        StrategySim.Tick(state, Context());

        Assert.NotEqual(FleetState.EnRoute, defender.State);
        Assert.NotEqual(attacker.Position, defender.TargetPosition ?? defender.Position);
    }

    [Fact]
    public void AI_AssignsAttackOrders_AndFleetsMoveToEnemyStation()
    {
        StrategyState state = NewState();
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(100_000f, 0f));
        FleetRecord fleet = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(10_000f, 0f), 1);

        StrategySim.Tick(state, Context());

        Assert.Equal(1, state.Tick);
        Assert.Equal(FleetState.Attack, fleet.State);
        Assert.Equal(2, fleet.TargetStationId);
        Assert.False(fleet.HuntPlayer);
        Assert.Equal(1, fleet.LastOrderTick);
        Assert.Equal(10_000f + StrategyConstants.LargeSpeed, fleet.Position.X, 2);
    }

    [Fact]
    public void AI_DefendsStation_WhenEnemyFleetNear()
    {
        StrategyState state = NewState();
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(200_000f, 0f));
        FleetRecord defender = AddFleet(state, 1, 0, FleetKind.Medium, new WorldVector2(30_000f, 0f), 1);
        FleetRecord enemy = AddFleet(state, 2, 1, FleetKind.Medium, new WorldVector2(5_000f, 0f), 2, ships: 2, cls: ShipClass.Medium);
        WorldVector2 enemyStart = enemy.Position;

        StrategySim.Tick(state, Context());

        Assert.Equal(FleetState.EnRoute, defender.State);
        Assert.True(defender.TargetPosition.HasValue);
        // I1-minor: defense intercepts the approaching attacker instead of parking on the station.
        Assert.Equal(enemyStart.X, defender.TargetPosition!.Value.X, 2);
        Assert.Equal(enemyStart.Y, defender.TargetPosition.Value.Y, 2);
        Assert.Equal(0, defender.TargetStationId);
        Assert.False(defender.HuntPlayer);
        Assert.Equal(FleetState.Attack, enemy.State);
        Assert.Equal(1, enemy.TargetStationId);
    }

    [Fact]
    public void AI_PlayerThreat_ThresholdCooldownAndHuntOrder()
    {
        StrategyState state = NewState();
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(100_000f, 0f));
        // Pinned fleet A (Medium, odd id) is a materialized record: the AI does not pick it as a station
        // attacker, so it keeps its order and does not threaten coalition B's station (7.5: pinned fleets
        // do get orders, only fleets in a pending real battle are skipped).
        FleetRecord fleetA = AddFleet(state, 1, 0, FleetKind.Medium, new WorldVector2(5_000f, 0f), 1, pinned: true);
        FleetRecord fleetB = AddFleet(state, 2, 1, FleetKind.Large, new WorldVector2(60_000f, 0f), 2);
        var playerPos = new WorldVector2(300_000f, 200_000f);

        // Below threshold (power 5 < 10): no threat dispatch even though coalition B is hostile to the player.
        var below = new List<PlayerAssetInfo> { new PlayerAssetInfo { Position = playerPos, Power = 5f } };
        StrategySim.Tick(state, Context(below));
        Assert.False(fleetB.HuntPlayer);
        Assert.Equal(0, state.War.Stats.PlayerThreatDispatches);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.PlayerThreat);

        // Advance to the next AI decision tick (301) with power >= 10.
        var ctx = Context(new List<PlayerAssetInfo> { new PlayerAssetInfo { Position = playerPos, Power = 6f }, new PlayerAssetInfo { Position = playerPos, Power = 6f } });
        while (state.Tick < 300)
        {
            StrategySim.Tick(state, ctx);
        }
        StrategySim.Tick(state, ctx); // tick 301: decision
        Assert.Equal(301, state.Tick);
        Assert.True(fleetB.HuntPlayer);
        Assert.Equal(FleetState.Attack, fleetB.State);
        Assert.Equal(0, fleetB.TargetStationId);
        Assert.True(fleetB.TargetPosition.HasValue);
        Assert.Equal(playerPos.X, fleetB.TargetPosition!.Value.X, 2);
        Assert.Equal(1, state.War.Stats.PlayerThreatDispatches);
        Assert.Equal(301, state.War.LastPlayerThreatTick);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.PlayerThreat && e.FactionA == 1);
        Assert.Contains(state.War.News, n => n.Kind == WarNewsKind.PlayerThreat && n.FactionA == 1);
        Assert.False(fleetA.HuntPlayer);

        // Cooldown: decision at tick 601 is still inside 1800 ticks since 301 -> no new dispatch.
        while (state.Tick < 601)
        {
            StrategySim.Tick(state, ctx);
        }
        Assert.Equal(1, state.War.Stats.PlayerThreatDispatches);

        // Next allowed dispatch after cooldown: decision tick 2101 (301 + 1800).
        while (state.Tick < 2101)
        {
            StrategySim.Tick(state, ctx);
        }
        Assert.Equal(2, state.War.Stats.PlayerThreatDispatches);
        Assert.Equal(2101, state.War.LastPlayerThreatTick);
    }

    [Fact]
    public void AI_SkipsCapitulatedCoalition()
    {
        StrategyState state = NewState();
        state.War.CoalitionACapitulated = true;
        state.War.WinnerFactionId = 1;
        state.War.CapitulatedTick = 10;
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(100_000f, 0f));
        FleetRecord fleetA = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(10_000f, 0f), 1);
        FleetRecord fleetB = AddFleet(state, 2, 1, FleetKind.Large, new WorldVector2(90_000f, 0f), 2);

        for (int i = 0; i < 5; i++)
        {
            StrategySim.Tick(state, Context());
        }

        Assert.Equal(FleetState.Patrol, fleetA.State);
        Assert.Equal(0, fleetA.TargetStationId);
        Assert.False(WarSystem.IsHostile(state, 0, 1));
        Assert.True(WarSystem.IsHostile(state, 0, 2));
        Assert.Equal(1, state.War.WinnerFactionId);
        Assert.Equal(0, state.War.Stats.Capitulations); // no second capitulation after the war is over
        Assert.Equal(FleetState.Patrol, fleetB.State);
        Assert.Equal(0, fleetB.TargetStationId);
    }

    [Fact]
    public void AI_PinnedFleetSiegingStation_IsAThreat()
    {
        StrategyState state = NewState();
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(200_000f, 0f));
        // H2-M6: a pinned (materialized) fleet sieging the station still threatens it; the free
        // defender is sent to intercept the attacker's position.
        FleetRecord own = AddFleet(state, 1, 0, FleetKind.Medium, new WorldVector2(30_000f, 0f), 1);
        FleetRecord pinnedEnemy = AddFleet(state, 2, 1, FleetKind.Medium, new WorldVector2(10_000f, 0f), 2, pinned: true);
        pinnedEnemy.State = FleetState.Attack;
        pinnedEnemy.TargetStationId = 1;
        pinnedEnemy.TargetPosition = new WorldVector2(0f, 0f);

        StrategySim.Tick(state, Context());

        Assert.Equal(FleetState.EnRoute, own.State);
        Assert.True(own.TargetPosition.HasValue);
        Assert.Equal(pinnedEnemy.Position.X, own.TargetPosition!.Value.X, 2);
    }

    [Fact]
    public void AI_PlayerThreat_OwnCoalitionWithHostileReputation_HuntsPlayer()
    {
        StrategyState state = NewState();
        state.Factions.Reputation[0] = FactionModel.HostileThreshold; // -50: player is hostile to his own coalition
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(100_000f, 0f));
        FleetRecord fleetA = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(5_000f, 0f), 1);
        FleetRecord fleetB = AddFleet(state, 2, 1, FleetKind.Large, new WorldVector2(100_000f, 0f), 2);
        var playerPos = new WorldVector2(300_000f, 200_000f);
        var assets = new List<PlayerAssetInfo> { new PlayerAssetInfo { Position = playerPos, Power = 12f } };

        StrategySim.Tick(state, Context(assets));

        Assert.True(fleetA.HuntPlayer);
        Assert.Equal(FleetState.Attack, fleetA.State);
        Assert.Equal(0, fleetA.TargetStationId);
        Assert.Equal(playerPos.X, fleetA.TargetPosition!.Value.X, 2);
        // Both coalitions consider the player hostile at reputation -50; only one dispatch per tick is
        // recorded per coalition, both are counted.
        Assert.Equal(2, state.War.Stats.PlayerThreatDispatches);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.PlayerThreat && e.FactionA == 0);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.PlayerThreat && e.FactionA == 1);
        Assert.True(fleetB.HuntPlayer);
    }

    [Fact]
    public void AI_HuntPlayer_ClearsOnArrival()
    {
        StrategyState state = NewState();
        state.Tick = 299;
        AddStation(state, 1, 1, new WorldVector2(0f, 0f));
        FleetRecord hunter = AddFleet(state, 1, 1, FleetKind.Small, new WorldVector2(0f, 0f), 1);
        hunter.State = FleetState.Attack;
        hunter.HuntPlayer = true;
        hunter.TargetPosition = new WorldVector2(100f, 0f);

        StrategySim.Tick(state, Context());

        Assert.False(hunter.HuntPlayer);
        Assert.Equal(FleetState.Patrol, hunter.State);
        Assert.Null(hunter.TargetPosition);
        Assert.Equal(0, hunter.LastOrderTick);
    }

    [Fact]
    public void AI_Defense_DoesNotPullFleetOffActiveSiege()
    {
        StrategyState state = NewState();
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(100_000f, 0f));
        FleetRecord sieging = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(10_000f, 0f), 1);
        sieging.State = FleetState.Attack;
        sieging.TargetStationId = 2;
        sieging.TargetPosition = new WorldVector2(100_000f, 0f);
        FleetRecord free = AddFleet(state, 3, 0, FleetKind.Small, new WorldVector2(50_000f, 0f), 1);
        FleetRecord raider = AddFleet(state, 2, 1, FleetKind.Small, new WorldVector2(5_000f, 0f), 2);
        raider.State = FleetState.Attack;
        raider.TargetStationId = 1;
        WorldVector2 raiderStart = raider.Position;

        StrategySim.Tick(state, Context());

        Assert.Equal(FleetState.Attack, sieging.State);
        Assert.Equal(2, sieging.TargetStationId);
        Assert.Equal(FleetState.EnRoute, free.State);
        Assert.Equal(raiderStart.X, free.TargetPosition!.Value.X, 2);
    }

    [Fact]
    public void AI_PlayerThreat_PrefersFreeFleetOverSiegingOne()
    {
        StrategyState state = NewState();
        state.Factions.Reputation[0] = FactionModel.HostileThreshold;
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(100_000f, 0f));
        FleetRecord sieging = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(95_000f, 0f), 1);
        sieging.State = FleetState.Attack;
        sieging.TargetStationId = 2;
        sieging.TargetPosition = new WorldVector2(100_000f, 0f);
        FleetRecord free = AddFleet(state, 3, 0, FleetKind.Medium, new WorldVector2(300_000f, 0f), 1);
        var assets = new List<PlayerAssetInfo> { new PlayerAssetInfo { Position = new WorldVector2(99_000f, 0f), Power = 12f } };

        StrategySim.Tick(state, Context(assets));

        Assert.True(free.HuntPlayer);
        Assert.False(sieging.HuntPlayer);
        Assert.Equal(FleetState.Attack, sieging.State);
        Assert.Equal(2, sieging.TargetStationId);
    }

    [Fact]
    public void AI_AfterCapitulation_WinnerTargetsPirateStations()
    {
        StrategyState state = NewState();
        state.War.CoalitionACapitulated = true;
        state.War.WinnerFactionId = 1;
        state.War.CapitulatedTick = 10;
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(100_000f, 0f));
        AddStation(state, 3, FactionModel.Pirates, new WorldVector2(200_000f, 0f));
        FleetRecord fleetB = AddFleet(state, 2, 1, FleetKind.Large, new WorldVector2(90_000f, 0f), 2);

        for (int i = 0; i < 5; i++)
        {
            StrategySim.Tick(state, Context());
        }

        Assert.Equal(FleetState.Attack, fleetB.State);
        Assert.Equal(3, fleetB.TargetStationId);
        Assert.NotNull(fleetB.TargetPosition);
        Assert.Equal(200_000f, fleetB.TargetPosition!.Value.X, 2);
    }

    [Fact]
    public void AI_AfterCapitulation_WinnerDoesNotHuntPlayer()
    {
        StrategyState state = NewState();
        state.War.CoalitionACapitulated = true;
        state.War.WinnerFactionId = 1;
        state.War.CapitulatedTick = 10;
        AddStation(state, 1, 1, new WorldVector2(0f, 0f));
        FleetRecord fleetB = AddFleet(state, 2, 1, FleetKind.Large, new WorldVector2(50_000f, 0f), 1);
        var assets = new List<PlayerAssetInfo> { new PlayerAssetInfo { Position = new WorldVector2(300_000f, 200_000f), Power = 12f } };

        StrategySim.Tick(state, Context(assets));

        Assert.False(fleetB.HuntPlayer);
        Assert.Equal(0, state.War.Stats.PlayerThreatDispatches);
    }

    [Fact]
    public void AI_AfterCapitulation_ConvertedLoserStations_BecomePirateTargets_LoserIdle()
    {
        StrategyState state = NewState();
        state.Tuning.CapitulationControlShare = 0.40f;
        state.Tuning.CapitulationHoldTicks = 2;
        state.Tuning.MinCapitulationTick = 10;
        state.Sectors.Add(new SectorState { Q = 0, R = 0, OwnerFactionId = 1, ControlA = 0f, ControlB = 100f });
        AddStation(state, 1, FactionModel.CoalitionA, new WorldVector2(0f, 0f));
        AddStation(state, 2, FactionModel.CoalitionB, new WorldVector2(100_000f, 0f));
        AddStation(state, 3, FactionModel.Pirates, new WorldVector2(200_000f, 0f));
        FleetRecord fleetA = AddFleet(state, 1, FactionModel.CoalitionA, FleetKind.Large, new WorldVector2(20_000f, 0f), 1);
        FleetRecord fleetB = AddFleet(state, 2, FactionModel.CoalitionB, FleetKind.Large, new WorldVector2(10_000f, 0f), 2);
        state.Tick = 1;
        state.War!.ControlBelowTicksA = 2;

        WarSystem.Tick(state, MinimalWorld(), 20);

        Assert.True(state.War.CoalitionACapitulated);
        Assert.Equal(FactionModel.Pirates, state.Stations.Find(s => s.Id == 1)!.FactionId);
        Assert.Equal(FactionModel.Pirates, fleetA.FactionId);
        Assert.All(fleetA.Ships, s => Assert.Equal(FactionModel.Pirates, s.FactionId));

        state.Tick = 300; // next StrategySim.Tick uses tick 301 -> AI decision tick
        StrategySim.Tick(state, Context());

        Assert.Equal(FleetState.Attack, fleetB.State);
        Assert.Equal(1, fleetB.TargetStationId);
        Assert.NotEqual(FleetState.Attack, fleetA.State);
        Assert.Equal(0, fleetA.TargetStationId);
        Assert.False(fleetA.HuntPlayer);
    }
}
