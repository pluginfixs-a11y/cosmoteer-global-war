using System;
using System.Collections.Generic;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Company;

/// <summary>
/// 8.4: manual company trade - selling a resource/loot from a company convoy's hold (within the
/// docking radius) or from a Coalition A station stock, and buying a resource into a station stock
/// with the 5% BuyPrice spread. All errors leave the state unchanged.
/// </summary>
public static class CompanyTrade
{
    public const float MaxManualAmount = 100_000f;

    public static bool TryManualSell(StrategyState state, WorldModel world, int stationId, int convoyId, string resource, float amount, long tick, StrategyTuning tuning, out float revenue, out string error)
    {
        revenue = 0f;
        error = "";
        if (state?.Company == null || world == null)
        {
            error = "no-station";
            return false;
        }
        if (string.IsNullOrEmpty(resource) || !ResourceCatalog.IsKnown(resource))
        {
            error = "unknown-resource";
            return false;
        }
        if (!float.IsFinite(amount))
        {
            error = "bad-amount";
            return false;
        }
        float qty = EconomyRules.Round3(amount);
        if (qty <= 0f)
        {
            error = "bad-amount";
            return false;
        }
        StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning();
        StationRecord? station = CompanyRules.FindStation(state, stationId);
        if (station == null)
        {
            error = "no-station";
            return false;
        }
        if (!CompanyRules.IsAllowedStation(state, station))
        {
            error = "not-allowed";
            return false;
        }
        Dictionary<int, SortedDictionary<string, float>> prices = PriceTable.Build(state, world, t);
        float price = EconomyCycle.PriceAt(prices, station.Id, resource);
        CompanyState company = state.Company;
        float sold = 0f;
        if (convoyId > 0)
        {
            ConvoyRecord? convoy = CompanyRules.FindConvoy(state, convoyId);
            if (convoy == null || !convoy.IsPlayerCompany || convoy.Ships == null || convoy.Ships.Count == 0)
            {
                error = "no-cargo";
                return false;
            }
            float have = convoy.Cargo != null && convoy.Cargo.TryGetValue(resource, out float cur) && float.IsFinite(cur) && cur > 0f ? cur : 0f;
            if (have + 0.0001f < qty)
            {
                error = "no-cargo";
                return false;
            }
            float dock = t.CompanyDockRadiusMeters > 0f && float.IsFinite(t.CompanyDockRadiusMeters) ? t.CompanyDockRadiusMeters : 15000f;
            if (convoy.Position.DistanceTo(station.Position) > dock)
            {
                error = "too-far";
                return false;
            }
            // Add to the station stock first: when the station is full nothing is taken from the hold.
            // BH 8.5 (iceman M-03): only the amount that actually fit is taken from the hold; the rest
            // stays in the convoy cargo (never written off as lost).
            float added = EconomyRules.AddStock(station, resource, qty, EconomyRules.OverflowCap);
            if (added <= 0f)
            {
                error = "no-space";
                return false;
            }
            float left = EconomyRules.Round3(have - added);
            if (left <= 0.0001f) convoy.Cargo!.Remove(resource);
            else convoy.Cargo![resource] = left;
            sold = added;
        }
        else
        {
            // Station stock of a Coalition A station only (never drain neutral/NPC/B stock into the company wallet).
            if (station.FactionId != FactionModel.CoalitionA)
            {
                error = "not-allowed";
                return false;
            }
            float have = station.Inventory != null && station.Inventory.TryGetValue(resource, out float cur) && float.IsFinite(cur) && cur > 0f ? cur : 0f;
            float taken = EconomyRules.Round3(MathF.Min(have, qty));
            if (taken <= 0f)
            {
                error = "no-cargo";
                return false;
            }
            EconomyRules.TakeStock(station, resource, taken);
            sold = taken;
        }
        revenue = EconomyRules.Round2(sold * price);
        if (revenue > 0f)
        {
            company.Money = PlayerMoneyRules.ApplyIncome(company.Money, revenue);
            company.Income = EconomyRules.Round2(company.Income + revenue);
        }
        return true;
    }

    public static bool TryManualBuy(StrategyState state, WorldModel world, int stationId, string resource, float amount, int destStationId, long tick, StrategyTuning tuning, out float cost, out string error)
    {
        cost = 0f;
        error = "";
        if (state?.Company == null || world == null)
        {
            error = "no-station";
            return false;
        }
        if (string.IsNullOrEmpty(resource) || !ResourceCatalog.IsKnown(resource))
        {
            error = "unknown-resource";
            return false;
        }
        if (!float.IsFinite(amount))
        {
            error = "bad-amount";
            return false;
        }
        float qty = EconomyRules.Round3(amount);
        if (qty <= 0f || qty > MaxManualAmount)
        {
            error = "bad-amount";
            return false;
        }
        StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning();
        StationRecord? market = CompanyRules.FindStation(state, stationId);
        StationRecord? dest = CompanyRules.FindStation(state, destStationId);
        if (market == null || dest == null)
        {
            error = "no-station";
            return false;
        }
        if (!CompanyRules.IsAllowedStation(state, market) || !CompanyRules.IsAllowedStation(state, dest))
        {
            error = "not-allowed";
            return false;
        }
        if (market.Id == dest.Id)
        {
            error = "same-station";
            return false;
        }
        float have = market.Inventory != null && market.Inventory.TryGetValue(resource, out float cur) && float.IsFinite(cur) && cur > 0f ? cur : 0f;
        if (have + 0.0001f < qty)
        {
            error = "no-stock";
            return false;
        }
        float destCur = dest.Inventory != null && dest.Inventory.TryGetValue(resource, out float d) && float.IsFinite(d) && d > 0f ? d : 0f;
        float free = EconomyRules.Round3(EconomyRules.OverflowCap - destCur);
        if (free + 0.0001f < qty)
        {
            error = "dest-full";
            return false;
        }
        Dictionary<int, SortedDictionary<string, float>> prices = PriceTable.Build(state, world, t);
        float price = EconomyCycle.PriceAt(prices, market.Id, resource);
        float buyPrice = PriceTable.BuyPrice(price);
        cost = EconomyRules.Round2(qty * buyPrice);
        // BH 8.5 (iceman M-01): finite guard before the int cast (huge finite amount/price -> Infinity).
        if (!float.IsFinite(cost) || cost <= 0f || cost >= PlayerMoneyRules.MaxMoney)
        {
            error = "bad-amount";
            return false;
        }
        int paid = (int)MathF.Ceiling(cost - 1e-4f);
        if (paid < 0) paid = 0;
        CompanyState company = state.Company;
        if (paid > company.Money)
        {
            error = "no-money";
            return false;
        }
        EconomyRules.TakeStock(market, resource, qty);
        EconomyRules.AddStock(dest, resource, qty, EconomyRules.OverflowCap);
        company.Money -= paid;
        company.Expenses = EconomyRules.Round2(company.Expenses + paid);
        return true;
    }
}
