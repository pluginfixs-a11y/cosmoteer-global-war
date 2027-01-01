using System;
using System.Collections.Generic;
using GlobalWar.Core.Company;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Convoys;

/// <summary>
/// 8.3: convoy routing graph (living stations of the faction; traders use coalitions 0/1), Q81
/// danger detection (stations + corridors) with a per-tick threat cache, PlanTrip and RerouteOnDanger.
/// All iterations are ordered by station Id so results are deterministic.
/// </summary>
public static class ConvoyRoutes
{
    public static bool IsPirateRegion(StrategyState state, WorldVector2 pos, StrategyTuning tuning)
    {
        if (state == null) return false;
        float radius = tuning != null && float.IsFinite(tuning.PirateRegionRadiusMeters) && tuning.PirateRegionRadiusMeters > 0f
            ? tuning.PirateRegionRadiusMeters
            : 60000f;
        float radiusSq = radius * radius;
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord s = state.Stations[i];
            if (s == null || s.FactionId != StrategyFactions.Pirates || s.DestroyedAtTick > 0) continue;
            if (s.Position.DistanceSquaredTo(pos) <= radiusSq) return true;
        }
        return false;
    }

    public static bool IsFactionStation(int convoyFactionId, int stationFactionId)
    {
        if (convoyFactionId == StrategyFactions.Traders)
        {
            return stationFactionId == StrategyFactions.CoalitionA || stationFactionId == StrategyFactions.CoalitionB;
        }
        return stationFactionId == convoyFactionId;
    }

    public static bool IsLiveStation(StationRecord? station)
    {
        return station != null && station.DestroyedAtTick == 0 && station.Health > 0f;
    }

    /// <summary>
    /// 8.4: station predicate for a convoy: the player company may use its own allowed stations
    /// (Coalition A, traders, mining companies, mercenaries, B while not hostile); NPC convoys keep
    /// the faction rule (traders use coalitions 0/1).
    /// </summary>
    public static bool IsConvoyStation(StrategyState? state, ConvoyRecord? convoy, StationRecord? station)
    {
        if (convoy == null || !IsLiveStation(station)) return false;
        if (convoy.IsPlayerCompany) return CompanyRules.IsAllowedStation(state, station);
        return IsFactionStation(convoy.FactionId, station!.FactionId);
    }

    /// <summary>8.3: builds the per-tick threat cache (pirate fleets + recent battle events -> stations within radius).</summary>
    public static void EnsureThreatCache(StrategyState state, StrategyTickContext ctx, long tick, StrategyTuning tuning)
    {
        if (state == null || ctx == null) return;
        if (ctx.ThreatCacheTick == tick) return;
        ctx.ThreatCacheTick = tick;
        ctx.ThreatCentersScratch.Clear();
        ctx.ThreatenedStationsScratch.Clear();
        float radius = tuning != null && float.IsFinite(tuning.RouteThreatRadiusMeters) && tuning.RouteThreatRadiusMeters > 0f
            ? tuning.RouteThreatRadiusMeters
            : 25000f;
        float radiusSq = radius * radius;
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord f = state.Fleets[i];
            if (f == null || f.FactionId != StrategyFactions.Pirates || f.Ships.Count == 0 || f.State == FleetState.Retreat) continue;
            ctx.ThreatCentersScratch.Add(f.Position);
        }
        int memory = tuning != null ? Math.Max(0, tuning.RouteThreatMemoryTicks) : 900;
        for (int i = 0; i < state.Events.Count; i++)
        {
            StrategyEvent ev = state.Events[i];
            if (ev == null) continue;
            if (ev.Kind != StrategyEventKind.BattleResolved && ev.Kind != StrategyEventKind.RealBattleResolved) continue;
            if (ev.Tick > tick || tick - ev.Tick > memory) continue;
            ctx.ThreatCentersScratch.Add(ev.Position);
        }
        int centers = ctx.ThreatCentersScratch.Count;
        if (centers == 0) return;
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord s = state.Stations[i];
            if (s == null || s.DestroyedAtTick > 0) continue;
            for (int c = 0; c < centers; c++)
            {
                if (s.Position.DistanceSquaredTo(ctx.ThreatCentersScratch[c]) <= radiusSq)
                {
                    ctx.ThreatenedStationsScratch.Add(s.Id);
                    break;
                }
            }
        }
    }

    public static bool IsStationThreatened(StrategyTickContext ctx, int stationId)
    {
        return ctx != null && ctx.ThreatenedStationsScratch.Contains(stationId);
    }

    public static bool IsCorridorThreatened(StrategyState state, WorldVector2 from, WorldVector2 to, StrategyTuning tuning)
    {
        if (state == null) return false;
        float radius = tuning != null && float.IsFinite(tuning.RouteThreatRadiusMeters) && tuning.RouteThreatRadiusMeters > 0f
            ? tuning.RouteThreatRadiusMeters
            : 25000f;
        float radiusSq = radius * radius;
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord f = state.Fleets[i];
            if (f == null || f.FactionId != StrategyFactions.Pirates || f.Ships.Count == 0 || f.State == FleetState.Retreat) continue;
            if (PointSegmentDistanceSquared(f.Position, from, to) <= radiusSq) return true;
        }
        return false;
    }

    public static float PointSegmentDistanceSquared(WorldVector2 p, WorldVector2 a, WorldVector2 b)
    {
        float abx = b.X - a.X;
        float aby = b.Y - a.Y;
        float lenSq = abx * abx + aby * aby;
        if (lenSq <= 1e-6f) return p.DistanceSquaredTo(a);
        float t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / lenSq;
        if (t < 0f) t = 0f;
        else if (t > 1f) t = 1f;
        float cx = a.X + abx * t;
        float cy = a.Y + aby * t;
        float dx = p.X - cx;
        float dy = p.Y - cy;
        return dx * dx + dy * dy;
    }

    public static List<StationRecord> SortedStations(Dictionary<int, StationRecord> stations)
    {
        var list = new List<StationRecord>(stations.Count);
        foreach (KeyValuePair<int, StationRecord> kv in stations)
        {
            if (kv.Value != null) list.Add(kv.Value);
        }
        list.Sort((x, y) => x.Id.CompareTo(y.Id));
        return list;
    }

    /// <summary>
    /// 8.3: route from fromPos to toStationId via at most ConvoyMaxRouteHops segments (max 2: direct or
    /// one hub). Route is the tail [hubs..., ToStationId]; null = no path (when avoidDanger excludes the
    /// destination or every leg). Ties: shorter distance, then fewer segments, then lower hub Id.
    /// </summary>
    public static List<int>? ComputeRoute(
        StrategyState state,
        Dictionary<int, StationRecord> stations,
        WorldVector2 fromPos,
        int factionId,
        int toStationId,
        long tick,
        StrategyTuning tuning,
        StrategyTickContext ctx,
        bool avoidDanger,
        bool playerCompany = false)
    {
        if (state == null || stations == null) return null;
        if (!stations.TryGetValue(toStationId, out StationRecord? to) || !IsLiveStation(to)) return null;
        bool StationAllowed(StationRecord s) => playerCompany ? CompanyRules.IsAllowedStation(state, s) : IsFactionStation(factionId, s.FactionId);
        if (avoidDanger)
        {
            if (!StationAllowed(to!)) return null;
            EnsureThreatCache(state, ctx, tick, tuning);
            if (IsStationThreatened(ctx, toStationId)) return null;
        }
        float directDist = fromPos.DistanceTo(to!.Position);
        bool directAllowed = !avoidDanger || (!IsCorridorThreatened(state, fromPos, to.Position, tuning) && StationAllowed(to));
        var best = directAllowed ? new List<int> { toStationId } : null;
        float bestDist = directAllowed ? directDist : float.MaxValue;
        int maxHops = tuning != null ? Math.Clamp(tuning.ConvoyMaxRouteHops, 1, 4) : 2;
        if (maxHops < 2) return best;
        List<StationRecord> ordered = SortedStations(stations);
        for (int i = 0; i < ordered.Count; i++)
        {
            StationRecord hub = ordered[i];
            if (hub.Id == toStationId || !IsLiveStation(hub)) continue;
            if (avoidDanger)
            {
                if (!StationAllowed(hub)) continue;
                if (IsStationThreatened(ctx, hub.Id)) continue;
                if (IsCorridorThreatened(state, fromPos, hub.Position, tuning)) continue;
                if (IsCorridorThreatened(state, hub.Position, to.Position, tuning)) continue;
            }
            float d = fromPos.DistanceTo(hub.Position) + hub.Position.DistanceTo(to.Position);
            if (best == null || d < bestDist - 1e-3f)
            {
                bestDist = d;
                best = new List<int> { hub.Id, toStationId };
            }
        }
        return best;
    }

    /// <summary>8.3: picks a living safe destination of the convoy faction (excluding From and recently aborted To).</summary>
    public static bool PlanTrip(
        StrategyState state,
        Dictionary<int, StationRecord> stations,
        ConvoyRecord convoy,
        StrategyTickContext ctx,
        long tick,
        StrategyTuning tuning)
    {
        if (state == null || stations == null || convoy == null) return false;
        if (!stations.TryGetValue(convoy.FromStationId, out StationRecord? from) || !IsLiveStation(from)) return false;
        StrategyTuning t = tuning ?? new StrategyTuning();
        EnsureThreatCache(state, ctx, tick, t);
        List<StationRecord> ordered = SortedStations(stations);
        var candidates = new List<StationRecord>();
        var safe = new List<StationRecord>();
        bool excludeAborted = convoy.LastAbortedToStationId != 0 && tick < convoy.AbortedToUntilTick;
        bool StationAllowed(StationRecord s) => IsConvoyStation(state, convoy, s);
        for (int i = 0; i < ordered.Count; i++)
        {
            StationRecord s = ordered[i];
            if (!IsLiveStation(s) || s.Id == convoy.FromStationId) continue;
            if (!StationAllowed(s)) continue;
            candidates.Add(s);
            if (!IsStationThreatened(ctx, s.Id)) safe.Add(s);
        }
        // 036 (iceman-b3 convoys): never dispatch into a threatened station. If every allowed
        // destination is under threat the convoy waits in Loading (no supplies/fuel spent on a trip
        // that RerouteOnDanger would abort immediately next check).
        if (safe.Count == 0) return false;
        List<StationRecord> pool = safe;
        if (excludeAborted)
        {
            var filtered = new List<StationRecord>();
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].Id != convoy.LastAbortedToStationId) filtered.Add(pool[i]);
            }
            // 036 (iceman-b3 convoys): when the aborted destination is the only candidate, wait for
            // the aborted-to cooldown instead of looping back into it.
            if (filtered.Count == 0) return false;
            pool = filtered;
        }
        // 8.3: keep a valid, safe, living destination the convoy already has (8.1/8.2 convoys and tests);
        // only choose a new one when To is empty/dead/unsafe/recently aborted.
        StationRecord? dest = null;
        if (convoy.ToStationId != 0 && convoy.ToStationId != convoy.FromStationId
            && stations.TryGetValue(convoy.ToStationId, out StationRecord? existing)
            && ConvoyRoutes.IsConvoyStation(state, convoy, existing)
            && !IsStationThreatened(ctx, existing!.Id)
            && !(excludeAborted && existing.Id == convoy.LastAbortedToStationId))
        {
            dest = existing;
        }
        if (dest == null)
        {
            int pick = (int)(ConvoyRules.Roll(state.Seed, tick, convoy.Id, 0, ConvoyRules.SaltPlanTrip) % (ulong)pool.Count);
            dest = pool[pick];
        }
        // Destination is safe (picked from the safe pool), so a null route here means only a
        // threatened corridor: keep the legacy direct-flight fallback (an empty Route); RerouteOnDanger
        // handles corridor danger in flight and the aborted-destination cooldown stops the loop.
        List<int>? route = ComputeRoute(state, stations, from.Position, convoy.FactionId, dest.Id, tick, t, ctx, avoidDanger: true, playerCompany: convoy.IsPlayerCompany);
        convoy.ToStationId = dest.Id;
        if (route != null && route.Count > 1)
        {
            convoy.Route = route;
        }
        else
        {
            convoy.Route.Clear();
        }
        convoy.RouteIndex = 0;
        convoy.Aborted = false;
        int interval = t.RouteCheckIntervalTicks > 0 ? t.RouteCheckIntervalTicks : 1;
        convoy.NextRouteCheckTick = tick + interval;
        return true;
    }

    /// <summary>8.3 Q81: periodic danger check on the next leg; reroute around danger or abort the trip.</summary>
    public static void RerouteOnDanger(
        StrategyState state,
        StrategyTickContext ctx,
        Dictionary<int, StationRecord> stations,
        ConvoyRecord convoy,
        long tick,
        StrategyTuning tuning)
    {
        if (state == null || stations == null || convoy == null) return;
        if (convoy.FactionId == StrategyFactions.Pirates) return;
        if (convoy.Kind != ConvoyKind.Trade || convoy.State != ConvoyState.EnRoute || convoy.Aborted) return;
        if (tick < convoy.NextRouteCheckTick) return;
        StrategyTuning t = tuning ?? new StrategyTuning();
        int interval = t.RouteCheckIntervalTicks > 0 ? t.RouteCheckIntervalTicks : 1;
        convoy.NextRouteCheckTick = tick + interval;
        int nextId = convoy.Route != null && convoy.Route.Count > 0 && convoy.RouteIndex >= 0 && convoy.RouteIndex < convoy.Route.Count
            ? convoy.Route[convoy.RouteIndex]
            : convoy.ToStationId;
        bool nodeDanger;
        bool corridorDanger = false;
        if (!stations.TryGetValue(nextId, out StationRecord? next) || !IsLiveStation(next))
        {
            nodeDanger = true;
        }
        else if (!IsConvoyStation(state, convoy, next))
        {
            nodeDanger = true;
        }
        else
        {
            EnsureThreatCache(state, ctx, tick, t);
            nodeDanger = IsStationThreatened(ctx, nextId);
            corridorDanger = IsCorridorThreatened(state, convoy.Position, next.Position, t);
        }
        if (!nodeDanger && !corridorDanger) return;
        List<int>? alt = ComputeRoute(state, stations, convoy.Position, convoy.FactionId, convoy.ToStationId, tick, t, ctx, avoidDanger: true, playerCompany: convoy.IsPlayerCompany);
        var currentTail = new List<int>();
        if (convoy.Route != null && convoy.Route.Count > 0 && convoy.RouteIndex >= 0 && convoy.RouteIndex < convoy.Route.Count)
        {
            for (int i = convoy.RouteIndex; i < convoy.Route.Count; i++) currentTail.Add(convoy.Route[i]);
        }
        var altTail = alt == null ? null : (alt.Count == 1 ? new List<int>() : alt);
        if (altTail != null)
        {
            bool same = altTail.Count == currentTail.Count;
            if (same)
            {
                for (int i = 0; i < altTail.Count; i++)
                {
                    if (altTail[i] != currentTail[i]) { same = false; break; }
                }
            }
            if (same) return;
            convoy.Route = new List<int>(altTail);
            convoy.RouteIndex = 0;
            convoy.NextRouteCheckTick = tick + interval;
            if (state.Economy != null) state.Economy.ConvoysRerouted++;
            return;
        }
        // Corridor-only danger with no safe detour: keep going (the pirate is moving; contacts resolve
        // battles); abort only when the next node/destination itself is unsafe.
        if (!nodeDanger) return;
        // No safe route: abort the trip, return home and refund the trip cost at arrival.
        convoy.Aborted = true;
        convoy.State = ConvoyState.Returning;
        convoy.StateTicks = 0;
        convoy.TripStartTick = 0;
        convoy.Route.Clear();
        convoy.RouteIndex = 0;
        convoy.LastAbortedToStationId = convoy.ToStationId;
        int memory = Math.Max(0, t.RouteThreatMemoryTicks);
        convoy.AbortedToUntilTick = tick + memory;
        if (state.Economy != null) state.Economy.ConvoysAborted++;
    }
}
