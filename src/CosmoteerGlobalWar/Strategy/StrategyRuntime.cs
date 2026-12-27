using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Halfling.Geometry;

namespace GlobalWar;

/// <summary>
/// Orchestrates the stage 5 strategic layer on the main thread: fixed 1 s model ticks on sim time,
/// materialization/dematerialization near the player (30 km enter / 35 km exit, budget 200 real ships),
/// adoption of tagged ships after load, death sync, and the main-thread cached StateJson used by the
/// background save thread. Disabled in multiplayer (stage 13 syncs it via StrategyProtocol).
/// </summary>
internal sealed class StrategyRuntime
{
    public const float StateRetentionMeters = 100_000f;
    // Plan 006 §3.6: if StateJson exceeds 4 MB - lower the limit. Base state JSON is ~1.76 MB,
    // so a 2 MB StateBytes budget keeps the whole StateJson <= ~3.8 MB.
    public const int StateBytesBudgetBytes = 2_000_000;
    private const double PassIntervalSimSeconds = 0.25;
    private const double TransientRetrySimSeconds = 5.0;
    private const string DeadMappingReason = "dead mapping";

    private struct FailedMaterialization
    {
        public double FailedAt;
        public string Reason;
        public bool Permanent;
    }

    /// <summary>Reverse link from a live materialized ship to its strategic record and owning unit.</summary>
    private sealed class LiveRecordBinding
    {
        public int ShipRecordId;
        public ShipRecord? Record;
        public FleetRecord? Fleet;
        public ConvoyRecord? Convoy;
        public bool IsLead;
    }

    private readonly Dictionary<int, Ship> _shipsByRecordId = new Dictionary<int, Ship>();
    private readonly Dictionary<int, LiveRecordBinding> _bindings = new Dictionary<int, LiveRecordBinding>();
    private readonly Dictionary<long, double> _failedDematerializations = new Dictionary<long, double>();
    private readonly List<WorldVector2> _anchors = new List<WorldVector2>();
    private readonly Dictionary<long, FailedMaterialization> _failedMaterializations = new Dictionary<long, FailedMaterialization>();
    private string _cachedStateJson = "";
    private GameRoot? _gameRef;
    private bool _initialized;
    private bool _disabledLogged;
    private bool _skipLogged;
    private bool _mpContractLogged;
    private bool _blueprintsChecked;
    private bool _roundtripChecked;
    private long _lastLoggedEventId;
    private bool _forceFirstPass = true;
    private double _lastTickTime = -1.0;
    private double _tickAccumulator;
    private double _lastPassSimTime = -1.0;
    private double _lastPruneSimTime = -1.0;
    private int _tickLogs;

    public string CachedStateJson => _cachedStateJson;

    public IReadOnlyDictionary<int, Ship> MaterializedShips => _shipsByRecordId;

    public void Bind(GlobalWarSaveState state)
    {
        ResetRuntimeState();
        RebuildCache(state);
    }

    private void ResetRuntimeState()
    {
        _shipsByRecordId.Clear();
        _bindings.Clear();
        _failedMaterializations.Clear();
        _failedDematerializations.Clear();
        _anchors.Clear();
        _tickAccumulator = 0.0;
        _lastTickTime = -1.0;
        _lastPassSimTime = -1.0;
        _lastPruneSimTime = -1.0;
        _forceFirstPass = true;
        _tickLogs = 0;
        _lastLoggedEventId = 0;
        _roundtripChecked = false;
        _initialized = false;
    }

    public void OnGameStarting(GameRoot game, GlobalWarSaveState state, bool loaded)
    {
        _gameRef = game;
        ResetRuntimeState();
        // Events already present in a loaded state were logged before the save; only log new ones.
        if (state.Strategy != null)
        {
            for (int i = 0; i < state.Strategy.Events.Count; i++)
            {
                if (state.Strategy.Events[i].Id > _lastLoggedEventId)
                {
                    _lastLoggedEventId = state.Strategy.Events[i].Id;
                }
            }
        }
        _initialized = true;
        if (state.Strategy == null || state.World == null || game == null || game.Sim == null)
        {
            RebuildCache(state);
            return;
        }
        if (game.NetManager != null && game.NetManager.IsMultiplayer)
        {
            LogDisabledOnce();
            if (!_mpContractLogged)
            {
                _mpContractLogged = true;
                ModEntry.Log("STRAT mp contract only");
            }
            RebuildCache(state);
            return;
        }
        if (!state.WorldSpawned)
        {
            if (!_skipLogged)
            {
                _skipLogged = true;
                ModEntry.Log("STRAT skipped reason=no-world");
            }
            RebuildCache(state);
            return;
        }
        if (!_blueprintsChecked)
        {
            _blueprintsChecked = true;
            (int ok, int missing) = StrategyAdapter.VerifyBlueprints();
            ModEntry.Log("STRAT blueprints ok=" + ok.ToString(CultureInfo.InvariantCulture) + " missing=" + missing.ToString(CultureInfo.InvariantCulture));
        }
        // Adopt tagged ships whenever they are already present in the sim (load, world re-entry,
        // or runtime recreation without the loaded flag); AdoptExisting is idempotent via tags.
        if (loaded || SimHasStrategyTags(game))
        {
            AdoptExisting(game, state.Strategy, state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction);
        }
        RebuildCache(state);
    }

