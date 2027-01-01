using System;
using System.Collections.Generic;
using System.Diagnostics;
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
/// exceeds MaxPhysicalWrecks (oldest first). Linked junk with a live Core record is protected from
/// age/cap but bounded by MaxLinkedPhysicalWrecks (oldest linked first) so a mass-death storm never
/// keeps dozens of linked wrecks in physics. Scans are throttled by wall clock (not logical time)
/// and removals are spread over frames by a per-frame budget. Buffers are reused (no per-scan allocs).
/// </summary>
internal sealed class WreckRuntime
{
    private const double ScanIntervalSeconds = 0.05;
    private const double LogIntervalSeconds = 1.0;
    private const int RemovalBudgetPerFrame = 16;
    // iceman-04 storm root cause: a mass station death drops ~2.5k physical resource nuggets per
    // station (161k nuggets after 4 waves -> 6 fps sustained). Core economy uses WreckRecord, not
    // physical nuggets; bound the physical debris like junk ships (oldest kept, excess removed).
    private const int MaxPhysicalNuggets = 1000;
    // Reviewer 8.7 perf-fix major: trim only during mass death (many junk ships at once, typical for
    // the station storm) so a single destroyed ship/station in normal play keeps its salvage, and
    // spread removals over frames so one wave does not freeze a frame (40k removals = 400+ ms).
    // Reviewer r2 major: junk ships are themselves culled 16/frame, so _junk.Count drops below the
    // threshold long before 40k nuggets are trimmed at 1024/frame. Latch mass-death mode until the
    // nugget count is back at the cap; also trigger on an emergency count regardless of _junk
    // freshness (the scan is throttled by wall clock, and a wave right after a clean scan must not
    // wait 1-3 frames).
    private const int MassDeathJunkThreshold = 6;
    private const int EmergencyNuggetCount = MaxPhysicalNuggets * 4;
    private const int NuggetRemovalBudgetPerFrame = 1024;
    private const byte ReasonCoreGone = 1;
    private const byte ReasonAge = 2;
    private const byte ReasonUnlinkedCap = 3;
    private const byte ReasonLinkedCap = 4;

    private sealed class JunkInfo
    {
        public double FirstSeen;
    }

    private readonly Dictionary<Ship, JunkInfo> _junkInfo = new Dictionary<Ship, JunkInfo>();
    private readonly HashSet<Ship> _junkSet = new HashSet<Ship>();
    private readonly List<Ship> _junk = new List<Ship>();
    private readonly List<Ship> _linked = new List<Ship>();
    private readonly List<Ship> _unlinked = new List<Ship>();
    private readonly HashSet<int> _liveWreckIds = new HashSet<int>();
    private readonly Dictionary<Ship, byte> _removals = new Dictionary<Ship, byte>();
    private readonly List<Ship> _ordered = new List<Ship>();
    private readonly List<Ship> _stale = new List<Ship>();
    private readonly Comparison<Ship> _compareOldest;

    private double _lastNow = -1.0;
    private long _nextScanTs = -1;
    private long _nextLogTs = -1;
    private long _nextNuggetLogTs = -1;
    private int _pendingNuggetTrim;
    private bool _massDeathTrim;
    private int _lastCount = -1;
    private bool _pendingLog;

    public WreckRuntime()
    {
        _compareOldest = CompareOldest;
    }

    public void Reset()
    {
        _junkInfo.Clear();
        _junkSet.Clear();
        _junk.Clear();
        _linked.Clear();
        _unlinked.Clear();
        _liveWreckIds.Clear();
        _removals.Clear();
        _ordered.Clear();
        _stale.Clear();
        _lastNow = -1.0;
        _nextScanTs = -1;
        _nextLogTs = -1;
        _nextNuggetLogTs = -1;
        _pendingNuggetTrim = 0;
        _massDeathTrim = false;
        _lastCount = -1;
        _pendingLog = false;
    }

