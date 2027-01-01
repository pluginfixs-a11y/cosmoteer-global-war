using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using GlobalWar;
using GlobalWar.Core.AI;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 8.3 (iteration 029): convoys 30+ per side - routes/hubs, Q81 reroute/abort, Q74 robberies
/// (transit/battle/real battle/destroyed), Q71/Q80 patrol reaction, replenishment via 8.2 shipyards,
/// composition, determinism, schema v6 compatibility and clone.
/// </summary>
public class Stage83Tests
{
    private const ulong Seed = 123456789UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static StrategyState NewState() => StrategyInitializer.Create(Seed, Radius, World.Value);
    private static StrategyTickContext Ctx() => new StrategyTickContext { World = World.Value };
    private static GlobalWarSaveState NewMain() => GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);

    private static StationRecord Station(int id, int faction, float x, float y, StrategicPointKind kind = StrategicPointKind.Shipyard)
    {
        return new StationRecord
        {
            Id = id,
            FactionId = faction,
            Kind = kind,
            Position = new WorldVector2(x, y),
            Health = 1f,
            DestroyedAtTick = 0,
            RadiusMeters = 800f,
            Inventory = new SortedDictionary<string, float>(StringComparer.Ordinal)
        };
    }

    private static ShipRecord Ship(int id, int faction, ShipRole role = ShipRole.Transport, ShipClass cls = ShipClass.Civilian)
    {
        return new ShipRecord
        {
            Id = id,
            BlueprintId = "Falconet",
            Role = role,
            FactionId = faction,
            Class = cls,
            HealthFraction = 1f,
            Crew = -1,
            Supplies = 100f,
            Ammo = 100f,
            Fuel = 100f,
            Energy = 100f
        };
    }

    private static FleetRecord PirateFleet(int id, float x, float y, int ships = 1)
    {
        var fleet = new FleetRecord
        {
            Id = id,
            FactionId = StrategyFactions.Pirates,
            Kind = FleetKind.Pirate,
            Position = new WorldVector2(x, y),
            PatrolCenter = new WorldVector2(x, y),
            HomeStationId = 1,
            State = FleetState.Patrol
        };
        for (int i = 0; i < ships; i++)
        {
            fleet.Ships.Add(Ship(900_000 + id * 10 + i, StrategyFactions.Pirates, ShipRole.Combat, ShipClass.Small));
        }
        return fleet;
    }

    private static Dictionary<int, StationRecord> Index(StrategyState state)
    {
        var dict = new Dictionary<int, StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++) dict[state.Stations[i].Id] = state.Stations[i];
        return dict;
    }

    private static void FillAll(StationRecord station, float amount)
    {
        foreach (string key in ResourceCatalog.Ids) station.Inventory[key] = amount;
    }

    private static ConvoyRecord TradeA(StrategyState state) => state.Convoys.First(c => c.FactionId == StrategyFactions.CoalitionA && c.Kind == ConvoyKind.Trade);

    // 1. Routes: direct vs hub (avoidDanger) and a convoy travelling through a hub waypoint.
    [Fact]
    public void Routes_DirectAndViaHub_AndConvoyTravelsRoute()
    {
        var state = new StrategyState { Seed = Seed, Tick = 100 };
        StationRecord from = Station(1, 0, 0f, 0f);
        StationRecord hub = Station(2, 0, 0f, 80_000f);
        StationRecord to = Station(3, 0, 100_000f, 0f);
        state.Stations.AddRange(new[] { from, hub, to });
        state.Fleets.Add(PirateFleet(1, 50_000f, 0f));
        Dictionary<int, StationRecord> stations = Index(state);
        StrategyTickContext ctx = Ctx();
        StrategyTuning tuning = state.Tuning;
        // Direct corridor has a pirate in the middle -> the hub route is chosen.
        List<int>? route = ConvoyRoutes.ComputeRoute(state, stations, from.Position, 0, to.Id, 100, tuning, ctx, avoidDanger: true);
        Assert.NotNull(route);
        Assert.Equal(new[] { hub.Id, to.Id }, route!.ToArray());
        // No pirate: direct.
        state.Fleets.Clear();
        ctx = Ctx();
        List<int>? direct = ConvoyRoutes.ComputeRoute(state, stations, from.Position, 0, to.Id, 100, tuning, ctx, avoidDanger: true);
        Assert.Equal(new[] { to.Id }, direct!.ToArray());

        // PlanTrip assigns the hub route when the direct corridor is dangerous.
        state.Fleets.Add(PirateFleet(1, 50_000f, 0f));
        var convoy = new ConvoyRecord { Id = 10, FactionId = 0, Kind = ConvoyKind.Trade, FromStationId = from.Id, ToStationId = from.Id, State = ConvoyState.Loading, Position = from.Position };
        ctx = Ctx();
        Assert.True(ConvoyRoutes.PlanTrip(state, stations, convoy, ctx, 100, tuning));
        Assert.NotEqual(from.Id, convoy.ToStationId);
        Assert.Equal(convoy.ToStationId, convoy.Route[^1]);
        if (convoy.ToStationId == to.Id) Assert.Equal(new[] { hub.Id, to.Id }, convoy.Route.ToArray());
        Assert.Equal(0, convoy.RouteIndex);

        // Tick movement: a convoy with Route [hub, to] visits the hub (RouteIndex++) then unloads at to.
        StrategyState full = NewState();
        full.Fleets.Clear();
        full.Events.Clear();
        full.Tuning.PirateRaidChanceInPirateRegion = 0f;
        full.Tuning.PirateRaidChanceElsewhere = 0f;
        List<StationRecord> own = full.Stations.Where(s => s.FactionId == 0 && s.DestroyedAtTick == 0 && s.Kind == StrategicPointKind.Shipyard).OrderBy(s => s.Id).ToList();
        StationRecord sFrom = own[0];
        StationRecord sHub = own.Skip(1).OrderBy(s => s.Position.DistanceSquaredTo(sFrom.Position)).First();
        StationRecord sTo = own.Where(s => s.Id != sFrom.Id && s.Id != sHub.Id).OrderBy(s => s.Position.DistanceSquaredTo(sHub.Position)).First();
        ConvoyRecord tc = TradeA(full);
        tc.FromStationId = sFrom.Id;
        tc.ToStationId = sTo.Id;
        tc.Position = sFrom.Position;
        tc.State = ConvoyState.EnRoute;
        tc.StateTicks = 0;
        tc.Aborted = false;
        tc.Route = new List<int> { sHub.Id, sTo.Id };
        tc.RouteIndex = 0;
        tc.NextRouteCheckTick = long.MaxValue;
        StrategyTickContext tctx = Ctx();
        bool sawHubIndex = false;
        for (int i = 0; i < 20_000 && tc.State != ConvoyState.Unloading; i++)
        {
            StrategySim.Tick(full, tctx);
            if (tc.State == ConvoyState.EnRoute && tc.RouteIndex == 1) sawHubIndex = true;
        }
        Assert.True(sawHubIndex, "convoy must advance RouteIndex after reaching the hub");
        Assert.Equal(ConvoyState.Unloading, tc.State);
        Assert.True(tc.Position.DistanceTo(sTo.Position) <= 2500f, "convoy must unload at the final destination");
    }

    // 2. Trade cycle: load/unload, fuel/supplies, TripCost and capacity; deficit does not block.
    [Fact]
    public void TradeCycle_LoadUnload_FuelSupplies_TripCost_Capacity()
    {
        StrategyState state = NewState();
        state.Fleets.Clear();
        state.Events.Clear();
        state.Tuning.PirateRaidChanceInPirateRegion = 0f;
        state.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord convoy = TradeA(state);
        StationRecord from = state.Stations.Single(s => s.Id == convoy.FromStationId);
        StationRecord to = state.Stations.Single(s => s.Id == convoy.ToStationId);
        FillAll(from, 5000f);
        FillAll(to, 5000f);
        float fuelBefore = from.Inventory[ResourceKind.Fuel];
        float suppliesBefore = from.Inventory[ResourceKind.Supplies];
        convoy.State = ConvoyState.Loading;
        convoy.StateTicks = StrategyConstants.LoadTicks - 1;
        convoy.Position = from.Position;
        StrategySim.Tick(state, Ctx());
        Assert.Equal(ConvoyState.EnRoute, convoy.State);
        Assert.True(convoy.TripCost > 0f);
        Assert.True(state.Economy.TradeCost[0] > 0f);
        Assert.True(state.Economy.Stats.Values.Sum(f => f.Transported) > 0f);
        // 4 transports: full 160 cargo (80 + 80).
        Assert.Equal(160f, convoy.Cargo.Values.Sum(), 0);
        Assert.True(from.Inventory[ResourceKind.Fuel] < fuelBefore);
        Assert.True(from.Inventory[ResourceKind.Supplies] < suppliesBefore);
        Assert.True(state.Economy.Stats[ResourceKind.Fuel].Consumed > 0f);

        convoy.Position = to.Position;
        convoy.State = ConvoyState.Unloading;
        convoy.StateTicks = StrategyConstants.UnloadTicks - 1;
        StrategySim.Tick(state, Ctx());
        Assert.Equal(ConvoyState.Returning, convoy.State);
        Assert.Equal(0f, convoy.TripCost);
        Assert.Empty(convoy.Cargo);
        Assert.True(state.Economy.TradeRevenue[0] > 0f);

        // Fuel/supplies deficit does not block the trip.
        StrategyState dry = NewState();
        dry.Fleets.Clear();
        dry.Events.Clear();
        dry.Tuning.PirateRaidChanceInPirateRegion = 0f;
        dry.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord dc = TradeA(dry);
        StationRecord dfrom = dry.Stations.Single(s => s.Id == dc.FromStationId);
        dfrom.Inventory[ResourceKind.Fuel] = 0f;
        dfrom.Inventory[ResourceKind.Supplies] = 0f;
        FillAll(dry.Stations.Single(s => s.Id == dc.ToStationId), 5000f);
        dc.State = ConvoyState.Loading;
        dc.StateTicks = StrategyConstants.LoadTicks - 1;
        dc.Position = dfrom.Position;
        StrategySim.Tick(dry, Ctx());
        Assert.Equal(ConvoyState.EnRoute, dc.State);
    }

    // 3. Q81 reroute: threatened corridor/hub, event memory, throttle.
    [Fact]
    public void Q81_Reroute_AvoidsCorridorAndThreatenedHub()
    {
        var state = new StrategyState { Seed = Seed, Tick = 100 };
        StationRecord from = Station(1, 0, 0f, 0f);
        StationRecord hub = Station(2, 0, 0f, 80_000f);
        StationRecord to = Station(3, 0, 100_000f, 0f);
        state.Stations.AddRange(new[] { from, hub, to });
        state.Fleets.Add(PirateFleet(1, 50_000f, 0f));
        Dictionary<int, StationRecord> stations = Index(state);
        var convoy = new ConvoyRecord
        {
            Id = 10,
            FactionId = 0,
            Kind = ConvoyKind.Trade,
            FromStationId = from.Id,
            ToStationId = to.Id,
            State = ConvoyState.EnRoute,
            Position = from.Position,
            Route = new List<int>(),
            RouteIndex = 0,
            NextRouteCheckTick = 0
        };
        StrategyTickContext ctx = Ctx();
        ConvoyRoutes.RerouteOnDanger(state, ctx, stations, convoy, 100, state.Tuning);
        Assert.Equal(new[] { hub.Id, to.Id }, convoy.Route.ToArray());
        Assert.Equal(0, convoy.RouteIndex);
        Assert.Equal(1, state.Economy.ConvoysRerouted);
        Assert.Equal(160, convoy.NextRouteCheckTick);
        // Throttled: no change before NextRouteCheckTick.
        ConvoyRoutes.RerouteOnDanger(state, ctx, stations, convoy, 110, state.Tuning);
        Assert.Equal(1, state.Economy.ConvoysRerouted);

        // Threat from a recent BattleResolved event at the hub (no pirate fleets).
        state.Fleets.Clear();
        state.Events.Add(new StrategyEvent
        {
            Id = 1,
            Tick = 90,
            Kind = StrategyEventKind.BattleResolved,
            FactionA = 0,
            FactionB = 1,
            Position = hub.Position,
            Summary = "test"
        });
        convoy.NextRouteCheckTick = 0;
        ctx = Ctx();
        ConvoyRoutes.RerouteOnDanger(state, ctx, stations, convoy, 100, state.Tuning);
        Assert.Empty(convoy.Route);
        Assert.Equal(2, state.Economy.ConvoysRerouted);
    }

    // 4. Q81 abort: no safe route -> Returning, cargo back without loss, TripCost refunded;
    //    PlanTrip avoids the aborted destination until AbortedToUntilTick.
    [Fact]
    public void Q81_NoSafeRoute_AbortsAndReturnsCargoWithoutLoss()
    {
        StrategyState state = NewState();
        state.Fleets.Clear();
        state.Events.Clear();
        state.Tuning.PirateRaidChanceInPirateRegion = 0f;
        state.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord convoy = TradeA(state);
        state.Convoys.RemoveAll(c => c.FactionId == 0 && c.Id != convoy.Id);
        StationRecord from = state.Stations.Single(s => s.Id == convoy.FromStationId);
        StationRecord to = state.Stations.Single(s => s.Id == convoy.ToStationId);
        FillAll(from, 5000f);
        convoy.State = ConvoyState.EnRoute;
        convoy.StateTicks = 0;
        convoy.Position = from.Position;
        convoy.Route = new List<int>();
        convoy.RouteIndex = 0;
        convoy.Aborted = false;
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 50f;
        convoy.TripCost = 25f;
        convoy.NextRouteCheckTick = 0;
        state.Economy.TradeCost ??= new SortedDictionary<int, float>();
        state.Economy.TradeCost[0] = 100f;
        float revenueBefore = state.Economy.TradeRevenue.TryGetValue(0, out float r0) ? r0 : 0f;
        float lostIronBefore = state.Economy.Stats[ResourceKind.Iron].Lost;
        float fromIronBefore = from.Inventory[ResourceKind.Iron];
        // Pirate fleet right next to the destination marks To threatened -> no safe path.
        state.Fleets.Add(PirateFleet(50, to.Position.X + 2000f, to.Position.Y));
        int oldTo = to.Id;
        StrategySim.Tick(state, Ctx());
        Assert.True(convoy.Aborted);
        Assert.Equal(ConvoyState.Returning, convoy.State);
        Assert.Empty(convoy.Route);
        Assert.Equal(oldTo, convoy.ToStationId);
        Assert.True(state.Economy.ConvoysAborted >= 1);
        Assert.Equal(50f, convoy.Cargo[ResourceKind.Iron]);
        // Returning arrival: cargo back into From, TripCost refunded from TradeCost, no revenue/lost.
        convoy.Position = from.Position;
        StrategySim.Tick(state, Ctx());
        Assert.Equal(ConvoyState.Loading, convoy.State);
        Assert.False(convoy.Aborted);
        Assert.Empty(convoy.Cargo);
        Assert.Equal(0f, convoy.TripCost);
        Assert.Equal(75f, state.Economy.TradeCost[0], 2);
        float revenueAfter = state.Economy.TradeRevenue.TryGetValue(0, out float r1) ? r1 : 0f;
        Assert.Equal(revenueBefore, revenueAfter, 2);
        Assert.Equal(lostIronBefore, state.Economy.Stats[ResourceKind.Iron].Lost, 3);
        Assert.Equal(fromIronBefore + 50f, from.Inventory[ResourceKind.Iron], 2);

        // PlanTrip excludes the recently aborted destination while alternatives exist.
        convoy.State = ConvoyState.Loading;
        Assert.True(ConvoyRoutes.PlanTrip(state, Index(state), convoy, Ctx(), state.Tick, state.Tuning));
        Assert.NotEqual(oldTo, convoy.ToStationId);
    }

    // 5. Q74 transit robbery: pirate region vs elsewhere, cargo share, ship loss, metrics, event, alert.
    [Fact]
    public void Q74_PirateRegionRobbery_LosesCargoShare_EventAndMetrics()
    {
        StrategyState state = NewState();
        state.Fleets.Clear();
        state.Events.Clear();
        state.Tuning.PirateRaidChanceInPirateRegion = 1f;
        state.Tuning.PirateRaidChanceElsewhere = 0f;
        state.Tuning.PirateRaidCargoLossFraction = 0.5f;
        state.Tuning.ConvoyRaidShipLossChance = 1f;
        StationRecord baseStation = state.Stations.First(s => s.FactionId == StrategyFactions.Pirates && s.DestroyedAtTick == 0);
        ConvoyRecord convoy = TradeA(state);
        convoy.State = ConvoyState.EnRoute;
        convoy.Position = baseStation.Position;
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 40f;
        convoy.Cargo[ResourceKind.Copper] = 20f;
        int shipsBefore = convoy.Ships.Count;
        var alerts = new List<ConvoyAlert>();
        float lostIronBefore = state.Economy.Stats[ResourceKind.Iron].Lost;
        float lostCopperBefore = state.Economy.Stats[ResourceKind.Copper].Lost;
        Assert.True(ConvoyRaidRules.TryRobInTransit(state, convoy, 50, state.Tuning, alerts));
        Assert.Equal(20f, convoy.Cargo[ResourceKind.Iron], 2);
        Assert.Equal(10f, convoy.Cargo[ResourceKind.Copper], 2);
        // Ship loss salvage also records Lost for the lost ship's resources, so only the lower bound is exact here.
        Assert.True(state.Economy.Stats[ResourceKind.Iron].Lost - lostIronBefore >= 20f - 0.001f);
        Assert.True(state.Economy.Stats[ResourceKind.Copper].Lost - lostCopperBefore >= 10f - 0.001f);
        Assert.Equal(30f, state.Economy.ConvoyCargoLost, 2);
        Assert.Equal(1, state.Economy.ConvoysRobbed);
        Assert.Equal(shipsBefore - 1, convoy.Ships.Count);
        Assert.Single(state.Events, e => e.Kind == StrategyEventKind.ConvoyRaided && e.Summary.Contains("raided convoy=C" + convoy.Id) && e.Summary.Contains("cause=transit"));
        ConvoyAlert alert = Assert.Single(alerts);
        Assert.Equal(convoy.Id, alert.ConvoyId);
        Assert.Equal(StrategyFactions.CoalitionA, alert.FactionId);

        // Outside pirate regions (far from every pirate base) with Elsewhere=0: nothing happens.
        var mini = new StrategyState { Seed = Seed, Tick = 50 };
        mini.Stations.Add(Station(1, StrategyFactions.Pirates, 0f, 0f, StrategicPointKind.Base));
        var other = new ConvoyRecord { Id = 77, FactionId = 0, Kind = ConvoyKind.Trade, State = ConvoyState.EnRoute, Position = new WorldVector2(150_000f, 0f) };
        other.Ships.Add(Ship(7701, 0, ShipRole.Escort, ShipClass.Medium));
        other.Cargo[ResourceKind.Iron] = 40f;
        var miniAlerts = new List<ConvoyAlert>();
        Assert.False(ConvoyRoutes.IsPirateRegion(mini, other.Position, mini.Tuning));
        Assert.False(ConvoyRaidRules.TryRobInTransit(mini, other, 50, mini.Tuning, miniAlerts));
        Assert.Equal(40f, other.Cargo[ResourceKind.Iron], 2);
        Assert.Equal(0, mini.Economy.ConvoysRobbed);
        Assert.Empty(mini.Events);
        Assert.Empty(miniAlerts);
    }

    // 6. Q74 battle robbery: chance by outcome; auto-battle integration.
    [Fact]
    public void Q74_BattleRobbery_AutoBattle_PiratesWin_LosesCargo()
    {
        StrategyState state = NewState();
        state.Fleets.Clear();
        state.Events.Clear();
        state.Tuning.PirateRaidChanceInPirateRegion = 0f;
        state.Tuning.PirateRaidChanceElsewhere = 0f;
        state.Tuning.PirateBattleRobberyChanceWin = 1f;
        state.Tuning.PirateBattleRobberyChanceLose = 0f;
        ConvoyRecord convoy = TradeA(state);
        convoy.State = ConvoyState.EnRoute;
        convoy.Position = new WorldVector2(0f, 0f);
        convoy.NextBattleTick = 0;
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 40f;
        FleetRecord pirates = PirateFleet(9000, 0f, 0f, 8);
        foreach (ShipRecord s in pirates.Ships) { s.Class = ShipClass.Large; s.Role = ShipRole.Combat; }
        state.Fleets.Add(pirates);
        StrategySim.Tick(state, Ctx());
        Assert.True(state.Economy.ConvoysRobbed >= 1, "pirates win -> robbery applied");
        Assert.True(state.Economy.ConvoyCargoLost >= 20f);
        Assert.True(state.Events.Any(e => e.Kind == StrategyEventKind.BattleResolved));

        // Chance 0: no robbery.
        StrategyState calm = NewState();
        calm.Fleets.Clear();
        calm.Events.Clear();
        calm.Tuning.PirateBattleRobberyChanceWin = 0f;
        calm.Tuning.PirateBattleRobberyChanceLose = 0f;
        ConvoyRecord c2 = TradeA(calm);
        c2.Cargo.Clear();
        c2.Cargo[ResourceKind.Iron] = 40f;
        Assert.False(ConvoyRaidRules.RollBattleRobbery(calm, c2, 5, piratesWon: true, 10, calm.Tuning, null));
        Assert.Equal(0, calm.Economy.ConvoysRobbed);
        Assert.Equal(40f, c2.Cargo[ResourceKind.Iron], 2);
        // Convoy wins -> uses Lose chance.
        calm.Tuning.PirateBattleRobberyChanceLose = 1f;
        Assert.True(ConvoyRaidRules.RollBattleRobbery(calm, c2, 5, piratesWon: false, 11, calm.Tuning, null));
        Assert.Equal(1, calm.Economy.ConvoysRobbed);
    }

    // 7. Destroyed convoy: remaining cargo -> Lost once; raid + destruction in one tick = one event/counter.
    [Fact]
    public void Q74_ConvoyDestroyed_AllCargoLost_Once()
    {
        StrategyState state = NewState();
        state.Events.Clear();
        ConvoyRecord convoy = TradeA(state);
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 30f;
        convoy.Cargo[ResourceKind.Copper] = 10f;
        float lostIron = state.Economy.Stats[ResourceKind.Iron].Lost;
        float lostCopper = state.Economy.Stats[ResourceKind.Copper].Lost;
        float lostTotal = state.Economy.ConvoyCargoLost;
        var losses = convoy.Ships.Select(s => new ShipLoss(s.Id, convoy.Position)).ToList();
        int convoyId = convoy.Id;
        StrategySim.NotifyShipsLost(state, losses, 77);
        Assert.DoesNotContain(state.Convoys, c => c.Id == convoyId);
        Assert.Empty(convoy.Cargo);
        Assert.True(state.Economy.Stats[ResourceKind.Iron].Lost - lostIron >= 30f - 0.001f);
        Assert.True(state.Economy.Stats[ResourceKind.Copper].Lost - lostCopper >= 10f - 0.001f);
        Assert.Equal(40f, state.Economy.ConvoyCargoLost - lostTotal, 2);
        Assert.Equal(0, state.Economy.ConvoysRobbed);
        Assert.Single(state.Events, e => e.Kind == StrategyEventKind.ConvoyRaided && e.Summary.Contains("id=" + convoyId));

        // Raid + last ship dies in the same tick: 1 robbed increment, 1 event, full cargo accounted.
        StrategyState s2 = NewState();
        s2.Fleets.Clear();
        s2.Events.Clear();
        s2.Tuning.ConvoyRaidShipLossChance = 1f;
        s2.Tuning.PirateRaidCargoLossFraction = 0.5f;
        var c2 = new ConvoyRecord
        {
            Id = 555,
            FactionId = 0,
            Kind = ConvoyKind.Trade,
            State = ConvoyState.EnRoute,
            Position = new WorldVector2(0f, 0f)
        };
        c2.Ships.Add(Ship(1, 0, ShipRole.Escort, ShipClass.Medium));
        c2.Cargo[ResourceKind.Iron] = 40f;
        s2.Convoys.Add(c2);
        var alerts = new List<ConvoyAlert>();
        float lostBefore = s2.Economy.ConvoyCargoLost;
        float applied = ConvoyRaidRules.ApplyRaid(s2, c2, 0.5f, "transit", 10, s2.Tuning, allowShipLoss: true, alerts);
        Assert.Equal(20f, applied, 2);
        Assert.Equal(1, s2.Economy.ConvoysRobbed);
        Assert.Equal(40f, s2.Economy.ConvoyCargoLost - lostBefore, 2);
        Assert.Empty(c2.Cargo);
        Assert.Single(alerts);
        Assert.Single(s2.Events, e => e.Kind == StrategyEventKind.ConvoyRaided);
    }

    // 8. Real battle pirate vs convoy: same robbery rule + alert; subsequent ship loss accounts the rest once.
    [Fact]
    public void RealBattle_PirateVsConvoy_UsesSameRobbery()
    {
        StrategyState state = NewState();
        state.Events.Clear();
        state.Tuning.PirateBattleRobberyChanceWin = 1f;
        state.Tuning.PirateRaidChanceInPirateRegion = 0f;
        state.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord convoy = TradeA(state);
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 40f;
        var pirates = new FleetRecord
        {
            Id = 9999,
            FactionId = StrategyFactions.Pirates,
            Kind = FleetKind.Pirate,
            Position = convoy.Position,
            PatrolCenter = convoy.Position,
            HomeStationId = 1,
            State = FleetState.Patrol
        };
        pirates.Ships.Add(Ship(999_001, StrategyFactions.Pirates, ShipRole.Combat, ShipClass.Small));
        state.Fleets.Add(pirates);
        var alerts = new List<ConvoyAlert>();
        float lostBefore = state.Economy.ConvoyCargoLost;
        long tick = 123;
        Assert.True(StrategySim.ResolveRealBattle(state, World.Value, StrategyRecordKind.Convoy, convoy.Id, StrategyRecordKind.Fleet, pirates.Id,
            StrategyFactions.Pirates, tick, lostA: 0, lostB: 0, factionA: StrategyFactions.CoalitionA, factionB: StrategyFactions.Pirates, alerts: alerts));
        Assert.Equal(20f, convoy.Cargo[ResourceKind.Iron], 2);
        Assert.Equal(1, state.Economy.ConvoysRobbed);
        Assert.Equal(20f, state.Economy.ConvoyCargoLost - lostBefore, 2);
        Assert.Single(alerts);
        // Remaining cargo accounted on destruction in the same tick without a second event.
        var losses = convoy.Ships.Select(s => new ShipLoss(s.Id, convoy.Position)).ToList();
        StrategySim.NotifyShipsLost(state, losses, tick);
        Assert.Empty(convoy.Cargo);
        Assert.Equal(40f, state.Economy.ConvoyCargoLost - lostBefore, 2);
        Assert.Equal(1, state.Economy.ConvoysRobbed);
        Assert.Single(state.Events, e => e.Kind == StrategyEventKind.ConvoyRaided && e.Summary.Contains("convoy=C" + convoy.Id));
    }

    // 9. Patrol reaction to alert + AI hold + reset on Patrol arrival.
    [Fact]
    public void PatrolReactsToRaid_HoldPreventsAIOverride_AndResetsOnPatrol()
    {
        var state = new StrategyState { Seed = Seed, Tick = 100 };
        StationRecord own = Station(1, 0, 0f, 0f);
        StationRecord enemy = Station(2, 1, 10_000f, 0f);
        state.Stations.AddRange(new[] { own, enemy });
        FleetRecord patrol = new FleetRecord { Id = 1, FactionId = 0, Kind = FleetKind.Large, Position = new WorldVector2(0f, 0f), PatrolCenter = new WorldVector2(0f, 0f), HomeStationId = 1, State = FleetState.Patrol };
        patrol.Ships.Add(Ship(101, 0, ShipRole.Combat, ShipClass.Large));
        FleetRecord pinnedPatrol = new FleetRecord { Id = 2, FactionId = 0, Kind = FleetKind.Large, Position = new WorldVector2(2000f, 0f), PatrolCenter = new WorldVector2(0f, 0f), HomeStationId = 1, State = FleetState.Patrol };
        pinnedPatrol.Ships.Add(Ship(102, 0, ShipRole.Combat, ShipClass.Large));
        pinnedPatrol.Ships[0].IsPinned = true;
        FleetRecord farFleet = new FleetRecord { Id = 3, FactionId = 0, Kind = FleetKind.Large, Position = new WorldVector2(200_000f, 0f), PatrolCenter = new WorldVector2(200_000f, 0f), HomeStationId = 1, State = FleetState.Patrol };
        farFleet.Ships.Add(Ship(103, 0, ShipRole.Combat, ShipClass.Large));
        FleetRecord attackFleet = new FleetRecord { Id = 4, FactionId = 0, Kind = FleetKind.Large, Position = new WorldVector2(3000f, 0f), PatrolCenter = new WorldVector2(0f, 0f), HomeStationId = 1, State = FleetState.Attack, TargetStationId = 2 };
        attackFleet.Ships.Add(Ship(104, 0, ShipRole.Combat, ShipClass.Large));
        FleetRecord defenseEnRoute = new FleetRecord { Id = 5, FactionId = 0, Kind = FleetKind.Large, Position = new WorldVector2(4000f, 0f), PatrolCenter = new WorldVector2(0f, 0f), HomeStationId = 1, State = FleetState.EnRoute, TargetPosition = new WorldVector2(50_000f, 0f) };
        defenseEnRoute.Ships.Add(Ship(105, 0, ShipRole.Combat, ShipClass.Large));
        state.Fleets.AddRange(new[] { patrol, pinnedPatrol, farFleet, attackFleet, defenseEnRoute });
        var alertPos = new WorldVector2(10_000f, 0f);
        var alerts = new List<ConvoyAlert> { new ConvoyAlert { ConvoyId = 7, FactionId = 0, Position = alertPos, AttackerPosition = alertPos } };
        ConvoyCycle.TickAlerts(state, alerts, 100, state.Tuning);
        Assert.Equal(FleetState.EnRoute, patrol.State);
        Assert.Equal(alertPos, patrol.TargetPosition);
        Assert.Equal(100, patrol.LastOrderTick);
        Assert.Equal(700, patrol.ConvoyResponseUntilTick);
        Assert.Equal(FleetState.EnRoute, pinnedPatrol.State);
        Assert.Equal(700, pinnedPatrol.ConvoyResponseUntilTick);
        Assert.Equal(2, state.Economy.ConvoyResponses);
        Assert.Equal(FleetState.Patrol, farFleet.State);
        Assert.Equal(FleetState.Attack, attackFleet.State);
        Assert.Equal(FleetState.EnRoute, defenseEnRoute.State);
        Assert.Equal(new WorldVector2(50_000f, 0f), defenseEnRoute.TargetPosition);

        // AI decision must not override a responding fleet during the hold window.
        var stations = Index(state);
        StrategicAI.Tick(state, new StrategyTickContext { World = World.Value }, stations, 0.9f * Radius, 301);
        Assert.Equal(FleetState.EnRoute, patrol.State);
        Assert.Equal(alertPos, patrol.TargetPosition);
        Assert.Equal(0, patrol.TargetStationId);
        // After the hold expires the AI may assign it to attack the enemy station.
        StrategicAI.Tick(state, new StrategyTickContext { World = World.Value }, stations, 0.9f * Radius, 901);
        Assert.Equal(FleetState.Attack, patrol.State);
        Assert.Equal(enemy.Id, patrol.TargetStationId);

        // Arrival at a patrol leg resets the hold (full tick, capitulated side skips AI decisions for it).
        StrategyState full = NewState();
        full.War ??= new WarState();
        full.War.CoalitionACapitulated = true;
        FleetRecord fleet = full.Fleets.First(f => f.FactionId == 0 && f.State == FleetState.Patrol);
        fleet.State = FleetState.EnRoute;
        fleet.TargetPosition = fleet.Position;
        fleet.ConvoyResponseUntilTick = 5000;
        StrategySim.Tick(full, Ctx());
        Assert.Equal(FleetState.Patrol, fleet.State);
        Assert.Equal(0, fleet.ConvoyResponseUntilTick);
    }

    // 10. Replenishment: orders cap/cost/Military class price, completion, dead yard cancel, richest-yard fallback.
    [Fact]
    public void Replenish_OrdersCostCap_Complete_DeadYardCancels_AndRichestFallback()
    {
        StrategyState state = NewState();
        state.Fleets.Clear();
        state.Events.Clear();
        // Reduce A to 5 convoys (B stays 34 < target 36, so B also orders - checked separately).
        int keep = 0;
        state.Convoys = state.Convoys.Where(c => c.FactionId != 0 || keep++ < 5).ToList();
        List<StationRecord> yards = state.Stations.Where(s => s.FactionId == 0 && s.Kind == StrategicPointKind.Shipyard && s.DestroyedAtTick == 0).ToList();
        Assert.True(yards.Count >= 2);
        foreach (StationRecord st in state.Stations) FillAll(st, 5000f);
        Dictionary<int, StationRecord> stations = Index(state);
        StrategyTickContext ctx = Ctx();
        float consumedBefore = state.Economy.Stats.Values.Sum(f => f.Consumed);
        int existingA = state.Economy.ConvoyOrders.Count(o => o.FactionId == 0);
        for (int i = 1; i <= 5; i++)
        {
            ConvoyCycle.TryOrderConvoys(state, ctx, stations, i * state.Tuning.ConvoyOrderIntervalTicks, state.Tuning);
        }
        List<ConvoyOrderRecord> ordersA = state.Economy.ConvoyOrders.Where(o => o.FactionId == 0).OrderBy(o => o.Id).ToList();
        Assert.Equal(4, ordersA.Count);
        Assert.All(ordersA, o =>
        {
            Assert.InRange(o.Transports, 2, 4);
            Assert.InRange(o.Escorts, 2, 4);
            Assert.Equal(o.StartTick + state.Tuning.ConvoyOrderTicks, o.ReadyTick);
            Assert.Equal(0, state.Stations.Single(s => s.Id == o.StationId).FactionId);
        });
        Assert.True(state.Economy.Stats.Values.Sum(f => f.Consumed) > consumedBefore);
        Assert.True(state.Economy.ShipyardSpend[0] > 0f);
        // Medium escorts cost 4x: value is well above a small-fleet price.
        ShipCost escort = EconomyRules.GetShipCost(ShipClass.Medium, ShipRole.Escort, state.Tuning);
        Assert.True(escort.Resources[ResourceKind.Iron] > 50f);
        int orderIdsBefore = state.Economy.NextConvoyOrderId;
        // A 5th order is refused by the cap.
        ConvoyCycle.TryOrderConvoys(state, ctx, stations, 6 * state.Tuning.ConvoyOrderIntervalTicks, state.Tuning);
        Assert.Equal(4, state.Economy.ConvoyOrders.Count(o => o.FactionId == 0));
        Assert.Equal(existingA + 4, state.Economy.ConvoyOrders.Count(o => o.FactionId == 0));

        // Keep only faction A orders (B also ordered at the same ticks; its yards are alive and would add built).
        state.Economy.ConvoyOrders.RemoveAll(o => o.FactionId != 0);
        // Kill one yard before completion -> its order is cancelled without refund; others build convoys.
        StationRecord deadYard = state.Stations.Single(s => s.Id == ordersA[0].StationId);
        deadYard.DestroyedAtTick = 1000;
        int convoysABefore = state.Convoys.Count(c => c.FactionId == 0);
        int builtBefore = state.Economy.ConvoysBuilt;
        int shipsBuiltBefore = state.Economy.ShipsBuilt;
        float equipBefore = state.Economy.Stats.Values.Sum(f => f.Consumed);
        ConvoyCycle.CompleteConvoyOrders(state, stations, World.Value.AsteroidFields, 2000, state.Tuning);
        Assert.Equal(convoysABefore + 3, state.Convoys.Count(c => c.FactionId == 0));
        Assert.Equal(builtBefore + 3, state.Economy.ConvoysBuilt);
        Assert.True(state.Economy.ShipsBuilt > shipsBuiltBefore);
        Assert.Equal(equipBefore, state.Economy.Stats.Values.Sum(f => f.Consumed), 3);
        Assert.DoesNotContain(state.Economy.ConvoyOrders, o => o.Id == ordersA[0].Id);
        Assert.True(state.NextConvoyId > state.Convoys.Max(c => c.Id));
        // New convoys: composition matches orders (2-4 transports + 2-4 escorts), sorted list.
        foreach (ConvoyRecord built in state.Convoys.Where(c => c.FactionId == 0 && c.Id > 0).OrderBy(c => c.Id).Skip(0))
        {
            int tr = built.Ships.Count(s => s.Role == ShipRole.Transport);
            int es = built.Ships.Count(s => s.Role == ShipRole.Escort);
            Assert.InRange(tr, 2, 4);
            Assert.InRange(es, 2, 4);
        }
        Assert.True(state.Convoys.Select(c => c.Id).SequenceEqual(state.Convoys.Select(c => c.Id).OrderBy(id => id)));

        // Richest yard lacks one resource: the next yard that can pay is used.
        var mini = new StrategyState { Seed = Seed };
        StationRecord richPoor = Station(10, 0, 0f, 0f);
        StationRecord able = Station(11, 0, 1000f, 0f);
        FillAll(richPoor, 100_000f);
        richPoor.Inventory[ResourceKind.Iron] = 0f;
        FillAll(able, 100_000f);
        mini.Stations.Add(richPoor);
        mini.Stations.Add(able);
        ConvoyCycle.TryOrderConvoys(mini, Ctx(), Index(mini), 120, mini.Tuning);
        ConvoyOrderRecord? miniOrder = mini.Economy.ConvoyOrders.FirstOrDefault(o => o.FactionId == 0);
        Assert.NotNull(miniOrder);
        Assert.Equal(able.Id, miniOrder!.StationId);

        // At the target live count: no new orders; capitulated faction never orders.
        StrategyState full = NewState();
        full.Tuning.ConvoyMinPerFaction = full.Convoys.Count(c => c.FactionId == 0);
        ConvoyCycle.TryOrderConvoys(full, Ctx(), Index(full), 240, full.Tuning);
        Assert.DoesNotContain(full.Economy.ConvoyOrders, o => o.FactionId == 0);
        StrategyState cap = NewState();
        cap.Convoys.RemoveAll(c => c.FactionId == 0);
        cap.War = new WarState { CoalitionACapitulated = true };
        foreach (StationRecord st in cap.Stations.Where(s => s.FactionId == 0)) FillAll(st, 5000f);
        ConvoyCycle.TryOrderConvoys(cap, Ctx(), Index(cap), 240, cap.Tuning);
        Assert.DoesNotContain(cap.Economy.ConvoyOrders, o => o.FactionId == 0);
    }

    // 11. Composition: initial sets and Compose range / blueprints.
    [Fact]
    public void Composition_InitialAndComposed_WithinRange()
    {
        StrategyState state = NewState();
        List<ConvoyRecord> aTrade = state.Convoys.Where(c => c.FactionId == 0 && c.Kind == ConvoyKind.Trade).ToList();
        List<ConvoyRecord> aMining = state.Convoys.Where(c => c.FactionId == 0 && c.Kind == ConvoyKind.Mining).ToList();
        List<ConvoyRecord> traders = state.Convoys.Where(c => c.FactionId == StrategyFactions.Traders).ToList();
        Assert.Equal(32, aTrade.Count);
        Assert.Equal(2, aMining.Count);
        Assert.Equal(8, traders.Count);
        Assert.True(aTrade.Count + aMining.Count >= 30);
        Assert.All(aTrade, c => Assert.Equal((4, 2), (c.Ships.Count(s => s.Role == ShipRole.Transport), c.Ships.Count(s => s.Role == ShipRole.Escort))));
        Assert.All(aMining, c => Assert.Equal((2, 2), (c.Ships.Count(s => s.Role == ShipRole.Transport), c.Ships.Count(s => s.Role == ShipRole.Escort))));
        Assert.All(traders, c => Assert.Equal((3, 2), (c.Ships.Count(s => s.Role == ShipRole.Transport), c.Ships.Count(s => s.Role == ShipRole.Escort))));
        HashSet<string> known = new HashSet<string>(BlueprintCatalog.AllIds(), StringComparer.Ordinal);
        foreach (ConvoyRecord c in state.Convoys)
        {
            foreach (ShipRecord s in c.Ships) Assert.Contains(s.BlueprintId, known);
        }
        for (int i = 0; i < 100; i++)
        {
            ConvoyComposition comp = ConvoyRules.Compose(Seed, i, 10 + i, state.Tuning);
            Assert.InRange(comp.Transports, 2, 4);
            Assert.InRange(comp.Escorts, 2, 4);
            Assert.Equal(40f * comp.Transports, ConvoyRules.CargoCapacity(comp), 2);
        }
    }

    // 12. Determinism under shuffled input order.
    [Fact]
    public void Determinism_ShuffleAndTwoRuns_SameHashAndMetrics()
    {
        StrategyState a = NewState();
        StrategyState b = NewState();
        a.Tuning.PirateRaidChanceInPirateRegion = 0.01f;
        b.Tuning.PirateRaidChanceInPirateRegion = 0.01f;
        b.Stations.Reverse();
        b.Fleets.Reverse();
        b.Convoys.Reverse();
        foreach (FleetRecord f in b.Fleets) f.Ships.Reverse();
        foreach (ConvoyRecord c in b.Convoys) c.Ships.Reverse();
        b.Events.Reverse();
        StrategyTickContext ca = Ctx();
        StrategyTickContext cb = Ctx();
        for (int t = 0; t < 300; t++)
        {
            StrategySim.Tick(a, ca);
            StrategySim.Tick(b, cb);
        }
        Assert.Equal(StrategyHash.Compute(a), StrategyHash.Compute(b));
        Assert.Equal(a.Economy.ConvoysRobbed, b.Economy.ConvoysRobbed);
        Assert.Equal(a.Economy.ConvoyCargoLost, b.Economy.ConvoyCargoLost);
        Assert.Equal(a.Economy.ConvoysRerouted, b.Economy.ConvoysRerouted);
        Assert.Equal(a.Economy.ConvoysAborted, b.Economy.ConvoysAborted);
    }

    // 13. Schema v6 without bump: 8.2 save without 8.3 fields loads; negative validations.
    [Fact]
    public void SchemaV6_8_2SaveWithoutNewFields_Loads_AndNegatives()
    {
        GlobalWarSaveState save = NewMain();
        JsonObject root = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(save))!;
        JsonObject econ = root["strategy"]!["economy"]!.AsObject();
        foreach (string key in new[] { "convoysRobbed", "convoyCargoLost", "convoysBuilt", "convoyResponses", "convoysRerouted", "convoysAborted", "convoyOrders", "nextConvoyOrderId" })
        {
            econ.Remove(key);
        }
        JsonArray fleets = root["strategy"]!["fleets"]!.AsArray();
        foreach (JsonNode? f in fleets) f!.AsObject().Remove("convoyResponseUntilTick");
        JsonArray convoys = root["strategy"]!["convoys"]!.AsArray();
        foreach (JsonNode? c in convoys)
        {
            JsonObject co = c!.AsObject();
            foreach (string key in new[] { "route", "routeIndex", "aborted", "nextRouteCheckTick", "lastAbortedToStationId", "abortedToUntilTick", "tripCost" })
            {
                co.Remove(key);
            }
        }
        root["schemaVersion"] = 6;
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out int original);
        Assert.Equal(6, original);
        StrategyState ls = loaded.Strategy!;
        Assert.Equal(0, ls.Economy.ConvoysRobbed);
        Assert.Empty(ls.Economy.ConvoyOrders);
        Assert.Equal(1, ls.Economy.NextConvoyOrderId);
        Assert.Empty(ls.Convoys[0].Route);
        Assert.Equal(0, ls.Convoys[0].RouteIndex);
        Assert.Equal(0, ls.Convoys[0].TripCost);
        Assert.Equal(0, ls.Fleets[0].ConvoyResponseUntilTick);
        Assert.Empty(GlobalWarStateRules.ValidateState(loaded));

        // Negatives.
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Economy.ConvoysRobbed = -1)), e => e.Contains("convoysRobbed"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Economy.ConvoyCargoLost = float.NaN)), e => e.Contains("convoyCargoLost"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Economy.ConvoysBuilt = -2)), e => e.Contains("convoysBuilt"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Economy.ConvoyResponses = -1)), e => e.Contains("convoyResponses"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Economy.ConvoysRerouted = -1)), e => e.Contains("convoysRerouted"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Economy.ConvoysAborted = -1)), e => e.Contains("convoysAborted"));

        StationRecord ownYard = save.Strategy!.Stations.First(s => s.FactionId == 0 && s.Kind == StrategicPointKind.Shipyard && s.DestroyedAtTick == 0);
        StationRecord nonYard = save.Strategy.Stations.First(s => s.FactionId == 0 && s.Kind != StrategicPointKind.Shipyard && s.DestroyedAtTick == 0);
        ConvoyOrderRecord Order(StationRecord st, int id = 1, Action<ConvoyOrderRecord>? mutate = null)
        {
            var o = new ConvoyOrderRecord { Id = id, StationId = st.Id, FactionId = 0, Kind = ConvoyKind.Trade, Transports = 2, Escorts = 2, StartTick = 10, ReadyTick = 610 };
            mutate?.Invoke(o);
            return o;
        }
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Economy.ConvoyOrders.Add(new ConvoyOrderRecord { Id = 1, StationId = 999999, FactionId = 0, Kind = ConvoyKind.Trade, Transports = 2, Escorts = 2, StartTick = 10, ReadyTick = 610 }); s.Economy.NextConvoyOrderId = 2; })), e => e.Contains("unknown stationId"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Economy.ConvoyOrders.Add(Order(nonYard)); s.Economy.NextConvoyOrderId = 2; })), e => e.Contains("not a shipyard"));
        StationRecord foreignYard = save.Strategy.Stations.First(s => s.FactionId != 0 && s.Kind == StrategicPointKind.Shipyard && s.DestroyedAtTick == 0);
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Economy.ConvoyOrders.Add(Order(foreignYard)); s.Economy.NextConvoyOrderId = 2; })), e => e.Contains("station faction"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Economy.ConvoyOrders.Add(Order(ownYard, 1, o => o.FactionId = 4)); s.Economy.NextConvoyOrderId = 2; })), e => e.Contains("invalid factionId"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Economy.ConvoyOrders.Add(Order(ownYard, 1, o => o.Transports = 1)); s.Economy.NextConvoyOrderId = 2; })), e => e.Contains("transports out of range"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Economy.ConvoyOrders.Add(Order(ownYard, 1, o => o.Escorts = 5)); s.Economy.NextConvoyOrderId = 2; })), e => e.Contains("escorts out of range"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Economy.ConvoyOrders.Add(Order(ownYard, 1, o => o.ReadyTick = 5)); s.Economy.NextConvoyOrderId = 2; })), e => e.Contains("readyTick before startTick"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Economy.ConvoyOrders.Add(Order(ownYard, 2)); s.Economy.ConvoyOrders.Add(Order(ownYard, 1)); s.Economy.NextConvoyOrderId = 3; })), e => e.Contains("not strictly sorted"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Economy.ConvoyOrders.Add(Order(ownYard, 5)); s.Economy.NextConvoyOrderId = 5; })), e => e.Contains("nextConvoyOrderId"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Economy.ConvoyOrders.Add(null!))), e => e.Contains("convoyOrders[0] is null"));

        // Route invariants.
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].Route = null!)), e => e.Contains(".route is null"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].Route = new List<int> { s.Convoys[1].FromStationId, s.Convoys[1].FromStationId, s.Convoys[0].ToStationId })), e => e.Contains("route too long"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].Route = new List<int> { 999999, s.Convoys[0].ToStationId })), e => e.Contains("route unknown station"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].Route = new List<int> { s.Convoys[0].ToStationId, s.Convoys[0].ToStationId })), e => e.Contains("route duplicate station"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].Route = new List<int> { s.Stations.First(st => st.Id != s.Convoys[0].ToStationId).Id })), e => e.Contains("route must end at toStationId"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Convoys[0].Route = new List<int> { s.Convoys[0].ToStationId }; s.Convoys[0].RouteIndex = 5; })), e => e.Contains("routeIndex out of range"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Convoys[0].Route = new List<int>(); s.Convoys[0].RouteIndex = 1; })), e => e.Contains("routeIndex must be 0"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].NextRouteCheckTick = -1)), e => e.Contains("nextRouteCheckTick"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].AbortedToUntilTick = -1)), e => e.Contains("abortedToUntilTick"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].LastAbortedToStationId = 999999)), e => e.Contains("lastAbortedToStationId"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].TripCost = -1f)), e => e.Contains("tripCost"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].TripCost = float.NaN)), e => e.Contains("tripCost"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { s.Convoys[0].State = ConvoyState.EnRoute; s.Convoys[0].Aborted = true; })), e => e.Contains("aborted set outside Returning"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Fleets[0].ConvoyResponseUntilTick = -5)), e => e.Contains("convoyResponseUntilTick"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Convoys[0].Cargo["cheese"] = 1f)), e => e.Contains("cargo has unknown resource"));

        // Tuning ranges.
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.ConvoyMinTransports = 0)), e => e.Contains("convoy transports range invalid"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.ConvoyMaxEscorts = 0)), e => e.Contains("convoy escorts range invalid"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.ConvoyMaxRouteHops = 5)), e => e.Contains("convoyMaxRouteHops invalid"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.PirateRaidChanceElsewhere = 2f)), e => e.Contains("pirateRaidChanceElsewhere invalid"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.ConvoyOrderTicks = 0)), e => e.Contains("convoyOrderTicks"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.RouteThreatRadiusMeters = 0f)), e => e.Contains("routeThreatRadiusMeters"));
    }

    private static GlobalWarSaveState Mutate(Action<StrategyState> action)
    {
        GlobalWarSaveState s = NewMain();
        action(s.Strategy!);
        return s;
    }

    // 14. Clone deep copies route/orders/counters/tuning; NormalizeStage8 backfills only invalid values.
    [Fact]
    public void CloneForSave_DeepCopies_AndNormalizeStage8()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        StationRecord yard = s.Stations.First(st => st.FactionId == 0 && st.Kind == StrategicPointKind.Shipyard && st.DestroyedAtTick == 0);
        ConvoyRecord c = s.Convoys[0];
        c.Route = new List<int> { c.ToStationId };
        c.RouteIndex = 0;
        c.State = ConvoyState.Returning;
        c.Aborted = true;
        c.NextRouteCheckTick = 777;
        c.LastAbortedToStationId = s.Stations[1].Id;
        c.AbortedToUntilTick = 888;
        c.TripCost = 12.5f;
        s.Fleets[0].ConvoyResponseUntilTick = 1234;
        s.Economy.ConvoysRobbed = 3;
        s.Economy.ConvoyCargoLost = 4.5f;
        s.Economy.ConvoysBuilt = 2;
        s.Economy.ConvoyResponses = 1;
        s.Economy.ConvoysRerouted = 5;
        s.Economy.ConvoysAborted = 6;
        s.Economy.NextConvoyOrderId = 9;
        s.Economy.ConvoyOrders.Add(new ConvoyOrderRecord { Id = 8, StationId = yard.Id, FactionId = 0, Kind = ConvoyKind.Trade, Transports = 3, Escorts = 2, StartTick = 10, ReadyTick = 610 });
        StrategyState clone = s.CloneForSave();
        Assert.Equal(StrategyHash.Compute(s), StrategyHash.Compute(clone));
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
        // Mutating the clone must not touch the original.
        clone.Fleets[0].ConvoyResponseUntilTick = 0;
        clone.Economy.ConvoysRobbed = 0;
        clone.Economy.ConvoyCargoLost = 0f;
        clone.Economy.ConvoyOrders[0].Transports = 4;
        clone.Convoys[0].TripCost = 0f;
        clone.Convoys[0].AbortedToUntilTick = 0;
        clone.Convoys[0].Route.Clear();
        clone.Tuning.ConvoyMinPerFaction = 99;
        clone.Tuning.PirateRaidChanceInPirateRegion = 0f;
        Assert.Equal(1234, s.Fleets[0].ConvoyResponseUntilTick);
        Assert.Equal(3, s.Economy.ConvoysRobbed);
        Assert.Equal(4.5f, s.Economy.ConvoyCargoLost);
        Assert.Equal(3, s.Economy.ConvoyOrders[0].Transports);
        Assert.Equal(12.5f, c.TripCost);
        Assert.Equal(888, c.AbortedToUntilTick);
        Assert.Single(c.Route);
        Assert.Equal(c.ToStationId, c.Route[0]);
        Assert.NotSame(c.Route, clone.Convoys[0].Route);
        Assert.Equal(36, s.Tuning.ConvoyMinPerFaction);
        Assert.True(s.Tuning.PirateRaidChanceInPirateRegion > 0f);

        // ValidateTuning / NormalizeStage8: invalid values reset to defaults; legal zero preserved.
        StrategyTuning t = s.Tuning;
        t.ConvoyMinTransports = 0;
        t.ConvoyMaxRouteHops = 9;
        t.PirateRaidChanceInPirateRegion = float.NaN;
        t.ConvoyRespondersMax = -1;
        t.ConvoyFuelPerShipPerTrip = -5f;
        t.PirateRaidChanceElsewhere = 0f;
        t.ConvoyResponseHoldTicks = 0;
        t.ConvoyMinPerFaction = 0;
        t.ConvoyOrderTicks = 0;
        GlobalWarStateMigrations.NormalizeStage8(s, World.Value);
        Assert.Equal(2, t.ConvoyMinTransports);
        Assert.Equal(4, t.ConvoyMaxTransports);
        Assert.Equal(2, t.ConvoyMaxRouteHops);
        Assert.Equal(new StrategyTuning().PirateRaidChanceInPirateRegion, t.PirateRaidChanceInPirateRegion);
        Assert.Equal(new StrategyTuning().ConvoyRespondersMax, t.ConvoyRespondersMax);
        Assert.Equal(new StrategyTuning().ConvoyFuelPerShipPerTrip, t.ConvoyFuelPerShipPerTrip);
        Assert.Equal(new StrategyTuning().ConvoyOrderTicks, t.ConvoyOrderTicks);
        Assert.Equal(0f, t.PirateRaidChanceElsewhere);
        Assert.Equal(0, t.ConvoyResponseHoldTicks);
        Assert.Equal(0, t.ConvoyMinPerFaction);
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
    }

    // 15. Station loss: hubs stripped from Route, retargeted To clears Route; dead From recovers;
    //     no living stations -> convoy removed with Lost; pinned keeps O-8 early return.
    [Fact]
    public void StationLoss_RetargetsAndCleansRoute_DeadEndpoints()
    {
        StrategyState state = NewState();
        state.Events.Clear();
        state.Tuning.PirateRaidChanceInPirateRegion = 0f;
        state.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord convoy = TradeA(state);
        List<StationRecord> own = state.Stations.Where(s => s.FactionId == 0 && s.Kind == StrategicPointKind.Shipyard && s.DestroyedAtTick == 0).OrderBy(s => s.Id).ToList();
        StationRecord hub = own.First(s => s.Id != convoy.FromStationId && s.Id != convoy.ToStationId);
        convoy.State = ConvoyState.EnRoute;
        convoy.Route = new List<int> { hub.Id, convoy.ToStationId };
        convoy.RouteIndex = 0;
        StrategySim.MarkStationDestroyedByShip(state, World.Value, hub, 1, 10);
        Assert.DoesNotContain(hub.Id, convoy.Route);
        Assert.Equal(convoy.ToStationId, convoy.Route[^1]);

        StationRecord oldTo = state.Stations.Single(s => s.Id == convoy.ToStationId);
        convoy.Route = new List<int>();
        StrategySim.MarkStationDestroyedByShip(state, World.Value, oldTo, 1, 11);
        Assert.NotEqual(oldTo.Id, convoy.ToStationId);
        Assert.Empty(convoy.Route);
        Assert.Equal(0, convoy.RouteIndex);

        // Dead/foreign From on a Returning convoy -> retargeted to a living station.
        ConvoyRecord ret = state.Convoys.First(c => c.FactionId == 0 && c.Id != convoy.Id && c.Kind == ConvoyKind.Trade);
        StationRecord deadFrom = state.Stations.Single(s => s.Id == ret.FromStationId);
        ret.State = ConvoyState.Returning;
        ret.Aborted = true;
        ret.Cargo[ResourceKind.Iron] = 10f;
        StrategySim.MarkStationDestroyedByShip(state, World.Value, deadFrom, 1, 12);
        Assert.NotEqual(deadFrom.Id, ret.FromStationId);
        Assert.Equal(0, state.Stations.Single(s => s.Id == ret.FromStationId).DestroyedAtTick);

        // Pinned convoy with a dead endpoint keeps the O-8 early return (no removal).
        ConvoyRecord pinned = state.Convoys.First(c => c.FactionId == 0 && c.Kind == ConvoyKind.Trade && c.Id != convoy.Id && c.Id != ret.Id);
        pinned.Ships[0].IsPinned = true;
        pinned.State = ConvoyState.Returning;
        StationRecord deadPinnedFrom = state.Stations.Single(s => s.Id == pinned.FromStationId);
        deadPinnedFrom.DestroyedAtTick = 50;
        StrategySim.Tick(state, Ctx());
        Assert.Contains(state.Convoys, c => c.Id == pinned.Id);

        // No living station of the faction: non-pinned convoy is removed with Lost + ConvoyRaided cause=no-endpoints.
        StrategyState empty = NewState();
        empty.Fleets.Clear();
        empty.Events.Clear();
        empty.Tuning.PirateRaidChanceInPirateRegion = 0f;
        empty.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord doomed = TradeA(empty);
        foreach (StationRecord s in empty.Stations.Where(s => s.FactionId == 0).ToList())
        {
            s.DestroyedAtTick = 30;
            s.Health = 0f;
        }
        doomed.State = ConvoyState.EnRoute;
        doomed.Cargo.Clear();
        doomed.Cargo[ResourceKind.Iron] = 12f;
        float lostBefore = empty.Economy.Stats[ResourceKind.Iron].Lost;
        StrategySim.Tick(empty, Ctx());
        Assert.DoesNotContain(empty.Convoys, c => c.Id == doomed.Id);
        Assert.True(empty.Economy.Stats[ResourceKind.Iron].Lost >= lostBefore + 12f - 0.01f);
        Assert.Contains(empty.Events, e => e.Kind == StrategyEventKind.ConvoyRaided && e.Summary.Contains("id=" + doomed.Id) && e.Summary.Contains("cause=no-endpoints"));
    }

    // 16. Capitulated faction: no convoy orders; flagship-level order flow still works for living sides.
    [Fact]
    public void Capitulation_SkipsConvoyOrders()
    {
        StrategyState state = NewState();
        state.Convoys.RemoveAll(c => c.FactionId == 0);
        foreach (StationRecord st in state.Stations.Where(s => s.FactionId == 0)) FillAll(st, 5000f);
        state.War = new WarState { CoalitionACapitulated = true };
        ConvoyCycle.TryOrderConvoys(state, Ctx(), Index(state), 120, state.Tuning);
        Assert.DoesNotContain(state.Economy.ConvoyOrders, o => o.FactionId == 0);
        // Lifting capitulation (fresh state) allows an order for the same situation.
        StrategyState free = NewState();
        free.Convoys.RemoveAll(c => c.FactionId == 0);
        foreach (StationRecord st in free.Stations.Where(s => s.FactionId == 0)) FillAll(st, 5000f);
        ConvoyCycle.TryOrderConvoys(free, Ctx(), Index(free), 120, free.Tuning);
        Assert.Contains(free.Economy.ConvoyOrders, o => o.FactionId == 0);
    }

    // Post-code bughunt fixes: threatened destination is not kept, dead hub reroutes, pinned keeps run,
    // dead From during Loading does not load remotely, dead To during Unloading aborts, mining first trip fuel.
    [Fact]
    public void PostBughunt_DeadHubReroute_ThreatenedDest_RemoteLoadGuards_Pinned_AndMiningFirstTrip()
    {
        // PlanTrip must not keep an existing destination that is threatened (Q81).
        var mini = new StrategyState { Seed = Seed, Tick = 100 };
        StationRecord sFrom = Station(1, 0, 0f, 0f);
        StationRecord sAlt = Station(2, 0, 50_000f, 0f);
        StationRecord sTo = Station(3, 0, 100_000f, 0f);
        mini.Stations.AddRange(new[] { sFrom, sAlt, sTo });
        mini.Fleets.Add(PirateFleet(1, sTo.Position.X + 2000f, 0f));
        var miniConvoy = new ConvoyRecord { Id = 10, FactionId = 0, Kind = ConvoyKind.Trade, FromStationId = sFrom.Id, ToStationId = sTo.Id, State = ConvoyState.Loading, Position = sFrom.Position, Route = new List<int>(), RouteIndex = 0 };
        Assert.True(ConvoyRoutes.PlanTrip(mini, Index(mini), miniConvoy, Ctx(), 100, mini.Tuning));
        Assert.NotEqual(sTo.Id, miniConvoy.ToStationId);
        Assert.Equal(sAlt.Id, miniConvoy.ToStationId);

        // Dead intermediate hub in EnRoute: reroute immediately instead of aborting; pinned convoy is left alone.
        StrategyState st = NewState();
        st.Fleets.Clear();
        st.Events.Clear();
        st.Tuning.PirateRaidChanceInPirateRegion = 0f;
        st.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord c = TradeA(st);
        List<StationRecord> own = st.Stations.Where(s => s.FactionId == 0 && s.Kind == StrategicPointKind.Shipyard && s.DestroyedAtTick == 0).OrderBy(s => s.Id).ToList();
        StationRecord hub = own.First(s => s.Id != c.FromStationId && s.Id != c.ToStationId);
        int rerouted0 = st.Economy.ConvoysRerouted;
        int aborted0 = st.Economy.ConvoysAborted;
        c.State = ConvoyState.EnRoute;
        c.StateTicks = 0;
        c.Position = st.Stations.Single(s => s.Id == c.FromStationId).Position;
        c.Route = new List<int> { hub.Id, c.ToStationId };
        c.RouteIndex = 0;
        c.NextRouteCheckTick = 999999;
        hub.DestroyedAtTick = 20;
        hub.Health = 0f;
        StrategySim.Tick(st, Ctx());
        Assert.False(c.Aborted);
        Assert.Equal(ConvoyState.EnRoute, c.State);
        Assert.Equal(rerouted0 + 1, st.Economy.ConvoysRerouted);
        Assert.Equal(aborted0, st.Economy.ConvoysAborted);
        Assert.DoesNotContain(hub.Id, c.Route);

        StrategyState pin = NewState();
        pin.Fleets.Clear();
        pin.Events.Clear();
        pin.Tuning.PirateRaidChanceInPirateRegion = 0f;
        pin.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord pc = TradeA(pin);
        List<StationRecord> ownPin = pin.Stations.Where(s => s.FactionId == 0 && s.Kind == StrategicPointKind.Shipyard && s.DestroyedAtTick == 0).OrderBy(s => s.Id).ToList();
        StationRecord pinHub = ownPin.First(s => s.Id != pc.FromStationId && s.Id != pc.ToStationId);
        pc.Ships[0].IsPinned = true;
        pc.State = ConvoyState.EnRoute;
        pc.StateTicks = 0;
        pc.Route = new List<int> { pinHub.Id, pc.ToStationId };
        pc.RouteIndex = 0;
        pinHub.DestroyedAtTick = 20;
        pinHub.Health = 0f;
        int pinRerouted = pin.Economy.ConvoysRerouted;
        int pinAborted = pin.Economy.ConvoysAborted;
        StrategySim.Tick(pin, Ctx());
        Assert.False(pc.Aborted);
        Assert.Equal(ConvoyState.EnRoute, pc.State);
        Assert.Equal(pinRerouted, pin.Economy.ConvoysRerouted);
        Assert.Equal(pinAborted, pin.Economy.ConvoysAborted);

        // Dead From during Loading: move to the surviving home, never load remotely there.
        StrategyState load = NewState();
        load.Fleets.Clear();
        load.Events.Clear();
        load.Tuning.PirateRaidChanceInPirateRegion = 0f;
        load.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord lc = TradeA(load);
        load.Convoys.RemoveAll(x => x.FactionId == 0 && x.Id != lc.Id);
        StationRecord deadFrom = load.Stations.Single(s => s.Id == lc.FromStationId);
        lc.State = ConvoyState.Loading;
        lc.StateTicks = StrategyConstants.LoadTicks - 1;
        lc.Position = deadFrom.Position;
        lc.Cargo.Clear();
        deadFrom.DestroyedAtTick = 20;
        deadFrom.Health = 0f;
        float costBefore = load.Economy.TradeCost.TryGetValue(0, out float c0) ? c0 : 0f;
        StrategySim.Tick(load, Ctx());
        Assert.Equal(ConvoyState.Returning, lc.State);
        Assert.NotEqual(deadFrom.Id, lc.FromStationId);
        Assert.Empty(lc.Cargo);
        Assert.Equal(costBefore, load.Economy.TradeCost.TryGetValue(0, out float c1) ? c1 : 0f, 3);

        // Dead To during Unloading: abort (no remote unload), cargo stays until return.
        StrategyState unl = NewState();
        unl.Fleets.Clear();
        unl.Events.Clear();
        unl.Tuning.PirateRaidChanceInPirateRegion = 0f;
        unl.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord uc = TradeA(unl);
        StationRecord deadTo = unl.Stations.Single(s => s.Id == uc.ToStationId);
        uc.State = ConvoyState.Unloading;
        uc.StateTicks = StrategyConstants.UnloadTicks - 1;
        uc.Position = deadTo.Position;
        uc.Cargo.Clear();
        uc.Cargo[ResourceKind.Iron] = 10f;
        uc.TripCost = 5f;
        deadTo.DestroyedAtTick = 20;
        deadTo.Health = 0f;
        int abortedBefore = unl.Economy.ConvoysAborted;
        StrategySim.Tick(unl, Ctx());
        Assert.Equal(ConvoyState.Returning, uc.State);
        Assert.True(uc.Aborted);
        Assert.Equal(abortedBefore + 1, unl.Economy.ConvoysAborted);
        Assert.Equal(10f, uc.Cargo[ResourceKind.Iron]);

        // Mining first trip leaves home: fuel/supplies charged once.
        StrategyState mine = NewState();
        mine.Fleets.Clear();
        mine.Events.Clear();
        mine.Tuning.PirateRaidChanceInPirateRegion = 0f;
        mine.Tuning.PirateRaidChanceElsewhere = 0f;
        ConvoyRecord mc = mine.Convoys.First(x => x.FactionId == 0 && x.Kind == ConvoyKind.Mining);
        mine.Convoys.RemoveAll(x => x.Id != mc.Id);
        mine.Tuning.ShipyardOrderIntervalTicks = 1000;
        StationRecord home = mine.Stations.Single(s => s.Id == mc.FromStationId);
        FillAll(home, 5000f);
        float fuelConsumedBefore = mine.Economy.Stats[ResourceKind.Fuel].Consumed;
        StrategySim.Tick(mine, Ctx());
        Assert.Equal(1, mc.StateTicks);
        float fuelConsumedFirst = mine.Economy.Stats[ResourceKind.Fuel].Consumed - fuelConsumedBefore;
        Assert.Equal(0.1f * mc.Ships.Count, fuelConsumedFirst, 2);
        StrategySim.Tick(mine, Ctx());
        Assert.Equal(fuelConsumedFirst, mine.Economy.Stats[ResourceKind.Fuel].Consumed - fuelConsumedBefore, 3);

        // Destroyed convoy (0 ships) is never robbed again by a battle roll.
        StrategyState v = NewState();
        ConvoyRecord ghost = new ConvoyRecord { Id = 777, FactionId = 0, Kind = ConvoyKind.Trade, Ships = new List<ShipRecord>(), Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal) { [ResourceKind.Iron] = 5f } };
        v.Tuning.PirateBattleRobberyChanceWin = 1f;
        int robbedBefore = v.Economy.ConvoysRobbed;
        Assert.False(ConvoyRaidRules.RollBattleRobbery(v, ghost, 1, piratesWon: true, 100, v.Tuning, null));
        Assert.Equal(robbedBefore, v.Economy.ConvoysRobbed);
        Assert.Equal(5f, ghost.Cargo[ResourceKind.Iron]);
    }
}
