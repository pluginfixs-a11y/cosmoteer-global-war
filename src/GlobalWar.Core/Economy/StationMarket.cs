using System;
using System.Collections.Generic;
using System.Globalization;
using GlobalWar.Core.Company;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Economy;

/// <summary>8.5 (Q125): station market war phase - early, middle or late (time / capitulation driven).</summary>
public enum MarketPhase
{
    Early = 0,
    Middle = 1,
    Late = 2
}

/// <summary>8.5 (Q125): one market offer of a station (a trade good or the super-engine part).</summary>
public sealed class StationMarketOffer
{
    public string ProductId { get; set; } = "";
    public bool IsPart { get; set; }
    public float BuyPrice { get; set; }
    public float SellPrice { get; set; }
    public bool Available { get; set; }
    public string Reason { get; set; } = "";
}

/// <summary>
/// 8.5 (Q125): deterministic station market layered on top of PriceTable (8.1-8.4 trade untouched).
/// Goods of a station depend on faction x station kind x war phase; the super-engine part is sold
/// on live allowed Station/Hub/Shipyard stations from the middle phase at Friendly+ reputation.
/// Pure read functions (Build/DescribeOffer) never mutate the state; TryBuy/TrySell are atomic.
/// </summary>
public static class StationMarket
{
    public const string SuperEngineProduct = "super_engine";
    public const string SuperEnginePartId = "globalwar.super_engine";

    public const string ReasonOk = "";
    public const string ReasonNotAllowed = "not-allowed";
    public const string ReasonEarlyPhase = "early-phase";
    public const string ReasonLowReputation = "low-reputation";

    public const string ErrNoStation = "no-station";
    public const string ErrNotAllowed = "not-allowed";
    public const string ErrEarlyPhase = "early-phase";
    public const string ErrLowReputation = "low-reputation";
    public const string ErrBadAmount = "bad-amount";
    public const string ErrNoMoney = "no-money";
    public const string ErrNoSuperEngine = "no-super-engine";

    public const float SuperEnginePriceCap = 10_000_000f;

    private static readonly HashSet<string> EarlyGoods = new HashSet<string>(StringComparer.Ordinal)
    {
        ResourceKind.Ore, ResourceKind.Supplies, ResourceKind.Ammo, ResourceKind.Fuel,
        ResourceKind.Iron, ResourceKind.Copper, ResourceKind.Carbon, ResourceKind.Sulfur
    };

    private static readonly HashSet<string> MiddleExtra = new HashSet<string>(StringComparer.Ordinal)
    {
        ResourceKind.Gold, ResourceKind.Tritanium, ResourceKind.Uranium
    };

    private static readonly HashSet<string> Materials = new HashSet<string>(StringComparer.Ordinal)
    {
        ResourceKind.Iron, ResourceKind.Copper, ResourceKind.Carbon, ResourceKind.Gold,
        ResourceKind.Tritanium, ResourceKind.Sulfur, ResourceKind.Uranium, ResourceKind.Hyperium
    };

    private static readonly HashSet<string> Military = new HashSet<string>(StringComparer.Ordinal)
    {
        ResourceKind.Supplies, ResourceKind.Ammo, ResourceKind.Fuel
    };

    private static readonly HashSet<string> TradeGoods = new HashSet<string>(StringComparer.Ordinal)
    {
        ResourceKind.Supplies, ResourceKind.Ammo, ResourceKind.Fuel,
        ResourceKind.Iron, ResourceKind.Copper, ResourceKind.Carbon, ResourceKind.Gold,
        ResourceKind.Tritanium, ResourceKind.Sulfur, ResourceKind.Uranium, ResourceKind.Hyperium
    };

    public static MarketPhase PhaseFor(StrategyState state, StrategyTuning? tuning = null)
    {
        StrategyTuning t = tuning ?? state?.Tuning ?? new StrategyTuning();
        if (state?.War != null && state.War.CapitulatedTick > 0) return MarketPhase.Late;
        long tick = state?.Tick ?? 0;
        long mid = Math.Max(0, t.MarketMidPhaseTick);
        long late = Math.Max(mid, t.MarketLatePhaseTick);
        if (tick >= late) return MarketPhase.Late;
        if (tick >= mid) return MarketPhase.Middle;
        return MarketPhase.Early;
    }