    public void Update(GameRoot game, GlobalWarSaveState state)
    {
        if (game == null || game.Sim == null || state.Strategy == null || state.World == null)
        {
            return;
        }
        _gameRef = game;
        if (game.NetManager != null && game.NetManager.IsMultiplayer)
        {
            LogDisabledOnce();
            return;
        }
        if (!_initialized)
        {
            OnGameStarting(game, state, loaded: true);
        }
        if (!state.WorldSpawned || !_initialized)
        {
            return;
        }
        CollectAnchors(game, state);
        StrategyState strategy = state.Strategy;
        double now = game.Sim.LogicalTime.Seconds;
        if (_lastTickTime < 0 || now < _lastTickTime)
        {
            _lastTickTime = now;
            _lastPassSimTime = -1.0;
            _lastPruneSimTime = -1.0;
            _tickAccumulator = 0.0;
            // Failed keys store absolute sim times: after a time rewind they would block retries
            // until the clock catches up, so drop them (new game/load clears them there too).
            _failedMaterializations.Clear();
            _failedDematerializations.Clear();
        }
        double dt = Math.Min(Math.Max(0.0, now - _lastTickTime), 60.0);
        _lastTickTime = now;
        _tickAccumulator += dt;
        // Live materialized ships drift independently of the strategic record: sync positions every
        // frame so planner/prune/retention and autopilot contacts see current fleet positions.
        SyncLivePositions(state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction);
        int ticks = 0;
        var ctx = new StrategyTickContext { World = state.World, PlayerAnchors = _anchors };
        while (_tickAccumulator >= 1.0 && ticks < 60)
        {
            _tickAccumulator -= 1.0;
            StrategySim.Tick(strategy, ctx);
            ticks++;
            LogTick(strategy);
        }
        if (_tickAccumulator > 60.0)
        {
            _tickAccumulator = 0.0;
        }
        SyncRegistry(game, state, strategy);
        // Pass scheduling uses logical time so pause freezes materialization passes; at x2/x4 the
        // interval is still 0.25 sim-seconds but at most one pass runs per frame.
        if (_forceFirstPass || _lastPassSimTime < 0 || now - _lastPassSimTime >= PassIntervalSimSeconds)
        {
            _lastPassSimTime = now;
            _forceFirstPass = false;
            RunPass(game, state, strategy, now);
        }
        // Cache rebuild (~40 ms) happens on the main thread right before a save (TrySaveAsAsync prefix),
        // not every tick, so hot paths never hitch.
    }

