using System;
using System.Collections.Generic;

namespace GlobalWar.Core.Economy;

/// <summary>
/// Player profile money rules. The game owns PlayerState.Money (int) in Main mode and
/// GlobalWarProfile.Money is its mirror. Only the player's own company bridge (CompanyMoneyRules)
/// and vanilla trade move the wallet: the NPC economy counters (TradeRevenue/TradeCost/
/// ShipyardSpend of Coalition A) never reach PlayerState.Money (036 money-leak fix).
/// Observer/DevShow never call these (money stays 0).
/// </summary>
public static class PlayerMoneyRules
{
    public const int MaxMoney = int.MaxValue;

    /// <summary>
    /// Main-mode wallet sync without any income source: clamps a negative vanilla balance to zero
    /// and mirrors the wallet into the saved profile. Economy flow counters are intentionally not
    /// an input here - in 8.2-8.8 their deltas drained the player's money on NPC trade/shipyard
    /// spending (100000 -> 7617 bug, report M1/M4, 01.01.2027).
    /// </summary>
    public static int MirrorMainWallet(int playerMoney, out int profileMoney)
    {
        int clamped = playerMoney < 0 ? 0 : Math.Min(playerMoney, MaxMoney);
        profileMoney = clamped;
        return clamped;
    }

    public static int ApplyIncome(int money, float value)
    {
        if (money < 0) money = 0;
        if (!float.IsFinite(value) || value <= 0f) return money;
        // Clamp before casting to long: (long) on huge floats (incl. float.MaxValue) is undefined.
        if (value >= (float)MaxMoney) return MaxMoney;
        long delta = (long)Math.Round(value, MidpointRounding.AwayFromZero);
        long next = (long)money + delta;
        if (next > MaxMoney) return MaxMoney;
        if (next < 0) return 0;
        return (int)next;
    }

    public static int ApplyExpense(int money, float value)
    {
        if (money < 0) money = 0;
        if (!float.IsFinite(value) || value <= 0f) return money;
        if (value >= (float)MaxMoney) return 0;
        long delta = (long)Math.Round(value, MidpointRounding.AwayFromZero);
        long next = (long)money - delta;
        if (next < 0) return 0;
        if (next > MaxMoney) return MaxMoney;
        return (int)next;
    }

    /// <summary>Value of a cargo at the given station prices (unknown keys/zero prices ignored).</summary>
    public static float TradeValue(SortedDictionary<string, float>? cargo, Dictionary<int, SortedDictionary<string, float>>? prices, int stationId)
    {
        if (cargo == null || cargo.Count == 0 || prices == null) return 0f;
        if (!prices.TryGetValue(stationId, out SortedDictionary<string, float>? stationPrices) || stationPrices == null) return 0f;
        double total = 0.0;
        foreach (KeyValuePair<string, float> kv in cargo)
        {
            if (!float.IsFinite(kv.Value) || kv.Value <= 0f) continue;
            if (!stationPrices.TryGetValue(kv.Key, out float price) || !float.IsFinite(price) || price <= 0f) continue;
            total += (double)kv.Value * price;
        }
        if (total > float.MaxValue || double.IsNaN(total)) return float.MaxValue;
        return EconomyRules.Round2((float)total);
    }
}
