using System;
using System.Collections.Generic;
using System.Globalization;
using GlobalWar.Core.Company;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Convoys;

/// <summary>
/// 8.3 Q74: pirate robberies of convoys (in transit and after battles), cargo loss metrics,
/// destroyed-convoy cargo write-off and one ConvoyRaided event per convoy per tick.
/// </summary>
public static class ConvoyRaidRules
{
    public static bool TryRobInTransit(
        StrategyState state,
        ConvoyRecord convoy,
        long tick,
        StrategyTuning tuning,
        List<ConvoyAlert>? alerts)
    {
        if (state == null || convoy == null) return false;
        if (convoy.Ships.Count == 0 || convoy.FactionId == StrategyFactions.Pirates) return false;
        if (convoy.Cargo == null || convoy.Cargo.Count == 0) return false;
        if (convoy.State != ConvoyState.EnRoute && convoy.State != ConvoyState.Unloading && convoy.State != ConvoyState.Returning) return false;
        StrategyTuning t = tuning ?? new StrategyTuning();
        bool inRegion = ConvoyRoutes.IsPirateRegion(state, convoy.Position, t);
        float chance = inRegion ? t.PirateRaidChanceInPirateRegion : t.PirateRaidChanceElsewhere;
        if (!ConvoyRules.Chance(state.Seed, tick, convoy.Id, 0, ConvoyRules.SaltTransitRaid, chance)) return false;
        return ApplyRaid(state, convoy, t.PirateRaidCargoLossFraction, "transit", tick, t, allowShipLoss: true, alerts) > 0f;
    }

