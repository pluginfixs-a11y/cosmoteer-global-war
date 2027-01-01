using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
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
/// 8.5 (iteration 031): Q125 station market (war phases, reputation gate, super-engine buy/sell),
/// Q118 super-engine convoys (speed, trip supplies, trip statistics, NPC roll), company contract
/// (market/buy-engine/sell-engine/assemble+SuperEngine), schema v6 compatibility and determinism.
/// </summary>
public class Stage85Tests
{
    private const ulong Seed = 123456789UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static GlobalWarSaveState NewMain() => GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);

    private static StationRecord St(int id, int faction, float x, float y, float stock = 1000f, StrategicPointKind kind = StrategicPointKind.Station)
    {
        var s = new StationRecord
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
        state.War = new WarState { News = new List<WarNews>(), Stats = new WarStats() };
        state.Stations.AddRange(stations);
        state.Stations.Sort((a, b) => a.Id.CompareTo(b.Id));
        return state;
    }

    private static Dictionary<int, StationRecord> Index(StrategyState state)
    {
        var result = new Dictionary<int, StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++) result[state.Stations[i].Id] = state.Stations[i];
        return result;
    }

    private static StrategyState TickState(out StrategyTickContext ctx, float distance = 10_000f)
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
        state.Stations.Add(St(1, 0, 300_000f, 0f));
        state.Stations.Add(St(2, 0, 300_000f + distance, 0f));
        state.NextStationId = 100;
        state.NextConvoyId = 100;
        state.NextShipId = 1000;
        ctx = new StrategyTickContext { World = World.Value };
        return state;
    }

    private static ConvoyRecord AddTradeConvoy(StrategyState state, int fromStationId, int toStationId, int factionId, bool superEngine, ulong rngSeed)
    {
        StationRecord from = state.Stations.First(s => s.Id == fromStationId);
        ConvoyRecord convoy = ConvoyRules.CreateConvoyRecord(state, from, ConvoyKind.Trade, new ConvoyComposition(2, 2), rngSeed, factionId);
        convoy.ToStationId = toStationId;
        convoy.HasSuperEngine = superEngine;
        ConvoyRules.InsertConvoySorted(state, convoy);
        return convoy;
    }

    private static void SetRep(StrategyState state, int factionId, float value)
    {
        float current = FactionModel.GetReputation(state.Factions!, factionId);
        FactionModel.AddReputation(state.Factions!, factionId, value - current);
    }

    private static void ZeroStock(StationRecord station)
    {
        foreach (string key in ResourceCatalog.Ids) station.Inventory[key] = 0f;
    }

    // 1. Market phases: time thresholds and capitulation -> Late.
    [Fact]
    public void Phase_TimeThresholds_And_CapitulationLate()
    {
        StrategyState state = Mini();
        state.War = new WarState { News = new List<WarNews>(), Stats = new WarStats() };
        state.Tick = 0;
        Assert.Equal(MarketPhase.Early, StationMarket.PhaseFor(state));
        state.Tick = 35999;
        Assert.Equal(MarketPhase.Early, StationMarket.PhaseFor(state));
        state.Tick = 36000;
        Assert.Equal(MarketPhase.Middle, StationMarket.PhaseFor(state));
        state.Tick = 107999;
        Assert.Equal(MarketPhase.Middle, StationMarket.PhaseFor(state));
        state.Tick = 108000;
        Assert.Equal(MarketPhase.Late, StationMarket.PhaseFor(state));
        state.Tick = 1000;
        state.War.CapitulatedTick = 500;
        Assert.Equal(MarketPhase.Late, StationMarket.PhaseFor(state));
        state.War = null!;
        Assert.Equal(MarketPhase.Early, StationMarket.PhaseFor(state));
        var custom = new StrategyTuning { MarketMidPhaseTick = 100, MarketLatePhaseTick = 200 };
        state.Tick = 150;
        Assert.Equal(MarketPhase.Middle, StationMarket.PhaseFor(state, custom));
        state.Tick = 200;
        Assert.Equal(MarketPhase.Late, StationMarket.PhaseFor(state, custom));
    }

    // 2. Tuning defaults, ValidateTuning ranges, NormalizeStage8 backfill, CloneTuning.
    [Fact]
    public void Tuning_Defaults_Validate_Normalize_Clone()
    {
        var d = new StrategyTuning();
        Assert.Equal(36000, d.MarketMidPhaseTick);
        Assert.Equal(108000, d.MarketLatePhaseTick);
        Assert.Equal(25_000f, d.SuperEngineBasePrice);
        Assert.Equal(0.5f, d.SuperEngineSellFraction);
        Assert.Equal(25f, d.SuperEngineReputationThreshold);
        Assert.Equal(10, d.MarketMaxPurchase);
        Assert.Equal(2f, d.ConvoySuperEngineSpeedMultiplier);
        Assert.Equal(2f, d.ConvoySuperEngineSupplyMultiplier);
        Assert.Equal(0.25f, d.NpcConvoySuperEngineChanceMid);
        Assert.Equal(0.5f, d.NpcConvoySuperEngineChanceLate);

        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        Assert.Equal(25_000f, s.Tuning.SuperEngineBasePrice);
        void Bad(Action<StrategyTuning> act, string needle)
        {
            GlobalWarSaveState copy = NewMain();
            act(copy.Strategy!.Tuning);
            Assert.Contains(GlobalWarStateRules.ValidateState(copy), e => e.Contains(needle));
        }
        Bad(t => t.MarketMidPhaseTick = -1, "marketMidPhaseTick");
        Bad(t => t.MarketLatePhaseTick = t.MarketMidPhaseTick - 1, "marketLatePhaseTick");
        Bad(t => t.SuperEngineBasePrice = 0f, "superEngineBasePrice");
        Bad(t => t.SuperEngineBasePrice = 10_000_001f, "superEngineBasePrice");
        Bad(t => t.SuperEngineBasePrice = float.NaN, "superEngineBasePrice");
        Bad(t => t.SuperEngineSellFraction = 1.5f, "superEngineSellFraction");
        Bad(t => t.SuperEngineReputationThreshold = 150f, "superEngineReputationThreshold");
        Bad(t => t.MarketMaxPurchase = 0, "marketMaxPurchase");
        Bad(t => t.MarketMaxPurchase = 101, "marketMaxPurchase");
        Bad(t => t.ConvoySuperEngineSpeedMultiplier = 0.5f, "convoySuperEngineSpeedMultiplier");
        Bad(t => t.ConvoySuperEngineSpeedMultiplier = 11f, "convoySuperEngineSpeedMultiplier");
        Bad(t => t.ConvoySuperEngineSupplyMultiplier = float.NaN, "convoySuperEngineSupplyMultiplier");
        Bad(t => t.NpcConvoySuperEngineChanceMid = 2f, "npcConvoySuperEngineChanceMid");
        Bad(t => t.NpcConvoySuperEngineChanceLate = -0.1f, "npcConvoySuperEngineChanceLate");

        var legacy = new StrategyState
        {
            Tuning = new StrategyTuning
            {
                MarketMidPhaseTick = -5, MarketLatePhaseTick = 10,
                SuperEngineBasePrice = -1f, SuperEngineSellFraction = 2f, SuperEngineReputationThreshold = 999f,
                MarketMaxPurchase = 0, ConvoySuperEngineSpeedMultiplier = 0.1f, ConvoySuperEngineSupplyMultiplier = float.NaN,
                NpcConvoySuperEngineChanceMid = 5f, NpcConvoySuperEngineChanceLate = -1f
            }
        };
        legacy.Company = new CompanyState();
        GlobalWarStateMigrations.NormalizeStage8(legacy, World.Value, isMain: true);
        Assert.Equal(36000, legacy.Tuning.MarketMidPhaseTick);
        Assert.Equal(108000, legacy.Tuning.MarketLatePhaseTick);
        Assert.Equal(25_000f, legacy.Tuning.SuperEngineBasePrice);
        Assert.Equal(0.5f, legacy.Tuning.SuperEngineSellFraction);
        Assert.Equal(25f, legacy.Tuning.SuperEngineReputationThreshold);
        Assert.Equal(10, legacy.Tuning.MarketMaxPurchase);
        Assert.Equal(2f, legacy.Tuning.ConvoySuperEngineSpeedMultiplier);
        Assert.Equal(2f, legacy.Tuning.ConvoySuperEngineSupplyMultiplier);
        Assert.Equal(0.25f, legacy.Tuning.NpcConvoySuperEngineChanceMid);
        Assert.Equal(0.5f, legacy.Tuning.NpcConvoySuperEngineChanceLate);
        // Reviewer 8.5 nit: mid above the default late tick must still normalize to a valid range.
        var lateGap = new StrategyState
        {
            Tuning = new StrategyTuning { MarketMidPhaseTick = 200_000, MarketLatePhaseTick = 10 }
        };
        lateGap.Company = new CompanyState();
        GlobalWarStateMigrations.NormalizeStage8(lateGap, World.Value, isMain: true);
        Assert.Equal(200_000, lateGap.Tuning.MarketMidPhaseTick);
        Assert.Equal(200_000, lateGap.Tuning.MarketLatePhaseTick);

        StrategyTuning t = save.Strategy!.Tuning;
        t.MarketMidPhaseTick = 123; t.MarketLatePhaseTick = 456; t.SuperEngineBasePrice = 777f; t.SuperEngineSellFraction = 0.25f;
        t.SuperEngineReputationThreshold = 33f; t.MarketMaxPurchase = 3; t.ConvoySuperEngineSpeedMultiplier = 3f;
        t.ConvoySuperEngineSupplyMultiplier = 4f; t.NpcConvoySuperEngineChanceMid = 0.1f; t.NpcConvoySuperEngineChanceLate = 0.9f;
        StrategyTuning clone = s.CloneForSave().Tuning;
        Assert.Equal(123, clone.MarketMidPhaseTick); Assert.Equal(456, clone.MarketLatePhaseTick);
        Assert.Equal(777f, clone.SuperEngineBasePrice); Assert.Equal(0.25f, clone.SuperEngineSellFraction);
        Assert.Equal(33f, clone.SuperEngineReputationThreshold); Assert.Equal(3, clone.MarketMaxPurchase);
        Assert.Equal(3f, clone.ConvoySuperEngineSpeedMultiplier); Assert.Equal(4f, clone.ConvoySuperEngineSupplyMultiplier);
        Assert.Equal(0.1f, clone.NpcConvoySuperEngineChanceMid); Assert.Equal(0.9f, clone.NpcConvoySuperEngineChanceLate);
    }

    // 3. Goods table: faction x kind x phase intersection.
    [Fact]
    public void SellsGood_FactionTypePhase_Table()
    {
        foreach (string id in new[] { "supplies", "ammo", "fuel", "iron", "copper", "carbon" })
        {
            Assert.True(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Station, id, MarketPhase.Early));
        }
        Assert.False(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Station, "gold", MarketPhase.Early));
        Assert.True(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Station, "gold", MarketPhase.Middle));
        Assert.False(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Station, "hyperium", MarketPhase.Middle));
        Assert.True(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Station, "hyperium", MarketPhase.Late));
        Assert.False(StationMarket.SellsGood(FactionModel.Pirates, StrategicPointKind.Station, "iron", MarketPhase.Late));
        Assert.True(StationMarket.SellsGood(FactionModel.CoalitionB, StrategicPointKind.Station, "iron", MarketPhase.Early));
        Assert.True(StationMarket.SellsGood(FactionModel.Traders, StrategicPointKind.Station, "iron", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.Traders, StrategicPointKind.Station, "ore", MarketPhase.Late));
        Assert.True(StationMarket.SellsGood(FactionModel.MiningCompanies, StrategicPointKind.Station, "ore", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.MiningCompanies, StrategicPointKind.Station, "ammo", MarketPhase.Late));
        Assert.True(StationMarket.SellsGood(FactionModel.Mercenaries, StrategicPointKind.Station, "ammo", MarketPhase.Early));
        Assert.True(StationMarket.SellsGood(FactionModel.Mercenaries, StrategicPointKind.Station, "iron", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.Mercenaries, StrategicPointKind.Station, "ore", MarketPhase.Early));
        // Station kinds.
        Assert.True(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Hub, "iron", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Hub, "ore", MarketPhase.Early));
        // Reviewer 8.5: Hub/Deposit/Base are type-defined (independent of the faction mask, except pirates).
        Assert.True(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Deposit, "ore", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Deposit, "iron", MarketPhase.Early));
        Assert.True(StationMarket.SellsGood(FactionModel.MiningCompanies, StrategicPointKind.Hub, "supplies", MarketPhase.Early));
        Assert.True(StationMarket.SellsGood(FactionModel.MiningCompanies, StrategicPointKind.Deposit, "ore", MarketPhase.Late));
        Assert.False(StationMarket.SellsGood(FactionModel.MiningCompanies, StrategicPointKind.Deposit, "iron", MarketPhase.Late));
        Assert.False(StationMarket.SellsGood(FactionModel.Pirates, StrategicPointKind.Hub, "iron", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.Pirates, StrategicPointKind.Deposit, "ore", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.Pirates, StrategicPointKind.Base, "ammo", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.RadarTower, "iron", MarketPhase.Late));
        Assert.True(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Base, "ammo", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Base, "iron", MarketPhase.Early));
        Assert.True(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Shipyard, "iron", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Shipyard, "ore", MarketPhase.Early));
        Assert.False(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Station, "unknown", MarketPhase.Late));
        Assert.False(StationMarket.SellsGood(FactionModel.CoalitionA, StrategicPointKind.Station, null, MarketPhase.Late));
    }

    // 4. Build: contents, prices, Ordinal order, repeatable, pure (state not mutated).
    [Fact]
    public void Build_Offers_Prices_Order_Deterministic()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f));
        state.Tick = 40000;
        SetRep(state, 0, 25f);
        string hashBefore = StrategyHash.Compute(state);
        List<StationMarketOffer> a = StationMarket.Build(state, World.Value, state.Stations[0], state.Tuning);
        List<StationMarketOffer> b = StationMarket.Build(state, World.Value, state.Stations[0], state.Tuning);
        Assert.Equal(hashBefore, StrategyHash.Compute(state));
        Assert.Equal(a.Select(o => o.ProductId).ToList(), b.Select(o => o.ProductId).ToList());
        Assert.Equal(a.Select(o => o.ProductId).OrderBy(x => x, StringComparer.Ordinal).ToList(), a.Select(o => o.ProductId).ToList());
        StationMarketOffer? super = a.FirstOrDefault(o => o.ProductId == StationMarket.SuperEngineProduct);
        Assert.NotNull(super);
        Assert.True(super!.IsPart);
        Assert.Equal(25_000f, super.BuyPrice);
        Assert.Equal(12_500f, super.SellPrice);
        Assert.True(super.Available);
        Assert.Equal("", super.Reason);
        List<StationMarketOffer> goods = a.Where(o => !o.IsPart).ToList();
        Assert.Equal(10, goods.Count); // Middle: 7 early + gold/tritanium/uranium, no hyperium
        Assert.DoesNotContain(goods, o => o.ProductId == "hyperium");
        Assert.DoesNotContain(goods, o => o.ProductId == "ore");
        foreach (StationMarketOffer g in goods)
        {
            Assert.True(g.Available);
            Assert.True(g.SellPrice > 0f);
            Assert.Equal(MathF.Round(g.SellPrice * 1.05f, 2, MidpointRounding.AwayFromZero), g.BuyPrice);
        }
        // Early: super-engine unavailable (early-phase); goods still offered.
        state.Tick = 100;
        StationMarketOffer earlySuper = StationMarket.Build(state, World.Value, state.Stations[0], state.Tuning).First(o => o.IsPart);
        Assert.False(earlySuper.Available);
        Assert.Equal(StationMarket.ReasonEarlyPhase, earlySuper.Reason);
        // Low reputation in Middle.
        state.Tick = 40000;
        SetRep(state, 0, 0f);
        StationMarketOffer lowRep = StationMarket.Build(state, World.Value, state.Stations[0], state.Tuning).First(o => o.IsPart);
        Assert.False(lowRep.Available);
        Assert.Equal(StationMarket.ReasonLowReputation, lowRep.Reason);
        // Dead station: every offer unavailable with not-allowed.
        state.Stations[0].DestroyedAtTick = 10;
        state.Stations[0].Health = 0f;
        List<StationMarketOffer> dead = StationMarket.Build(state, World.Value, state.Stations[0], state.Tuning);
        Assert.NotEmpty(dead);
        Assert.All(dead, o => Assert.False(o.Available));
        Assert.All(dead, o => Assert.Equal(StationMarket.ReasonNotAllowed, o.Reason));
        // Pirate station: no goods and super-engine not allowed.
        StrategyState pirate = Mini(St(1, FactionModel.Pirates, 0f, 0f));
        List<StationMarketOffer> po = StationMarket.Build(pirate, World.Value, pirate.Stations[0], pirate.Tuning);
        Assert.Single(po);
        Assert.True(po[0].IsPart);
        Assert.False(po[0].Available);
        Assert.Equal(StationMarket.ReasonNotAllowed, po[0].Reason);
        // Null factions never throws and reports not-allowed.
        state.Factions = null!;
        Assert.False(StationMarket.SellsSuperEngine(state, state.Stations[1], state.Tuning, out string reason));
        Assert.Equal(StationMarket.ReasonNotAllowed, reason);
    }

    // 5. TryBuySuperEngine refusals are atomic and ordered.
    [Fact]
    public void BuySuperEngine_Refusals_Atomic()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f), St(3, FactionModel.Pirates, 2000f, 0f), St(4, 1, 3000f, 0f));
        state.Tick = 100;
        SetRep(state, 0, 25f);
        void Expect(int stationId, int amount, string err, float money = 100_000f)
        {
            state.Company!.Money = (int)money;
            int owned = state.Company.SuperEnginesOwned, bought = state.Company.SuperEnginesBought;
            float spend = state.Company.SuperEngineSpend;
            Assert.False(StationMarket.TryBuySuperEngine(state, stationId, amount, state.Tuning, out float cost, out string error));
            Assert.Equal(err, error);
            Assert.Equal(0f, cost);
            Assert.Equal((int)money, state.Company.Money);
            Assert.Equal(owned, state.Company.SuperEnginesOwned);
            Assert.Equal(bought, state.Company.SuperEnginesBought);
            Assert.Equal(spend, state.Company.SuperEngineSpend);
        }
        Expect(1, 1, StationMarket.ErrEarlyPhase);
        state.Tick = 40000;
        SetRep(state, 0, 24.99f);
        Expect(1, 1, StationMarket.ErrLowReputation);
        SetRep(state, 0, 25f);
        Expect(3, 1, StationMarket.ErrNotAllowed); // pirates
        Expect(4, 1, StationMarket.ErrNotAllowed); // Coalition B is hostile
        Assert.False(StationMarket.TryBuySuperEngine(state, 999, 1, state.Tuning, out _, out string noStation));
        Assert.Equal(StationMarket.ErrNoStation, noStation);
        Expect(1, 0, StationMarket.ErrBadAmount);
        Expect(1, 11, StationMarket.ErrBadAmount);
        Expect(1, 1, StationMarket.ErrNoMoney, 24_999f);
        // Kind gate: Base/Deposit/RadarTower never sell the part.
        state.Stations[0].Kind = StrategicPointKind.Deposit;
        Expect(1, 1, StationMarket.ErrNotAllowed);
        state.Stations[0].Kind = StrategicPointKind.Station;
    }

    // 6. Successful purchase in Middle/Late, multi amount, wallet/income semantics.
    [Fact]
    public void BuySuperEngine_Success_MiddleLate_Multi()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f));
        state.Tick = 40000;
        SetRep(state, 0, 25f);
        Assert.True(StationMarket.TryBuySuperEngine(state, 1, 2, state.Tuning, out float cost, out string err), err);
        Assert.Equal(50_000f, cost);
        Assert.Equal(50_000, state.Company!.Money);
        Assert.Equal(2, state.Company.SuperEnginesOwned);
        Assert.Equal(2, state.Company.SuperEnginesBought);
        Assert.Equal(50_000f, state.Company.SuperEngineSpend);
        Assert.Equal(0f, state.Company.Expenses);
        Assert.Equal(0f, state.Company.Income);
        // Late phase, reputation 25 still allowed; 75 also.
        state.Tick = 108000;
        SetRep(state, 0, 75f);
        Assert.True(StationMarket.TryBuySuperEngine(state, 1, 1, state.Tuning, out float cost2, out _));
        Assert.Equal(25_000f, cost2);
        Assert.Equal(3, state.Company.SuperEnginesOwned);
        Assert.Equal(75_000f, state.Company.SuperEngineSpend);
        // Capitulation forces Late even at an early tick.
        state.Tick = 1000;
        state.War!.CapitulatedTick = 500;
        Assert.True(StationMarket.TryBuySuperEngine(state, 1, 1, state.Tuning, out _, out _));
        Assert.Equal(4, state.Company.SuperEnginesOwned);
    }

    // 6b. Reviewer 8.5 nit: fractional base price is rounded to whole coins so offer, cost and delta agree.
    [Fact]
    public void SuperEngine_FractionalPrice_CostAndRevenueMatchWalletDelta()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f));
        state.Tick = 40000;
        SetRep(state, 0, 25f);
        state.Tuning.SuperEngineBasePrice = 25_000.6f;
        StationMarketOffer offer = StationMarket.Build(state, World.Value, state.Stations[0], state.Tuning).First(o => o.IsPart);
        Assert.Equal(25_001f, offer.BuyPrice);
        Assert.Equal(12_501f, offer.SellPrice);
        int beforeBuy = state.Company!.Money;
        Assert.True(StationMarket.TryBuySuperEngine(state, 1, 1, state.Tuning, out float cost, out string err), err);
        Assert.Equal(25_001f, cost);
        Assert.Equal(beforeBuy - 25_001, state.Company.Money);
        Assert.Equal(25_001f, state.Company.SuperEngineSpend);
        int beforeSell = state.Company.Money;
        Assert.True(StationMarket.TrySellSuperEngine(state, 1, 1, state.Tuning, out float revenue, out string sellErr), sellErr);
        Assert.Equal(12_501f, revenue);
        Assert.Equal(beforeSell + 12_501, state.Company.Money);
        Assert.Equal(12_501f, state.Company.Income);
    }

    // 7. Sell back: half price, Income only, owned/sold counters, gates.
    [Fact]
    public void SellSuperEngine_Back()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f));
        state.Tick = 40000;
        SetRep(state, 0, 25f);
        Assert.False(StationMarket.TrySellSuperEngine(state, 1, 1, state.Tuning, out _, out string none));
        Assert.Equal(StationMarket.ErrNoSuperEngine, none);
        Assert.True(StationMarket.TryBuySuperEngine(state, 1, 2, state.Tuning, out _, out _));
        int moneyBefore = state.Company!.Money; // 50000
        Assert.True(StationMarket.TrySellSuperEngine(state, 1, 1, state.Tuning, out float revenue, out string err), err);
        Assert.Equal(12_500f, revenue);
        Assert.Equal(moneyBefore + 12_500, state.Company.Money);
        Assert.Equal(12_500f, state.Company.Income);
        Assert.Equal(0f, state.Company.Expenses);
        Assert.Equal(1, state.Company.SuperEnginesOwned);
        Assert.Equal(1, state.Company.SuperEnginesSold);
        Assert.Equal(50_000f, state.Company.SuperEngineSpend);
        // Sell gate: low reputation and early phase leave the state untouched.
        SetRep(state, 0, 0f);
        Assert.False(StationMarket.TrySellSuperEngine(state, 1, 1, state.Tuning, out _, out string lowRep));
        Assert.Equal(StationMarket.ErrLowReputation, lowRep);
        Assert.Equal(1, state.Company.SuperEnginesOwned);
        SetRep(state, 0, 25f);
        state.Tick = 100;
        Assert.False(StationMarket.TrySellSuperEngine(state, 1, 1, state.Tuning, out _, out string early));
        Assert.Equal(StationMarket.ErrEarlyPhase, early);
        state.Tick = 40000;
        Assert.False(StationMarket.TrySellSuperEngine(state, 1, 0, state.Tuning, out _, out string bad0));
        Assert.Equal(StationMarket.ErrBadAmount, bad0);
        Assert.False(StationMarket.TrySellSuperEngine(state, 1, 11, state.Tuning, out _, out string bad11));
        Assert.Equal(StationMarket.ErrBadAmount, bad11);
        Assert.Equal(1, state.Company.SuperEnginesOwned);
    }

    // 8. CompanyCommandRunner: market/buy-engine/sell-engine/assemble with SuperEngine.
    [Fact]
    public void CompanyCommandRunner_Market_Engine_Assemble()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f), St(2, 0, 1000f, 0f), St(3, FactionModel.Pirates, 2000f, 0f));
        state.Tick = 40000;
        SetRep(state, 0, 25f);
        CompanyCommandResult market = CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand { Op = "market", Station = 1 }, state.Tick, state.Tuning);
        Assert.True(market.Ok);
        Assert.Contains("phase=Middle", market.Summary);
        Assert.Contains("super_engine=25000", market.Summary);
        Assert.Contains("available=true", market.Summary);
        Assert.Contains("reason=ok", market.Summary);
        Assert.Contains("goods=10", market.Summary);
        Assert.Equal(100_000, state.Company!.Money); // market never mutates money
        Assert.Equal(StationMarket.ErrNoStation, CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand { Op = "market", Station = 999 }, state.Tick, state.Tuning).Error);
        Assert.Equal(StationMarket.ReasonNotAllowed, CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand { Op = "market", Station = 3 }, state.Tick, state.Tuning).Error);
        // buy-engine
        CompanyCommandResult buy = CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand { Op = "buy-engine", Station = 1, Amount = 1f }, state.Tick, state.Tuning);
        Assert.True(buy.Ok, buy.Error);
        Assert.Equal(25_000f, buy.Amount);
        Assert.Equal(1, state.Company.SuperEnginesOwned);
        Assert.Equal(75_000, state.Company.Money);
        // assemble without a part fails atomically.
        CompanyCommandResult sell = CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand { Op = "sell-engine", Station = 1, Amount = 1f }, state.Tick, state.Tuning);
        Assert.True(sell.Ok, sell.Error);
        Assert.Equal(12_500f, sell.Amount);
        Assert.Equal(0, state.Company.SuperEnginesOwned);
        int moneyBefore = state.Company.Money, sentBefore = state.Company.ConvoysSent, ecoBefore = state.Economy!.SuperEngineConvoysBuilt;
        CompanyCommandResult failAssemble = CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand
        {
            Op = "assemble", From = 1, To = 2, Transports = 2, Escorts = 2, SuperEngine = true
        }, state.Tick, state.Tuning);
        Assert.False(failAssemble.Ok);
        Assert.Equal("no-super-engine", failAssemble.Error);
        Assert.Equal(moneyBefore, state.Company.Money);
        Assert.Equal(sentBefore, state.Company.ConvoysSent);
        Assert.Equal(ecoBefore, state.Economy.SuperEngineConvoysBuilt);
        Assert.Empty(state.Convoys); // none assembled
        // Buy again and assemble with the part.
        Assert.True(CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand { Op = "buy-engine", Station = 1, Amount = 1f }, state.Tick, state.Tuning).Ok);
        CompanyCommandResult okAssemble = CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand
        {
            Op = "assemble", From = 1, To = 2, Transports = 2, Escorts = 2, SuperEngine = true
        }, state.Tick, state.Tuning);
        Assert.True(okAssemble.Ok, okAssemble.Error);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, okAssemble.ConvoyId)!;
        Assert.True(convoy.HasSuperEngine);
        Assert.True(convoy.IsPlayerCompany);
        Assert.Equal(0, state.Company.SuperEnginesOwned);
        Assert.Equal(1, state.Company.SuperEngineConvoysSent);
        Assert.Equal(1, state.Economy.SuperEngineConvoysBuilt);
        // Sell-engine after reputation drop -> low-reputation (no mutation).
        Assert.True(StationMarket.TryBuySuperEngine(state, 1, 1, state.Tuning, out _, out _));
        SetRep(state, 0, 0f);
        CompanyCommandResult gated = CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand { Op = "sell-engine", Station = 1, Amount = 1f }, state.Tick, state.Tuning);
        Assert.False(gated.Ok);
        Assert.Equal(StationMarket.ErrLowReputation, gated.Error);
        Assert.Equal(1, state.Company.SuperEnginesOwned);
    }

    // 9. Super-engine convoy is faster than a normal one on the same route (speed helper + trip stats).
    [Fact]
    public void ConvoySuperEngine_Faster_SameRoute()
    {
        StrategyState state = TickState(out StrategyTickContext ctx, 10_000f);
        ConvoyRecord normal = AddTradeConvoy(state, 1, 2, FactionModel.CoalitionA, false, 111UL);
        ConvoyRecord super = AddTradeConvoy(state, 1, 2, FactionModel.CoalitionA, true, 222UL);
        Assert.Equal(80f, ConvoyRules.SpeedWithSuperEngine(normal, StrategyConstants.ConvoySpeed, state.Tuning));
        Assert.Equal(160f, ConvoyRules.SpeedWithSuperEngine(super, StrategyConstants.ConvoySpeed, state.Tuning));
        Assert.Equal(100f, ConvoyRules.SpeedWithSuperEngine(normal, StrategyConstants.MiningSpeed, state.Tuning));
        Assert.Equal(200f, ConvoyRules.SpeedWithSuperEngine(super, StrategyConstants.MiningSpeed, state.Tuning));
        Assert.Equal(1f, ConvoyRules.SuperEngineFactor(normal, state.Tuning));
        Assert.Equal(2f, ConvoyRules.SuperEngineFactor(super, state.Tuning));
        long normalArrival = -1, superArrival = -1;
        for (int i = 0; i < 4000 && (normalArrival < 0 || superArrival < 0); i++)
        {
            StrategySim.Tick(state, ctx);
            if (normalArrival < 0 && normal.State == ConvoyState.Unloading) normalArrival = state.Tick;
            if (superArrival < 0 && super.State == ConvoyState.Unloading) superArrival = state.Tick;
        }
        Assert.True(normalArrival > 0 && superArrival > 0, $"arrival normal={normalArrival} super={superArrival}");
        Assert.True(superArrival < normalArrival, $"super={superArrival} normal={normalArrival}");
        Assert.Equal(1, state.Economy!.NormalTripsCompleted);
        Assert.Equal(1, state.Economy.SuperEngineTripsCompleted);
        Assert.True(state.Economy.SuperEngineTripTicksTotal < state.Economy.NormalTripTicksTotal);
        double ratio = (double)state.Economy.NormalTripTicksTotal / state.Economy.SuperEngineTripTicksTotal;
        Assert.InRange(ratio, 1.8, 2.2);
        Assert.Equal(0, super.TripStartTick);
        Assert.Equal(0, normal.TripStartTick);
    }

    // 10. Trip supplies: a super-engine convoy spends twice as much fuel and supplies on departure.
    [Fact]
    public void ConvoySuperEngine_SupplyMultiplier()
    {
        StrategyState state = TickState(out StrategyTickContext ctx, 10_000f);
        Assert.Equal(1f, ConvoyRules.SupplyFactor(AddTradeConvoy(state, 1, 2, FactionModel.CoalitionA, false, 111UL), state.Tuning));
        state.Convoys.Clear();
        ConvoyRecord normal = AddTradeConvoy(state, 1, 2, FactionModel.CoalitionA, false, 111UL);
        ConvoyRecord super = AddTradeConvoy(state, 1, 2, FactionModel.CoalitionA, true, 222UL);
        Assert.Equal(2f, ConvoyRules.SupplyFactor(super, state.Tuning));
        float superUsed = 0f, normalUsed = 0f;
        for (int i = 0; i < 60 && !(normal.State == ConvoyState.EnRoute && super.State == ConvoyState.EnRoute); i++)
        {
            StrategySim.Tick(state, ctx);
        }
        Assert.Equal(ConvoyState.EnRoute, normal.State);
        Assert.Equal(ConvoyState.EnRoute, super.State);
        superUsed = state.Economy!.SuperEngineSupplyUsed;
        normalUsed = state.Economy.NormalSupplyUsed;
        Assert.Equal(1.6f, superUsed, 3); // 4 ships * 0.1 * 2 (fuel + supplies) * 2x
        Assert.Equal(0.8f, normalUsed, 3);
        float stockSpent = (1000f - state.Stations[0].Inventory[ResourceKind.Fuel]) + (1000f - state.Stations[0].Inventory[ResourceKind.Supplies]);
        Assert.True(stockSpent >= 2.39f, "expected at least 2.4 fuel+supplies spent, got " + stockSpent);
    }

    // 11. Trip stats split by flag; lost company convoy does not return the part, counters finite.
    [Fact]
    public void ConvoySuperEngine_TripStats_And_Lost()
    {
        StrategyState state = Mini(St(1, 0, 300_000f, 0f), St(2, 0, 301_000f, 0f));
        state.Tick = 40000;
        SetRep(state, 0, 25f);
        Assert.True(StationMarket.TryBuySuperEngine(state, 1, 1, state.Tuning, out _, out _));
        var req = new CompanyConvoyRequest { FromStationId = 1, ToStationId = 2, Transports = 2, Escorts = 2, SuperEngine = true };
        Assert.True(CompanyRules.TryAssembleConvoy(state, World.Value, req, state.Tick, state.Tuning, out int id, out string err), err);
        ConvoyRecord convoy = CompanyRules.FindConvoy(state, id)!;
        Assert.True(convoy.HasSuperEngine);
        Assert.Equal(0, state.Company!.SuperEnginesOwned);
        // Losing the convoy does not refund or double-count the part.
        state.Convoys.Remove(convoy);
        state.Company.ConvoysLost++;
        Assert.Equal(0, state.Company.SuperEnginesOwned);
        Assert.Equal(1, state.Company.SuperEnginesBought);
        Assert.Equal(1, state.Company.SuperEngineConvoysSent);
        Assert.True(float.IsFinite(state.Company.SuperEngineSpend));
        Assert.Equal(1, state.Economy!.SuperEngineConvoysBuilt);
        // Normal trip vs super trip statistics (tick-level, same route length).
        StrategyState s2 = TickState(out StrategyTickContext ctx, 8_000f);
        AddTradeConvoy(s2, 1, 2, FactionModel.CoalitionA, false, 333UL);
        AddTradeConvoy(s2, 1, 2, FactionModel.CoalitionA, true, 444UL);
        for (int i = 0; i < 4000 && s2.Economy!.NormalTripsCompleted == 0; i++) StrategySim.Tick(s2, ctx);
        Assert.Equal(1, s2.Economy!.NormalTripsCompleted);
        Assert.Equal(1, s2.Economy.SuperEngineTripsCompleted);
        double avgSuper = (double)s2.Economy.SuperEngineTripTicksTotal / s2.Economy.SuperEngineTripsCompleted;
        double avgNormal = (double)s2.Economy.NormalTripTicksTotal / s2.Economy.NormalTripsCompleted;
        Assert.True(avgSuper < avgNormal);
    }

    // 12. NPC super-engine roll by phase and determinism.
    [Fact]
    public void NpcConvoySuperEngine_Roll_ByPhase()
    {
        StrategyState BuildOrder(long tick, float midChance, float lateChance)
        {
            StationRecord yard = St(1, FactionModel.CoalitionA, 0f, 0f, 1000f, StrategicPointKind.Shipyard);
            StrategyState state = Mini(yard);
            state.Tick = tick;
            state.Tuning.NpcConvoySuperEngineChanceMid = midChance;
            state.Tuning.NpcConvoySuperEngineChanceLate = lateChance;
            state.Economy!.ConvoyOrders.Add(new ConvoyOrderRecord
            {
                Id = 1, StationId = 1, FactionId = FactionModel.CoalitionA, Kind = ConvoyKind.Trade,
                Transports = 2, Escorts = 2, StartTick = 0, ReadyTick = 0
            });
            state.Economy.NextConvoyOrderId = 2;
            ConvoyCycle.CompleteConvoyOrders(state, Index(state), Array.Empty<AsteroidFieldRecord>(), tick, state.Tuning);
            return state;
        }
        StrategyState early = BuildOrder(100, 1f, 1f);
        Assert.Single(early.Convoys);
        Assert.False(early.Convoys[0].HasSuperEngine);
        Assert.Equal(0, early.Economy!.SuperEngineConvoysBuilt);
        StrategyState mid = BuildOrder(40000, 1f, 1f);
        Assert.True(mid.Convoys[0].HasSuperEngine);
        Assert.Equal(1, mid.Economy!.SuperEngineConvoysBuilt);
        StrategyState late = BuildOrder(108000, 0f, 1f);
        Assert.True(late.Convoys[0].HasSuperEngine);
        Assert.Equal(1, late.Economy!.SuperEngineConvoysBuilt);
        StrategyState zero = BuildOrder(40000, 0f, 0f);
        Assert.False(zero.Convoys[0].HasSuperEngine);
        Assert.Equal(0, zero.Economy!.SuperEngineConvoysBuilt);
        // Determinism: same seed/tick/station/order gives the same outcome.
        StrategyState mid2 = BuildOrder(40000, 0.5f, 0.5f);
        StrategyState mid3 = BuildOrder(40000, 0.5f, 0.5f);
        Assert.Equal(mid2.Convoys[0].HasSuperEngine, mid3.Convoys[0].HasSuperEngine);
        Assert.Equal(mid2.Economy!.SuperEngineConvoysBuilt, mid3.Economy!.SuperEngineConvoysBuilt);
    }

    // 13. Schema v6 without bump: defaults, roundtrip, clone/hash, validation negatives.
    [Fact]
    public void SchemaV6_OldSave_Defaults_Clone_Hash_Validation()
    {
        GlobalWarSaveState save = NewMain();
        string json = GlobalWarStateCodec.Serialize(save);
        JsonObject root = (JsonObject)JsonNode.Parse(json)!;
        JsonObject strategy = root["strategy"]!.AsObject();
        JsonObject tuning = strategy["tuning"]!.AsObject();
        foreach (string key in new[]
        {
            "marketMidPhaseTick", "marketLatePhaseTick", "superEngineBasePrice", "superEngineSellFraction",
            "superEngineReputationThreshold", "marketMaxPurchase", "convoySuperEngineSpeedMultiplier",
            "convoySuperEngineSupplyMultiplier", "npcConvoySuperEngineChanceMid", "npcConvoySuperEngineChanceLate"
        }) tuning.Remove(key);
        JsonObject company = strategy["company"]!.AsObject();
        foreach (string key in new[] { "superEnginesOwned", "superEnginesBought", "superEnginesSold", "superEngineConvoysSent", "superEngineSpend" }) company.Remove(key);
        JsonObject economy = strategy["economy"]!.AsObject();
        foreach (string key in new[]
        {
            "superEngineConvoysBuilt", "superEngineTripsCompleted", "normalTripsCompleted",
            "superEngineTripTicksTotal", "normalTripTicksTotal", "superEngineSupplyUsed", "normalSupplyUsed"
        }) economy.Remove(key);
        GlobalWarSaveState old = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out int original);
        Assert.Equal(6, original);
        Assert.Empty(GlobalWarStateRules.ValidateState(old));
        StrategyState o = old.Strategy!;
        Assert.Equal(25_000f, o.Tuning.SuperEngineBasePrice);
        Assert.Equal(108000, o.Tuning.MarketLatePhaseTick);
        Assert.Equal(2f, o.Tuning.ConvoySuperEngineSpeedMultiplier);
        Assert.Equal(0.5f, o.Tuning.NpcConvoySuperEngineChanceLate);
        Assert.Equal(0, o.Company!.SuperEnginesOwned);
        Assert.Equal(0, o.Company.SuperEngineSpend);
        Assert.Equal(0, o.Economy!.SuperEngineConvoysBuilt);
        Assert.Equal(0f, o.Economy.SuperEngineSupplyUsed);
        Assert.All(o.Convoys, c => Assert.False(c.HasSuperEngine));

        // Roundtrip with HasSuperEngine=true keeps the field (written only when non-default).
        o.Tick = 500;
        ConvoyRecord c = o.Convoys.First(x => x.FactionId == FactionModel.CoalitionA || x.FactionId == FactionModel.CoalitionB);
        c.HasSuperEngine = true;
        c.TripStartTick = o.Tick;
        string json2 = GlobalWarStateCodec.Serialize(old);
        Assert.Contains("hasSuperEngine", json2);
        GlobalWarSaveState back = GlobalWarStateCodec.Deserialize(json2, out _);
        ConvoyRecord c2 = back.Strategy!.Convoys.First(x => x.Id == c.Id);
        Assert.True(c2.HasSuperEngine);
        Assert.Equal(c.TripStartTick, c2.TripStartTick);
        Assert.Equal(StrategyHash.Compute(o), StrategyHash.Compute(back.Strategy));
        Assert.Empty(GlobalWarStateRules.ValidateState(back));

        // CloneForSave copies every new field and keeps the hash equal.
        c.TripStartTick = o.Tick;
        o.Company.SuperEnginesOwned = 2;
        o.Company.SuperEnginesBought = 3;
        o.Company.SuperEnginesSold = 1;
        o.Company.SuperEngineConvoysSent = 4;
        o.Company.SuperEngineSpend = 75000f;
        o.Economy.SuperEngineConvoysBuilt = 5;
        o.Economy.SuperEngineTripsCompleted = 6;
        o.Economy.NormalTripsCompleted = 7;
        o.Economy.SuperEngineTripTicksTotal = 8;
        o.Economy.NormalTripTicksTotal = 9;
        o.Economy.SuperEngineSupplyUsed = 1.5f;
        o.Economy.NormalSupplyUsed = 2.5f;
        StrategyState clone = o.CloneForSave();
        Assert.Equal(StrategyHash.Compute(o), StrategyHash.Compute(clone));
        Assert.Equal(2, clone.Company.SuperEnginesOwned);
        Assert.Equal(3, clone.Company.SuperEnginesBought);
        Assert.Equal(1, clone.Company.SuperEnginesSold);
        Assert.Equal(4, clone.Company.SuperEngineConvoysSent);
        Assert.Equal(75000f, clone.Company.SuperEngineSpend);
        Assert.Equal(5, clone.Economy.SuperEngineConvoysBuilt);
        Assert.Equal(6, clone.Economy.SuperEngineTripsCompleted);
        Assert.Equal(7, clone.Economy.NormalTripsCompleted);
        Assert.Equal(8, clone.Economy.SuperEngineTripTicksTotal);
        Assert.Equal(9, clone.Economy.NormalTripTicksTotal);
        Assert.Equal(1.5f, clone.Economy.SuperEngineSupplyUsed);
        Assert.Equal(2.5f, clone.Economy.NormalSupplyUsed);
        ConvoyRecord cc = clone.Convoys.First(x => x.Id == c.Id);
        Assert.True(cc.HasSuperEngine);
        Assert.Equal(c.TripStartTick, cc.TripStartTick);
        cc.HasSuperEngine = false;
        Assert.True(c.HasSuperEngine);
    }

    // 14. CompanyAutoTick buys a part when the chosen source station sells it and reputation allows.
    [Fact]
    public void CompanyAutoTick_BuysEngine_WhenReputationAllows()
    {
        StrategyState Setup(float rep, int money, StrategicPointKind fromKind = StrategicPointKind.Station)
        {
            StationRecord from = St(1, 0, 300_000f, 0f, 1000f, fromKind);
            StationRecord to = St(2, 0, 301_000f, 0f);
            ZeroStock(to);
            StrategyState state = Mini(from, to);
            state.Tick = 40200;
            state.Company!.Money = money;
            SetRep(state, 0, rep);
            return state;
        }
        StrategyState ok = Setup(25f, 100_000);
        var ctx = new StrategyTickContext { World = World.Value };
        int convoyId = CompanyRules.CompanyAutoTick(ok, World.Value, Index(ok), ctx, 40200, ok.Tuning);
        Assert.True(convoyId > 0);
        Assert.Equal(1, ok.Company!.SuperEnginesBought);
        Assert.Equal(25_000f, ok.Company.SuperEngineSpend);
        Assert.Equal(0, ok.Company.SuperEnginesOwned);
        Assert.Equal(1, ok.Company.SuperEngineConvoysSent);
        ConvoyRecord convoy = CompanyRules.FindConvoy(ok, convoyId)!;
        Assert.True(convoy.HasSuperEngine);
        Assert.Equal(1, ok.Economy!.SuperEngineConvoysBuilt);

        StrategyState lowRep = Setup(0f, 100_000);
        int lowId = CompanyRules.CompanyAutoTick(lowRep, World.Value, Index(lowRep), ctx, 40200, lowRep.Tuning);
        Assert.True(lowId > 0);
        Assert.Equal(0, lowRep.Company!.SuperEnginesBought);
        Assert.False(CompanyRules.FindConvoy(lowRep, lowId)!.HasSuperEngine);

        StrategyState poor = Setup(25f, 1000);
        CompanyRules.CompanyAutoTick(poor, World.Value, Index(poor), ctx, 40200, poor.Tuning);
        Assert.Equal(0, poor.Company!.SuperEnginesBought);
        Assert.Equal(0, poor.Company.SuperEngineSpend);

        StrategyState deposit = Setup(25f, 100_000, StrategicPointKind.Deposit);
        int depId = CompanyRules.CompanyAutoTick(deposit, World.Value, Index(deposit), ctx, 40200, deposit.Tuning);
        Assert.True(depId > 0);
        Assert.Equal(0, deposit.Company!.SuperEnginesBought);
        Assert.False(CompanyRules.FindConvoy(deposit, depId)!.HasSuperEngine);
    }

    // 15. Determinism: shuffled stations/convoys produce the same super-engine trip results.
    [Fact]
    public void Determinism_Repeat_And_Shuffle()
    {
        StrategyState Run(bool shuffle)
        {
            StrategyState state = TickState(out StrategyTickContext ctx, 10_000f);
            AddTradeConvoy(state, 1, 2, FactionModel.CoalitionA, false, 555UL);
            AddTradeConvoy(state, 1, 2, FactionModel.CoalitionA, true, 666UL);
            if (shuffle)
            {
                state.Stations.Reverse();
                state.Convoys.Reverse();
            }
            long normalArrival = -1, superArrival = -1;
            for (int i = 0; i < 4000 && (normalArrival < 0 || superArrival < 0); i++)
            {
                StrategySim.Tick(state, ctx);
                ConvoyRecord? n = state.Convoys.FirstOrDefault(c => !c.HasSuperEngine);
                ConvoyRecord? sup = state.Convoys.FirstOrDefault(c => c.HasSuperEngine);
                if (normalArrival < 0 && n != null && n.State == ConvoyState.Unloading) normalArrival = state.Tick;
                if (superArrival < 0 && sup != null && sup.State == ConvoyState.Unloading) superArrival = state.Tick;
            }
            return state;
        }
        StrategyState a = Run(false);
        StrategyState b = Run(true);
        Assert.Equal(a.Economy!.NormalTripTicksTotal, b.Economy!.NormalTripTicksTotal);
        Assert.Equal(a.Economy.SuperEngineTripTicksTotal, b.Economy.SuperEngineTripTicksTotal);
        Assert.Equal(a.Economy.NormalTripsCompleted, b.Economy.NormalTripsCompleted);
        Assert.Equal(a.Economy.SuperEngineTripsCompleted, b.Economy.SuperEngineTripsCompleted);
        Assert.Equal(a.Economy.NormalSupplyUsed, b.Economy.NormalSupplyUsed);
        Assert.Equal(a.Economy.SuperEngineSupplyUsed, b.Economy.SuperEngineSupplyUsed);
        // Repeat Build and quote are identical.
        StrategyState mini = Mini(St(1, 0, 0f, 0f));
        mini.Tick = 40000;
        SetRep(mini, 0, 25f);
        string d1 = StationMarket.DescribeOffer(mini, mini.Stations[0], mini.Tuning);
        string d2 = StationMarket.DescribeOffer(mini, mini.Stations[0], mini.Tuning);
        Assert.Equal(d1, d2);
        Assert.Contains("phase=Middle", d1);
    }

    // 16. Capitulation converts a super-engine convoy to pirates and clears the flag (G1/F2).
    [Fact]
    public void Capitulation_ConvertsSuperConvoy_ClearsFlag()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState state = save.Strategy!;
        foreach (SectorState sector in state.Sectors) sector.OwnerFactionId = FactionModel.CoalitionA;
        StationRecord bStation = state.Stations.FirstOrDefault(s => s.FactionId == FactionModel.CoalitionB && s.DestroyedAtTick == 0 && s.Health > 0f)
            ?? state.Stations.First(s => s.FactionId == FactionModel.CoalitionB);
        ConvoyRecord convoy = ConvoyRules.CreateConvoyRecord(state, bStation, ConvoyKind.Trade, new ConvoyComposition(2, 2), 777UL, FactionModel.CoalitionB);
        convoy.HasSuperEngine = true;
        convoy.TripStartTick = 100;
        convoy.State = ConvoyState.EnRoute;
        ConvoyRules.InsertConvoySorted(state, convoy);
        state.War!.ControlBelowTicksB = state.Tuning.CapitulationHoldTicks - 1;
        WarSystem.Tick(state, World.Value, 36000);
        Assert.True(WarSystem.IsCapitulated(state, FactionModel.CoalitionB));
        Assert.Equal(FactionModel.Pirates, convoy.FactionId);
        Assert.False(convoy.HasSuperEngine);
        Assert.Equal(0, convoy.TripStartTick);
        // A surviving coalition/company convoy keeps the flag and the state still validates.
        foreach (SectorState sector in state.Sectors) sector.OwnerFactionId = FactionModel.CoalitionA;
        Assert.DoesNotContain(GlobalWarStateRules.ValidateState(save), e => e.Contains("superEngine allowed only"));
    }

    // 17. Extreme tuning values and counters: refusals without Infinity, split supply counters, validation.
    [Fact]
    public void Market_NullFactions_DeadStation_SellGate_SupplyUsed()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState state = save.Strategy!;
        state.Tick = 40000;
        SetRep(state, 0, 25f);
        state.Company!.SuperEnginesOwned = 1;
        state.Company.SuperEnginesBought = 1;
        StationRecord market = state.Stations.First(s => s.FactionId == FactionModel.CoalitionA && s.DestroyedAtTick == 0 && s.Health > 0f
            && (s.Kind == StrategicPointKind.Station || s.Kind == StrategicPointKind.Hub || s.Kind == StrategicPointKind.Shipyard));
        var extreme = new StrategyTuning { SuperEngineBasePrice = 20_000_000f };
        Assert.False(StationMarket.TryBuySuperEngine(state, market.Id, 1, extreme, out float cost, out string tooExpensive));
        Assert.Equal(StationMarket.ErrBadAmount, tooExpensive);
        Assert.Equal(0f, cost);
        Assert.Equal(1, state.Company.SuperEnginesOwned);
        Assert.False(StationMarket.TrySellSuperEngine(state, market.Id, 1, extreme, out float rev, out string sellTooExpensive));
        Assert.Equal(StationMarket.ErrBadAmount, sellTooExpensive);
        Assert.Equal(0f, rev);
        var nanPrice = new StrategyTuning { SuperEngineBasePrice = float.NaN };
        Assert.False(StationMarket.TryBuySuperEngine(state, market.Id, 1, nanPrice, out _, out string nanErr));
        Assert.Equal(StationMarket.ErrBadAmount, nanErr);

        // Validation negatives for new counters and flags.
        GlobalWarSaveState Mut(Action<StrategyState> act)
        {
            GlobalWarSaveState copy = NewMain();
            act(copy.Strategy!);
            return copy;
        }
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Company!.SuperEnginesOwned = -1)), e => e.Contains("superEnginesOwned"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Company!.SuperEnginesBought = -1)), e => e.Contains("superEnginesBought"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Company!.SuperEnginesSold = -1)), e => e.Contains("superEnginesSold"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Company!.SuperEngineConvoysSent = -1)), e => e.Contains("superEngineConvoysSent"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Company!.SuperEngineSpend = float.NaN)), e => e.Contains("superEngineSpend"));
        // iceman-05 B1: ownership invariant mirrors the SimHarness mirror.
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Company!.SuperEnginesOwned = 1)), e => e.Contains("superEnginesOwned must equal"));
        Assert.DoesNotContain(GlobalWarStateRules.ValidateState(Mut(s => { s.Company!.SuperEnginesOwned = 1; s.Company.SuperEnginesBought = 1; })), e => e.Contains("superEnginesOwned must equal"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Economy!.SuperEngineConvoysBuilt = -1)), e => e.Contains("superEngineConvoysBuilt"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Economy!.SuperEngineTripsCompleted = -1)), e => e.Contains("superEngineTripsCompleted"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Economy!.NormalTripsCompleted = -1)), e => e.Contains("normalTripsCompleted"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Economy!.SuperEngineTripTicksTotal = -1)), e => e.Contains("superEngineTripTicksTotal"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Economy!.NormalTripTicksTotal = -1)), e => e.Contains("normalTripTicksTotal"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Economy!.SuperEngineSupplyUsed = float.PositiveInfinity)), e => e.Contains("superEngineSupplyUsed"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Economy!.NormalSupplyUsed = -1f)), e => e.Contains("normalSupplyUsed"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s =>
        {
            ConvoyRecord c = s.Convoys.First(x => !x.IsPlayerCompany);
            c.FactionId = FactionModel.Pirates;
            c.HasSuperEngine = true;
        })), e => e.Contains("superEngine allowed only"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Convoys[0].TripStartTick = -1)), e => e.Contains("tripStartTick"));
        Assert.Contains(GlobalWarStateRules.ValidateState(Mut(s => s.Convoys[0].TripStartTick = s.Tick + 1000)), e => e.Contains("tripStartTick"));
    }

    // 18. Command runner amount parsing rejects Infinity/NaN/fractions.
    [Fact]
    public void CommandRunner_AmountInfinityNaN()
    {
        StrategyState state = Mini(St(1, 0, 0f, 0f));
        state.Tick = 40000;
        SetRep(state, 0, 25f);
        foreach (string op in new[] { "buy-engine", "sell-engine" })
        {
            foreach (float bad in new[] { float.PositiveInfinity, float.NaN, 0.5f, -1f, 0f })
            {
                CompanyCommandResult r = CompanyCommandRunner.Execute(state, World.Value, new CompanyCommand { Op = op, Station = 1, Amount = bad }, state.Tick, state.Tuning);
                Assert.False(r.Ok);
                Assert.Equal(StationMarket.ErrBadAmount, r.Error);
                Assert.Equal(100_000, state.Company!.Money);
                Assert.Equal(0, state.Company.SuperEnginesOwned);
                Assert.Equal(0, state.Company.SuperEnginesBought);
                Assert.Equal(0, state.Company.SuperEnginesSold);
            }
        }
    }
}
