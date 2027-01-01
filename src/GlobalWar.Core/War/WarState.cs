using System;
using System.Collections.Generic;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.War;

public enum WarNewsKind
{
    Battle = 0,
    StationDestroyed = 1,
    StationBuilt = 2,
    StationCaptured = 3,
    SectorCaptured = 4,
    SectorResettled = 5,
    Capitulation = 6,
    MotherShipLost = 7,
    PlayerThreat = 8,
    PlayerAction = 9
}

public sealed class WarNews
{
    public long Id { get; set; }
    public long Tick { get; set; }
    public WarNewsKind Kind { get; set; }
    public int FactionA { get; set; }
    public int FactionB { get; set; }
    public WorldVector2 Position { get; set; }
    public string Summary { get; set; } = "";
}

public sealed class WarStats
{
    public int Battles { get; set; }
    public int StationsDestroyed { get; set; }
    public int StationsBuilt { get; set; }
    public int StationsCaptured { get; set; }
    public int SectorCaptures { get; set; }
    public int SectorResettles { get; set; }
    public int MaxFullControlTicks { get; set; }
    public int PlayerThreatDispatches { get; set; }
    public int MotherShipsLost { get; set; }
    public int Capitulations { get; set; }
}

/// <summary>
/// Stage 6 war state: capitulation (O-7), mother-ship losses (Q37), post-victory sandbox (O-8),
/// world news feed and base statistics. Persisted in StrategyState and covered by StrategyHash.
/// </summary>
public sealed class WarState
{
    public const int NewsCapacity = 512;

    public bool CoalitionACapitulated { get; set; }
    public bool CoalitionBCapitulated { get; set; }
    public int WinnerFactionId { get; set; } = -1;
    public long CapitulatedTick { get; set; }
    public int ControlBelowTicksA { get; set; }
    public int ControlBelowTicksB { get; set; }
    public int MotherShipsLostA { get; set; }
    public int MotherShipsLostB { get; set; }
    public long LastBattleTick { get; set; }
    public int LastBattleWinner { get; set; } = -1;
    public string LastBattleSummary { get; set; } = "";
    public long LastPlayerThreatTick { get; set; }
    public List<WarNews> News { get; set; } = new List<WarNews>();
    public long LastNewsId { get; set; }
    public WarStats Stats { get; set; } = new WarStats();
}

public static class WarSystem
{
    public static void Initialize(StrategyState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        state.War ??= new WarState();
        state.War.News ??= new List<WarNews>();
        state.War.Stats ??= new WarStats();
    }

    public static bool IsCapitulated(StrategyState state, int factionId)
    {
        WarState? war = state.War;
        if (war == null)
        {
            return false;
        }
        if (factionId == FactionModel.CoalitionA) return war.CoalitionACapitulated;
        if (factionId == FactionModel.CoalitionB) return war.CoalitionBCapitulated;
        return false;
    }