    public static bool SellsGood(int factionId, StrategicPointKind kind, string? resourceId, MarketPhase phase, StrategyTuning? tuning = null)
    {
        if (!ResourceCatalog.IsKnown(resourceId)) return false;
        string id = resourceId!;
        // Phase mask: early base goods, middle adds the rare materials, late adds hyperium.
        if (!EarlyGoods.Contains(id))
        {
            if (phase == MarketPhase.Middle && MiddleExtra.Contains(id)) { }
            else if (phase == MarketPhase.Late && (MiddleExtra.Contains(id) || id == ResourceKind.Hyperium)) { }
            else return false;
        }
        bool knownFaction = factionId == FactionModel.CoalitionA || factionId == FactionModel.CoalitionB
            || factionId == FactionModel.Traders || factionId == FactionModel.MiningCompanies
            || factionId == FactionModel.Mercenaries;
        if (!knownFaction) return false;
        // Reviewer 8.5: type-defined kinds (Hub/Deposit/Base) do not intersect with the faction mask
        // (requirements: Hub - all 11 trade goods except pirates, Deposit - ore only, Base - military
        // only); pirates and unknown factions are already rejected above.
        switch (kind)
        {
            case StrategicPointKind.Hub:
                return TradeGoods.Contains(id);
            case StrategicPointKind.Deposit:
                return id == ResourceKind.Ore;
            case StrategicPointKind.Base:
                return Military.Contains(id);
            case StrategicPointKind.RadarTower:
                return false;
        }
        bool factionOk;
        switch (factionId)
        {
            case FactionModel.CoalitionA:
            case FactionModel.CoalitionB:
            case FactionModel.Traders:
                factionOk = TradeGoods.Contains(id);
                break;
            case FactionModel.MiningCompanies:
                factionOk = id == ResourceKind.Ore || Materials.Contains(id);
                break;
            case FactionModel.Mercenaries:
                factionOk = Military.Contains(id) || Materials.Contains(id);
                break;
            default:
                factionOk = false;
                break;
        }
        if (!factionOk) return false;
        // Station/Shipyard intersect the faction mask with the kind mask.
        switch (kind)
        {
            case StrategicPointKind.Station:
                return true;
            case StrategicPointKind.Shipyard:
                return Materials.Contains(id) || Military.Contains(id);
            default:
                return false;
        }
    }

    public static bool SellsSuperEngine(StrategyState? state, StationRecord? station, StrategyTuning? tuning, out string reason)
    {
        reason = ReasonNotAllowed;
        if (state == null || state.Factions?.Reputation == null) return false;
        if (station == null || !ConvoyRoutes.IsLiveStation(station))
        {
            reason = ErrNoStation;
            return false;
        }
        if (!CompanyRules.IsAllowedStation(state, station))
        {
            reason = ReasonNotAllowed;
            return false;
        }
        if (station.Kind != StrategicPointKind.Station && station.Kind != StrategicPointKind.Hub && station.Kind != StrategicPointKind.Shipyard)
        {
            reason = ReasonNotAllowed;
            return false;
        }
        StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning();
        if (PhaseFor(state, t) == MarketPhase.Early)
        {
            reason = ReasonEarlyPhase;
            return false;
        }
        float threshold = float.IsFinite(t.SuperEngineReputationThreshold) ? t.SuperEngineReputationThreshold : 25f;
        float reputation = FactionModel.GetReputation(state.Factions, station.FactionId);
        if (!float.IsFinite(reputation) || reputation < threshold)
        {
            reason = ReasonLowReputation;
            return false;
        }
        reason = ReasonOk;
        return true;
    }

    private static bool StationUsable(StrategyState? state, StationRecord? station)
    {
        if (state == null || station == null) return false;
        if (!ConvoyRoutes.IsLiveStation(station)) return false;
        return CompanyRules.IsAllowedStation(state, station);
    }

