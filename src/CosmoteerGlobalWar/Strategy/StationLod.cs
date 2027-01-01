using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Ships;
using Cosmoteer.Ships.AI;
using Cosmoteer.Simulation;
using GlobalWar.Core.Combat;
using GlobalWar.Core.Stations;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Halfling.Geometry;

namespace GlobalWar;

/// <summary>
/// 7.4: physical stations and pirate bases near the player. Separate from fleet materialization:
/// own budget (StationSlotBudget), own tags (globalwar.strat.S&lt;id&gt;), own jobs and retry maps.
/// Core owns the pure plan (StationMaterializationPlanner); this class talks to the game.
/// </summary>
internal sealed class StationLodRuntime
{
    private const double TransientRetrySimSeconds = 5.0;
    // iceman-07 major: a permanent materialize failure (missing blueprint/AI/decode) is retried after
    // this sim backoff so a station rebuilt by Core in the same session can materialize again.
    private const double PermanentRetrySimSeconds = 300.0;
    private const double HealthSyncEpsilon = 0.01f;
    // iceman-03 major: save/bind flush must not freeze the main thread for 10 s on a stuck blueprint
    // load. The existing abandon + transient retry (5 sim-s) path handles a slower load.
    private const int SaveFlushWaitMs = 250;

    private sealed class LiveStationBinding
    {
        public StationRecord Record = null!;
        public Ship Ship = null!;
        public float LastHealth;
    }

    private sealed class StationMatJob
    {
        public int Id;
        public Task<Ship>? LoadTask;
        public string BlueprintId = "";
        public float MaxR;
        public long StartedTs;
    }

    private sealed class StationDematJob
    {
        public int Id;
        public long StartedTs;
    }

    private sealed class FailedStation
    {
        public double FailedAt;
        public string Reason = "";
        public bool Permanent;
    }

    private readonly Dictionary<int, LiveStationBinding> _bindings = new Dictionary<int, LiveStationBinding>();
    private readonly Dictionary<int, FailedStation> _failedMaterializations = new Dictionary<int, FailedStation>();
    private readonly Dictionary<int, double> _failedDematerializations = new Dictionary<int, double>();
    // 7.6 bughunt (iceman-10 major): consecutive demat failures per station for the breaking fail-closed.
    private readonly Dictionary<int, int> _dematFailureCounts = new Dictionary<int, int>();
    private StationMatJob? _matJob;
    private StationDematJob? _dematJob;
    private readonly List<Task<Ship>> _abandonedLoads = new List<Task<Ship>>();
    // iceman-06 perf: reusable key buffer for SyncLive (no per-frame List<int> allocation).
    private readonly List<int> _syncIds = new List<int>();
    private readonly List<int> _runPassBusyIds = new List<int>(2);
    private readonly List<int> _runPassBreakingIds = new List<int>();

    /// <summary>7.5 (iceman-05): invoked when a live sync actually mutates a station record (Health/Position).</summary>
    public Action? OnRecordMutated;

    public void AppendMaterializedKeys(List<string> keys)
    {
        foreach (KeyValuePair<int, LiveStationBinding> kv in _bindings)
        {
            Ship ship = kv.Value.Ship;
            if (ship == null || ship.IsDisposed)
            {
                continue;
            }
            keys.Add(StrategyUnitKey.Text(StrategyRecordKind.Station, kv.Key));
        }
    }

    public bool TryGetLiveShip(int stationId, out Ship? ship)
    {
        ship = null;
        if (!_bindings.TryGetValue(stationId, out LiveStationBinding? binding))
        {
            return false;
        }
        Ship candidate = binding.Ship;
        if (candidate == null || candidate.IsDisposed)
        {
            return false;
        }
        ship = candidate;
        return true;
    }

    public bool IsMaterializedStation(int stationId)
    {
        return TryGetLiveShip(stationId, out _);
    }

    public void Reset(GlobalWarSaveState? state)
    {
        AbandonMatJob();
        _bindings.Clear();
        _failedMaterializations.Clear();
        _failedDematerializations.Clear();
        _dematFailureCounts.Clear();
        _matJob = null;
        _dematJob = null;
        if (state?.Strategy?.Stations != null)
        {
            for (int i = 0; i < state.Strategy.Stations.Count; i++)
            {
                StationRecord? station = state.Strategy.Stations[i];
                if (station != null)
                {
                    station.IsMaterialized = false;
                }
            }
        }
    }

    public void ClearFailures()
    {
        _failedMaterializations.Clear();
        _failedDematerializations.Clear();
        _dematFailureCounts.Clear();
    }

    public void OnStarting(GameRoot game, GlobalWarSaveState state, float maxR)
    {
        if (game == null || game.Sim == null || state.Strategy == null) return;
        AdoptExisting(game, state.Strategy, state.World, maxR);
    }

