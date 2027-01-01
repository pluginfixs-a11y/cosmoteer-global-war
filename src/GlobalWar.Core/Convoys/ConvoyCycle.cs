using System;
using System.Collections.Generic;
using GlobalWar.Core.AI;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Convoys;

/// <summary>
/// 8.3: convoy replenishment through the 8.2 shipyard/economy cycle (orders + completion) and the
/// Q71/Q80 patrol reaction to robbery alerts. Deterministic (ordered by Id, no dictionary order walks).
/// </summary>
public static class ConvoyCycle
{
    public const ulong SaltOrderRng = 0xC0A08UL;

    /// <summary>Orders convoy builds at living coalition shipyards while live+orders stay below ConvoyMinPerFaction.</summary>
    public static void TryOrderConvoys(
        StrategyState state,
        StrategyTickContext ctx,
        Dictionary<int, StationRecord> stations,
        long tick,
        StrategyTuning tuning)
    {
        if (state == null || ctx == null || stations == null || tuning == null) return;
        int interval = tuning.ConvoyOrderIntervalTicks > 0 ? tuning.ConvoyOrderIntervalTicks : 1;
        if (tick % interval != 0) return;
        EconomyState? economy = state.Economy;
        if (economy == null) return;
        EconomyRules.EnsureEconomy(economy);
        // iceman-04 major: exhausted id space must not overflow NextConvoyOrderId (mirrors ship orders).
        if (economy.NextConvoyOrderId <= 0 || economy.NextConvoyOrderId == int.MaxValue) return;
        int minPerFaction = Math.Max(0, tuning.ConvoyMinPerFaction);
        int maxOrders = Math.Max(1, tuning.ConvoyMaxOrdersPerFaction);
        int minMining = Math.Max(0, tuning.ConvoyMinMiningPerFaction);
        Dictionary<int, SortedDictionary<string, float>> prices = EconomyCycle.Prices(state, ctx, tick, tuning);
        int orderTicks = Math.Max(1, tuning.ConvoyOrderTicks);
        for (int fi = 0; fi < 2; fi++)
        {
            // reviewer-fixes: the first faction may advance the counter to int.MaxValue; the second must not overflow it.
            if (economy.NextConvoyOrderId >= int.MaxValue) break;
            int faction = fi == 0 ? StrategyFactions.CoalitionA : StrategyFactions.CoalitionB;
            if (WarSystem.IsCapitulated(state, faction)) continue;
            int live = 0;
            int mining = 0;
            for (int i = 0; i < state.Convoys.Count; i++)
            {
                ConvoyRecord c = state.Convoys[i];
                // 8.4: player company convoys are not part of the NPC replenishment count.
                if (c == null || c.FactionId != faction || c.Ships == null || c.Ships.Count == 0 || c.IsPlayerCompany) continue;
                live++;
                if (c.Kind == ConvoyKind.Mining) mining++;
            }
            int orders = 0;
            int miningOrders = 0;
            var stationsWithOrder = new HashSet<int>();
            for (int i = 0; i < economy.ConvoyOrders.Count; i++)
            {
                ConvoyOrderRecord o = economy.ConvoyOrders[i];
                if (o == null || o.FactionId != faction) continue;
                orders++;
                if (o.Kind == ConvoyKind.Mining) miningOrders++;
                stationsWithOrder.Add(o.StationId);
            }
            if (live + orders >= minPerFaction) continue;
            if (orders >= maxOrders) continue;
            var ranked = new List<(StationRecord Station, float Stock)>();
            foreach (KeyValuePair<int, StationRecord> kv in stations)
            {
                StationRecord s = kv.Value;
                if (s == null || s.DestroyedAtTick > 0 || s.Health <= 0f) continue;
                if (s.Kind != StrategicPointKind.Shipyard || s.FactionId != faction) continue;
                if (stationsWithOrder.Contains(s.Id)) continue;
                float stock = 0f;
                if (s.Inventory != null)
                {
                    foreach (KeyValuePair<string, float> inv in s.Inventory)
                    {
                        if (float.IsFinite(inv.Value) && inv.Value > 0f) stock += inv.Value;
                    }
                }
                ranked.Add((s, stock));
            }
            ranked.Sort((a, b) =>
            {
                int cmp = b.Stock.CompareTo(a.Stock);
                return cmp != 0 ? cmp : a.Station.Id.CompareTo(b.Station.Id);
            });
            ConvoyKind kind = mining + miningOrders < minMining && ctx.World?.AsteroidFields != null && ctx.World.AsteroidFields.Count > 0
                ? ConvoyKind.Mining
                : ConvoyKind.Trade;
            for (int ci = 0; ci < ranked.Count; ci++)
            {
                StationRecord station = ranked[ci].Station;
                ConvoyComposition comp = ConvoyRules.Compose(state.Seed, tick, station.Id, tuning);
                SortedDictionary<string, float> cost = ConvoyCost(comp, tuning);
                if (!CoversCost(station, cost)) continue;
                float value = 0f;
                foreach (KeyValuePair<string, float> kv in cost)
                {
                    float taken = EconomyRules.TakeStock(station, kv.Key, kv.Value);
                    if (taken > 0f) EconomyRules.RecordConsumed(economy, kv.Key, taken);
                    // iceman-04 minor: spend reflects the stock actually taken, not the requested amount.
                    value += taken * EconomyCycle.PriceAt(prices, station.Id, kv.Key);
                }
                EconomyCycle.AddShipyardSpend(economy, faction, EconomyRules.Round2(value));
                var order = new ConvoyOrderRecord
                {
                    Id = economy.NextConvoyOrderId++,
                    StationId = station.Id,
                    FactionId = faction,
                    Kind = kind,
                    Transports = comp.Transports,
                    Escorts = comp.Escorts,
                    StartTick = tick,
                    ReadyTick = tick + orderTicks
                };
                InsertOrderSorted(economy.ConvoyOrders, order);
                break;
            }
        }
    }