    /// <summary>Reviewer 8.5: base price in whole coins so offer price, charge and wallet delta agree.</summary>
    private static float WholeBasePrice(StrategyTuning t)
    {
        float basePrice = t.SuperEngineBasePrice;
        if (!float.IsFinite(basePrice) || basePrice <= 0f) return 0f;
        float whole = MathF.Round(basePrice, MidpointRounding.AwayFromZero);
        return float.IsFinite(whole) && whole > 0f ? whole : 0f;
    }

    private static float SuperEngineBuyPrice(StrategyTuning t)
    {
        return WholeBasePrice(t);
    }

    private static float SuperEngineSellPrice(StrategyTuning t)
    {
        float whole = WholeBasePrice(t);
        float fraction = t.SuperEngineSellFraction;
        if (whole <= 0f || !float.IsFinite(fraction) || fraction < 0f) return 0f;
        return WholeCoins(whole * fraction);
    }

    /// <summary>Wallet money is whole coins; round a float price to the coin amount actually applied.</summary>
    private static float WholeCoins(float value)
    {
        if (!float.IsFinite(value) || value <= 0f) return 0f;
        float whole = MathF.Round(value, MidpointRounding.AwayFromZero);
        return float.IsFinite(whole) && whole > 0f ? whole : 0f;
    }

    public static List<StationMarketOffer> Build(StrategyState state, WorldModel world, StationRecord station, StrategyTuning? tuning = null)
    {
        var offers = new List<StationMarketOffer>();
        if (state == null || station == null) return offers;
        StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning();
        MarketPhase phase = PhaseFor(state, t);
        bool usable = StationUsable(state, station);
        Dictionary<int, SortedDictionary<string, float>> prices = world != null
            ? PriceTable.Build(state, world, t)
            : new Dictionary<int, SortedDictionary<string, float>>();
        for (int r = 0; r < ResourceCatalog.All.Count; r++)
        {
            ResourceDef def = ResourceCatalog.All[r];
            if (!SellsGood(station.FactionId, station.Kind, def.Id, phase, t)) continue;
            float sell = EconomyCycle.PriceAt(prices, station.Id, def.Id);
            offers.Add(new StationMarketOffer
            {
                ProductId = def.Id,
                IsPart = false,
                SellPrice = float.IsFinite(sell) && sell > 0f ? sell : 0f,
                BuyPrice = PriceTable.BuyPrice(sell),
                Available = usable,
                Reason = usable ? ReasonOk : ReasonNotAllowed
            });
        }
        SellsSuperEngine(state, station, t, out string superReason);
        if (!usable)
        {
            // G8: a dead/forbidden station exposes every offer as unavailable with one reason code.
            superReason = ReasonNotAllowed;
        }
        offers.Add(new StationMarketOffer
        {
            ProductId = SuperEngineProduct,
            IsPart = true,
            BuyPrice = SuperEngineBuyPrice(t),
            SellPrice = SuperEngineSellPrice(t),
            Available = usable && superReason.Length == 0,
            Reason = superReason
        });
        offers.Sort((a, b) => string.CompareOrdinal(a.ProductId, b.ProductId));
        return offers;
    }

    public static bool TryBuySuperEngine(StrategyState? state, int stationId, int amount, StrategyTuning? tuning, out float cost, out string error)
    {
        cost = 0f;
        error = "";
        if (state?.Company == null || state.Economy == null)
        {
            error = ErrNotAllowed;
            return false;
        }
        StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning();
        int maxPurchase = t.MarketMaxPurchase >= 1 ? t.MarketMaxPurchase : 10;
        if (amount < 1 || amount > maxPurchase)
        {
            error = ErrBadAmount;
            return false;
        }
        StationRecord? station = CompanyRules.FindStation(state, stationId);
        if (station == null)
        {
            error = ErrNoStation;
            return false;
        }
        if (!SellsSuperEngine(state, station, t, out string reason))
        {
            error = reason;
            return false;
        }
        float basePrice = t.SuperEngineBasePrice;
        if (!float.IsFinite(basePrice) || basePrice <= 0f || basePrice > SuperEnginePriceCap)
        {
            error = ErrBadAmount;
            return false;
        }
        float unitPrice = WholeBasePrice(t);
        if (unitPrice <= 0f)
        {
            error = ErrBadAmount;
            return false;
        }
        float computedCost = EconomyRules.Round2(unitPrice * amount);
        if (!float.IsFinite(computedCost) || computedCost <= 0f)
        {
            error = ErrBadAmount;
            return false;
        }
        int paid = computedCost >= PlayerMoneyRules.MaxMoney ? PlayerMoneyRules.MaxMoney : (int)MathF.Ceiling(computedCost - 1e-4f);
        if (paid < 0) paid = 0;
        CompanyState company = state.Company;
        if (paid > company.Money)
        {
            error = ErrNoMoney;
            return false;
        }
        float newSpend = EconomyRules.Round2(company.SuperEngineSpend + paid);
        if (!float.IsFinite(newSpend))
        {
            error = ErrBadAmount;
            return false;
        }
        // Reviewer 8.5: cost is the exact wallet debit (paid) so Amount and Money delta always match.
        cost = paid;
        company.Money -= paid;
        company.SuperEngineSpend = newSpend;
        company.SuperEnginesBought += amount;
        company.SuperEnginesOwned += amount;
        error = "";
        return true;
    }

