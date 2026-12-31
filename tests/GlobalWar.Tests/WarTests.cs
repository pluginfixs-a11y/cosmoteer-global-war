using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class WarTests
{
    // Balance contract (stage 7 may update deliberately): exact expected numbers below depend on current tuning.
    private const ulong Seed = 20261227UL;
    private const float Radius = 425_000f;

    private static WorldModel MinimalWorld()
    {
        return new WorldModel { Seed = Seed, RadiusMeters = Radius, PlayerFactionId = 0, HomeSpawn = new WorldVector2(0f, 0f) };
    }

    private static StrategyState NewState(int ownedA, int ownedB)
    {
        var state = new StrategyState
        {
            Version = 1,
            Seed = Seed,
            Factions = FactionState.CreateInitial(),
            Tuning = new StrategyTuning(),
            War = new WarState()
        };
        int q = 0;
        for (int i = 0; i < ownedA; i++)
        {
            state.Sectors.Add(new SectorState { Q = q++, R = 0, OwnerFactionId = 0, ControlA = 100f, ControlB = 0f });
        }
        for (int i = 0; i < ownedB; i++)
        {
            state.Sectors.Add(new SectorState { Q = q++, R = 0, OwnerFactionId = 1, ControlA = 0f, ControlB = 100f });
        }
        return state;
    }

    private static StationRecord AddStation(StrategyState state, int id, int faction, WorldVector2 pos)
    {
        var station = new StationRecord { Id = id, FactionId = faction, Position = pos, RadiusMeters = 800f, Health = 1f, Defense = 1f };
        state.Stations.Add(station);
        state.Stations.Sort((a, b) => a.Id.CompareTo(b.Id));
        return station;
    }

    private static FleetRecord AddFleet(StrategyState state, int id, int faction, FleetKind kind, WorldVector2 pos, int homeStationId, bool pinned = false)
    {
        var fleet = new FleetRecord { Id = id, FactionId = faction, Kind = kind, Position = pos, PatrolCenter = pos, HomeStationId = homeStationId, State = FleetState.Patrol };
        fleet.Ships.Add(new ShipRecord
        {
            Id = 100000 + id,
            BlueprintId = "Falconet",
            Role = ShipRole.Combat,
            FactionId = faction,
            Class = ShipClass.Large,
            Position = pos,
            HealthFraction = 1f,
            Supplies = 100f,
            Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal),
            IsPinned = pinned
        });
        state.Fleets.Add(fleet);
        state.Fleets.Sort((a, b) => a.Id.CompareTo(b.Id));
        return fleet;
    }

    private static StrategyTickContext Context()
    {
        return new StrategyTickContext { World = MinimalWorld() };
    }

    [Fact]
    public void War_Capitulation_BelowThresholdForHold_NotBefore()
    {
        // 3 A sectors + 1 A station = 4 points; 7 B sectors + 1 B station = 8 points -> share A = 4/12 = 0.333.
        StrategyState state = NewState(3, 7);
        state.Tuning.CapitulationHoldTicks = 5;
        state.Tuning.MinCapitulationTick = 10;
        StationRecord stationA = AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        StationRecord stationB = AddStation(state, 2, 1, new WorldVector2(200_000f, 0f));
        FleetRecord fleetA = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(0f, 0f), 1);
        FleetRecord fleetB = AddFleet(state, 2, 1, FleetKind.Large, new WorldVector2(200_000f, 0f), 2);
        Assert.Equal(4f / 12f, WarSystem.ControlShare(state, 0), 4);

        for (int i = 0; i < 9; i++)
        {
            StrategySim.Tick(state, Context());
        }
        Assert.Equal(9, state.Tick);
        Assert.Equal(-1, state.War.WinnerFactionId);
        Assert.False(state.War.CoalitionACapitulated);
        Assert.Equal(9, state.War.ControlBelowTicksA);
        Assert.Equal(0, state.War.Stats.Capitulations);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.Capitulation);

        StrategySim.Tick(state, Context());
        Assert.Equal(10, state.Tick);
        Assert.True(state.War.CoalitionACapitulated);
        Assert.False(state.War.CoalitionBCapitulated);
        Assert.Equal(1, state.War.WinnerFactionId);
        Assert.Equal(10, state.War.CapitulatedTick);
        Assert.Equal(1, state.War.Stats.Capitulations);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.Capitulation && e.FactionA == 0 && e.FactionB == 1);
        Assert.Contains(state.War.News, n => n.Kind == WarNewsKind.Capitulation && n.FactionA == 0 && n.FactionB == 1);

        // O-8: remnants of the loser become pirates; the winner stays; the war is over and never restarts.
        Assert.Equal(FactionModel.Pirates, stationA.FactionId);
        Assert.Equal(FactionModel.CoalitionB, stationB.FactionId);
        Assert.Equal(FactionModel.Pirates, fleetA.FactionId);
        Assert.Equal(FactionModel.Pirates, fleetA.Ships[0].FactionId);
        Assert.Equal(FactionModel.CoalitionB, fleetB.FactionId);
        Assert.False(WarSystem.IsHostile(state, 0, 1));
        Assert.True(WarSystem.IsHostile(state, 0, 2));
        Assert.True(WarSystem.IsHostile(state, 1, 2)); // the winner still fights the pirate remnants

        for (int i = 0; i < 20; i++)
        {
            StrategySim.Tick(state, Context());
        }
        Assert.Equal(1, state.War.WinnerFactionId);
        Assert.Equal(10, state.War.CapitulatedTick);
        Assert.Equal(1, state.War.Stats.Capitulations);
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.Capitulation));
    }

    [Fact]
    public void War_Capitulation_KeepsPinnedPlayerRecords()
    {
        StrategyState state = NewState(2, 8);
        state.Tuning.CapitulationHoldTicks = 1;
        state.Tuning.MinCapitulationTick = 0;
        StationRecord stationA = AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(200_000f, 0f));
        FleetRecord pinned = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(1_000f, 0f), 1, pinned: true);
        pinned.State = FleetState.Attack;
        pinned.HuntPlayer = true;
        pinned.TargetStationId = 2;
        pinned.TargetPosition = new WorldVector2(150_000f, 0f);
        FleetRecord unpinned = AddFleet(state, 2, 0, FleetKind.Medium, new WorldVector2(2_000f, 0f), 1);

        StrategySim.Tick(state, Context());

        Assert.True(state.War.CoalitionACapitulated);
        // 018 (F41): station 1 is the home of the pinned fleet, it stays CoalitionA for resupply (O-8).
        Assert.Equal(FactionModel.CoalitionA, stationA.FactionId);
        Assert.Equal(FactionModel.CoalitionA, pinned.FactionId);
        Assert.Equal(FactionModel.CoalitionA, pinned.Ships[0].FactionId);
        // War orders are dropped even for pinned loser fleets (no post-capitulation hunting/siege).
        Assert.False(pinned.HuntPlayer);
        Assert.Equal(FleetState.Patrol, pinned.State);
        Assert.Equal(0, pinned.TargetStationId);
        Assert.Null(pinned.TargetPosition);
        Assert.Equal(FactionModel.Pirates, unpinned.FactionId);
        Assert.Equal(FactionModel.Pirates, unpinned.Ships[0].FactionId);
    }

    [Fact]
    public void War_Capitulation_PinnedFleet_HomeStationKept_OtherStationsConverted()
    {
        StrategyState state = NewState(2, 8);
        state.Tuning.CapitulationHoldTicks = 1;
        state.Tuning.MinCapitulationTick = 0;
        StationRecord home = AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(200_000f, 0f));
        StationRecord otherA = AddStation(state, 3, 0, new WorldVector2(50_000f, 0f));
        FleetRecord pinned = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(1_000f, 0f), 1, pinned: true);
        pinned.Ships[0].Supplies = 40f;

        StrategySim.Tick(state, Context());

        Assert.True(state.War.CoalitionACapitulated);
        Assert.Equal(FactionModel.CoalitionA, home.FactionId);
        Assert.Equal(FactionModel.Pirates, otherA.FactionId);
        Assert.Equal(FactionModel.CoalitionA, pinned.FactionId);
        // The pinned fleet still docks at its kept home station instead of draining supplies.
        Assert.True(pinned.Ships[0].Supplies > 40f, "supplies=" + pinned.Ships[0].Supplies);
    }

    [Fact]
    public void War_Capitulation_ClearsWinnerHunter()
    {
        StrategyState state = NewState(2, 8);
        state.Tuning.CapitulationHoldTicks = 1;
        state.Tuning.MinCapitulationTick = 0;
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(200_000f, 0f));
        FleetRecord winnerHunter = AddFleet(state, 2, 1, FleetKind.Large, new WorldVector2(220_000f, 0f), 2);
        winnerHunter.HuntPlayer = true;
        winnerHunter.State = FleetState.Attack;
        winnerHunter.TargetPosition = new WorldVector2(300_000f, 0f);

        WarSystem.Tick(state, MinimalWorld(), 10);

        Assert.True(state.War.CoalitionACapitulated);
        Assert.Equal(1, state.War.WinnerFactionId);
        Assert.False(winnerHunter.HuntPlayer);
        Assert.Equal(FleetState.Patrol, winnerHunter.State);
        Assert.Null(winnerHunter.TargetPosition);
        Assert.Equal(0, winnerHunter.TargetStationId);
        Assert.Equal(0, winnerHunter.LastOrderTick);
    }

    [Fact]
    public void War_Capitulation_HoldResetsWhenControlRecovers()
    {
        StrategyState state = NewState(3, 7);
        state.Tuning.CapitulationHoldTicks = 3;
        state.Tuning.MinCapitulationTick = 0;
        StrategySim.Tick(state, Context());
        StrategySim.Tick(state, Context());
        Assert.Equal(2, state.War.ControlBelowTicksA);

        // Control recovers above 40%: flip 4 B sectors to A -> 7/10 = 0.7.
        for (int i = 0; i < state.Sectors.Count && i < 4; i++)
        {
            SectorState sector = state.Sectors[state.Sectors.Count - 1 - i];
            if (sector.OwnerFactionId == 1)
            {
                sector.OwnerFactionId = 0;
                sector.ControlA = 100f;
                sector.ControlB = 0f;
            }
        }
        Assert.True(WarSystem.ControlShare(state, 0) >= 0.4f);
        StrategySim.Tick(state, Context());
        Assert.Equal(0, state.War.ControlBelowTicksA);
        Assert.Equal(-1, state.War.WinnerFactionId);

        // Drop again (flip 4 A sectors back to B -> 3/10 = 0.3): the full hold is needed from scratch.
        int flippedBack = 0;
        for (int i = 0; i < state.Sectors.Count && flippedBack < 4; i++)
        {
            if (state.Sectors[i].OwnerFactionId == 0)
            {
                state.Sectors[i].OwnerFactionId = 1;
                state.Sectors[i].ControlA = 0f;
                state.Sectors[i].ControlB = 100f;
                flippedBack++;
            }
        }
        Assert.True(WarSystem.ControlShare(state, 0) < 0.4f);
        StrategySim.Tick(state, Context());
        StrategySim.Tick(state, Context());
        Assert.Equal(2, state.War.ControlBelowTicksA);
        Assert.Equal(-1, state.War.WinnerFactionId);
        StrategySim.Tick(state, Context());
        Assert.True(state.War.CoalitionACapitulated);
        Assert.Equal(1, state.War.WinnerFactionId);
    }

    [Fact]
    public void War_MotherShipLoss_HeavyLossNotDefeat()
    {
        // Share 0.6 (6/4: the rival stays at 0.40, not below): one loss -> 0.45, still above 0.40:
        // never a defeat by itself.
        StrategyState safe = NewState(6, 4);
        safe.Tuning.CapitulationHoldTicks = 3;
        safe.Tuning.MinCapitulationTick = 0;
        Assert.Equal(0.6f, WarSystem.ControlShare(safe, 0), 3);
        WarSystem.NotifyMotherShipLost(safe, 0, 50, new WorldVector2(0f, 0f));
        Assert.Equal(1, safe.War.MotherShipsLostA);
        Assert.Equal(1, safe.War.Stats.MotherShipsLost);
        Assert.Equal(0.45f, WarSystem.EffectiveControlShare(safe, 0), 3);
        Assert.Equal(-1, safe.War.WinnerFactionId);
        Assert.False(safe.War.CoalitionACapitulated);
        Assert.Contains(safe.Events, e => e.Kind == StrategyEventKind.MotherShipLost && e.FactionA == 0 && e.Tick == 50);
        Assert.Contains(safe.War.News, n => n.Kind == WarNewsKind.MotherShipLost && n.FactionA == 0 && n.Tick == 50);
        for (int i = 0; i < 10; i++)
        {
            StrategySim.Tick(safe, Context());
        }
        Assert.False(safe.War.CoalitionACapitulated);
        Assert.Equal(-1, safe.War.WinnerFactionId);
        Assert.False(safe.War.CoalitionBCapitulated);

        // Share 0.6: one loss -> 0.45 (above), two losses -> 0.30 (below for the hold) -> capitulation.
        StrategyState losing = NewState(6, 4);
        losing.Tuning.CapitulationHoldTicks = 3;
        losing.Tuning.MinCapitulationTick = 0;
        WarSystem.NotifyMotherShipLost(losing, 0, 10, new WorldVector2(0f, 0f));
        Assert.Equal(0.45f, WarSystem.EffectiveControlShare(losing, 0), 3);
        for (int i = 0; i < 5; i++)
        {
            StrategySim.Tick(losing, Context());
        }
        Assert.False(losing.War.CoalitionACapitulated);
        Assert.Equal(-1, losing.War.WinnerFactionId);
        WarSystem.NotifyMotherShipLost(losing, 0, 20, new WorldVector2(0f, 0f));
        Assert.Equal(2, losing.War.MotherShipsLostA);
        Assert.Equal(0.30f, WarSystem.EffectiveControlShare(losing, 0), 3);
        StrategySim.Tick(losing, Context());
        StrategySim.Tick(losing, Context());
        Assert.False(losing.War.CoalitionACapitulated);
        StrategySim.Tick(losing, Context());
        Assert.True(losing.War.CoalitionACapitulated);
        Assert.Equal(1, losing.War.WinnerFactionId);

        Assert.Throws<ArgumentOutOfRangeException>(() => WarSystem.NotifyMotherShipLost(safe, 2, 60, new WorldVector2(0f, 0f)));
    }

    [Fact]
    public void War_NewsFeed_IdsCapacityAndStats()
    {
        StrategyState state = NewState(1, 1);
        var pos = new WorldVector2(10f, 20f);
        for (int i = 0; i < 600; i++)
        {
            WarSystem.AddNews(state, WarNewsKind.Battle, i % 2, (i + 1) % 2, pos, "news-" + i);
        }
        Assert.Equal(WarState.NewsCapacity, state.War.News.Count);
        Assert.Equal(600, state.War.LastNewsId);
        Assert.Equal(89, state.War.News[0].Id);
        Assert.Equal(600, state.War.News[^1].Id);
        for (int i = 1; i < state.War.News.Count; i++)
        {
            Assert.True(state.War.News[i].Id > state.War.News[i - 1].Id);
        }

        WarSystem.RecordBattle(state, 77, 1, 0, pos, "battle tick=77 winner=1");
        Assert.Equal(1, state.War.Stats.Battles);
        Assert.Equal(77, state.War.LastBattleTick);
        Assert.Equal(1, state.War.LastBattleWinner);
        Assert.Equal("battle tick=77 winner=1", state.War.LastBattleSummary);
        Assert.Equal(WarNewsKind.Battle, state.War.News[^1].Kind);
        Assert.Equal(77, state.War.News[^1].Tick);
        Assert.Equal(601, state.War.LastNewsId);
    }

    [Fact]
    public void PlayerAction_HelpsOrAttacksFaction_ChangesReputationAndSector()
    {
        StrategyState state = NewState(0, 0);
        WorldModel world = MinimalWorld();
        SectorState sector = new SectorState { Q = 0, R = 0, OwnerFactionId = 1, ControlA = 0f, ControlB = 100f };
        state.Sectors.Add(sector);
        var pos = new WorldVector2(0f, 0f);

        StrategySim.RecordPlayerAction(state, world, PlayerActionKind.CapturedEnemyStation, 0, pos, 5);
        Assert.Equal(15f, FactionModel.GetReputation(state.Factions, 0));
        Assert.Equal(-20f, FactionModel.GetReputation(state.Factions, 1));
        Assert.Equal(-20f, FactionModel.GetReputation(state.Factions, 2));
        Assert.Equal(15f, sector.ControlA, 3);
        Assert.Equal(85f, sector.ControlB, 3);
        Assert.Equal(1, sector.OwnerFactionId);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.PlayerAction && e.Tick == 5 && e.FactionA == 0);
        Assert.Contains(state.War.News, n => n.Kind == WarNewsKind.PlayerAction && n.Tick == 5 && n.FactionA == 0);

        StrategySim.RecordPlayerAction(state, world, PlayerActionKind.CapturedEnemyStation, 0, pos, 6);
        StrategySim.RecordPlayerAction(state, world, PlayerActionKind.CapturedEnemyStation, 0, pos, 7);
        StrategySim.RecordPlayerAction(state, world, PlayerActionKind.CapturedEnemyStation, 0, pos, 8);
        Assert.Equal(60f, sector.ControlA, 3);
        Assert.Equal(40f, sector.ControlB, 3);
        Assert.Equal(0, sector.OwnerFactionId);
        Assert.Equal(60f, FactionModel.GetReputation(state.Factions, 0));
        Assert.True(FactionModel.GetReputation(state.Factions, 1) <= -80f);
        // 100/0 B -> after 3 captures B drops below 60 (sector neutral -1) -> after 4 captures A owns it.
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.SectorCaptured && e.FactionA == -1 && e.FactionB == 1 && e.Tick == 7);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.SectorCaptured && e.FactionA == 0 && e.FactionB == -1 && e.Tick == 8);
        Assert.Contains(state.War.News, n => n.Kind == WarNewsKind.SectorCaptured && n.FactionA == 0 && n.Tick == 8);
        Assert.Equal(2, state.War.Stats.SectorCaptures);

        // BattleAid shifts control by 8 (owner 60/40 -> 68/32) and reputation by +5 / -5.
        StrategySim.RecordPlayerAction(state, world, PlayerActionKind.BattleAid, 0, pos, 9);
        Assert.Equal(68f, sector.ControlA, 3);
        Assert.Equal(32f, sector.ControlB, 3);
        Assert.Equal(0, sector.OwnerFactionId);
        Assert.Equal(65f, FactionModel.GetReputation(state.Factions, 0));
        Assert.Equal(-85f, FactionModel.GetReputation(state.Factions, 1));

        // Attacking a non-coalition faction changes reputation but not coalition sector control.
        float aBefore = sector.ControlA;
        float bBefore = sector.ControlB;
        StrategySim.RecordPlayerAction(state, world, PlayerActionKind.AttackedFaction, 3, pos, 10);
        Assert.Equal(-25f, FactionModel.GetReputation(state.Factions, 3));
        Assert.Equal(aBefore, sector.ControlA);
        Assert.Equal(bBefore, sector.ControlB);

        // Attacking your own coalition lowers its control in the sector.
        StrategySim.RecordPlayerAction(state, world, PlayerActionKind.AttackedFaction, 0, pos, 11);
        Assert.Equal(58f, sector.ControlA, 3);
        Assert.Equal(32f, sector.ControlB, 3);
    }

    [Fact]
    public void Strings_RuEn_Stage6TemplatesFormatAllNewEventKinds()
    {
        string root = FindRepoRoot();
        string ru = File.ReadAllText(Path.Combine(root, "mod", "strings", "ru.rules"));
        string en = File.ReadAllText(Path.Combine(root, "mod", "strings", "en.rules"));
        string[] keys =
        {
            "EventStationDestroyed", "EventStationBuilt", "EventStationCaptured", "EventSectorCaptured", "EventSectorResettled",
            "EventCapitulation", "EventMotherShipLost", "EventPlayerThreat", "EventPlayerAction", "Faction4", "Faction5"
        };
        foreach (string key in keys)
        {
            Assert.Contains(key + " =", ru);
            Assert.Contains(key + " =", en);
        }
        StrategyEventKind[] allKinds = Enum.GetValues<StrategyEventKind>();
        foreach (string rules in new[] { ru, en })
        {
            foreach (StrategyEventKind kind in allKinds)
            {
                string key = "Event" + kind;
                Match m = Regex.Match(rules, "^\\s*" + key + "\\s*=\\s*\"([^\"]*)\"", RegexOptions.Multiline);
                Assert.True(m.Success, "missing template " + key);
                string template = m.Groups[1].Value;
                var ev = new StrategyEvent { Kind = kind, Tick = 7, FactionA = 0, FactionB = 1, Summary = "x" };
                string formatted = StrategyEventText.Format(ev, k => template, f => "F" + f);
                Assert.Contains("7", formatted);
            }
        }
        Assert.Equal("StationDestroyed", StrategyEventText.KindSuffix(new StrategyEvent { Kind = StrategyEventKind.StationDestroyed }));
        Assert.Equal("PlayerAction", StrategyEventText.KindSuffix(new StrategyEvent { Kind = StrategyEventKind.PlayerAction }));
    }

    [Fact]
    public void War_Capitulation_SimultaneousQualification_TieBreakLowerIdLoses()
    {
        // 5 A sectors + 5 B sectors: raw share 0.5 each; one lost mother-ship each -> 0.35 each (< 0.40).
        StrategyState tie = NewState(5, 5);
        tie.Tuning.CapitulationHoldTicks = 1;
        tie.Tuning.MinCapitulationTick = 0;
        tie.War.MotherShipsLostA = 1;
        tie.War.MotherShipsLostB = 1;
        WarSystem.Tick(tie, MinimalWorld(), 1);
        Assert.True(tie.War.CoalitionACapitulated);
        Assert.False(tie.War.CoalitionBCapitulated);
        Assert.Equal(1, tie.War.WinnerFactionId);
        Assert.Equal(1, tie.War.Stats.Capitulations);
    }

    [Fact]
    public void War_Capitulation_SimultaneousQualification_LowerEffectiveShareLoses()
    {
        // B is weaker (two losses -> 0.20 against A's 0.35): B capitulates even though A is listed first.
        StrategyState bWeaker = NewState(5, 5);
        bWeaker.Tuning.CapitulationHoldTicks = 1;
        bWeaker.Tuning.MinCapitulationTick = 0;
        bWeaker.War.MotherShipsLostA = 1;
        bWeaker.War.MotherShipsLostB = 2;
        WarSystem.Tick(bWeaker, MinimalWorld(), 1);
        Assert.False(bWeaker.War.CoalitionACapitulated);
        Assert.True(bWeaker.War.CoalitionBCapitulated);
        Assert.Equal(0, bWeaker.War.WinnerFactionId);
        Assert.Equal(1, bWeaker.War.Stats.Capitulations);
    }

    [Fact]
    public void War_Capitulation_ConvertedFleetsDropOldOrders()
    {
        StrategyState state = NewState(2, 8);
        state.Tuning.CapitulationHoldTicks = 1;
        state.Tuning.MinCapitulationTick = 0;
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddStation(state, 2, 1, new WorldVector2(200_000f, 0f));
        FleetRecord hunter = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(1_000f, 0f), 1);
        hunter.State = FleetState.Attack;
        hunter.HuntPlayer = true;
        hunter.TargetStationId = 2;
        hunter.TargetPosition = new WorldVector2(5_000f, 0f);

        WarSystem.Tick(state, MinimalWorld(), 1);

        Assert.True(state.War.CoalitionACapitulated);
        Assert.Equal(FactionModel.Pirates, hunter.FactionId);
        Assert.Equal(FleetKind.Large, hunter.Kind);
        Assert.Equal(FleetState.Patrol, hunter.State);
        Assert.False(hunter.HuntPlayer);
        Assert.Equal(0, hunter.TargetStationId);
        Assert.Null(hunter.TargetPosition);
    }

    [Fact]
    public void War_MotherShipLoss_AfterCapitulation_Ignored()
    {
        StrategyState state = NewState(2, 8);
        state.Tuning.CapitulationHoldTicks = 1;
        state.Tuning.MinCapitulationTick = 0;
        WarSystem.Tick(state, MinimalWorld(), 1);
        Assert.True(state.War.CoalitionACapitulated);
        int eventsBefore = state.Events.Count;
        int newsBefore = state.War.News.Count;

        WarSystem.NotifyMotherShipLost(state, 0, 5, new WorldVector2(0f, 0f));

        Assert.Equal(0, state.War.MotherShipsLostA);
        Assert.Equal(0, state.War.Stats.MotherShipsLost);
        Assert.Equal(eventsBefore, state.Events.Count);
        Assert.Equal(newsBefore, state.War.News.Count);
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir, "mod", "strings", "ru.rules")))
            {
                return dir;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new DirectoryNotFoundException("mod/strings/ru.rules not found above " + AppContext.BaseDirectory);
    }
}
