using System;
using System.Collections.Generic;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;

namespace GlobalWar.Core.AI;

/// <summary>
/// Stage 6b strategic AI: coalition fleets defend threatened stations, attack enemy stations,
/// react to player power above the O-10 threshold; pirates raid coalition stations from their fields.
/// Economy/construction is a stub (stage 8); station rebuilding lives in StrategySim/Territory.
/// Fully deterministic: ids and distances only, decisions every 300 ticks (pirates 900).
/// </summary>
public static class StrategicAI
{
    public const int AiDecisionIntervalTicks = 300;
    public const int PirateDecisionIntervalTicks = 900;
    public const float ThreatRadiusMeters = 40_000f;
    public const float ThreatRadiusSq = ThreatRadiusMeters * ThreatRadiusMeters;

    public static void Tick(StrategyState state, StrategyTickContext ctx, Dictionary<int, StationRecord> stations, float maxR, long tick)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (ctx == null || ctx.World == null) throw new ArgumentNullException(nameof(ctx));
        if (stations == null) throw new ArgumentNullException(nameof(stations));
        if ((tick - 1) % AiDecisionIntervalTicks == 0)
        {
            DecideCoalition(state, ctx, stations, maxR, tick, FactionModel.CoalitionA);
            DecideCoalition(state, ctx, stations, maxR, tick, FactionModel.CoalitionB);
        }
        if ((tick - 1) % PirateDecisionIntervalTicks == 0)
        {
            DecidePirates(state, ctx, stations, maxR, tick);
        }
    }

    private static void DecideCoalition(StrategyState state, StrategyTickContext ctx, Dictionary<int, StationRecord> stations, float maxR, long tick, int factionId)
    {
        if (WarSystem.IsCapitulated(state, factionId))
        {
            return;
        }
        // beam-03 quickwin: a state without a factions container is corrupt/partial - no decisions
        // instead of allocating a throwaway FactionState (fail-closed, keeps state unmutated).
        if (state.Factions == null)
        {
            return;
        }
        // 018 (F05): hostility to the player is evaluated every decision tick, not only when a new hunt
        // is dispatched: after capitulation (O-8) or a restored reputation existing hunters stand down.
        WarState war = state.War ??= new WarState();
        war.Stats ??= new WarStats();
        bool hostileToPlayer = WarSystem.IsHostile(state, factionId, ctx.World.PlayerFactionId)
            || (ctx.World.PlayerFactionId == factionId
                && FactionModel.GetReputation(state.Factions, factionId) <= FactionModel.HostileThreshold);
        if (!hostileToPlayer)
        {
            for (int i = 0; i < state.Fleets.Count; i++)
            {
                FleetRecord fleet = state.Fleets[i];
                if (fleet.FactionId == factionId && fleet.HuntPlayer)
                {
                    // Bugfix (iceman-14 minor): keep the strategic order while the fleet is in a
                    // real pending battle; it is cleaned up when the battle ends.
                    if (FleetCommandRules.IsUnitInPendingPair(state, StrategyUnitKey.Text(StrategyRecordKind.Fleet, fleet.Id)))
                    {
                        continue;
                    }
                    fleet.HuntPlayer = false;
                    fleet.State = FleetState.Patrol;
                    fleet.TargetPosition = null;
                    fleet.TargetStationId = 0;
                    fleet.LastOrderTick = 0;
                }
            }
        }
        int enemyFaction = factionId == FactionModel.CoalitionA ? FactionModel.CoalitionB : FactionModel.CoalitionA;
        var ownStations = new List<StationRecord>();
        var enemyStations = new List<StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord station = state.Stations[i];
            if (station.DestroyedAtTick > 0)
            {
                continue;
            }
            if (station.FactionId == factionId) ownStations.Add(station);
            else if (station.FactionId == enemyFaction) enemyStations.Add(station);
        }
        ownStations.Sort((a, b) => a.Id.CompareTo(b.Id));
        enemyStations.Sort((a, b) => a.Id.CompareTo(b.Id));
        if (!WarSystem.IsHostile(state, factionId, enemyFaction))
        {
            // War over (O-8 sandbox): no attack orders against the capitulated coalition, but the
            // winner keeps fighting pirate stations (including the loser's converted remnants).
            enemyStations.Clear();
            for (int i = 0; i < state.Stations.Count; i++)
            {
                StationRecord station = state.Stations[i];
                if (station.DestroyedAtTick > 0)
                {
                    continue;
                }
                if (station.FactionId == FactionModel.Pirates)
                {
                    enemyStations.Add(station);
                }
            }
            enemyStations.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        var assigned = new HashSet<int>();
        // Defense: nearest free own fleet responds to a station with a hostile fleet within ThreatRadiusMeters
        // or an enemy fleet explicitly attacking that station.
        for (int i = 0; i < ownStations.Count; i++)
        {
            StationRecord station = ownStations[i];
            if (!StationUnderThreat(state, station, factionId, tick, out FleetRecord? attacker))
            {
                continue;
            }
            FleetRecord? defender = FindNearestFleet(state, factionId, station.Position, assigned, allowHuntingPlayer: false, tick: tick);
            if (defender == null)
            {
                continue;
            }
            // I1-minor: intercept the approaching attacker instead of parking on the station.
            defender.State = FleetState.EnRoute;
            defender.TargetPosition = attacker != null ? attacker.Position : station.Position;
            defender.TargetStationId = 0;
            defender.HuntPlayer = false;
            defender.LastOrderTick = tick;
            assigned.Add(defender.Id);
        }

        // Attack: distribute fleets over enemy stations (all Large, every second Medium, every fourth Small).
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord fleet = state.Fleets[i];
            if (fleet.FactionId != factionId || fleet.Ships.Count == 0 || InPendingPair(state, fleet))
            {
                continue;
            }
            if (assigned.Contains(fleet.Id) || fleet.State == FleetState.Retreat || fleet.HuntPlayer)
            {
                continue;
            }
            // 8.3 (Q71/Q80): a fleet responding to a convoy distress alert keeps its intercept order.
            if (tick < fleet.ConvoyResponseUntilTick)
            {
                continue;
            }
            bool attacker = fleet.Kind == FleetKind.Large
                || (fleet.Kind == FleetKind.Medium && fleet.Id % 2 == 0)
                || (fleet.Kind == FleetKind.Small && fleet.Id % 4 == 0);
            if (!attacker || enemyStations.Count == 0)
            {
                // 7.5: a materialized (pinned) fleet keeps its current order when the AI does not pick it
                // as a station attacker (e.g. an ongoing real siege); unpinned non-attackers drop old sieges.
                if (fleet.State == FleetState.Attack && fleet.TargetStationId != 0 && !StrategySim.IsPinned(fleet.Ships))
                {
                    fleet.State = FleetState.Patrol;
                    fleet.TargetPosition = null;
                    fleet.TargetStationId = 0;
                }
                continue;
            }
            StationRecord target = NearestStation(enemyStations, fleet.Position);
            fleet.State = FleetState.Attack;
            fleet.TargetStationId = target.Id;
            fleet.TargetPosition = target.Position;
            fleet.HuntPlayer = false;
            fleet.LastOrderTick = tick;
        }

        // O-10 player reaction: total player power >= threshold and this coalition is hostile to the player
        // (other side of world.PlayerFactionId or reputation <= hostile threshold).
        if (ctx.PlayerAssets.Count > 0)
        {
            StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
            float totalPower = 0f;
            float strongestPower = -1f;
            int strongestIndex = 0;
            for (int i = 0; i < ctx.PlayerAssets.Count; i++)
            {
                float power = ctx.PlayerAssets[i].Power;
                if (float.IsNaN(power) || float.IsInfinity(power) || power < 0f) power = 0f;
                totalPower += power;
                if (power > strongestPower)
                {
                    strongestPower = power;
                    strongestIndex = i;
                }
            }
            // Cooldown is shared between coalitions, but both coalitions may react in the same decision tick.
            bool cooldownReady = war.LastPlayerThreatTick == 0
                || tick == war.LastPlayerThreatTick
                || tick - war.LastPlayerThreatTick >= tuning.PlayerThreatCooldownTicks;
            if (totalPower >= tuning.PlayerThreatThresholdPower && hostileToPlayer && cooldownReady)
            {
                WorldVector2 targetPos = ctx.PlayerAssets[strongestIndex].Position;
                FleetRecord? hunter = FindNearestFleet(state, factionId, targetPos, assigned, allowHuntingPlayer: true, tick: tick);
                if (hunter != null)
                {
                    hunter.State = FleetState.Attack;
                    hunter.TargetStationId = 0;
                    hunter.HuntPlayer = true;
                    hunter.TargetPosition = targetPos;
                    hunter.LastOrderTick = tick;
                    war.LastPlayerThreatTick = tick;
                    war.Stats.PlayerThreatDispatches++;
                    string summary = "player-threat faction=" + factionId + " fleet=" + hunter.Id + " power=" + totalPower.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " tick=" + tick;
                    StrategySim.AddEventAt(state, tick, StrategyEventKind.PlayerThreat, factionId, -1, targetPos, summary);
                    WarSystem.AddNewsAt(state, tick, WarNewsKind.PlayerThreat, factionId, -1, targetPos, summary);
                }
            }
        }
    }

    private static bool StationUnderThreat(StrategyState state, StationRecord station, int factionId, long tick, out FleetRecord? attacker)
    {
        attacker = null;
        // Deterministic choice independent of state.Fleets list order: explicit siege orders win,
        // then the lowest fleet id within ThreatRadiusMeters.
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord fleet = state.Fleets[i];
            if (fleet.Ships.Count == 0 || fleet.FactionId == factionId || fleet.State == FleetState.Retreat)
            {
                continue;
            }
            // beam-03: a fleet locked in a real pending battle cannot intercept anything, so it must
            // not pull a defender away from the station.
            if (InPendingPair(state, fleet))
            {
                continue;
            }
            if (!WarSystem.IsHostile(state, factionId, fleet.FactionId))
            {
                continue;
            }
            bool explicitAttack = fleet.State == FleetState.Attack && fleet.TargetStationId == station.Id;
            bool inRadius = fleet.Position.DistanceSquaredTo(station.Position) <= ThreatRadiusSq;
            if (!explicitAttack && !inRadius)
            {
                continue;
            }
            if (attacker == null
                || (explicitAttack && !(attacker.State == FleetState.Attack && attacker.TargetStationId == station.Id))
                || ((explicitAttack == (attacker.State == FleetState.Attack && attacker.TargetStationId == station.Id)) && fleet.Id < attacker.Id))
            {
                attacker = fleet;
            }
        }
        return attacker != null;
    }

    private static FleetRecord? FindNearestFleet(StrategyState state, int factionId, WorldVector2 pos, HashSet<int> assigned, bool allowHuntingPlayer, long tick = 0)
    {
        FleetRecord? best = null;
        float bestDist = float.MaxValue;
        FleetRecord? bestSiege = null;
        float bestSiegeDist = float.MaxValue;
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord fleet = state.Fleets[i];
            if (fleet.FactionId != factionId || fleet.Ships.Count == 0 || InPendingPair(state, fleet))
            {
                continue;
            }
            if (tick < fleet.ConvoyResponseUntilTick)
            {
                continue;
            }
            if (fleet.State == FleetState.Retreat || assigned.Contains(fleet.Id) || (!allowHuntingPlayer && fleet.HuntPlayer))
            {
                continue;
            }
            bool sieging = fleet.State == FleetState.Attack && fleet.TargetStationId != 0 && !fleet.HuntPlayer;
            // Defense (allowHuntingPlayer=false) never pulls a fleet off an active siege. Player
            // threat prefers non-sieging fleets and falls back to a sieging one only if none is free.
            if (sieging && !allowHuntingPlayer)
            {
                continue;
            }
            float dist = fleet.Position.DistanceSquaredTo(pos);
            if (sieging)
            {
                if (bestSiege == null || dist < bestSiegeDist || (dist == bestSiegeDist && fleet.Id < bestSiege.Id))
                {
                    bestSiege = fleet;
                    bestSiegeDist = dist;
                }
                continue;
            }
            if (best == null || dist < bestDist || (dist == bestDist && fleet.Id < best.Id))
            {
                best = fleet;
                bestDist = dist;
            }
        }
        return best ?? bestSiege;
    }

    /// <summary>7.5: materialized (pinned) fleets get orders too; only a fleet already in a real pending battle is left alone.</summary>
    private static bool InPendingPair(StrategyState state, FleetRecord fleet)
    {
        return FleetCommandRules.IsUnitInPendingPair(state, StrategyUnitKey.Text(StrategyRecordKind.Fleet, fleet.Id));
    }

    private static StationRecord NearestStation(List<StationRecord> stations, WorldVector2 pos)
    {
        StationRecord best = stations[0];
        float bestDist = best.Position.DistanceSquaredTo(pos);
        for (int i = 1; i < stations.Count; i++)
        {
            float dist = stations[i].Position.DistanceSquaredTo(pos);
            if (dist < bestDist || (dist == bestDist && stations[i].Id < best.Id))
            {
                best = stations[i];
                bestDist = dist;
            }
        }
        return best;
    }

    private static void DecidePirates(StrategyState state, StrategyTickContext ctx, Dictionary<int, StationRecord> stations, float maxR, long tick)
    {
        var targets = new List<StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord station = state.Stations[i];
            if (station.DestroyedAtTick > 0)
            {
                continue;
            }
            if (station.FactionId == FactionModel.CoalitionA || station.FactionId == FactionModel.CoalitionB)
            {
                targets.Add(station);
            }
        }
        if (targets.Count == 0)
        {
            return;
        }
        targets.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord fleet = state.Fleets[i];
            if (fleet.FactionId != FactionModel.Pirates || fleet.Ships.Count == 0 || InPendingPair(state, fleet))
            {
                continue;
            }
            if (fleet.State == FleetState.Retreat)
            {
                continue;
            }
            StationRecord target = NearestStation(targets, fleet.Position);
            fleet.State = FleetState.Attack;
            fleet.TargetStationId = target.Id;
            fleet.TargetPosition = target.Position;
            fleet.HuntPlayer = false;
            fleet.LastOrderTick = tick;
        }
    }
}
