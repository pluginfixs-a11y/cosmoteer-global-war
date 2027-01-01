using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GlobalWar;
using GlobalWar.Core.Company;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 8.4 (iteration 030): player trade company - convoy assembly, trade cycle (Q75 sell / BuyPrice buy),
/// pirate robberies/losses, enemy B attacks/alerts, manual trade, money rules (game-free), schema v6
/// compatibility, events/strings and determinism.
/// </summary>
public class Stage84Tests
{
    private const ulong Seed = 123456789UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static GlobalWarSaveState NewMain() => GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);

    private static StationRecord St(int id, int faction, float x, float y, float stock = 1000f)
    {
        var s = new StationRecord
        {
            Id = id,
            FactionId = faction,
            Kind = StrategicPointKind.Station,
            Position = new WorldVector2(x, y),
            Health = 1f,
            DestroyedAtTick = 0,
            RadiusMeters = 800f,
            Inventory = new SortedDictionary<string, float>(StringComparer.Ordinal)
        };
        foreach (string key in ResourceCatalog.Ids) s.Inventory[key] = stock;
        return s;
    }

    private static StrategyState Mini(params StationRecord[] stations)
    {
        var state = new StrategyState { Seed = Seed, Tick = 100, Tuning = new StrategyTuning() };
        state.Economy = new EconomyState();
        EconomyRules.EnsureEconomy(state.Economy);
        state.Company = new CompanyState { Money = 100_000 };
        state.NextConvoyId = 100;
        state.NextShipId = 1000;
        state.NextStationId = 500;
        state.NextFleetId = 1;
        state.Factions = FactionState.CreateInitial();
        state.War = new WarState();
        state.War.News = new List<WarNews>();
        state.War.Stats = new WarStats();
        state.Stations.AddRange(stations);
        state.Stations.Sort((a, b) => a.Id.CompareTo(b.Id));
        return state;
    }

    private static Dictionary<int, StationRecord> Index(StrategyState state)
    {
        var dict = new Dictionary<int, StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++) dict[state.Stations[i].Id] = state.Stations[i];
        return dict;
    }

    /// <summary>Full-world strategy state stripped to two close Coalition A stations for tick-level tests.</summary>
    private static StrategyState TickState(out StrategyTickContext ctx, int fromFaction = 0, int toFaction = 0, float distance = 1000f)
    {
        StrategyState state = StrategyInitializer.Create(Seed, Radius, World.Value);
        state.Fleets.Clear();
        state.Convoys.Clear();
        state.Stations.Clear();
        state.Events.Clear();
        state.Company = new CompanyState { Money = 100_000 };
        state.Tuning.PirateRaidChanceElsewhere = 0f;
        state.Tuning.PirateRaidChanceInPirateRegion = 0f;
        state.Tuning.PirateBattleRobberyChanceWin = 0f;
        state.Tuning.PirateBattleRobberyChanceLose = 0f;
        state.Tuning.ConvoyRaidShipLossChance = 0f;
        state.Tuning.PirateRaidCargoLossFraction = 0f;
        state.Stations.Add(St(1, fromFaction, 300_000f, 0f));
        state.Stations.Add(St(2, toFaction, 300_000f + distance, 0f));
        state.NextStationId = 100;
        state.NextConvoyId = 100;
        state.NextShipId = 1000;
        ctx = new StrategyTickContext { World = World.Value };
        return state;
    }

    private static ConvoyRecord TradeA(StrategyState state) => state.Convoys.First(c => c.FactionId == StrategyFactions.CoalitionA && c.Kind == ConvoyKind.Trade && !c.IsPlayerCompany);

    private static void RunTicks(StrategyState state, StrategyTickContext ctx, int n)
    {
        for (int i = 0; i < n; i++) StrategySim.Tick(state, ctx);
    }

    private static int Assemble(StrategyState state, int from, int to, int transports = 2, int escorts = 2, SortedDictionary<string, float>? cargo = null, string? tbp = null, string? ebp = null)
    {
        var req = new CompanyConvoyRequest
        {
            FromStationId = from,
            ToStationId = to,
            Transports = transports,
            Escorts = escorts,
            Cargo = cargo,
            TransportBlueprintId = tbp,
            EscortBlueprintId = ebp
        };
        Assert.True(CompanyRules.TryAssembleConvoy(state, World.Value, req, state.Tick, state.Tuning, out int id, out string error), "assemble failed: " + error);
        return id;
    }

    // 1. Assembly: charges equipment (+ cargo + operating when cargo given), creates Coalition A company convoy.
    [Fact]
    public void Assemble_ChargesMoney_EquipmentCargoOperating_CreatesCompanyConvoy()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f));
        int moneyBefore = state.Company!.Money;
        int id = Assemble(state, 1, 2);
        Assert.True(id > 0);
        Assert.Equal(1, state.Company.ConvoysSent);
        Assert.Equal(4, state.Economy!.ShipsBuilt);
        Assert.True(state.Company.Expenses > 0f);
        Assert.Equal(moneyBefore - (int)MathF.Ceiling(state.Company.Expenses - 1e-4f), state.Company.Money);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        Assert.True(convoy.IsPlayerCompany);
        Assert.Equal(FactionModel.CoalitionA, convoy.FactionId);
        Assert.Equal(ConvoyKind.Trade, convoy.Kind);
        Assert.Equal(ConvoyState.Loading, convoy.State);
        Assert.Equal(2, convoy.ToStationId);
        Assert.Equal(4, convoy.Ships.Count);
        Assert.All(convoy.Ships, s => Assert.Equal(FactionModel.CoalitionA, s.FactionId));
        Assert.Equal(2, convoy.Ships.Count(s => s.Role == ShipRole.Transport && s.Class == ShipClass.Civilian));
        Assert.Equal(2, convoy.Ships.Count(s => s.Role == ShipRole.Escort && s.Class == ShipClass.Medium));
        foreach (ShipRecord ship in convoy.Ships)
        {
            string bx = StrategyFactions.BlueprintFactionFor(FactionModel.CoalitionA);
            bool ok = ship.Role == ShipRole.Escort
                ? BlueprintCatalog.ForEscort(bx).Contains(ship.BlueprintId)
                : BlueprintCatalog.ForClass(bx, ShipClass.Civilian).Contains(ship.BlueprintId);
            Assert.True(ok, "unexpected blueprint " + ship.BlueprintId);
        }
        // Explicit blueprints from the request are applied to every ship of the role.
        int id2 = Assemble(state, 1, 2, tbp: "Auklet", ebp: "Black Knight");
        ConvoyRecord convoy2 = CompanyRules.FindConvoy(state, id2)!;
        Assert.All(convoy2.Ships.Where(s => s.Role == ShipRole.Transport), s => Assert.Equal("Auklet", s.BlueprintId));
        Assert.All(convoy2.Ships.Where(s => s.Role == ShipRole.Escort), s => Assert.Equal("Black Knight", s.BlueprintId));
        // Explicit cargo: paid at BuyPrice, moved into the hold, transported metric recorded; operating charged in assembly.
        var cargo = new SortedDictionary<string, float>(StringComparer.Ordinal) { [ResourceKind.Iron] = 20f };
        float expBefore = state.Company.Expenses;
        var prices = PriceTable.Build(state, World.Value, state.Tuning);
        double eq = 0.0;
        foreach (KeyValuePair<string, float> kv in EconomyRules.GetShipCost(ShipClass.Civilian, ShipRole.Transport, state.Tuning).Resources)
            eq += (double)kv.Value * EconomyCycle.PriceAt(prices, 1, kv.Key) * 2;
        foreach (KeyValuePair<string, float> kv in EconomyRules.GetShipCost(ShipClass.Medium, ShipRole.Escort, state.Tuning).Resources)
            eq += (double)kv.Value * EconomyCycle.PriceAt(prices, 1, kv.Key) * 2;
        double buy = 20.0 * PriceTable.BuyPrice(EconomyCycle.PriceAt(prices, 1, ResourceKind.Iron));
        int expectedPaid = (int)MathF.Ceiling(EconomyRules.Round2((float)(eq + buy + state.Tuning.CompanyTripExpensePerShip * 4)) - 1e-4f);
        int id3 = Assemble(state, 1, 2, cargo: cargo);
        ConvoyRecord convoy3 = CompanyRules.FindConvoy(state, id3)!;
        Assert.Equal(20f, convoy3.Cargo[ResourceKind.Iron], 3);
        Assert.Equal(980f, state.Stations[0].Inventory[ResourceKind.Iron], 3);
        Assert.Equal(expectedPaid, (int)MathF.Round(state.Company.Expenses - expBefore));
        Assert.Equal(20f, state.Economy.Stats[ResourceKind.Iron].Transported, 3);
    }

    // 2. Fails closed: every validation error leaves the state untouched; hold overflow and partial stock are rejected.
    [Fact]
    public void Assemble_FailsClosed_NoMoney_NoStock_BadComposition_BadStation_BadCargo_Atomic()
    {
        void Check(string expected, Action<StrategyState> arrange, CompanyConvoyRequest req)
        {
            StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f), St(3, FactionModel.Pirates, 2000f, 0f));
            arrange(state);
            int money = state.Company!.Money;
            float expenses = state.Company.Expenses;
            int sent = state.Company.ConvoysSent;
            int convoys = state.Convoys.Count;
            float iron = state.Stations[0].Inventory[ResourceKind.Iron];
            Assert.False(CompanyRules.TryAssembleConvoy(state, World.Value, req, 100, state.Tuning, out int id, out string error));
            Assert.Equal(expected, error);
            Assert.Equal(0, id);
            Assert.Equal(money, state.Company.Money);
            Assert.Equal(expenses, state.Company.Expenses);
            Assert.Equal(sent, state.Company.ConvoysSent);
            Assert.Equal(convoys, state.Convoys.Count);
            Assert.Equal(iron, state.Stations[0].Inventory[ResourceKind.Iron], 3);
        }
        CompanyConvoyRequest Req(int from = 1, int to = 2, int transports = 2, int escorts = 2, SortedDictionary<string, float>? cargo = null, string? tbp = null) =>
            new CompanyConvoyRequest { FromStationId = from, ToStationId = to, Transports = transports, Escorts = escorts, Cargo = cargo, TransportBlueprintId = tbp };

        Check("bad-cargo", _ => { }, Req(cargo: new SortedDictionary<string, float> { ["iron"] = 0f }));
        // Hold overflow: sum Round3 > 40 * transports (2 transports -> 80).
        Check("bad-cargo", _ => { }, Req(cargo: new SortedDictionary<string, float> { ["iron"] = 50f, ["copper"] = 50f }));
        Check("unknown-resource", _ => { }, Req(cargo: new SortedDictionary<string, float> { ["cheese"] = 1f }));
        // Inventory guard before mutations: TakeStock is partial, so only a full stock check is atomic.
        Check("no-stock", s => s.Stations[0].Inventory[ResourceKind.Iron] = 10f, Req(cargo: new SortedDictionary<string, float> { ["iron"] = 50f }));
        Check("bad-composition", _ => { }, Req(transports: 1));
        Check("bad-composition", _ => { }, Req(escorts: 5));
        Check("no-station", _ => { }, Req(from: 999));
        Check("not-allowed", _ => { }, Req(to: 3));
        Check("no-endpoints", _ => { }, Req(to: 1));
        Check("bad-blueprint", _ => { }, Req(tbp: "NoSuchShip"));
        Check("no-money", s => s.Company!.Money = 0, Req());
    }

    // 3. No convoy limit: the company assembles as many convoys as its money allows.
    [Fact]
    public void Assemble_NoConvoyLimit_AssemblesWhileMoneyAllows()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f));
        state.Company!.Money = 1_000_000;
        int built = 0;
        while (built < 20 && CompanyRules.TryAssembleConvoy(state, World.Value,
            new CompanyConvoyRequest { FromStationId = 1, ToStationId = 2, Transports = 2, Escorts = 2 }, state.Tick, state.Tuning, out _, out _))
        {
            built++;
        }
        Assert.True(built > state.Tuning.ConvoyMaxOrdersPerFaction + 2, "built " + built);
        // Eventually money runs out -> no-money, nothing more assembled.
        state.Company.Money = 0;
        Assert.False(CompanyRules.TryAssembleConvoy(state, World.Value,
            new CompanyConvoyRequest { FromStationId = 1, ToStationId = 2, Transports = 2, Escorts = 2 }, state.Tick, state.Tuning, out _, out string error));
        Assert.Equal("no-money", error);
        Assert.Equal(built, state.Company.ConvoysSent);
    }

    // 4. Full company trade cycle: buy in Loading, travel, sell at Q75 in Unloading, ConvoyArrived, return, buy again.
    [Fact]
    public void TradeCycle_Company_Arrives_SellsQ75_Income_ConvoyArrived_Event_NextTripBuys()
    {
        StrategyState state = TickState(out StrategyTickContext ctx);
        StationRecord from = state.Stations[0];
        StationRecord to = state.Stations[1];
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        int expensesAfterAssemble = (int)MathF.Round(state.Company!.Expenses);
        RunTicks(state, ctx, StrategyConstants.LoadTicks + 2);
        Assert.Equal(ConvoyState.EnRoute, convoy.State);
        Assert.NotEmpty(convoy.Cargo);
        Assert.True(state.Company.Expenses > expensesAfterAssemble, "cargo/operating must be charged in Loading");
        int moneyBeforeSale = state.Company.Money;
        int guard = 0;
        while (state.Company.ConvoysArrived == 0 && guard++ < 300) StrategySim.Tick(state, ctx);
        Assert.Equal(1, state.Company.ConvoysArrived);
        Assert.True(state.Company.Income > 0f);
        Assert.True(state.Company.Money > moneyBeforeSale);
        Assert.True(to.Inventory.Values.Sum() > 7 * 1000f + 0.01f);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.ConvoyArrived && e.Summary.Contains("convoy=C" + id) && e.Summary.Contains("station=2"));
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.ConvoyRaided);
        Assert.Equal(ConvoyState.Returning, convoy.State);
        Assert.Empty(convoy.Cargo);
        // Return home, wait LoadTicks for the next trip: cargo is bought again (Expenses grows) at BuyPrice.
        float expensesAfterTrip = state.Company.Expenses;
        guard = 0;
        while (!(convoy.State == ConvoyState.Loading) && guard++ < 200) StrategySim.Tick(state, ctx);
        Assert.Equal(ConvoyState.Loading, convoy.State);
        RunTicks(state, ctx, StrategyConstants.LoadTicks + 2);
        Assert.Equal(ConvoyState.EnRoute, convoy.State);
        Assert.NotEmpty(convoy.Cargo);
        Assert.True(state.Company.Expenses > expensesAfterTrip, "second trip must buy cargo again");
        Assert.Equal(0f, convoy.TripCost, 3);
        Assert.True(state.Economy!.Stats[ResourceKind.Supplies].Consumed > 0f, "trip supplies are consumed at departure");
        Assert.True(state.Economy.Stats[ResourceKind.Fuel].Consumed > 0f, "trip fuel is consumed at departure");
    }

    // 5. Pirate robbery of a company convoy: counters, base-price loss, ConvoyRobbed event (not ConvoyRaided), alert/patrol reaction.
    [Fact]
    public void PiratesRobCompanyConvoy_Loss_ConvoyRobbed_Event_Counters_AlertPatrol()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f), St(3, FactionModel.Pirates, 500f, 0f, 0f));
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        convoy.State = ConvoyState.EnRoute;
        convoy.Position = new WorldVector2(500f, 0f);
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 40f;
        convoy.Cargo[ResourceKind.Copper] = 20f;
        state.Tuning.PirateRaidChanceInPirateRegion = 1f;
        state.Tuning.PirateRaidCargoLossFraction = 0.5f;
        state.Tuning.ConvoyRaidShipLossChance = 1f;
        int shipsBefore = convoy.Ships.Count;
        var alerts = new List<ConvoyAlert>();
        Assert.True(ConvoyRaidRules.TryRobInTransit(state, convoy, 50, state.Tuning, alerts));
        Assert.Equal(20f, convoy.Cargo[ResourceKind.Iron], 2);
        Assert.Equal(10f, convoy.Cargo[ResourceKind.Copper], 2);
        Assert.Equal(1, state.Company!.ConvoysRobbed);
        Assert.Equal(30f, state.Company.CargoLostUnits, 3);
        float expectedValue = EconomyRules.Round2(EconomyRules.Round2(20f * ResourceCatalog.BasePrice(ResourceKind.Iron)) + EconomyRules.Round2(10f * ResourceCatalog.BasePrice(ResourceKind.Copper)));
        Assert.Equal(expectedValue, state.Company.CargoLostValue, 2);
        Assert.Equal(1, state.Economy!.ConvoysRobbed);
        Assert.Equal(30f, state.Economy.ConvoyCargoLost, 3);
        Assert.Single(state.Events, e => e.Kind == StrategyEventKind.ConvoyRobbed && e.Summary.Contains("robbed convoy=C" + id));
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.ConvoyRaided);
        ConvoyAlert alert = Assert.Single(alerts);
        Assert.Equal(id, alert.ConvoyId);
        Assert.Equal(FactionModel.CoalitionA, alert.FactionId);
        // Patrol reaction: a Coalition A patrol fleet within the distress radius is dispatched.
        var fleet = new FleetRecord
        {
            Id = 7, FactionId = FactionModel.CoalitionA, Kind = FleetKind.Small, State = FleetState.Patrol,
            Position = new WorldVector2(5000f, 0f), PatrolCenter = new WorldVector2(5000f, 0f), HomeStationId = 1
        };
        fleet.Ships.Add(new ShipRecord { Id = 9001, FactionId = FactionModel.CoalitionA, Role = ShipRole.Combat, Class = ShipClass.Small, HealthFraction = 1f, Supplies = 100f });
        state.Fleets.Add(fleet);
        ConvoyCycle.TickAlerts(state, alerts, 50, state.Tuning);
        Assert.Equal(FleetState.EnRoute, fleet.State);
        Assert.Equal(1, state.Economy.ConvoyResponses);
        // Ship loss from the robbery is counted for the company (one ship lost).
        Assert.Equal(shipsBefore - 1, convoy.Ships.Count);
        Assert.Equal(1, state.Company.ShipsLost);
        Assert.True(state.Company.ShipLostValue > 0f);
    }

    // 6. Company convoy destroyed: all remaining cargo written off, ConvoysLost once, ship losses, single ConvoyRobbed event.
    [Fact]
    public void CompanyConvoyDestroyed_AllCargoLoss_ConvoysLost_ShipLostValue_OneEvent()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f));
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 12f;
        convoy.Cargo[ResourceKind.Gold] = 4f;
        int ships = convoy.Ships.Count;
        var losses = convoy.Ships.Select(s => new ShipLoss(s.Id, convoy.Position)).ToArray();
        Assert.Equal(ships, StrategySim.NotifyShipsLost(state, losses, 60));
        Assert.DoesNotContain(state.Convoys, c => c.Id == id);
        Assert.Equal(1, state.Company!.ConvoysLost);
        Assert.Equal(ships, state.Company.ShipsLost);
        Assert.True(state.Company.ShipLostValue > 0f);
        Assert.Equal(12f, state.Company.CargoLostUnits - 4f, 3);
        float expected = EconomyRules.Round2(EconomyRules.Round2(12f * ResourceCatalog.BasePrice(ResourceKind.Iron)) + EconomyRules.Round2(4f * ResourceCatalog.BasePrice(ResourceKind.Gold)));
        Assert.Equal(expected, state.Company.CargoLostValue, 2);
        Assert.Single(state.Events, e => e.Kind == StrategyEventKind.ConvoyRobbed && e.Summary.Contains("convoy-lost"));
        Assert.Equal(16f, state.Economy!.ConvoyCargoLost, 3);

        // End-of-tick cleanup path (ships already empty) and no-endpoints removal both count ConvoysLost once.
        StrategyState tickState = TickState(out StrategyTickContext ctx);
        int id2 = Assemble(tickState, 1, 2);
        ConvoyRecord c2 = CompanyRules.FindConvoy(tickState, id2)!;
        c2.Ships.Clear();
        StrategySim.Tick(tickState, ctx);
        Assert.DoesNotContain(tickState.Convoys, c => c.Id == id2);
        Assert.Equal(1, tickState.Company!.ConvoysLost);
        Assert.Single(tickState.Events, e => e.Kind == StrategyEventKind.ConvoyRobbed && e.Summary.Contains("convoy-lost"));

        StrategyState noEnds = TickState(out StrategyTickContext ctx2);
        int id3 = Assemble(noEnds, 1, 2);
        int noEndShips = CompanyRules.FindConvoy(noEnds, id3)!.Ships.Count;
        foreach (StationRecord s in noEnds.Stations) { s.DestroyedAtTick = 5; s.Health = 0f; }
        StrategySim.Tick(noEnds, ctx2);
        Assert.DoesNotContain(noEnds.Convoys, c => c.Id == id3);
        Assert.Equal(1, noEnds.Company!.ConvoysLost);
        // R1: the ships of a no-endpoints-dropped company convoy are still a company loss.
        Assert.Equal(noEndShips, noEnds.Company.ShipsLost);
        Assert.True(noEnds.Company.ShipLostValue > 0f);
        Assert.Contains(noEnds.Events, e => e.Kind == StrategyEventKind.ConvoyRobbed && e.Summary.Contains("cause=no-endpoints"));
    }

    // 7. Enemy B attacks a company convoy: auto-battle and real battle losses + patrol alert; no attacks after B capitulation.
    [Fact]
    public void EnemyB_AttacksCompanyConvoy_AutoAndRealBattle_AlertPatrols_AfterCapitulationNoAttack()
    {
        StrategyState state = TickState(out StrategyTickContext ctx);
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        convoy.State = ConvoyState.EnRoute;
        convoy.Position = new WorldVector2(300_100f, 0f);
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 20f;
        var bFleet = new FleetRecord
        {
            Id = 20, FactionId = FactionModel.CoalitionB, Kind = FleetKind.Medium, State = FleetState.Patrol,
            Position = new WorldVector2(300_100f, 0f), PatrolCenter = new WorldVector2(300_100f, 0f), HomeStationId = 2
        };
        for (int i = 0; i < 6; i++)
        {
            bFleet.Ships.Add(new ShipRecord { Id = 8000 + i, FactionId = FactionModel.CoalitionB, Role = ShipRole.Combat, Class = ShipClass.Medium, HealthFraction = 1f, Supplies = 100f });
        }
        state.Fleets.Add(bFleet);
        // Patrol stays outside the 8 km contact radius of the fight (20 km away) but within the 60 km distress radius.
        var patrol = new FleetRecord
        {
            Id = 21, FactionId = FactionModel.CoalitionA, Kind = FleetKind.Small, State = FleetState.Patrol,
            Position = new WorldVector2(300_100f, 20_000f), PatrolCenter = new WorldVector2(300_100f, 20_000f), HomeStationId = 1
        };
        patrol.Ships.Add(new ShipRecord { Id = 8100, FactionId = FactionModel.CoalitionA, Role = ShipRole.Combat, Class = ShipClass.Small, HealthFraction = 1f, Supplies = 100f });
        state.Fleets.Add(patrol);
        state.Tuning.ConvoyDistressRadiusMeters = 60_000f;
        state.Tuning.PirateRaidChanceElsewhere = 0f;
        StrategySim.Tick(state, ctx);
        Assert.True(state.Company!.ShipsLost > 0, "B must damage the company convoy in the abstract auto-battle");
        Assert.True(state.Company.ShipLostValue > 0f);
        Assert.True(patrol.ConvoyResponseUntilTick > 0, "Coalition A patrol must react to a B attack alert");
        Assert.True(state.Economy!.ConvoyResponses > 0);

        // Real battle (13-arg overload) with a company convoy vs B: alert raised.
        StrategyState mini = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f));
        int id2 = Assemble(mini, 1, 2);
        ConvoyRecord c2 = CompanyRules.FindConvoy(mini, id2)!;
        var bFleet2 = new FleetRecord { Id = 30, FactionId = FactionModel.CoalitionB, Kind = FleetKind.Medium, Position = new WorldVector2(0f, 0f), HomeStationId = 2 };
        bFleet2.Ships.Add(new ShipRecord { Id = 8700, FactionId = FactionModel.CoalitionB, Role = ShipRole.Combat, Class = ShipClass.Medium, HealthFraction = 1f });
        mini.Fleets.Add(bFleet2);
        var alerts = new List<ConvoyAlert>();
        Assert.True(StrategySim.ResolveRealBattle(mini, World.Value, StrategyRecordKind.Convoy, id2, StrategyRecordKind.Fleet, 30, FactionModel.CoalitionB, 50, 0, 1, FactionModel.CoalitionA, FactionModel.CoalitionB, alerts));
        ConvoyAlert alert = Assert.Single(alerts);
        Assert.Equal(id2, alert.ConvoyId);
        Assert.Equal(FactionModel.CoalitionA, alert.FactionId);

        // After B capitulation contacts no longer happen (IsHostile false) and B stations become allowed endpoints.
        StrategyState after = TickState(out StrategyTickContext ctx2);
        after.War!.CoalitionBCapitulated = true;
        after.War.CoalitionACapitulated = false;
        after.War.WinnerFactionId = FactionModel.CoalitionA;
        after.War.CapitulatedTick = 10;
        int id3 = Assemble(after, 1, 2);
        ConvoyRecord c3 = CompanyRules.FindConvoy(after, id3)!;
        c3.State = ConvoyState.EnRoute;
        c3.Position = new WorldVector2(300_100f, 0f);
        c3.Cargo.Clear();
        c3.Cargo[ResourceKind.Iron] = 20f;
        var bFleet3 = new FleetRecord
        {
            Id = 40, FactionId = FactionModel.CoalitionB, Kind = FleetKind.Small, State = FleetState.Patrol,
            Position = new WorldVector2(300_100f, 0f), PatrolCenter = new WorldVector2(300_100f, 0f), HomeStationId = 2
        };
        bFleet3.Ships.Add(new ShipRecord { Id = 8800, FactionId = FactionModel.CoalitionB, Role = ShipRole.Combat, Class = ShipClass.Small, HealthFraction = 1f, Supplies = 100f });
        after.Fleets.Add(bFleet3);
        int lostBefore = after.Company!.ShipsLost;
        int shipsBefore = c3.Ships.Count;
        StrategySim.Tick(after, ctx2);
        Assert.Equal(shipsBefore, c3.Ships.Count);
        Assert.Equal(lostBefore, after.Company.ShipsLost);
    }

    // 8. Q81 reroute/abort for a company convoy: threat on To aborts the trip, cargo stays on board, no TradeCost change.
    [Fact]
    public void Q81_CompanyReroute_AndAbort_KeepsCargo_NoTradeCost()
    {
        StationRecord from = St(1, 0, 0f, 0f);
        StationRecord to = St(2, 0, 50_000f, 0f);
        StationRecord safe = St(3, 0, 0f, 50_000f);
        StationRecord alt = St(4, 0, 0f, 30_000f);
        StrategyState state = Mini(from, to, safe, alt);
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        convoy.State = ConvoyState.EnRoute;
        convoy.Position = new WorldVector2(0f, 0f);
        convoy.NextRouteCheckTick = 0;
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 20f;
        var pirateFleet = new FleetRecord { Id = 5, FactionId = FactionModel.Pirates, Kind = FleetKind.Pirate, Position = to.Position, State = FleetState.Patrol };
        pirateFleet.Ships.Add(new ShipRecord { Id = 7001, FactionId = FactionModel.Pirates, Role = ShipRole.Combat, Class = ShipClass.Small, HealthFraction = 1f, Supplies = 100f });
        state.Fleets.Add(pirateFleet);
        var ctx = new StrategyTickContext { World = World.Value };
        float tradeCostBefore = 0f;
        ConvoyRoutes.RerouteOnDanger(state, ctx, Index(state), convoy, 10, state.Tuning);
        Assert.True(convoy.Aborted);
        Assert.Equal(ConvoyState.Returning, convoy.State);
        Assert.Equal(2, convoy.LastAbortedToStationId);
        Assert.Equal(1, state.Economy!.ConvoysAborted);
        Assert.Equal(20f, convoy.Cargo[ResourceKind.Iron], 3);
        Assert.Equal(tradeCostBefore, state.Economy.TradeCost.TryGetValue(0, out float tc) ? tc : 0f, 3);

        // Return home through the real tick: no ReturnAbortedCargo for the company (cargo stays on board; TradeCost untouched).
        StrategyState tickState = TickState(out StrategyTickContext ctx2);
        StationRecord tfrom = tickState.Stations[0];
        StationRecord tto = tickState.Stations[1];
        int id2 = Assemble(tickState, 1, 2);
        ConvoyRecord c2 = CompanyRules.FindConvoy(tickState, id2)!;
        c2.State = ConvoyState.Returning;
        c2.Aborted = true;
        c2.Position = tfrom.Position;
        c2.Cargo.Clear();
        c2.Cargo[ResourceKind.Iron] = 20f;
        tickState.Economy!.TradeCost[0] = 7f;
        tickState.Tick = 100;
        RunTicks(tickState, ctx2, 1);
        Assert.False(c2.Aborted);
        Assert.Equal(ConvoyState.Loading, c2.State);
        // Nothing returned into the stock: only the 0.01/tick station production may have been added.
        Assert.True(tfrom.Inventory[ResourceKind.Iron] < 1000.05f, "cargo must not be returned to the home stock");
        Assert.Equal(7f, tickState.Economy.TradeCost[0], 3);
        Assert.Equal(20f, c2.Cargo[ResourceKind.Iron], 3);
        // Next departure with the same cargo: no new purchase (Expenses unchanged), cargo still on board.
        float expensesBefore = tickState.Company!.Expenses;
        RunTicks(tickState, ctx2, StrategyConstants.LoadTicks + 2);
        Assert.Equal(ConvoyState.EnRoute, c2.State);
        Assert.Equal(20f, c2.Cargo[ResourceKind.Iron], 3);
        Assert.Equal(expensesBefore, tickState.Company.Expenses, 2);
        Assert.Equal(7f, tickState.Economy.TradeCost[0], 3);
    }

    // 9. Manual sell: station stock (Coalition A only) and convoy cargo (within dock radius), Q75 price, overflow, errors.
    [Fact]
    public void ManualSell_FromStationStock_AndFromConvoyCargo_Q75Price_Overflow_Errors()
    {
        StrategyState state = Mini(St(1, 0, 300_000f, 0f), St(2, 0, 300_100f, 0f), St(3, FactionModel.Pirates, 300_200f, 0f), St(4, FactionModel.CoalitionB, 300_150f, 0f));
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        convoy.Position = state.Stations[0].Position;
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 30f;
        StationRecord a = CompanyRules.FindStation(state, 1)!;
        StationRecord b = CompanyRules.FindStation(state, 4)!;
        var prices = PriceTable.Build(state, World.Value, state.Tuning);
        float priceA = EconomyCycle.PriceAt(prices, 1, ResourceKind.Iron);
        // Station stock of Coalition A.
        int moneyBefore = state.Company!.Money;
        Assert.True(CompanyTrade.TryManualSell(state, World.Value, 1, 0, ResourceKind.Iron, 20f, 100, state.Tuning, out float revenue, out string error), error);
        Assert.Equal(EconomyRules.Round2(20f * priceA), revenue, 2);
        Assert.Equal(moneyBefore + revenue, state.Company.Money);
        Assert.Equal(revenue, state.Company.Income, 2);
        Assert.Equal(980f, a.Inventory[ResourceKind.Iron], 3);
        // Convoy cargo sold at a Coalition A station within the dock radius.
        Assert.True(CompanyTrade.TryManualSell(state, World.Value, 1, id, ResourceKind.Iron, 10f, 100, state.Tuning, out float rev2, out error), error);
        Assert.Equal(EconomyRules.Round2(10f * priceA), rev2, 2);
        Assert.Equal(20f, convoy.Cargo[ResourceKind.Iron], 3);
        Assert.Equal(990f, a.Inventory[ResourceKind.Iron], 3);
        // B after capitulation: allowed as a cargo sale station, but its station stock is never drained (D4).
        state.War!.CoalitionBCapitulated = true;
        state.War.WinnerFactionId = FactionModel.CoalitionA;
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 4, 0, ResourceKind.Iron, 5f, 100, state.Tuning, out _, out error));
        Assert.Equal("not-allowed", error);
        Assert.Equal(1000f, b.Inventory[ResourceKind.Iron], 3);
        convoy.Position = b.Position;
        Assert.True(CompanyTrade.TryManualSell(state, World.Value, 4, id, ResourceKind.Iron, 5f, 100, state.Tuning, out _, out error), error);
        Assert.Equal(15f, convoy.Cargo[ResourceKind.Iron], 3);
        Assert.Equal(1005f, b.Inventory[ResourceKind.Iron], 3);
        // Errors leave the state unchanged.
        int money = state.Company.Money;
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 1, 0, "cheese", 5f, 100, state.Tuning, out _, out error));
        Assert.Equal("unknown-resource", error);
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 1, 0, ResourceKind.Iron, 0.0004f, 100, state.Tuning, out _, out error));
        Assert.Equal("bad-amount", error);
        a.Inventory[ResourceKind.Iron] = 0f;
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 1, 0, ResourceKind.Iron, 5f, 100, state.Tuning, out _, out error));
        Assert.Equal("no-cargo", error);
        Assert.Equal(money, state.Company.Money);
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 999, 0, ResourceKind.Iron, 5f, 100, state.Tuning, out _, out error));
        Assert.Equal("no-station", error);
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 3, id, ResourceKind.Iron, 5f, 100, state.Tuning, out _, out error));
        Assert.Equal("not-allowed", error);
        // Convoy source: too far, missing cargo, full station (no-space, hold untouched).
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 1, id, ResourceKind.Copper, 5f, 100, state.Tuning, out _, out error));
        Assert.Equal("no-cargo", error);
        state.War.CoalitionBCapitulated = false;
        ConvoyRecord c = convoy;
        c.Position = new WorldVector2(500_000f, 0f);
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 1, id, ResourceKind.Iron, 5f, 100, state.Tuning, out _, out error));
        Assert.Equal("too-far", error);
        c.Position = a.Position;
        a.Inventory[ResourceKind.Iron] = EconomyRules.OverflowCap;
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 1, id, ResourceKind.Iron, 5f, 100, state.Tuning, out _, out error));
        Assert.Equal("no-space", error);
        Assert.Equal(15f, c.Cargo[ResourceKind.Iron], 3);
        Assert.Equal(money, state.Company.Money);
    }

    // 10. Manual buy: BuyPrice spread, destination stock, Expenses, errors.
    [Fact]
    public void ManualBuy_BuyPriceSpread_DestStock_Expenses_Errors()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f), St(3, FactionModel.Pirates, 2000f, 0f));
        StationRecord market = state.Stations[0];
        StationRecord dest = state.Stations[1];
        var prices = PriceTable.Build(state, World.Value, state.Tuning);
        float price = EconomyCycle.PriceAt(prices, 1, ResourceKind.Iron);
        float buyPrice = PriceTable.BuyPrice(price);
        Assert.True(buyPrice > price, "BuyPrice adds the 5% spread");
        int moneyBefore = state.Company!.Money;
        Assert.True(CompanyTrade.TryManualBuy(state, World.Value, 1, ResourceKind.Iron, 20f, 2, 100, state.Tuning, out float cost, out string error), error);
        float expectedCost = EconomyRules.Round2(20f * buyPrice);
        int paid = (int)MathF.Ceiling(expectedCost - 1e-4f);
        Assert.Equal(expectedCost, cost, 2);
        Assert.Equal(moneyBefore - paid, state.Company.Money);
        Assert.Equal(paid, (int)MathF.Round(state.Company.Expenses));
        Assert.Equal(980f, market.Inventory[ResourceKind.Iron], 3);
        Assert.Equal(1020f, dest.Inventory[ResourceKind.Iron], 3);
        // Errors.
        int money = state.Company.Money;
        Assert.False(CompanyTrade.TryManualBuy(state, World.Value, 1, "cheese", 5f, 2, 100, state.Tuning, out _, out error));
        Assert.Equal("unknown-resource", error);
        Assert.False(CompanyTrade.TryManualBuy(state, World.Value, 1, ResourceKind.Iron, 0f, 2, 100, state.Tuning, out _, out error));
        Assert.Equal("bad-amount", error);
        Assert.False(CompanyTrade.TryManualBuy(state, World.Value, 1, ResourceKind.Iron, 5f, 1, 100, state.Tuning, out _, out error));
        Assert.Equal("same-station", error);
        Assert.False(CompanyTrade.TryManualBuy(state, World.Value, 1, ResourceKind.Iron, 5000f, 2, 100, state.Tuning, out _, out error));
        Assert.Equal("no-stock", error);
        dest.Inventory[ResourceKind.Iron] = EconomyRules.OverflowCap;
        Assert.False(CompanyTrade.TryManualBuy(state, World.Value, 1, ResourceKind.Iron, 5f, 2, 100, state.Tuning, out _, out error));
        Assert.Equal("dest-full", error);
        dest.Inventory[ResourceKind.Iron] = 0f;
        Assert.False(CompanyTrade.TryManualBuy(state, World.Value, 1, ResourceKind.Iron, 5f, 3, 100, state.Tuning, out _, out error));
        Assert.Equal("not-allowed", error);
        state.Company.Money = 0;
        Assert.False(CompanyTrade.TryManualBuy(state, World.Value, 1, ResourceKind.Iron, 5f, 2, 100, state.Tuning, out _, out error));
        Assert.Equal("no-money", error);
        Assert.Equal(0, state.Company.Money);
        Assert.Equal(980f, market.Inventory[ResourceKind.Iron], 3);
        Assert.Equal(money, money);
    }

    // 11. Game-free company money rules: adopt, delta, settlement, clamps, no double apply.
    [Fact]
    public void CompanyMoneyRules_Sync_NoDoubleApply_Clamps_AdoptExternal()
    {
        Assert.Equal(0, CompanyMoneyRules.AdoptFromPlayer(500, -10));
        Assert.Equal(500, CompanyMoneyRules.AdoptFromPlayer(0, 500));
        Assert.Equal(900, CompanyMoneyRules.ApplyCompanyDelta(1000, 1000, 900));
        Assert.Equal(1100, CompanyMoneyRules.ApplyCompanyDelta(1000, 900, 1000));
        Assert.Equal(0, CompanyMoneyRules.ApplyCompanyDelta(500, 1000, 0));
        Assert.Equal(1000, CompanyMoneyRules.ApplyCompanyDelta(1000, 1000, 1000));
        Assert.Equal(100, CompanyMoneyRules.ApplyCompanyDelta(100, -5, -5));
        // External delta is adopted before the tick, company delta is settled once after it.
        int player = CompanyMoneyRules.AdoptFromPlayer(900, 1200);
        Assert.Equal(1200, player);
        int baseline = player;
        int afterTick = 1100; // company spent 100 during the tick
        int newPlayer = CompanyMoneyRules.SettleCompanyToPlayer(player, baseline, afterTick, out int newCompany);
        Assert.Equal(1100, newPlayer);
        Assert.Equal(1100, newCompany);
        // After settlement the baseline equals the wallet: settling again in the same frame is a no-op.
        Assert.Equal(1100, CompanyMoneyRules.SettleCompanyToPlayer(newPlayer, newCompany, afterTick, out int newCompany2));
        Assert.Equal(1100, newCompany2);
        // Command outside the tick applies the wallet delta immediately.
        int cmdPlayer = CompanyMoneyRules.CommandResult(1100, 1100, 1000, out int cp, out int cc);
        Assert.Equal(1000, cmdPlayer);
        Assert.Equal(1000, cp);
        Assert.Equal(1000, cc);
        Assert.Equal(0, PlayerMoneyRules.ApplyExpense(30, 100f));
        Assert.Equal(70, PlayerMoneyRules.ApplyIncome(30, 40f));
    }

    // 12. Deterministic auto-player: income and expenses appear, no NaN/negative, two runs have the same hash.
    [Fact]
    public void CompanyAuto_ShortRun_IncomeAndExpenses_Deterministic()
    {
        (StrategyState state, int assembled) = RunAuto(1400);
        Assert.True(assembled > 0);
        Assert.True(state.Company!.Income > 0f, "income=" + state.Company.Income);
        Assert.True(state.Company.Expenses > 0f);
        Assert.True(state.Company.ConvoysSent > 0);
        Assert.True(state.Company.ConvoysArrived > 0);
        Assert.True(state.Company.Money >= 0);
        Assert.False(float.IsNaN(state.Company.Income) || float.IsNaN(state.Company.Expenses) || float.IsNaN(state.Company.CargoLostValue) || float.IsNaN(state.Company.ShipLostValue));
        (StrategyState second, _) = RunAuto(1400);
        Assert.Equal(StrategyHash.Compute(state), StrategyHash.Compute(second));
        Assert.Equal(state.Company.ConvoysArrived, second.Company!.ConvoysArrived);
        Assert.Equal(state.Company.Income, second.Company.Income, 2);
    }

    private static (StrategyState State, int Assembled) RunAuto(int ticks)
    {
        StrategyState state = TickState(out StrategyTickContext ctx);
        Dictionary<int, StationRecord> stations = Index(state);
        int assembled = 0;
        for (int t = 0; t < ticks; t++)
        {
            StrategySim.Tick(state, ctx);
            if (CompanyRules.CompanyAutoTick(state, World.Value, stations, ctx, state.Tick, state.Tuning) > 0) assembled++;
        }
        return (state, assembled);
    }

    // 13. Schema v6: old saves without company fields load with defaults; CreateNew modes; validation negatives.
    [Fact]
    public void SchemaV6_OldSaveWithoutCompany_Loads_Defaults_AndNegatives()
    {
        GlobalWarSaveState main = NewMain();
        Assert.Equal(100_000, main.Strategy!.Company.Money);
        GlobalWarSaveState observer = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Observer);
        Assert.Equal(0, observer.Strategy!.Company.Money);
        Assert.Empty(GlobalWarStateRules.ValidateState(observer));
        GlobalWarSaveState devShow = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.DevShow);
        Assert.Equal(0, devShow.Strategy!.Company.Money);
        Assert.Empty(GlobalWarStateRules.ValidateState(devShow));

        GlobalWarSaveState save = NewMain();
        JsonObject root = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(save))!;
        root["strategy"]!.AsObject().Remove("company");
        JsonObject tuning = root["strategy"]!["tuning"]!.AsObject();
        foreach (string key in new[] { "companyStartMoney", "companyTripExpensePerShip", "companyAutoConvoyTarget", "companyAutoIntervalTicks", "companyDockRadiusMeters" }) tuning.Remove(key);
        JsonArray convoys = root["strategy"]!["convoys"]!.AsArray();
        foreach (JsonNode? c in convoys) c!.AsObject().Remove("isPlayerCompany");
        root["schemaVersion"] = 6;
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out int original);
        Assert.Equal(6, original);
        Assert.NotNull(loaded.Strategy!.Company);
        Assert.Equal(0, loaded.Strategy.Company.Money);
        Assert.Equal(100_000, loaded.Strategy.Tuning.CompanyStartMoney);
        Assert.Equal(15_000f, loaded.Strategy.Tuning.CompanyDockRadiusMeters);
        Assert.False(loaded.Strategy.Convoys[0].IsPlayerCompany);
        Assert.Empty(GlobalWarStateRules.ValidateState(loaded));

        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Company = null!)), e => e.Contains("strategy.company is null"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Company.Money = -1)), e => e.Contains("money must be >= 0"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Company.Income = float.NaN)), e => e.Contains("income invalid"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Company.Expenses = -1f)), e => e.Contains("expenses invalid"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Company.ConvoysLost = -1)), e => e.Contains("convoysLost"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Company.ShipsLost = -1)), e => e.Contains("shipsLost"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Company.ShipLostValue = float.PositiveInfinity)), e => e.Contains("shipLostValue"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { ConvoyRecord c = s.Convoys[0]; c.IsPlayerCompany = true; c.FactionId = FactionModel.CoalitionB; })), e => e.Contains("player company convoy must use faction 0"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { ConvoyRecord c = s.Convoys[0]; c.IsPlayerCompany = true; c.Kind = ConvoyKind.Mining; })), e => e.Contains("player company convoy must be trade"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => { ConvoyRecord c = s.Convoys.First(x => x.FactionId == 0 && x.Kind == ConvoyKind.Trade); c.IsPlayerCompany = true; c.Ships[0].FactionId = FactionModel.CoalitionB; })), e => e.Contains("player company ship faction must be 0"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.CompanyStartMoney = -1)), e => e.Contains("companyStartMoney"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.CompanyTripExpensePerShip = -1f)), e => e.Contains("companyTripExpensePerShip"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.CompanyTripExpensePerShip = float.NaN)), e => e.Contains("companyTripExpensePerShip"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.CompanyAutoConvoyTarget = -1)), e => e.Contains("companyAutoConvoyTarget"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.CompanyAutoConvoyTarget = 65)), e => e.Contains("companyAutoConvoyTarget"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.CompanyAutoIntervalTicks = 0)), e => e.Contains("companyAutoIntervalTicks"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.CompanyDockRadiusMeters = 0f)), e => e.Contains("companyDockRadiusMeters"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mutate(s => s.Tuning.CompanyDockRadiusMeters = float.NaN)), e => e.Contains("companyDockRadiusMeters"));
    }

    private static GlobalWarSaveState Mutate(Action<StrategyState> action)
    {
        GlobalWarSaveState s = NewMain();
        action(s.Strategy!);
        return s;
    }

    // 14. Clone deep copies company/flag/tuning; NormalizeStage8 backfills only invalid values; v5 migration playMode.
    [Fact]
    public void CloneForSave_DeepCopiesCompanyAndFlag_AndTuning()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        s.Company.Money = 12345;
        s.Company.Income = 10.5f;
        s.Company.CargoLostValue = 3.25f;
        ConvoyRecord c = s.Convoys[0];
        c.IsPlayerCompany = true;
        s.Tuning.CompanyTripExpensePerShip = 33f;
        s.Tuning.CompanyAutoConvoyTarget = 7;
        StrategyState clone = s.CloneForSave();
        Assert.NotSame(s.Company, clone.Company);
        Assert.NotSame(s.Tuning, clone.Tuning);
        Assert.Equal(12345, clone.Company.Money);
        Assert.Equal(10.5f, clone.Company.Income, 3);
        Assert.Equal(3.25f, clone.Company.CargoLostValue, 3);
        Assert.True(clone.Convoys[0].IsPlayerCompany);
        Assert.Equal(33f, clone.Tuning.CompanyTripExpensePerShip, 3);
        Assert.Equal(7, clone.Tuning.CompanyAutoConvoyTarget);
        Assert.Equal(15_000f, clone.Tuning.CompanyDockRadiusMeters);
        clone.Company.Money = 1;
        clone.Convoys[0].IsPlayerCompany = false;
        Assert.Equal(12345, s.Company.Money);
        Assert.True(s.Convoys[0].IsPlayerCompany);

        // Null Company stays null in the clone (fail closed, like Economy).
        s.Company = null!;
        Assert.Null(s.CloneForSave().Company);
        s.Company = new CompanyState { Money = 0 };

        // NormalizeStage8: legal zeros kept, invalid values replaced; Company backfill honours isMain.
        var legacy = new StrategyState { Tuning = new StrategyTuning { CompanyStartMoney = 0, CompanyTripExpensePerShip = 0f, CompanyDockRadiusMeters = -5f, CompanyAutoIntervalTicks = 0 } };
        legacy.Company = null!;
        GlobalWarStateMigrations.NormalizeStage8(legacy, World.Value, isMain: false);
        Assert.Equal(0, legacy.Tuning.CompanyStartMoney);
        Assert.Equal(0f, legacy.Tuning.CompanyTripExpensePerShip);
        Assert.Equal(15_000f, legacy.Tuning.CompanyDockRadiusMeters);
        Assert.Equal(300, legacy.Tuning.CompanyAutoIntervalTicks);
        Assert.NotNull(legacy.Company);
        Assert.Equal(0, legacy.Company.Money);
        var legacyMain = new StrategyState { Tuning = new StrategyTuning { CompanyStartMoney = 777 } };
        legacyMain.Company = null!;
        GlobalWarStateMigrations.NormalizeStage8(legacyMain, World.Value, isMain: true);
        Assert.Equal(777, legacyMain.Company.Money);

        // v5 -> v6 migration: Observer gets Company.Money = 0, Main gets CompanyStartMoney; both validate.
        GlobalWarSaveState baseSave = NewMain();
        foreach ((string mode, int expectedMoney) in new[] { ("observer", 0), ("main", 100_000) })
        {
            JsonObject root = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(baseSave))!;
            root["strategy"]!.AsObject().Remove("company");
            JsonObject tuning = root["strategy"]!["tuning"]!.AsObject();
            foreach (string key in new[] { "companyStartMoney", "companyTripExpensePerShip", "companyAutoConvoyTarget", "companyAutoIntervalTicks", "companyDockRadiusMeters" }) tuning.Remove(key);
            root["schemaVersion"] = 5;
            root["playMode"] = mode;
            if (mode == "observer")
            {
                root["profile"]!["money"] = 0;
                root["strategy"]!["tuning"]!["companyStartMoney"] = 100_000;
            }
            GlobalWarSaveState migrated = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out int original);
            Assert.Equal(5, original);
            Assert.Equal(expectedMoney, migrated.Strategy!.Company.Money);
            Assert.Empty(GlobalWarStateRules.ValidateState(migrated));
        }
    }

    // 15. Events: explicit KindSuffix for every kind, Format 2 args, RU/EN strings parity; shuffle determinism for company.
    [Fact]
    public void Events_ConvoyRobbedAndConvoyArrived_KindSuffix_Format_StringsParity()
    {
        foreach (StrategyEventKind kind in Enum.GetValues(typeof(StrategyEventKind)))
        {
            Assert.Equal(kind.ToString(), StrategyEventText.KindSuffix(new StrategyEvent { Kind = kind }));
        }
        Func<StrategyEventKind, string> template = _ => "{0}|{1}";
        Func<int, string> faction = f => f == FactionModel.CoalitionA ? "A" : "B";
        Assert.Equal("A|42", StrategyEventText.Format(new StrategyEvent { Kind = StrategyEventKind.ConvoyRobbed, FactionA = 0, Tick = 42 }, template, faction));
        Assert.Equal("A|77", StrategyEventText.Format(new StrategyEvent { Kind = StrategyEventKind.ConvoyArrived, FactionA = 0, Tick = 77 }, template, faction));
        string root = FindRepoRoot();
        foreach (string file in new[] { "ru.rules", "en.rules" })
        {
            string text = File.ReadAllText(Path.Combine(root, "mod", "strings", file));
            Assert.Matches("EventConvoyRobbed\\s*=\\s*\"[^\"]*\\{0\\}[^\"]*\\{1\\}[^\"]*\"", text);
            Assert.Matches("EventConvoyArrived\\s*=\\s*\"[^\"]*\\{0\\}[^\"]*\\{1\\}[^\"]*\"", text);
        }
        // Board: explicit forbidden symbols in the two new strings.
        foreach (string file in new[] { "ru.rules", "en.rules" })
        {
            foreach (string line in File.ReadLines(Path.Combine(root, "mod", "strings", file)).Where(l => l.Contains("EventConvoyRobbed") || l.Contains("EventConvoyArrived")))
            {
                Assert.DoesNotContain("\u00b7", line);
                Assert.DoesNotContain("\u2014", line);
            }
        }
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "mod", "strings", "ru.rules"))) return dir;
            dir = Path.GetDirectoryName(dir);
        }
        throw new InvalidOperationException("Repo root with mod/strings not found");
    }

    [Fact]
    public void Determinism_Shuffle_Company()
    {
        StrategyState a = TickState(out StrategyTickContext ctxA);
        int idA = Assemble(a, 1, 2);
        var fleetA = new FleetRecord { Id = 9, FactionId = FactionModel.CoalitionA, Kind = FleetKind.Small, State = FleetState.Patrol, Position = new WorldVector2(300_000f, 5000f), PatrolCenter = new WorldVector2(300_000f, 5000f), HomeStationId = 1 };
        fleetA.Ships.Add(new ShipRecord { Id = 9500, FactionId = 0, Role = ShipRole.Combat, Class = ShipClass.Small, HealthFraction = 1f, Supplies = 100f });
        a.Fleets.Add(fleetA);
        RunTicks(a, ctxA, 320);

        StrategyState b = TickState(out StrategyTickContext ctxB);
        int idB = Assemble(b, 1, 2);
        var fleetB = new FleetRecord { Id = 9, FactionId = FactionModel.CoalitionA, Kind = FleetKind.Small, State = FleetState.Patrol, Position = new WorldVector2(300_000f, 5000f), PatrolCenter = new WorldVector2(300_000f, 5000f), HomeStationId = 1 };
        fleetB.Ships.Add(new ShipRecord { Id = 9500, FactionId = 0, Role = ShipRole.Combat, Class = ShipClass.Small, HealthFraction = 1f, Supplies = 100f });
        b.Fleets.Add(fleetB);
        // Reverse every list order before ticking: EnsureSortedLists must restore canonical order.
        b.Stations.Reverse();
        b.Fleets.Reverse();
        b.Convoys.Reverse();
        RunTicks(b, ctxB, 320);
        Assert.Equal(StrategyHash.Compute(a), StrategyHash.Compute(b));
        Assert.Equal(a.Company!.Income, b.Company!.Income, 2);
        Assert.Equal(a.Company.Expenses, b.Company.Expenses, 2);
        Assert.Equal(a.Company.ConvoysArrived, b.Company.ConvoysArrived);
        Assert.Equal(idA, idB);
    }

    // 16. Company ships from neutral stations 3/4/5 use Coalition A ships/blueprints/player index; ConvertToPirates keeps them.
    [Fact]
    public void CompanyShip_FactionBlueprintPlayerIndex_FromNeutralStation_RealBattleB_ConvertToPirates()
    {
        foreach (int faction in new[] { FactionModel.Traders, FactionModel.MiningCompanies, FactionModel.Mercenaries })
        {
            StrategyState state = Mini(St(1, faction, 0f, 0f), St(2, FactionModel.CoalitionA, 1000f, 0f));
            int id = Assemble(state, 1, 2);
            ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
            Assert.Equal(FactionModel.CoalitionA, convoy.FactionId);
            Assert.All(convoy.Ships, s =>
            {
                Assert.Equal(FactionModel.CoalitionA, s.FactionId);
                Assert.Equal(StrategyFactions.BlueprintFactionFor(FactionModel.CoalitionA), StrategyFactions.BlueprintFactionFor(s.FactionId));
            });
            ShipRecord transport = convoy.Ships.First(s => s.Role == ShipRole.Transport);
            Assert.Equal(FactionModel.ImperiumCivilian, StrategyFactions.PlayerIndexFor(transport.FactionId, civilian: true));
            ShipRecord escort = convoy.Ships.First(s => s.Role == ShipRole.Escort);
            Assert.Equal(FactionModel.ImperiumMilitary, StrategyFactions.PlayerIndexFor(escort.FactionId, civilian: false));

            // Real battle with B for a convoy assembled at a neutral station: patrol alert + company loss accounting.
            StrategyState mini = Mini(St(1, faction, 0f, 0f), St(2, FactionModel.CoalitionA, 1000f, 0f));
            int mid = Assemble(mini, 1, 2);
            ConvoyRecord mc = CompanyRules.FindConvoy(mini, mid)!;
            var bMini = new FleetRecord { Id = 30, FactionId = FactionModel.CoalitionB, Kind = FleetKind.Medium, Position = mc.Position, HomeStationId = 2 };
            bMini.Ships.Add(new ShipRecord { Id = 8700, FactionId = FactionModel.CoalitionB, Role = ShipRole.Combat, Class = ShipClass.Medium, HealthFraction = 1f });
            mini.Fleets.Add(bMini);
            var alerts = new List<ConvoyAlert>();
            Assert.True(StrategySim.ResolveRealBattle(mini, World.Value, StrategyRecordKind.Convoy, mid, StrategyRecordKind.Fleet, 30, FactionModel.CoalitionB, 50, 1, 0, FactionModel.CoalitionA, FactionModel.CoalitionB, alerts));
            ConvoyAlert alert = Assert.Single(alerts);
            Assert.Equal(mid, alert.ConvoyId);
            ShipRecord lost = mc.Ships.First(s => s.Role == ShipRole.Escort);
            StrategySim.NotifyShipsLost(mini, new[] { new ShipLoss(lost.Id, mc.Position) }, 51);
            Assert.Equal(1, mini.Company!.ShipsLost);
            Assert.True(mini.Company.ShipLostValue > 0f);
        }

        // Capitulation conversion (O-8): B fleets/stations become pirates, the company convoy stays Coalition A.
        StrategyState cap = TickState(out _);
        cap.Stations.Add(St(3, FactionModel.CoalitionB, 300_500f, 0f));
        cap.Stations.Sort((x, y) => x.Id.CompareTo(y.Id));
        int cid = Assemble(cap, 1, 2);
        ConvoyRecord companyConvoy = CompanyRules.FindConvoy(cap, cid)!;
        var bFleet = new FleetRecord { Id = 50, FactionId = FactionModel.CoalitionB, Kind = FleetKind.Small, State = FleetState.Patrol, Position = new WorldVector2(300_500f, 0f), PatrolCenter = new WorldVector2(300_500f, 0f), HomeStationId = 3 };
        bFleet.Ships.Add(new ShipRecord { Id = 9600, FactionId = FactionModel.CoalitionB, Role = ShipRole.Combat, Class = ShipClass.Small, HealthFraction = 1f, Supplies = 100f });
        cap.Fleets.Add(bFleet);
        cap.Economy!.ConvoyOrders.Add(new ConvoyOrderRecord { Id = 1, StationId = 3, FactionId = FactionModel.CoalitionB, Kind = ConvoyKind.Trade, Transports = 2, Escorts = 2, StartTick = 1, ReadyTick = 100 });
        // Make Coalition A hold all sectors so B is clearly the lower-share side that capitulates.
        foreach (SectorState sector in cap.Sectors)
        {
            sector.OwnerFactionId = FactionModel.CoalitionA;
            sector.ControlA = 100f;
            sector.ControlB = 0f;
        }
        cap.Tuning.CapitulationControlShare = 1f;
        cap.Tuning.CapitulationHoldTicks = 1;
        cap.Tuning.MinCapitulationTick = 1;
        WarSystem.Tick(cap, World.Value, 10);
        Assert.True(cap.War!.CoalitionBCapitulated);
        Assert.Equal(FactionModel.Pirates, bFleet.FactionId);
        Assert.All(bFleet.Ships, s => Assert.Equal(FactionModel.Pirates, s.FactionId));
        Assert.Equal(FactionModel.Pirates, cap.Stations.First(s => s.Id == 3).FactionId);
        Assert.Empty(cap.Economy.ConvoyOrders);
        Assert.Equal(FactionModel.CoalitionA, companyConvoy.FactionId);
        Assert.True(companyConvoy.IsPlayerCompany);
        Assert.All(companyConvoy.Ships, s => Assert.Equal(FactionModel.CoalitionA, s.FactionId));
        Assert.Contains(cap.Convoys, c => c.Id == cid);
    }

    // 17. Incremental event counters (lastEventId) stay exact when the 256-event window overflows.
    [Fact]
    public void CompanyEvents_IncrementalCounter_AcrossWindowOverflow()
    {
        StrategyState state = new StrategyState { Seed = Seed, Tick = 0 };
        long lastEventId = 0;
        long arrived = 0;
        long robbed = 0;
        void Drain()
        {
            for (int i = 0; i < state.Events.Count; i++)
            {
                StrategyEvent ev = state.Events[i];
                if (ev.Id <= lastEventId) continue;
                lastEventId = ev.Id;
                if (ev.Kind == StrategyEventKind.ConvoyArrived) arrived++;
                else if (ev.Kind == StrategyEventKind.ConvoyRobbed) robbed++;
            }
        }
        for (int i = 0; i < 10; i++) StrategySim.AddEventAt(state, 1, StrategyEventKind.ConvoyArrived, 0, -1, default, "arrived convoy=C" + i + " station=1 income=1");
        for (int i = 0; i < 70; i++) StrategySim.AddEventAt(state, 2, StrategyEventKind.ConvoyRobbed, 0, -1, default, "robbed convoy=C" + i + " cause=transit cargo=1");
        Drain();
        for (int i = 0; i < 300; i++)
        {
            StrategySim.AddEventAt(state, 3 + i, StrategyEventKind.ConvoyRobbed, 0, -1, default, "robbed convoy=C" + (100 + i) + " cause=transit cargo=1");
            Drain();
        }
        Assert.Equal(StrategyConstants.EventCapacity, state.Events.Count);
        Assert.Equal(10, arrived);
        Assert.Equal(370, robbed);
        // Scenario without B destruction: event counters equal the company counters.
        state.Company.ConvoysArrived = 10;
        state.Company.ConvoysRobbed = 370;
        Assert.Equal(state.Company.ConvoysArrived, arrived);
        Assert.Equal(state.Company.ConvoysRobbed, robbed);
    }

    // 18. Command outside Update, external player delta, 60 ticks per frame, no double apply, clamps (game-free rules).
    [Fact]
    public void CompanyMoney_CommandOutsideUpdate_ExternalPlayerDelta_60TicksPerUpdate_NoDoubleApply()
    {
        int player = 100_000;
        int company = 100_000;
        // Command executed outside the tick (e.g. from UI): wallet delta applied to PlayerState immediately.
        company -= 5_000; // assemble paid 5000
        int newPlayer = CompanyMoneyRules.CommandResult(player, 100_000, company, out int np, out int nc);
        Assert.Equal(95_000, newPlayer);
        Assert.Equal(95_000, np);
        Assert.Equal(95_000, nc);
        player = newPlayer;
        company = nc;
        // Vanilla external delta on PlayerState.Money (-3000): adopted before the next tick.
        player -= 3_000;
        company = CompanyMoneyRules.AdoptFromPlayer(company, player);
        Assert.Equal(92_000, company);
        int baseline = company;
        // Up to 60 ticks inside one Update: wallet grows by +4200 in total, settled once after the loop.
        company += 4_200;
        int settled = CompanyMoneyRules.SettleCompanyToPlayer(player, baseline, company, out int companyAfter);
        Assert.Equal(96_200, settled);
        Assert.Equal(96_200, companyAfter);
        Assert.Equal(92_000, baseline);
        // Clamps: negative player money adopts to 0 (with zero pending NPC deltas too); expense never goes below 0.
        Assert.Equal(0, CompanyMoneyRules.AdoptFromPlayer(50, -25));
        Assert.Equal(0, CompanyMoneyRules.ApplyCompanyDelta(100, 500, 0));
        Assert.Equal(PlayerMoneyRules.MaxMoney, CompanyMoneyRules.ApplyCompanyDelta(PlayerMoneyRules.MaxMoney, 0, 100));
        // Negative ps.Money with zero pending deltas -> clamp helper returns 0.
        Assert.Equal(0, CompanyMoneyRules.CommandResult(-10, 0, 0, out int z1, out int z2));
        Assert.Equal(0, z1);
        Assert.Equal(0, z2);
    }

    // 19. Round3 edges, no-space, robbery + destruction dedup in one tick, hash sensitivity.
    [Fact]
    public void ManualTrade_Round3Edges_NoSpace_DedupRobbedSameTick_HashSensitivity()
    {
        // Round3 edge: 0.0004 rounds to 0 -> bad-amount (never pays >= 1 for zero goods).
        StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f), St(3, FactionModel.Pirates, 500f, 0f, 0f));
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 1, 0, ResourceKind.Iron, 0.0004f, 100, state.Tuning, out _, out string error));
        Assert.Equal("bad-amount", error);
        // Full station: no-space and the hold is untouched.
        convoy.Position = state.Stations[0].Position;
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 10f;
        state.Stations[0].Inventory[ResourceKind.Iron] = EconomyRules.OverflowCap;
        int money = state.Company!.Money;
        Assert.False(CompanyTrade.TryManualSell(state, World.Value, 1, id, ResourceKind.Iron, 5f, 100, state.Tuning, out _, out error));
        Assert.Equal("no-space", error);
        Assert.Equal(10f, convoy.Cargo[ResourceKind.Iron], 3);
        Assert.Equal(money, state.Company.Money);

        // Robbery + destruction in the same tick: one ConvoyRobbed event, ConvoysLost/ConvoysRobbed counted once.
        StrategyState rob = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f), St(3, FactionModel.Pirates, 500f, 0f, 0f));
        int rid = Assemble(rob, 1, 2);
        ConvoyRecord rc = CompanyRules.FindConvoy(rob, rid)!;
        for (int i = rc.Ships.Count - 1; i >= 1; i--) rc.Ships.RemoveAt(i);
        rc.State = ConvoyState.EnRoute;
        rc.Position = new WorldVector2(500f, 0f);
        rc.Cargo.Clear();
        rc.Cargo[ResourceKind.Iron] = 20f;
        rob.Tuning.PirateRaidChanceInPirateRegion = 1f;
        rob.Tuning.PirateRaidCargoLossFraction = 0.5f;
        rob.Tuning.ConvoyRaidShipLossChance = 1f;
        var alerts = new List<ConvoyAlert>();
        Assert.True(ConvoyRaidRules.TryRobInTransit(rob, rc, 50, rob.Tuning, alerts));
        Assert.DoesNotContain(rob.Convoys, c => c.Id == rid);
        Assert.Equal(1, rob.Company!.ConvoysRobbed);
        Assert.Equal(1, rob.Company.ConvoysLost);
        Assert.Equal(20f, rob.Company.CargoLostUnits, 3);
        Assert.Equal(1, rob.Company.ShipsLost);
        Assert.Single(rob.Events, e => e.Kind == StrategyEventKind.ConvoyRobbed);
        Assert.DoesNotContain(rob.Events, e => e.Kind == StrategyEventKind.ConvoyRaided);

        // StrategyHash is sensitive to Company.Money and ConvoyRecord.IsPlayerCompany.
        StrategyState baseState = TickState(out _);
        int cid = Assemble(baseState, 1, 2);
        string hash0 = StrategyHash.Compute(baseState);
        StrategyState moneyChanged = baseState.CloneForSave();
        moneyChanged.Company!.Money += 1;
        Assert.NotEqual(hash0, StrategyHash.Compute(moneyChanged));
        StrategyState flagChanged = baseState.CloneForSave();
        flagChanged.Convoys.First(c => c.Id == cid).IsPlayerCompany = false;
        Assert.NotEqual(hash0, StrategyHash.Compute(flagChanged));
    }

    // 20. Non-Main (Observer/DevShow): company inactive, no income/counters, ValidateState non-Main money == 0.
    [Fact]
    public void NonMain_CompanyInactive_NoIncome_ValidateMoneyZero()
    {
        StrategyState state = TickState(out StrategyTickContext ctx);
        ctx.CompanyActive = false;
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        state.Company!.Money = 0;
        convoy.State = ConvoyState.Unloading;
        convoy.StateTicks = StrategyConstants.UnloadTicks - 1;
        convoy.Cargo.Clear();
        convoy.Cargo[ResourceKind.Iron] = 20f;
        convoy.Position = state.Stations[1].Position;
        StrategySim.Tick(state, ctx);
        Assert.Equal(0, state.Company.Money);
        Assert.Equal(0f, state.Company.Income);
        Assert.Equal(0, state.Company.ConvoysArrived);
        Assert.Empty(convoy.Cargo);
        Assert.Equal(ConvoyState.Returning, convoy.State);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.ConvoyArrived);

        // Loading in non-Main: no purchase (CompanyActive=false), stays Loading, nothing consumed/charged.
        StrategyState loadState = TickState(out StrategyTickContext lctx);
        lctx.CompanyActive = false;
        int lid = Assemble(loadState, 1, 2);
        ConvoyRecord lc = CompanyRules.FindConvoy(loadState, lid)!;
        lc.Cargo.Clear();
        loadState.Company!.Money = 0;
        lc.StateTicks = StrategyConstants.LoadTicks - 1;
        float expensesBefore = loadState.Company.Expenses;
        float fuelConsumedBefore = loadState.Economy!.Stats[ResourceKind.Fuel].Consumed;
        StrategySim.Tick(loadState, lctx);
        Assert.Equal(ConvoyState.Loading, lc.State);
        Assert.Empty(lc.Cargo);
        Assert.Equal(expensesBefore, loadState.Company.Expenses, 2);
        Assert.Equal(fuelConsumedBefore, loadState.Economy.Stats[ResourceKind.Fuel].Consumed, 3);

        // BH-04: a non-Main company convoy that already has cargo departs without buying/charging.
        StrategyState ready = TickState(out StrategyTickContext rctx);
        rctx.CompanyActive = false;
        int rid = Assemble(ready, 1, 2);
        ConvoyRecord rc = CompanyRules.FindConvoy(ready, rid)!;
        rc.Cargo.Clear();
        rc.Cargo[ResourceKind.Iron] = 20f;
        ready.Company!.Money = 0;
        float readyExpenses = ready.Company.Expenses;
        rc.StateTicks = StrategyConstants.LoadTicks - 1;
        StrategySim.Tick(ready, rctx);
        Assert.Equal(ConvoyState.EnRoute, rc.State);
        Assert.Equal(20f, rc.Cargo[ResourceKind.Iron], 3);
        Assert.Equal(0, ready.Company.Money);
        Assert.Equal(readyExpenses, ready.Company.Expenses, 2);

        // ValidateState: non-Main with Company.Money > 0 is rejected.
        GlobalWarSaveState observer = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Observer);
        observer.Strategy!.Company.Money = 5;
        Assert.Contains(GlobalWarStateRules.ValidateState(observer), e => e.Contains("strategy.company.money must be 0 for playMode Observer"));
        observer.Strategy.Company.Money = 0;
        Assert.Empty(GlobalWarStateRules.ValidateState(observer));
        // MP command gate (game.NetManager.IsMultiplayer -> not-main) is a mod-runtime check (GameRoot is not linked here).
        Assert.Equal("not-main", CompanyCommandRunner.ErrNotMain);
    }

    // 21. Loading guards: zero money/stock stays Loading, no consumption; pinned branch on a non-A allowed station.
    [Fact]
    public void LoadCompanyCargo_NoMoneyNoStock_ConsumedNotCharged_PinnedNonAStation()
    {
        // Zero money.
        StrategyState state = TickState(out StrategyTickContext ctx);
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        convoy.Cargo.Clear();
        state.Company!.Money = 0;
        convoy.StateTicks = StrategyConstants.LoadTicks - 1;
        float consumedBefore = state.Economy!.Stats[ResourceKind.Supplies].Consumed;
        float expensesBefore = state.Company.Expenses;
        StrategySim.Tick(state, ctx);
        Assert.Equal(ConvoyState.Loading, convoy.State);
        Assert.Empty(convoy.Cargo);
        // Waiting for money resets the load window (retry in LoadTicks, not every tick).
        Assert.Equal(0, convoy.StateTicks);
        Assert.Equal(consumedBefore, state.Economy.Stats[ResourceKind.Supplies].Consumed, 3);
        Assert.Equal(expensesBefore, state.Company.Expenses, 2);

        // No stock of the auto-cargo goods with plenty of money (direct LoadCompanyCargo call: no station
        // production tick can seed the stock under the test).
        StrategyState noStock = Mini(St(1, 0, 300_000f, 0f), St(2, 0, 301_000f, 0f));
        int nid = Assemble(noStock, 1, 2);
        ConvoyRecord nc = CompanyRules.FindConvoy(noStock, nid)!;
        nc.Cargo.Clear();
        foreach (string good in StrategyInitializer.TradeGoods) noStock.Stations[0].Inventory[good] = 0f;
        float expBeforeNoStock = noStock.Company!.Expenses;
        var nctxMini = new StrategyTickContext { World = World.Value };
        bool depart = CompanyCycle.LoadCompanyCargo(noStock, nctxMini, nc, noStock.Stations[0], 100, noStock.Tuning, PriceTable.Build(noStock, World.Value, noStock.Tuning));
        Assert.False(depart);
        Assert.Empty(nc.Cargo);
        Assert.Equal(expBeforeNoStock, noStock.Company.Expenses, 2);
        Assert.Equal(0f, noStock.Economy!.Stats[ResourceKind.Fuel].Consumed, 3);

        // Pinned branch of TickTradeConvoy on a company station of a non-A faction (traders): allowed, keeps running.
        StrategyState pinnedState = TickState(out StrategyTickContext pctx, fromFaction: FactionModel.Traders, toFaction: FactionModel.Traders);
        int pid = Assemble(pinnedState, 1, 2);
        ConvoyRecord pc = CompanyRules.FindConvoy(pinnedState, pid)!;
        foreach (ShipRecord ship in pc.Ships) ship.IsPinned = true;
        pc.State = ConvoyState.EnRoute;
        pc.StateTicks = 0;
        pc.Position = pinnedState.Stations[1].Position;
        pc.Cargo.Clear();
        pc.Cargo[ResourceKind.Iron] = 5f;
        StrategySim.Tick(pinnedState, pctx);
        Assert.Contains(pinnedState.Convoys, c => c.Id == pid);
        Assert.Equal(ConvoyState.Unloading, pc.State);
    }

    // Old-seam fix (bughunt old-money M1): NPC ReturnAbortedCargo refund is reduced by the lost Q75 overflow value.
    [Fact]
    public void ReturnAbortedCargo_Overflow_RefundReducedByLostValue_Clamped()
    {
        StrategyState state = TickState(out StrategyTickContext ctx);
        StationRecord from = state.Stations[0];
        StationRecord to = state.Stations[1];
        var convoy = new ConvoyRecord
        {
            Id = 77, FactionId = FactionModel.CoalitionA, Kind = ConvoyKind.Trade, State = ConvoyState.Returning, StateTicks = 0,
            Position = from.Position, FromStationId = from.Id, ToStationId = to.Id, Aborted = true, TripCost = 5f
        };
        convoy.Ships.Add(new ShipRecord { Id = 7701, FactionId = 0, Role = ShipRole.Transport, Class = ShipClass.Civilian, HealthFraction = 1f, Supplies = 100f });
        convoy.Cargo[ResourceKind.Iron] = 10f;
        state.Convoys.Add(convoy);
        from.Inventory[ResourceKind.Iron] = EconomyRules.OverflowCap;
        state.Economy!.TradeCost[0] = 10f;
        float lostBefore = state.Economy.Stats[ResourceKind.Iron].Lost;
        StrategySim.Tick(state, ctx);
        Assert.Contains(state.Convoys, c => c.Id == 77);
        Assert.False(convoy.Aborted);
        Assert.Equal(ConvoyState.Loading, convoy.State);
        Assert.Empty(convoy.Cargo);
        Assert.Equal(10f, state.Economy.Stats[ResourceKind.Iron].Lost - lostBefore, 3);
        Assert.True(from.Inventory[ResourceKind.Iron] <= EconomyRules.OverflowCap + 0.05f);
        // Lost overflow value (10 iron at Q75 > 5 TripCost) completely cancels the TradeCost refund.
        Assert.Equal(10f, state.Economy.TradeCost[0], 3);

        // Small overflow loss instead reduces the refund instead of cancelling it entirely.
        StrategyState state2 = TickState(out StrategyTickContext ctx2);
        StationRecord from2 = state2.Stations[0];
        StationRecord to2 = state2.Stations[1];
        var convoy2 = new ConvoyRecord
        {
            Id = 78, FactionId = FactionModel.CoalitionA, Kind = ConvoyKind.Trade, State = ConvoyState.Returning, StateTicks = 0,
            Position = from2.Position, FromStationId = from2.Id, ToStationId = to2.Id, Aborted = true, TripCost = 1_000f
        };
        convoy2.Ships.Add(new ShipRecord { Id = 7801, FactionId = 0, Role = ShipRole.Transport, Class = ShipClass.Civilian, HealthFraction = 1f, Supplies = 100f });
        convoy2.Cargo[ResourceKind.Iron] = 10f;
        state2.Convoys.Add(convoy2);
        from2.Inventory[ResourceKind.Iron] = EconomyRules.OverflowCap;
        state2.Economy!.TradeCost[0] = 2_000f;
        StrategySim.Tick(state2, ctx2);
        float tradeCostAfter = state2.Economy.TradeCost[0];
        Assert.True(tradeCostAfter > 1_000f, "refund must be reduced by the lost overflow value, got " + tradeCostAfter);
        Assert.True(tradeCostAfter < 2_000f, "most of the refund must still be paid, got " + tradeCostAfter);
    }

    // Post-code bughunt (BH-01/BH-02): the SimHarness auto-player must not assemble a convoy whose
    // id-based goods have no stock at the source (it would sit in Loading forever), and one source is enough.
    [Fact]
    public void CompanyAutoTick_SkipsSourcesWithoutGoods_SingleSourceAllowed()
    {
        StrategyState state = Mini(St(1, 0, 300_000f, 0f), St(2, 0, 301_000f, 0f));
        int nextId = state.NextConvoyId;
        string[] goods = StrategyInitializer.TradeGoods;
        string goodA = goods[(int)((uint)nextId % (uint)goods.Length)];
        string goodB = goods[(int)(((uint)nextId + 3u) % (uint)goods.Length)];
        // Stock only of goods that AutoCargo will not pick for NextConvoyId.
        foreach (string key in ResourceCatalog.Ids)
        {
            bool unwanted = key != goodA && key != goodB;
            state.Stations[0].Inventory[key] = unwanted ? 500f : 0f;
            state.Stations[1].Inventory[key] = unwanted ? 500f : 0f;
        }
        var ctx = new StrategyTickContext { World = World.Value };
        Dictionary<int, StationRecord> stations = Index(state);
        long tick = state.Tuning.CompanyAutoIntervalTicks * 3;
        Assert.Equal(0, CompanyRules.CompanyAutoTick(state, World.Value, stations, ctx, tick, state.Tuning));
        Assert.DoesNotContain(state.Convoys, c => c.IsPlayerCompany);

        // Stock of an id-based good at a single source: one source is enough, and the convoy loads and departs.
        state.Stations[0].Inventory[goodA] = 500f;
        int id = CompanyRules.CompanyAutoTick(state, World.Value, stations, ctx, tick, state.Tuning);
        Assert.True(id > 0);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        Assert.True(convoy.IsPlayerCompany);
        StationRecord from = CompanyRules.FindStation(state, convoy.FromStationId)!;
        bool depart = CompanyCycle.LoadCompanyCargo(state, ctx, convoy, from, tick, state.Tuning, PriceTable.Build(state, World.Value, state.Tuning));
        Assert.True(depart);
        Assert.NotEmpty(convoy.Cargo);
    }

    // Reviewer R1: operating expense (crew/fuel) is reserved before buying; with less money than the
    // operating cost the convoy stays Loading, nothing is bought or charged (no partial payment).
    [Fact]
    public void LoadCompanyCargo_OperatingExpenseNotAffordable_StaysLoading_NoPartialPayment()
    {
        StrategyState state = TickState(out StrategyTickContext ctx);
        int id = Assemble(state, 1, 2);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        convoy.Cargo.Clear();
        StationRecord from = CompanyRules.FindStation(state, convoy.FromStationId)!;
        int ships = convoy.Ships.Count;
        int operating = (int)MathF.Ceiling(EconomyRules.Round2(state.Tuning.CompanyTripExpensePerShip * ships) - 1e-4f);
        Assert.True(operating > 0);
        state.Company!.Money = operating - 1;
        float expensesBefore = state.Company.Expenses;
        var stockBefore = new SortedDictionary<string, float>(from.Inventory!, StringComparer.Ordinal);
        bool depart = CompanyCycle.LoadCompanyCargo(state, ctx, convoy, from, 200, state.Tuning, PriceTable.Build(state, World.Value, state.Tuning));
        Assert.False(depart);
        Assert.Empty(convoy.Cargo);
        Assert.Equal(operating - 1, state.Company.Money);
        Assert.Equal(expensesBefore, state.Company.Expenses, 2);
        Assert.Equal(stockBefore[ResourceKind.Iron], from.Inventory![ResourceKind.Iron], 3);

        // With enough money the expense is paid in full once.
        state.Company.Money = 5000;
        float expenses2 = state.Company.Expenses;
        depart = CompanyCycle.LoadCompanyCargo(state, ctx, convoy, from, 200, state.Tuning, PriceTable.Build(state, World.Value, state.Tuning));
        Assert.True(depart);
        Assert.NotEmpty(convoy.Cargo);
        Assert.True(state.Company.Money >= 0);
        Assert.True(state.Company.Expenses >= expenses2 + operating);
    }
}