    /// <summary>Removes a fraction of the convoy cargo, records lost metrics, optional ship loss, alert and event.</summary>
    public static float ApplyRaid(
        StrategyState state,
        ConvoyRecord convoy,
        float fraction,
        string cause,
        long tick,
        StrategyTuning tuning,
        bool allowShipLoss,
        List<ConvoyAlert>? alerts)
    {
        if (state == null || convoy == null || convoy.Cargo == null || convoy.Cargo.Count == 0) return 0f;
        StrategyTuning t = tuning ?? new StrategyTuning();
        float f = float.IsFinite(fraction) ? Math.Clamp(fraction, 0f, 1f) : 0f;
        if (f <= 0f) return 0f;
        float lostTotal = 0f;
        var keys = new List<string>(convoy.Cargo.Keys);
        for (int i = 0; i < keys.Count; i++)
        {
            string key = keys[i];
            if (!convoy.Cargo.TryGetValue(key, out float value) || !float.IsFinite(value) || value <= 0f) continue;
            float lost = f >= 1f ? value : EconomyRules.Round3(value * f);
            if (lost <= 0f) continue;
            float left = EconomyRules.Round3(value - lost);
            if (left <= 0f) convoy.Cargo.Remove(key);
            else convoy.Cargo[key] = left;
            EconomyRules.RecordLost(state.Economy, key, lost);
            // 8.4: player company loss totals (base-price valuation, deterministic).
            if (convoy.IsPlayerCompany) CompanyCycle.RecordCompanyLoss(state.Company, key, lost);
            lostTotal = EconomyRules.Round3(lostTotal + lost);
        }
        if (lostTotal <= 0f) return 0f;
        EconomyState? economy = state.Economy;
        if (economy != null)
        {
            economy.ConvoyCargoLost = EconomyRules.Round3(economy.ConvoyCargoLost + lostTotal);
            economy.ConvoysRobbed++;
        }
        if (convoy.IsPlayerCompany && state.Company != null)
        {
            state.Company.ConvoysRobbed++;
        }
        // Q71/Q80 alert: attacker = nearest living pirate fleet (or the convoy position).
        float bestSq = float.MaxValue;
        int pirateFleetId = 0;
        WorldVector2 attackerPos = convoy.Position;
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord fl = state.Fleets[i];
            if (fl == null || fl.FactionId != StrategyFactions.Pirates || fl.Ships.Count == 0 || fl.State == FleetState.Retreat) continue;
            float dSq = fl.Position.DistanceSquaredTo(convoy.Position);
            if (dSq < bestSq - 1e-3f || (MathF.Abs(dSq - bestSq) <= 1e-3f && fl.Id < pirateFleetId))
            {
                bestSq = dSq;
                pirateFleetId = fl.Id;
                attackerPos = fl.Position;
            }
        }
        alerts?.Add(new ConvoyAlert
        {
            ConvoyId = convoy.Id,
            FactionId = convoy.FactionId,
            Position = convoy.Position,
            AttackerPosition = attackerPos,
            PirateFleetId = pirateFleetId
        });
        if (allowShipLoss && convoy.Ships.Count > 0
            && ConvoyRules.Chance(state.Seed, tick, convoy.Id, 0, ConvoyRules.SaltShipLoss, t.ConvoyRaidShipLossChance))
        {
            int chosen = -1;
            for (int i = 0; i < convoy.Ships.Count; i++)
            {
                ShipRecord s = convoy.Ships[i];
                if (s.Role != ShipRole.Escort) continue;
                if (chosen < 0 || s.Id > chosen) chosen = s.Id;
            }
            if (chosen < 0)
            {
                for (int i = 0; i < convoy.Ships.Count; i++)
                {
                    ShipRecord s = convoy.Ships[i];
                    if (s.Role != ShipRole.Transport) continue;
                    if (chosen < 0 || s.Id > chosen) chosen = s.Id;
                }
            }
            if (chosen < 0)
            {
                for (int i = 0; i < convoy.Ships.Count; i++)
                {
                    if (convoy.Ships[i].Id > chosen) chosen = convoy.Ships[i].Id;
                }
            }
            if (chosen >= 0)
            {
                StrategySim.NotifyShipsLost(state, new[] { new ShipLoss(chosen, convoy.Position) }, tick);
            }
        }
        // One event per convoy per tick: if the convoy was destroyed by the ship loss, NotifyShipsLost
        // emitted convoy-lost through the same de-dup helper; skip the raid event then.
        if (convoy.Ships.Count > 0)
        {
            string summary = convoy.IsPlayerCompany
                ? string.Format(CultureInfo.InvariantCulture, "robbed convoy=C{0} cause={1} cargo={2}", convoy.Id, cause, lostTotal)
                : string.Format(CultureInfo.InvariantCulture, "raided convoy=C{0} cause={1} cargo={2}", convoy.Id, cause, lostTotal);
            EmitRaidEventOnce(state, convoy, tick, convoy.Position, summary);
        }
        return lostTotal;
    }

    /// <summary>8.3: writes the remaining cargo of a destroyed convoy off to Lost metrics once (no event/counter).</summary>
    public static void OnConvoyDestroyed(StrategyState state, ConvoyRecord convoy)
    {
        if (state == null || convoy?.Cargo == null || convoy.Cargo.Count == 0) return;
        float total = 0f;
        var keys = new List<string>(convoy.Cargo.Keys);
        for (int i = 0; i < keys.Count; i++)
        {
            string key = keys[i];
            if (!convoy.Cargo.TryGetValue(key, out float value) || !float.IsFinite(value) || value <= 0f) continue;
            EconomyRules.RecordLost(state.Economy, key, value);
            // 8.4: the remaining company cargo is written off into the company loss totals too.
            if (convoy.IsPlayerCompany) CompanyCycle.RecordCompanyLoss(state.Company, key, value);
            total = EconomyRules.Round3(total + value);
        }
        convoy.Cargo.Clear();
        if (total > 0f && state.Economy != null)
        {
            state.Economy.ConvoyCargoLost = EconomyRules.Round3(state.Economy.ConvoyCargoLost + total);
        }
    }

    /// <summary>8.3: battle robbery roll shared by abstract auto-battle and ResolveRealBattle.</summary>
    public static bool RollBattleRobbery(
        StrategyState state,
        ConvoyRecord? convoy,
        int opponentUnitId,
        bool piratesWon,
        long tick,
        StrategyTuning? tuning,
        List<ConvoyAlert>? alerts)
    {
        if (state == null || convoy == null) return false;
        if (convoy.FactionId == StrategyFactions.Pirates) return false;
        if (convoy.Ships == null || convoy.Ships.Count == 0) return false;
        if (convoy.Cargo == null || convoy.Cargo.Count == 0) return false;
        StrategyTuning t = tuning ?? new StrategyTuning();
        float chance = piratesWon ? t.PirateBattleRobberyChanceWin : t.PirateBattleRobberyChanceLose;
        if (!ConvoyRules.Chance(state.Seed, tick, convoy.Id, opponentUnitId, ConvoyRules.SaltBattleRaid, chance)) return false;
        return ApplyRaid(state, convoy, t.PirateRaidCargoLossFraction, "battle", tick, t, allowShipLoss: false, alerts) > 0f;
    }

    /// <summary>8.4: emits ConvoyRobbed for a player company convoy and ConvoyRaided for any other convoy.</summary>
    public static void EmitRaidEventOnce(StrategyState state, ConvoyRecord? convoy, long tick, WorldVector2 pos, string summary)
    {
        if (state == null) return;
        if (convoy == null)
        {
            EmitRaidEventOnce(state, 0, -1, tick, pos, summary, StrategyEventKind.ConvoyRaided);
            return;
        }
        EmitRaidEventOnce(state, convoy.Id, convoy.FactionId, tick, pos, summary,
            convoy.IsPlayerCompany ? StrategyEventKind.ConvoyRobbed : StrategyEventKind.ConvoyRaided);
    }

    /// <summary>8.3: emits at most one ConvoyRaided event per convoy per tick (runtime-only de-dup on StrategyState).</summary>
    public static void EmitRaidEventOnce(StrategyState state, int convoyId, int factionId, long tick, WorldVector2 pos, string summary)
    {
        EmitRaidEventOnce(state, convoyId, factionId, tick, pos, summary, StrategyEventKind.ConvoyRaided);
    }

    public static void EmitRaidEventOnce(StrategyState state, int convoyId, int factionId, long tick, WorldVector2 pos, string summary, StrategyEventKind kind)
    {
        if (state == null) return;
        if (state.RaidEventTick != tick)
        {
            state.RaidEventTick = tick;
            state.RaidEventConvoyIds.Clear();
        }
        if (state.RaidEventConvoyIds.Contains(convoyId)) return;
        state.RaidEventConvoyIds.Add(convoyId);
        StrategySim.AddEventAt(state, tick, kind, factionId, -1, pos, summary);
    }
}