    public void AdoptExisting(GameRoot game, StrategyState strategy, WorldModel? world, float maxR)
    {
        List<Ship> existing = new List<Ship>(game.Sim.Ships);
        var cleanup = new List<Ship>();
        int adopted = 0;
        for (int i = 0; i < existing.Count; i++)
        {
            Ship ship = existing[i];
            if (ship == null || ship.Tags == null || ship.Tags.Count == 0)
            {
                continue;
            }
            int stationId = -1;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (StrategyAdapter.TryParseStationTag(tag.ToString(), out int parsed))
                {
                    stationId = parsed;
                    break;
                }
            }
            if (stationId < 0)
            {
                continue;
            }
            bool junk = SafeIsJunk(ship);
            bool alive;
            try
            {
                alive = !ship.IsDisposed && ship.ExistsInSim(game.Sim);
            }
            catch
            {
                alive = false;
            }
            if (junk && alive)
            {
                // A destroyed station left as wreck keeps its world debris; the record must die too (else the
                // planner would spawn a fresh full-HP station next to the wreck), then strip the tag.
                StationRecord? wreckRecord = FindStation(strategy, stationId);
                if (wreckRecord != null && wreckRecord.DestroyedAtTick <= 0)
                {
                    MarkStationDestroyedSafe(strategy, world, wreckRecord, stationId, "adopt junk", ship);
                    OnRecordMutated?.Invoke();
                }
                StripStationTags(ship);
                // iceman-03 major: link the adopted junk to the Core wreck so WreckRuntime removes it
                // once the wreck is salvaged/expired (same contract as the live death branch).
                LinkStationWreckTag(strategy, stationId, ship);
                continue;
            }
            StationRecord? record = junk || !alive ? null : FindStation(strategy, stationId);
            if (record != null && !float.IsFinite(record.Health))
            {
                record.Health = 1f;
            }
            bool valid = record != null && record.DestroyedAtTick <= 0 && record.Health > 0f;
            if (!valid)
            {
                if (record != null && record.DestroyedAtTick <= 0 && record.Health <= 0f)
                {
                    MarkStationDestroyedSafe(strategy, world, record, stationId, "adopt dead", ship);
                    OnRecordMutated?.Invoke();
                }
                cleanup.Add(ship);
                continue;
            }
            if (_bindings.TryGetValue(stationId, out LiveStationBinding? mapped))
            {
                if (ReferenceEquals(mapped.Ship, ship))
                {
                    continue;
                }
                cleanup.Add(ship);
                continue;
            }
            float hp = StrategyAdapter.CaptureStationHealth(ship);
            if (float.IsFinite(hp) && hp > 0f)
            {
                record!.Health = hp;
            }
            if (_bindings.Count >= StrategyConstants.StationSlotBudget)
            {
                // Over-budget tagged stations are dematerialized like the planner would: keep record health, drop the ship.
                // 036 (iceman-b5 major): also clear the materialized flag - no live binding exists
                // for this station, so leaving it true blocked Core materialization (stale slot).
                bool mutated = false;
                float overHp = StrategyAdapter.CaptureStationHealth(ship);
                if (float.IsFinite(overHp) && overHp > 0f && record!.Health != overHp)
                {
                    record.Health = overHp;
                    mutated = true;
                }
                if (record!.IsMaterialized)
                {
                    record.IsMaterialized = false;
                    mutated = true;
                }
                if (mutated)
                {
                    OnRecordMutated?.Invoke();
                }
                cleanup.Add(ship);
                continue;
            }
            var binding = new LiveStationBinding { Record = record!, Ship = ship, LastHealth = record!.Health };
            _bindings[stationId] = binding;
            record.IsMaterialized = true;
            StrategyAdapter.SyncStationOwner(ship, record);
            try
            {
                Vector2 c = ship.WorldCenter;
                record.Position = StrategyInitializer.ClampToDisk(new WorldVector2(c.X, c.Y), maxR);
            }
            catch
            {
                // Keep the saved position when the ship cannot be read.
            }
            // Health/position/owner were copied from the live ship: bump LiveRevision/IntegrityHash.
            OnRecordMutated?.Invoke();
            adopted++;
        }
        int stale = 0;
        for (int i = 0; i < cleanup.Count; i++)
        {
            Ship ship = cleanup[i];
            if (!ship.ExistsInSim(game.Sim)) continue;
            try
            {
                try
                {
                    double cleanupNow = game.Sim.LogicalTime.Seconds;
                    BoostManager.PrepareForSnapshot(ship, cleanupNow);
                }
                catch (Exception boostEx)
                {
                    ModEntry.LogOnce("STRAT station adopt cleanup boost error: " + boostEx.GetType().Name + ": " + boostEx.Message);
                }
                game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                stale++;
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT station adopt cleanup error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        if (adopted > 0 || stale > 0)
        {
            ModEntry.Log("STRAT station adopt tagged=" + adopted.ToString(CultureInfo.InvariantCulture)
                + " stale=" + stale.ToString(CultureInfo.InvariantCulture)
                + " live=" + _bindings.Count.ToString(CultureInfo.InvariantCulture) + "/" + StrategyConstants.StationSlotBudget.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Per-frame live station sync: health/position/owner, destroyed despawn, live death.</summary>
    public void SyncLive(GameRoot game, GlobalWarSaveState state, StrategyState strategy, float maxR)
    {
        if (_bindings.Count == 0 || game.Sim == null || state.World == null)
        {
            return;
        }
        List<int> ids = _syncIds;
        ids.Clear();
        foreach (int key in _bindings.Keys) ids.Add(key);
        for (int idx = 0; idx < ids.Count; idx++)
        {
            int id = ids[idx];
            if (!_bindings.TryGetValue(id, out LiveStationBinding? binding)) continue;
            StationRecord record = binding.Record;
            Ship ship = binding.Ship;
            if (record.DestroyedAtTick > 0 || record.Health <= 0f)
            {
                if (record.DestroyedAtTick <= 0)
                {
                    MarkStationDestroyedSafe(strategy, state.World, record, id, "despawn", ship);
                    OnRecordMutated?.Invoke();
                }
                // iceman-03 minor: a living junk wreck must stay in the world (strip tag only), not be disposed.
                bool junkWreck = false;
                try { junkWreck = ship != null && !ship.IsDisposed && ship.ExistsInSim(game.Sim) && SafeIsJunk(ship); } catch { junkWreck = false; }
                if (junkWreck)
                {
                    StripStationTags(ship!);
                    LinkStationWreckTag(strategy, id, ship!);
                    Unbind(id, removeShip: false, game.Sim);
                    ModEntry.LogOnce("STRAT station despawn record=S" + id.ToString(CultureInfo.InvariantCulture) + " reason=destroyed wreck=kept");
                }
                else
                {
                    Unbind(id, removeShip: true, game.Sim);
                    ModEntry.LogOnce("STRAT station despawn record=S" + id.ToString(CultureInfo.InvariantCulture) + " reason=destroyed");
                }
                // iceman-01 minor: a rebuilt station starts without stale failure memory.
                _failedMaterializations.Remove(id);
                _failedDematerializations.Remove(id);
                _dematFailureCounts.Remove(id);
                continue;
            }
            bool alive;
            try
            {
                alive = ship != null && !ship.IsDisposed && ship.ExistsInSim(game.Sim) && !SafeIsJunk(ship);
            }
            catch (Exception aliveEx)
            {
                // 7.5.1: a transient sim query failure must never be treated as station death.
                ModEntry.LogOnce("STRAT station alive check error record=S" + id.ToString(CultureInfo.InvariantCulture) + ": " + aliveEx.GetType().Name + ": " + aliveEx.Message);
                continue;
            }
            if (!alive)
            {
                bool wreckExists = false;
                try { wreckExists = ship != null && ship.ExistsInSim(game.Sim); } catch { wreckExists = false; }
                if (wreckExists)
                {
                    // Junk wreck stays in the world but must lose the station tag, else the radar hides it all session.
                    StripStationTags(ship!);
                }
                // Mark before unbind: even if event/territory bookkeeping throws, the helper fail-closes the record
                // (Health=0, DestroyedAtTick>=1) so the planner cannot spawn a duplicate station next to the wreck.
                MarkStationDestroyedSafe(strategy, state.World, record, id, "destroyed", ship);
                OnRecordMutated?.Invoke();
                int wreckId = 0;
                if (wreckExists && ship != null)
                {
                    // 8.7: link the physical junk to the Core WreckRecord (WreckRuntime removes it on salvage/expiry).
                    wreckId = LinkStationWreckTag(strategy, id, ship);
                }
                Unbind(id, removeShip: false, game.Sim);
                _failedMaterializations.Remove(id);
                _failedDematerializations.Remove(id);
                _dematFailureCounts.Remove(id);
                ModEntry.Log("STRAT station destroyed record=S" + id.ToString(CultureInfo.InvariantCulture) + " tick=" + strategy.Tick.ToString(CultureInfo.InvariantCulture) + (wreckId > 0 ? " wreck=" + wreckId.ToString(CultureInfo.InvariantCulture) : ""));
                continue;
            }
            try
            {
                StrategyAdapter.SyncStationOwner(ship, record);
                Vector2 c = ship.WorldCenter;
                WorldVector2 syncedPos = StrategyInitializer.ClampToDisk(new WorldVector2(c.X, c.Y), maxR);
                if (record.Position.X != syncedPos.X || record.Position.Y != syncedPos.Y)
                {
                    record.Position = syncedPos;
                    OnRecordMutated?.Invoke();
                }
                float shipHealth = StrategyAdapter.CaptureStationHealth(ship);
                if (!float.IsFinite(record.Health))
                {
                    // Corrupted record (NaN/Inf): normalize and align LastHealth so the record-wins branch below
                    // does not heal the live ship to full; the ship-wins branch then pulls real health.
                    record.Health = 1f;
                    binding.LastHealth = record.Health;
                    OnRecordMutated?.Invoke();
                }
                if (MathF.Abs(record.Health - binding.LastHealth) > HealthSyncEpsilon)
                {
                    // Record changed externally (Core/dev hook/7.5): the record wins.
                    StrategyAdapter.ApplyStationHealth(ship, record.Health);
                    binding.LastHealth = record.Health;
                }
                else if (float.IsFinite(shipHealth) && MathF.Abs(shipHealth - record.Health) > HealthSyncEpsilon)
                {
                    // Live ship took damage or repaired: ship wins while materialized.
                    float clamped = Math.Clamp(shipHealth, 0f, 1f);
                    if (record.Health != clamped)
                    {
                        record.Health = clamped;
                        OnRecordMutated?.Invoke();
                    }
                    binding.LastHealth = record.Health;
                }
                if (record.Health <= 0f)
                {
                    MarkStationDestroyedSafe(strategy, state.World, record, id, "zero health", ship);
                    OnRecordMutated?.Invoke();
                    // iceman-09 major: same death handling as the !alive branch (wreck kept/linked, failure
                    // maps cleared). Goldfish minor: keep the wreck only when the live ship is really junk;
                    // record-wins HP=0 may zero the parts before the engine marks the hull junk.
                    bool junkWreck = false;
                    try { junkWreck = ship != null && !ship.IsDisposed && ship.ExistsInSim(game.Sim) && SafeIsJunk(ship); } catch { junkWreck = false; }
                    int wreckId = 0;
                    if (junkWreck)
                    {
                        StripStationTags(ship!);
                        // 8.7: link the physical junk to the Core WreckRecord (WreckRuntime removes it on salvage/expiry).
                        wreckId = LinkStationWreckTag(strategy, id, ship!);
                        Unbind(id, removeShip: false, game.Sim);
                    }
                    else
                    {
                        Unbind(id, removeShip: true, game.Sim);
                    }
                    _failedMaterializations.Remove(id);
                    _failedDematerializations.Remove(id);
                    _dematFailureCounts.Remove(id);
                    ModEntry.Log("STRAT station destroyed record=S" + id.ToString(CultureInfo.InvariantCulture) + " tick=" + strategy.Tick.ToString(CultureInfo.InvariantCulture) + (wreckId > 0 ? " wreck=" + wreckId.ToString(CultureInfo.InvariantCulture) : ""));
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT station sync error record=S" + id.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    /// <summary>Write live station state back into records before save/serialization.</summary>
    public void RefreshSummaries(SimRoot? sim, float maxR)
    {
        if (sim == null || _bindings.Count == 0 || maxR <= 0f)
        {
            return;
        }
        foreach (KeyValuePair<int, LiveStationBinding> kv in _bindings)
        {
            LiveStationBinding binding = kv.Value;
            Ship ship = binding.Ship;
            try
            {
                if (ship == null || ship.IsDisposed || !ship.ExistsInSim(sim) || SafeIsJunk(ship)) continue;
                float hp = StrategyAdapter.CaptureStationHealth(ship);
                if (float.IsFinite(hp) && hp > 0f)
                {
                    if (binding.Record.Health != hp)
                    {
                        binding.Record.Health = hp;
                        OnRecordMutated?.Invoke();
                    }
                    binding.LastHealth = hp;
                }
                Vector2 c = ship.WorldCenter;
                WorldVector2 summaryPos = StrategyInitializer.ClampToDisk(new WorldVector2(c.X, c.Y), maxR);
                if (binding.Record.Position.X != summaryPos.X || binding.Record.Position.Y != summaryPos.Y)
                {
                    binding.Record.Position = summaryPos;
                    OnRecordMutated?.Invoke();
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT station summary error record=S" + kv.Key.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    /// <summary>Called once per 0.25 s strategy pass: plan stations, at most one demat and one mat.</summary>
    public void RunPass(GameRoot game, GlobalWarSaveState state, StrategyState strategy, List<WorldVector2> anchors, double now)
    {
        try
        {
            if (state.World == null || strategy.Stations.Count == 0)
            {
                return;
            }
            float maxR = state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction;
            // iceman-01 minor: reuse per-pass scratch lists instead of allocating on every 0.25 s pass.
            List<int> busyIds = _runPassBusyIds;
            List<int> breakingIds = _runPassBreakingIds;
            busyIds.Clear();
            breakingIds.Clear();
            if (_matJob != null) busyIds.Add(_matJob.Id);
            if (_dematJob != null) busyIds.Add(_dematJob.Id);
            // 7.6: stations of a zone-broken pending pair are force-dematerialized (bypass pending protection).
            for (int i = 0; i < strategy.Stations.Count; i++)
            {
                StationRecord candidate = strategy.Stations[i];
                if (candidate != null
                    && StrategySim.IsUnitInPendingBreak(strategy, StrategyUnitKey.Text(StrategyRecordKind.Station, candidate.Id)))
                {
                    breakingIds.Add(candidate.Id);
                }
            }
            // 7.5.1: a station in a pending real battle is busy for the planner too; otherwise the
            // planner evicts it while RunPass skips its demat and a new candidate overflows the budget.
            for (int i = 0; i < strategy.Stations.Count; i++)
            {
                StationRecord pendingStation = strategy.Stations[i];
                if (pendingStation != null
                    && !breakingIds.Contains(pendingStation.Id)
                    && FleetCommandRules.IsUnitInPendingPair(strategy, StrategyUnitKey.Text(StrategyRecordKind.Station, pendingStation.Id)))
                {
                    busyIds.Add(pendingStation.Id);
                }
            }
            StationMaterializationPlan plan = StationMaterializationPlanner.Plan(strategy.Stations, anchors, busyIds, breakingIds: breakingIds);
            for (int i = 0; i < plan.ToDematerialize.Count; i++)
            {
                StationRecord station = plan.ToDematerialize[i];
                if (!breakingIds.Contains(station.Id)
                    && FleetCommandRules.IsUnitInPendingPair(strategy, StrategyUnitKey.Text(StrategyRecordKind.Station, station.Id)))
                {
                    continue; // 7.5: never dematerialize a station while it is in a real pending battle
                }
                if (_failedDematerializations.TryGetValue(station.Id, out double retryAt) && now < retryAt)
                {
                    continue;
                }
                try
                {
                    DematerializeStation(game, strategy, station.Id, now);
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("STRAT station demat error record=S" + station.Id.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
                    RecordStationDematFailure(game, strategy, station, station.Id, now);
                }
                break;
            }
            for (int i = 0; i < plan.ToMaterialize.Count; i++)
            {
                StationRecord station = plan.ToMaterialize[i];
                if (_failedMaterializations.TryGetValue(station.Id, out FailedStation? failed))
                {
                    if (failed.Permanent)
                    {
                        // iceman-07 major (Goldfish major 2): permanent failures back off for
                        // PermanentRetrySimSeconds instead of blocking a rebuilt station forever.
                        if (now - failed.FailedAt < PermanentRetrySimSeconds) continue;
                        _failedMaterializations.Remove(station.Id);
                    }
                    else if (now - failed.FailedAt < TransientRetrySimSeconds) continue;
                }
                if (StartMaterialize(game, strategy, station.Id, maxR, now))
                {
                    break; // job started; load runs off-thread and commits in UpdateJobs
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT station pass error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public void UpdateJobs(GameRoot game, StrategyState strategy, double now, IReadOnlyList<WorldVector2>? anchors = null)
    {
        DrainAbandoned();
        if (_matJob == null) return;
        AdvanceMatJob(game, strategy, _matJob.MaxR, now, blockWait: false, anchors);
    }

    public void FlushJobs(GameRoot game, StrategyState strategy, IReadOnlyList<WorldVector2>? anchors = null)
    {
        DrainAbandoned();
        if (_dematJob != null)
        {
            int id = _dematJob.Id;
            AdvanceDematJob(game, strategy, id, _dematJob.StartedTs);
        }
        if (_matJob != null)
        {
            double now = game.Sim != null ? game.Sim.LogicalTime.Seconds : 0.0;
            // Bugfix (reviewer 7.6 minor): pass anchors so the in-flight station materialization is
            // cancelled on save/Bind when the anchor already left the 35 km zone.
            AdvanceMatJob(game, strategy, _matJob.MaxR, now, blockWait: true, anchors);
        }
    }

    private void AbandonMatJob()
    {
        StationMatJob? job = _matJob;
        _matJob = null;
        Task<Ship>? task = job?.LoadTask;
        if (task == null) return;
        if (task.IsCompleted)
        {
            DisposeAbandoned(task, job!.Id);
        }
        else
        {
            // Never block Reset/save on an in-flight load: its ship is disposed on the main thread once it completes.
            _abandonedLoads.Add(task);
        }
    }

    private void DrainAbandoned()
    {
        for (int i = _abandonedLoads.Count - 1; i >= 0; i--)
        {
            Task<Ship> task = _abandonedLoads[i];
            if (!task.IsCompleted) continue;
            _abandonedLoads.RemoveAt(i);
            DisposeAbandoned(task, 0);
        }
    }

    private static void DisposeAbandoned(Task<Ship> task, int stationId)
    {
        try
        {
            if (task.IsCompletedSuccessfully)
            {
                DisposeShip(task.Result);
            }
            else if (task.IsFaulted)
            {
                task.Exception?.GetBaseException();
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT station job abandon error record=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void DisposeShip(Ship? ship)
    {
        if (ship == null) return;
        try { ship.Dispose(); } catch { }
    }

    private static void RemoveOrDisposeShip(GameRoot game, Ship? ship)
    {
        if (ship == null) return;
        try
        {
            if (game.Sim != null && ship.ExistsInSim(game.Sim))
            {
                game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                return;
            }
        }
        catch
        {
            // fall through to Dispose
        }
        DisposeShip(ship);
    }

    private static float NearestAnchorDistance(WorldVector2 position, IReadOnlyList<WorldVector2> anchors)
    {
        float best = float.MaxValue;
        for (int i = 0; i < anchors.Count; i++)
        {
            float distance = position.DistanceTo(anchors[i]);
            if (distance < best) best = distance;
        }
        return best;
    }

    private bool StartMaterialize(GameRoot game, StrategyState strategy, int stationId, float maxR, double now)
    {
        if (_matJob != null)
        {
            return true; // one station job at a time
        }
        StationRecord? record = FindStation(strategy, stationId);
        if (record == null)
        {
            HandleMaterializeFailure(stationId, StrategyLifecycleRules.RecordMissingReason, now);
            return false;
        }
        if (record.DestroyedAtTick > 0 || record.Health <= 0f || record.IsMaterialized || _bindings.ContainsKey(stationId))
        {
            HandleMaterializeFailure(stationId, "record missing", now);
            return false;
        }
        string blueprintId;
        try
        {
            blueprintId = StationBlueprintCatalog.BlueprintFor(record.FactionId, record.Kind);
        }
        catch (Exception ex)
        {
            HandleMaterializeFailure(stationId, "blueprint missing: " + ex.Message, now);
            return false;
        }
        if (!GameApp.Rules.BuiltinShips.TryGetShip(new ID<BuiltinShipRules>(blueprintId), out BuiltinShipRules? rules))
        {
            HandleMaterializeFailure(stationId, "blueprint missing: " + blueprintId, now);
            return false;
        }
        if (GameApp.Rules.ShipAIs == null || !GameApp.Rules.ShipAIs.ContainsKey(new ID<ShipAIRules>("DefensePlatform")))
        {
            HandleMaterializeFailure(stationId, "ai missing: DefensePlatform", now);
            return false;
        }
        bool civilian = StationBlueprintCatalog.IsCivilian(record.Kind);
        int playerIndex = StrategyFactions.PlayerIndexFor(record.FactionId, civilian);
        Task<Ship> task;
        try
        {
            task = rules.File.LoadFullShipAsync(playerIndex, blueprintsOnly: false, centerOnZero: false, spawnWithCrew: true, initializeToMax: true, builtByPlayer: false, randSeed: (ulong)(uint)record.Id);
        }
        catch (Exception ex)
        {
            HandleMaterializeFailure(stationId, ex.GetType().Name + ": " + ex.Message, now);
            return false;
        }
        _matJob = new StationMatJob
        {
            Id = stationId,
            LoadTask = task,
            BlueprintId = blueprintId,
            MaxR = maxR,
            StartedTs = System.Diagnostics.Stopwatch.GetTimestamp()
        };
        return true;
    }

    private void AdvanceMatJob(GameRoot game, StrategyState strategy, float maxR, double now, bool blockWait, IReadOnlyList<WorldVector2>? anchors = null)
    {
        StationMatJob? job = _matJob;
        if (job == null) return;
        try
        {
            Task<Ship>? task = job.LoadTask;
            if (task == null)
            {
                _matJob = null;
                HandleMaterializeFailure(job.Id, "LoadFullShip returned null", now);
                return;
            }
            if (!task.IsCompleted)
            {
                if (!blockWait) return; // keep loading off-thread; main thread does nothing this frame
                try { task.Wait(SaveFlushWaitMs); } catch { /* fault observed via GetAwaiter below */ }
                if (!task.IsCompleted)
                {
                    _matJob = null;
                    _abandonedLoads.Add(task);
                    HandleMaterializeFailure(job.Id, "load timeout", now);
                    return;
                }
            }
            Ship? ship;
            try
            {
                ship = task.GetAwaiter().GetResult();
            }
            catch (Exception loadEx)
            {
                _matJob = null;
                Exception baseEx = loadEx.GetBaseException();
                // iceman-01 major: a transient IO error (disk/lock) must stay retryable, not become a
                // permanent "blueprint missing" failure that survives rebuild until reload.
                string loadReason = baseEx.GetType().Name + ": " + baseEx.Message;
                HandleMaterializeFailure(job.Id, loadReason, now);
                return;
            }
            if (ship == null)
            {
                _matJob = null;
                HandleMaterializeFailure(job.Id, "LoadFullShip returned null", now);
                return;
            }
            long loadDoneTs = System.Diagnostics.Stopwatch.GetTimestamp();
            StationRecord? live = FindStation(strategy, job.Id);
            if (live == null || live.DestroyedAtTick > 0 || live.Health <= 0f || live.IsMaterialized || _bindings.ContainsKey(job.Id))
            {
                DisposeShip(ship);
                _matJob = null;
                HandleMaterializeFailure(job.Id, StrategyLifecycleRules.RecordMissingReason, now);
                return;
            }
            // 7.6: cancel an in-flight station materialization when its pending pair broke by zone
            // (PendingBreaks) or every anchor left the 35 km station exit zone: never commit a
            // station the player already left / that must be force-dematerialized.
            bool breaking = StrategySim.IsUnitInPendingBreak(strategy, StrategyUnitKey.Text(StrategyRecordKind.Station, job.Id));
            bool outOfZone = anchors != null && anchors.Count > 0 && NearestAnchorDistance(live.Position, anchors) > StrategyConstants.StationDematerializeRadiusMeters;
            if (breaking || outOfZone)
            {
                DisposeShip(ship);
                _matJob = null;
                ModEntry.LogOnce("STRAT station materialize cancel record=S" + job.Id.ToString(CultureInfo.InvariantCulture)
                    + " reason=" + (breaking ? "pending-break" : "out-of-zone"));
                return;
            }
            try
            {
                FinishStation(game, live, ship, maxR);
            }
            catch (Exception finishEx)
            {
                RemoveOrDisposeShip(game, ship);
                _matJob = null;
                HandleMaterializeFailure(job.Id, finishEx.GetType().Name + ": " + finishEx.Message, now);
                return;
            }
            _bindings[job.Id] = new LiveStationBinding { Record = live, Ship = ship, LastHealth = live.Health };
            live.IsMaterialized = true;
            _failedMaterializations.Remove(job.Id);
            _failedDematerializations.Remove(job.Id);
            double totalMs = (loadDoneTs - job.StartedTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            double commitMs = (System.Diagnostics.Stopwatch.GetTimestamp() - loadDoneTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (StrategyRuntimeRules.FrameBudgetExceeded(commitMs, StrategyRuntimeRules.StationFrameBudgetMs, 1))
            {
                ModEntry.LogOnce("STRAT station commit slow record=S" + job.Id.ToString(CultureInfo.InvariantCulture) + " commitMs=" + commitMs.ToString("0.0", CultureInfo.InvariantCulture) + " budget=" + StrategyRuntimeRules.StationFrameBudgetMs.ToString("0.0", CultureInfo.InvariantCulture));
            }
            float bb = 0f;
            try { bb = (float)ship.WorldBoundingRadius; } catch { }
            ModEntry.Log("STRAT station materialize record=S" + job.Id.ToString(CultureInfo.InvariantCulture)
                + " kind=" + live.Kind
                + " faction=" + live.FactionId.ToString(CultureInfo.InvariantCulture)
                + " blueprint=" + job.BlueprintId
                + " hp=" + live.Health.ToString("0.000", CultureInfo.InvariantCulture)
                + " radius=" + bb.ToString("0", CultureInfo.InvariantCulture)
                + " ms=" + commitMs.ToString("0.0", CultureInfo.InvariantCulture)
                + " loadMs=" + totalMs.ToString("0", CultureInfo.InvariantCulture));
            _matJob = null;
        }
        catch (Exception ex)
        {
            _matJob = null;
            HandleMaterializeFailure(job.Id, ex.GetType().Name + ": " + ex.Message, now);
        }
    }

    private bool HandleMaterializeFailure(int stationId, string failReason, double now)
    {
        if (!StrategyLifecycleRules.ShouldRecordFailure(failReason))
        {
            _failedMaterializations.Remove(stationId);
            return true;
        }
        bool permanent = StrategyLifecycleRules.IsPermanentMaterializeFailure(failReason);
        _failedMaterializations[stationId] = new FailedStation { FailedAt = now, Reason = failReason, Permanent = permanent };
        if (permanent)
        {
            ModEntry.LogOnce("STRAT station materialize failed permanent record=S" + stationId.ToString(CultureInfo.InvariantCulture) + " " + failReason);
        }
        return !permanent;
    }

    private void DematerializeStation(GameRoot game, StrategyState strategy, int stationId, double now)
    {
        if (_dematJob != null) return;
        if (!_bindings.ContainsKey(stationId))
        {
            StationRecord? record = FindStation(strategy, stationId);
            if (record != null && record.IsMaterialized)
            {
                // Bugfix (iceman-03 minor): a stale materialized flag without a live binding is still a
                // state mutation: notify the owner (LiveRevision/hash) and drop stale failure backoff.
                record.IsMaterialized = false;
                _failedMaterializations.Remove(stationId);
                _failedDematerializations.Remove(stationId);
                _dematFailureCounts.Remove(stationId);
                OnRecordMutated?.Invoke();
            }
            return;
        }
        _dematJob = new StationDematJob { Id = stationId, StartedTs = System.Diagnostics.Stopwatch.GetTimestamp() };
        AdvanceDematJob(game, strategy, stationId, _dematJob.StartedTs);
    }

    private void AdvanceDematJob(GameRoot game, StrategyState strategy, int stationId, long startedTs)
    {
        StationDematJob? job = _dematJob;
        if (job == null || job.Id != stationId)
        {
            return;
        }
        if (!_bindings.TryGetValue(stationId, out LiveStationBinding? binding))
        {
            _dematJob = null;
            return;
        }
        StationRecord record = binding.Record;
        Ship ship = binding.Ship;
        double now = 0.0;
        try
        {
            now = game.Sim != null ? game.Sim.LogicalTime.Seconds : 0.0;
            float hp = StrategyAdapter.CaptureStationHealth(ship);
            if (float.IsFinite(hp) && hp > 0f && record.Health != hp)
            {
                record.Health = hp;
                OnRecordMutated?.Invoke();
            }
            try { BoostManager.PrepareForSnapshot(ship, now); } catch (Exception boostEx) { ModEntry.LogOnce("STRAT station demat boost error record=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + boostEx.GetType().Name + ": " + boostEx.Message); }
            game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
            Unbind(stationId, removeShip: false, game.Sim);
            record.IsMaterialized = false;
            _failedMaterializations.Remove(stationId);
            _failedDematerializations.Remove(stationId);
            _dematFailureCounts.Remove(stationId);
            OnRecordMutated?.Invoke();
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - startedTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            ModEntry.Log("STRAT station dematerialize record=S" + stationId.ToString(CultureInfo.InvariantCulture)
                + " hp=" + record.Health.ToString("0.000", CultureInfo.InvariantCulture)
                + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            bool stillAlive = false;
            bool junkExists = false;
            try
            {
                bool exists = ship != null && !ship.IsDisposed && ship.ExistsInSim(game.Sim);
                if (exists)
                {
                    junkExists = SafeIsJunk(ship!);
                    stillAlive = !junkExists;
                }
            }
            catch
            {
                stillAlive = false;
                junkExists = false;
            }
            if (stillAlive)
            {
                ModEntry.LogOnce("STRAT station demat error record=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
                RecordStationDematFailure(game, strategy, record, stationId, now);
            }
            else if (junkExists)
            {
                // iceman-07 minor: a station ship that became junk during a failed demat is a dead wreck;
                // mark the record destroyed, strip the station tag and link the Core wreck (SyncLive path).
                WorldModel? world = (game.Mode as GlobalWarGameModeManager)?.State?.World;
                MarkStationDestroyedSafe(strategy, world, record, stationId, "demat junk", ship);
                OnRecordMutated?.Invoke();
                StripStationTags(ship!);
                int wreckId = LinkStationWreckTag(strategy, stationId, ship!);
                Unbind(stationId, removeShip: false, game.Sim);
                record.IsMaterialized = false;
                _failedDematerializations.Remove(stationId);
                _failedMaterializations.Remove(stationId);
                _dematFailureCounts.Remove(stationId);
                OnRecordMutated?.Invoke();
                ModEntry.LogOnce("STRAT station demat junk record=S" + stationId.ToString(CultureInfo.InvariantCulture)
                    + (wreckId > 0 ? " wreck=" + wreckId.ToString(CultureInfo.InvariantCulture) : "")
                    + " " + ex.GetType().Name + ": " + ex.Message);
            }
            else
            {
                // The attempt already removed the ship; never mark a healthy record destroyed for it.
                Unbind(stationId, removeShip: false, game.Sim);
                record.IsMaterialized = false;
                _failedDematerializations.Remove(stationId);
                _failedMaterializations.Remove(stationId);
                _dematFailureCounts.Remove(stationId);
                OnRecordMutated?.Invoke();
                ModEntry.LogOnce("STRAT station demat removed record=S" + stationId.ToString(CultureInfo.InvariantCulture) + " " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        finally
        {
            // 7.5.1: always clear the one-shot job so a failed demat retries after backoff instead of sticking.
            _dematJob = null;
        }
    }

    /// <summary>7.6 bughunt (iceman-10 major): consecutive station demat failures for a breaking pair
    /// fail closed after BreakingDematMaxAttempts: drop the binding/health sync and mark the record
    /// dematerialized so Core closes the broken pair and the abstract layer takes over.</summary>
    private void RecordStationDematFailure(GameRoot game, StrategyState strategy, StationRecord record, int stationId, double now)
    {
        _failedDematerializations[stationId] = now + TransientRetrySimSeconds;
        // 7.7-prep (05-B2): same streak/backoff/fail-closed rules as fleets.
        int count = StrategyRuntimeRules.NextDematFailureCount(_dematFailureCounts.TryGetValue(stationId, out int previous) ? previous : 0);
        _dematFailureCounts[stationId] = count;
        bool breaking = StrategySim.IsUnitInPendingBreak(strategy, StrategyUnitKey.Text(StrategyRecordKind.Station, stationId));
        if (!StrategyRuntimeRules.ShouldFailClosedBreakingDemat(count, breaking, StrategyRuntimeRules.BreakingDematMaxAttempts))
        {
            if (!breaking)
            {
                _dematFailureCounts.Remove(stationId);
            }
            return;
        }
        // 7.7-prep (05-B1): capture live station HP before Unbind, like the normal demat path.
        try
        {
            Ship? live = _bindings.TryGetValue(stationId, out LiveStationBinding? binding) ? binding.Ship : null;
            if (live != null && !live.IsDisposed && live.ExistsInSim(game.Sim) && !SafeIsJunk(live))
            {
                float hp = StrategyAdapter.CaptureStationHealth(live);
                if (float.IsFinite(hp) && hp >= 0f && hp <= 1f)
                {
                    record.Health = hp;
                    OnRecordMutated?.Invoke();
                }
            }
        }
        catch (Exception ex) { ModEntry.LogOnce("STRAT station demat fail-closed health error record=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message); }
        try { Unbind(stationId, removeShip: true, game.Sim); }
        catch (Exception ex) { ModEntry.LogOnce("STRAT station demat fail-closed unbind error record=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message); }
        record.IsMaterialized = false;
        _failedDematerializations.Remove(stationId);
        _failedMaterializations.Remove(stationId);
        _dematFailureCounts.Remove(stationId);
        OnRecordMutated?.Invoke();
        ModEntry.LogOnce("STRAT station demat fail-closed record=S" + stationId.ToString(CultureInfo.InvariantCulture) + " attempts=" + count.ToString(CultureInfo.InvariantCulture));
    }

    private void Unbind(int stationId, bool removeShip, SimRoot? sim)
    {
        if (_bindings.TryGetValue(stationId, out LiveStationBinding? binding))
        {
            if (removeShip)
            {
                try
                {
                    Ship ship = binding.Ship;
                    if (sim != null && ship != null && ship.ExistsInSim(sim))
                    {
                        try
                        {
                            double now = sim.LogicalTime.Seconds;
                            BoostManager.PrepareForSnapshot(ship, now);
                        }
                        catch (Exception boostEx)
                        {
                            ModEntry.LogOnce("STRAT station unbind boost error record=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + boostEx.GetType().Name + ": " + boostEx.Message);
                        }
                        sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("STRAT station unbind remove error record=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            binding.Record.IsMaterialized = false;
            _bindings.Remove(stationId);
        }
    }

    private void FinishStation(GameRoot game, StationRecord record, Ship ship, float maxR)
    {
        if (GameApp.Rules.ShipAIs == null || !GameApp.Rules.ShipAIs.TryGetValue(new ID<ShipAIRules>("DefensePlatform"), out ShipAIRules? aiRules))
        {
            throw new InvalidOperationException("ai missing: DefensePlatform");
        }
        // Faction may have changed (abstract capture/capitulation) while the blueprint loaded off-thread.
        ship.Metadata.PlayerIndex = StrategyFactions.PlayerIndexFor(record.FactionId, StationBlueprintCatalog.IsCivilian(record.Kind));
        StrategyAdapter.SyncStationOwner(ship, record);
        StrategyAdapter.ApplyStationHealth(ship, record.Health);
        // Bugfix (iceman-03 minor): dispose the replaced AI like AttachFleetAi does; Ship.AI setter
        // only detaches, so repeated materialize/dematerialize cycles would leak modules.
        ShipAI? oldAi = ship.AI;
        if (oldAi != null)
        {
            ship.AI = null;
            try { oldAi.Dispose(); } catch { }
        }
        ship.AI = new ShipAI(aiRules);

        float heatSafeRadius = CombatRules.SunHeatMaxRangeMeters + (float)ship.WorldBoundingRadius + 500f;
        Vector2 spawnPos = new Vector2(record.Position.X, record.Position.Y);
        for (int iter = 0; iter < 6; iter++)
        {
            Vector2 next = StrategyAdapter.EnsureOutsideSunHeat(spawnPos, heatSafeRadius);
            next = StrategyAdapter.AvoidAsteroidOverlap(game.Sim, ship, next);
            if (maxR > 0f)
            {
                WorldVector2 clamped = StrategyInitializer.ClampToDisk(new WorldVector2(next.X, next.Y), maxR);
                next = new Vector2(clamped.X, clamped.Y);
            }
            Vector2 heatCheck = StrategyAdapter.EnsureOutsideSunHeat(next, heatSafeRadius);
            float hx = heatCheck.X - next.X;
            float hy = heatCheck.Y - next.Y;
            if (hx * hx + hy * hy < 0.0001f)
            {
                spawnPos = next;
                break;
            }
            spawnPos = next;
        }
        spawnPos = StrategyAdapter.EnsureOutsideSunHeat(spawnPos, heatSafeRadius);
        if (maxR > 0f)
        {
            WorldVector2 finalClamped = StrategyInitializer.ClampToDisk(new WorldVector2(spawnPos.X, spawnPos.Y), maxR);
            spawnPos = new Vector2(finalClamped.X, finalClamped.Y);
            Vector2 finalHeat = StrategyAdapter.EnsureOutsideSunHeat(spawnPos, heatSafeRadius);
            if (finalHeat.X != spawnPos.X || finalHeat.Y != spawnPos.Y)
            {
                spawnPos = finalHeat;
            }
        }
        ship.WorldCenter = spawnPos;
        ship.Tags ??= new HashSet<ID<SimObjectSpawner>>();
        ship.Tags.Add(new ID<SimObjectSpawner>(StrategyAdapter.StationTagFor(record.Id)));
        game.Sim.Ships.Add(ship, giveDefaultCommand: false, reseedShipRand: false);
        game.Sim.Ships.RefreshShipPosition(ship);
        try { ship.Commands.RefreshCanExecuteCommands(); } catch (Exception ex) { ModEntry.LogOnce("STRAT station commands refresh error: " + ex.GetType().Name + ": " + ex.Message); }
        WorldVector2 finalPos = new WorldVector2(spawnPos.X, spawnPos.Y);
        if (record.Position.X != finalPos.X || record.Position.Y != finalPos.Y)
        {
            record.Position = finalPos;
            OnRecordMutated?.Invoke();
        }
    }

    /// <summary>
    /// 8.7: tags a physical station junk with globalwar.wreck.&lt;id&gt; for the newest Core WreckRecord
    /// of this station and logs WRECK. Returns the wreck id (0 when the record has no wreck).
    /// </summary>
    private static int LinkStationWreckTag(StrategyState strategy, int stationId, Ship ship)
    {
        try
        {
            List<WreckRecord>? wrecks = strategy?.Wrecks;
            if (wrecks == null || wrecks.Count == 0 || ship == null) return 0;
            ship.Tags ??= new HashSet<ID<SimObjectSpawner>>();
            WreckRecord? best = null;
            for (int i = 0; i < wrecks.Count; i++)
            {
                WreckRecord? w = wrecks[i];
                if (w != null && w.Kind == WreckKind.Station && w.SourceId == stationId && (best == null || w.Id > best.Id))
                {
                    best = w;
                }
            }
            if (best == null) return 0;
            ship.Tags.Add(new ID<SimObjectSpawner>(WreckRules.TagFor(best.Id)));
            ModEntry.Log("WRECK station physical record=S" + stationId.ToString(CultureInfo.InvariantCulture)
                + " wreck=" + best.Id.ToString(CultureInfo.InvariantCulture)
                + " tick=" + strategy!.Tick.ToString(CultureInfo.InvariantCulture));
            return best.Id;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WRECK tag error record=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
            return 0;
        }
    }

    internal static bool HasStationTag(Ship ship)
    {
        try
        {
            if (ship.Tags == null || ship.Tags.Count == 0) return false;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (StrategyAdapter.TryParseStationTag(tag.ToString(), out _)) return true;
            }
        }
        catch
        {
            // Disposed ships have no usable tags.
        }
        return false;
    }

    private static void StripStationTags(Ship ship)
    {
        try
        {
            if (ship?.Tags == null || ship.Tags.Count == 0) return;
            List<ID<SimObjectSpawner>>? remove = null;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (StrategyAdapter.TryParseStationTag(tag.ToString(), out _))
                {
                    remove ??= new List<ID<SimObjectSpawner>>();
                    remove.Add(tag);
                }
            }
            if (remove != null)
            {
                for (int i = 0; i < remove.Count; i++) ship.Tags.Remove(remove[i]);
            }
        }
        catch
        {
            // ignore disposed
        }
    }

    private static void MarkStationDestroyedSafe(StrategyState strategy, WorldModel? world, StationRecord record, int stationId, string context, Ship? ship)
    {
        if (record == null || record.DestroyedAtTick > 0)
        {
            return;
        }
        try
        {
            if (world != null)
            {
                // 7.5: real damage attribution first (who actually dealt the last hit), pending-pair /
                // explicit-attacker heuristic only as a fallback.
                int byFaction = -1;
                int sourcePlayer = DamageAttribution.LastSourcePlayer(ship);
                if (sourcePlayer >= 0)
                {
                    int team = StrategyFactions.TeamForPlayerIndex(sourcePlayer);
                    if (team >= 0 && team != record.FactionId
                        && GlobalWar.Core.Factions.FactionModel.IsKnown(team)
                        && GlobalWar.Core.Factions.FactionModel.BaseHostile(team, record.FactionId))
                    {
                        byFaction = team;
                    }
                }
                if (byFaction < 0)
                {
                    byFaction = StrategySim.GetStationAttackerFaction(strategy, stationId);
                }
                StrategySim.MarkStationDestroyedByShip(strategy, world, record, byFaction, strategy.Tick);
                return;
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT station " + context + " mark error record=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
        // Fail-closed: the ship is gone/wrecked, so the record must never stay alive (the planner would spawn a duplicate).
        if (world == null)
        {
            ModEntry.LogOnce("STRAT station " + context + " mark skipped: world missing record=S" + stationId.ToString(CultureInfo.InvariantCulture));
        }
        record.Health = 0f;
        record.IsMaterialized = false;
        if (record.DestroyedAtTick <= 0)
        {
            record.DestroyedAtTick = strategy.Tick > 0 ? strategy.Tick : 1;
        }
        // 7.5.1: fail-closed destruction must not leave an orphan S<id> pending pair behind.
        try { StrategySim.RemovePendingPairsForStation(strategy, stationId); } catch { }
    }

    private static StationRecord? FindStation(StrategyState strategy, int stationId)
    {
        for (int i = 0; i < strategy.Stations.Count; i++)
        {
            StationRecord station = strategy.Stations[i];
            if (station != null && station.Id == stationId)
            {
                return station;
            }
        }
        return null;
    }

    private static bool SafeIsJunk(Ship ship)
    {
        try
        {
            return ship.IsJunk;
        }
        catch
        {
            return false;
        }
    }
}
