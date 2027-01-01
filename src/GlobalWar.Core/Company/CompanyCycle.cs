using System;
using System.Collections.Generic;
using System.Globalization;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Company;

/// <summary>
/// 8.4: company convoy cycle inside the strategy tick - cargo purchase at loading (BuyPrice + trip
/// operating expense), sale at the destination (Q75 sell price), loss accounting (base price).
/// </summary>
public static class CompanyCycle
{
    /// <summary>Records a lost cargo quantity valued at ResourceCatalog.BasePrice (deterministic).</summary>
    public static void RecordCompanyLoss(CompanyState? company, string key, float lost)
    {
        if (company == null || string.IsNullOrEmpty(key) || !float.IsFinite(lost) || lost <= 0f) return;
        company.CargoLostUnits = EconomyRules.Round3(company.CargoLostUnits + lost);
        float value = EconomyRules.Round2(lost * ResourceCatalog.BasePrice(key));
        company.CargoLostValue = EconomyRules.Round2(company.CargoLostValue + value);
    }

    /// <summary>Records lost company ships: ShipsLost + ShipLostValue (GetShipCost resources at BasePrice).</summary>
    public static void RecordCompanyShipLosses(StrategyState state, IReadOnlyList<ShipRecord>? lostShips)
    {
        CompanyState? company = state?.Company;
        if (company == null || lostShips == null || lostShips.Count == 0) return;
        StrategyTuning tuning = state!.Tuning ?? new StrategyTuning();
        for (int i = 0; i < lostShips.Count; i++)
        {
            ShipRecord? ship = lostShips[i];
            if (ship == null) continue;
            if (!Enum.IsDefined(typeof(ShipRole), ship.Role) || !Enum.IsDefined(typeof(ShipClass), ship.Class)) continue;
            ShipCost cost = EconomyRules.GetShipCost(ship.Class, ship.Role, tuning);
            float value = 0f;
            foreach (KeyValuePair<string, float> kv in cost.Resources)
            {
                value += EconomyRules.Round2(kv.Value * ResourceCatalog.BasePrice(kv.Key));
            }
            company.ShipsLost++;
            company.ShipLostValue = EconomyRules.Round2(company.ShipLostValue + EconomyRules.Round2(value));
        }
    }

    private static int TransportCount(ConvoyRecord convoy)
    {
        int transports = 0;
        for (int i = 0; i < convoy.Ships.Count; i++)
        {
            if (convoy.Ships[i] != null && convoy.Ships[i].Role == ShipRole.Transport) transports++;
        }
        // iceman-04 minor: no transports means no hold capacity (fail-closed), not a phantom 1.
        return transports;
    }

    /// <summary>
    /// 8.4: loading step for a company convoy (called at LoadTicks instead of NPC LoadCargo).
    /// Returns true when the convoy may depart (cargo on board; fuel/supplies are charged by the caller
    /// only then). In non-Main/Observer the company cannot buy (CompanyActive=false) and stays Loading.
    /// </summary>
    public static bool LoadCompanyCargo(StrategyState state, StrategyTickContext ctx, ConvoyRecord convoy, StationRecord from, long tick, StrategyTuning tuning, Dictionary<int, SortedDictionary<string, float>> prices)
    {
        if (state?.Company == null || state.Economy == null || convoy == null || from == null || tuning == null) return false;
        // Cargo already bought (assembled with explicit cargo or returning after a Q81 abort): depart as is;
        // in non-Main too - no new purchase happens here anyway (BH-04).
        if (convoy.Cargo != null && convoy.Cargo.Count > 0) return true;
        if (ctx == null || !ctx.CompanyActive) return false;
        CompanyState company = state.Company;
        convoy.Cargo ??= new SortedDictionary<string, float>(StringComparer.Ordinal);
        int transports = TransportCount(convoy);
        float capacity = StrategyConstants.ConvoyHoldPerTransport * transports;
        float perGoodCap = MathF.Max(StrategyConstants.ConvoyHoldPerTransport, capacity * 0.5f);
        // Operating expense (crew/fuel) is charged once per trip when cargo is bought in Loading.
        // R1: it is reserved BEFORE buying: with not enough money for crew/fuel the convoy stays Loading,
        // nothing is bought and nothing is charged (no partial payment, no fallback).
        float operating = EconomyRules.Round2(MathF.Max(0f, tuning.CompanyTripExpensePerShip) * convoy.Ships.Count);
        int spend = operating > 0f ? (int)MathF.Ceiling(operating - 1e-4f) : 0;
        if (spend < 0) spend = 0;
        if (spend > company.Money) return false;
        string[] goods = StrategyInitializer.TradeGoods;
        string goodA = goods[(int)((uint)convoy.Id % (uint)goods.Length)];
        string goodB = goods[(int)(((uint)convoy.Id + 3u) % (uint)goods.Length)];
        BuyGood(state, company, convoy, from, goodA, capacity, perGoodCap, prices, spend);
        if (goodB != goodA) BuyGood(state, company, convoy, from, goodB, capacity, perGoodCap, prices, spend);
        if (convoy.Cargo.Count == 0)
        {
            return false; // no money / no stock: stay Loading, nothing consumed
        }
        if (spend > 0)
        {
            company.Money -= spend;
            company.Expenses = EconomyRules.Round2(company.Expenses + spend);
        }
        return true;
    }

