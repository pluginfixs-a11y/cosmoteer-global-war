using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using GlobalWar.Core.Stations;
using GlobalWar.Core.Strategy;

namespace GlobalWar;

/// <summary>
/// 8.7: bounds physical junk ships (wrecks left by destroyed stations/battles) without touching the
/// planner budgets. Junk stays outside RealShipBudget/StationSlotBudget. Station wrecks linked to a
/// Core WreckRecord by the tag globalwar.wreck.&lt;id&gt; are removed as soon as Core salvaged or
/// expired the wreck (no ghost debris); unlinked junk is removed by age (7200 s) or when the count
/// exceeds MaxPhysicalWrecks (oldest first). Throttled to one scan per logical second.
/// </summary>
internal sealed class WreckRuntime
{
    private readonly Dictionary<Ship, double> _firstSeen = new Dictionary<Ship, double>();
    private double _lastNow = -1.0;
    private double _nextScanAt = -1.0;
    private double _nextLogAt = -1.0;
    private int _lastCount = -1;
    private bool _pendingLog;

    public void Reset()
    {
        _firstSeen.Clear();
        _lastNow = -1.0;
        _nextScanAt = -1.0;
        _nextLogAt = -1.0;
        _lastCount = -1;
        _pendingLog = false;
    }

    public void Tick(GameRoot? game, StrategyState? strategy, double now)
    {
        SimRoot? sim = game?.Sim;
        if (game == null || sim == null || !double.IsFinite(now)) return;
        if (game.NetManager != null && game.NetManager.IsMultiplayer) return;
        if (now + 1e-6 < _lastNow)
        {
            // Logical time rewind: forget first-seen timestamps.
            _firstSeen.Clear();
            _nextScanAt = -1.0;
        }
        _lastNow = now;
        if (_nextScanAt >= 0.0 && now < _nextScanAt) return;
        _nextScanAt = now + 1.0;
        try
        {
            Scan(sim, strategy, now);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WRECK scan error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void Scan(SimRoot sim, StrategyState? strategy, double now)
    {
        HashSet<int>? liveWreckIds = null;
        if (strategy?.Wrecks != null)
        {
            liveWreckIds = new HashSet<int>();
            for (int i = 0; i < strategy.Wrecks.Count; i++)
            {
                WreckRecord? w = strategy.Wrecks[i];
                if (w != null) liveWreckIds.Add(w.Id);
            }
        }
        var junk = new List<Ship>();
        foreach (Ship ship in sim.Ships)
        {
            if (ship == null) continue;
            try
            {
                if (ship.IsDisposed || !ship.ExistsInSim(sim) || ship.Rules == null) continue;
                if (!ship.IsJunk || ship.Rules.IsAsteroid) continue;
                if (StationLodRuntime.HasStationTag(ship)) continue;
                junk.Add(ship);
                if (!_firstSeen.ContainsKey(ship)) _firstSeen[ship] = now;
            }
            catch
            {
                // Ignore ships disposed mid-scan; they are dropped from _firstSeen below.
            }
        }
        var removals = new Dictionary<Ship, string>();
        var liveLinked = new HashSet<Ship>();
        int coreGone = 0, age = 0, cap = 0;
        // 1) Core salvage/expiry removes linked station junk. A linked junk whose Core record is
        // still alive is protected from age/cap (iceman-02 major): physics must never lose a wreck
        // that Core can still salvage or expire later.
        for (int i = 0; i < junk.Count; i++)
        {
            Ship ship = junk[i];
            int wreckId = LinkedWreckId(ship);
            if (wreckId <= 0 || liveWreckIds == null) continue;
            if (liveWreckIds.Contains(wreckId))
            {
                liveLinked.Add(ship);
            }
            else
            {
                removals[ship] = "core-gone";
            }
        }
        // 2) Age.
        for (int i = 0; i < junk.Count; i++)
        {
            Ship ship = junk[i];
            if (removals.ContainsKey(ship) || liveLinked.Contains(ship)) continue;
            _firstSeen.TryGetValue(ship, out double first);
            if (now - first >= WreckRules.PhysicalWreckLifetimeSeconds)
            {
                removals[ship] = "age";
            }
        }
        // 3) Cap: keep at most MaxPhysicalWrecks unlinked junk ships; evict the oldest (firstSeen, UniqueID hash).
        int remaining = junk.Count - removals.Count - liveLinked.Count;
        if (remaining > WreckRules.MaxPhysicalWrecks)
        {
            var ordered = new List<Ship>();
            for (int i = 0; i < junk.Count; i++)
            {
                if (!removals.ContainsKey(junk[i]) && !liveLinked.Contains(junk[i])) ordered.Add(junk[i]);
            }
            ordered.Sort((a, b) =>
            {
                _firstSeen.TryGetValue(a, out double fa);
                _firstSeen.TryGetValue(b, out double fb);
                int c = fa.CompareTo(fb);
                if (c != 0) return c;
                return ((uint)a.UniqueID.GetHashCode()).CompareTo((uint)b.UniqueID.GetHashCode());
            });
            int toRemove = remaining - WreckRules.MaxPhysicalWrecks;
            for (int i = 0; i < toRemove && i < ordered.Count; i++)
            {
                removals[ordered[i]] = "cap";
            }
        }
        int removed = 0;
        if (removals.Count > 0)
        {
            List<Ship> toRemoveShips = new List<Ship>(removals.Keys);
            for (int i = 0; i < toRemoveShips.Count; i++)
            {
                Ship ship = toRemoveShips[i];
                try
                {
                    if (ship == null || ship.IsDisposed || !ship.ExistsInSim(sim)) continue;
                    sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                    removed++;
                    // Review minor: count by actual successful removals, not planned candidates.
                    string reason = removals[ship];
                    if (reason == "core-gone") coreGone++;
                    else if (reason == "age") age++;
                    else if (reason == "cap") cap++;
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("WRECK remove error: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
        // Drop stale _firstSeen entries (removed/disposed ships).
        if (_firstSeen.Count > 0)
        {
            var stale = new List<Ship>();
            foreach (KeyValuePair<Ship, double> kv in _firstSeen)
            {
                Ship s = kv.Key;
                bool alive;
                try { alive = s != null && !s.IsDisposed && s.ExistsInSim(sim); }
                catch { alive = false; }
                if (!alive || removals.ContainsKey(s)) stale.Add(s);
            }
            for (int i = 0; i < stale.Count; i++) _firstSeen.Remove(stale[i]);
        }
        int finalCount = junk.Count - removed;
        if (removed > 0 || finalCount != _lastCount)
        {
            _pendingLog = true;
        }
        if (_pendingLog && now >= _nextLogAt)
        {
            ModEntry.Log("WRECK cleanup count=" + finalCount.ToString(CultureInfo.InvariantCulture)
                + " removed=" + removed.ToString(CultureInfo.InvariantCulture)
                + " core=" + coreGone.ToString(CultureInfo.InvariantCulture)
                + " age=" + age.ToString(CultureInfo.InvariantCulture)
                + " cap=" + cap.ToString(CultureInfo.InvariantCulture)
                + " activeCore=" + (strategy?.Wrecks != null ? strategy.Wrecks.Count.ToString(CultureInfo.InvariantCulture) : "0"));
            _nextLogAt = now + 5.0;
            _lastCount = finalCount;
            _pendingLog = false;
        }
    }

    private static int LinkedWreckId(Ship ship)
    {
        try
        {
            if (ship.Tags == null || ship.Tags.Count == 0) return 0;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (WreckRules.TryParseTag(tag.ToString(), out int id)) return id;
            }
        }
        catch
        {
            // disposed
        }
        return 0;
    }
}