    public static bool TrySellSuperEngine(StrategyState? state, int stationId, int amount, StrategyTuning? tuning, out float revenue, out string error)
    {
        revenue = 0f;
        error = "";
        if (state?.Company == null || state.Economy == null)
        {
            error = ErrNotAllowed;
            return false;
        }
        StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning();
        int maxPurchase = t.MarketMaxPurchase >= 1 ? t.MarketMaxPurchase : 10;
        if (amount < 1 || amount > maxPurchase)
        {
            error = ErrBadAmount;
            return false;
        }
        StationRecord? station = CompanyRules.FindStation(state, stationId);
        if (station == null)
        {
            error = ErrNoStation;
            return false;
        }
        if (!SellsSuperEngine(state, station, t, out string reason))
        {
            error = reason;
            return false;
        }
        CompanyState company = state.Company;
        if (company.SuperEnginesOwned < amount)
        {
            error = ErrNoSuperEngine;
            return false;
        }
        float basePrice = t.SuperEngineBasePrice;
        float fraction = t.SuperEngineSellFraction;
        if (!float.IsFinite(basePrice) || basePrice <= 0f || basePrice > SuperEnginePriceCap
            || !float.IsFinite(fraction) || fraction < 0f || fraction > 1f)
        {
            error = ErrBadAmount;
            return false;
        }
        float unitBase = WholeBasePrice(t);
        if (unitBase <= 0f)
        {
            error = ErrBadAmount;
            return false;
        }
        float computedRevenue = WholeCoins(unitBase * fraction * amount);
        if (!float.IsFinite(computedRevenue) || computedRevenue < 0f)
        {
            error = ErrBadAmount;
            return false;
        }
        float newIncome = EconomyRules.Round2(company.Income + computedRevenue);
        if (!float.IsFinite(newIncome))
        {
            error = ErrBadAmount;
            return false;
        }
        revenue = computedRevenue;
        company.Money = PlayerMoneyRules.ApplyIncome(company.Money, revenue);
        company.Income = newIncome;
        company.SuperEnginesSold += amount;
        company.SuperEnginesOwned -= amount;
        error = "";
        return true;
    }

    public static string DescribeOffer(StrategyState state, StationRecord station, StrategyTuning? tuning = null)
    {
        StrategyTuning t = tuning ?? state?.Tuning ?? new StrategyTuning();
        MarketPhase phase = PhaseFor(state, t);
        List<StationMarketOffer> offers = Build(state!, null!, station, t);
        int goods = 0;
        float superBuy = SuperEngineBuyPrice(t);
        bool superAvailable = false;
        string superReason = ReasonNotAllowed;
        for (int i = 0; i < offers.Count; i++)
        {
            StationMarketOffer o = offers[i];
            if (o.IsPart)
            {
                superBuy = o.BuyPrice;
                superAvailable = o.Available;
                superReason = o.Reason;
            }
            else
            {
                goods++;
            }
        }
        string reasonText = superReason.Length == 0 ? "ok" : superReason;
        return string.Format(CultureInfo.InvariantCulture,
            "phase={0} super_engine={1:0.##} available={2} reason={3} goods={4}",
            phase, superBuy, superAvailable ? "true" : "false", reasonText, goods);
    }
}
