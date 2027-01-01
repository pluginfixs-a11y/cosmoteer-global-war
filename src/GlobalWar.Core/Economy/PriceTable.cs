using System;
using System.Collections.Generic;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Economy;

/// <summary>
/// 8.1 (Q75 simple prices): base price from ResourceCatalog plus deterministic event modifiers -
/// nearby recent battle (+war), nearby pirates (+piracy), station stock deficit (+deficit) or
/// surplus (-surplus). No randomness; the same state/world/tuning always yields the same table.
/// </summary>
public static class PriceTable
{
    public const float MinMultiplier = 0.5f;
    public const float MaxMultiplier = 1.6f;

    public static Dictionary<int, SortedDictionary<string, float>> Build(StrategyState state, WorldModel world, StrategyTuning tuning)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        tuning ??= new StrategyTuning();
        var table = new Dictionary<int, SortedDictionary<string, float>>();
        if (state.Stations == null) return table;
        long tick = state.Tick;
        int window = Math.Max(0, tuning.PriceEventWindowTicks);
        float warRadius = float.IsFinite(tuning.PriceWarRadiusMeters) ? MathF.Max(0f, tuning.PriceWarRadiusMeters) : 60000f;
        float pirateRadius = float.IsFinite(tuning.PricePirateRadiusMeters) ? MathF.Max(0f, tuning.PricePirateRadiusMeters) : 40000f;
        float target = float.IsFinite(tuning.PriceTargetStock) && tuning.PriceTargetStock > 0f ? tuning.PriceTargetStock : 500f;
        float warMod = float.IsFinite(tuning.PriceWarModifier) ? tuning.PriceWarModifier : 0f;
        float pirateMod = float.IsFinite(tuning.PricePirateModifier) ? tuning.PricePirateModifier : 0f;
        float deficitMod = float.IsFinite(tuning.PriceDeficitModifier) ? tuning.PriceDeficitModifier : 0f;
        float surplusMod = float.IsFinite(tuning.PriceSurplusModifier) ? tuning.PriceSurplusModifier : 0f;

        // iceman-02 major: one pass over events and pirate fleets/convoys builds the position lists,
        // then each station checks distances against those lists (was O(stations*(events+fleets+convoys))).
        // Semantics of the modifiers are unchanged: war events are filtered by kind/tick/window here,
        // pirate positions by faction here, radii are applied per station.
        var battlePositions = new List<WorldVector2>();
        if (state.Events != null)
        {
            for (int i = 0; i < state.Events.Count; i++)
            {
                StrategyEvent ev = state.Events[i];
                if (ev == null) continue;
                if (ev.Kind != StrategyEventKind.BattleResolved && ev.Kind != StrategyEventKind.BattlePendingReal && ev.Kind != StrategyEventKind.RealBattleResolved) continue;
                if (ev.Tick > tick) continue;
                if (tick - ev.Tick > window) continue;
                battlePositions.Add(ev.Position);
            }
        }
        var piratePositions = new List<WorldVector2>();
        if (state.Fleets != null)
        {
            for (int i = 0; i < state.Fleets.Count; i++)
            {
                FleetRecord fleet = state.Fleets[i];
                if (fleet != null && fleet.FactionId == StrategyFactions.Pirates) piratePositions.Add(fleet.Position);
            }
        }
        if (state.Convoys != null)
        {
            for (int i = 0; i < state.Convoys.Count; i++)
            {
                ConvoyRecord convoy = state.Convoys[i];
                if (convoy != null && convoy.FactionId == StrategyFactions.Pirates) piratePositions.Add(convoy.Position);
            }
        }

        for (int s = 0; s < state.Stations.Count; s++)
        {
            StationRecord station = state.Stations[s];
            if (station == null) continue;
            bool war = false;
            for (int i = 0; i < battlePositions.Count; i++)
            {
                if (battlePositions[i].DistanceTo(station.Position) <= warRadius) { war = true; break; }
            }
            bool pirate = false;
            for (int i = 0; i < piratePositions.Count; i++)
            {
                if (piratePositions[i].DistanceTo(station.Position) <= pirateRadius) { pirate = true; break; }
            }
            var prices = new SortedDictionary<string, float>(StringComparer.Ordinal);
            for (int r = 0; r < ResourceCatalog.All.Count; r++)
            {
                ResourceDef def = ResourceCatalog.All[r];
                float stock = 0f;
                if (station.Inventory != null && station.Inventory.TryGetValue(def.Id, out float v) && float.IsFinite(v) && v > 0f) stock = v;
                float mod = 0f;
                if (war) mod += warMod;
                if (pirate) mod += pirateMod;
                if (stock < target * 0.5f) mod += deficitMod;
                else if (stock > target * 1.5f) mod -= surplusMod;
                float mult = Math.Clamp(1f + mod, MinMultiplier, MaxMultiplier);
                prices[def.Id] = MathF.Round(def.BasePrice * mult, 2, MidpointRounding.AwayFromZero);
            }
            table[station.Id] = prices;
        }
        return table;
    }

    public static bool TryGetPrice(Dictionary<int, SortedDictionary<string, float>> table, int stationId, string resource, out float price)
    {
        if (table != null && table.TryGetValue(stationId, out SortedDictionary<string, float>? prices) && prices != null && resource != null && prices.TryGetValue(resource, out price))
        {
            return true;
        }
        price = 0f;
        return false;
    }

    /// <summary>Buy price for 8.4: sell price plus a fixed 5% spread.</summary>
    public static float BuyPrice(float sellPrice)
    {
        if (!float.IsFinite(sellPrice) || sellPrice <= 0f) return 0f;
        float result = MathF.Round(sellPrice * (1f + EconomyRules.PriceSpread), 2, MidpointRounding.AwayFromZero);
        // BH 8.5 (iceman M-04): a huge finite sell price must not return Infinity.
        if (!float.IsFinite(result) || result <= 0f) return 0f;
        return result;
    }

}
