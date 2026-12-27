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

    private struct FailedMaterialization
    {
        public double FailedAt;
        public string Reason;
        public bool Permanent;
    }

    private readonly Dictionary<int, Ship> _shipsByRecordId = new Dictionary<int, Ship>();
    private readonly List<WorldVector2> _anchors = new List<WorldVector2>();
    private readonly Dictionary<long, FailedMaterialization> _failedMaterializations = new Dictionary<long, FailedMaterialization>();
    private string _cachedStateJson = "";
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
    private int _tickLogs;

    public string CachedStateJson => _cachedStateJson;

    public IReadOnlyDictionary<int, Ship> MaterializedShips => _shipsByRecordId;

    public void Bind(GlobalWarSaveState state)
    {
        _shipsByRecordId.Clear();
        _initialized = false;
        RebuildCache(state);
    }

    public void OnGameStarting(GameRoot game, GlobalWarSaveState state, bool loaded)
    {
        _shipsByRecordId.Clear();
        _failedMaterializations.Clear();
        _anchors.Clear();
        _tickAccumulator = 0.0;
        _lastTickTime = -1.0;
        _lastPassSimTime = -1.0;
        _forceFirstPass = true;
        _tickLogs = 0;
        // Events already present in a loaded state were logged before the save; only log new ones.
        _lastLoggedEventId = 0;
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
        if (game.NetManager == null || game.NetManager.IsMultiplayer)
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
        if (loaded)
        {
            AdoptExisting(game, state.Strategy);
        }
        RebuildCache(state);
    }

    public void Update(GameRoot game, GlobalWarSaveState state)
    {
        if (game == null || game.Sim == null || state.Strategy == null || state.World == null)
        {
            return;
        }
        if (game.NetManager == null || game.NetManager.IsMultiplayer)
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
            _tickAccumulator = 0.0;
        }
        double dt = Math.Min(Math.Max(0.0, now - _lastTickTime), 60.0);
        _lastTickTime = now;
        _tickAccumulator += dt;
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
        _anchors.Clear();
        Vector2 cam = game.Sim.Camera.WorldLocation;
        if (state.PlayMode != GlobalWarPlayMode.Observer && state.PlayMode != GlobalWarPlayMode.DevShow)
        {
            foreach (Ship ship in game.Sim.Ships)
            {
                if (ship.IsLocalPlayerShip)
                {
                    Vector2 c = ship.WorldCenter;
                    _anchors.Add(new WorldVector2(c.X, c.Y));
                }
            }
        }
        if (_anchors.Count == 0)
        {
            _anchors.Add(new WorldVector2(cam.X, cam.Y));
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
            var records = new List<PlannerRecord>(strategy.Fleets.Count + strategy.Convoys.Count);
            var pinned = new HashSet<long>();
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                FleetRecord fleet = strategy.Fleets[i];
                long fleetKey = MaterializationPlanner.Key(StrategyRecordKind.Fleet, fleet.Id);
                if (!CanRetryMaterialization(fleetKey, now))
                {
                    continue;
                }
                records.Add(new PlannerRecord
                {
                    Kind = StrategyRecordKind.Fleet,
                    Id = fleet.Id,
                    Position = fleet.Position,
                    ShipCount = fleet.Ships.Count,
                    IsCritical = fleet.FactionId == StrategyFactions.CoalitionA
                });
                if (StrategySim.IsPinned(fleet.Ships))
                {
                    pinned.Add(fleetKey);
                }
            }
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                ConvoyRecord convoy = strategy.Convoys[i];
                long convoyKey = MaterializationPlanner.Key(StrategyRecordKind.Convoy, convoy.Id);
                if (!CanRetryMaterialization(convoyKey, now))
                {
                    continue;
                }
                records.Add(new PlannerRecord
                {
                    Kind = StrategyRecordKind.Convoy,
                    Id = convoy.Id,
                    Position = convoy.Position,
                    ShipCount = convoy.Ships.Count,
                    IsCritical = convoy.FactionId == StrategyFactions.CoalitionA
                });
                if (StrategySim.IsPinned(convoy.Ships))
                {
                    pinned.Add(convoyKey);
                }
            }
            MaterializationPlan plan = MaterializationPlanner.Plan(records, pinned, _anchors);
            for (int i = 0; i < plan.ToDematerialize.Count; i++)
            {
                PlannerRecord rec = plan.ToDematerialize[i];
                DematerializeRecord(game, strategy, rec.Kind, rec.Id, maxR);
            }
            if (plan.ToMaterialize.Count > 0)
            {
                PlannerRecord rec = plan.ToMaterialize[0];
                long key = MaterializationPlanner.Key(rec.Kind, rec.Id);
                if (MaterializeRecord(game, strategy, rec.Kind, rec.Id, maxR, out string failReason))
                {
                    _failedMaterializations.Remove(key);
                }
                else
                {
                    bool permanent = failReason.StartsWith("blueprint missing", StringComparison.Ordinal)
                        || failReason.StartsWith("LoadFullShip returned null", StringComparison.Ordinal)
                        || failReason.StartsWith("empty record", StringComparison.Ordinal);
                    _failedMaterializations[key] = new FailedMaterialization { FailedAt = now, Reason = failReason, Permanent = permanent };
                    if (permanent)
                    {
                        ModEntry.LogOnce("STRAT materialize failed permanent record=" + RecordIdText(rec.Kind, rec.Id) + " " + failReason);
                    }
                }
            }
            PruneStateBytes(strategy);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT pass error: " + ex.GetType().Name + ": " + ex.Message);
        }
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
        return (kind == StrategyRecordKind.Fleet ? "F" : "C") + recordId.ToString(CultureInfo.InvariantCulture);
    }

    private bool MaterializeRecord(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, out string failReason)
    {
        failReason = "";
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        List<ShipRecord>? ships = null;
        WorldVector2 basePos = default;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == recordId)
                {
                    ships = strategy.Fleets[i].Ships;
                    basePos = strategy.Fleets[i].Position;
                    break;
                }
            }
        }
        else
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == recordId)
                {
                    ships = strategy.Convoys[i].Ships;
                    basePos = strategy.Convoys[i].Position;
                    break;
                }
            }
        }
        if (ships == null)
        {
            failReason = "record missing";
            return false;
        }
        if (ships.Count == 0)
        {
            failReason = "empty record";
            return false;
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
                if (s.ExistsInSim(game.Sim))
                {
                    game.Sim.Ships.Remove(s, dispose: true, handleLostShip: false);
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
            rec.IsPinned = true;
            rec.Position = StrategyInitializer.ClampToDisk(new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y), maxR);
            if (rec.StateBytes != null)
            {
                // Live ship carries full state now; clearing the snapshot keeps StateJson small.
                rec.StateBytes = null;
                rec.StateBytesVersion = 0;
            }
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

    private void DematerializeRecord(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR)
    {
        _failedMaterializations.Remove(MaterializationPlanner.Key(kind, recordId));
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
        else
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
        if (ships == null)
        {
            return;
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
                ModEntry.LogOnce("STRAT capture error record=" + RecordIdText(kind, recordId) + " ship=" + record.Id + ": " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
        }
        if (encoded.Count == 0)
        {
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
            if (ship.ExistsInSim(game.Sim))
            {
                game.Sim.Ships.Remove(ship, dispose: false, handleLostShip: false);
                removed++;
            }
        }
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
            else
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
        }
        if (removed > 0)
        {
            ModEntry.Log("STRAT dematerialize record=" + (kind == StrategyRecordKind.Fleet ? "F" : "C") + recordId.ToString(CultureInfo.InvariantCulture)
                + " ships=" + removed.ToString(CultureInfo.InvariantCulture)
                + " bytes=" + bytes.ToString(CultureInfo.InvariantCulture)
                + " raw=" + rawTotal.ToString(CultureInfo.InvariantCulture));
        }
    }

    private void AdoptExisting(GameRoot game, StrategyState strategy)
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
            if (IsJunkShip(ship))
            {
                // A destroyed/reduced ship left as junk must survive as a world wreck, not be adopted
                // as a live strategic ship nor deleted as stale on the next load.
                StripOurTags(ship);
                continue;
            }
            bool hasOurTag = false;
            bool adoptedThis = false;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                string text = tag.ToString();
                if (!StrategyAdapter.TryParseTag(text, out int shipRecordId))
                {
                    continue;
                }
                hasOurTag = true;
                ShipRecord? record = StrategyAdapter.FindShipRecord(strategy, shipRecordId, out _);
                if (record == null)
                {
                    continue;
                }
                if (_shipsByRecordId.ContainsKey(shipRecordId))
                {
                    continue;
                }
                if (!ship.ExistsInSim(game.Sim) || ship.IsDisposed)
                {
                    continue;
                }
                _shipsByRecordId[shipRecordId] = ship;
                record.IsPinned = true;
                adopted++;
                adoptedThis = true;
                break;
            }
            if (hasOurTag && !adoptedThis)
            {
                cleanup.Add(ship);
            }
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
        if ((int)(key >> 32) == (int)StrategyRecordKind.Fleet)
        {
            int id = (int)(uint)key;
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == id)
                {
                    foreach (ShipRecord s in strategy.Fleets[i].Ships)
                    {
                        if (s.StateBytes != null)
                        {
                            s.StateBytes = null;
                            changed = true;
                        }
                    }
                    break;
                }
            }
        }
        else
        {
            int id = (int)(uint)key;
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == id)
                {
                    foreach (ShipRecord s in strategy.Convoys[i].Ships)
                    {
                        if (s.StateBytes != null)
                        {
                            s.StateBytes = null;
                            changed = true;
                        }
                    }
                    break;
                }
            }
        }
        return changed;
    }

    private static string RecordLabel(long key, int id)
    {
        return ((int)(key >> 32) == (int)StrategyRecordKind.Fleet ? "F" : "C") + id.ToString(CultureInfo.InvariantCulture);
    }

    private float NearestAnchorDistance(WorldVector2 pos)
    {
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