    private static SortedDictionary<string, float> ConvoyCost(ConvoyComposition comp, StrategyTuning tuning)
    {
        var total = new SortedDictionary<string, float>(StringComparer.Ordinal);
        ShipCost transport = EconomyRules.GetShipCost(ShipClass.Civilian, ShipRole.Transport, tuning);
        ShipCost escort = EconomyRules.GetShipCost(ShipClass.Medium, ShipRole.Escort, tuning);
        foreach (KeyValuePair<string, float> kv in transport.Resources)
        {
            float v = kv.Value * comp.Transports;
            total[kv.Key] = total.TryGetValue(kv.Key, out float cur) ? EconomyRules.Round3(cur + v) : EconomyRules.Round3(v);
        }
        foreach (KeyValuePair<string, float> kv in escort.Resources)
        {
            float v = kv.Value * comp.Escorts;
            total[kv.Key] = total.TryGetValue(kv.Key, out float cur) ? EconomyRules.Round3(cur + v) : EconomyRules.Round3(v);
        }
        return total;
    }

    private static bool CoversCost(StationRecord station, SortedDictionary<string, float> cost)
    {
        if (station.Inventory == null) return false;
        foreach (KeyValuePair<string, float> kv in cost)
        {
            if (kv.Value <= 0f) continue;
            if (!station.Inventory.TryGetValue(kv.Key, out float cur)) return false;
            if (!float.IsFinite(cur) || cur < kv.Value - 1e-4f) return false;
        }
        return true;
    }

    private static void InsertOrderSorted(List<ConvoyOrderRecord> orders, ConvoyOrderRecord order)
    {
        int insertAt = orders.Count;
        while (insertAt > 0 && orders[insertAt - 1] != null && orders[insertAt - 1].Id > order.Id) insertAt--;
        orders.Insert(insertAt, order);
    }