    public void Tick(GameRoot? game, StrategyState? strategy, double now)
    {
        SimRoot? sim = game?.Sim;
        if (game == null || sim == null || !double.IsFinite(now)) return;
        if (game.NetManager != null && game.NetManager.IsMultiplayer) return;
        long ts = Stopwatch.GetTimestamp();
        if (now + 1e-6 < _lastNow)
        {
            // Logical time rewind: forget first-seen timestamps and throttle timers.
            _junkInfo.Clear();
            _nextScanTs = -1;
            _nextLogTs = -1;
            _nextNuggetLogTs = -1;
            _pendingNuggetTrim = 0;
            _massDeathTrim = false;
            _lastCount = -1;
            _pendingLog = false;
        }
        _lastNow = now;
        if (_nextScanTs < 0 || ts >= _nextScanTs)
        {
            _nextScanTs = ts + (long)(ScanIntervalSeconds * Stopwatch.Frequency);
            try
            {
                if (Scan(sim, strategy, now, ts))
                {
                    // Removal budget exhausted: continue on the next frame instead of waiting for the throttle.
                    _nextScanTs = -1;
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("WRECK scan error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        TrimNuggets(sim, ts);
    }

    private bool Scan(SimRoot sim, StrategyState? strategy, double now, long ts)
    {
        _liveWreckIds.Clear();
        bool hasStrategy = strategy?.Wrecks != null;
        if (hasStrategy)
        {
            for (int i = 0; i < strategy!.Wrecks.Count; i++)
            {
                WreckRecord? w = strategy.Wrecks[i];
                if (w != null && w.Id > 0) _liveWreckIds.Add(w.Id);
            }
        }
        _junk.Clear();
        _junkSet.Clear();
        foreach (Ship ship in sim.Ships)
        {
            if (ship == null) continue;
            try
            {
                if (ship.IsDisposed || !ship.ExistsInSim(sim) || ship.Rules == null) continue;
                if (!ship.IsJunk || ship.Rules.IsAsteroid) continue;
                if (StationLodRuntime.HasStationTag(ship)) continue;
                _junk.Add(ship);
                _junkSet.Add(ship);
            }
            catch
            {
                // Ignore ships disposed mid-scan; they are dropped from _junkInfo below.
            }
        }
        // Drop stale entries (removed/disposed ships).
        if (_junkInfo.Count > 0)
        {
            _stale.Clear();
            foreach (KeyValuePair<Ship, JunkInfo> kv in _junkInfo)
            {
                if (kv.Key == null || !_junkSet.Contains(kv.Key)) _stale.Add(kv.Key);
            }
            for (int i = 0; i < _stale.Count; i++)
            {
                if (_stale[i] != null) _junkInfo.Remove(_stale[i]);
            }
        }
        // 1) Classify junk and handle Core salvage/expiry (core-gone). The wreck tag id is parsed on
        // every scan (a few junk ships; no count-based cache, which missed same-count tag swaps).
        _linked.Clear();
        _unlinked.Clear();
        _removals.Clear();
        for (int i = 0; i < _junk.Count; i++)
        {
            Ship ship = _junk[i];
            GetOrCreateInfo(ship, now);
            int wreckId = LinkedWreckId(ship);
            if (wreckId > 0 && hasStrategy)
            {
                if (_liveWreckIds.Contains(wreckId)) _linked.Add(ship);
                else _removals[ship] = ReasonCoreGone;
            }
            else
            {
                _unlinked.Add(ship);
            }
        }
        // 2) Age (unlinked only).
        for (int i = 0; i < _unlinked.Count; i++)
        {
            Ship ship = _unlinked[i];
            JunkInfo info = _junkInfo[ship];
            if (now - info.FirstSeen >= WreckRules.PhysicalWreckLifetimeSeconds)
            {
                _removals[ship] = ReasonAge;
            }
        }
        // 3) Unlinked cap: keep at most MaxPhysicalWrecks unlinked junk ships; evict the oldest.
        int aliveUnlinked = 0;
        for (int i = 0; i < _unlinked.Count; i++)
        {
            if (!_removals.ContainsKey(_unlinked[i])) aliveUnlinked++;
        }
        if (aliveUnlinked > WreckRules.MaxPhysicalWrecks)
        {
            _ordered.Clear();
            for (int i = 0; i < _unlinked.Count; i++)
            {
                if (!_removals.ContainsKey(_unlinked[i])) _ordered.Add(_unlinked[i]);
            }
            _ordered.Sort(_compareOldest);
            int excess = aliveUnlinked - WreckRules.MaxPhysicalWrecks;
            for (int i = 0; i < excess && i < _ordered.Count; i++)
            {
                _removals[_ordered[i]] = ReasonUnlinkedCap;
            }
        }
        // 4) Linked cap: keep at most MaxLinkedPhysicalWrecks linked junk ships (live Core record);
        // evict the oldest linked first. Core salvage/expiry goes by WreckRecord, not by this ship.
        if (_linked.Count > WreckRules.MaxLinkedPhysicalWrecks)
        {
            _ordered.Clear();
            _ordered.AddRange(_linked);
            _ordered.Sort(_compareOldest);
            int excess = _linked.Count - WreckRules.MaxLinkedPhysicalWrecks;
            for (int i = 0; i < excess && i < _ordered.Count; i++)
            {
                _removals[_ordered[i]] = ReasonLinkedCap;
            }
        }
        // 5) Removal with a per-frame budget so a storm wave does not pile all Remove(dispose:true) into one frame.
        int removed = 0, coreGone = 0, age = 0, cap = 0, linkedCap = 0;
        bool budgetHit = false;
        if (_removals.Count > 0)
        {
            foreach (KeyValuePair<Ship, byte> kv in _removals)
            {
                if (removed >= RemovalBudgetPerFrame)
                {
                    budgetHit = true;
                    break;
                }
                Ship ship = kv.Key;
                try
                {
                    if (ship == null || ship.IsDisposed || !ship.ExistsInSim(sim)) continue;
                    sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                    removed++;
                    // Count by actual successful removals, not planned candidates.
                    switch (kv.Value)
                    {
                        case ReasonCoreGone: coreGone++; break;
                        case ReasonAge: age++; break;
                        case ReasonUnlinkedCap: cap++; break;
                        case ReasonLinkedCap: linkedCap++; break;
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("WRECK remove error: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
        int finalCount = _junk.Count - removed;
        if (removed > 0 || finalCount != _lastCount)
        {
            _pendingLog = true;
        }
        if (_pendingLog && (_nextLogTs < 0 || ts >= _nextLogTs))
        {
            ModEntry.Log("WRECK cleanup count=" + finalCount.ToString(CultureInfo.InvariantCulture)
                + " removed=" + removed.ToString(CultureInfo.InvariantCulture)
                + " core=" + coreGone.ToString(CultureInfo.InvariantCulture)
                + " age=" + age.ToString(CultureInfo.InvariantCulture)
                + " cap=" + cap.ToString(CultureInfo.InvariantCulture)
                + " linkedcap=" + linkedCap.ToString(CultureInfo.InvariantCulture)
                + " activeCore=" + (strategy?.Wrecks != null ? strategy.Wrecks.Count.ToString(CultureInfo.InvariantCulture) : "0"));
            _nextLogTs = ts + (long)(LogIntervalSeconds * Stopwatch.Frequency);
            _lastCount = finalCount;
            _pendingLog = false;
        }
        return budgetHit;
    }

    private void TrimNuggets(SimRoot sim, long ts)
    {
        try
        {
            var nuggets = sim.Nuggets;
            if (nuggets == null) return;
            if (nuggets.Count <= MaxPhysicalNuggets)
            {
                // Trim finished (or nothing to trim): leave mass-death mode and flush the tail of the log.
                _massDeathTrim = false;
                if (_pendingNuggetTrim > 0)
                {
                    ModEntry.Log("WRECK nuggets trimmed=" + _pendingNuggetTrim.ToString(CultureInfo.InvariantCulture)
                        + " left=" + nuggets.Count.ToString(CultureInfo.InvariantCulture));
                    _pendingNuggetTrim = 0;
                    _nextNuggetLogTs = ts + (long)(LogIntervalSeconds * Stopwatch.Frequency);
                }
                return;
            }
            if (!_massDeathTrim && (_junk.Count >= MassDeathJunkThreshold || nuggets.Count > EmergencyNuggetCount))
            {
                _massDeathTrim = true;
            }
            if (!_massDeathTrim) return;
            int removed = 0;
            while (nuggets.Count > MaxPhysicalNuggets && removed < NuggetRemovalBudgetPerFrame)
            {
                var last = nuggets[nuggets.Count - 1];
                if (last == null) break;
                nuggets.RemoveNugget(last);
                removed++;
            }
            if (removed > 0)
            {
                _pendingNuggetTrim += removed;
                if (_nextNuggetLogTs < 0 || ts >= _nextNuggetLogTs)
                {
                    ModEntry.Log("WRECK nuggets trimmed=" + _pendingNuggetTrim.ToString(CultureInfo.InvariantCulture)
                        + " left=" + nuggets.Count.ToString(CultureInfo.InvariantCulture));
                    _pendingNuggetTrim = 0;
                    _nextNuggetLogTs = ts + (long)(LogIntervalSeconds * Stopwatch.Frequency);
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WRECK nuggets error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private JunkInfo GetOrCreateInfo(Ship ship, double now)
    {
        if (_junkInfo.TryGetValue(ship, out JunkInfo? info)) return info;
        info = new JunkInfo { FirstSeen = now };
        _junkInfo[ship] = info;
        return info;
    }

    private int CompareOldest(Ship a, Ship b)
    {
        double fa = _junkInfo.TryGetValue(a, out JunkInfo? ia) ? ia.FirstSeen : 0.0;
        double fb = _junkInfo.TryGetValue(b, out JunkInfo? ib) ? ib.FirstSeen : 0.0;
        int c = fa.CompareTo(fb);
        if (c != 0) return c;
        return ((uint)a.UniqueID.GetHashCode()).CompareTo((uint)b.UniqueID.GetHashCode());
    }

    private static int LinkedWreckId(Ship ship)
    {
        try
        {
            if (ship.Tags == null || ship.Tags.Count == 0) return 0;
            int maxId = 0;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (WreckRules.TryParseTag(tag.ToString(), out int id) && id > maxId) maxId = id;
            }
            return maxId;
        }
        catch
        {
            // disposed
        }
        return 0;
    }
}
