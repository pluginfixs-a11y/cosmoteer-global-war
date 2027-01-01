using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using GlobalWar;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Stations;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 8.2 (iteration 028): production cycle (mine -> smelt/factories -> shipyard -> ship -> loss ->
/// salvage), station destroy/insurance/rebuild, shipyard cap/order completion, AutoBattle LostShips,
/// trade valuation/metrics, money rules, schema v6 backward compatibility and determinism.
/// </summary>
public class Stage82Tests
{
    private const ulong Seed = 123456789UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static StrategyState NewState() => StrategyInitializer.Create(Seed, Radius, World.Value);
    private static StrategyTickContext Ctx() => new StrategyTickContext { World = World.Value };
    private static GlobalWarSaveState NewMain() => GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);

    private static void FillAll(StationRecord station, float amount)
    {
        foreach (string key in ResourceCatalog.Ids) station.Inventory[key] = amount;
    }

    [Fact]
    public void Cycle_MineSmeltFactoryShipyardShipLossSalvage()
    {
        StrategyState state = NewState();
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0 && s.Kind == StrategicPointKind.Shipyard);
        FillAll(station, 100f);
        station.Inventory[ResourceKind.Ore] = 10f;
        long tick = 0;

        // ore -> iron (smelt), supplies (iron -> supplies), ammo (supplies + copper -> ammo)
        SortedDictionary<string, float> smelt = EconomyRules.ApplyRecipe(state, station, EconomyRules.Recipes.Single(r => r.Id == "smelt"), 100, state.Tuning);
        Assert.Equal(2f, smelt[ResourceKind.Iron]);
        Assert.Equal(8f, station.Inventory[ResourceKind.Ore]);
        Assert.Equal(2f, state.Economy.Stats[ResourceKind.Ore].Consumed);
        Assert.Equal(2f, state.Economy.Stats[ResourceKind.Iron].Produced);

        // Shipyard order -> complete -> new fleet/ship; consumed all cost resources.
        Assert.True(EconomyRules.TryPlaceOrder(state, station, "Falconet", ShipRole.Combat, ShipClass.Small, 10, state.Tuning, out string err), err);
        int fleetsBefore = state.Fleets.Count;
        EconomyCycle.CompleteOrders(state, state.Stations.ToDictionary(s => s.Id), 610, state.Tuning);
        Assert.Equal(fleetsBefore + 1, state.Fleets.Count);
        Assert.Equal(1, state.Economy.ShipsBuilt);
        FleetRecord built = state.Fleets.Single(f => f.Ships.Count == 1 && f.Ships[0].BlueprintId == "Falconet" && f.Ships[0].Id > 0 && f.State == FleetState.Patrol && f.Kind == FleetKind.Small);
        ShipRecord ship = built.Ships[0];
        Assert.True(state.Economy.Stats[ResourceKind.Gold].Consumed >= 2f);
        Assert.True(state.Economy.Stats[ResourceKind.Hyperium].Consumed >= 0.5f);
        Assert.True(state.Economy.Stats[ResourceKind.Ammo].Consumed >= 2f);
        Assert.True(state.Economy.Stats[ResourceKind.Fuel].Consumed >= 2f);

        // Loss -> 8.7: 40% goes into a wreck at the loss position, the rest is lost immediately; after
        // WreckSalvageDelayTicks the nearest living station salvages it (recycled into its stock).
        ship.Position = station.Position;
        built.Position = station.Position;
        Assert.True(StrategySim.NotifyShipLost(state, ship.Id, 700, station.Position));
        Assert.Single(state.Wrecks!);
        Assert.Equal(WreckKind.Ship, state.Wrecks![0].Kind);
        Assert.True(state.Economy.Stats[ResourceKind.Iron].Lost > 0f);
        Assert.Equal(0f, state.Economy.Stats[ResourceKind.Iron].Recycled);
        WreckRules.Tick(state, 700 + state.Tuning.WreckSalvageDelayTicks, state.Tuning);
        Assert.Empty(state.Wrecks!);
        Assert.True(state.Economy.Stats[ResourceKind.Iron].Recycled > 0f);
        Assert.Equal(1, state.Economy.WrecksCreated);
        Assert.Equal(1, state.Economy.WrecksSalvaged);
        Assert.DoesNotContain(state.Fleets, f => f.Id == built.Id);
        tick++;
        Assert.True(tick > 0);
    }

    [Fact]
    public void StationDestroy_LosesAndInsuresStock_RebuildReturnsShare()
    {
        StrategyState state = NewState();
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        FillAll(station, 100f);
        state.Tick = 50;
        float ironBefore = station.Inventory[ResourceKind.Iron];
        StrategySim.MarkStationDestroyedByShip(state, World.Value, station, StrategyFactions.CoalitionB, 50);
        Assert.Equal(1, station.DestroyedAtTick > 0 ? 1 : 0);
        Assert.Empty(station.Inventory);
        Assert.NotNull(station.InsuranceInventory);
        Assert.Equal(50f, station.InsuranceInventory![ResourceKind.Iron]);
        // 8.7: 25% of the lost 50 goes into the station wreck (12.5), the rest (37.5) is lost immediately.
        Assert.Equal(37.5f, state.Economy.Stats[ResourceKind.Iron].Lost);
        Assert.Single(state.Wrecks!);
        Assert.Equal(WreckKind.Station, state.Wrecks![0].Kind);
        Assert.Equal(12.5f, state.Wrecks[0].Cargo[ResourceKind.Iron]);
        // Second destroy call is idempotent: no duplicate loss/insurance/wreck.
        StrategySim.MarkStationDestroyedByShip(state, World.Value, station, StrategyFactions.CoalitionB, 55);
        Assert.Equal(37.5f, state.Economy.Stats[ResourceKind.Iron].Lost);
        Assert.Single(state.Wrecks!);

        // Rebuild after StationRebuildTicks (3 h): new stock + 30% of the insurance returned (recycled).
        station.DestroyedAtTick = 1;
        state.Tick = 10800;
        float recycledBefore = state.Economy.Stats[ResourceKind.Iron].Recycled;
        StrategySim.Tick(state, Ctx());
        Assert.Equal(0, station.DestroyedAtTick);
        Assert.Null(station.InsuranceInventory);
        Assert.True(state.Economy.Stats[ResourceKind.Iron].Recycled >= recycledBefore + 15f - 0.001f);
        Assert.Equal(1000f + 15f, station.Inventory[ResourceKind.Iron]);
        Assert.True(ironBefore > 0f);
    }

    [Fact]
    public void Shipyard_CapCountsActiveOrders_AndBuildsAtMostLimitPerFaction()
    {
        StrategyState state = NewState();
        foreach (StationRecord station in state.Stations)
        {
            if (station.Kind == StrategicPointKind.Shipyard && (station.FactionId == 0 || station.FactionId == 1))
            {
                FillAll(station, 5000f);
            }
        }
        int shipyards = state.Stations.Count(s => s.Kind == StrategicPointKind.Shipyard && (s.FactionId == 0 || s.FactionId == 1));
        Assert.True(shipyards > 12, "world must have enough shipyard stations to exercise the cap");
        int cap = state.Tuning.ShipyardMaxNewShipsPerFaction;
        for (int i = 0; i < 700; i++) StrategySim.Tick(state, Ctx());
        foreach (int faction in new[] { 0, 1 })
        {
            int active = state.Economy.ShipOrders.Count(o => o.FactionId == faction);
            state.Economy.ShipyardBuiltByFaction.TryGetValue(faction, out int built);
            Assert.True(active + built <= cap, "faction " + faction + " orders+built=" + (active + built) + " > " + cap);
        }
        Assert.True(state.Economy.ShipsBuilt >= 1, "shipyards must complete at least one ship");
        Assert.True(state.Economy.ShipyardSpend.Values.Sum() > 0f);
        Assert.True(state.Economy.Stats[ResourceKind.Gold].Consumed > 0f);
        Assert.Empty(GlobalWarStateRules.ValidateState(NewMain())); // rules table still sane
    }

    [Fact]
    public void AutoBattleLostShips_AreSalvagedWithoutNewEvents()
    {
        StrategyState state = NewState();
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        FillAll(station, 100f);
        var a = new List<ShipRecord>
        {
            new ShipRecord { Id = 1, BlueprintId = "Falconet", Role = ShipRole.Combat, Class = ShipClass.Small, FactionId = 0, HealthFraction = 1f, Supplies = 100f, Ammo = 100f, Fuel = 100f, Position = station.Position },
            new ShipRecord { Id = 2, BlueprintId = "Falconet", Role = ShipRole.Combat, Class = ShipClass.Small, FactionId = 0, HealthFraction = 1f, Supplies = 100f, Ammo = 100f, Fuel = 100f, Position = station.Position },
            new ShipRecord { Id = 3, BlueprintId = "Falconet", Role = ShipRole.Combat, Class = ShipClass.Small, FactionId = 0, HealthFraction = 1f, Supplies = 100f, Ammo = 100f, Fuel = 100f, Position = station.Position }
        };
        var b = new List<ShipRecord>
        {
            new ShipRecord { Id = 4, BlueprintId = "Glimmer", Role = ShipRole.Combat, Class = ShipClass.Small, FactionId = 1, HealthFraction = 0.2f, Supplies = 10f, Ammo = 10f, Fuel = 10f, Position = station.Position }
        };
        AutoBattleResult result = AutoBattle.Resolve(a, 0, b, 1, state.Seed, 10, 1, 2);
        Assert.NotEmpty(result.LostShips);
        Assert.Equal(result.LostA + result.LostB, result.LostShips.Count);
        int eventsBefore = state.Events.Count;
        EconomyCycle.RecordBattleLosses(state, result.LostShips, state.Tuning);
        Assert.Equal(eventsBefore, state.Events.Count);
        Assert.True(state.Economy.Stats.Values.Sum(f => f.Lost) > 0f);
        Assert.Equal(0f, state.Economy.Stats.Values.Sum(f => f.Recycled));
        Assert.NotEmpty(state.Wrecks!);
        WreckRules.Tick(state, state.Tuning.WreckSalvageDelayTicks, state.Tuning);
        Assert.True(state.Economy.Stats.Values.Sum(f => f.Recycled) > 0f);
    }

    [Fact]
    public void ShipLoss_NoLivingStation_AllLost_AndNearestStationTieBreaksById()
    {
        StrategyState state = NewState();
        StationRecord near = state.Stations.First(s => s.FactionId == 0 && s.DestroyedAtTick == 0);
        FillAll(near, 100f);
        // Pick two stations at the same custom position: nearest must be the smaller Id.
        StationRecord s1 = state.Stations.OrderBy(s => s.Id).First(s => s.FactionId == 1 && s.DestroyedAtTick == 0);
        StationRecord s2 = state.Stations.OrderBy(s => s.Id).Last(s => s.FactionId == 1 && s.DestroyedAtTick == 0);
        WorldVector2 spot = new WorldVector2(0f, 0f);
        s1.Position = spot;
        s2.Position = spot;
        if (s2.Id < s1.Id) (s1, s2) = (s2, s1);
        foreach (StationRecord st in state.Stations)
        {
            if (st != s1 && st != s2) st.Position = new WorldVector2(100f, 0f);
        }
        // Make sure s1 is the only living station at the spot.
        var ship = new ShipRecord { Id = 50, Class = ShipClass.Small, Role = ShipRole.Combat, FactionId = 0, Position = spot, HealthFraction = 1f };
        SortedDictionary<string, float> before1 = new SortedDictionary<string, float>(s1.Inventory);
        EconomyCycle.RecordShipLosses(state, new[] { ship }, state.Tuning);
        Assert.Single(state.Wrecks!);
        WreckRules.Tick(state, state.Tuning.WreckSalvageDelayTicks, state.Tuning);
        Assert.True(s1.Inventory[ResourceKind.Iron] > before1[ResourceKind.Iron] || s1.Inventory.Values.Sum() > before1.Values.Sum());

        // No living station -> wreck is never salvaged; after lifetime it expires into Lost (nothing recycled).
        StrategyState dead = NewState();
        foreach (StationRecord st in dead.Stations) st.DestroyedAtTick = 10;
        dead.Tick = 100;
        float recycledBefore = dead.Economy.Stats.Values.Sum(f => f.Recycled);
        EconomyCycle.RecordShipLosses(dead, new[] { new ShipRecord { Id = 51, Class = ShipClass.Small, Role = ShipRole.Combat, FactionId = 0, Position = new WorldVector2(0f, 0f) } }, dead.Tuning);
        Assert.Single(dead.Wrecks!);
        WreckRules.Tick(dead, 100 + dead.Tuning.WreckSalvageDelayTicks, dead.Tuning);
        Assert.Single(dead.Wrecks!); // no living station: still waiting
        WreckRules.Tick(dead, 100 + dead.Tuning.WreckLifetimeTicks, dead.Tuning);
        Assert.Empty(dead.Wrecks!);
        Assert.Equal(recycledBefore, dead.Economy.Stats.Values.Sum(f => f.Recycled));
        Assert.True(dead.Economy.Stats[ResourceKind.Iron].Lost >= 20f);
        Assert.Equal(1, dead.Economy.WrecksExpired);
    }

    [Fact]
    public void TradeConvoy_RecordsTransportedAndTradeMoneyFlows()
    {
        StrategyState state = NewState();
        ConvoyRecord convoy = state.Convoys.First(c => c.Kind == ConvoyKind.Trade && c.FactionId == StrategyFactions.CoalitionA);
        StationRecord from = state.Stations.Single(s => s.Id == convoy.FromStationId);
        StationRecord to = state.Stations.Single(s => s.Id == convoy.ToStationId);
        foreach (string key in StrategyInitializer.TradeGoods)
        {
            from.Inventory[key] = 5000f;
            to.Inventory[key] = 5000f;
        }
        convoy.State = ConvoyState.Loading;
        convoy.StateTicks = StrategyConstants.LoadTicks - 1;
        convoy.Position = from.Position;
        StrategySim.Tick(state, Ctx());
        Assert.Equal(ConvoyState.EnRoute, convoy.State);
        Assert.True(state.Economy.TradeCost[StrategyFactions.CoalitionA] > 0f);
        Assert.True(state.Economy.Stats.Values.Sum(f => f.Transported) > 0f);

        convoy.Position = to.Position;
        convoy.State = ConvoyState.Unloading;
        convoy.StateTicks = StrategyConstants.UnloadTicks - 1;
        StrategySim.Tick(state, Ctx());
        Assert.Equal(ConvoyState.Returning, convoy.State);
        float baseRevenue = state.Economy.TradeRevenue[StrategyFactions.CoalitionA];
        float baseCost = state.Economy.TradeCost[StrategyFactions.CoalitionA];
        Assert.True(baseRevenue > 0f);
        Assert.Empty(convoy.Cargo);

        // Q75: a recent battle at the destination raises the destination price -> higher revenue;
        // a recent battle at the source raises the source (cost) price -> higher TradeCost.
        StrategyState war = NewState();
        ConvoyRecord wconvoy = war.Convoys.First(c => c.Kind == ConvoyKind.Trade && c.FactionId == StrategyFactions.CoalitionA);
        StationRecord wfrom = war.Stations.Single(s => s.Id == wconvoy.FromStationId);
        // 8.3: an event at the source marks stations within the Q81 threat radius as unsafe, so keep the
        // destination far enough from the source that PlanTrip keeps it when loading.
        StationRecord wto = war.Stations
            .Where(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0 && s.Id != wfrom.Id
                && s.Position.DistanceTo(wfrom.Position) > 40_000f)
            .OrderBy(s => s.Id)
            .First();
        wconvoy.ToStationId = wto.Id;
        foreach (string key in StrategyInitializer.TradeGoods) { wfrom.Inventory[key] = 5000f; wto.Inventory[key] = 5000f; }
        StrategySim.AddEvent(war, StrategyEventKind.BattleResolved, 0, 1, wfrom.Position, "test-war-source");
        wconvoy.State = ConvoyState.Loading;
        wconvoy.StateTicks = StrategyConstants.LoadTicks - 1;
        wconvoy.Position = wfrom.Position;
        StrategySim.Tick(war, Ctx());
        float warCost = war.Economy.TradeCost[StrategyFactions.CoalitionA];
        StrategySim.AddEvent(war, StrategyEventKind.BattleResolved, 0, 1, wto.Position, "test-war");
        wconvoy.Position = wto.Position;
        wconvoy.State = ConvoyState.Unloading;
        wconvoy.StateTicks = StrategyConstants.UnloadTicks - 1;
        StrategySim.Tick(war, Ctx());
        float warRevenue = war.Economy.TradeRevenue[StrategyFactions.CoalitionA];
        Assert.True(warRevenue > baseRevenue, "war event at destination must raise trade revenue (Q75)");
        Assert.True(warCost > baseCost, "war event at source must raise trade cost (Q75)");
        Assert.True(baseCost > 0f);
    }

    [Fact]
    public void RecordShipLosses_ShuffledOrderSameResult_AndNoResourcesYard()
    {
        StrategyState a = NewState();
        StrategyState b = NewState();
        foreach (StationRecord st in a.Stations) FillAll(st, 100f);
        foreach (StationRecord st in b.Stations) FillAll(st, 100f);
        var ships = new List<ShipRecord>
        {
            new ShipRecord { Id = 31, Class = ShipClass.Small, Role = ShipRole.Combat, FactionId = 0, Position = a.Stations[0].Position },
            new ShipRecord { Id = 7, Class = ShipClass.Medium, Role = ShipRole.Combat, FactionId = 1, Position = a.Stations[5].Position },
            new ShipRecord { Id = 19, Class = ShipClass.Small, Role = ShipRole.Escort, FactionId = 0, Position = a.Stations[9].Position }
        };
        var reversed = new List<ShipRecord>(ships);
        reversed.Reverse();
        EconomyCycle.RecordShipLosses(a, ships, a.Tuning);
        EconomyCycle.RecordShipLosses(b, reversed, b.Tuning);
        foreach (string id in ResourceCatalog.Ids)
        {
            Assert.Equal(a.Economy.Stats[id].Lost, b.Economy.Stats[id].Lost);
            Assert.Equal(a.Economy.Stats[id].Recycled, b.Economy.Stats[id].Recycled);
        }

        // No resources at the yard: TryOrderShips places nothing and does not touch stock.
        StrategyState empty = NewState();
        StationRecord yard = empty.Stations.First(s => s.Kind == StrategicPointKind.Shipyard && (s.FactionId == 0 || s.FactionId == 1));
        yard.Inventory.Clear();
        var ordered = empty.Stations.OrderBy(s => s.Id).ToList();
        EconomyCycle.TryOrderShips(empty, ordered, new Dictionary<int, SortedDictionary<string, float>>(), 60, empty.Tuning);
        Assert.DoesNotContain(empty.Economy.ShipOrders, o => o.StationId == yard.Id);
        Assert.Empty(yard.Inventory);
    }

    [Fact]
    public void SchemaV5_Migration_Adds82Fields_AndNaNPlaceholder()
    {
        GlobalWarSaveState v6 = NewMain();
        JsonObject root = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(v6))!;
        root["schemaVersion"] = 5;
        root["strategy"]!.AsObject().Remove("economy");
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out int original);
        Assert.Equal(5, original);
        Assert.Equal(6, loaded.SchemaVersion);
        Assert.Equal(12, loaded.Strategy!.Economy.Stats.Count);
        Assert.NotNull(loaded.Strategy.Economy.ShipyardBuiltByFaction);
        Assert.NotNull(loaded.Strategy.Economy.TradeRevenue);
        Assert.NotNull(loaded.Strategy.Economy.TradeCost);
        Assert.NotNull(loaded.Strategy.Economy.ShipyardSpend);
        Assert.Empty(GlobalWarStateRules.ValidateState(loaded));
        Assert.DoesNotContain(loaded.Strategy.Stations, s => s.DestroyedAtTick > 0 && s.InsuranceInventory != null);

        GlobalWarSaveState nanTrade = NewMain();
        nanTrade.Strategy!.Economy.TradeRevenue[StrategyFactions.CoalitionA] = float.NaN;
        Assert.Contains(GlobalWarStateRules.ValidateState(nanTrade), e => e.Contains("tradeRevenue"));
        GlobalWarSaveState negSpend = NewMain();
        negSpend.Strategy!.Economy.ShipyardSpend[StrategyFactions.CoalitionA] = -1f;
        Assert.Contains(GlobalWarStateRules.ValidateState(negSpend), e => e.Contains("shipyardSpend"));
    }

    [Fact]
    public void Determinism_ShuffledListsGiveSameHashAndStats()
    {
        StrategyState a = NewState();
        StrategyState b = NewState();
        b.Fleets.Reverse();
        b.Convoys.Reverse();
        b.Stations.Reverse();
        foreach (FleetRecord fleet in b.Fleets) fleet.Ships.Reverse();
        foreach (ConvoyRecord convoy in b.Convoys) convoy.Ships.Reverse();
        StrategyTickContext ctxA = Ctx();
        StrategyTickContext ctxB = Ctx();
        // 8.7: run past WreckSalvageDelayTicks so deferred salvage (Recycled) is exercised too.
        for (int i = 0; i < 660; i++)
        {
            StrategySim.Tick(a, ctxA);
            StrategySim.Tick(b, ctxB);
        }
        Assert.Equal(StrategyHash.Compute(a), StrategyHash.Compute(b));
        Assert.True(a.Economy.Stats.Values.Sum(f => f.Recycled) > 0f || a.Wrecks!.Count > 0);
        foreach (string id in ResourceCatalog.Ids)
        {
            Assert.Equal(a.Economy.Stats[id].Produced, b.Economy.Stats[id].Produced);
            Assert.Equal(a.Economy.Stats[id].Consumed, b.Economy.Stats[id].Consumed);
            Assert.Equal(a.Economy.Stats[id].Transported, b.Economy.Stats[id].Transported);
            Assert.Equal(a.Economy.Stats[id].Lost, b.Economy.Stats[id].Lost);
            Assert.Equal(a.Economy.Stats[id].Recycled, b.Economy.Stats[id].Recycled);
        }
    }

    [Fact]
    public void SchemaV6_Loads8_1SaveWithoutNewFields_AndValidatesStats()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        // Simulate an 8.1 v6 save: remove the 8.2 economy additions and insurance fields.
        JsonObject root = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(save))!;
        JsonObject econ = root["strategy"]!["economy"]!.AsObject();
        econ.Remove("stats");
        econ.Remove("shipsBuilt");
        econ.Remove("shipyardBuiltByFaction");
        econ.Remove("tradeRevenue");
        econ.Remove("tradeCost");
        econ.Remove("shipyardSpend");
        root["schemaVersion"] = 6;
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out int original);
        Assert.Equal(6, original);
        Assert.Equal(12, loaded.Strategy!.Economy.Stats.Count);
        Assert.All(loaded.Strategy.Economy.Stats.Values, f => Assert.Equal(0f, f.Produced));
        Assert.Equal(0, loaded.Strategy.Economy.ShipsBuilt);
        Assert.Empty(GlobalWarStateRules.ValidateState(loaded));

        // Negative validation cases.
        GlobalWarSaveState neg = NewMain();
        neg.Strategy!.Economy.Stats[ResourceKind.Iron].Produced = -1f;
        Assert.Contains(GlobalWarStateRules.ValidateState(neg), e => e.Contains("stats[iron]"));
        GlobalWarSaveState nan = NewMain();
        nan.Strategy!.Economy.Stats[ResourceKind.Iron].Lost = float.NaN;
        Assert.Contains(GlobalWarStateRules.ValidateState(nan), e => e.Contains("stats[iron]"));
        GlobalWarSaveState unknown = NewMain();
        unknown.Strategy!.Economy.Stats["cheese"] = new ResourceFlow();
        Assert.Contains(GlobalWarStateRules.ValidateState(unknown), e => e.Contains("unknown resource cheese"));
        GlobalWarSaveState overCap = NewMain();
        overCap.Strategy!.Economy.ShipyardBuiltByFaction[StrategyFactions.CoalitionA] = overCap.Strategy.Tuning.ShipyardMaxNewShipsPerFaction + 1;
        Assert.Contains(GlobalWarStateRules.ValidateState(overCap), e => e.Contains("exceeds shipyardMaxNewShipsPerFaction"));
        GlobalWarSaveState unknownFaction = NewMain();
        unknownFaction.Strategy!.Economy.TradeRevenue[99] = 1f;
        Assert.Contains(GlobalWarStateRules.ValidateState(unknownFaction), e => e.Contains("unknown faction 99"));
        GlobalWarSaveState insAlive = NewMain();
        insAlive.Strategy!.Stations[0].InsuranceInventory = new SortedDictionary<string, float>(StringComparer.Ordinal) { [ResourceKind.Iron] = 1f };
        Assert.Contains(GlobalWarStateRules.ValidateState(insAlive), e => e.Contains("insuranceInventory is only allowed on a destroyed station"));
        GlobalWarSaveState insNan = NewMain();
        insNan.Strategy!.Stations[0].DestroyedAtTick = 5;
        insNan.Strategy.Stations[0].InsuranceInventory = new SortedDictionary<string, float>(StringComparer.Ordinal) { [ResourceKind.Iron] = float.NaN };
        Assert.Contains(GlobalWarStateRules.ValidateState(insNan), e => e.Contains("insuranceInventory has negative/NaN"));
        GlobalWarSaveState insKey = NewMain();
        insKey.Strategy!.Stations[0].DestroyedAtTick = 5;
        insKey.Strategy.Stations[0].InsuranceInventory = new SortedDictionary<string, float>(StringComparer.Ordinal) { ["cheese"] = 1f };
        Assert.Contains(GlobalWarStateRules.ValidateState(insKey), e => e.Contains("insuranceInventory unknown resource"));
        Assert.True(s.Tick == 0);
    }

    [Fact]
    public void CloneForSave_CopiesStatsTradeAndInsurance()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        s.Economy.Stats[ResourceKind.Iron].Produced = 12.5f;
        s.Economy.ShipsBuilt = 2;
        s.Economy.ShipyardBuiltByFaction[0] = 2;
        s.Economy.TradeRevenue[0] = 33.5f;
        s.Economy.TradeCost[0] = 10f;
        s.Economy.ShipyardSpend[0] = 7.5f;
        s.Stations[0].DestroyedAtTick = 5;
        s.Stations[0].InsuranceInventory = new SortedDictionary<string, float>(StringComparer.Ordinal) { [ResourceKind.Iron] = 4f };
        StrategyState clone = s.CloneForSave();
        Assert.Equal(StrategyHash.Compute(s), StrategyHash.Compute(clone));
        clone.Economy.Stats[ResourceKind.Iron].Produced = 0f;
        clone.Economy.TradeRevenue[0] = 0f;
        clone.Stations[0].InsuranceInventory![ResourceKind.Iron] = 0f;
        Assert.Equal(12.5f, s.Economy.Stats[ResourceKind.Iron].Produced);
        Assert.Equal(33.5f, s.Economy.TradeRevenue[0]);
        Assert.Equal(4f, s.Stations[0].InsuranceInventory![ResourceKind.Iron]);
    }

    [Fact]
    public void PlayerMoneyRules_IncomeExpenseClampAndIgnoreInvalid()
    {
        Assert.Equal(150, PlayerMoneyRules.ApplyIncome(100, 50.4f));
        Assert.Equal(100, PlayerMoneyRules.ApplyIncome(100, float.NaN));
        Assert.Equal(100, PlayerMoneyRules.ApplyIncome(100, -10f));
        Assert.Equal(int.MaxValue, PlayerMoneyRules.ApplyIncome(int.MaxValue - 10, 1000f));
        Assert.Equal(60, PlayerMoneyRules.ApplyExpense(100, 40.2f));
        Assert.Equal(0, PlayerMoneyRules.ApplyExpense(10, 1000f));
        Assert.Equal(100, PlayerMoneyRules.ApplyExpense(100, float.NaN));
        var prices = new Dictionary<int, SortedDictionary<string, float>>
        {
            [1] = new SortedDictionary<string, float>(StringComparer.Ordinal) { [ResourceKind.Iron] = 10f, [ResourceKind.Gold] = 25f }
        };
        var cargo = new SortedDictionary<string, float>(StringComparer.Ordinal) { [ResourceKind.Iron] = 4f, [ResourceKind.Gold] = 2f, ["cheese"] = 100f };
        Assert.Equal(90f, PlayerMoneyRules.TradeValue(cargo, prices, 1));
        Assert.Equal(0f, PlayerMoneyRules.TradeValue(cargo, prices, 999));
        Assert.Equal(0f, PlayerMoneyRules.TradeValue(null, prices, 1));
        // Huge finite values saturate before the long cast (float.MaxValue must not corrupt the wallet).
        Assert.Equal(int.MaxValue, PlayerMoneyRules.ApplyIncome(10, float.MaxValue));
        Assert.Equal(0, PlayerMoneyRules.ApplyExpense(10, float.MaxValue));
        Assert.Equal(int.MaxValue, PlayerMoneyRules.ApplyIncome(10, 5e18f));
        Assert.Equal(0, PlayerMoneyRules.ApplyExpense(10, 5e18f));
    }

    [Fact]
    public void IntegrityHash_ChangesWithStatsAndInsurance_PriceCacheRebuildsOnStateSwitch()
    {
        GlobalWarSaveState a = NewMain();
        GlobalWarSaveState b = NewMain();
        int h0 = GlobalWarStateCodec.IntegrityHash(a);
        b.Strategy!.Economy.Stats[ResourceKind.Iron].Produced = 5f;
        Assert.NotEqual(h0, GlobalWarStateCodec.IntegrityHash(b));
        GlobalWarSaveState c = NewMain();
        c.Strategy!.Stations[0].DestroyedAtTick = 5;
        c.Strategy.Stations[0].InsuranceInventory = new SortedDictionary<string, float>(StringComparer.Ordinal) { [ResourceKind.Iron] = 2f };
        Assert.NotEqual(h0, GlobalWarStateCodec.IntegrityHash(c));

        // Price cache: same context + same tick, different state -> must rebuild (not reuse stale prices).
        StrategyState s1 = NewState();
        StrategyState s2 = NewState();
        s1.Tick = 100;
        s2.Tick = 100;
        StationRecord st1 = s1.Stations[0];
        StationRecord st2 = s2.Stations[0];
        foreach (string id in ResourceCatalog.Ids) { st1.Inventory[id] = 500f; st2.Inventory[id] = 500f; }
        var ctx = new StrategyTickContext { World = World.Value };
        Dictionary<int, SortedDictionary<string, float>> p1 = EconomyCycle.Prices(s1, ctx, 100, s1.Tuning);
        float iron1 = p1[st1.Id][ResourceKind.Iron];
        st2.Inventory[ResourceKind.Iron] = 100f; // deficit at the other state's station
        Dictionary<int, SortedDictionary<string, float>> p2 = EconomyCycle.Prices(s2, ctx, 100, s2.Tuning);
        Assert.True(p2[st2.Id][ResourceKind.Iron] > iron1);
        Assert.NotSame(p1, p2);
    }
}
