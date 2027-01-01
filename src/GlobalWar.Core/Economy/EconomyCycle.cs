using System;
using System.Collections.Generic;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Economy;

/// <summary>
/// 8.2 strategic economy cycle: station factories, Q75 price snapshot, trade valuation, shipyard
/// orders/completion, salvage of lost ships. All passes are deterministic (ordered by Id).
/// </summary>
public static class EconomyCycle
{
    public static Dictionary<int, SortedDictionary<string, float>> Prices(StrategyState state, StrategyTickContext ctx, long tick, StrategyTuning tuning)
    {
        int period = tuning != null && tuning.PricePeriodTicks > 0 ? tuning.PricePeriodTicks : 600;
        if (ctx.PriceCache == null || !ReferenceEquals(ctx.PriceCacheState, state) || tick < ctx.PriceCacheTick || tick - ctx.PriceCacheTick >= period)
        {
            ctx.PriceCache = PriceTable.Build(state, ctx.World, tuning ?? new StrategyTuning());
            ctx.PriceCacheTick = tick;
            ctx.PriceCacheState = state;
        }
        return ctx.PriceCache;
    }

    public static float PriceAt(Dictionary<int, SortedDictionary<string, float>>? prices, int stationId, string resource)
    {
        if (prices != null && prices.TryGetValue(stationId, out SortedDictionary<string, float>? table) && table != null
            && table.TryGetValue(resource, out float price) && float.IsFinite(price) && price > 0f)
        {
            return price;
        }
        return ResourceCatalog.BasePrice(resource);
    }

    /// <summary>One living station per tick: base production (produced metrics) + factories every FactoryPeriodTicks.</summary>
    public static void ApplyStationTick(StrategyState state, StationRecord station, long tick, StrategyTuning tuning)
    {
        if (state == null || station == null) return;
        SortedDictionary<string, float> added = EconomyRules.ApplyStationProduction(station, tick);
        foreach (KeyValuePair<string, float> kv in added) EconomyRules.RecordProduced(state.Economy, kv.Key, kv.Value);
        int period = tuning != null && tuning.FactoryPeriodTicks > 0 ? tuning.FactoryPeriodTicks : 1;
        if (tick % period != 0) return;
        for (int i = 0; i < EconomyRules.Recipes.Count; i++)
        {
            // ApplyRecipe records consumed inputs and produced outputs itself.
            EconomyRules.ApplyRecipe(state, station, EconomyRules.Recipes[i], period, tuning);
        }
    }

    public static void AddTradeCost(EconomyState economy, int factionId, float cost)
    {
        if (economy == null || !float.IsFinite(cost) || cost <= 0f) return;
        economy.TradeCost ??= new SortedDictionary<int, float>();
        economy.TradeCost.TryGetValue(factionId, out float cur);
        economy.TradeCost[factionId] = EconomyRules.Round2((float.IsFinite(cur) ? cur : 0f) + cost);
    }

    public static void AddTradeRevenue(EconomyState economy, int factionId, float revenue)
    {
        if (economy == null || !float.IsFinite(revenue) || revenue <= 0f) return;
        economy.TradeRevenue ??= new SortedDictionary<int, float>();
        economy.TradeRevenue.TryGetValue(factionId, out float cur);
        economy.TradeRevenue[factionId] = EconomyRules.Round2((float.IsFinite(cur) ? cur : 0f) + revenue);
    }

    public static void AddShipyardSpend(EconomyState economy, int factionId, float spend)
    {
        if (economy == null || !float.IsFinite(spend) || spend <= 0f) return;
        economy.ShipyardSpend ??= new SortedDictionary<int, float>();
        economy.ShipyardSpend.TryGetValue(factionId, out float cur);
        economy.ShipyardSpend[factionId] = EconomyRules.Round2((float.IsFinite(cur) ? cur : 0f) + spend);
    }