    /// <summary>Completes ready convoy orders at the end of the tick (dead yard cancels; resources not refunded).</summary>
    public static void CompleteConvoyOrders(
        StrategyState state,
        Dictionary<int, StationRecord> stations,
        IReadOnlyList<AsteroidFieldRecord> fields,
        long tick,
        StrategyTuning tuning)
    {
        if (state?.Economy == null) return;
        EconomyState economy = state.Economy;
        if (economy.ConvoyOrders == null || economy.ConvoyOrders.Count == 0) return;
        var ready = new List<ConvoyOrderRecord>();
        for (int i = 0; i < economy.ConvoyOrders.Count; i++)
        {
            ConvoyOrderRecord o = economy.ConvoyOrders[i];
            if (o != null && o.ReadyTick <= tick) ready.Add(o);
        }
        if (ready.Count == 0) return;
        ready.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < ready.Count; i++)
        {
            ConvoyOrderRecord order = ready[i];
            economy.ConvoyOrders.Remove(order);
            if (stations == null || !stations.TryGetValue(order.StationId, out StationRecord? station) || station == null) continue;
            if (station.DestroyedAtTick > 0 || station.Health <= 0f || station.Kind != StrategicPointKind.Shipyard) continue;
            if (station.FactionId != order.FactionId) continue;
            var comp = new ConvoyComposition(Math.Max(1, order.Transports), Math.Max(1, order.Escorts));
            ulong seed = ConvoyRules.Roll(state.Seed, tick, order.StationId, order.Id, SaltOrderRng);
            ConvoyKind kind = order.Kind;
            AsteroidFieldRecord? nearestField = null;
            if (kind == ConvoyKind.Mining)
            {
                if (fields == null || fields.Count == 0)
                {
                    kind = ConvoyKind.Trade;
                }
                else
                {
                    float bestSq = float.MaxValue;
                    for (int f = 0; f < fields.Count; f++)
                    {
                        AsteroidFieldRecord field = fields[f];
                        if (field == null) continue;
                        float dSq = field.Position.DistanceSquaredTo(station.Position);
                        if (nearestField == null || dSq < bestSq - 1e-3f || (MathF.Abs(dSq - bestSq) <= 1e-3f && field.Id < nearestField.Id))
                        {
                            bestSq = dSq;
                            nearestField = field;
                        }
                    }
                    if (nearestField == null) kind = ConvoyKind.Trade;
                }
            }
            ConvoyRecord convoy = ConvoyRules.CreateConvoyRecord(state, station, kind, comp, seed);
            // 8.5 (Q118): coalition convoys may receive a super-engine module from the middle phase on.
            StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning();
            if (station.FactionId == FactionModel.CoalitionA || station.FactionId == FactionModel.CoalitionB)
            {
                MarketPhase phase = StationMarket.PhaseFor(state, t);
                float chance = phase == MarketPhase.Middle ? t.NpcConvoySuperEngineChanceMid
                    : phase == MarketPhase.Late ? t.NpcConvoySuperEngineChanceLate : 0f;
                if (chance > 0f && ConvoyRules.Chance(state.Seed, tick, station.Id, convoy.Id, ConvoyRules.SaltSuperEngine, chance))
                {
                    convoy.HasSuperEngine = true;
                    economy.SuperEngineConvoysBuilt++;
                }
            }
            if (kind == ConvoyKind.Mining && nearestField != null)
            {
                convoy.FieldId = nearestField.Id;
                convoy.ToStationId = station.Id;
                convoy.State = ConvoyState.EnRoute;
            }
            ConvoyRules.InsertConvoySorted(state, convoy);
            economy.ConvoysBuilt++;
            economy.ShipsBuilt += convoy.Ships.Count;
        }
    }

    /// <summary>8.3 Q71/Q80: nearest patrol fleets of the convoy faction respond to robbery alerts.</summary>
    public static void TickAlerts(StrategyState state, List<ConvoyAlert>? alerts, long tick, StrategyTuning tuning)
    {
        if (state == null || alerts == null || alerts.Count == 0) return;
        StrategyTuning t = tuning ?? new StrategyTuning();
        float radius = t.ConvoyDistressRadiusMeters > 0f && float.IsFinite(t.ConvoyDistressRadiusMeters) ? t.ConvoyDistressRadiusMeters : 60000f;
        float radiusSq = radius * radius;
        int maxResponders = Math.Max(0, t.ConvoyRespondersMax);
        if (maxResponders == 0) return;
        int hold = Math.Max(0, t.ConvoyResponseHoldTicks);
        var ordered = new List<ConvoyAlert>(alerts.Count);
        for (int i = 0; i < alerts.Count; i++)
        {
            if (alerts[i] != null) ordered.Add(alerts[i]);
        }
        if (ordered.Count == 0) return;
        ordered.Sort((a, b) =>
        {
            int cmp = a.ConvoyId.CompareTo(b.ConvoyId);
            if (cmp != 0) return cmp;
            cmp = a.Position.X.CompareTo(b.Position.X);
            if (cmp != 0) return cmp;
            cmp = a.Position.Y.CompareTo(b.Position.Y);
            return cmp != 0 ? cmp : a.FactionId.CompareTo(b.FactionId);
        });
        int lastConvoyId = -1;
        for (int ai = 0; ai < ordered.Count; ai++)
        {
            ConvoyAlert alert = ordered[ai];
            if (alert.ConvoyId == lastConvoyId) continue;
            lastConvoyId = alert.ConvoyId;
            var candidates = new List<(FleetRecord Fleet, float DistSq)>();
            for (int i = 0; i < state.Fleets.Count; i++)
            {
                FleetRecord fleet = state.Fleets[i];
                if (fleet == null || fleet.FactionId != alert.FactionId || fleet.Ships.Count == 0) continue;
                if (fleet.State == FleetState.Retreat || fleet.TargetStationId != 0 || fleet.HuntPlayer) continue;
                if (tick < fleet.ConvoyResponseUntilTick) continue;
                bool onPatrol = fleet.State == FleetState.Patrol
                    || (fleet.State == FleetState.EnRoute && fleet.TargetPosition.HasValue
                        && fleet.TargetPosition.Value.DistanceTo(fleet.PatrolCenter) <= StrategyConstants.PatrolRadiusMeters);
                if (!onPatrol) continue;
                if (FleetCommandRules.IsUnitInPendingPair(state, StrategyUnitKey.Text(StrategyRecordKind.Fleet, fleet.Id))) continue;
                float dSq = fleet.Position.DistanceSquaredTo(alert.Position);
                if (dSq > radiusSq) continue;
                candidates.Add((fleet, dSq));
            }
            candidates.Sort((a, b) =>
            {
                int cmp = a.DistSq.CompareTo(b.DistSq);
                return cmp != 0 ? cmp : a.Fleet.Id.CompareTo(b.Fleet.Id);
            });
            int assigned = 0;
            for (int ci = 0; ci < candidates.Count && assigned < maxResponders; ci++)
            {
                FleetRecord fleet = candidates[ci].Fleet;
                fleet.State = FleetState.EnRoute;
                fleet.TargetPosition = alert.AttackerPosition;
                fleet.TargetStationId = 0;
                fleet.HuntPlayer = false;
                fleet.LastOrderTick = tick;
                fleet.ConvoyResponseUntilTick = tick + hold;
                if (state.Economy != null) state.Economy.ConvoyResponses++;
                assigned++;
            }
        }
    }
}