    private static void BuyGood(StrategyState state, CompanyState company, ConvoyRecord convoy, StationRecord from, string good, float capacity, float perGoodCap, Dictionary<int, SortedDictionary<string, float>> prices, int reserve)
    {
        float used = 0f;
        foreach (KeyValuePair<string, float> kv in convoy.Cargo)
        {
            if (float.IsFinite(kv.Value) && kv.Value > 0f) used += kv.Value;
        }
        float remaining = capacity - used;
        if (remaining <= 0f) return;
        float available = from.Inventory != null && from.Inventory.TryGetValue(good, out float v) && float.IsFinite(v) && v > 0f ? v : 0f;
        float want = EconomyRules.Round3(MathF.Min(MathF.Min(available, remaining), perGoodCap));
        if (want <= 0f) return;
        float buy = PriceTable.BuyPrice(EconomyCycle.PriceAt(prices, from.Id, good));
        if (!float.IsFinite(buy) || buy <= 0f) return;
        int limit = Math.Max(0, company.Money - reserve);
        int affordable = (int)MathF.Floor(limit / buy);
        if (affordable <= 0) return;
        float qty = EconomyRules.Round3(MathF.Min(want, affordable));
        if (qty <= 0f) return;
        // BH 8.5 (iceman M-02) + reviewer 8.5: compute the exact payment BEFORE mutating stock/cargo
        // (finite guard and atomic check against the pay limit; shrink qty by one buy-step when
        // rounding overshoots). A station stock with >3 decimals may round up in Round3: never
        // request or charge more than the station actually holds.
        float willTake = MathF.Min(available, EconomyRules.Round3(qty));
        if (willTake <= 0f) return;
        float cost = EconomyRules.Round2(willTake * buy);
        if (!float.IsFinite(cost) || cost < 0f || cost >= PlayerMoneyRules.MaxMoney) return;
        int paid = (int)MathF.Ceiling(cost - 1e-4f);
        if (paid < 0) paid = 0;
        int payLimit = Math.Max(0, company.Money - reserve);
        if (paid > payLimit)
        {
            qty = EconomyRules.Round3(MathF.Min(qty, MathF.Floor(payLimit / buy)));
            if (qty <= 0f) return;
            willTake = MathF.Min(available, EconomyRules.Round3(qty));
            if (willTake <= 0f) return;
            cost = EconomyRules.Round2(willTake * buy);
            if (!float.IsFinite(cost) || cost < 0f || cost >= PlayerMoneyRules.MaxMoney) return;
            paid = (int)MathF.Ceiling(cost - 1e-4f);
            if (paid < 0) paid = 0;
            if (paid > payLimit) return;
        }
        float taken = EconomyRules.TakeStock(from, good, willTake);
        if (taken <= 0f) return;
        if (taken != willTake)
        {
            // Defensive: charge only what was actually taken (taken <= willTake, so paid stays <= payLimit).
            cost = EconomyRules.Round2(taken * buy);
            paid = (int)MathF.Ceiling(cost - 1e-4f);
            if (paid < 0) paid = 0;
        }
        convoy.Cargo[good] = EconomyRules.Round3((convoy.Cargo.TryGetValue(good, out float cur) && float.IsFinite(cur) ? cur : 0f) + taken);
        EconomyRules.RecordTransported(state.Economy, good, taken);
        company.Money -= paid;
        company.Expenses = EconomyRules.Round2(company.Expenses + paid);
    }

    /// <summary>
    /// 8.4: unloading step for a company convoy (called at UnloadTicks instead of NPC UnloadCargo):
    /// sells the accepted cargo at the Q75 price, writes overflow off, clears the hold and emits
    /// ConvoyArrived. In non-Main (CompanyActive=false) money/Income/ConvoysArrived are untouched.
    /// </summary>
    public static void UnloadCompanyCargo(StrategyState state, StrategyTickContext ctx, ConvoyRecord convoy, StationRecord to, long tick, StrategyTuning tuning, Dictionary<int, SortedDictionary<string, float>> prices)
    {
        if (state == null || convoy == null || to == null) return;
        CompanyState? company = state.Company;
        bool active = ctx != null && ctx.CompanyActive && company != null;
        float incomeTotal = 0f;
        var keys = new List<string>(convoy.Cargo.Keys);
        for (int i = 0; i < keys.Count; i++)
        {
            string key = keys[i];
            if (!convoy.Cargo.TryGetValue(key, out float value) || !float.IsFinite(value) || value <= 0f) continue;
            float added = EconomyRules.AddStock(to, key, value, EconomyRules.OverflowCap);
            float price = EconomyCycle.PriceAt(prices, to.Id, key);
            float income = added > 0f ? EconomyRules.Round2(added * price) : 0f;
            if (active && income > 0f)
            {
                company!.Money = PlayerMoneyRules.ApplyIncome(company.Money, income);
                company.Income = EconomyRules.Round2(company.Income + income);
                incomeTotal = EconomyRules.Round2(incomeTotal + income);
            }
            float lost = EconomyRules.Round3(value - added);
            if (lost > 0f)
            {
                EconomyRules.RecordLost(state.Economy, key, lost);
                RecordCompanyLoss(company, key, lost);
            }
        }
        convoy.Cargo.Clear();
        if (active)
        {
            company!.ConvoysArrived++;
            string summary = string.Format(CultureInfo.InvariantCulture,
                "arrived convoy=C{0} station={1} income={2}", convoy.Id, to.Id, incomeTotal);
            StrategySim.AddEventAt(state, tick, StrategyEventKind.ConvoyArrived, FactionModel.CoalitionA, -1, to.Position, summary);
        }
    }
}