    public void RebuildCache(GlobalWarSaveState state)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        string serialized;
        try
        {
            // Live (pinned) ships carry no StateBytes while materialized: refresh their summaries so the
            // saved StateJson never keeps stale HP/crew/cargo from the moment of materialization.
            float maxR = state.World != null ? state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction : 0f;
            RefreshLiveSummaries(maxR);
            serialized = GlobalWarStateCodec.Serialize(state);
        }
        catch (Exception ex)
        {
            // Fail loudly, but keep the last valid snapshot in memory: a background save started after
            // this failure must not silently write an empty StateJson over the player's save.
            ModEntry.Log("STRAT cache error: " + ex.GetType().Name + ": " + ex.Message);
            throw;
        }
        _cachedStateJson = serialized;
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        ModEntry.Log("STRAT cache bytes=" + _cachedStateJson.Length.ToString(CultureInfo.InvariantCulture)
            + " ms=" + ms.ToString("0.00", CultureInfo.InvariantCulture));
    }

    /// <summary>Re-reads live ship state into ShipRecord summaries (used before serializing StateJson).</summary>
    private void RefreshLiveSummaries(float maxR)
    {
        if (_bindings.Count == 0 || _gameRef == null || _gameRef.Sim == null || maxR <= 0f)
        {
            return;
        }
        foreach (KeyValuePair<int, LiveRecordBinding> kv in _bindings)
        {
            LiveRecordBinding binding = kv.Value;
            if (binding.Record == null)
            {
                continue;
            }
            if (!_shipsByRecordId.TryGetValue(kv.Key, out Ship? ship) || ship == null)
            {
                continue;
            }
            try
            {
                if (ship.IsDisposed || !ship.ExistsInSim(_gameRef.Sim) || IsJunkShip(ship))
                {
                    continue;
                }
                StrategyAdapter.CaptureSummary(ship, binding.Record);
                // CaptureSummary writes the raw ship position: the save validator requires positions
                // within 0.9R while the world wall is 1.0R, so clamp like SyncLivePositions does.
                binding.Record.Position = StrategyInitializer.ClampToDisk(binding.Record.Position, maxR);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT summary error ship=" + kv.Key.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private void LogDisabledOnce()
    {
        if (!_disabledLogged)
        {
            _disabledLogged = true;
            ModEntry.Log("STRAT disabled reason=multiplayer");
        }
    }

    private void LogTick(StrategyState strategy)
    {
        _tickLogs++;
        if (_tickLogs <= 10 || _tickLogs % 30 == 0)
        {
            ModEntry.Log("STRAT tick t=" + strategy.Tick.ToString(CultureInfo.InvariantCulture)
                + " fleets=" + strategy.Fleets.Count.ToString(CultureInfo.InvariantCulture)
                + " convoys=" + strategy.Convoys.Count.ToString(CultureInfo.InvariantCulture)
                + " events=" + strategy.Events.Count.ToString(CultureInfo.InvariantCulture));
        }
        for (int i = 0; i < strategy.Events.Count; i++)
        {
            StrategyEvent ev = strategy.Events[i];
            if (ev.Id > _lastLoggedEventId)
            {
                _lastLoggedEventId = ev.Id;
                ModEntry.Log("STRAT event kind=" + ev.Kind + " tick=" + ev.Tick.ToString(CultureInfo.InvariantCulture) + " " + ev.Summary);
            }
        }
    }

    private void CollectAnchors(GameRoot game, GlobalWarSaveState state)
    {
        // Shared rule with visibility and asteroid LOD: Observer = camera only; otherwise all live
        // local player ships (including DevShow's starter ship), camera fallback.
        WorldAnchors.Collect(game, state.PlayMode, _anchors);
    }

    private void RunPass(GameRoot game, GlobalWarSaveState state, StrategyState strategy, double now)
    {
        try
        {
            if (strategy.Fleets.Count == 0 && strategy.Convoys.Count == 0)
            {
                return;
            }
            float maxR = state.World!.RadiusMeters * StrategyInitializer.MaxPositionFraction;
            HashSet<long> pendingKeys = CollectPendingKeys(strategy);
            var records = new List<PlannerRecord>(strategy.Fleets.Count + strategy.Convoys.Count);
            var pinned = new HashSet<long>();
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                AddPlannerRecord(StrategyRecordKind.Fleet, strategy.Fleets[i].Id, strategy.Fleets[i].Position,
                    strategy.Fleets[i].Ships, strategy.Fleets[i].FactionId, pendingKeys, now, records, pinned);
            }
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                AddPlannerRecord(StrategyRecordKind.Convoy, strategy.Convoys[i].Id, strategy.Convoys[i].Position,
                    strategy.Convoys[i].Ships, strategy.Convoys[i].FactionId, pendingKeys, now, records, pinned);
            }
            MaterializationPlan plan = MaterializationPlanner.Plan(records, pinned, _anchors);
            // Half-live records (partial adopt/preflight) are rolled back to full snapshots first,
            // so nothing stays half-materialized near the player.
            DematerializeMixedRecords(game, strategy, maxR, now);
            for (int i = 0; i < plan.ToDematerialize.Count; i++)
            {
                PlannerRecord rec = plan.ToDematerialize[i];
                long dematKey = MaterializationPlanner.Key(rec.Kind, rec.Id);
                if (_failedDematerializations.TryGetValue(dematKey, out double retryAt) && now < retryAt)
                {
                    continue;
                }
                try
                {
                    DematerializeRecord(game, strategy, rec.Kind, rec.Id, maxR, now);
                }
                catch (Exception ex)
                {
                    // One broken record must not starve dematerialization of the others this pass.
                    _failedDematerializations[dematKey] = now + TransientRetrySimSeconds;
                    ModEntry.LogOnce("STRAT demat error record=" + RecordIdText(rec.Kind, rec.Id) + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            // One successful materialization per pass (whole record), but a failed candidate must not
            // starve the remaining retryable records: try the next one until one succeeds.
            for (int mi = 0; mi < plan.ToMaterialize.Count; mi++)
            {
                PlannerRecord rec = plan.ToMaterialize[mi];
                long key = MaterializationPlanner.Key(rec.Kind, rec.Id);
                if (_failedMaterializations.TryGetValue(key, out FailedMaterialization priorFailed) && priorFailed.Permanent)
                {
                    // A permanent failure (missing blueprint etc.) must not be retried every 0.25 s.
                    // Decode failures are cleared once before planning and get their single fallback.
                    continue;
                }
                bool ok;
                string failReason;
                try
                {
                    ok = MaterializeRecord(game, strategy, rec.Kind, rec.Id, maxR, out failReason);
                }
                catch (Exception ex)
                {
                    ok = false;
                    failReason = ex.GetType().Name + ": " + ex.Message;
                }
                if (ok)
                {
                    _failedMaterializations.Remove(key);
                    break;
                }
                if (failReason == DeadMappingReason)
                {
                    // The dead live ship was reported as lost; do not backoff, let the next pass
                    // run with the cleaned record.
                    _failedMaterializations.Remove(key);
                    break;
                }
                if (!StrategyLifecycleRules.ShouldRecordFailure(failReason))
                {
                    // Record vanished between planning and materialization (e.g. destroyed in the
                    // same pass): never keep a failed key for a record that no longer exists.
                    _failedMaterializations.Remove(key);
                    continue;
                }
                bool permanent = StrategyLifecycleRules.IsPermanentMaterializeFailure(failReason);
                _failedMaterializations[key] = new FailedMaterialization { FailedAt = now, Reason = failReason, Permanent = permanent };
                if (permanent)
                {
                    ModEntry.LogOnce("STRAT materialize failed permanent record=" + RecordIdText(rec.Kind, rec.Id) + " " + failReason);
                }
                else if (failReason == StrategyLifecycleRules.PartialRegistryReason)
                {
                    ModEntry.LogOnce("STRAT materialize partial registry record=" + RecordIdText(rec.Kind, rec.Id));
                }
            }
            if (_lastPruneSimTime < 0.0 || now - _lastPruneSimTime >= 1.0)
            {
                _lastPruneSimTime = now;
                PruneStateBytes(strategy);
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT pass error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private HashSet<long> CollectPendingKeys(StrategyState strategy)
    {
        var keys = new HashSet<long>();
        for (int i = 0; i < strategy.PendingPairs.Count; i++)
        {
            string pair = strategy.PendingPairs[i] ?? "";
            if (!StrategySim.TryParsePairKey(pair, out StrategyRecordKind kindA, out int idA, out StrategyRecordKind kindB, out int idB))
            {
                continue;
            }
            keys.Add(MaterializationPlanner.Key(kindA, idA));
            keys.Add(MaterializationPlanner.Key(kindB, idB));
        }
        return keys;
    }

    private void AddPlannerRecord(
        StrategyRecordKind kind,
        int id,
        WorldVector2 position,
        List<ShipRecord> ships,
        int factionId,
        HashSet<long> pendingKeys,
        double now,
        List<PlannerRecord> records,
        HashSet<long> pinned)
    {
        long key = MaterializationPlanner.Key(kind, id);
        bool inPending = pendingKeys.Contains(key);
        bool pinnedNow = StrategySim.IsPinned(ships);
        if (pinnedNow && !HasAnyLiveMapping(ships))
        {
            // Ghost pin: the record claims to be materialized but no live Ship exists behind it.
            ClearNonLivePins(ships);
            pinnedNow = false;
        }
        if (inPending && _failedMaterializations.TryGetValue(key, out FailedMaterialization failed) && failed.Permanent)
        {
            // A pending-pair side must not deadlock forever on broken snapshot bytes: fall back to
            // the blueprint ONCE (only when there were bytes / a decode failure). Other permanent
            // failures (missing blueprint) keep their failed key and are skipped in RunPass.
            bool decodeFailure = failed.Reason != null && failed.Reason.Contains("decode", StringComparison.Ordinal);
            if (decodeFailure || HasAnyStateBytes(ships))
            {
                ClearRecordStateBytes(ships);
                _failedMaterializations.Remove(key);
            }
        }
        if (!pinnedNow && _failedMaterializations.TryGetValue(key, out FailedMaterialization stillFailed) && stillFailed.Permanent)
        {
            // Permanent failure with no fallback left: keep the record out of the planner so its
            // ships do not consume budget of nearby valid records while RunPass would skip it.
            return;
        }
        if (!inPending && !pinnedNow && !CanRetryMaterialization(key, now))
        {
            return;
        }
        records.Add(new PlannerRecord
        {
            Kind = kind,
            Id = id,
            Position = position,
            ShipCount = ships.Count,
            IsCritical = factionId == StrategyFactions.CoalitionA,
            IsPendingPair = inPending
        });
        if (pinnedNow)
        {
            pinned.Add(key);
        }
    }

    private bool HasAnyLiveMapping(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            if (_shipsByRecordId.ContainsKey(ships[i].Id))
            {
                return true;
            }
        }
        return false;
    }

    private static void ClearRecordStateBytes(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ships[i].StateBytes = null;
            ships[i].StateBytesVersion = 0;
        }
    }

    private static bool HasAnyStateBytes(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            if (!string.IsNullOrEmpty(ships[i].StateBytes))
            {
                return true;
            }
        }
        return false;
    }

    private static bool SimHasStrategyTags(GameRoot game)
    {
        if (game.Sim == null)
        {
            return false;
        }
        foreach (Ship ship in game.Sim.Ships)
        {
            if (ship.Tags == null || ship.Tags.Count == 0)
            {
                continue;
            }
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (StrategyAdapter.TryParseTag(tag.ToString(), out _))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private bool CanRetryMaterialization(long key, double now)
    {
        if (!_failedMaterializations.TryGetValue(key, out FailedMaterialization failed))
        {
            return true;
        }
        if (failed.Permanent)
        {
            return false;
        }
        return now - failed.FailedAt >= TransientRetrySimSeconds;
    }

    private static string RecordIdText(StrategyRecordKind kind, int recordId)
    {
        return kind switch
        {
            StrategyRecordKind.Fleet => "F" + recordId.ToString(CultureInfo.InvariantCulture),
            StrategyRecordKind.Convoy => "C" + recordId.ToString(CultureInfo.InvariantCulture),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported strategy record kind: " + kind)
        };
    }

    private bool MaterializeRecord(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, out string failReason)
    {
        failReason = "";
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        List<ShipRecord>? ships = null;
        FleetRecord? fleetRec = null;
        ConvoyRecord? convoyRec = null;
        WorldVector2 basePos = default;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == recordId)
                {
                    fleetRec = strategy.Fleets[i];
                    ships = fleetRec.Ships;
                    basePos = fleetRec.Position;
                    break;
                }
            }
        }
        else if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == recordId)
                {
                    convoyRec = strategy.Convoys[i];
                    ships = convoyRec.Ships;
                    basePos = convoyRec.Position;
                    break;
                }
            }
        }
        else
        {
            failReason = "unsupported record kind " + (int)kind;
            return false;
        }
        if (ships == null)
        {
            failReason = StrategyLifecycleRules.RecordMissingReason;
            return false;
        }
        if (ships.Count == 0)
        {
            failReason = "empty record";
            return false;
        }
        // Whole-record preflight: collect dead live mappings first (do not mutate `ships` while
        // iterating), then report each dead ship as lost via NotifyShipLost after the loop. A dead
        // materialized ship must never be revived by a fresh blueprint spawn.
        int liveCount = 0;
        bool removedLead = false;
        List<int>? deadMappedIds = null;
        for (int i = 0; i < ships.Count; i++)
        {
            int id = ships[i].Id;
            if (!_shipsByRecordId.TryGetValue(id, out Ship? mapped))
            {
                continue;
            }
            bool mappedAlive = false;
            try
            {
                mappedAlive = mapped != null && !mapped.IsDisposed && mapped.ExistsInSim(game.Sim) && !IsJunkShip(mapped);
            }
            catch
            {
                mappedAlive = false;
            }
            if (mappedAlive)
            {
                liveCount++;
            }
            else
            {
                _shipsByRecordId.Remove(id);
                if (_bindings.TryGetValue(id, out LiveRecordBinding? deadBinding) && deadBinding != null && deadBinding.IsLead)
                {
                    removedLead = true;
                }
                _bindings.Remove(id);
                deadMappedIds ??= new List<int>();
                deadMappedIds.Add(id);
            }
        }
        if (removedLead)
        {
            // Same rule as SyncRegistry: if the lead binding died, promote a remaining live ship so
            // the unit position keeps following it.
            PromoteLead(fleetRec, convoyRec);
        }
        if (deadMappedIds != null)
        {
            deadMappedIds.Sort();
            for (int i = 0; i < deadMappedIds.Count; i++)
            {
                int deadId = deadMappedIds[i];
                StrategySim.NotifyShipLost(strategy, deadId, strategy.Tick, basePos);
                ModEntry.LogOnce("STRAT preflight lost record=" + RecordIdText(kind, recordId) + " ship=" + deadId.ToString(CultureInfo.InvariantCulture));
            }
            failReason = DeadMappingReason;
            return false;
        }
        MaterializeAction action = StrategyLifecycleRules.ClassifyMaterialize(liveCount, ships.Count);
        if (action == MaterializeAction.Partial)
        {
            failReason = StrategyLifecycleRules.PartialRegistryReason;
            return false;
        }
        if (action == MaterializeAction.Complete)
        {
            NormalizeLiveRecord(game, ships, fleetRec, convoyRec, maxR);
            ModEntry.LogOnce("STRAT materialize skip complete record=" + RecordIdText(kind, recordId));
            return true;
        }
        var spawned = new List<(ShipRecord Record, Ship Ship, bool Blueprint)>(ships.Count);
        int restored = 0;
        string firstError = "";
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord shipRecord = ships[i];
            if (_shipsByRecordId.ContainsKey(shipRecord.Id))
            {
                continue;
            }
            Vector2 pos = StrategyAdapter.FormationPosition(basePos, i, maxR);
            float oldHealth = shipRecord.HealthFraction;
            int oldCrew = shipRecord.Crew;
            bool hadBytes = !string.IsNullOrEmpty(shipRecord.StateBytes);
            Ship? ship = StrategyAdapter.CreateShip(game, shipRecord, pos, out string error, out bool wasRestored);
            if (ship == null)
            {
                firstError = error;
                break;
            }
            spawned.Add((shipRecord, ship, !hadBytes));
            if (wasRestored)
            {
                restored++;
                if (!_roundtripChecked)
                {
                    var probe = new ShipRecord { Id = shipRecord.Id };
                    StrategyAdapter.CaptureSummary(ship, probe);
                    bool ok = MathF.Abs(probe.HealthFraction - oldHealth) <= 0.02f && probe.Crew == oldCrew;
                    if (ok)
                    {
                        _roundtripChecked = true;
                        ModEntry.Log("STRAT roundtrip ok record=" + RecordIdText(kind, recordId)
                            + " ship=" + shipRecord.Id.ToString(CultureInfo.InvariantCulture)
                            + " hp=" + probe.HealthFraction.ToString("0.000", CultureInfo.InvariantCulture)
                            + " crew=" + probe.Crew.ToString(CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        ModEntry.LogOnce("STRAT roundtrip error record=" + RecordIdText(kind, recordId)
                            + " ship=" + shipRecord.Id.ToString(CultureInfo.InvariantCulture)
                            + " hp=" + probe.HealthFraction.ToString("0.000", CultureInfo.InvariantCulture) + "/" + oldHealth.ToString("0.000", CultureInfo.InvariantCulture)
                            + " crew=" + probe.Crew.ToString(CultureInfo.InvariantCulture) + "/" + oldCrew.ToString(CultureInfo.InvariantCulture));
                    }
                }
            }
        }
        if (firstError.Length > 0)
        {
            for (int i = 0; i < spawned.Count; i++)
            {
                Ship s = spawned[i].Ship;
                try
                {
                    if (s.ExistsInSim(game.Sim))
                    {
                        game.Sim.Ships.Remove(s, dispose: true, handleLostShip: false);
                    }
                }
                catch (Exception ex)
                {
                    // One broken rollback must not leave the remaining spawned ships behind.
                    ModEntry.LogOnce("STRAT materialize rollback error record=" + RecordIdText(kind, recordId)
                        + " ship=" + spawned[i].Record.Id.ToString(CultureInfo.InvariantCulture)
                        + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            ModEntry.LogOnce("STRAT materialize error record=" + RecordIdText(kind, recordId) + " " + firstError);
            failReason = firstError;
            return false;
        }
        for (int i = 0; i < spawned.Count; i++)
        {
            ShipRecord rec = spawned[i].Record;
            Ship ship = spawned[i].Ship;
            if (spawned[i].Blueprint)
            {
                // Blueprint spawn is a fresh full ship: sync the summary back so the record matches it.
                StrategyAdapter.CaptureSummary(ship, rec);
            }
            _shipsByRecordId[rec.Id] = ship;
            _bindings[rec.Id] = new LiveRecordBinding
            {
                ShipRecordId = rec.Id,
                Record = rec,
                Fleet = fleetRec,
                Convoy = convoyRec,
                IsLead = i == 0
            };
            rec.IsPinned = true;
            rec.Position = StrategyInitializer.ClampToDisk(new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y), maxR);
            // Live ship carries full state now; clearing the snapshot keeps StateJson small.
            // Reset the version unconditionally too: a record pruned earlier can have version > 0
            // with StateBytes already cleared.
            rec.StateBytes = null;
            rec.StateBytesVersion = 0;
        }
        _failedMaterializations.Remove(MaterializationPlanner.Key(kind, recordId));
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        string firstPlayer = spawned.Count > 0 ? spawned[0].Ship.Metadata.PlayerIndex.ToString(CultureInfo.InvariantCulture) : "?";
        ModEntry.Log("STRAT materialize record=" + RecordIdText(kind, recordId)
            + " ships=" + spawned.Count.ToString(CultureInfo.InvariantCulture)
            + " restored=" + restored.ToString(CultureInfo.InvariantCulture)
            + " player=" + firstPlayer
            + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
        return true;
    }

    /// <summary>Refresh positions of live materialized ships and their records/units (every frame).</summary>
    private void SyncLivePositions(float maxR)
    {
        if (_bindings.Count == 0)
        {
            return;
        }
        foreach (KeyValuePair<int, LiveRecordBinding> kv in _bindings)
        {
            LiveRecordBinding binding = kv.Value;
            if (binding.Record == null) continue;
            if (!_shipsByRecordId.TryGetValue(kv.Key, out Ship? ship) || ship == null) continue;
            WorldVector2 pos;
            try
            {
                if (ship.IsDisposed || IsJunkShip(ship)) continue;
                Vector2 c = ship.WorldCenter;
                pos = StrategyInitializer.ClampToDisk(new WorldVector2(c.X, c.Y), maxR);
            }
            catch
            {
                continue;
            }
            binding.Record.Position = pos;
            if (binding.IsLead)
            {
                if (binding.Fleet != null) binding.Fleet.Position = pos;
                else if (binding.Convoy != null) binding.Convoy.Position = pos;
            }
        }
    }

    /// <summary>All ships of the record are already live: normalize flags/positions and bindings.</summary>
    private void NormalizeLiveRecord(GameRoot game, List<ShipRecord> ships, FleetRecord? fleetRec, ConvoyRecord? convoyRec, float maxR)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord rec = ships[i];
            if (!_shipsByRecordId.TryGetValue(rec.Id, out Ship? ship) || ship == null)
            {
                continue;
            }
            rec.IsPinned = true;
            rec.StateBytes = null;
            rec.StateBytesVersion = 0;
            WorldVector2 pos;
            try
            {
                Vector2 c = ship.WorldCenter;
                pos = StrategyInitializer.ClampToDisk(new WorldVector2(c.X, c.Y), maxR);
            }
            catch
            {
                pos = rec.Position;
            }
            rec.Position = pos;
            _bindings[rec.Id] = new LiveRecordBinding
            {
                ShipRecordId = rec.Id,
                Record = rec,
                Fleet = fleetRec,
                Convoy = convoyRec,
                IsLead = i == 0
            };
            if (i == 0)
            {
                if (fleetRec != null) fleetRec.Position = pos;
                else if (convoyRec != null) convoyRec.Position = pos;
            }
        }
    }

    private void DematerializeRecord(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, double now)
    {
        long dematKey = MaterializationPlanner.Key(kind, recordId);
        List<ShipRecord>? ships = null;
        WorldVector2? unitPosition = null;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == recordId)
                {
                    ships = strategy.Fleets[i].Ships;
                    break;
                }
            }
        }
        else if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == recordId)
                {
                    ships = strategy.Convoys[i].Ships;
                    break;
                }
            }
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported strategy record kind: " + kind);
        }
        if (ships == null)
        {
            return;
        }
        int liveShips = 0;
        for (int i = 0; i < ships.Count; i++)
        {
            if (_shipsByRecordId.ContainsKey(ships[i].Id)) liveShips++;
        }
        if (liveShips > 0 && liveShips < ships.Count)
        {
            // Mixed live/snapshot registry (e.g. adopted partially after load): still encode the live
            // ships so every ship ends up with snapshot bytes, instead of leaving a half-live record.
            ModEntry.LogOnce("STRAT demat mixed record=" + RecordIdText(kind, recordId)
                + " live=" + liveShips.ToString(CultureInfo.InvariantCulture) + "/" + ships.Count.ToString(CultureInfo.InvariantCulture));
        }
        // Encode every live ship first: on any encode error the whole record stays materialized
        // (no partial state loss, no silent fresh blueprint spawn later).
        var encoded = new List<(ShipRecord Record, Ship Ship, string Bytes, int Raw)>();
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord record = ships[i];
            if (!_shipsByRecordId.TryGetValue(record.Id, out Ship? ship))
            {
                continue;
            }
            try
            {
                string encodedBytes = StrategyAdapter.EncodeShipState(ship, out int rawBytes);
                encoded.Add((record, ship, encodedBytes, rawBytes));
            }
            catch (Exception ex)
            {
                // Backoff: do not re-encode the same record every 0.25 s pass.
                _failedDematerializations[dematKey] = now + TransientRetrySimSeconds;
                ModEntry.LogOnce("STRAT capture error record=" + RecordIdText(kind, recordId) + " ship=" + record.Id + ": " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
        }
        if (encoded.Count == 0)
        {
            // No live ships left in this record (ghost registry): clear stale pin flags and
            // failure backoffs so the unit becomes tickable/materializable again.
            ClearNonLivePins(ships);
            _failedMaterializations.Remove(dematKey);
            _failedDematerializations.Remove(dematKey);
            return;
        }
        int removed = 0;
        long bytes = 0;
        long rawTotal = 0;
        for (int i = 0; i < encoded.Count; i++)
        {
            ShipRecord record = encoded[i].Record;
            Ship ship = encoded[i].Ship;
            record.StateBytes = encoded[i].Bytes;
            record.StateBytesVersion = 2;
            bytes += encoded[i].Bytes.Length;
            rawTotal += encoded[i].Raw;
            StrategyAdapter.CaptureSummary(ship, record);
            record.Position = StrategyInitializer.ClampToDisk(record.Position, maxR);
            if (unitPosition == null)
            {
                unitPosition = record.Position;
            }
            record.IsPinned = false;
            _shipsByRecordId.Remove(record.Id);
            _bindings.Remove(record.Id);
            if (ship.ExistsInSim(game.Sim))
            {
                game.Sim.Ships.Remove(ship, dispose: false, handleLostShip: false);
                removed++;
            }
        }
        ClearNonLivePins(ships);
        _failedMaterializations.Remove(dematKey);
        _failedDematerializations.Remove(dematKey);
        if (unitPosition.HasValue)
        {
            if (kind == StrategyRecordKind.Fleet)
            {
                for (int i = 0; i < strategy.Fleets.Count; i++)
                {
                    if (strategy.Fleets[i].Id == recordId)
                    {
                        strategy.Fleets[i].Position = unitPosition.Value;
                        break;
                    }
                }
            }
            else if (kind == StrategyRecordKind.Convoy)
            {
                for (int i = 0; i < strategy.Convoys.Count; i++)
                {
                    if (strategy.Convoys[i].Id == recordId)
                    {
                        strategy.Convoys[i].Position = unitPosition.Value;
                        break;
                    }
                }
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported strategy record kind: " + kind);
            }
        }
        if (removed > 0)
        {
            ModEntry.Log("STRAT dematerialize record=" + RecordIdText(kind, recordId)
                + " ships=" + removed.ToString(CultureInfo.InvariantCulture)
                + " bytes=" + bytes.ToString(CultureInfo.InvariantCulture)
                + " raw=" + rawTotal.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Clears IsPinned on ship records that have no live Ship behind them (snapshot-only or ghost).</summary>
    private void ClearNonLivePins(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord record = ships[i];
            if (!_shipsByRecordId.ContainsKey(record.Id))
            {
                record.IsPinned = false;
            }
        }
    }

    /// <summary>
    /// Half-live records (some ships live, some snapshot-only) cannot be materialized whole and would
    /// stay stuck near the player: dematerialize the live part so the record becomes a complete snapshot
    /// and can be rematerialized as a whole later.
    /// </summary>
    private void DematerializeMixedRecords(GameRoot game, StrategyState strategy, float maxR, double now)
    {
        if (_shipsByRecordId.Count == 0)
        {
            return;
        }
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            if (IsMixedRegistry(fleet.Ships))
            {
                DematerializeMixedUnit(game, strategy, StrategyRecordKind.Fleet, fleet.Id, maxR, now);
            }
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            if (IsMixedRegistry(convoy.Ships))
            {
                DematerializeMixedUnit(game, strategy, StrategyRecordKind.Convoy, convoy.Id, maxR, now);
            }
        }
    }

    private bool IsMixedRegistry(List<ShipRecord> ships)
    {
        int live = 0;
        for (int i = 0; i < ships.Count; i++)
        {
            if (_shipsByRecordId.ContainsKey(ships[i].Id))
            {
                live++;
            }
        }
        return live > 0 && live < ships.Count;
    }

    private void DematerializeMixedUnit(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, double now)
    {
        long key = MaterializationPlanner.Key(kind, recordId);
        if (_failedDematerializations.TryGetValue(key, out double retryAt) && now < retryAt)
        {
            return;
        }
        DematerializeRecord(game, strategy, kind, recordId, maxR, now);
    }

    private void AdoptExisting(GameRoot game, StrategyState strategy, float maxR)
    {
        var existing = new List<Ship>(game.Sim.Ships);
        var cleanup = new List<Ship>();
        int adopted = 0;
        foreach (Ship ship in existing)
        {
            if (ship.Tags == null || ship.Tags.Count == 0)
            {
                continue;
            }
            int shipRecordId = -1;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (StrategyAdapter.TryParseTag(tag.ToString(), out int parsed))
                {
                    shipRecordId = parsed;
                    break;
                }
            }
            if (shipRecordId < 0)
            {
                continue;
            }
            bool isJunk = IsJunkShip(ship);
            bool shipAlive;
            try
            {
                shipAlive = !ship.IsDisposed && ship.ExistsInSim(game.Sim);
            }
            catch
            {
                shipAlive = false;
            }
            ShipRecord? record = isJunk ? null : StrategyAdapter.FindShipRecord(strategy, shipRecordId, out _);
            bool recordFound = record != null;
            bool mappedSame = false;
            bool mappedAlive = false;
            if (_shipsByRecordId.TryGetValue(shipRecordId, out Ship? mapped))
            {
                if (ReferenceEquals(mapped, ship))
                {
                    mappedSame = true;
                }
                else
                {
                    try
                    {
                        mappedAlive = mapped != null && !mapped.IsDisposed && mapped.ExistsInSim(game.Sim) && !IsJunkShip(mapped);
                    }
                    catch
                    {
                        mappedAlive = false;
                    }
                }
            }
            AdoptDecision decision = StrategyLifecycleRules.ClassifyAdopt(
                isJunk: isJunk,
                hasOurTag: true,
                recordFound: recordFound,
                mappedSameShip: mappedSame,
                mappedAlive: mappedAlive,
                shipAlive: shipAlive);
            if (decision == AdoptDecision.StripTagAndKeep)
            {
                // A destroyed/reduced ship left as junk must survive as a world wreck, not be adopted
                // as a live strategic ship nor deleted as stale on the next load.
                StripOurTags(ship);
                continue;
            }
            if (decision == AdoptDecision.Skip)
            {
                continue;
            }
            if (decision == AdoptDecision.CleanupStale)
            {
                cleanup.Add(ship);
                continue;
            }
            if (record == null)
            {
                continue;
            }
            _shipsByRecordId[shipRecordId] = ship;
            record.IsPinned = true;
            // The live ship carries its full state: drop any snapshot bytes and sync the record position
            // so the planner/prune see the adopted ship where it actually is.
            record.StateBytes = null;
            record.StateBytesVersion = 0;
            FleetRecord? fleet = null;
            ConvoyRecord? convoy = null;
            StrategyRecordKind ownerKind = StrategyRecordKind.Fleet;
            int ownerId = 0;
            if (StrategyAdapter.TryFindOwnerKey(strategy, shipRecordId, out ownerKind, out ownerId))
            {
                TryFindUnit(strategy, ownerKind, ownerId, out fleet, out convoy);
            }
            try
            {
                Vector2 c = ship.WorldCenter;
                record.Position = StrategyInitializer.ClampToDisk(new WorldVector2(c.X, c.Y), maxR);
            }
            catch
            {
                // Keep the saved record position when the ship cannot be read.
            }
            bool isLead = !HasLeadBinding(fleet, convoy);
            _bindings[shipRecordId] = new LiveRecordBinding
            {
                ShipRecordId = shipRecordId,
                Record = record,
                Fleet = fleet,
                Convoy = convoy,
                IsLead = isLead
            };
            if (isLead)
            {
                if (fleet != null) fleet.Position = record.Position;
                else if (convoy != null) convoy.Position = record.Position;
            }
            adopted++;
        }
        // Lead ship is deterministic regardless of Sim.Ships enumeration order: ships[0] if live,
        // otherwise the smallest live ShipRecord.Id of the unit.
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            AssignUnitLead(strategy.Fleets[i].Ships, strategy.Fleets[i], null);
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            AssignUnitLead(strategy.Convoys[i].Ships, null, strategy.Convoys[i]);
        }
        int stale = 0;
        for (int i = 0; i < cleanup.Count; i++)
        {
            Ship ship = cleanup[i];
            if (!ship.ExistsInSim(game.Sim))
            {
                continue;
            }
            try
            {
                game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                stale++;
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT adopt cleanup error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        if (adopted > 0 || stale > 0)
        {
            ModEntry.Log("STRAT adopt tagged=" + adopted.ToString(CultureInfo.InvariantCulture) + " stale=" + stale.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static bool TryFindUnit(StrategyState strategy, StrategyRecordKind kind, int id, out FleetRecord? fleet, out ConvoyRecord? convoy)
    {
        fleet = null;
        convoy = null;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == id)
                {
                    fleet = strategy.Fleets[i];
                    return true;
                }
            }
            return false;
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            if (strategy.Convoys[i].Id == id)
            {
                convoy = strategy.Convoys[i];
                return true;
            }
        }
        return false;
    }

    private bool HasLeadBinding(FleetRecord? fleet, ConvoyRecord? convoy)
    {
        if (fleet == null && convoy == null) return false;
        foreach (KeyValuePair<int, LiveRecordBinding> kv in _bindings)
        {
            LiveRecordBinding b = kv.Value;
            if (!b.IsLead) continue;
            if (fleet != null && ReferenceEquals(b.Fleet, fleet)) return true;
            if (convoy != null && ReferenceEquals(b.Convoy, convoy)) return true;
        }
        return false;
    }

    /// <summary>If the lead ship of a unit was lost, promote the deterministic next live ship.</summary>
    private void PromoteLead(FleetRecord? fleet, ConvoyRecord? convoy)
    {
        if (fleet != null) AssignUnitLead(fleet.Ships, fleet, null);
        else if (convoy != null) AssignUnitLead(convoy.Ships, null, convoy);
    }

    /// <summary>
    /// Deterministic per-unit lead: ships[0] when live, otherwise the smallest live ShipRecord.Id.
    /// Updates binding.IsLead flags and the unit position from the lead record.
    /// </summary>
    private void AssignUnitLead(List<ShipRecord> ships, FleetRecord? fleet, ConvoyRecord? convoy)
    {
        int leadId = 0;
        LiveRecordBinding? lead = null;
        for (int i = 0; i < ships.Count; i++)
        {
            int id = ships[i].Id;
            if (_shipsByRecordId.ContainsKey(id) && _bindings.TryGetValue(id, out LiveRecordBinding? binding) && binding != null)
            {
                leadId = id;
                lead = binding;
                break;
            }
        }
        for (int i = 0; i < ships.Count; i++)
        {
            if (_bindings.TryGetValue(ships[i].Id, out LiveRecordBinding? binding) && binding != null)
            {
                binding.IsLead = leadId != 0 && ships[i].Id == leadId;
            }
        }
        if (lead != null && lead.Record != null)
        {
            if (fleet != null) fleet.Position = lead.Record.Position;
            else if (convoy != null) convoy.Position = lead.Record.Position;
        }
    }

    private void SyncRegistry(GameRoot game, GlobalWarSaveState state, StrategyState strategy)
    {
        if (_shipsByRecordId.Count == 0)
        {
            return;
        }
        List<int>? dead = null;
        foreach (KeyValuePair<int, Ship> kv in _shipsByRecordId)
        {
            Ship ship = kv.Value;
            if (!ship.ExistsInSim(game.Sim) || ship.IsDisposed || IsJunkShip(ship))
            {
                dead ??= new List<int>();
                dead.Add(kv.Key);
            }
        }
        if (dead == null)
        {
            return;
        }
        // Deterministic order: several ships lost in one frame must produce the same event IDs
        // and log order regardless of Dictionary enumeration order.
        dead.Sort();
        for (int i = 0; i < dead.Count; i++)
        {
            int shipRecordId = dead[i];
            Ship ship = _shipsByRecordId[shipRecordId];
            WorldVector2 pos = new WorldVector2(0f, 0f);
            try
            {
                pos = new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y);
            }
            catch (Exception)
            {
                // Ship may already be disposed; position is informational only.
            }
            _shipsByRecordId.Remove(shipRecordId);
            FleetRecord? lostFleet = null;
            ConvoyRecord? lostConvoy = null;
            if (_bindings.TryGetValue(shipRecordId, out LiveRecordBinding? binding))
            {
                lostFleet = binding.Fleet;
                lostConvoy = binding.Convoy;
                _bindings.Remove(shipRecordId);
            }
            bool junk = IsJunkShip(ship);
            if (junk)
            {
                // Keep the wreck in the world as a plain debris ship (radar shows it as Wreck).
                StripOurTags(ship);
            }
            ShipRecord? record = StrategyAdapter.FindShipRecord(strategy, shipRecordId, out string owner);
            if (record != null)
            {
                record.IsPinned = false;
            }
            if (!string.IsNullOrEmpty(owner) && owner.Length > 1
                && int.TryParse(owner.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ownerId))
            {
                StrategyRecordKind kind = owner[0] == 'C' ? StrategyRecordKind.Convoy : StrategyRecordKind.Fleet;
                _failedMaterializations.Remove(MaterializationPlanner.Key(kind, ownerId));
            }
            StrategySim.NotifyShipLost(strategy, shipRecordId, strategy.Tick, pos);
            if (lostFleet != null || lostConvoy != null)
            {
                PromoteLead(lostFleet, lostConvoy);
            }
            ModEntry.Log("STRAT shiplost ship=" + shipRecordId.ToString(CultureInfo.InvariantCulture)
                + " tick=" + strategy.Tick.ToString(CultureInfo.InvariantCulture)
                + (junk ? " reason=junk" : ""));
        }
    }

    private static bool IsJunkShip(Ship ship)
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

    private static void StripOurTags(Ship ship)
    {
        try
        {
            if (ship?.Tags == null || ship.Tags.Count == 0) return;
            List<ID<SimObjectSpawner>>? remove = null;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (StrategyAdapter.TryParseTag(tag.ToString(), out _))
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
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT strip tag error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void PruneStateBytes(StrategyState strategy)
    {
        // 1. Drop full state bytes for records far away from every anchor (summary stays).
        long total = 0;
        var candidates = new List<(long Key, int Id, float Dist, long Bytes)>();
        CollectBytesRecords(strategy, ref total, candidates);
        bool changed = false;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].Dist > StateRetentionMeters)
            {
                if (ClearBytes(strategy, candidates[i].Key))
                {
                    ModEntry.Log("STRAT state prune record=" + RecordLabel(candidates[i].Key, candidates[i].Id) + " reason=far");
                    changed = true;
                }
            }
        }
        if (changed)
        {
            candidates.Clear();
            total = 0;
            CollectBytesRecords(strategy, ref total, candidates);
        }
        // 2. Enforce the total StateBytes budget by pruning the farthest records first.
        if (total <= StateBytesBudgetBytes)
        {
            return;
        }
        candidates.Sort((a, b) =>
        {
            int d = b.Dist.CompareTo(a.Dist);
            return d != 0 ? d : a.Key.CompareTo(b.Key);
        });
        long budget = total;
        for (int i = 0; i < candidates.Count && budget > StateBytesBudgetBytes; i++)
        {
            if (ClearBytes(strategy, candidates[i].Key))
            {
                budget -= candidates[i].Bytes;
                ModEntry.Log("STRAT state prune record=" + RecordLabel(candidates[i].Key, candidates[i].Id) + " reason=cap");
            }
        }
    }

    private void CollectBytesRecords(StrategyState strategy, ref long total, List<(long Key, int Id, float Dist, long Bytes)> candidates)
    {
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            AddShipsBytes(fleet.Ships, MaterializationPlanner.Key(StrategyRecordKind.Fleet, fleet.Id), fleet.Id, fleet.Position, ref total, candidates);
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            AddShipsBytes(convoy.Ships, MaterializationPlanner.Key(StrategyRecordKind.Convoy, convoy.Id), convoy.Id, convoy.Position, ref total, candidates);
        }
    }

    private void AddShipsBytes(List<ShipRecord> ships, long key, int id, WorldVector2 pos, ref long total, List<(long Key, int Id, float Dist, long Bytes)> candidates)
    {
        long bytes = 0;
        bool any = false;
        for (int i = 0; i < ships.Count; i++)
        {
            if (!string.IsNullOrEmpty(ships[i].StateBytes))
            {
                bytes += ships[i].StateBytes!.Length;
                any = true;
            }
        }
        if (!any)
        {
            return;
        }
        total += bytes;
        candidates.Add((key, id, NearestAnchorDistance(pos), bytes));
    }

    private bool ClearBytes(StrategyState strategy, long key)
    {
        bool changed = false;
        StrategyRecordKind kind = (StrategyRecordKind)(int)(key >> 32);
        int id = (int)(uint)key;
        List<ShipRecord>? ships = null;
        switch (kind)
        {
            case StrategyRecordKind.Fleet:
                for (int i = 0; i < strategy.Fleets.Count; i++)
                {
                    if (strategy.Fleets[i].Id == id) { ships = strategy.Fleets[i].Ships; break; }
                }
                break;
            case StrategyRecordKind.Convoy:
                for (int i = 0; i < strategy.Convoys.Count; i++)
                {
                    if (strategy.Convoys[i].Id == id) { ships = strategy.Convoys[i].Ships; break; }
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(key), "Unsupported strategy record kind: " + kind);
        }
        if (ships != null)
        {
            for (int i = 0; i < ships.Count; i++)
            {
                ShipRecord s = ships[i];
                if (s.StateBytes != null || s.StateBytesVersion != 0)
                {
                    s.StateBytes = null;
                    s.StateBytesVersion = 0;
                    changed = true;
                }
            }
        }
        if (changed)
        {
            // Pruned bytes are gone: a record that failed permanently because of broken bytes may
            // now materialize from its blueprint/summary, so let the planner retry it.
            _failedMaterializations.Remove(key);
        }
        return changed;
    }

    private static string RecordLabel(long key, int id)
    {
        StrategyRecordKind kind = (StrategyRecordKind)(int)(key >> 32);
        return kind switch
        {
            StrategyRecordKind.Fleet => "F" + id.ToString(CultureInfo.InvariantCulture),
            StrategyRecordKind.Convoy => "C" + id.ToString(CultureInfo.InvariantCulture),
            _ => throw new ArgumentOutOfRangeException(nameof(key), "Unsupported strategy record kind: " + kind)
        };
    }

    private float NearestAnchorDistance(WorldVector2 pos)
    {
        // No anchors (no local ships and no camera fallback): treat every record as near, otherwise
        // the far-prune would wipe StateBytes of the entire strategic layer.
        if (_anchors.Count == 0)
        {
            return 0f;
        }
        float best = float.MaxValue;
        for (int i = 0; i < _anchors.Count; i++)
        {
            float d = pos.DistanceTo(_anchors[i]);
            if (d < best)
            {
                best = d;
            }
        }
        return best;
    }
}