    /// <summary>
    /// 8.2 shipyard: every ShipyardOrderIntervalTicks, each living Shipyard station of a coalition
    /// (0/1) without an active order places a Small Combat order while active + built orders of the
    /// faction stay below ShipyardMaxNewShipsPerFaction. The cap counts pending orders too.
    /// </summary>
    public static void TryOrderShips(StrategyState state, List<StationRecord> orderedStations, Dictionary<int, SortedDictionary<string, float>> prices, long tick, StrategyTuning tuning)
    {
        if (state == null || orderedStations == null || tuning == null) return;
        int interval = tuning.ShipyardOrderIntervalTicks;
        if (interval < 1) interval = 1;
        if (tick % interval != 0) return;
        EconomyState? economy = state.Economy;
        if (economy == null) return;
        EconomyRules.EnsureEconomy(economy);
        int cap = tuning.ShipyardMaxNewShipsPerFaction;
        if (cap <= 0) return;
        // Active orders per faction and per station, one pass over the (small) order list.
        var activeByFaction = new Dictionary<int, int>();
        var stationHasOrder = new HashSet<int>();
        if (economy.ShipOrders != null)
        {
            for (int i = 0; i < economy.ShipOrders.Count; i++)
            {
                ShipOrderRecord o = economy.ShipOrders[i];
                if (o == null) continue;
                activeByFaction.TryGetValue(o.FactionId, out int active);
                activeByFaction[o.FactionId] = active + 1;
                stationHasOrder.Add(o.StationId);
            }
        }
        for (int i = 0; i < orderedStations.Count; i++)
        {
            StationRecord station = orderedStations[i];
            if (station == null || station.DestroyedAtTick > 0 || station.Kind != StrategicPointKind.Shipyard) continue;
            int faction = station.FactionId;
            if (faction != StrategyFactions.CoalitionA && faction != StrategyFactions.CoalitionB) continue;
            if (stationHasOrder.Contains(station.Id)) continue;
            activeByFaction.TryGetValue(faction, out int activeCount);
            economy.ShipyardBuiltByFaction.TryGetValue(faction, out int builtCount);
            if (activeCount + builtCount >= cap) continue;
            ulong seed = state.Seed ^ (ulong)tick ^ (ulong)(uint)station.Id;
            string blueprint = BlueprintCatalog.Pick(StrategyFactions.BlueprintFactionFor(faction), ShipClass.Small, seed);
            if (!EconomyRules.TryPlaceOrder(state, station, blueprint, ShipRole.Combat, ShipClass.Small, tick, tuning, out _)) continue;
            stationHasOrder.Add(station.Id);
            activeByFaction[faction] = activeCount + 1;
            ShipCost cost = EconomyRules.GetShipCost(ShipClass.Small, ShipRole.Combat, tuning);
            float value = 0f;
            foreach (KeyValuePair<string, float> kv in cost.Resources)
            {
                // Resource consumption is recorded by TryPlaceOrder itself; here only the money value.
                value += kv.Value * PriceAt(prices, station.Id, kv.Key);
            }
            AddShipyardSpend(economy, faction, EconomyRules.Round2(value));
        }
    }

    /// <summary>8.2: completed orders become new Small patrol fleets at their (still living) yard station.</summary>
    public static void CompleteOrders(StrategyState state, Dictionary<int, StationRecord> stations, long tick, StrategyTuning tuning)
    {
        if (state?.Economy == null) return;
        List<ShipOrderRecord> done = EconomyRules.AdvanceShipOrders(state, tick);
        if (done.Count == 0) return;
        EconomyState economy = state.Economy;
        EconomyRules.EnsureEconomy(economy);
        for (int i = 0; i < done.Count; i++)
        {
            ShipOrderRecord order = done[i];
            if (order == null || stations == null || !stations.TryGetValue(order.StationId, out StationRecord? station)) continue;
            if (station == null || station.DestroyedAtTick > 0) continue; // dead yard: order is cancelled, resources not refunded
            var fleet = new FleetRecord
            {
                Id = state.NextFleetId++,
                FactionId = order.FactionId,
                Kind = FleetKind.Small,
                Position = station.Position,
                PatrolCenter = station.Position,
                HomeStationId = station.Id,
                State = FleetState.Patrol
            };
            fleet.Ships.Add(new ShipRecord
            {
                Id = state.NextShipId++,
                BlueprintId = order.BlueprintId,
                Role = order.Role,
                FactionId = order.FactionId,
                Class = order.Class,
                Position = station.Position,
                HealthFraction = 1f,
                Supplies = 100f,
                Ammo = 100f,
                Fuel = 100f,
                Energy = 100f
            });
            int insertAt = state.Fleets.Count;
            while (insertAt > 0 && state.Fleets[insertAt - 1] != null && state.Fleets[insertAt - 1].Id > fleet.Id) insertAt--;
            state.Fleets.Insert(insertAt, fleet);
            economy.ShipsBuilt++;
            economy.ShipyardBuiltByFaction.TryGetValue(order.FactionId, out int built);
            economy.ShipyardBuiltByFaction[order.FactionId] = built + 1;
        }
    }

