using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using GlobalWar;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 8.1 (iteration 027): Core economy - resource catalog (Q68), warehouse limits/rounding,
/// production/recipes/repair/salvage/shipyard abstraction, price table (Q75), ore deposits,
/// schema v6 migration/roundtrip/validation and a StrategySim deposit integration.
/// </summary>
public class EconomyTests
{
    private const ulong Seed = 123456789UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static StrategyState NewState() => StrategyInitializer.Create(Seed, Radius, World.Value);

    private static StrategyTickContext Ctx() => new StrategyTickContext { World = World.Value };

    private static GlobalWarSaveState NewMain() => GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);

    private static StationRecord Station(float iron = 0f, float copper = 0f, float carbon = 0f, float supplies = 0f)
    {
        var station = new StationRecord
        {
            Id = 1,
            FactionId = StrategyFactions.CoalitionA,
            Health = 1f,
            DestroyedAtTick = 0,
            RadiusMeters = 800f
        };
        if (iron > 0f) station.Inventory[ResourceKind.Iron] = iron;
        if (copper > 0f) station.Inventory[ResourceKind.Copper] = copper;
        if (carbon > 0f) station.Inventory[ResourceKind.Carbon] = carbon;
        if (supplies > 0f) station.Inventory[ResourceKind.Supplies] = supplies;
        return station;
    }

    // ---------- Resource catalog (Q68) ----------

    [Fact]
    public void Catalog_CoversAllExistingStockKeys_AndCategories()
    {
        Assert.Equal(12, ResourceCatalog.All.Count);
        foreach (string id in StrategyInitializer.Goods) Assert.True(ResourceCatalog.IsKnown(id), id);
        foreach (string id in StrategyInitializer.StationStock) Assert.True(ResourceCatalog.IsKnown(id), id);
        Assert.True(ResourceCatalog.IsKnown(ResourceKind.Ore));
        Assert.Equal(ResourceCategory.RawOre, ResourceCatalog.TryGet(ResourceKind.Ore, out ResourceDef? ore) ? ore.Category : throw new InvalidOperationException());
        Assert.Equal(ResourceCategory.Goods, ResourceCatalog.TryGet(ResourceKind.Supplies, out ResourceDef? sup) ? sup.Category : throw new InvalidOperationException());
        Assert.Equal(ResourceCategory.Military, ResourceCatalog.TryGet(ResourceKind.Ammo, out ResourceDef? ammo) ? ammo.Category : throw new InvalidOperationException());
        Assert.Equal(ResourceCategory.Military, ResourceCatalog.TryGet(ResourceKind.Fuel, out ResourceDef? fuel) ? fuel.Category : throw new InvalidOperationException());
        Assert.Equal(8, ResourceCatalog.All.Count(r => r.Category == ResourceCategory.Material));
        Assert.False(ResourceCatalog.IsKnown("unknown"));
        foreach (ResourceDef def in ResourceCatalog.All) Assert.True(def.BasePrice > 0f, def.Id);
    }

    // ---------- Warehouse, production, recipes ----------

    [Fact]
    public void Warehouse_ClampsRoundsAndNeverGoesNegative()
    {
        StationRecord station = Station();
        Assert.Equal(10.124f, EconomyRules.AddStock(station, ResourceKind.Iron, 10.1236f, EconomyRules.StockCap));
        Assert.Equal(10.124f, station.Inventory[ResourceKind.Iron]);
        EconomyRules.AddStock(station, ResourceKind.Iron, float.NaN, EconomyRules.StockCap);
        EconomyRules.AddStock(station, ResourceKind.Iron, -5f, EconomyRules.StockCap);
        Assert.Equal(10.124f, station.Inventory[ResourceKind.Iron]);

        station.Inventory[ResourceKind.Copper] = 4999.9f;
        EconomyRules.AddStock(station, ResourceKind.Copper, 1f, EconomyRules.StockCap);
        Assert.Equal(5000f, station.Inventory[ResourceKind.Copper]);

        // Already above the cap (unloading/overflow): the cap must not clamp the existing pile down.
        station.Inventory[ResourceKind.Carbon] = 8000f;
        EconomyRules.AddStock(station, ResourceKind.Carbon, 10f, EconomyRules.StockCap);
        Assert.Equal(8000f, station.Inventory[ResourceKind.Carbon]);

        station.Inventory[ResourceKind.Iron] = 0.0004f;
        float taken = EconomyRules.TakeStock(station, ResourceKind.Iron, 10f);
        Assert.Equal(0.0004f, taken);
        Assert.Equal(0f, station.Inventory[ResourceKind.Iron]);
        Assert.True(station.Inventory[ResourceKind.Iron] >= 0f);

        station.Inventory[ResourceKind.Iron] = 10f;
        Assert.Equal(3.334f, EconomyRules.TakeStock(station, ResourceKind.Iron, 3.3336f));
        Assert.Equal(6.666f, station.Inventory[ResourceKind.Iron]);
        Assert.Equal(0f, EconomyRules.TakeStock(station, ResourceKind.Iron, float.NaN));
        Assert.Equal(0f, EconomyRules.AddStock(station, "unknown", 5f, EconomyRules.StockCap));
    }

    [Fact]
    public void StationProduction_MatchesLegacyRatesAndCap()
    {
        StationRecord station = Station(iron: 1000f, copper: 4999.99f, supplies: 1000f);
        station.Inventory[ResourceKind.Carbon] = 6000f;
        EconomyRules.ApplyStationProduction(station, 42);
        Assert.Equal(42, station.LastProductionTick);
        Assert.Equal(1000.02f, station.Inventory[ResourceKind.Supplies]);
        Assert.Equal(1000.01f, station.Inventory[ResourceKind.Iron]);
        Assert.Equal(5000f, station.Inventory[ResourceKind.Copper]);
        Assert.Equal(6000f, station.Inventory[ResourceKind.Carbon]);
        Assert.Equal(0.02f, station.Inventory[ResourceKind.Ammo]);
    }

    [Fact]
    public void Recipes_AreAtomicAndScaleWithTicks()
    {
        ProductionRecipe recipe = EconomyRules.Recipes.Single(r => r.Id == "supplies");
        StationRecord station = Station(iron: 1000f, supplies: 10f);
        SortedDictionary<string, float> produced = EconomyRules.ApplyRecipe(null, station, recipe, 100);
        Assert.Equal(1f, produced[ResourceKind.Supplies]);
        Assert.Equal(998f, station.Inventory[ResourceKind.Iron]);
        Assert.Equal(11f, station.Inventory[ResourceKind.Supplies]);

        StationRecord poor = Station(iron: 0.5f, supplies: 10f);
        Assert.Empty(EconomyRules.ApplyRecipe(null, poor, recipe, 100));
        Assert.Equal(0.5f, poor.Inventory[ResourceKind.Iron]);
        Assert.Equal(10f, poor.Inventory[ResourceKind.Supplies]);
        Assert.Empty(EconomyRules.ApplyRecipe(null, poor, recipe, 0));
        Assert.Equal(4, EconomyRules.Recipes.Count);

        // Multi-input recipe (ammo: supplies + copper) consumes both inputs and produces ammo.
        ProductionRecipe ammo = EconomyRules.Recipes.Single(r => r.Id == "ammo");
        StationRecord ammoStation = Station(supplies: 10f, copper: 10f);
        SortedDictionary<string, float> ammoOut = EconomyRules.ApplyRecipe(null, ammoStation, ammo, 100);
        Assert.Equal(1f, ammoOut[ResourceKind.Ammo]);
        Assert.Equal(9f, ammoStation.Inventory[ResourceKind.Supplies]);
        Assert.Equal(9.5f, ammoStation.Inventory[ResourceKind.Copper]);

        // Output full (overflow cap) -> atomic: input is not consumed.
        StationRecord fullOut = Station(iron: 10f);
        fullOut.Inventory[ResourceKind.Supplies] = EconomyRules.OverflowCap;
        Assert.Empty(EconomyRules.ApplyRecipe(null, fullOut, recipe, 1));
        Assert.Equal(10f, fullOut.Inventory[ResourceKind.Iron]);
        Assert.Equal(EconomyRules.OverflowCap, fullOut.Inventory[ResourceKind.Supplies]);

        // FactoryRateFactor scales both inputs and outputs; consumed/produced counters are recorded.
        StrategyState st = NewState();
        EconomyRules.EnsureEconomy(st.Economy);
        StationRecord stStation = Station(supplies: 100f, copper: 100f);
        stStation.Id = st.Stations[0].Id;
        var tuning2 = new StrategyTuning { FactoryRateFactor = 2f };
        EconomyRules.ApplyRecipe(st, stStation, ammo, 10, tuning2);
        Assert.Equal(0.2f, stStation.Inventory[ResourceKind.Ammo]);
        Assert.Equal(99.8f, stStation.Inventory[ResourceKind.Supplies]);
        Assert.Equal(99.9f, stStation.Inventory[ResourceKind.Copper]);
        Assert.Equal(0.2f, st.Economy.Stats[ResourceKind.Supplies].Consumed);
        Assert.Equal(0.1f, st.Economy.Stats[ResourceKind.Copper].Consumed);
        Assert.Equal(0.2f, st.Economy.Stats[ResourceKind.Ammo].Produced);
    }
    // ---------- Repair / salvage / shipyard ----------

    [Fact]
    public void RepairStep_CostsSupplies_StopsWhenEmptyOrDestroyed()
    {
        StrategyTuning tuning = new StrategyTuning();
        StationRecord station = Station(supplies: 0.01f);
        ShipRecord ship = new ShipRecord { Id = 1, HealthFraction = 0.5f };
        Assert.Equal(0.01f, EconomyRules.RepairStep(station, ship, tuning), 3);
        Assert.Equal(0.51f, ship.HealthFraction, 3);
        Assert.Equal(0f, station.Inventory[ResourceKind.Supplies], 3);
        Assert.Equal(0f, EconomyRules.RepairStep(station, ship, tuning));
        Assert.Equal(0.51f, ship.HealthFraction, 3);

        ship.HealthFraction = 1f;
        station.Inventory[ResourceKind.Supplies] = 10f;
        Assert.Equal(0f, EconomyRules.RepairStep(station, ship, tuning));
        Assert.Equal(10f, station.Inventory[ResourceKind.Supplies], 3);

        ship.HealthFraction = 0.5f;
        station.DestroyedAtTick = 5;
        Assert.Equal(0f, EconomyRules.RepairStep(station, ship, tuning));
        station.DestroyedAtTick = 0;
        ship.HealthFraction = float.NaN;
        Assert.Equal(0f, EconomyRules.RepairStep(station, ship, tuning));
        Assert.True(float.IsNaN(ship.HealthFraction));
        Assert.Equal(10f, station.Inventory[ResourceKind.Supplies], 3);
        Assert.Equal(50, EconomyRules.RepairTicks(0.5f));
        Assert.Equal(0, EconomyRules.RepairTicks(1f));
    }

    [Fact]
    public void Salvage_RecoversFractionOfShipCost()
    {
        StrategyTuning tuning = new StrategyTuning();
        StationRecord station = Station();
        ShipRecord ship = new ShipRecord { Id = 1, Class = ShipClass.Small, Role = ShipRole.Combat };
        SortedDictionary<string, float> recovered = EconomyRules.SalvageShip(ship, station, tuning);
        Assert.Equal(8f, recovered[ResourceKind.Iron]);
        Assert.Equal(4f, recovered[ResourceKind.Copper]);
        Assert.Equal(2f, recovered[ResourceKind.Carbon]);
        Assert.Equal(8f, station.Inventory[ResourceKind.Iron]);

        tuning.SalvageFraction = 0f;
        Assert.Empty(EconomyRules.SalvageShip(ship, Station(), tuning));
        Assert.Empty(EconomyRules.SalvageShip(null, station, tuning));
        Assert.Empty(EconomyRules.SalvageShip(new ShipRecord { Id = 2, Class = (ShipClass)99, Role = ShipRole.Combat }, Station(), new StrategyTuning()));
        // Civilian class is explicitly priced as Small (not an unknown default).
        Assert.Equal(20f, EconomyRules.GetShipCost(ShipClass.Civilian, ShipRole.Combat, new StrategyTuning()).Resources[ResourceKind.Iron]);
    }

    [Fact]
    public void Shipyard_OrdersDeductResourcesAndCompleteByTick()
    {
        StrategyTuning tuning = new StrategyTuning();
        ShipCost small = EconomyRules.GetShipCost(ShipClass.Small, ShipRole.Combat, tuning);
        Assert.Equal(20f, small.Resources[ResourceKind.Iron]);
        Assert.Equal(10f, small.Resources[ResourceKind.Copper]);
        Assert.Equal(5f, small.Resources[ResourceKind.Carbon]);
        Assert.Equal(2f, small.Resources[ResourceKind.Gold]);
        Assert.Equal(0.5f, small.Resources[ResourceKind.Hyperium]);
        Assert.Equal(5f, small.Resources[ResourceKind.Supplies]);
        Assert.Equal(600, small.BuildTicks);
        Assert.Equal(1800, EconomyRules.GetShipCost(ShipClass.Medium, ShipRole.Combat, tuning).BuildTicks);
        Assert.Equal(5400, EconomyRules.GetShipCost(ShipClass.Large, ShipRole.Combat, tuning).BuildTicks);
        Assert.Equal(420, EconomyRules.GetShipCost(ShipClass.Small, ShipRole.Escort, tuning).BuildTicks);
        Assert.Equal(360, EconomyRules.GetShipCost(ShipClass.Small, ShipRole.Transport, tuning).BuildTicks);
        Assert.Equal(300, EconomyRules.GetShipCost(ShipClass.Small, ShipRole.Miner, tuning).BuildTicks);

        StrategyState state = NewState();
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        station.Inventory[ResourceKind.Iron] = 100f;
        station.Inventory[ResourceKind.Copper] = 50f;
        station.Inventory[ResourceKind.Carbon] = 30f;
        foreach (string key in StrategyInitializer.TradeGoods) { if (key != ResourceKind.Iron && key != ResourceKind.Copper && key != ResourceKind.Carbon) station.Inventory[key] = 100f; }
        Assert.True(EconomyRules.TryPlaceOrder(state, station, "blueprint.small", ShipRole.Combat, ShipClass.Small, 100, tuning, out string error), error);
        Assert.Equal(80f, station.Inventory[ResourceKind.Iron]);
        Assert.Equal(40f, station.Inventory[ResourceKind.Copper]);
        Assert.Equal(25f, station.Inventory[ResourceKind.Carbon]);
        Assert.Equal(98f, station.Inventory[ResourceKind.Gold]);
        Assert.Equal(99f, station.Inventory[ResourceKind.Tritanium]);
        Assert.Equal(99f, station.Inventory[ResourceKind.Sulfur]);
        Assert.Equal(99f, station.Inventory[ResourceKind.Uranium]);
        Assert.Equal(99.5f, station.Inventory[ResourceKind.Hyperium]);
        Assert.Equal(98f, station.Inventory[ResourceKind.Ammo]);
        Assert.Equal(98f, station.Inventory[ResourceKind.Fuel]);
        Assert.Equal(95f, station.Inventory[ResourceKind.Supplies]);
        ShipOrderRecord order = Assert.Single(state.Economy.ShipOrders);
        Assert.Equal(1, order.Id);
        Assert.Equal(700, order.ReadyTick);
        Assert.Equal(station.FactionId, order.FactionId);

        station.Inventory[ResourceKind.Iron] = 5f;
        Assert.False(EconomyRules.TryPlaceOrder(state, station, "blueprint.small", ShipRole.Combat, ShipClass.Small, 100, tuning, out string err2));
        Assert.Contains("insufficient", err2);
        Assert.Equal(5f, station.Inventory[ResourceKind.Iron]); // atomic: nothing deducted on failure
        station.DestroyedAtTick = 10;
        Assert.False(EconomyRules.TryPlaceOrder(state, station, "blueprint.small", ShipRole.Combat, ShipClass.Small, 100, tuning, out _));
        station.DestroyedAtTick = 0;
        Assert.False(EconomyRules.TryPlaceOrder(state, station, "", ShipRole.Combat, ShipClass.Small, 100, tuning, out _));

        Assert.Empty(EconomyRules.AdvanceShipOrders(state, 699));
        List<ShipOrderRecord> done = EconomyRules.AdvanceShipOrders(state, 700);
        Assert.Single(done);
        Assert.Equal(1, done[0].Id);
        Assert.Empty(state.Economy.ShipOrders);
        Assert.Empty(EconomyRules.AdvanceShipOrders(null!, 0));

        // Guards: NextOrderId at int.MaxValue is rejected; ReadyTick saturates at long.MaxValue.
        station.Inventory[ResourceKind.Iron] = 100f;
        station.Inventory[ResourceKind.Copper] = 50f;
        station.Inventory[ResourceKind.Carbon] = 30f;
        foreach (string key in StrategyInitializer.TradeGoods) { if (key != ResourceKind.Iron && key != ResourceKind.Copper && key != ResourceKind.Carbon) station.Inventory[key] = 100f; }
        state.Economy.NextOrderId = int.MaxValue;
        Assert.False(EconomyRules.TryPlaceOrder(state, station, "blueprint.small", ShipRole.Combat, ShipClass.Small, 100, tuning, out string overflowErr));
        Assert.Contains("overflow", overflowErr);
        Assert.Equal(100f, station.Inventory[ResourceKind.Iron]);
        state.Economy.NextOrderId = 5;
        Assert.True(EconomyRules.TryPlaceOrder(state, station, "blueprint.small", ShipRole.Combat, ShipClass.Small, long.MaxValue - 10, tuning, out _));
        Assert.Equal(long.MaxValue, state.Economy.ShipOrders[0].ReadyTick);
    }

    // ---------- Price table (Q75) ----------

    [Fact]
    public void Prices_BaseAndEventModifiers_AreDeterministic()
    {
        StrategyTuning tuning = new StrategyTuning();
        var station = new StationRecord { Id = 1, FactionId = StrategyFactions.CoalitionA, Health = 1f };
        station.Inventory[ResourceKind.Iron] = 500f;
        var state = new StrategyState { Tick = 10_000 };
        state.Stations.Add(station);
        var world = new WorldModel();

        Dictionary<int, SortedDictionary<string, float>> table = PriceTable.Build(state, world, tuning);
        Assert.True(PriceTable.TryGetPrice(table, 1, ResourceKind.Iron, out float basePrice));
        Assert.Equal(10f, basePrice);
        Assert.True(PriceTable.TryGetPrice(table, 1, ResourceKind.Gold, out _));

        // Recent battle within the window and radius: +15%.
        state.Events.Add(new StrategyEvent { Id = 1, Tick = 9_000, Kind = StrategyEventKind.BattleResolved, Position = new WorldVector2(1000f, 0f) });
        table = PriceTable.Build(state, world, tuning);
        Assert.True(PriceTable.TryGetPrice(table, 1, ResourceKind.Iron, out float warPrice));
        Assert.Equal(11.5f, warPrice);
        // Same battle older than PriceEventWindowTicks: no modifier.
        state.Tick = 9_000 + tuning.PriceEventWindowTicks + 1;
        table = PriceTable.Build(state, world, tuning);
        Assert.True(PriceTable.TryGetPrice(table, 1, ResourceKind.Iron, out float oldPrice));
        Assert.Equal(10f, oldPrice);
        // Battle within window but far away: no modifier.
        state.Tick = 10_000;
        state.Events[0].Position = new WorldVector2(tuning.PriceWarRadiusMeters + 1f, 0f);
        table = PriceTable.Build(state, world, tuning);
        Assert.True(PriceTable.TryGetPrice(table, 1, ResourceKind.Iron, out float farPrice));
        Assert.Equal(10f, farPrice);

        // Piracy near the station: +10%.
        state.Events.Clear();
        state.Fleets.Add(new FleetRecord { Id = 1, FactionId = StrategyFactions.Pirates, Position = new WorldVector2(500f, 0f) });
        table = PriceTable.Build(state, world, tuning);
        Assert.True(PriceTable.TryGetPrice(table, 1, ResourceKind.Iron, out float piratePrice));
        Assert.Equal(11f, piratePrice);

        // Piracy via a pirate ConvoyRecord also modifies the price.
        state.Fleets.Clear();
        state.Convoys.Add(new ConvoyRecord { Id = 2, FactionId = StrategyFactions.Pirates, Position = new WorldVector2(100f, 0f) });
        table = PriceTable.Build(state, world, tuning);
        Assert.True(PriceTable.TryGetPrice(table, 1, ResourceKind.Iron, out float convoyPiratePrice));
        Assert.Equal(11f, convoyPiratePrice);
        state.Convoys.Clear();

        // Deficit / surplus from station stock.
        state.Fleets.Clear();
        station.Inventory[ResourceKind.Iron] = 100f; // < 0.5 * 500
        table = PriceTable.Build(state, world, tuning);
        Assert.True(PriceTable.TryGetPrice(table, 1, ResourceKind.Iron, out float deficitPrice));
        Assert.Equal(11.5f, deficitPrice);
        station.Inventory[ResourceKind.Iron] = 1000f; // > 1.5 * 500
        table = PriceTable.Build(state, world, tuning);
        Assert.True(PriceTable.TryGetPrice(table, 1, ResourceKind.Iron, out float surplusPrice));
        Assert.Equal(9f, surplusPrice);

        // Determinism: same input -> same table.
        Assert.Equal(PriceTable.Build(state, world, tuning)[1][ResourceKind.Iron], PriceTable.Build(state, world, tuning)[1][ResourceKind.Iron]);
        Assert.Equal(10.5f, PriceTable.BuyPrice(10f));
    }

    [Fact]
    public void Prices_Clamp_WhenModifiersAreOverridden()
    {
        var station = new StationRecord { Id = 1, FactionId = StrategyFactions.CoalitionA, Health = 1f };
        station.Inventory[ResourceKind.Iron] = 100f;
        var state = new StrategyState { Tick = 10_000 };
        state.Stations.Add(station);
        state.Events.Add(new StrategyEvent { Id = 1, Tick = 10_000, Kind = StrategyEventKind.RealBattleResolved, Position = new WorldVector2(0f, 0f) });
        state.Fleets.Add(new FleetRecord { Id = 1, FactionId = StrategyFactions.Pirates, Position = new WorldVector2(0f, 0f) });
        var tuning = new StrategyTuning { PriceWarModifier = 0.8f, PricePirateModifier = 0.8f, PriceDeficitModifier = 0.5f };
        Dictionary<int, SortedDictionary<string, float>> table = PriceTable.Build(state, new WorldModel(), tuning);
        Assert.Equal(16f, table[1][ResourceKind.Iron]); // 10 * 1.6 upper clamp

        state.Events.Clear();
        state.Fleets.Clear();
        station.Inventory[ResourceKind.Iron] = 1000f;
        tuning = new StrategyTuning { PriceSurplusModifier = 0.9f };
        table = PriceTable.Build(state, new WorldModel(), tuning);
        Assert.Equal(5f, table[1][ResourceKind.Iron]); // 10 * 0.5 lower clamp
    }

    // ---------- Ore deposits ----------

    [Fact]
    public void Deposits_EnsureMinesAndRegenerates()
    {
        StrategyState state = NewState();
        WorldModel world = World.Value;
        Assert.Equal(world.AsteroidFields.Count, state.Economy.Deposits.Count);
        for (int i = 0; i < state.Economy.Deposits.Count; i++)
        {
            DepositState d = state.Economy.Deposits[i];
            AsteroidFieldRecord field = world.AsteroidFields.Single(f => f.Id == d.FieldId);
            Assert.Equal(field.DepositsHint, d.Ore);
            Assert.Equal(state.Tuning.DepositMaxOre, d.Remaining);
            Assert.Equal(0, d.LastMinedTick);
            if (i > 0) Assert.True(state.Economy.Deposits[i - 1].FieldId < d.FieldId);
        }
        // All 8 ore types occur in the world fields.
        Assert.Equal(8, state.Economy.Deposits.Select(d => d.Ore).Distinct().Count());

        var deposit = new DepositState { FieldId = 1000, Ore = ResourceKind.Copper, Remaining = 1f };
        Assert.Equal(0.5f, DepositRules.MineOre(deposit, 0.5f, 10, state.Tuning));
        Assert.Equal(0.5f, deposit.Remaining);
        Assert.Equal(10, deposit.LastMinedTick);
        Assert.Equal(0.5f, DepositRules.MineOre(deposit, 10f, 11, state.Tuning));
        Assert.Equal(0f, deposit.Remaining);
        Assert.Equal(0f, DepositRules.MineOre(deposit, 1f, 12, state.Tuning));
        Assert.Equal(0f, DepositRules.MineOre(deposit, float.NaN, 12, state.Tuning));
        Assert.Equal(0f, DepositRules.MineOre(null, 1f, 12, state.Tuning));

        // Regeneration only after the delay, up to DepositMaxOre.
        DepositState fresh = state.Economy.Deposits[0];
        fresh.Remaining = 100f;
        fresh.LastMinedTick = 0;
        DepositRules.TickDeposits(state, world, state.Tuning.DepositRegenDelayTicks - 1, state.Tuning);
        Assert.Equal(100f, fresh.Remaining);
        DepositRules.TickDeposits(state, world, state.Tuning.DepositRegenDelayTicks, state.Tuning);
        Assert.Equal(100.2f, fresh.Remaining);
        fresh.Remaining = state.Tuning.DepositMaxOre - 0.1f;
        DepositRules.TickDeposits(state, world, state.Tuning.DepositRegenDelayTicks + 10, state.Tuning);
        Assert.Equal(state.Tuning.DepositMaxOre, fresh.Remaining);

        // Invalid ore is repaired from the field hint.
        fresh.Ore = "bogus";
        DepositRules.EnsureDeposits(state, world, state.Tuning);
        AsteroidFieldRecord freshField = world.AsteroidFields.Single(f => f.Id == fresh.FieldId);
        Assert.Equal(freshField.DepositsHint, fresh.Ore);

        // BuildIndex tolerates null/duplicate entries; TickDeposits drops deposits of unknown fields.
        var dirty = new EconomyState();
        dirty.Deposits.Add(null!);
        dirty.Deposits.Add(new DepositState { FieldId = 1, Ore = ResourceKind.Iron, Remaining = 5f });
        dirty.Deposits.Add(new DepositState { FieldId = 1, Ore = ResourceKind.Iron, Remaining = 7f });
        Dictionary<int, DepositState> index = DepositRules.BuildIndex(dirty);
        Assert.Single(index);
        Assert.Equal(5f, index[1].Remaining);
        state.Economy.Deposits.Add(new DepositState { FieldId = 999999, Ore = ResourceKind.Iron, Remaining = 1f });
        DepositRules.TickDeposits(state, world, state.Tuning.DepositRegenDelayTicks + 5, state.Tuning);
        Assert.DoesNotContain(state.Economy.Deposits, d => d.FieldId == 999999);
    }

    [Fact]
    public void Tick_MiningConvoy_DepletesDeposit_AndCreditsFieldOre()
    {
        StrategyState state = NewState();
        ConvoyRecord convoy = state.Convoys.First(c => c.Kind == ConvoyKind.Mining && c.FactionId == StrategyFactions.CoalitionA);
        StationRecord home = state.Stations.Single(s => s.Id == convoy.FromStationId);
        AsteroidFieldRecord field = World.Value.AsteroidFields.Single(f => f.Id == convoy.FieldId);
        DepositState deposit = state.Economy.Deposits.Single(d => d.FieldId == convoy.FieldId);
        deposit.Remaining = 5f;
        deposit.LastMinedTick = 0;
        home.Inventory[ResourceKind.Ore] = 0f;
        convoy.Cargo.Clear();
        convoy.State = ConvoyState.Loading;
        convoy.StateTicks = StrategyConstants.MiningMaxTicks - 1;
        convoy.Position = home.Position;

        StrategySim.Tick(state, Ctx()); // Loading -> Returning (gain 0.5 * transports)
        Assert.Equal(ConvoyState.Returning, convoy.State);
        Assert.True(deposit.Remaining < 5f);
        float mined = 5f - deposit.Remaining;
        Assert.Equal(mined, convoy.Cargo[ResourceKind.Ore]);

        StrategySim.Tick(state, Ctx()); // Returning -> Unloading (parked at home)
        Assert.Equal(ConvoyState.Unloading, convoy.State);
        for (int i = 0; i < StrategyConstants.UnloadTicks; i++) StrategySim.Tick(state, Ctx());
        Assert.Equal(ConvoyState.EnRoute, convoy.State);
        Assert.Empty(convoy.Cargo);
        Assert.Equal(mined, home.Inventory[ResourceKind.Ore], 2);
    }

    // ---------- Trade cargo capacity (8.1 minor bugfix) ----------

    [Fact]
    public void TradeConvoy_LoadCargo_TotalCapacityIsFortyPerTransport()
    {
        StrategyState state = NewState();
        ConvoyRecord convoy = state.Convoys.First(c => c.Kind == ConvoyKind.Trade && c.FactionId == StrategyFactions.CoalitionA);
        ShipRecord transport = convoy.Ships.First(s => s.Role == ShipRole.Transport);
        convoy.Ships.Clear();
        convoy.Ships.Add(transport);
        StationRecord from = state.Stations.Single(s => s.Id == convoy.FromStationId);
        string[] goods = StrategyInitializer.TradeGoods;
        string goodA = goods[(int)((uint)convoy.Id % (uint)goods.Length)];
        string goodB = goods[(int)(((uint)convoy.Id + 3u) % (uint)goods.Length)];
        from.Inventory[goodA] = 5000f;
        from.Inventory[goodB] = 5000f;
        convoy.Cargo.Clear();
        convoy.State = ConvoyState.Loading;
        convoy.StateTicks = StrategyConstants.LoadTicks - 1;
        convoy.Position = from.Position;

        StrategySim.Tick(state, Ctx());
        Assert.Equal(ConvoyState.EnRoute, convoy.State);
        Assert.Equal(40f, convoy.Cargo.Values.Sum(), 2);
        Assert.Equal(5000f - 40f, from.Inventory[goodA], 2);

        // Two transports: capacity 80, each good capped at 40 by the legacy per-call clamp -> total 80.
        StrategyState state2 = NewState();
        ConvoyRecord convoy2 = state2.Convoys.First(c => c.Kind == ConvoyKind.Trade && c.FactionId == StrategyFactions.CoalitionA);
        // Add a second transport (new unique id) so capacity is 80.
        ShipRecord extra = new ShipRecord
        {
            Id = 900000,
            BlueprintId = transport.BlueprintId,
            Role = ShipRole.Transport,
            FactionId = StrategyFactions.CoalitionA,
            Class = ShipClass.Civilian,
            HealthFraction = 1f
        };
        // Exactly two transports: the original transport + the extra one (capacity 80).
        convoy2.Ships.Clear();
        convoy2.Ships.Add(transport);
        convoy2.Ships.Add(extra);
        convoy2.Ships.Sort((a, b) => a.Id.CompareTo(b.Id));
        StationRecord from2 = state2.Stations.Single(s => s.Id == convoy2.FromStationId);
        from2.Inventory[goodA] = 5000f;
        from2.Inventory[goodB] = 5000f;
        convoy2.Cargo.Clear();
        convoy2.State = ConvoyState.Loading;
        convoy2.StateTicks = StrategyConstants.LoadTicks - 1;
        convoy2.Position = from2.Position;
        StrategySim.Tick(state2, Ctx());
        Assert.Equal(ConvoyState.EnRoute, convoy2.State);
        Assert.Equal(80f, convoy2.Cargo.Values.Sum(), 2);
        Assert.Equal(40f, convoy2.Cargo[goodA], 2);
        Assert.Equal(40f, convoy2.Cargo[goodB], 2);
    }

    // ---------- Schema v6: migration, roundtrip, validation, clone ----------

    [Fact]
    public void SchemaV6_MigratesV5Save_AddsDepositsAndRoundtrips()
    {
        Assert.Equal(6, GlobalWarStateCodec.CurrentSchemaVersion);
        GlobalWarSaveState v6 = NewMain();
        string v6Json = GlobalWarStateCodec.Serialize(v6);
        JsonObject root = (JsonObject)JsonNode.Parse(v6Json)!;
        JsonObject strategy = root["strategy"]!.AsObject();
        strategy.Remove("economy");
        root["schemaVersion"] = 5;
        GlobalWarSaveState migrated = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out int original);
        Assert.Equal(5, original);
        Assert.Equal(6, migrated.SchemaVersion);
        Assert.NotNull(migrated.Strategy!.Economy);
        Assert.Equal(migrated.World!.AsteroidFields.Count, migrated.Strategy.Economy.Deposits.Count);
        Assert.All(migrated.Strategy.Economy.Deposits, d => Assert.Equal(migrated.Strategy.Tuning.DepositMaxOre, d.Remaining));
        Assert.Empty(migrated.Strategy.Economy.ShipOrders);
        Assert.Equal(1, migrated.Strategy.Economy.NextOrderId);
        Assert.Empty(GlobalWarStateRules.ValidateState(migrated));

        // v6 roundtrip with live economy data (mined deposit + shipyard order).
        StrategyState s = migrated.Strategy;
        DepositState deposit = s.Economy.Deposits[0];
        DepositRules.MineOre(deposit, 12.5f, 7, s.Tuning);
        s.Tick = 10;
        StationRecord station = s.Stations.First(st => st.FactionId == StrategyFactions.CoalitionA && st.DestroyedAtTick == 0);
        station.Inventory = StrategyInitializer.NewStationInventory();
        Assert.True(EconomyRules.TryPlaceOrder(s, station, "blueprint.small", ShipRole.Combat, ShipClass.Small, 10, s.Tuning, out _));
        string json = GlobalWarStateCodec.Serialize(migrated);
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(json);
        Assert.Equal(deposit.Remaining, loaded.Strategy!.Economy.Deposits[0].Remaining);
        Assert.Single(loaded.Strategy.Economy.ShipOrders);
        Assert.Equal(2, loaded.Strategy.Economy.NextOrderId);
        Assert.Equal(StrategyHash.Compute(s), StrategyHash.Compute(loaded.Strategy));

        // Explicit nulls in a handcrafted v5 payload are normalized, not rejected.
        root = (JsonObject)JsonNode.Parse(v6Json)!;
        root["schemaVersion"] = 5;
        root["strategy"]!.AsObject()["economy"] = null;
        GlobalWarSaveState nullEconomy = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out _);
        Assert.Equal(6, nullEconomy.SchemaVersion);
        Assert.Equal(nullEconomy.World!.AsteroidFields.Count, nullEconomy.Strategy!.Economy.Deposits.Count);

        // Null entries inside economy arrays of a handcrafted v5 payload are dropped by NormalizeStage8.
        root = (JsonObject)JsonNode.Parse(v6Json)!;
        root["schemaVersion"] = 5;
        JsonObject econ = root["strategy"]!["economy"]!.AsObject();
        econ["deposits"] = new JsonArray();
        econ["shipOrders"] = new JsonArray(JsonValue.Create((string?)null));
        econ["nextOrderId"] = 1;
        GlobalWarSaveState nullOrders = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out _);
        Assert.Empty(nullOrders.Strategy!.Economy.ShipOrders);
        Assert.Equal(nullOrders.World!.AsteroidFields.Count, nullOrders.Strategy.Economy.Deposits.Count);
        Assert.Equal(1, nullOrders.Strategy.Economy.NextOrderId);
        Assert.Empty(GlobalWarStateRules.ValidateState(nullOrders));
    }

    [Fact]
    public void SchemaV6_ValidateRejectsBadEconomy()
    {
        Assert.Empty(GlobalWarStateRules.ValidateState(NewMain()));
        GlobalWarSaveState badDeposit = NewMain();
        badDeposit.Strategy!.Economy.Deposits[0].Remaining = -1f;
        Assert.Contains(GlobalWarStateRules.ValidateState(badDeposit), e => e.Contains("remaining"));
        GlobalWarSaveState badNan = NewMain();
        badNan.Strategy!.Economy.Deposits[0].Remaining = float.NaN;
        Assert.Contains(GlobalWarStateRules.ValidateState(badNan), e => e.Contains("remaining"));
        GlobalWarSaveState badOre = NewMain();
        badOre.Strategy!.Economy.Deposits[0].Ore = "cheese";
        Assert.Contains(GlobalWarStateRules.ValidateState(badOre), e => e.Contains("invalid ore"));
        GlobalWarSaveState mismatchOre = NewMain();
        DepositState mismatched = mismatchOre.Strategy!.Economy.Deposits[0];
        mismatched.Ore = mismatched.Ore == ResourceKind.Iron ? ResourceKind.Gold : ResourceKind.Iron;
        Assert.Contains(GlobalWarStateRules.ValidateState(mismatchOre), e => e.Contains("does not match field ore"));
        GlobalWarSaveState tooMuch = NewMain();
        tooMuch.Strategy!.Economy.Deposits[0].Remaining = tooMuch.Strategy.Tuning.DepositMaxOre + 100f;
        Assert.Contains(GlobalWarStateRules.ValidateState(tooMuch), e => e.Contains("remaining exceeds depositMaxOre"));
        GlobalWarSaveState unsorted = NewMain();
        unsorted.Strategy!.Economy.Deposits[0].FieldId = unsorted.Strategy.Economy.Deposits[1].FieldId;
        Assert.Contains(GlobalWarStateRules.ValidateState(unsorted), e => e.Contains("not strictly sorted"));
        GlobalWarSaveState missingField = NewMain();
        missingField.Strategy!.Economy.Deposits.RemoveAt(0);
        Assert.Contains(GlobalWarStateRules.ValidateState(missingField), e => e.Contains("must cover every world asteroid field"));
        GlobalWarSaveState nullEconomy = NewMain();
        nullEconomy.Strategy!.Economy = null!;
        Assert.Contains(GlobalWarStateRules.ValidateState(nullEconomy), e => e.Contains("economy is null"));

        GlobalWarSaveState badOrder = NewMain();
        badOrder.Strategy!.Economy.ShipOrders.Add(new ShipOrderRecord
        {
            Id = 1, StationId = 999999, FactionId = StrategyFactions.CoalitionA, BlueprintId = "", Role = ShipRole.Combat, Class = ShipClass.Small, StartTick = 10, ReadyTick = 5
        });
        List<string> orderErrors = GlobalWarStateRules.ValidateState(badOrder);
        Assert.Contains(orderErrors, e => e.Contains("unknown stationId"));
        Assert.Contains(orderErrors, e => e.Contains("empty blueprintId"));
        Assert.Contains(orderErrors, e => e.Contains("readyTick before startTick"));
        Assert.Contains(orderErrors, e => e.Contains("nextOrderId"));

        GlobalWarSaveState badTuning = NewMain();
        badTuning.Strategy!.Tuning.DepositMaxOre = 0f;
        Assert.Contains(GlobalWarStateRules.ValidateState(badTuning), e => e.Contains("depositMaxOre"));
    }

    [Fact]
    public void CloneForSave_CopiesEconomyAndNewTuning_AndKeepsHash()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        s.Tick = 10;
        StationRecord station = s.Stations.First(st => st.FactionId == StrategyFactions.CoalitionA && st.DestroyedAtTick == 0);
        station.Inventory = StrategyInitializer.NewStationInventory();
        Assert.True(EconomyRules.TryPlaceOrder(s, station, "blueprint.small", ShipRole.Combat, ShipClass.Small, 10, s.Tuning, out _));
        DepositRules.MineOre(s.Economy.Deposits[0], 3.5f, 10, s.Tuning);
        s.Tuning.DepositRegenPerTick = 0.33f;
        s.Tuning.ShipyardBuildTicksSmall = 777;

        StrategyState clone = s.CloneForSave();
        Assert.Equal(StrategyHash.Compute(s), StrategyHash.Compute(clone));
        Assert.NotSame(s.Economy, clone.Economy);
        Assert.NotSame(s.Economy.Deposits[0], clone.Economy.Deposits[0]);
        Assert.NotSame(s.Economy.ShipOrders[0], clone.Economy.ShipOrders[0]);
        Assert.Equal(0.33f, clone.Tuning.DepositRegenPerTick);
        Assert.Equal(777, clone.Tuning.ShipyardBuildTicksSmall);
        clone.Economy.Deposits[0].Remaining = 0f;
        clone.Economy.ShipOrders[0].BlueprintId = "changed";
        Assert.True(s.Economy.Deposits[0].Remaining > 0f);
        Assert.Equal("blueprint.small", s.Economy.ShipOrders[0].BlueprintId);
    }
}