    public static bool IsHostile(StrategyState state, int factionA, int factionB)
    {
        if (!FactionModel.BaseHostile(factionA, factionB))
        {
            return false;
        }
        // O-8: after capitulation the coalitions stop fighting; the loser stays in the sandbox
        // world as neutral toward the winner (pirates remain hostile to everyone).
        if ((factionA == FactionModel.CoalitionA && factionB == FactionModel.CoalitionB)
            || (factionA == FactionModel.CoalitionB && factionB == FactionModel.CoalitionA))
        {
            WarState? war = state.War;
            if (war != null && (war.CoalitionACapitulated || war.CoalitionBCapitulated))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Share of coalition control points (owned sectors + living stations) among all coalition-held points (0..1).
    /// Control points are both sectors and stations (owner decision O-7: percent of control points).
    /// </summary>
    public static float ControlShare(StrategyState state, int factionId)
    {
        CountCoalitionPoints(state, out int ownedA, out int ownedB);
        int total = ownedA + ownedB;
        if (total <= 0)
        {
            return 0f;
        }
        int owned = factionId == FactionModel.CoalitionA ? ownedA : factionId == FactionModel.CoalitionB ? ownedB : 0;
        return (float)owned / total;
    }

    private static void CountCoalitionPoints(StrategyState state, out int ownedA, out int ownedB)
    {
        ownedA = 0;
        ownedB = 0;
        List<SectorState> sectors = state.Sectors;
        for (int i = 0; i < sectors.Count; i++)
        {
            int owner = sectors[i].OwnerFactionId;
            if (owner == FactionModel.CoalitionA) ownedA++;
            else if (owner == FactionModel.CoalitionB) ownedB++;
        }
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord station = state.Stations[i];
            if (station.DestroyedAtTick > 0) continue;
            if (station.FactionId == FactionModel.CoalitionA) ownedA++;
            else if (station.FactionId == FactionModel.CoalitionB) ownedB++;
        }
    }

    /// <summary>Control share with the mother-ship loss penalty (O-7 / Q37: -15% per lost mother-ship).</summary>
    public static float EffectiveControlShare(StrategyState state, int factionId)
    {
        float share = ControlShare(state, factionId);
        WarState? war = state.War;
        if (war == null)
        {
            return share;
        }
        int losses = factionId == FactionModel.CoalitionA ? war.MotherShipsLostA : factionId == FactionModel.CoalitionB ? war.MotherShipsLostB : 0;
        if (losses <= 0)
        {
            return share;
        }
        float penalty = (state.Tuning ?? new StrategyTuning()).MotherShipLossPenalty;
        return Math.Clamp(share - penalty * losses, 0f, 1f);
    }

    public static void AddNews(StrategyState state, WarNewsKind kind, int factionA, int factionB, WorldVector2 pos, string summary)
    {
        AddNewsAt(state, state.Tick, kind, factionA, factionB, pos, summary);
    }

    public static void AddNewsAt(StrategyState state, long tick, WarNewsKind kind, int factionA, int factionB, WorldVector2 pos, string summary)
    {
        WarState war = state.War ??= new WarState();
        war.News ??= new List<WarNews>();
        var news = new WarNews
        {
            Id = ++war.LastNewsId,
            Tick = tick,
            Kind = kind,
            FactionA = factionA,
            FactionB = factionB,
            Position = pos,
            Summary = summary ?? ""
        };
        war.News.Add(news);
        while (war.News.Count > WarState.NewsCapacity)
        {
            war.News.RemoveAt(0);
        }
    }

    public static void RecordBattle(StrategyState state, long tick, int winnerFaction, int loserFaction, WorldVector2 pos, string summary)
    {
        WarState war = state.War ??= new WarState();
        war.Stats ??= new WarStats();
        war.Stats.Battles++;
        war.LastBattleTick = tick;
        war.LastBattleWinner = winnerFaction;
        war.LastBattleSummary = summary ?? "";
        AddNewsAt(state, tick, WarNewsKind.Battle, winnerFaction, loserFaction, pos, war.LastBattleSummary);
    }

    /// <summary>Q37: losing a mother-ship is a heavy blow (-15% control) but never a defeat by itself.</summary>
    public static void NotifyMotherShipLost(StrategyState state, int factionId, long tick, WorldVector2 pos)
    {
        if (factionId != FactionModel.CoalitionA && factionId != FactionModel.CoalitionB)
        {
            throw new ArgumentOutOfRangeException(nameof(factionId), "Mother-ship loss applies to coalitions only");
        }
        WarState war = state.War ??= new WarState();
        war.Stats ??= new WarStats();
        if (war.WinnerFactionId != -1)
        {
            // War is over (O-8 sandbox): a late mother-ship loss no longer changes the outcome or news feed.
            return;
        }
        if (factionId == FactionModel.CoalitionA) war.MotherShipsLostA++;
        else war.MotherShipsLostB++;
        war.Stats.MotherShipsLost++;
        string summary = "mothership-lost faction=" + factionId + " tick=" + tick;
        StrategySim.AddEventAt(state, tick, StrategyEventKind.MotherShipLost, factionId, -1, pos, summary);
        AddNewsAt(state, tick, WarNewsKind.MotherShipLost, factionId, -1, pos, summary);
    }

    public static void Tick(StrategyState state, WorldModel world, long tick)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        WarState? war = state.War;
        if (war == null || war.WinnerFactionId != -1)
        {
            return;
        }
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        // T47: with zero coalition control points (empty/sandbox world) there is no war score to
        // capitulate on; reset the hold timers instead of letting the mother-ship penalty capsize a void.
        CountCoalitionPoints(state, out int pointsA, out int pointsB);
        if (pointsA + pointsB == 0)
        {
            war.ControlBelowTicksA = 0;
            war.ControlBelowTicksB = 0;
            return;
        }
        // Evaluate both coalitions before resolving: with mother-ship penalties both effective
        // shares can drop below the threshold in the same tick (e.g. 50/50 and one loss each).
        bool qualifiesA = UpdateCoalition(state, war, tuning, FactionModel.CoalitionA, tick);
        bool qualifiesB = UpdateCoalition(state, war, tuning, FactionModel.CoalitionB, tick);
        if (!qualifiesA && !qualifiesB)
        {
            return;
        }
        int loser;
        if (qualifiesA && qualifiesB)
        {
            // Symmetric tie-break: the coalition with the lower effective share capitulates;
            // equal shares go to the lower faction id (CoalitionA).
            float effectiveA = EffectiveControlShare(state, FactionModel.CoalitionA);
            float effectiveB = EffectiveControlShare(state, FactionModel.CoalitionB);
            loser = effectiveA <= effectiveB ? FactionModel.CoalitionA : FactionModel.CoalitionB;
        }
        else
        {
            loser = qualifiesA ? FactionModel.CoalitionA : FactionModel.CoalitionB;
        }
        ApplyCapitulation(state, war, loser, tick);
    }

