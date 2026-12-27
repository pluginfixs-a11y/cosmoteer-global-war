using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Commands;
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

    /// <summary>H1-M1/H4-B1: an in-flight whole-record materialization split across frames (8 ms budget).</summary>
    /// <summary>h1/drift: in-flight dematerialization split across frames (6 ms budget per frame).</summary>
    private sealed class DematerializeJob
    {
        public StrategyRecordKind Kind;
        public int Id;
        public List<ShipRecord> Ships = new List<ShipRecord>();
        public float MaxR;
        public double Now;
        public int NextIndex;
        public long StartedTs;
        public List<(ShipRecord Record, Ship Ship, string Bytes, int Raw)> Encoded = new List<(ShipRecord, Ship, string, int)>();
    }

    private sealed class MaterializeJob
    {
        public StrategyRecordKind Kind;
        public int Id;
        public List<ShipRecord> Ships = new List<ShipRecord>();
        public FleetRecord? Fleet;
        public ConvoyRecord? Convoy;
        public WorldVector2 BasePos;
        public float MaxR;
        public int NextIndex;
        public int Restored;
        public long StartedTs;
        public int Processed;
        public bool Spanned;
        public List<(ShipRecord Record, Ship Ship, bool Blueprint)> Spawned = new List<(ShipRecord, Ship, bool)>();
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
    private readonly RealBattleTracker _battles = new RealBattleTracker();
    private readonly Dictionary<long, string> _commandTargets = new Dictionary<long, string>();
    private MaterializeJob? _matJob;
    private DematerializeJob? _dematJob;
    private StrategyTickContext? _ctx;
    private WorldVector2? _observerAnchorDeband;
    private int _roundtripCheckedCount;
    private int _roundtripErrorCount;
    private int _roundtripOkLogs;
    private long _liveRevision;
    private readonly object _saveLock = new object();
    private System.Threading.Tasks.Task<string>? _saveTask;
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

    /// <summary>H4-M4: increments whenever the runtime mutates strategy state (positions, summaries, membership).</summary>
    public long LiveRevision => _liveRevision;

    public IReadOnlyDictionary<int, Ship> MaterializedShips => _shipsByRecordId;

    public void Bind(GlobalWarSaveState state)
    {
        // h1: finish (or roll back) in-flight jobs before dropping runtime state so no spawned ship
        // is left behind without bindings/IsPinned.
        if (_gameRef != null && state?.Strategy != null)
        {
            FlushJobs(_gameRef, state.Strategy);
        }
        ResetRuntimeState();
        RebuildCache(state);
    }

    private void ResetRuntimeState()
    {
        _shipsByRecordId.Clear();
        _bindings.Clear();
        _failedMaterializations.Clear();
        _failedDematerializations.Clear();
        _battles.Reset();
        _commandTargets.Clear();
        _matJob = null;
        _dematJob = null;
        lock (_saveLock)
        {
            _saveTask = null;
        }
        _anchors.Clear();
        _ctx = null;
        _observerAnchorDeband = null;
        _tickAccumulator = 0.0;
        _lastTickTime = -1.0;
        _lastPassSimTime = -1.0;
        _lastPruneSimTime = -1.0;
        _forceFirstPass = true;
        _tickLogs = 0;
        _lastLoggedEventId = 0;
        _roundtripChecked = false;
        _roundtripCheckedCount = 0;
        _roundtripErrorCount = 0;
        _roundtripOkLogs = 0;
        _liveRevision++;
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
        // i5: LiveRevision only advances when a materialized record actually moved, so the
        // IntegrityHash cache stays valid while fleets sit still.
        SyncLivePositions(state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction);
        int ticks = 0;
        StrategyTickContext ctx = EnsureContext(state);
        while (_tickAccumulator >= 1.0 && ticks < 60)
        {
            _tickAccumulator -= 1.0;
            FillPlayerAssets(game, strategy, ctx);
            StrategySim.Tick(strategy, ctx);
            ticks++;
            LogTick(strategy);
        }
        if (ticks > 0)
        {
            float maxR = state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction;
            RefreshLiveSummaries(maxR);
            _liveRevision++;
        }
        if (_tickAccumulator > 60.0)
        {
            _tickAccumulator = 0.0;
        }
        SyncRegistry(game, state, strategy);
        if (_matJob != null)
        {
            StrategyRecordKind jobKind = _matJob.Kind;
            int jobId = _matJob.Id;
            long jobKey = MaterializationPlanner.Key(jobKind, jobId);
            bool jobDone = AdvanceMaterializeJob(game, strategy, StrategyRuntimeRules.MaterializationFrameBudgetMs, out string jobFail, out bool jobInProgress);
            if (jobDone)
            {
                _liveRevision++;
            }
            else if (!jobInProgress)
            {
                bool permanent = StrategyLifecycleRules.IsPermanentMaterializeFailure(jobFail);
                _failedMaterializations[jobKey] = new FailedMaterialization
                {
                    FailedAt = now,
                    Reason = jobFail,
                    Permanent = permanent
                };
                if (permanent)
                {
                    ModEntry.LogOnce("STRAT materialize failed permanent record=" + RecordIdText(jobKind, jobId) + " " + jobFail);
                }
            }
        }
        if (_dematJob != null)
        {
            bool dematDone = AdvanceDematerializeJob(game, strategy, StrategyRuntimeRules.DematerializationFrameBudgetMs, out _);
            if (dematDone)
            {
                _liveRevision++;
            }
        }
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
        lock (_saveLock)
        {
            _cachedStateJson = serialized;
        }
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        ModEntry.Log("STRAT cache bytes=" + _cachedStateJson.Length.ToString(CultureInfo.InvariantCulture)
            + " ms=" + ms.ToString("0.00", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// H4-M4: non-blocking save preparation on the main thread. Finishes runtime jobs and boost
    /// snapshots, refreshes live summaries, clones the strategy state and starts background
    /// serialization; WriteTo (background thread) waits for the task and rethrows on failure.
    /// </summary>
    public void PrepareSaveAsync(GameRoot? game, GlobalWarSaveState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        game ??= _gameRef;
        if (state.Strategy != null)
        {
            FlushJobs(game, state.Strategy);
        }
        PrepareBoostSnapshotsForSave(game);
        float maxR = state.World != null ? state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction : 0f;
        RefreshLiveSummaries(maxR);
        var profile = state.Profile;
        var clone = new GlobalWarSaveState
        {
            SchemaVersion = GlobalWarStateCodec.CurrentSchemaVersion,
            Seed = state.Seed,
            Difficulty = state.Difficulty,
            WorldRadiusMeters = state.WorldRadiusMeters,
            PlayMode = state.PlayMode,
            World = state.World,
            WorldSpawned = state.WorldSpawned,
            Profile = profile == null ? new GlobalWarProfile() : new GlobalWarProfile
            {
                Owner = profile.Owner,
                Money = profile.Money,
                Reputation = profile.Reputation,
                ShipSlots = profile.ShipSlots,
                FleetSlots = profile.FleetSlots
            },
            Strategy = state.Strategy == null ? null : state.Strategy.CloneForSave()
        };
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var task = System.Threading.Tasks.Task.Run(() =>
        {
            string json = GlobalWarStateCodec.Serialize(clone);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            ModEntry.Log("STRAT save bg bytes=" + json.Length.ToString(CultureInfo.InvariantCulture)
                + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
            return json;
        });
        lock (_saveLock)
        {
            _saveTask = task;
        }
    }

    /// <summary>H4-M4: called from the background save thread; waits for the background serialization.</summary>
    public string EnsureSaveJson()
    {
        System.Threading.Tasks.Task<string>? task;
        lock (_saveLock)
        {
            task = _saveTask;
            _saveTask = null;
        }
        if (task == null)
        {
            lock (_saveLock)
            {
                if (string.IsNullOrEmpty(_cachedStateJson))
                {
                    throw new InvalidOperationException("No prepared strategy save cache");
                }
                return _cachedStateJson;
            }
        }
        try
        {
            string json = task.GetAwaiter().GetResult();
            lock (_saveLock)
            {
                _cachedStateJson = json;
            }
            return json;
        }
        catch (Exception ex)
        {
            ModEntry.Log("STRAT cache fail (save aborted): " + ex.GetType().Name + ": " + ex.Message);
            throw;
        }
    }

    /// <summary>H6-3: boost is never serialized; cancel active boosts (restoring shields) before save.</summary>
    private void PrepareBoostSnapshotsForSave(GameRoot? game)
    {
        if (game == null || game.Sim == null)
        {
            return;
        }
        double now = game.Sim.LogicalTime.Seconds;
        // H6-3 review: every live ship in the sim, including the player's own ship (not in the
        // strategic registry), must drop its boost before the vanilla save serializes shield storage.
        foreach (Ship ship in game.Sim.Ships)
        {
            try
            {
                if (ship != null && !ship.IsDisposed && ship.ExistsInSim(game.Sim) && !IsJunkShip(ship))
                {
                    BoostManager.PrepareForSnapshot(ship, now);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT boost snapshot error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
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

    private StrategyTickContext EnsureContext(GlobalWarSaveState state)
    {
        if (_ctx == null || !ReferenceEquals(_ctx.World, state.World))
        {
            _ctx = new StrategyTickContext { World = state.World!, PlayerAnchors = _anchors };
        }
        return _ctx;
    }

    /// <summary>
    /// H2-M1/H1-n2: fills ctx.PlayerAssets from live local player ships so the O-10 player threat
    /// reaction sees real fleets. A tagged ship uses its strategic record power; an untagged ship
    /// gets a class estimate from its part count (Small &lt;300, Medium &lt;800, Large otherwise).
    /// </summary>
    private void FillPlayerAssets(GameRoot game, StrategyState strategy, StrategyTickContext ctx)
    {
        ctx.PlayerAssets.Clear();
        if (game.Sim == null)
        {
            return;
        }
        foreach (Ship ship in game.Sim.Ships)
        {
            try
            {
                if (ship == null || ship.IsDisposed || IsJunkShip(ship))
                {
                    continue;
                }
                bool local;
                try { local = ship.IsLocalPlayerShip; }
                catch { local = false; }
                if (!local)
                {
                    continue;
                }
                Vector2 c = ship.WorldCenter;
                float power;
                ShipRecord? record = null;
                if (ship.Tags != null)
                {
                    foreach (ID<SimObjectSpawner> tag in ship.Tags)
                    {
                        if (StrategyAdapter.TryParseTag(tag.ToString(), out int shipRecordId))
                        {
                            record = StrategyAdapter.FindShipRecord(strategy, shipRecordId, out _);
                            if (record != null) break;
                        }
                    }
                }
                if (record != null)
                {
                    power = AutoBattle.ShipPower(record) * Math.Clamp(record.HealthFraction <= 0f ? 1f : record.HealthFraction, 0.1f, 1f);
                }
                else
                {
                    int parts = 0;
                    try { parts = ship.Parts.Count; } catch { parts = 0; }
                    var synthetic = new ShipRecord
                    {
                        Role = ShipRole.Combat,
                        Class = parts < 300 ? ShipClass.Small : parts < 800 ? ShipClass.Medium : ShipClass.Large
                    };
                    power = AutoBattle.ShipPower(synthetic);
                }
                ctx.PlayerAssets.Add(new PlayerAssetInfo { Position = new WorldVector2(c.X, c.Y), Power = power });
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT player asset error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private void CollectAnchors(GameRoot game, GlobalWarSaveState state)
    {
        // Shared rule with visibility and asteroid LOD: Observer = camera only; otherwise all live
        // local player ships (including DevShow's starter ship), camera fallback.
        WorldAnchors.Collect(game, state.PlayMode, _anchors);
        // H3-m5: Observer camera deband (1000 m) in the consumer so camera jitter does not churn
        // the planner/prune; visibility and LOD use their own debanded anchors.
        if (state.PlayMode == GlobalWarPlayMode.Observer && _anchors.Count == 1)
        {
            if (_observerAnchorDeband.HasValue
                && _anchors[0].DistanceTo(_observerAnchorDeband.Value) < GlobalWar.Core.World.AsteroidLodRules.ObserverDebandMeters)
            {
                _anchors[0] = _observerAnchorDeband.Value;
            }
            else
            {
                _observerAnchorDeband = _anchors[0];
            }
        }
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
            var busyKeys = new HashSet<long>();
            if (_matJob != null)
            {
                busyKeys.Add(MaterializationPlanner.Key(_matJob.Kind, _matJob.Id));
            }
            if (_dematJob != null)
            {
                busyKeys.Add(MaterializationPlanner.Key(_dematJob.Kind, _dematJob.Id));
            }
            MaterializationPlan plan = MaterializationPlanner.Plan(records, pinned, _anchors, StrategyConstants.RealShipBudget,
                StrategyConstants.MaterializeRadiusMeters, StrategyConstants.DematerializeRadiusMeters, busyKeys);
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
                // H1-M1/H4-B1: at most one record is dematerialized per 0.25 s pass so a long exit
                // does not encode/remove many records (hundreds of ms) in a single frame.
                break;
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
                bool inProgress = false;
                try
                {
                    ok = MaterializeRecord(game, strategy, rec.Kind, rec.Id, maxR, out failReason, out inProgress);
                }
                catch (Exception ex)
                {
                    ok = false;
                    failReason = ex.GetType().Name + ": " + ex.Message;
                }
                if (inProgress)
                {
                    // H1-M1: the job continues in Update under the per-frame budget.
                    break;
                }
                if (ok)
                {
                    _failedMaterializations.Remove(key);
                    _liveRevision++;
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
                bool decodeFailure = failReason.StartsWith("decode failed", StringComparison.Ordinal)
                    || failReason.StartsWith("decode returned null", StringComparison.Ordinal);
                if (decodeFailure && ClearRecordStateBytesForKey(strategy, rec.Kind, rec.Id))
                {
                    // H1-n1: a record with broken snapshot bytes gets exactly one reset to its summary,
                    // then the next pass materializes it from the blueprint (scaled by H1-B1).
                    _failedMaterializations.Remove(key);
                    ModEntry.LogOnce("STRAT state reset record=" + RecordIdText(rec.Kind, rec.Id) + " reason=decode-failed");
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
            CommandPinnedShips(game, state, strategy, maxR);
            NotifyAiCombatForPendingPairs(game, strategy, now);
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

    /// <summary>
    /// H2-M6: pinned (materialized) fleets and convoys get vanilla MoveCommand orders from the
    /// strategic state (retreat/attack/hunt/patrol/convoy route). Reissued only when the target
    /// changes so the command queue is not reset every 0.25 s pass.
    /// </summary>
    private void CommandPinnedShips(GameRoot game, GlobalWarSaveState state, StrategyState strategy, float maxR)
    {
        if (game.Sim == null)
        {
            return;
        }
        var pendingSet = new HashSet<string>(strategy.PendingPairs, StringComparer.Ordinal);
        double now = game.Sim.LogicalTime.Seconds;
        var nextTargets = new Dictionary<long, string>();
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            if (fleet.Ships.Count == 0 || !StrategySim.IsPinned(fleet.Ships))
            {
                continue;
            }
            WorldVector2? target = null;
            string mode = "";
            if (fleet.State == FleetState.Retreat)
            {
                if (TryFindStation(strategy, fleet.HomeStationId, out StationRecord? home) && home != null && home.DestroyedAtTick == 0)
                {
                    target = home.Position;
                }
                else
                {
                    target = fleet.PatrolCenter;
                }
                mode = "retreat";
            }
            else if (fleet.State == FleetState.Attack && fleet.TargetStationId != 0)
            {
                if (TryFindStation(strategy, fleet.TargetStationId, out StationRecord? station) && station != null && station.DestroyedAtTick == 0)
                {
                    target = station.Position;
                    mode = "attack";
                }
            }
            else if (fleet.HuntPlayer && fleet.TargetPosition.HasValue)
            {
                target = fleet.TargetPosition.Value;
                mode = "hunt";
            }
            else if (fleet.TargetPosition.HasValue)
            {
                target = fleet.TargetPosition.Value;
                mode = "move";
            }
            else if (fleet.State == FleetState.Patrol)
            {
                target = fleet.PatrolCenter;
                mode = "patrol";
            }
            if (!target.HasValue)
            {
                continue;
            }
            long key = MaterializationPlanner.Key(StrategyRecordKind.Fleet, fleet.Id);
            bool inCombat = IsUnitInPending(pendingSet, "F", fleet.Id);
            IssueMoveForPinnedUnit(game, fleet.Ships, key, RecordIdText(StrategyRecordKind.Fleet, fleet.Id), target.Value, mode, maxR, nextTargets, inCombat, now, allowAiBoost: true);
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            if (convoy.Ships.Count == 0 || !StrategySim.IsPinned(convoy.Ships))
            {
                continue;
            }
            WorldVector2? target = null;
            string mode = "";
            if (convoy.Kind == ConvoyKind.Trade)
            {
                if (convoy.State == ConvoyState.EnRoute || convoy.State == ConvoyState.Unloading)
                {
                    if (TryFindStation(strategy, convoy.ToStationId, out StationRecord? to) && to != null && to.DestroyedAtTick == 0)
                    {
                        target = to.Position;
                        mode = "trade-to";
                    }
                }
                else if (TryFindStation(strategy, convoy.FromStationId, out StationRecord? from) && from != null && from.DestroyedAtTick == 0)
                {
                    target = from.Position;
                    mode = "trade-from";
                }
            }
            else
            {
                if (convoy.State == ConvoyState.EnRoute || convoy.State == ConvoyState.Loading)
                {
                    // Mining convoys head to their asteroid field while outbound/loading.
                    target = FindFieldPosition(state, convoy.FieldId);
                    if (target.HasValue) mode = "mine-field";
                }
                else if (TryFindStation(strategy, convoy.FromStationId, out StationRecord? home) && home != null && home.DestroyedAtTick == 0)
                {
                    target = home.Position;
                    mode = "mine-home";
                }
            }
            if (!target.HasValue)
            {
                continue;
            }
            long key = MaterializationPlanner.Key(StrategyRecordKind.Convoy, convoy.Id);
            bool inCombat = IsUnitInPending(pendingSet, "C", convoy.Id);
            IssueMoveForPinnedUnit(game, convoy.Ships, key, RecordIdText(StrategyRecordKind.Convoy, convoy.Id), target.Value, mode, maxR, nextTargets, inCombat, now, allowAiBoost: false);
        }
        _commandTargets.Clear();
        foreach (KeyValuePair<long, string> kv in nextTargets)
        {
            _commandTargets[kv.Key] = kv.Value;
        }
    }

    private static WorldVector2? FindFieldPosition(GlobalWarSaveState state, int fieldId)
    {
        if (state.World == null) return null;
        for (int i = 0; i < state.World.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = state.World.AsteroidFields[i];
            if (field.Id == fieldId) return field.Position;
        }
        return null;
    }

    private static bool TryFindStation(StrategyState strategy, int stationId, out StationRecord? station)
    {
        station = null;
        if (stationId == 0) return false;
        for (int i = 0; i < strategy.Stations.Count; i++)
        {
            if (strategy.Stations[i].Id == stationId)
            {
                station = strategy.Stations[i];
                return true;
            }
        }
        return false;
    }

    private void IssueMoveForPinnedUnit(
        GameRoot game,
        List<ShipRecord> records,
        long unitKey,
        string recordLabel,
        WorldVector2 target,
        string mode,
        float maxR,
        Dictionary<long, string> nextTargets,
        bool inCombat,
        double now,
        bool allowAiBoost)
    {
        string targetKey = mode + ":" + StrategyRuntimeRules.TargetKey(target);
        nextTargets[unitKey] = targetKey;
        bool targetSame = _commandTargets.TryGetValue(unitKey, out string? previous) && string.Equals(previous, targetKey, StringComparison.Ordinal);
        int issued = 0;
        for (int i = 0; i < records.Count; i++)
        {
            int recordId = records[i].Id;
            if (!_shipsByRecordId.TryGetValue(recordId, out Ship? ship) || ship == null)
            {
                continue;
            }
            if (ship.IsDisposed || !ship.ExistsInSim(game.Sim) || IsJunkShip(ship))
            {
                continue;
            }
            if (!targetSame)
            {
                try
                {
                    Vector2 fp = StrategyAdapter.FormationPosition(target, i, maxR);
                    CommandID cmdId = ship.Commands.AllocGlobalCommandID();
                    var move = new MoveCommand(ship, cmdId, new Vector2(fp.X, fp.Y), null, CollisionAvoidanceFlags.None, isTentative: false);
                    ship.Commands.EnqueueCommand(move, append: false, confirmed: true);
                    issued++;
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("STRAT cmd error record=" + recordLabel + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            // H6-1/Q113: evaluated every pass, not only on target change: an AI boost cancelled by
            // combat, a snapshot cancel or an earlier Recovery must be retried once conditions allow.
            try
            {
                if (inCombat)
                {
                    BoostManager.NotifyAiCombat(ship, now);
                }
                else if (allowAiBoost)
                {
                    // Only military fleets use AI boost; civilian convoys keep normal travel.
                    BoostManager.TryStartAiBoost(ship, inCombat: false, now);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT boost cmd error record=" + recordLabel + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        if (issued > 0)
        {
            ModEntry.Log("STRAT cmd record=" + recordLabel + " mode=" + mode
                + " target=" + StrategyRuntimeRules.TargetKey(target)
                + " ships=" + issued.ToString(CultureInfo.InvariantCulture));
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
            StrategyRecordKind.Station => "S" + recordId.ToString(CultureInfo.InvariantCulture),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported strategy record kind: " + kind)
        };
    }

    private bool ClearRecordStateBytesForKey(StrategyState strategy, StrategyRecordKind kind, int recordId)
    {
        return ClearBytes(strategy, MaterializationPlanner.Key(kind, recordId));
    }

    private bool MaterializeRecordSync(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, out string failReason)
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
                // H1-n3: every restored ship is checked against the saved summary, not only the first one.
                var probe = new ShipRecord { Id = shipRecord.Id };
                StrategyAdapter.CaptureSummary(ship, probe);
                _roundtripCheckedCount++;
                if (StrategyRuntimeRules.RoundtripMatches(probe.HealthFraction, probe.Crew, oldHealth, oldCrew))
                {
                    _roundtripOkLogs++;
                    if (_roundtripOkLogs <= 3 || _roundtripOkLogs % 100 == 0)
                    {
                        ModEntry.Log("STRAT roundtrip ok record=" + RecordIdText(kind, recordId)
                            + " ship=" + shipRecord.Id.ToString(CultureInfo.InvariantCulture)
                            + " hp=" + probe.HealthFraction.ToString("0.000", CultureInfo.InvariantCulture)
                            + " crew=" + probe.Crew.ToString(CultureInfo.InvariantCulture)
                            + " checked=" + _roundtripCheckedCount.ToString(CultureInfo.InvariantCulture)
                            + " errors=" + _roundtripErrorCount.ToString(CultureInfo.InvariantCulture));
                    }
                }
                else
                {
                    _roundtripErrorCount++;
                    ModEntry.LogOnce("STRAT roundtrip error record=" + RecordIdText(kind, recordId)
                        + " ship=" + shipRecord.Id.ToString(CultureInfo.InvariantCulture)
                        + " hp=" + probe.HealthFraction.ToString("0.000", CultureInfo.InvariantCulture) + "/" + oldHealth.ToString("0.000", CultureInfo.InvariantCulture)
                        + " crew=" + probe.Crew.ToString(CultureInfo.InvariantCulture) + "/" + oldCrew.ToString(CultureInfo.InvariantCulture));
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
            StrategyAdapter.SyncOwner(ship, rec, kind, recordId);
            // Live ship carries full state now; clearing the snapshot keeps StateJson small.
            // Reset the version unconditionally too: a record pruned earlier can have version > 0
            // with StateBytes already cleared.
            rec.StateBytes = null;
            rec.StateBytesVersion = 0;
        }
        _failedMaterializations.Remove(MaterializationPlanner.Key(kind, recordId));
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        string firstPlayer = spawned.Count > 0 ? spawned[0].Ship.Metadata.PlayerIndex.ToString(CultureInfo.InvariantCulture) : "?";
        bool blueprintFallback = false;
        for (int i = 0; i < spawned.Count; i++)
        {
            if (spawned[i].Blueprint)
            {
                blueprintFallback = true;
                break;
            }
        }
        if (blueprintFallback)
        {
            float hp = ships.Count > 0 ? ships[0].HealthFraction : 1f;
            ModEntry.Log("STRAT materialize fallback record=" + RecordIdText(kind, recordId)
                + " hp=" + hp.ToString("0.000", CultureInfo.InvariantCulture));
        }
        if (_roundtripCheckedCount > 0)
        {
            ModEntry.LogOnce("STRAT roundtrip summary checked=" + _roundtripCheckedCount.ToString(CultureInfo.InvariantCulture)
                + " errors=" + _roundtripErrorCount.ToString(CultureInfo.InvariantCulture));
        }
        ModEntry.Log("STRAT materialize record=" + RecordIdText(kind, recordId)
            + " ships=" + spawned.Count.ToString(CultureInfo.InvariantCulture)
            + " restored=" + restored.ToString(CultureInfo.InvariantCulture)
            + " player=" + firstPlayer
            + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
        return true;
    }

    /// <summary>
    /// H1-M1/H4-B1: beginning of a whole-record materialization. Preflight runs immediately; when the
    /// record has to spawn ships the work is done by a MaterializeJob under the 8 ms per-frame budget.
    /// </summary>
    private bool MaterializeRecord(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, out string failReason, out bool inProgress)
    {
        failReason = "";
        inProgress = false;
        if (_matJob != null)
        {
            inProgress = true;
            return false;
        }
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
        else if (kind == StrategyRecordKind.Station)
        {
            // H1-M6: strategic stations are not physical until stage 7.1/8.
            failReason = "unsupported record kind " + (int)kind;
            return false;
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
        _matJob = new MaterializeJob
        {
            Kind = kind,
            Id = recordId,
            // h1 major: snapshot the ship list; NotifyShipsLost mutates the live unit list between
            // frames and would shift indices / make the job commit lost records as pinned.
            Ships = new List<ShipRecord>(ships),
            Fleet = fleetRec,
            Convoy = convoyRec,
            BasePos = basePos,
            MaxR = maxR,
            StartedTs = System.Diagnostics.Stopwatch.GetTimestamp()
        };
        return AdvanceMaterializeJob(game, strategy, StrategyRuntimeRules.MaterializationFrameBudgetMs, out failReason, out inProgress);
    }

    private bool AdvanceMaterializeJob(GameRoot game, StrategyState strategy, double budgetMs, out string failReason, out bool inProgress)
    {
        failReason = "";
        inProgress = false;
        MaterializeJob? job = _matJob;
        if (job == null)
        {
            return true;
        }
        // Review major: the frame budget is measured from this frame's start, not from job start;
        // otherwise every later frame would stop after exactly one ship regardless of its cost.
        long frameStart = System.Diagnostics.Stopwatch.GetTimestamp();
        int frameProcessed = 0;
        while (job.NextIndex < job.Ships.Count)
        {
            int index = job.NextIndex;
            ShipRecord shipRecord = job.Ships[index];
            job.NextIndex++;
            job.Processed++;
            if (!_shipsByRecordId.ContainsKey(shipRecord.Id))
            {
                Vector2 pos = StrategyAdapter.FormationPosition(job.BasePos, index, job.MaxR);
                float oldHealth = shipRecord.HealthFraction;
                int oldCrew = shipRecord.Crew;
                bool hadBytes = !string.IsNullOrEmpty(shipRecord.StateBytes);
                Ship? ship = StrategyAdapter.CreateShip(game, shipRecord, pos, out string error, out bool wasRestored);
                if (ship == null)
                {
                    RollbackMaterializeJob(game, job);
                    _matJob = null;
                    failReason = error;
                    return false;
                }
                job.Spawned.Add((shipRecord, ship, !hadBytes));
                frameProcessed++;
                if (wasRestored)
                {
                    job.Restored++;
                    var probe = new ShipRecord { Id = shipRecord.Id };
                    StrategyAdapter.CaptureSummary(ship, probe);
                    _roundtripCheckedCount++;
                    if (StrategyRuntimeRules.RoundtripMatches(probe.HealthFraction, probe.Crew, oldHealth, oldCrew))
                    {
                        _roundtripOkLogs++;
                        if (_roundtripOkLogs <= 3 || _roundtripOkLogs % 100 == 0)
                        {
                            ModEntry.Log("STRAT roundtrip ok record=" + RecordIdText(job.Kind, job.Id)
                                + " ship=" + shipRecord.Id.ToString(CultureInfo.InvariantCulture)
                                + " hp=" + probe.HealthFraction.ToString("0.000", CultureInfo.InvariantCulture)
                                + " crew=" + probe.Crew.ToString(CultureInfo.InvariantCulture)
                                + " checked=" + _roundtripCheckedCount.ToString(CultureInfo.InvariantCulture)
                                + " errors=" + _roundtripErrorCount.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                    else
                    {
                        _roundtripErrorCount++;
                        ModEntry.LogOnce("STRAT roundtrip error record=" + RecordIdText(job.Kind, job.Id)
                            + " ship=" + shipRecord.Id.ToString(CultureInfo.InvariantCulture)
                            + " hp=" + probe.HealthFraction.ToString("0.000", CultureInfo.InvariantCulture) + "/" + oldHealth.ToString("0.000", CultureInfo.InvariantCulture)
                            + " crew=" + probe.Crew.ToString(CultureInfo.InvariantCulture) + "/" + oldCrew.ToString(CultureInfo.InvariantCulture));
                    }
                }
            }
            double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - frameStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (StrategyRuntimeRules.FrameBudgetExceeded(elapsedMs, budgetMs, frameProcessed))
            {
                inProgress = true;
                job.Spanned = true;
                ModEntry.LogOnce("STRAT job start record=" + RecordIdText(job.Kind, job.Id)
                    + " ships=" + job.Ships.Count.ToString(CultureInfo.InvariantCulture)
                    + " budgetMs=" + budgetMs.ToString("0.0", CultureInfo.InvariantCulture));
                return false;
            }
        }
        CommitMaterializeJob(game, strategy, job);
        _matJob = null;
        return true;
    }

    private void RollbackMaterializeJob(GameRoot game, MaterializeJob job)
    {
        for (int i = 0; i < job.Spawned.Count; i++)
        {
            Ship s = job.Spawned[i].Ship;
            try
            {
                if (s.ExistsInSim(game.Sim))
                {
                    game.Sim.Ships.Remove(s, dispose: true, handleLostShip: false);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT materialize rollback error record=" + RecordIdText(job.Kind, job.Id)
                    + " ship=" + job.Spawned[i].Record.Id.ToString(CultureInfo.InvariantCulture)
                    + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        ModEntry.LogOnce("STRAT materialize error record=" + RecordIdText(job.Kind, job.Id) + " rolled back");
    }

    private void CommitMaterializeJob(GameRoot game, StrategyState strategy, MaterializeJob job)
    {
        List<ShipRecord>? currentUnitShips = FindRecordShips(strategy, job.Kind, job.Id);
        for (int i = 0; i < job.Spawned.Count; i++)
        {
            ShipRecord rec = job.Spawned[i].Record;
            Ship ship = job.Spawned[i].Ship;
            if (currentUnitShips == null || !currentUnitShips.Contains(rec))
            {
                // h1 major: the record was lost while the job was in flight; never bind it as pinned.
                try
                {
                    if (ship.ExistsInSim(game.Sim)) game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("STRAT materialize orphan cleanup error: " + ex.GetType().Name + ": " + ex.Message);
                }
                continue;
            }
            if (job.Spawned[i].Blueprint)
            {
                StrategyAdapter.CaptureSummary(ship, rec);
            }
            _shipsByRecordId[rec.Id] = ship;
            _bindings[rec.Id] = new LiveRecordBinding
            {
                ShipRecordId = rec.Id,
                Record = rec,
                Fleet = job.Fleet,
                Convoy = job.Convoy,
                IsLead = i == 0
            };
            rec.IsPinned = true;
            rec.Position = StrategyInitializer.ClampToDisk(new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y), job.MaxR);
            StrategyAdapter.SyncOwner(ship, rec, job.Kind, job.Id);
            rec.StateBytes = null;
            rec.StateBytesVersion = 0;
        }
        _failedMaterializations.Remove(MaterializationPlanner.Key(job.Kind, job.Id));
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - job.StartedTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        string firstPlayer = job.Spawned.Count > 0 ? job.Spawned[0].Ship.Metadata.PlayerIndex.ToString(CultureInfo.InvariantCulture) : "?";
        bool blueprintFallback = false;
        for (int i = 0; i < job.Spawned.Count; i++)
        {
            if (job.Spawned[i].Blueprint) { blueprintFallback = true; break; }
        }
        if (blueprintFallback)
        {
            float hp = job.Ships.Count > 0 ? job.Ships[0].HealthFraction : 1f;
            ModEntry.Log("STRAT materialize fallback record=" + RecordIdText(job.Kind, job.Id)
                + " hp=" + hp.ToString("0.000", CultureInfo.InvariantCulture));
        }
        if (_roundtripCheckedCount > 0)
        {
            ModEntry.LogOnce("STRAT roundtrip summary checked=" + _roundtripCheckedCount.ToString(CultureInfo.InvariantCulture)
                + " errors=" + _roundtripErrorCount.ToString(CultureInfo.InvariantCulture));
        }
        if (job.Spanned)
        {
            ModEntry.Log("STRAT job done record=" + RecordIdText(job.Kind, job.Id)
                + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
        }
        ModEntry.Log("STRAT materialize record=" + RecordIdText(job.Kind, job.Id)
            + " ships=" + job.Spawned.Count.ToString(CultureInfo.InvariantCulture)
            + " restored=" + job.Restored.ToString(CultureInfo.InvariantCulture)
            + " player=" + firstPlayer
            + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
    }

    /// <summary>H1-M1/H4-B1: finish an in-flight materialization job synchronously before saving/Bind.</summary>
    private void FlushJobs(GameRoot? game, StrategyState strategy)
    {
        if (game == null) return;
        int guard = 0;
        while (_dematJob != null && guard++ < 100000)
        {
            if (!AdvanceDematerializeJob(game, strategy, double.MaxValue, out bool inProgress) && inProgress)
            {
                break;
            }
        }
        guard = 0;
        while (_matJob != null && guard++ < 100000)
        {
            long key = MaterializationPlanner.Key(_matJob.Kind, _matJob.Id);
            bool ok = AdvanceMaterializeJob(game, strategy, double.MaxValue, out string failReason, out _);
            if (!ok)
            {
                bool permanent = StrategyLifecycleRules.IsPermanentMaterializeFailure(failReason);
                _failedMaterializations[key] = new FailedMaterialization
                {
                    FailedAt = _gameRef != null && _gameRef.Sim != null ? _gameRef.Sim.LogicalTime.Seconds : 0.0,
                    Reason = failReason,
                    Permanent = permanent
                };
                ModEntry.LogOnce("STRAT job failed record=" + RecordIdText((StrategyRecordKind)(int)(key >> 32), (int)(uint)key) + " " + failReason);
            }
        }
    }

    /// <summary>Refresh positions of live materialized ships and their records/units (every frame).</summary>
    private void SyncLivePositions(float maxR)
    {
        if (_bindings.Count == 0)
        {
            return;
        }
        bool moved = false;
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
            if (pos.X != binding.Record.Position.X || pos.Y != binding.Record.Position.Y)
            {
                moved = true;
            }
            binding.Record.Position = pos;
            if (binding.Fleet != null)
            {
                StrategyAdapter.SyncOwner(ship, binding.Record, StrategyRecordKind.Fleet, binding.Fleet.Id);
            }
            else if (binding.Convoy != null)
            {
                StrategyAdapter.SyncOwner(ship, binding.Record, StrategyRecordKind.Convoy, binding.Convoy.Id);
            }
            if (binding.IsLead)
            {
                if (binding.Fleet != null) binding.Fleet.Position = pos;
                else if (binding.Convoy != null) binding.Convoy.Position = pos;
            }
        }
        if (moved)
        {
            _liveRevision++;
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
            if (fleetRec != null) StrategyAdapter.SyncOwner(ship, rec, StrategyRecordKind.Fleet, fleetRec.Id);
            else if (convoyRec != null) StrategyAdapter.SyncOwner(ship, rec, StrategyRecordKind.Convoy, convoyRec.Id);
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
        if (_dematJob != null)
        {
            return; // one dematerialization job at a time; planner marks it busy
        }
        List<ShipRecord>? ships = FindRecordShips(strategy, kind, recordId);
        if (ships == null)
        {
            return;
        }
        _dematJob = new DematerializeJob
        {
            Kind = kind,
            Id = recordId,
            // h1 major: stable snapshot so a concurrent NotifyShipsLost on the live unit cannot shift indices.
            Ships = new List<ShipRecord>(ships),
            MaxR = maxR,
            Now = now,
            StartedTs = System.Diagnostics.Stopwatch.GetTimestamp()
        };
        AdvanceDematerializeJob(game, strategy, StrategyRuntimeRules.DematerializationFrameBudgetMs, out _);
    }

    private static List<ShipRecord>? FindRecordShips(StrategyState strategy, StrategyRecordKind kind, int recordId)
    {
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++) if (strategy.Fleets[i].Id == recordId) return strategy.Fleets[i].Ships;
            return null;
        }
        if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++) if (strategy.Convoys[i].Id == recordId) return strategy.Convoys[i].Ships;
            return null;
        }
        return null;
    }

    /// <summary>Advances the in-flight dematerialization job under the 6 ms per-frame budget.</summary>
    private bool AdvanceDematerializeJob(GameRoot game, StrategyState strategy, double budgetMs, out bool inProgress)
    {
        inProgress = false;
        DematerializeJob? job = _dematJob;
        if (job == null) return true;
        long dematKey = MaterializationPlanner.Key(job.Kind, job.Id);
        long frameStart = System.Diagnostics.Stopwatch.GetTimestamp();
        int frameProcessed = 0;
        List<ShipRecord>? liveUnitShips = FindRecordShips(strategy, job.Kind, job.Id);
        while (job.NextIndex < job.Ships.Count)
        {
            ShipRecord record = job.Ships[job.NextIndex];
            job.NextIndex++;
            if (liveUnitShips == null || !liveUnitShips.Contains(record))
            {
                continue; // record lost while the job was in flight
            }
            if (!_shipsByRecordId.TryGetValue(record.Id, out Ship? ship) || ship == null)
            {
                continue;
            }
            try
            {
                // H6-3: boost is not serialized; a forced snapshot cancel restores shields first.
                double dematNow = game.Sim != null ? game.Sim.LogicalTime.Seconds : job.Now;
                BoostManager.PrepareForSnapshot(ship, dematNow);
                string encodedBytes = StrategyAdapter.EncodeShipState(ship, out int rawBytes);
                job.Encoded.Add((record, ship, encodedBytes, rawBytes));
                frameProcessed++;
            }
            catch (Exception ex)
            {
                _failedDematerializations[dematKey] = job.Now + TransientRetrySimSeconds;
                ModEntry.LogOnce("STRAT capture error record=" + RecordIdText(job.Kind, job.Id) + " ship=" + record.Id + ": " + ex.GetType().Name + ": " + ex.Message);
                _dematJob = null;
                return false;
            }
            double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - frameStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (StrategyRuntimeRules.FrameBudgetExceeded(elapsedMs, budgetMs, frameProcessed))
            {
                inProgress = true;
                ModEntry.LogOnce("STRAT job start demat record=" + RecordIdText(job.Kind, job.Id) + " ships=" + job.Ships.Count.ToString(CultureInfo.InvariantCulture));
                return false;
            }
        }
        CommitDematerializeJob(game, strategy, job);
        _dematJob = null;
        return true;
    }

    private void CommitDematerializeJob(GameRoot game, StrategyState strategy, DematerializeJob job)
    {
        long dematKey = MaterializationPlanner.Key(job.Kind, job.Id);
        if (job.Encoded.Count == 0)
        {
            ClearNonLivePins(job.Ships);
            _failedMaterializations.Remove(dematKey);
            _failedDematerializations.Remove(dematKey);
            return;
        }
        int removed = 0;
        long bytes = 0;
        long rawTotal = 0;
        WorldVector2? unitPosition = null;
        for (int i = 0; i < job.Encoded.Count; i++)
        {
            ShipRecord record = job.Encoded[i].Record;
            Ship ship = job.Encoded[i].Ship;
            record.StateBytes = job.Encoded[i].Bytes;
            record.StateBytesVersion = StrategyConstants.MaxStateBytesVersion;
            bytes += job.Encoded[i].Bytes.Length;
            rawTotal += job.Encoded[i].Raw;
            StrategyAdapter.CaptureSummary(ship, record);
            record.Position = StrategyInitializer.ClampToDisk(record.Position, job.MaxR);
            if (unitPosition == null) unitPosition = record.Position;
            record.IsPinned = false;
            _shipsByRecordId.Remove(record.Id);
            _bindings.Remove(record.Id);
            if (ship.ExistsInSim(game.Sim))
            {
                game.Sim.Ships.Remove(ship, dispose: false, handleLostShip: false);
                removed++;
            }
        }
        ClearNonLivePins(job.Ships);
        _failedMaterializations.Remove(dematKey);
        _failedDematerializations.Remove(dematKey);
        if (unitPosition.HasValue)
        {
            if (job.Kind == StrategyRecordKind.Fleet)
            {
                for (int i = 0; i < strategy.Fleets.Count; i++) if (strategy.Fleets[i].Id == job.Id) { strategy.Fleets[i].Position = unitPosition.Value; break; }
            }
            else if (job.Kind == StrategyRecordKind.Convoy)
            {
                for (int i = 0; i < strategy.Convoys.Count; i++) if (strategy.Convoys[i].Id == job.Id) { strategy.Convoys[i].Position = unitPosition.Value; break; }
            }
        }
        if (removed > 0)
        {
            double dematMs = (System.Diagnostics.Stopwatch.GetTimestamp() - job.StartedTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            ModEntry.Log("STRAT dematerialize record=" + RecordIdText(job.Kind, job.Id)
                + " ships=" + removed.ToString(CultureInfo.InvariantCulture)
                + " bytes=" + bytes.ToString(CultureInfo.InvariantCulture)
                + " raw=" + rawTotal.ToString(CultureInfo.InvariantCulture)
                + " ms=" + dematMs.ToString("0.0", CultureInfo.InvariantCulture));
        }
    }

    private void DematerializeRecordSync(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, double now)
    {
        long dematStarted = System.Diagnostics.Stopwatch.GetTimestamp();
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
                // H6-3: boost is not serialized; a forced snapshot cancel restores shields first.
                BoostManager.PrepareForSnapshot(ship, now);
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
            double dematMs = (System.Diagnostics.Stopwatch.GetTimestamp() - dematStarted) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            ModEntry.Log("STRAT dematerialize record=" + RecordIdText(kind, recordId)
                + " ships=" + removed.ToString(CultureInfo.InvariantCulture)
                + " bytes=" + bytes.ToString(CultureInfo.InvariantCulture)
                + " raw=" + rawTotal.ToString(CultureInfo.InvariantCulture)
                + " ms=" + dematMs.ToString("0.0", CultureInfo.InvariantCulture));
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
                // as a live strategic ship nor deleted as stale on the next load. H2-m2: if the junk
                // still maps to a strategic ship record, report it lost before stripping the tag so
                // the record cannot "resurrect" from its blueprint/summary.
                if (StrategyLifecycleRules.ShouldNotifyLostOnStrip(StrategyAdapter.FindShipRecord(strategy, shipRecordId, out _) != null))
                {
                    WorldVector2 junkPos = default;
                    try { junkPos = new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y); } catch { }
                    StrategySim.NotifyShipLost(strategy, shipRecordId, strategy.Tick, junkPos);
                    ModEntry.LogOnce("STRAT adopt junk lost ship=" + shipRecordId.ToString(CultureInfo.InvariantCulture));
                }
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
            StrategyAdapter.SyncOwner(ship, record, ownerKind, ownerId);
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
        Func<string, float> strengthOf = key => UnitStrength(strategy, key);
        Func<string, int> factionOf = key => UnitFaction(strategy, key);
        // H1-B2 review blocker: battles must be synced every frame (not only when a ship died).
        // Materialized keys include units whose ships die this frame: a wipe is resolved by
        // CloseForWipedUnits BEFORE Sync may treat the pair as separated.
        List<RealBattleResolution> resolutions;
        if (_battles.ActiveCount > 0 || strategy.PendingPairs.Count > 0)
        {
            var materializedKeys = new List<string>();
            foreach (KeyValuePair<int, LiveRecordBinding> kv in _bindings)
            {
                LiveRecordBinding b = kv.Value;
                if (b.Fleet != null) materializedKeys.Add(RealBattleTracker.UnitKey(StrategyRecordKind.Fleet, b.Fleet.Id));
                else if (b.Convoy != null) materializedKeys.Add(RealBattleTracker.UnitKey(StrategyRecordKind.Convoy, b.Convoy.Id));
            }
            resolutions = _battles.Sync(strategy, materializedKeys, strengthOf, factionOf);
        }
        else
        {
            resolutions = new List<RealBattleResolution>();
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
            ApplyRealBattleResolutions(strategy, state.World!, resolutions);
            return;
        }
        // Deterministic order: several ships lost in one frame must produce the same event IDs
        // and log order regardless of Dictionary enumeration order.
        dead.Sort();
        var losses = new List<ShipLoss>(dead.Count);
        var deadUnits = new Dictionary<int, string>();
        var deadFleets = new Dictionary<int, FleetRecord?>();
        var deadConvoys = new Dictionary<int, ConvoyRecord?>();
        var deadRecords = new Dictionary<int, ShipRecord?>();
        var deadPositions = new Dictionary<int, WorldVector2>();
        var deadOwnerKeys = new Dictionary<int, long>();
        var deadJunk = new Dictionary<int, bool>();
        foreach (int shipRecordId in dead)
        {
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
            deadPositions[shipRecordId] = pos;
            FleetRecord? lostFleet = null;
            ConvoyRecord? lostConvoy = null;
            if (_bindings.TryGetValue(shipRecordId, out LiveRecordBinding? binding))
            {
                lostFleet = binding.Fleet;
                lostConvoy = binding.Convoy;
            }
            deadFleets[shipRecordId] = lostFleet;
            deadConvoys[shipRecordId] = lostConvoy;
            bool junk = IsJunkShip(ship);
            deadJunk[shipRecordId] = junk;
            ShipRecord? record = StrategyAdapter.FindShipRecord(strategy, shipRecordId, out string owner);
            deadRecords[shipRecordId] = record;
            StrategyRecordKind ownerKind = StrategyRecordKind.Fleet;
            int ownerId = 0;
            bool hasOwner = false;
            if (lostFleet != null)
            {
                ownerKind = StrategyRecordKind.Fleet;
                ownerId = lostFleet.Id;
                hasOwner = true;
            }
            else if (lostConvoy != null)
            {
                ownerKind = StrategyRecordKind.Convoy;
                ownerId = lostConvoy.Id;
                hasOwner = true;
            }
            else if (!string.IsNullOrEmpty(owner) && owner.Length > 1
                && int.TryParse(owner.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedId))
            {
                ownerKind = owner[0] == 'C' ? StrategyRecordKind.Convoy : StrategyRecordKind.Fleet;
                ownerId = parsedId;
                hasOwner = true;
            }
            if (hasOwner)
            {
                string unitKey = RealBattleTracker.UnitKey(ownerKind, ownerId);
                deadUnits[shipRecordId] = unitKey;
                deadOwnerKeys[shipRecordId] = MaterializationPlanner.Key(ownerKind, ownerId);
            }
            // H1-n2/H2-M5: player action when a hostile/neutral ship is destroyed near the player's ship.
            if (record != null && state.World != null && IsNearLocalPlayerShip(game, pos))
            {
                int playerFaction = state.World.PlayerFactionId;
                int faction = record.FactionId;
                if (faction != playerFaction && GlobalWar.Core.Factions.FactionModel.IsKnown(faction))
                {
                    StrategySim.RecordPlayerAction(strategy, state.World, GlobalWar.Core.Factions.PlayerActionKind.AttackedFaction, faction, pos, strategy.Tick);
                    ModEntry.Log("STRAT player-action kind=AttackedFaction faction=" + faction.ToString(CultureInfo.InvariantCulture)
                        + " ship=" + shipRecordId.ToString(CultureInfo.InvariantCulture));
                }
            }
            losses.Add(new ShipLoss(shipRecordId, pos));
        }
        // H1-B2: resolve finished battles while both units still exist (ResolveRealBattle contract),
        // then remove ships via the batch API.
        for (int i = 0; i < dead.Count; i++)
        {
            if (deadUnits.TryGetValue(dead[i], out string? unitKey) && unitKey != null)
            {
                _battles.RecordLoss(unitKey);
            }
        }
        var wipedUnits = new List<string>();
        var deadPerUnit = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < dead.Count; i++)
        {
            if (!deadUnits.TryGetValue(dead[i], out string? unitKey) || unitKey == null) continue;
            deadPerUnit.TryGetValue(unitKey, out int count);
            deadPerUnit[unitKey] = count + 1;
        }
        foreach (KeyValuePair<string, int> kv in deadPerUnit)
        {
            int unitShips = UnitShipCount(strategy, kv.Key);
            if (unitShips > 0 && kv.Value >= unitShips)
            {
                wipedUnits.Add(kv.Key);
            }
        }
        wipedUnits.Sort(StringComparer.Ordinal);
        if (wipedUnits.Count > 0)
        {
            resolutions.AddRange(_battles.CloseForWipedUnits(wipedUnits, strengthOf));
        }
        ApplyRealBattleResolutions(strategy, state.World!, resolutions);
        StrategySim.NotifyShipsLost(strategy, losses, strategy.Tick);
        for (int i = 0; i < dead.Count; i++)
        {
            int shipRecordId = dead[i];
            Ship ship = _shipsByRecordId[shipRecordId];
            WorldVector2 pos = deadPositions[shipRecordId];
            _shipsByRecordId.Remove(shipRecordId);
            FleetRecord? lostFleet = deadFleets[shipRecordId];
            ConvoyRecord? lostConvoy = deadConvoys[shipRecordId];
            _bindings.Remove(shipRecordId);
            bool junk = deadJunk[shipRecordId];
            if (junk)
            {
                // Keep the wreck in the world as a plain debris ship (radar shows it as Wreck).
                StripOurTags(ship);
            }
            ShipRecord? record = deadRecords[shipRecordId];
            if (record != null)
            {
                record.IsPinned = false;
            }
            if (deadOwnerKeys.TryGetValue(shipRecordId, out long ownerKey))
            {
                _failedMaterializations.Remove(ownerKey);
            }
            if (lostFleet != null || lostConvoy != null)
            {
                PromoteLead(lostFleet, lostConvoy);
            }
            ModEntry.Log("STRAT shiplost ship=" + shipRecordId.ToString(CultureInfo.InvariantCulture)
                + " tick=" + strategy.Tick.ToString(CultureInfo.InvariantCulture)
                + (junk ? " reason=junk" : ""));
        }
        _liveRevision++;
    }

    private static void ApplyRealBattleResolutions(StrategyState strategy, WorldModel world, List<RealBattleResolution> resolutions)
    {
        for (int i = 0; i < resolutions.Count; i++)
        {
            RealBattleResolution r = resolutions[i];
            if (StrategySim.ResolveRealBattle(strategy, world, r.KindA, r.IdA, r.KindB, r.IdB, r.WinnerFaction, strategy.Tick, r.LostA, r.LostB))
            {
                ModEntry.Log("STRAT realbattle pair=" + r.PairKey
                    + " winner=" + r.WinnerFaction.ToString(CultureInfo.InvariantCulture)
                    + " lostA=" + r.LostA.ToString(CultureInfo.InvariantCulture)
                    + " lostB=" + r.LostB.ToString(CultureInfo.InvariantCulture)
                    + " reason=" + r.Reason);
            }
        }
    }

    private static bool IsNearLocalPlayerShip(GameRoot game, WorldVector2 pos)
    {
        const float RadiusSq = 30_000f * 30_000f;
        if (game.Sim == null) return false;
        foreach (Ship ship in game.Sim.Ships)
        {
            try
            {
                if (ship == null || ship.IsDisposed || IsJunkShip(ship) || !ship.IsLocalPlayerShip) continue;
                Vector2 c = ship.WorldCenter;
                float dx = c.X - pos.X;
                float dy = c.Y - pos.Y;
                if (dx * dx + dy * dy <= RadiusSq) return true;
            }
            catch
            {
                // ignore disposed ship
            }
        }
        return false;
    }

    private static float UnitStrength(StrategyState strategy, string unitKey)
    {
        if (string.IsNullOrEmpty(unitKey) || unitKey.Length < 2) return 0f;
        if (!int.TryParse(unitKey.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) return 0f;
        if (unitKey[0] == 'F')
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == id) return AutoBattle.RawStrength(strategy.Fleets[i].Ships);
            }
        }
        else if (unitKey[0] == 'C')
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == id) return AutoBattle.RawStrength(strategy.Convoys[i].Ships);
            }
        }
        return 0f;
    }

    private static int UnitFaction(StrategyState strategy, string unitKey)
    {
        if (string.IsNullOrEmpty(unitKey) || unitKey.Length < 2) return -1;
        if (!int.TryParse(unitKey.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) return -1;
        if (unitKey[0] == 'F')
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == id) return strategy.Fleets[i].FactionId;
            }
        }
        else if (unitKey[0] == 'C')
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == id) return strategy.Convoys[i].FactionId;
            }
        }
        return -1;
    }

    private static int UnitShipCount(StrategyState strategy, string unitKey)
    {
        if (string.IsNullOrEmpty(unitKey) || unitKey.Length < 2) return 0;
        if (!int.TryParse(unitKey.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) return 0;
        if (unitKey[0] == 'F')
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == id) return strategy.Fleets[i].Ships.Count;
            }
        }
        else if (unitKey[0] == 'C')
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == id) return strategy.Convoys[i].Ships.Count;
            }
        }
        return 0;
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
        var candidates = new List<(long Key, int Id, float Dist, long Bytes, float Hp, bool Protected)>();
        CollectBytesRecords(strategy, ref total, candidates);
        bool changed = false;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].Protected)
            {
                continue;
            }
            if (candidates[i].Dist > StateRetentionMeters)
            {
                if (ClearBytes(strategy, candidates[i].Key))
                {
                    ModEntry.Log("STRAT state prune record=" + RecordLabel(candidates[i].Key, candidates[i].Id)
                        + " reason=far hp=" + candidates[i].Hp.ToString("0.000", CultureInfo.InvariantCulture));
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
        // 2. Enforce the total StateBytes budget by pruning the farthest unprotected records first.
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
            if (candidates[i].Protected)
            {
                continue;
            }
            if (ClearBytes(strategy, candidates[i].Key))
            {
                budget -= candidates[i].Bytes;
                ModEntry.Log("STRAT state prune record=" + RecordLabel(candidates[i].Key, candidates[i].Id)
                    + " reason=cap hp=" + candidates[i].Hp.ToString("0.000", CultureInfo.InvariantCulture));
            }
        }
    }

    private void CollectBytesRecords(StrategyState strategy, ref long total, List<(long Key, int Id, float Dist, long Bytes, float Hp, bool Protected)> candidates)
    {
        HashSet<string> pending = strategy.PendingPairs != null
            ? new HashSet<string>(strategy.PendingPairs, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            long key = MaterializationPlanner.Key(StrategyRecordKind.Fleet, fleet.Id);
            bool protectedRecord = StrategyRuntimeRules.IsProtectedFromPrune(StrategySim.IsPinned(fleet.Ships), IsUnitInPending(pending, "F", fleet.Id), fleet.FactionId == StrategyFactions.CoalitionA);
            AddShipsBytes(fleet.Ships, key, fleet.Id, fleet.Position, protectedRecord, ref total, candidates);
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            long key = MaterializationPlanner.Key(StrategyRecordKind.Convoy, convoy.Id);
            bool protectedRecord = StrategyRuntimeRules.IsProtectedFromPrune(StrategySim.IsPinned(convoy.Ships), IsUnitInPending(pending, "C", convoy.Id), convoy.FactionId == StrategyFactions.CoalitionA);
            AddShipsBytes(convoy.Ships, key, convoy.Id, convoy.Position, protectedRecord, ref total, candidates);
        }
    }

    /// <summary>H6-1: pending real-battle pairs put every live ship of both units into combat (boost cancelled).</summary>
    private void NotifyAiCombatForPendingPairs(GameRoot game, StrategyState strategy, double now)
    {
        if (game.Sim == null || strategy.PendingPairs.Count == 0 || _shipsByRecordId.Count == 0)
        {
            return;
        }
        for (int i = 0; i < strategy.PendingPairs.Count; i++)
        {
            if (!StrategySim.TryParsePairKey(strategy.PendingPairs[i], out StrategyRecordKind kindA, out int idA, out StrategyRecordKind kindB, out int idB))
            {
                continue;
            }
            NotifyAiCombatForUnit(game, strategy, kindA, idA, now);
            NotifyAiCombatForUnit(game, strategy, kindB, idB, now);
        }
    }

    private void NotifyAiCombatForUnit(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int id, double now)
    {
        List<ShipRecord>? ships = null;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++) if (strategy.Fleets[i].Id == id) { ships = strategy.Fleets[i].Ships; break; }
        }
        else if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++) if (strategy.Convoys[i].Id == id) { ships = strategy.Convoys[i].Ships; break; }
        }
        if (ships == null) return;
        for (int i = 0; i < ships.Count; i++)
        {
            if (!_shipsByRecordId.TryGetValue(ships[i].Id, out Ship? ship) || ship == null) continue;
            try
            {
                if (!ship.IsDisposed && ship.ExistsInSim(game.Sim) && !IsJunkShip(ship))
                {
                    BoostManager.NotifyAiCombat(ship, now);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT boost combat error ship=" + ships[i].Id.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private static bool IsUnitInPending(HashSet<string> pending, string prefix, int id)
    {
        if (pending.Count == 0) return false;
        string unitKey = prefix + id.ToString(CultureInfo.InvariantCulture);
        foreach (string pair in pending)
        {
            if (string.IsNullOrEmpty(pair)) continue;
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) continue;
            if (string.Equals(pair.Substring(0, colon), unitKey, StringComparison.Ordinal)
                || string.Equals(pair.Substring(colon + 1), unitKey, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private void AddShipsBytes(List<ShipRecord> ships, long key, int id, WorldVector2 pos, bool protectedRecord, ref long total, List<(long Key, int Id, float Dist, long Bytes, float Hp, bool Protected)> candidates)
    {
        long bytes = 0;
        bool any = false;
        float hpSum = 0f;
        int hpCount = 0;
        for (int i = 0; i < ships.Count; i++)
        {
            if (!string.IsNullOrEmpty(ships[i].StateBytes))
            {
                bytes += ships[i].StateBytes!.Length;
                any = true;
                hpSum += ships[i].HealthFraction;
                hpCount++;
            }
        }
        if (!any)
        {
            return;
        }
        total += bytes;
        float hp = hpCount > 0 ? hpSum / hpCount : 1f;
        candidates.Add((key, id, NearestAnchorDistance(pos), bytes, hp, protectedRecord));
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
            case StrategyRecordKind.Station:
                // H1-M6: stations carry no ShipRecord/StateBytes; nothing to clear (stage 7.1/8).
                return false;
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
            StrategyRecordKind.Station => "S" + id.ToString(CultureInfo.InvariantCulture),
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
