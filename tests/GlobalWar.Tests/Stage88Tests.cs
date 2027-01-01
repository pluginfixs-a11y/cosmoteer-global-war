using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar;
using GlobalWar.Core.Company;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 8.8 (iteration 035): regression tests for the final stage-8 bughunt fixes:
/// convoy order id overflow/exhaustion guards, actual-taken shipyard spend, transport capacity
/// fail-closed, station rebuild resets capture immunity, wreck null backfill conservation.
/// </summary>
public class Stage88Tests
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

    private static Dictionary<int, StationRecord> Index(StrategyState state)
    {
        var map = new Dictionary<int, StationRecord>();
        foreach (StationRecord s in state.Stations) map[s.Id] = s;
        return map;
    }

    [Fact]
    public void EnsureEconomy_NextConvoyOrderId_AtMaxValue_ClampsWithoutOverflow()
    {
        var economy = new EconomyState();
        economy.NextConvoyOrderId = 0;
        economy.ConvoyOrders.Add(new ConvoyOrderRecord { Id = int.MaxValue, StationId = 1, FactionId = 0, Kind = ConvoyKind.Trade });
        EconomyRules.EnsureEconomy(economy);
        // Before the fix max + 1 overflowed to int.MinValue and the counter stayed invalid forever.
        Assert.Equal(int.MaxValue, economy.NextConvoyOrderId);
        // A normal id still backfills to max + 1.
        var normal = new EconomyState();
        normal.NextConvoyOrderId = 0;
        normal.ConvoyOrders.Add(new ConvoyOrderRecord { Id = 7, StationId = 1, FactionId = 0, Kind = ConvoyKind.Trade });
        EconomyRules.EnsureEconomy(normal);
        Assert.Equal(8, normal.NextConvoyOrderId);
    }

    [Fact]
    public void TryOrderConvoys_ExhaustedIdSpace_PlacesNoOrderAndConsumesNothing()
    {
        StrategyState state = NewState();
        state.Fleets.Clear();
        state.Events.Clear();
        // Reduce A to 5 convoys so the next replenishment tick would normally place an order.
        int keep = 0;
        state.Convoys = state.Convoys.Where(c => c.FactionId != 0 || keep++ < 5).ToList();
        foreach (StationRecord st in state.Stations) FillAll(st, 5000f);
        Dictionary<int, StationRecord> stations = Index(state);
        state.Economy.NextConvoyOrderId = int.MaxValue;
        int ordersBefore = state.Economy.ConvoyOrders.Count;
        float consumedBefore = state.Economy.Stats.Values.Sum(f => f.Consumed);
        float spendBefore = state.Economy.ShipyardSpend.TryGetValue(0, out float spendCur) ? spendCur : 0f;
        ConvoyCycle.TryOrderConvoys(state, Ctx(), stations, state.Tuning.ConvoyOrderIntervalTicks, state.Tuning);
        // Guard: no id overflow, no new order, no stock/spend mutation.
        Assert.Equal(int.MaxValue, state.Economy.NextConvoyOrderId);
        Assert.Equal(ordersBefore, state.Economy.ConvoyOrders.Count);
        Assert.Equal(consumedBefore, state.Economy.Stats.Values.Sum(f => f.Consumed));
        float spendAfter = state.Economy.ShipyardSpend.TryGetValue(0, out float spendNow) ? spendNow : 0f;
        Assert.Equal(spendBefore, spendAfter);
    }

    [Fact]
    public void TryOrderConvoys_SecondFactionAtMaxValueMinusOne_DoesNotOverflowCounter()
    {
        StrategyState state = NewState();
        state.Fleets.Clear();
        state.Events.Clear();
        // Both coalitions are below target with living yards and stocked stations.
        int keepA = 0;
        int keepB = 0;
        state.Convoys = state.Convoys.Where(c => c.FactionId == 0 ? keepA++ < 5 : (c.FactionId == 1 ? keepB++ < 5 : true)).ToList();
        foreach (StationRecord st in state.Stations) FillAll(st, 5000f);
        state.Economy.NextConvoyOrderId = int.MaxValue - 1;
        int ordersBefore = state.Economy.ConvoyOrders.Count;
        ConvoyCycle.TryOrderConvoys(state, Ctx(), Index(state), state.Tuning.ConvoyOrderIntervalTicks, state.Tuning);
        // First faction consumes MaxValue-1, second must stop with the counter clamped at MaxValue (never int.MinValue).
        Assert.Equal(int.MaxValue, state.Economy.NextConvoyOrderId);
        Assert.Equal(ordersBefore + 1, state.Economy.ConvoyOrders.Count);
        Assert.Contains(state.Economy.ConvoyOrders, o => o.Id == int.MaxValue - 1);
    }

    [Fact]
    public void StationRebuild_ResetsCaptureImmuneUntilTick()
    {
        StrategyState state = NewState();
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        FillAll(station, 100f);
        StrategySim.MarkStationDestroyedByShip(state, World.Value, station, StrategyFactions.CoalitionB, 50);
        station.DestroyedAtTick = 1;
        station.CaptureImmuneUntilTick = long.MaxValue / 2;
        state.Tick = 10800;
        StrategySim.Tick(state, Ctx());
        Assert.Equal(0, station.DestroyedAtTick);
        Assert.Equal(1f, station.Health);
        Assert.Equal(0, station.CaptureImmuneUntilTick);
    }

    [Fact]
    public void LoadCompanyCargo_ConvoyWithoutTransports_HasNoCapacityAndStaysLoading()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState state = save.Strategy!;
        state.Tick = 100;
        StationRecord from = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0 && s.Health > 0f);
        FillAll(from, 500f);
        state.Company!.Money = 100000;
        int moneyBefore = state.Company.Money;
        state.Company.Expenses = 0f;
        var convoy = new ConvoyRecord
        {
            Id = state.NextConvoyId++,
            FactionId = StrategyFactions.CoalitionA,
            Kind = ConvoyKind.Trade,
            State = ConvoyState.Loading,
            FromStationId = from.Id,
            ToStationId = from.Id,
            IsPlayerCompany = true,
            Position = from.Position,
        };
        state.Convoys.Add(convoy);
        bool depart = CompanyCycle.LoadCompanyCargo(state, Ctx(), convoy, from, 100, state.Tuning, PriceTable.Build(state, World.Value, state.Tuning));
        Assert.False(depart);
        Assert.Empty(convoy.Cargo);
        Assert.Equal(moneyBefore, state.Company.Money);
        Assert.Equal(0f, state.Company.Expenses);
    }

    [Fact]
    public void NormalizeWrecksV6_RemovesNullRecordsAndCompensatesConservation()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        s.Tick = 10;
        s.Wrecks!.Add(null!);
        s.Economy!.WrecksCreated = 1;
        s.Economy.WrecksSalvaged = 0;
        s.Economy.WrecksExpired = 0;
        s.Economy.WrecksDiscarded = 0;
        Assert.Contains(GlobalWarStateRules.ValidateState(save), e => e.Contains("is null"));
        GlobalWarStateRules.NormalizeWrecksV6(s);
        Assert.Empty(s.Wrecks);
        Assert.Equal(1, s.Economy.WrecksDiscarded);
        Assert.Equal(1, s.Economy.WrecksCreated);
        // Conservation (created == salvaged+expired+discarded+active) holds after the backfill.
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
    }
}