    private static bool UpdateCoalition(StrategyState state, WarState war, StrategyTuning tuning, int factionId, long tick)
    {
        if (IsCapitulated(state, factionId))
        {
            return false;
        }
        float share = EffectiveControlShare(state, factionId);
        if (share < tuning.CapitulationControlShare)
        {
            if (factionId == FactionModel.CoalitionA) war.ControlBelowTicksA++;
            else war.ControlBelowTicksB++;
            int below = factionId == FactionModel.CoalitionA ? war.ControlBelowTicksA : war.ControlBelowTicksB;
            return below >= tuning.CapitulationHoldTicks && tick >= tuning.MinCapitulationTick;
        }
        if (factionId == FactionModel.CoalitionA) war.ControlBelowTicksA = 0;
        else war.ControlBelowTicksB = 0;
        return false;
    }

    private static void ApplyCapitulation(StrategyState state, WarState war, int loserFaction, long tick)
    {
        int winnerFaction = loserFaction == FactionModel.CoalitionA ? FactionModel.CoalitionB : FactionModel.CoalitionA;
        if (loserFaction == FactionModel.CoalitionA) war.CoalitionACapitulated = true;
        else war.CoalitionBCapitulated = true;
        war.WinnerFactionId = winnerFaction;
        war.CapitulatedTick = tick;
        war.ControlBelowTicksA = 0;
        war.ControlBelowTicksB = 0;
        war.Stats ??= new WarStats();
        war.Stats.Capitulations++;
        // O-8: the losing side stops fighting; its remnants become pirates (neutral/raider status),
        // the winner and the player's world remain as a sandbox, no new war starts.
        ConvertToPirates(state, loserFaction);
        // 018 (F05): remove existing O-10 hunters of the winner: the war is over, they must not keep
        // chasing the player until they happen to reach the stale target point.
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord hunter = state.Fleets[i];
            if (hunter.FactionId == winnerFaction && hunter.HuntPlayer)
            {
                // 036 (iceman-b7 minor): drop the hunt fields even while the hunter is in a real
                // pending battle (a materialized hunter must never keep chasing the player after the
                // war ended); only the strategic State of a real battle stays until the battle ends.
                bool inPending = FleetCommandRules.IsUnitInPendingPair(state, StrategyUnitKey.Text(StrategyRecordKind.Fleet, hunter.Id));
                hunter.HuntPlayer = false;
                hunter.TargetPosition = null;
                hunter.TargetStationId = 0;
                hunter.LastOrderTick = 0;
                hunter.ConvoyResponseUntilTick = 0;
                if (!inPending)
                {
                    hunter.State = FleetState.Patrol;
                }
            }
        }
        string summary = "capitulation loser=" + loserFaction + " winner=" + winnerFaction + " tick=" + tick;
        StrategySim.AddEventAt(state, tick, StrategyEventKind.Capitulation, loserFaction, winnerFaction, new WorldVector2(0f, 0f), summary);
        AddNewsAt(state, tick, WarNewsKind.Capitulation, loserFaction, winnerFaction, new WorldVector2(0f, 0f), summary);
    }

    private static void ConvertToPirates(StrategyState state, int loserFaction)
    {
        // 018 (F41): pinned (materialized) fleets keep their faction under O-8 and still need their
        // home station for resupply; converting that station to pirates made the home invalid and
        // drained the pinned fleet (e.g. the player's adopted ships) to zero supplies.
        var pinnedHomes = new HashSet<int>();
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord f = state.Fleets[i];
            if (f.FactionId == loserFaction && f.HomeStationId != 0 && StrategySim.IsPinned(f.Ships))
            {
                pinnedHomes.Add(f.HomeStationId);
            }
        }
        // Bugfix (iceman-14 minor): pinned loser convoys keep their endpoints too, so those stations
        // must not be converted to pirates either.
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            ConvoyRecord c = state.Convoys[i];
            if (c.FactionId == loserFaction && StrategySim.IsPinned(c.Ships))
            {
                if (c.FromStationId != 0) pinnedHomes.Add(c.FromStationId);
                if (c.ToStationId != 0) pinnedHomes.Add(c.ToStationId);
            }
        }
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord station = state.Stations[i];
            if (station.FactionId == loserFaction && !pinnedHomes.Contains(station.Id))
            {
                station.FactionId = FactionModel.Pirates;
            }
        }
        // 8.3: the capitulated faction no longer orders convoys; cancel its pending convoy orders
        // (their yards became pirate stations, resources stay consumed, no refund).
        if (state.Economy?.ConvoyOrders != null && state.Economy.ConvoyOrders.Count > 0)
        {
            state.Economy.ConvoyOrders.RemoveAll(o => o != null && o.FactionId == loserFaction);
        }
        // 7.5 (prewave iceman-01/02): non-pinned loser fleets/convoys converted to pirates must not keep
        // home/endpoint references to a pinnedHome station that stayed with the loser faction: those
        // references would freeze convoys and break fleet resupply. Retarget to the nearest living
        // pirate station; when none exists the reference stays (valid, ignored until a station exists).
        var stationById = new Dictionary<int, StationRecord>();
        var pirateStations = new List<StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord station = state.Stations[i];
            stationById[station.Id] = station;
            if (station.FactionId == FactionModel.Pirates && station.DestroyedAtTick == 0 && station.Health > 0f)
            {
                pirateStations.Add(station);
            }
        }
        pirateStations.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord fleet = state.Fleets[i];
            // Materialized (pinned) records carry live ships, including the player's adopted ships:
            // keep them as-is so the player's progress survives the sandbox transition (O-8).
            // War orders (hunt/siege) are still dropped for the loser's pinned fleets so a
            // materialized hunter cannot keep chasing the player after capitulation.
            if (StrategySim.IsPinned(fleet.Ships))
            {
                if (fleet.FactionId == loserFaction)
                {
                    // 036 (iceman-b7 major): the pinned loser in a pending real battle skipped the
                    // whole cleanup, so after capitulation (O-8) its O-10 hunt kept chasing the player
                    // (StrategicAI early-returns for a capitulated faction and never clears it).
                    // Always drop the hunt fields; only the strategic State of the active battle waits.
                    bool inPending = FleetCommandRules.IsUnitInPendingPair(state, StrategyUnitKey.Text(StrategyRecordKind.Fleet, fleet.Id));
                    if (!inPending)
                    {
                        fleet.State = FleetState.Patrol;
                    }
                    fleet.TargetPosition = null;
                    fleet.TargetStationId = 0;
                    fleet.HuntPlayer = false;
                    fleet.LastOrderTick = 0;
                    fleet.ConvoyResponseUntilTick = 0;
                }
                continue;
            }
            if (fleet.FactionId == loserFaction)
            {
                fleet.FactionId = FactionModel.Pirates;
                // Former coalition remnants become raiders: drop old war orders (attack/hunt)
                // so they cannot keep chasing the player or the winner under a pirate flag.
                fleet.State = FleetState.Patrol;
                fleet.TargetPosition = null;
                fleet.TargetStationId = 0;
                fleet.HuntPlayer = false;
                fleet.LastOrderTick = 0;
                fleet.ConvoyResponseUntilTick = 0;
                // Bugfix (iceman-14 minor): a missing home record is as invalid as a mismatched one.
                bool homeMissing = !stationById.TryGetValue(fleet.HomeStationId, out StationRecord? home);
                if (homeMissing || home!.FactionId != fleet.FactionId || home.DestroyedAtTick > 0 || home.Health <= 0f)
                {
                    StationRecord? nextHome = NearestLivingStation(pirateStations, fleet.Position, excludeId: 0);
                    if (nextHome != null)
                    {
                        fleet.HomeStationId = nextHome.Id;
                    }
                }
            }
            for (int s = 0; s < fleet.Ships.Count; s++)
            {
                if (fleet.Ships[s].FactionId == loserFaction)
                {
                    fleet.Ships[s].FactionId = FactionModel.Pirates;
                }
            }
        }
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            ConvoyRecord convoy = state.Convoys[i];
            // 8.4: the player company does not capitulate; its convoys and ships keep Coalition A.
            if (convoy.IsPlayerCompany) continue;
            if (StrategySim.IsPinned(convoy.Ships))
            {
                // Pinned (materialized) convoys keep their faction and ships (O-8); the loser's
                // war-like routing is simply sent back home, mirroring pinned fleet order reset.
                if (convoy.FactionId == loserFaction)
                {
                    convoy.State = ConvoyState.Returning;
                    convoy.StateTicks = 0;
                }
                continue;
            }
            if (convoy.FactionId == loserFaction)
            {
                convoy.FactionId = FactionModel.Pirates;
                // 8.5 (G1/F2): pirate convoys never carry the super-engine module (flag is coalition/company only).
                convoy.HasSuperEngine = false;
                convoy.TripStartTick = 0;
            }
            // Bugfix (iceman-14 major): retarget endpoints to pirate stations ONLY for convoys that are
            // pirates now (converted loser remnants or already pirates). Winner/trader/miner/mercenary
            // convoys must never be silently redirected to a pirate station.
            if (convoy.FactionId == FactionModel.Pirates)
            {
                bool fromValid = stationById.TryGetValue(convoy.FromStationId, out StationRecord? fromStation)
                    && fromStation.FactionId == convoy.FactionId && fromStation.DestroyedAtTick == 0 && fromStation.Health > 0f;
                bool toValid = stationById.TryGetValue(convoy.ToStationId, out StationRecord? toStation)
                    && toStation.FactionId == convoy.FactionId && toStation.DestroyedAtTick == 0 && toStation.Health > 0f;
                bool endpointsChanged = false;
                if (!fromValid)
                {
                    StationRecord? nextFrom = NearestLivingStation(pirateStations, convoy.Position, excludeId: toValid ? convoy.ToStationId : 0);
                    if (nextFrom != null)
                    {
                        convoy.FromStationId = nextFrom.Id;
                        fromValid = true;
                        endpointsChanged = true;
                    }
                }
                if (!toValid)
                {
                    StationRecord? nextTo = NearestLivingStation(pirateStations, convoy.Position, excludeId: fromValid ? convoy.FromStationId : 0);
                    if (nextTo != null)
                    {
                        convoy.ToStationId = nextTo.Id;
                        endpointsChanged = true;
                    }
                }
                // 8.3: a retargeted destination invalidates the route tail [hubs..., To].
                if (endpointsChanged)
                {
                    if (convoy.Route != null) convoy.Route.Clear();
                    convoy.RouteIndex = 0;
                }
            }
            for (int s = 0; s < convoy.Ships.Count; s++)
            {
                if (convoy.Ships[s].FactionId == loserFaction)
                {
                    convoy.Ships[s].FactionId = FactionModel.Pirates;
                }
            }
        }
    }

    private static StationRecord? NearestLivingStation(List<StationRecord> living, WorldVector2 pos, int excludeId)
    {
        StationRecord? best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < living.Count; i++)
        {
            StationRecord s = living[i];
            if (s.Id == excludeId) continue;
            float dist = s.Position.DistanceSquaredTo(pos);
            if (best == null || dist < bestDist || (dist == bestDist && s.Id < best.Id))
            {
                best = s;
                bestDist = dist;
            }
        }
        return best;
    }
}