    /// <summary>8.2: auto-battle losses -> salvage to the nearest living station (recycled) + remainder lost. No events.</summary>
    public static void RecordBattleLosses(StrategyState state, List<ShipRecord>? lostShips, StrategyTuning tuning)
    {
        if (state == null || lostShips == null || lostShips.Count == 0 || state.Economy == null) return;
        RecordShipLosses(state, lostShips, tuning);
    }

    /// <summary>8.2: recycling/loss accounting for lost ships (nearest living station; ties -> smaller Id).</summary>
    public static void RecordShipLosses(StrategyState state, IReadOnlyList<ShipRecord> lostShips, StrategyTuning tuning)
    {
        if (state == null || lostShips == null || lostShips.Count == 0 || state.Economy == null) return;
        EconomyState economy = state.Economy;
        EconomyRules.EnsureEconomy(economy);
        tuning ??= new StrategyTuning();
        // Deterministic salvage order regardless of the caller's list order (ties at cap overflow).
        var ordered = new List<ShipRecord>();
        for (int i = 0; i < lostShips.Count; i++) if (lostShips[i] != null) ordered.Add(lostShips[i]);
        ordered.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < ordered.Count; i++)
        {
            ShipRecord ship = ordered[i];
            if (!Enum.IsDefined(typeof(ShipRole), ship.Role) || !Enum.IsDefined(typeof(ShipClass), ship.Class)) continue;
            ShipCost cost = EconomyRules.GetShipCost(ship.Class, ship.Role, tuning);
            // 8.7: salvage is no longer credited immediately; 40% goes into a wreck at the loss position
            // (salvaged later by the nearest living station, or lost on expiry). The rest is lost now.
            SortedDictionary<string, float> recovered = GlobalWar.Core.Stations.WreckRules.NormalizeCargo(EconomyRules.SalvageShares(ship, tuning));
            foreach (KeyValuePair<string, float> kv in cost.Resources)
            {
                recovered.TryGetValue(kv.Key, out float got);
                float lost = EconomyRules.Round3(kv.Value - got);
                if (lost > 0f) EconomyRules.RecordLost(economy, kv.Key, lost);
            }
            if (recovered.Count > 0)
            {
                // AddWreck counts WrecksCreated only when it actually creates a record.
                GlobalWar.Core.Stations.WreckRules.AddWreck(state, GlobalWar.Core.Stations.WreckKind.Ship, ship.Id, ship.FactionId, ship.Position, recovered, state.Tick, tuning);
            }
        }
    }

    public static StationRecord? NearestLivingStation(StrategyState state, WorldVector2 position)
    {
        if (state?.Stations == null) return null;
        StationRecord? best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord station = state.Stations[i];
            if (station == null || station.DestroyedAtTick > 0 || !float.IsFinite(station.Health) || station.Health <= 0f) continue;
            float dist = station.Position.DistanceSquaredTo(position);
            if (!float.IsFinite(dist)) continue;
            if (best == null || dist < bestDist || (dist == bestDist && station.Id < best.Id))
            {
                best = station;
                bestDist = dist;
            }
        }
        return best;
    }

    public static float CargoValue(SortedDictionary<string, float>? cargo, Dictionary<int, SortedDictionary<string, float>>? prices, int stationId)
    {
        return PlayerMoneyRules.TradeValue(cargo, prices, stationId);
    }
}
