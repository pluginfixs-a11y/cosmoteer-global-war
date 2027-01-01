using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Input;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using GlobalWar.Core.Radar;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Halfling;
using Halfling.Geometry;
using Halfling.Input;

namespace GlobalWar;

/// <summary>
/// Game-side radar/RWR runtime (plan 007a): builds Core entities from real ships + strategic records
/// and drives the deterministic RadarSystem for the local player's observer.
/// </summary>
internal sealed class RadarRuntime
{
    public static RadarTuning Cfg { get; private set; } = new RadarTuning();

    // H4-M2: weak hook to the active runtime for the damage invalidation (BoostPatches -> InvalidateScan).
    private static WeakReference<RadarRuntime>? _activeRuntime;

    private RadarSystem _system = new RadarSystem(Cfg);
    private RadarTuning? _appliedCfg;
    private readonly RadarObserver _observer = new RadarObserver { Key = "player:0", FactionId = 0 };
    private readonly List<RadarEntity> _entities = new List<RadarEntity>();
    private readonly Dictionary<string, RadarMode> _modes = new Dictionary<string, RadarMode>(StringComparer.Ordinal);
    private readonly HashSet<string> _passive = new HashSet<string>(StringComparer.Ordinal);
    private readonly Dictionary<string, CachedScan> _scanCache = new Dictionary<string, CachedScan>(StringComparer.Ordinal);
    // Damage invalidation can fire from sim workers: queue it and drain on the main thread before scans,
    // so a scan cached during the damage tick can never survive an invalidation (no lock on scan path).
    private readonly ConcurrentQueue<Ship> _invalidations = new ConcurrentQueue<Ship>();
    private readonly Dictionary<string, RecordPos> _recordPositions = new Dictionary<string, RecordPos>(StringComparer.Ordinal);
    private readonly Dictionary<string, ContactLogState> _contactLog = new Dictionary<string, ContactLogState>(StringComparer.Ordinal);
    private readonly Dictionary<string, RwrState> _rwrLog = new Dictionary<string, RwrState>(StringComparer.Ordinal);
    private readonly HashSet<string> _contactSeen = new HashSet<string>(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _lockStates = new Dictionary<string, bool>(StringComparer.Ordinal);
    private readonly HashSet<string> _lockSeen = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _staleLockKeys = new List<string>();
    private readonly HashSet<string> _rwrSeen = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _staleLogKeys = new List<string>();
    private readonly List<RadarCoverageCircle> _coverage = new List<RadarCoverageCircle>();
    private readonly List<float> _tickMs = new List<float>(1024);
    private StrategyState? _recordInfoStrategy;
    private long _recordInfoTick = -1;
    private Dictionary<string, ShipRecordInfo>? _recordInfoCache;
    private readonly HashSet<string> _seenRecordInfoKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _pruneRecordInfoKeys = new List<string>();
    private readonly Dictionary<int, string> _shipRecordTagCache = new Dictionary<int, string>();
    private readonly Dictionary<string, ShipRecordInfo> _shipRecordInfoCache = new Dictionary<string, ShipRecordInfo>(StringComparer.Ordinal);
    private WorldModel? _staticWorldRef;
    private StrategyState? _staticStrategyRef;
    private long _staticTick = -1;
    private readonly List<StaticRadarSource> _staticSources = new List<StaticRadarSource>();
    private readonly List<RadarEntity> _staticEntities = new List<RadarEntity>();
    private readonly Dictionary<string, RadarEntity> _staticByKey = new Dictionary<string, RadarEntity>(StringComparer.Ordinal);
    private readonly HashSet<string> _seenStaticKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _pruneStaticKeys = new List<string>();
    private readonly Dictionary<string, RadarEntity> _shipEntities = new Dictionary<string, RadarEntity>(StringComparer.Ordinal);
    private readonly Dictionary<Ship, string> _shipKeyCache = new Dictionary<Ship, string>(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Ship> _seenShips = new HashSet<Ship>(ReferenceEqualityComparer.Instance);
    private readonly List<Ship> _pruneShips = new List<Ship>();
    private readonly HashSet<string> _seenShipKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _liveRecordKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _seenRecordKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _pruneShipKeys = new List<string>();
    private readonly List<string> _pruneRecordKeys = new List<string>();

    // H4-m2: far strategic records are updated in place by key (RadarEntity + int[] reused, 014 pruning kept).
    private sealed class FarRecord
    {
        public readonly RadarEntity Entity = new RadarEntity();
        public int[] ShipIds = Array.Empty<int>();
        public int ShipIdCount;
    }

    private readonly List<FarRecord> _farRecords = new List<FarRecord>();
    private readonly Dictionary<string, FarRecord> _farByKey = new Dictionary<string, FarRecord>(StringComparer.Ordinal);
    private readonly List<string> _farPruneKeys = new List<string>();
    private StrategyState? _farStrategy;
    private long _farTick = -1;
    private double _farLastTime = -1.0;

    // H4-M2: per-step scan priority/budget buffers (reused; pure rules live in Core RadarScanBudget).
    private readonly List<Ship> _stepShips = new List<Ship>();
    private readonly List<string> _stepKeys = new List<string>();
    private readonly List<bool> _stepWrecks = new List<bool>();
    private readonly List<bool> _stepOwn = new List<bool>();
    private readonly List<RadarScanBudget.Request> _scanRequests = new List<RadarScanBudget.Request>();
    private readonly List<int> _fallbackIndices = new List<int>();
    private int _scanCursor;
    private int _scansThisWindow;

    // Cached step context/delegates (no per-step closures or RadarStepContext allocation).
    private readonly RadarStepContext _stepContext = new RadarStepContext();
    private readonly Func<WorldVector2, bool> _inNebulaDelegate;
    private readonly Func<int, int, bool> _isHostileDelegate;
    private SimRoot? _delegateSim;
    private StrategyState? _delegateStrategy;

    private CustomInput? _modeInput;
    private CustomInput? _passiveInput;
    private CustomInput? _lockInput;
    private string _modeInputText = "";
    private string _passiveInputText = "";
    private string _lockInputText = "";
    private string _pinnedObserverKey = "";
    private readonly HashSet<string> _selectedShipKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _pendingSelectedShipKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _lastSelectedShipKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _candKeys = new List<string>();
    private readonly List<Ship> _candShips = new List<Ship>();
    private readonly List<int> _candBlocks = new List<int>();
    private readonly List<float> _candClarity = new List<float>();
    private readonly List<bool> _candActive = new List<bool>();
    private readonly List<float> _candCam = new List<float>();

    private bool _disabledLogged;
    private bool _noObserverLogged;
    private bool _initLogged;
    private bool _enabled;
    private bool _steppedOnce;
    private double _lastLogicalTime = -1.0;
    private double _accumulator;
    private bool _forceStep;
    private string _lastBestKey = "";
    private bool _performanceLogged;
    private double _nextPerfLogTime;
    private double _lastPerfTime;
    /// <summary>7.7-prep (02-B5): n/avg and p99/max must come from the same sample window.</summary>
    private const int MaxTickSamples = 8192;
    private float _tickMsSum;
    private int _tickMsCount;

    public bool Enabled => _enabled;
    public RadarObserver Observer => _observer;
    public IReadOnlyList<RadarEntity> Entities => _entities;
    public RadarTuning Tuning => Cfg;
    public Ship? BestShip { get; private set; }
    public string BestShipKey => _observer.BestShipKey;
    public string BestShipName { get; private set; } = "";
    public RadarMode BestMode { get; private set; } = RadarMode.Cone;
    public float BestRangeMeters => _observer.BestRangeMeters;
    public bool BestHasRadar => _observer.BestRadarBlocks > 0;
    public string? SelectedContactKey { get; set; }

    private struct CachedScan
    {
        public ShipRadarScan Scan;
        public double Time;
    }

    private struct RecordPos
    {
        public double Time;
        public float X;
        public float Y;
    }

    private struct ContactLogState
    {
        public ContactState State;
        public RadarIdentity Identity;
    }

    public RadarRuntime()
    {
        _inNebulaDelegate = InNebulaForStep;
        _isHostileDelegate = IsHostileForStep;
        _activeRuntime = new WeakReference<RadarRuntime>(this);
    }

    /// <summary>
    /// H4-M2 damage hook: BoostPatches.PartHealthChangedPrefix calls this when a part's health changes.
    /// Drops the cached part scan of the ship so the next radar step rescans it immediately instead of
    /// waiting for the 5 s fallback TTL. Static weak hook: targets the active runtime only.
    /// </summary>
    public static void InvalidateScan(Ship? ship)
    {
        if (ship == null) return;
        if (_activeRuntime == null || !_activeRuntime.TryGetTarget(out RadarRuntime? runtime) || runtime == null) return;
        runtime._invalidations.Enqueue(ship);
    }

    private void DrainInvalidations()
    {
        while (_invalidations.TryDequeue(out Ship? ship))
        {
            InvalidateScanCore(ship);
        }
    }

    private void InvalidateScanCore(Ship ship)
    {
        // Only ships already known to the radar have a cache entry; never grow _shipKeyCache from the hook
        // (damage events also fire for ships of other modes / saves).
        if (_shipKeyCache.TryGetValue(ship, out string? key))
        {
            _scanCache.Remove(key);
        }
    }

    private bool InNebulaForStep(WorldVector2 p)
    {
        return RadarEnvironment.InNebula(_delegateSim, new Vector2(p.X, p.Y));
    }

    private bool IsHostileForStep(int a, int b)
    {
        return _delegateStrategy != null && WarSystem.IsHostile(_delegateStrategy, a, b);
    }

    private void EnsureActiveRuntime()
    {
        if (_activeRuntime == null || !_activeRuntime.TryGetTarget(out RadarRuntime? current) || !ReferenceEquals(current, this))
        {
            _activeRuntime = new WeakReference<RadarRuntime>(this);
        }
    }

    public static void Configure(GlobalWarConfig config)
    {
        if (config?.Radar == null) return;
        Cfg = config.Radar;
    }

    public void OnGameStarting(GameRoot? game, GlobalWarSaveState state, bool loaded)
    {
        EnsureActiveRuntime();
        // Drop queued damage invalidations from the previous sim/save: caches are reset below and the Ship refs are stale.
        while (_invalidations.TryDequeue(out _))
        {
        }
        _observer.FactionId = state != null && state.World != null ? state.World.PlayerFactionId : 0;
        _entities.Clear();
        _scanCache.Clear();
        _recordPositions.Clear();
        _contactLog.Clear();
        _lockStates.Clear();
        _lockSeen.Clear();
        _rwrLog.Clear();
        _tickMs.Clear();
        _recordInfoStrategy = null;
        _recordInfoTick = -1;
        _recordInfoCache = null;
        _seenRecordInfoKeys.Clear();
        _pruneRecordInfoKeys.Clear();
        _shipRecordTagCache.Clear();
        _shipRecordInfoCache.Clear();
        _contactSeen.Clear();
        _rwrSeen.Clear();
        _staleLogKeys.Clear();
        _coverage.Clear();
        _enabled = false;
        _disabledLogged = false;
        _staticWorldRef = null;
        _staticStrategyRef = null;
        _staticTick = -1;
        _staticSources.Clear();
        _staticEntities.Clear();
        _staticByKey.Clear();
        _seenStaticKeys.Clear();
        _pruneStaticKeys.Clear();
        _shipEntities.Clear();
        _shipKeyCache.Clear();
        _seenShips.Clear();
        _seenShipKeys.Clear();
        _liveRecordKeys.Clear();
        _pruneShipKeys.Clear();
        _farRecords.Clear();
        _farByKey.Clear();
        _farPruneKeys.Clear();
        _farStrategy = null;
        _farTick = -1;
        _farLastTime = -1.0;
        _stepShips.Clear();
        _stepKeys.Clear();
        _stepWrecks.Clear();
        _stepOwn.Clear();
        _scanRequests.Clear();
        _fallbackIndices.Clear();
        _scanCursor = 0;
        _scansThisWindow = 0;
        _modes.Clear();
        _passive.Clear();
        _observer.Contacts.Clear();
        _observer.Migrations.Clear();
        _observer.Locks.Clear();
        _observer.Rwr.Clear();
        _observer.EnemyTracks.Clear();
        _observer.BestShipKey = "";
        _observer.HasBestShip = false;
        // T43: never carry a sweep timestamp from the previous session/save into the first step.
        _observer.ResetStepState();
        _lastLogicalTime = -1.0;
        _accumulator = 0.0;
        _forceStep = false;
        _steppedOnce = false;
        _lastBestKey = "";
        _initLogged = false;
        _noObserverLogged = false;
        _performanceLogged = false;
        _tickMsSum = 0f;
        _tickMsCount = 0;
        _nextPerfLogTime = 0.0;
        _lastPerfTime = 0.0;
        SelectedContactKey = null;
        BestShip = null;
        BestShipName = "";
        _system = new RadarSystem(Cfg);
        _appliedCfg = Cfg;
        _modeInputText = "";
        _passiveInputText = "";
        _lockInputText = "";
        _modeInput = null;
        _passiveInput = null;
        _lockInput = null;
        _pinnedObserverKey = "";
        _selectedShipKeys.Clear();
        _pendingSelectedShipKeys.Clear();
        _lastSelectedShipKeys.Clear();
        _candKeys.Clear();
        _candShips.Clear();
        _candBlocks.Clear();
        _candClarity.Clear();
        _candActive.Clear();
        _candCam.Clear();
        if (loaded)
        {
            ModEntry.Log("RADAR reset loaded=true tuning ranges=30/45/55/60 mode=" + Cfg.ModeHotkey + " passive=" + Cfg.PassiveHotkey);
        }
    }

    public void Update(GameRoot game, GlobalWarSaveState state)
    {
        if (game == null || game.Sim == null || state == null)
        {
            return;
        }
        EnsureActiveRuntime();
        DrainInvalidations();
        _observer.FactionId = state.World != null ? state.World.PlayerFactionId : 0;
        if (game.NetManager != null && game.NetManager.IsMultiplayer)
        {
            _enabled = false;
            if (!_disabledLogged)
            {
                _disabledLogged = true;
                // T40: entering multiplayer must not leave the last SP picture/selection in the observer.
                _observer.Contacts.Clear();
                _observer.Locks.Clear();
                _observer.Rwr.Clear();
                _observer.EnemyTracks.Clear();
                _observer.Migrations.Clear();
                _observer.BestShipKey = "";
                _observer.HasBestShip = false;
                _lastBestKey = "";
                SelectedContactKey = null;
                // Bugfix (iceman-08 minor): never leave SP lock log state across the MP transition.
                _lockStates.Clear();
                _lockSeen.Clear();
                BestShip = null;
                BestShipName = "";
                ModEntry.Log("RADAR disabled reason=multiplayer");
            }
            RadarGui.UpdateVisibility(game, this);
            return;
        }
        _disabledLogged = false;
        // Review-3 nit: apply config after the MP early-return so _forceStep is never set in a
        // multiplayer session (where radar never steps and the flag would stay set).
        ApplyConfigIfChanged();

        double time = game.Sim.LogicalTime.Seconds;
        if (_lastLogicalTime < 0.0 || time < _lastLogicalTime)
        {
            // First update, new game/load or a logical time rewind: never carry stale accumulators
            // or record velocity samples across the discontinuity.
            _lastLogicalTime = time;
            _accumulator = 0.0;
            _farLastTime = -1.0;
            _farStrategy = null;
            _farTick = -1;
            _recordPositions.Clear();
            // Scan cache entries carry old logical timestamps; drop them and restart the round-robin cursor.
            _scanCache.Clear();
            _scanCursor = 0;
            // T43: a time rewind must not feed a negative dt / reverse sweep into the observer.
            _observer.ResetStepState();
        }
        double dtLogical = time - _lastLogicalTime;
        _lastLogicalTime = time;
        if (dtLogical < 0.0) dtLogical = 0.0;
        if (dtLogical > 2.0) dtLogical = 2.0;

        // 018 (F01): a selection change must re-pin the observer BEFORE hotkeys/clicks are handled,
        // also while paused (dtLogical == 0 skips the regular step loop).
        bool selectionChanged = false;
        if (game.Sim != null)
        {
            FillSelectedShipKeys(game.Sim, _pendingSelectedShipKeys);
            if (!_pendingSelectedShipKeys.SetEquals(_lastSelectedShipKeys))
            {
                selectionChanged = true;
                _lastSelectedShipKeys.Clear();
                foreach (string key in _pendingSelectedShipKeys)
                {
                    _lastSelectedShipKeys.Add(key);
                }
            }
        }
        EnsureInputs();
        // beam-01/iceman-06 perf (Goldfish minor): observer contacts/locks/RWR only change inside Step,
        // so the three log passes run once per frame when any Step branch actually executed.
        bool didStep = false;
        if (selectionChanged && _steppedOnce)
        {
            // Review 018: a zero-dt pin step must not advance LastStepTime to the current time; otherwise
            // the regular steps of this same frame (stepTime = time - accumulator) look like a rewind
            // to the Core and lose one tick of progress on every selection change. Keep the previous
            // time (dt=0, no sweep); if it is unknown (ResetStepState) or ahead, fall back to the
            // frame's start time (time - dtLogical <= time).
            double pinTime = double.IsFinite(_observer.LastStepTime) && _observer.LastStepTime <= time
                ? _observer.LastStepTime
                : time - dtLogical;
            Step(game, state, pinTime, 0f);
            didStep = true;
        }
        HandleHotkeys(game, state);

        if (!_steppedOnce)
        {
            // Build the initial picture even when the game loads paused (dt=0), so the panel is visible.
            _steppedOnce = true;
            Step(game, state, time, 0f);
            didStep = true;
        }

        // Logical time follows game speed and freezes on pause. During a pause dtLogical is 0:
        // no steps, no new contacts, no progress; sweep/jitter/RWR animation use the same clock in GUI.
        _accumulator += dtLogical;
        float interval = Math.Max(0.02f, Cfg.TickIntervalSeconds);
        int guard = 0;
        while (_accumulator >= interval && guard < 16)
        {
            _accumulator -= interval;
            guard++;
            double stepTime = time - _accumulator;
            Step(game, state, stepTime, interval);
            didStep = true;
        }
        if (_accumulator > interval * 4.0)
        {
            // Drop an unreasonably large tail after a long hitch instead of bursting steps later.
            _accumulator = 0.0;
        }
        if (_forceStep)
        {
            // Mode/passive toggled while paused (dt=0): apply it to the observer immediately so the
            // panel, FOV and RWR reflect the change without waiting for the pause to end. A zero-dt
            // step does not create contacts or progress anything.
            Step(game, state, time, 0f);
            didStep = true;
        }
        if (didStep)
        {
            UpdateContactLog();
            UpdateLockLog();
            UpdateRwrLog();
        }
        LogPerformance(time);
        RadarGui.UpdateVisibility(game, this);
        // T72: radar clicks are consumed in Gui.Input (RadarGui.OnAfterFrameInput), not in Update.
    }

    /// <summary>
    /// T68: live config applies a new RadarTuning instance (Configure replaces Cfg). Drop the RadarSystem
    /// and every 1 Hz/static/ship cache derived from the old tuning so ranges/modes take effect at once.
    /// </summary>
    private void ApplyConfigIfChanged()
    {
        if (ReferenceEquals(_appliedCfg, Cfg))
        {
            return;
        }
        _appliedCfg = Cfg;
        _system = new RadarSystem(Cfg);
        _recordInfoStrategy = null;
        _recordInfoTick = -1;
        _recordInfoCache = null;
        _seenRecordInfoKeys.Clear();
        _pruneRecordInfoKeys.Clear();
        _shipRecordTagCache.Clear();
        _shipRecordInfoCache.Clear();
        _staticWorldRef = null;
        _staticStrategyRef = null;
        _staticTick = -1;
        _staticSources.Clear();
        _staticEntities.Clear();
        _staticByKey.Clear();
        _seenStaticKeys.Clear();
        _pruneStaticKeys.Clear();
        _farRecords.Clear();
        _farByKey.Clear();
        _farPruneKeys.Clear();
        _farStrategy = null;
        _farTick = -1;
        _farLastTime = -1.0;
        _shipEntities.Clear();
        _shipKeyCache.Clear();
        _seenShips.Clear();
        _seenShipKeys.Clear();
        _liveRecordKeys.Clear();
        _pruneShipKeys.Clear();
        _modes.Clear();
        _passive.Clear();
        _scanCache.Clear();
        _scanRequests.Clear();
        _fallbackIndices.Clear();
        _scanCursor = 0;
        _scansThisWindow = 0;
        _recordPositions.Clear();
        _coverage.Clear();
        // 017 (R14): drop sweep/time continuity of the observer after a live tuning swap.
        _observer.ResetStepState();
        // Bugfix (iceman-08 minor): drop lock log state and the visible picture too so the next tick
        // cannot suppress transitions as "already seen" or keep contacts built from the old tuning.
        _lockStates.Clear();
        _lockSeen.Clear();
        _contactLog.Clear();
        _rwrLog.Clear();
        _observer.Contacts.Clear();
        _observer.Locks.Clear();
        _observer.Rwr.Clear();
        _observer.EnemyTracks.Clear();
        _observer.Migrations.Clear();
        // T68-fix: _modes was cleared (back to Cone), so force the next Step to refresh BestMode/labels/log;
        // _forceStep makes that happen even while the game is paused (zero-dt step at the end of Update).
        _initLogged = false;
        _lastBestKey = "";
        _forceStep = true;
        ModEntry.Log("RADAR config applied ranges=30/45/55/60 mode=" + Cfg.ModeHotkey + " passive=" + Cfg.PassiveHotkey + " lock=" + Cfg.LockHotkey);
    }

    /// <summary>Collects the local non-wreck ships currently selected by the player (shared by Update and Step).</summary>
    private void FillSelectedShipKeys(SimRoot sim, HashSet<string> dest)
    {
        dest.Clear();
        try
        {
            if (sim == null || sim.PlayerInput == null) return;
            foreach (Ship selectedShip in sim.PlayerInput.SelectedShips)
            {
                if (selectedShip == null) continue;
                if (!selectedShip.ExistsInSim(sim)) continue;
                if (IsWreckShip(selectedShip)) continue;
                if (!selectedShip.IsLocalPlayerShip) continue;
                dest.Add(GetShipKey(selectedShip));
            }
        }
        catch
        {
            dest.Clear();
        }
    }

    private void EnsureInputs()
    {
        if (_modeInput == null || _modeInputText != Cfg.ModeHotkey)
        {
            _modeInputText = Cfg.ModeHotkey;
            if (!RadarHotkey.TryCreate(Cfg.ModeHotkey, InputContexts.SIM, out _modeInput))
            {
                ModEntry.Log("RADAR hotkey error mode='" + Cfg.ModeHotkey + "'");
                _modeInput = null;
            }
        }
        if (_passiveInput == null || _passiveInputText != Cfg.PassiveHotkey)
        {
            _passiveInputText = Cfg.PassiveHotkey;
            if (!RadarHotkey.TryCreate(Cfg.PassiveHotkey, InputContexts.SIM, out _passiveInput))
            {
                ModEntry.Log("RADAR hotkey error passive='" + Cfg.PassiveHotkey + "'");
                _passiveInput = null;
            }
        }
        if (_lockInput == null || _lockInputText != Cfg.LockHotkey)
        {
            _lockInputText = Cfg.LockHotkey;
            if (!RadarHotkey.TryCreate(Cfg.LockHotkey, InputContexts.SIM, out _lockInput))
            {
                ModEntry.Log("RADAR hotkey error lock='" + Cfg.LockHotkey + "'");
                _lockInput = null;
            }
        }
    }

    private void HandleHotkeys(GameRoot game, GlobalWarSaveState state)
    {
        if (_modeInput == null && _passiveInput == null && _lockInput == null)
        {
            return;
        }
        if (BestShip == null || !_observer.HasBestShip)
        {
            return;
        }
        if (!RadarGui.ShouldShowRadar(game, this))
        {
            return;
        }
        if (_modeInput != null && _modeInput.WasPressed)
        {
            CycleMode();
        }
        if (_passiveInput != null && _passiveInput.WasPressed)
        {
            TogglePassive();
        }
        if (_lockInput != null && _lockInput.WasPressed && !string.IsNullOrEmpty(SelectedContactKey)
            && _observer.Contacts.TryGetValue(SelectedContactKey, out RadarContact? selected)
            && (RadarView.CanLock(selected) || RadarView.TryGetLock(_observer, SelectedContactKey, out _)))
        {
            ToggleLock(SelectedContactKey);
        }
    }

    /// <summary>017: toggles the player lock on a contact (hotkey Y or the contact card button).</summary>
    public bool ToggleLock(string? key)
    {
        if (string.IsNullOrEmpty(key) || !_observer.HasBestShip)
        {
            return false;
        }
        bool ok = _system.TryTogglePlayerLock(_observer, key, out string reason);
        string action = ok ? (reason == "released" ? "released" : "locking") : "rejected";
        ModEntry.Log("RADAR lock key=" + key + " action=" + action + " reason=" + reason);
        if (ok)
        {
            if (reason == "released")
            {
                // Manual release is already logged; keep UpdateLockLog from logging a duplicate "lost".
                _lockStates.Remove(key);
            }
            else
            {
                _lockStates[key] = false;
            }
        }
        return ok;
    }

    /// <summary>Cycles Cone -> Hemisphere -> Sphere for the best radar ship (hotkey O and panel click).</summary>
    public void CycleMode()
    {
        if (BestShip == null || !_observer.HasBestShip)
        {
            return;
        }
        if (_observer.BestRadarBlocks <= 0)
        {
            // Cabin radar is a fixed 360-degree 5 km circle (owner answer 13): nothing to cycle.
            ModEntry.Log("RADAR mode ignored ship=" + _observer.BestShipKey + " reason=cabin_fixed");
            return;
        }
        string key = _observer.BestShipKey;
        RadarMode current = _modes.TryGetValue(key, out RadarMode m) ? m : RadarMode.Cone;
        RadarMode next = current == RadarMode.Cone ? RadarMode.Hemisphere : current == RadarMode.Hemisphere ? RadarMode.Sphere : RadarMode.Cone;
        _modes[key] = next;
        _forceStep = true;
        ModEntry.Log("RADAR mode ship=" + key + " mode=" + next + " range=" + FormatMeters(Cfg.RangeForBlocks(BestRadarBlocksFor(key)) * RadarGeometry.ModeRangeFactor(next, Cfg)));
    }

    /// <summary>Toggles active/passive radar for the best radar ship (hotkey Shift+O and panel click).</summary>
    public void TogglePassive()
    {
        // Passive also works for cabin-only ships: it turns the 5 km cabin circle off/on.
        if (BestShip == null || !_observer.HasBestShip)
        {
            return;
        }
        string key = _observer.BestShipKey;
        bool nowPassive;
        if (_passive.Contains(key))
        {
            _passive.Remove(key);
            nowPassive = false;
        }
        else
        {
            _passive.Add(key);
            nowPassive = true;
        }
        _forceStep = true;
        ModEntry.Log("RADAR passive ship=" + key + " on=" + (nowPassive ? "1" : "0"));
    }

    private int BestRadarBlocksFor(string key)
    {
        for (int i = 0; i < _entities.Count; i++)
        {
            RadarEntity e = _entities[i];
            if (e.Key == key) return e.RadarBlocks;
        }
        return 0;
    }

    private void Step(GameRoot game, GlobalWarSaveState state, double time, float dt)
    {
        _forceStep = false;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        SimRoot sim = game.Sim;
        WorldModel? world = state.World;
        StrategyState? strategy = state.Strategy;
        if (!ReferenceEquals(_system.Tuning, Cfg))
        {
            _system = new RadarSystem(Cfg);
        }
        if (world != null)
        {
            // I3-minor: the observer faction follows the world's player faction (0/1), not a hard-coded A.
            _observer.FactionId = world.PlayerFactionId;
        }
        Vector2 camera = sim.Camera != null ? sim.Camera.WorldLocation : Vector2.Zero;

        _entities.Clear();
        // Caches keyed by the 1 Hz strategy tick: avoids rebuilding ~800 record infos and 40+ static
        // sources 10 times per second (radar tick budget, docs/Tech_Radar.md). H4-m2: the ShipRecordInfo
        // map and its objects are updated in place by tag instead of being recreated every tick.
        Dictionary<string, ShipRecordInfo> recordInfo;
        if (strategy != null && ReferenceEquals(_recordInfoStrategy, strategy) && _recordInfoTick == strategy.Tick && _recordInfoCache != null)
        {
            recordInfo = _recordInfoCache;
        }
        else
        {
            if (_recordInfoCache == null) _recordInfoCache = new Dictionary<string, ShipRecordInfo>(StringComparer.Ordinal);
            UpdateRecordInfo(strategy, _recordInfoCache);
            recordInfo = _recordInfoCache;
            _recordInfoStrategy = strategy;
            _recordInfoTick = strategy != null ? strategy.Tick : -1;
        }
        // Far strategic records (no materialized ships yet) as single contacts; rebuilt once per
        // 1 Hz strategy tick and reused between radar ticks (avoids ~300 entities/allocations at 10 Hz).
        // Added after the ship loop below so a live ship entity with the same RecordKey suppresses
        // the far record (no duplicate source/contact/RWR during materialization desync).
        UpdateFarRecords(strategy, time);

        // Static stations/towers from strategy + neutral world points. H4-m2: RadarEntity objects are
        // reused by source key (fields updated in place once per 1 Hz strategy tick).
        if (world != null)
        {
            long staticTick = strategy != null ? strategy.Tick : -1;
            if (!ReferenceEquals(_staticWorldRef, world) || !ReferenceEquals(_staticStrategyRef, strategy) || _staticTick != staticTick)
            {
                _staticSources.Clear();
                _staticSources.AddRange(WorldRadarSources.Build(world, strategy, Cfg));
                _staticEntities.Clear();
                _seenStaticKeys.Clear();
                for (int i = 0; i < _staticSources.Count; i++)
                {
                    StaticRadarSource src = _staticSources[i];
                    if (!_staticByKey.TryGetValue(src.Key, out RadarEntity? e) || e == null)
                    {
                        e = new RadarEntity { Key = src.Key };
                        _staticByKey[src.Key] = e;
                    }
                    e.Key = src.Key;
                    e.Kind = src.Kind;
                    e.FactionId = src.FactionId;
                    e.Position = src.Position;
                    e.HeadingRadians = 0f;
                    e.Velocity = new WorldVector2(0f, 0f);
                    e.Signal = src.IsTower ? Cfg.SignalTower : Cfg.SignalStation;
                    e.RecordKey = src.Key;
                    e.Name = "";
                    e.PartCount = 0;
                    e.ShipCount = 1;
                    e.Power = 0f;
                    e.RadarBlocks = 1;
                    e.Mode = RadarMode.Sphere;
                    e.StaticRangeMeters = src.RangeMeters;
                    e.Active = true;
                    e.IsStation = true;
                    e.IsAlive = src.IsAlive;
                    e.IsObserverOwn = false;
                    e.IsAbstract = false;
                    e.ClassName = src.IsTower ? "Tower" : "Station";
                    // Stage 007a deviation (documented in docs/Tech_Radar.md): static stations/towers feed
                    // fog coverage and enemy RWR but are not own contact sources yet. With 104 own stations
                    // the station network produced 178 contacts on the best ship's 5 km panel; sharing
                    // station pictures properly is deferred to 007c.
                    _staticEntities.Add(e);
                    _seenStaticKeys.Add(src.Key);
                }
                if (_staticByKey.Count > _seenStaticKeys.Count + 16)
                {
                    _pruneStaticKeys.Clear();
                    foreach (string cachedKey in _staticByKey.Keys)
                    {
                        if (!_seenStaticKeys.Contains(cachedKey)) _pruneStaticKeys.Add(cachedKey);
                    }
                    for (int i = 0; i < _pruneStaticKeys.Count; i++) _staticByKey.Remove(_pruneStaticKeys[i]);
                }
                _staticWorldRef = world;
                _staticStrategyRef = strategy;
                _staticTick = staticTick;
            }
            for (int i = 0; i < _staticEntities.Count; i++)
            {
                RadarEntity e = _staticEntities[i];
                if (e.IsAlive) _entities.Add(e);
            }
        }

        // Real ships in Sim (materialized strategic ships, player ships, stations-as-ships, etc.).
        // RadarEntity objects are reused per ship key (fields overwritten every tick) so the 10 Hz path
        // does not allocate hundreds of objects per step.
        Ship? bestShip = null;
        string bestKey = "";
        _seenShipKeys.Clear();
        _liveRecordKeys.Clear();
        _seenShips.Clear();
        _stepShips.Clear();
        _stepKeys.Clear();
        _stepWrecks.Clear();
        _stepOwn.Clear();
        _scanRequests.Clear();
        _candKeys.Clear();
        _candShips.Clear();
        _candBlocks.Clear();
        _candClarity.Clear();
        _candActive.Clear();
        _candCam.Clear();
        // 017 (R09): the observer is pinned to the ship the player selected (Sim.PlayerInput.SelectedShips,
        // including a 0-block cabin). Without a selected local ship the previous pin stays alive.
        FillSelectedShipKeys(sim, _selectedShipKeys);
        foreach (Ship ship in sim.Ships)
        {
            if (ship == null) continue;
            // 7.4: a materialized station is represented by its static station record source
            // (station:<id>); skip its ship entity so the radar never shows a duplicate contact.
            if (IsStationShip(ship)) continue;
            bool alive;
            try
            {
                alive = ship.ExistsInSim(sim);
            }
            catch
            {
                alive = false;
            }
            if (!alive) continue;
            string key = GetShipKey(ship);
            bool wreck = IsWreckShip(ship);
            bool own = !wreck && ship.IsLocalPlayerShip;
            int partCount = ship.Parts != null ? ship.Parts.Count : 0;
            bool hasCache = _scanCache.TryGetValue(key, out CachedScan cached);
            bool cachedEmitter = hasCache && cached.Scan.RadarBlocks > 0;
            bool partChanged = hasCache && cached.Scan.PartSignature != partCount;
            float age = hasCache ? (float)(time - cached.Time) : 0f;
            _scanRequests.Add(new RadarScanBudget.Request(
                _stepShips.Count,
                isOwn: own,
                isBest: string.Equals(key, _observer.BestShipKey, StringComparison.Ordinal),
                cachedEmitter: cachedEmitter,
                hasCache: hasCache,
                invalidated: false,
                partChanged: partChanged,
                ageSeconds: age));
            _stepShips.Add(ship);
            _stepKeys.Add(key);
            _stepWrecks.Add(wreck);
            _stepOwn.Add(own);
            _seenShips.Add(ship);
        }
        // H4-M2 scan budget: own ships, best, emitters, new keys and damage-invalidated ships scan
        // immediately (no limit); everything else refreshes round-robin (<=4 scans per step, 5 s TTL).
        for (int i = 0; i < _scanRequests.Count; i++)
        {
            if (RadarScanBudget.ShouldScanImmediate(_scanRequests[i]))
            {
                ScanAndCache(_stepShips[i], _stepKeys[i], time);
            }
        }
        int fallbackCount = RadarScanBudget.SelectFallback(_scanRequests, ref _scanCursor, RadarScanBudget.MaxFallbackScansPerStep, _fallbackIndices);
        for (int i = 0; i < fallbackCount; i++)
        {
            int index = _fallbackIndices[i];
            ScanAndCache(_stepShips[index], _stepKeys[index], time);
        }
        for (int index = 0; index < _stepShips.Count; index++)
        {
            Ship ship = _stepShips[index];
            string key = _stepKeys[index];
            bool wreck = _stepWrecks[index];
            bool own = _stepOwn[index];
            ShipRadarScan scan = _scanCache.TryGetValue(key, out CachedScan cachedScan)
                ? cachedScan.Scan
                : RadarShipScanner.Scan(ship);
            int faction = FactionForShip(ship, wreck);
            Vector2 pos = ship.DetWorldCenter;
            // Nose direction in world radians (DetRotation alone misses the ship's FlightDirection,
            // which is 90 deg for a standard up-facing blueprint; owner correction 27.12.2026).
            float rotation = (float)ship.DetWorldFlightDirection;
            Vector2 vel = Vector2.Zero;
            try
            {
                if (ship.Physics?.Body != null) vel = ship.Physics.Body.LinearVelocity;
            }
            catch
            {
                vel = Vector2.Zero;
            }
            RadarMode mode = _modes.TryGetValue(key, out RadarMode storedMode) ? storedMode : RadarMode.Cone;
            bool passive = _passive.Contains(key);
            float signal;
            string recordKey = "";
            RadarTargetKind kind = RadarTargetKind.Ship;
            string className = "Ship";
            string name = scan.Name;
            int partCount = scan.PartCount;
            int shipCount = 1;
            float power = 0f;
            if (wreck)
            {
                // Junk/remnants (PlayerIndex -3): debris marker, neutral non-threat, no emission/RWR/lock.
                faction = StrategyFactions.Neutral;
                kind = RadarTargetKind.Wreck;
                className = "Wreck";
                name = "";
                signal = MathF.Max(0.15f, RadarShipScanner.SignalForNonStrategicShip(ship, Cfg) * 0.75f);
            }
            else if (TryGetShipRecordInfo(ship, key, recordInfo, out ShipRecordInfo info))
            {
                signal = info.RecordSignal;
                recordKey = info.RecordKey;
                faction = info.FactionId;
                className = info.ClassName;
                name = info.Name;
                power = info.RecordPower;
            }
            else
            {
                signal = RadarShipScanner.SignalForNonStrategicShip(ship, Cfg);
            }
            // Best radar/observer: only ships commandable by the local player (plan 007, answer 22),
            // not allied faction ships (materialized fleets with PlayerIndex 300/301 etc.).
            if (!_shipEntities.TryGetValue(key, out RadarEntity? entity) || entity == null)
            {
                entity = new RadarEntity { Key = key };
                _shipEntities[key] = entity;
            }
            entity.Key = key;
            entity.Kind = kind;
            entity.FactionId = faction;
            entity.Position = new WorldVector2(pos.X, pos.Y);
            entity.HeadingRadians = rotation;
            entity.Velocity = new WorldVector2(vel.X, vel.Y);
            entity.Signal = signal;
            entity.RecordKey = recordKey;
            if (!string.IsNullOrEmpty(recordKey)) _liveRecordKeys.Add(recordKey);
            entity.Name = name;
            entity.ClassName = className;
            entity.PartCount = partCount;
            entity.ShipCount = shipCount;
            entity.Power = power;
            entity.RadarBlocks = wreck ? 0 : scan.RadarBlocks;
            entity.Mode = mode;
            entity.Active = !passive && !wreck;
            entity.IsStation = false;
            entity.StaticRangeMeters = 0f;
            entity.IsAlive = true;
            entity.IsObserverOwn = own;
            _entities.Add(entity);
            _seenShipKeys.Add(key);
            if (own && scan.RadarBlocks >= 0)
            {
                int blocks = scan.RadarBlocks;
                float clarity = blocks > 0 ? RadarGeometry.ModeClarityFactor(mode, Cfg) : Cfg.CabinClarity;
                float camDist = (pos - camera).LengthSquared;
                _candKeys.Add(key);
                _candShips.Add(ship);
                _candBlocks.Add(blocks);
                _candClarity.Add(clarity);
                _candActive.Add(!passive);
                _candCam.Add(camDist);
            }
        }

        // 017 (R09): pin-aware observer choice. Priority:
        // 1) if the player has selected local ship(s): keep the pin when it is among them, otherwise the
        //    best selected ship by blocks > clarity > key (passive never demotes the pinned ship);
        // 2) no selected local ships: keep the alive pin; otherwise the legacy active > blocks > clarity >
        //    closer to camera > key order (first pick or the pinned ship died).
        int chosen = -1;
        int pinIdx = -1;
        for (int i = 0; i < _candKeys.Count; i++)
        {
            if (string.Equals(_candKeys[i], _pinnedObserverKey, StringComparison.Ordinal))
            {
                pinIdx = i;
                break;
            }
        }
        if (_selectedShipKeys.Count > 0)
        {
            if (pinIdx >= 0 && _selectedShipKeys.Contains(_pinnedObserverKey))
            {
                chosen = pinIdx;
            }
            else
            {
                for (int i = 0; i < _candKeys.Count; i++)
                {
                    if (!_selectedShipKeys.Contains(_candKeys[i])) continue;
                    if (chosen < 0 || BetterPinnedCandidate(i, chosen)) chosen = i;
                }
            }
        }
        if (chosen < 0 && _selectedShipKeys.Count == 0 && pinIdx >= 0)
        {
            chosen = pinIdx;
        }
        if (chosen < 0)
        {
            for (int i = 0; i < _candKeys.Count; i++)
            {
                if (chosen < 0 || BetterLegacyCandidate(i, chosen)) chosen = i;
            }
        }
        if (chosen >= 0)
        {
            bestKey = _candKeys[chosen];
            bestShip = _candShips[chosen];
            _pinnedObserverKey = bestKey;
        }

        // Drop cached entities/caches of ships that left Sim (dematerialized/destroyed) without
        // scanning every tick; bounds _scanCache/_modes/_passive growth over long sessions.
        if (_shipEntities.Count > _seenShipKeys.Count + 64)
        {
            _pruneShipKeys.Clear();
            foreach (string cachedKey in _shipEntities.Keys)
            {
                if (!_seenShipKeys.Contains(cachedKey)) _pruneShipKeys.Add(cachedKey);
            }
            for (int i = 0; i < _pruneShipKeys.Count; i++)
            {
                string gone = _pruneShipKeys[i];
                _shipEntities.Remove(gone);
                _scanCache.Remove(gone);
                _modes.Remove(gone);
                _passive.Remove(gone);
                _shipRecordInfoCache.Remove(gone);
            }
        }
        if (_shipKeyCache.Count > _seenShips.Count + 64)
        {
            _pruneShips.Clear();
            foreach (Ship cachedShip in _shipKeyCache.Keys)
            {
                if (!_seenShips.Contains(cachedShip)) _pruneShips.Add(cachedShip);
            }
            for (int i = 0; i < _pruneShips.Count; i++) _shipKeyCache.Remove(_pruneShips[i]);
        }

        // Far strategic records not represented by a live ship entity in this tick.
        for (int i = 0; i < _farRecords.Count; i++)
        {
            FarRecord farRecord = _farRecords[i];
            RadarEntity far = farRecord.Entity;
            if (_liveRecordKeys.Contains(far.Key)) continue;
            bool materialized = false;
            int[] shipIds = farRecord.ShipIds;
            for (int k = 0; k < farRecord.ShipIdCount; k++)
            {
                if (_strategyMaterialized.ContainsKey(shipIds[k]))
                {
                    materialized = true;
                    break;
                }
            }
            if (!materialized) _entities.Add(far);
        }

        if (bestShip == null || string.IsNullOrEmpty(bestKey))
        {
            _pinnedObserverKey = "";
            _observer.BestShipKey = "";
            _observer.HasBestShip = false;
            _observer.Contacts.Clear();
            _observer.Locks.Clear();
            _observer.Rwr.Clear();
            _observer.EnemyTracks.Clear();
            _observer.Migrations.Clear();
            // Bugfix (iceman-08 major/minor): drop sweep/time continuity and lock log state when the
            // observer is lost, otherwise the next observer resumes with a stale step dt/last time
            // and logs a false "released reason=lost".
            _observer.ResetStepState();
            _lockStates.Clear();
            _lockSeen.Clear();
            SelectedContactKey = null;
            BestShip = null;
            BestShipName = "";
            _enabled = false;
            if (!_noObserverLogged)
            {
                _noObserverLogged = true;
                ModEntry.Log("RADAR no observer (no local player ships)");
            }
            return;
        }
        _noObserverLogged = false;
        string previousBestKey = _observer.BestShipKey;
        if (!string.IsNullOrEmpty(previousBestKey) && !string.Equals(previousBestKey, bestKey, StringComparison.Ordinal))
        {
            // 017 (R09): old bearings/ranges/locks belong to another ship: drop the picture on a real switch.
            _observer.Contacts.Clear();
            _observer.Locks.Clear();
            _observer.Rwr.Clear();
            _observer.EnemyTracks.Clear();
            _observer.Migrations.Clear();
            foreach (string lockKey in _lockStates.Keys)
            {
                ModEntry.Log("RADAR lock key=" + lockKey + " action=released reason=observer");
            }
            _lockStates.Clear();
            _lockSeen.Clear();
            SelectedContactKey = null;
            _observer.ResetStepState();
            ModEntry.Log("RADAR observer changed old=" + previousBestKey + " new=" + bestKey + " reason=pin");
        }
        _observer.BestShipKey = bestKey;
        BestShip = bestShip;
        _enabled = true;
        // Ensure best entity reflects current mode/passive state. H4-m1/H4-m2: the step context and its
        // delegates are cached (no per-step closures or context allocation).
        _delegateSim = sim;
        _delegateStrategy = strategy;
        RadarStepContext ctx = _stepContext;
        ctx.Time = time;
        ctx.Dt = dt;
        ctx.Entities = _entities;
        ctx.InNebula = _inNebulaDelegate;
        // Stage 6 (O-8): after capitulation the coalitions are no longer enemies; radar
        // contacts/RWR/lock follow WarSystem.IsHostile instead of the static matrix.
        ctx.IsHostile = strategy != null ? _isHostileDelegate : null;
        ctx.Tuning = Cfg;
        _system.Step(_observer, ctx);
        if (!string.IsNullOrEmpty(SelectedContactKey) && !_observer.Contacts.ContainsKey(SelectedContactKey))
        {
            // Selection lost its contact: follow the Core's record->ship migration when there is one,
            // otherwise clear it (never guess a sibling ship, never keep a dead key).
            string oldKey = SelectedContactKey;
            if (_observer.Migrations.TryGetValue(oldKey, out string? migratedKey) && _observer.Contacts.ContainsKey(migratedKey))
            {
                SelectedContactKey = migratedKey;
                ModEntry.Log("RADAR select remap old=" + oldKey + " new=" + migratedKey);
            }
            else
            {
                // Migrated contact no longer exists (e.g. destroyed before the move): drop selection
                // instead of jumping to a sibling ship that shares the same RecordKey.
                SelectedContactKey = null;
                ModEntry.Log("RADAR select clear old=" + oldKey);
            }
        }
        if (!string.IsNullOrEmpty(SelectedContactKey)
            && _observer.Contacts.TryGetValue(SelectedContactKey, out RadarContact? selectedNow)
            && !RadarView.IsClickable(selectedNow))
        {
            // 017: a contact degraded to BearingOnly (edge indicator) is no longer selectable.
            string oldKey = SelectedContactKey;
            SelectedContactKey = null;
            ModEntry.Log("RADAR select clear old=" + oldKey + " reason=not_clickable");
        }

        if (!_initLogged || _lastBestKey != bestKey)
        {
            BestShipName = _lastBestKey == bestKey ? BestShipName : BestNameForKey(_entities, bestKey);
            BestMode = _observer.BestMode;
            if (!_initLogged)
            {
                _initLogged = true;
                ModEntry.Log("RADAR init observer=" + _observer.Key
                    + " best=" + bestKey
                    + " name=\"" + BestShipName + "\""
                    + " blocks=" + _observer.BestRadarBlocks
                    + " range=" + FormatMeters(_observer.BestRangeMeters)
                    + " mode=" + _observer.BestMode
                    + " entities=" + _entities.Count);
            }
            else
            {
                ModEntry.Log("RADAR best old=" + _lastBestKey + " new=" + bestKey
                    + " name=\"" + BestShipName + "\""
                    + " blocks=" + _observer.BestRadarBlocks
                    + " range=" + FormatMeters(_observer.BestRangeMeters));
            }
            _lastBestKey = bestKey;
        }
        else
        {
            // 018 (F29): the name was resolved when the best key last changed; do not scan all entities every step.
            BestMode = _observer.BestMode;
        }
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        float ms = (float)((t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        _tickMsAdd(ms);
    }

    private void _tickMsAdd(float ms)
    {
        // Once the window is full, freeze sum/count/list together so n/avg/p99/max stay consistent.
        if (_tickMs.Count >= MaxTickSamples) return;
        _tickMs.Add(ms);
        _tickMsSum += ms;
        _tickMsCount++;
    }

    private void LogPerformance(double time)
    {
        _lastPerfTime = time;
        if (_tickMsCount == 0) return;
        if (time < _nextPerfLogTime) return;
        LogPerfWindow("tick");
    }

    /// <summary>7.7 G2: log the accumulated radar tick window for a measured scene even when the
    /// battle is shorter than the 30 s regular log interval.</summary>
    public void FlushPerf(string label)
    {
        if (_tickMsCount == 0) return;
        LogPerfWindow(label);
    }

    private void LogPerfWindow(string label)
    {
        float avg = _tickMsCount > 0 ? _tickMsSum / _tickMsCount : 0f;
        _tickMs.Sort();
        float p99 = _tickMs.Count > 0 ? _tickMs[Math.Min(_tickMs.Count - 1, (int)(_tickMs.Count * 0.99))] : 0f;
        ModEntry.Log("RADAR " + label + " ms avg=" + avg.ToString("0.###", CultureInfo.InvariantCulture)
            + " p99=" + p99.ToString("0.###", CultureInfo.InvariantCulture)
            + " max=" + (_tickMs.Count > 0 ? _tickMs[_tickMs.Count - 1].ToString("0.###", CultureInfo.InvariantCulture) : "0")
            + " n=" + _tickMsCount
            + " contacts=" + _observer.Contacts.Count
            + " rwr=" + _observer.Rwr.Count
            + " entities=" + _entities.Count
            + " scans=" + _scansThisWindow);
        _tickMsSum = 0f;
        _tickMsCount = 0;
        _scansThisWindow = 0;
        _tickMs.Clear();
        // 7.7-prep (05-B3): re-arm the regular cadence after a scene flush as well as a regular log.
        _nextPerfLogTime = _lastPerfTime + 30.0;
    }

    private void ScanAndCache(Ship ship, string key, double time)
    {
        ShipRadarScan scan = RadarShipScanner.Scan(ship);
        _scanCache[key] = new CachedScan { Scan = scan, Time = time };
        _scansThisWindow++;
    }

    private string GetShipKey(Ship ship)
    {
        if (_shipKeyCache.TryGetValue(ship, out string? key)) return key;
        key = "ship:" + ship.UniqueID.ToString();
        _shipKeyCache[ship] = key;
        return key;
    }

    private static bool IsStationShip(Ship ship) => StationLodRuntime.HasStationTag(ship);

    private static bool IsWreckShip(Ship ship)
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

    private static string BestNameForKey(List<RadarEntity> entities, string key)
    {
        for (int i = 0; i < entities.Count; i++)
        {
            if (entities[i].Key == key) return entities[i].Name;
        }
        return "";
    }

    private int FactionForShip(Ship ship, bool wreck)
    {
        int playerIndex = ship.Metadata != null ? ship.Metadata.PlayerIndex : 0;
        // I3-minor: a local player ship reports the observer faction (world.PlayerFactionId), not a
        // hard-coded CoalitionA; materialized faction ships map by PlayerIndex in Core.
        return RadarFactionMapping.FactionForShip(wreck, ship.IsLocalPlayerShip, playerIndex, _observer.FactionId);
    }

    private sealed class ShipRecordInfo
    {
        public int ShipRecordId;
        public string Tag = "";
        public string RecordKey = "";
        public int FactionId;
        public float RecordSignal = 0.57f;
        public float RecordPower;
        public string ClassName = "Ship";
        public string Name = "";
    }

    private void UpdateRecordInfo(StrategyState? strategy, Dictionary<string, ShipRecordInfo> map)
    {
        _seenRecordInfoKeys.Clear();
        if (strategy == null)
        {
            map.Clear();
            return;
        }
        foreach (FleetRecord fleet in strategy.Fleets)
        {
            if (fleet.Ships == null) continue;
            float power = AutoBattle.RawStrength(fleet.Ships);
            float signal = Cfg.RecordSignal(power);
            string recordKey = "fleet:" + fleet.Id.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < fleet.Ships.Count; i++)
            {
                ShipRecord ship = fleet.Ships[i];
                string tag = ShipRecordTagCached(ship.Id);
                if (!map.TryGetValue(tag, out ShipRecordInfo? info) || info == null)
                {
                    info = new ShipRecordInfo { Tag = tag };
                    map[tag] = info;
                }
                info.ShipRecordId = ship.Id;
                info.RecordKey = recordKey;
                info.FactionId = fleet.FactionId;
                info.RecordSignal = signal;
                info.RecordPower = power;
                info.ClassName = ship.Role.ToString() + "/" + ship.Class;
                info.Name = ship.BlueprintId;
                _seenRecordInfoKeys.Add(tag);
            }
        }
        foreach (ConvoyRecord convoy in strategy.Convoys)
        {
            if (convoy.Ships == null) continue;
            float power = AutoBattle.RawStrength(convoy.Ships);
            float signal = Cfg.RecordSignal(power);
            string recordKey = "convoy:" + convoy.Id.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < convoy.Ships.Count; i++)
            {
                ShipRecord ship = convoy.Ships[i];
                string tag = ShipRecordTagCached(ship.Id);
                if (!map.TryGetValue(tag, out ShipRecordInfo? info) || info == null)
                {
                    info = new ShipRecordInfo { Tag = tag };
                    map[tag] = info;
                }
                info.ShipRecordId = ship.Id;
                info.RecordKey = recordKey;
                info.FactionId = convoy.FactionId;
                info.RecordSignal = signal;
                info.RecordPower = power;
                info.ClassName = ship.Role.ToString() + "/" + ship.Class;
                info.Name = ship.BlueprintId;
                _seenRecordInfoKeys.Add(tag);
            }
        }
        if (map.Count > _seenRecordInfoKeys.Count)
        {
            _pruneRecordInfoKeys.Clear();
            foreach (string cachedKey in map.Keys)
            {
                if (!_seenRecordInfoKeys.Contains(cachedKey)) _pruneRecordInfoKeys.Add(cachedKey);
            }
            for (int i = 0; i < _pruneRecordInfoKeys.Count; i++) map.Remove(_pruneRecordInfoKeys[i]);
        }
    }

    private string ShipRecordTagCached(int shipRecordId)
    {
        if (_shipRecordTagCache.TryGetValue(shipRecordId, out string? tag)) return tag;
        tag = "globalwar.strat." + shipRecordId.ToString(CultureInfo.InvariantCulture);
        _shipRecordTagCache[shipRecordId] = tag;
        return tag;
    }

    private bool TryGetShipRecordInfo(Ship ship, string shipKey, Dictionary<string, ShipRecordInfo> map, out ShipRecordInfo info)
    {
        info = null!;
        if (_shipRecordInfoCache.TryGetValue(shipKey, out ShipRecordInfo? cached) && cached != null
            && map.TryGetValue(cached.Tag, out ShipRecordInfo? current) && ReferenceEquals(current, cached))
        {
            info = cached;
            return true;
        }
        if (ship.Tags != null)
        {
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                string text = tag.ToString();
                if (map.TryGetValue(text, out ShipRecordInfo? found))
                {
                    info = found;
                    _shipRecordInfoCache[shipKey] = found;
                    return true;
                }
            }
        }
        _shipRecordInfoCache.Remove(shipKey);
        return false;
    }

    private FarRecord GetOrCreateFarRecord(string key)
    {
        if (!_farByKey.TryGetValue(key, out FarRecord? record) || record == null)
        {
            record = new FarRecord();
            record.Entity.Key = key;
            _farByKey[key] = record;
        }
        return record;
    }

    private static int CopyShipIds(FarRecord record, List<ShipRecord> ships)
    {
        int count = ships.Count;
        if (record.ShipIds.Length < count)
        {
            int size = record.ShipIds.Length == 0 ? 4 : record.ShipIds.Length;
            while (size < count) size *= 2;
            record.ShipIds = new int[size];
        }
        for (int i = 0; i < count; i++) record.ShipIds[i] = ships[i].Id;
        return count;
    }

    private bool BetterPinnedCandidate(int a, int b)
    {
        // Selected-ship pin: blocks > clarity > key (no active: passive never steals the pin).
        if (_candBlocks[a] != _candBlocks[b]) return _candBlocks[a] > _candBlocks[b];
        if (Math.Abs(_candClarity[a] - _candClarity[b]) > 1e-4f) return _candClarity[a] > _candClarity[b];
        return string.CompareOrdinal(_candKeys[a], _candKeys[b]) < 0;
    }

    private bool BetterLegacyCandidate(int a, int b)
    {
        if (_candActive[a] != _candActive[b]) return _candActive[a];
        if (_candBlocks[a] != _candBlocks[b]) return _candBlocks[a] > _candBlocks[b];
        if (Math.Abs(_candClarity[a] - _candClarity[b]) > 1e-4f) return _candClarity[a] > _candClarity[b];
        if (Math.Abs(_candCam[a] - _candCam[b]) > 1f) return _candCam[a] < _candCam[b];
        return string.CompareOrdinal(_candKeys[a], _candKeys[b]) < 0;
    }

    private static float HeadingForRecord(WorldVector2 vel, float fallbackRotation)
    {
        float speed = MathF.Sqrt(vel.X * vel.X + vel.Y * vel.Y);
        if (speed > 1f && float.IsFinite(vel.X) && float.IsFinite(vel.Y)) return MathF.Atan2(vel.Y, vel.X);
        return fallbackRotation;
    }

    private void UpdateFarRecords(StrategyState? strategy, double time)
    {
        if (strategy == null)
        {
            // T38: the null-strategy branch must clear every far/velocity cache, not only the entity list.
            _farRecords.Clear();
            _farByKey.Clear();
            _farStrategy = null;
            _farTick = -1;
            _farLastTime = -1.0;
            _recordPositions.Clear();
            _seenRecordKeys.Clear();
            return;
        }
        if (ReferenceEquals(_farStrategy, strategy) && _farTick == strategy.Tick) return;
        _farStrategy = strategy;
        _farTick = strategy.Tick;
        _farLastTime = time;
        _farRecords.Clear();
        _seenRecordKeys.Clear();
        foreach (FleetRecord fleet in strategy.Fleets)
        {
            // A fleet record without ships is a phantom (would emit a hostile radar picture / RWR).
            if (fleet.Ships == null || fleet.Ships.Count == 0) continue;
            float power = AutoBattle.RawStrength(fleet.Ships);
            float signal = Cfg.RecordSignal(power);
            string key = "fleet:" + fleet.Id.ToString(CultureInfo.InvariantCulture);
            _seenRecordKeys.Add(key);
            WorldVector2 pos = new WorldVector2(fleet.Position.X, fleet.Position.Y);
            WorldVector2 vel = EstimateRecordVelocity(key, pos, time);
            float heading = HeadingForRecord(vel, fleet.Ships[0].RotationRadians);
            FarRecord record = GetOrCreateFarRecord(key);
            record.ShipIdCount = CopyShipIds(record, fleet.Ships);
            RadarEntity e = record.Entity;
            e.Key = key;
            e.Kind = RadarTargetKind.Fleet;
            e.FactionId = fleet.FactionId;
            e.Position = pos;
            e.HeadingRadians = heading;
            e.Velocity = vel;
            e.Signal = signal;
            e.RecordKey = key;
            e.Name = "";
            e.ClassName = fleet.Kind.ToString();
            e.PartCount = 0;
            e.ShipCount = fleet.Ships.Count;
            e.Power = power;
            e.RadarBlocks = 0;
            e.Mode = RadarMode.Cone;
            e.StaticRangeMeters = 0f;
            e.Active = true;
            e.IsStation = false;
            e.IsAlive = true;
            e.IsObserverOwn = false;
            e.IsAbstract = true;
            _farRecords.Add(record);
        }
        foreach (ConvoyRecord convoy in strategy.Convoys)
        {
            // Same phantom guard for convoys (see fleets above).
            if (convoy.Ships == null || convoy.Ships.Count == 0) continue;
            float power = AutoBattle.RawStrength(convoy.Ships);
            float signal = Cfg.RecordSignal(power);
            string key = "convoy:" + convoy.Id.ToString(CultureInfo.InvariantCulture);
            _seenRecordKeys.Add(key);
            WorldVector2 pos = new WorldVector2(convoy.Position.X, convoy.Position.Y);
            WorldVector2 vel = EstimateRecordVelocity(key, pos, time);
            float heading = HeadingForRecord(vel, convoy.Ships[0].RotationRadians);
            FarRecord record = GetOrCreateFarRecord(key);
            record.ShipIdCount = CopyShipIds(record, convoy.Ships);
            RadarEntity e = record.Entity;
            e.Key = key;
            e.Kind = RadarTargetKind.Convoy;
            e.FactionId = convoy.FactionId;
            e.Position = pos;
            e.HeadingRadians = heading;
            e.Velocity = vel;
            e.Signal = signal;
            e.RecordKey = key;
            e.Name = "";
            e.ClassName = convoy.Kind.ToString();
            e.PartCount = 0;
            e.ShipCount = convoy.Ships.Count;
            e.Power = power;
            e.RadarBlocks = 0;
            e.Mode = RadarMode.Cone;
            e.StaticRangeMeters = 0f;
            e.Active = true;
            e.IsStation = false;
            e.IsAlive = true;
            e.IsObserverOwn = false;
            e.IsAbstract = true;
            _farRecords.Add(record);
        }
        if (_farByKey.Count > _seenRecordKeys.Count)
        {
            _farPruneKeys.Clear();
            foreach (string cachedKey in _farByKey.Keys)
            {
                if (!_seenRecordKeys.Contains(cachedKey)) _farPruneKeys.Add(cachedKey);
            }
            for (int i = 0; i < _farPruneKeys.Count; i++) _farByKey.Remove(_farPruneKeys[i]);
        }
        if (_recordPositions.Count > _seenRecordKeys.Count + 64)
        {
            _pruneRecordKeys.Clear();
            foreach (string cachedKey in _recordPositions.Keys)
            {
                if (!_seenRecordKeys.Contains(cachedKey)) _pruneRecordKeys.Add(cachedKey);
            }
            for (int i = 0; i < _pruneRecordKeys.Count; i++) _recordPositions.Remove(_pruneRecordKeys[i]);
        }
    }

    private IReadOnlyDictionary<int, Ship> _strategyMaterialized = new Dictionary<int, Ship>();

    public void BindStrategy(StrategyRuntime runtime)
    {
        _strategyMaterialized = runtime.MaterializedShips;
    }

    private WorldVector2 EstimateRecordVelocity(string key, WorldVector2 pos, double time)
    {
        if (!double.IsFinite(time))
        {
            return new WorldVector2(0f, 0f);
        }
        if (_recordPositions.TryGetValue(key, out RecordPos prev) && time > prev.Time && double.IsFinite(prev.Time))
        {
            float seconds = (float)(time - prev.Time);
            var vel = new WorldVector2((pos.X - prev.X) / seconds, (pos.Y - prev.Y) / seconds);
            _recordPositions[key] = new RecordPos { Time = time, X = pos.X, Y = pos.Y };
            return vel;
        }
        _recordPositions[key] = new RecordPos { Time = time, X = pos.X, Y = pos.Y };
        return new WorldVector2(0f, 0f);
    }

    /// <summary>Reused buffer: valid until the next radar step (callers must not retain it).</summary>
    public List<RadarCoverageCircle> FriendlyCoverage()
    {
        _coverage.Clear();
        for (int i = 0; i < _entities.Count; i++)
        {
            RadarEntity e = _entities[i];
            if (!e.IsObserverOwn || e.IsStation || !e.IsAlive || !e.Active) continue;
            RadarProfile p = RadarGeometry.Profile(e, Cfg);
            if (p.RangeMeters > 0f)
            {
                _coverage.Add(new RadarCoverageCircle(e.Position, p.RangeMeters));
            }
        }
        return _coverage;
    }

    /// <summary>
    /// 017: logs lock state changes from Core: Locking -> Locked (reason=progress), decay back to
    /// Locking, and locks removed without a manual release (block clamp, decay, target lost, passive)
    /// as action=released reason=lost. Manual releases are logged in ToggleLock and removed from the map.
    /// </summary>
    private void UpdateLockLog()
    {
        if (_observer.Locks.Count == 0)
        {
            if (_lockStates.Count > 0)
            {
                foreach (string gone in _lockStates.Keys)
                {
                    ModEntry.Log("RADAR lock key=" + gone + " action=released reason=lost");
                }
                _lockStates.Clear();
            }
            return;
        }
        _lockSeen.Clear();
        for (int i = 0; i < _observer.Locks.Count; i++)
        {
            RadarLock entry = _observer.Locks[i];
            _lockSeen.Add(entry.TargetKey);
            bool wasLocked = _lockStates.TryGetValue(entry.TargetKey, out bool prevLocked) && prevLocked;
            if (!entry.Locked)
            {
                _lockStates[entry.TargetKey] = false;
                continue;
            }
            if (!wasLocked)
            {
                ModEntry.Log("RADAR lock key=" + entry.TargetKey + " action=locked reason=progress");
            }
            _lockStates[entry.TargetKey] = true;
        }
        if (_lockStates.Count > 0)
        {
            List<string> stale = _staleLockKeys;
            stale.Clear();
            foreach (string key in _lockStates.Keys)
            {
                if (!_lockSeen.Contains(key)) stale.Add(key);
            }
            for (int i = 0; i < stale.Count; i++)
            {
                ModEntry.Log("RADAR lock key=" + stale[i] + " action=released reason=lost");
                _lockStates.Remove(stale[i]);
            }
        }
    }

    private void UpdateContactLog()
    {
        int logged = 0;
        HashSet<string> seen = _contactSeen;
        seen.Clear();
        foreach (KeyValuePair<string, RadarContact> kv in _observer.Contacts)
        {
            RadarContact c = kv.Value;
            seen.Add(kv.Key);
            bool changed = !_contactLog.TryGetValue(kv.Key, out ContactLogState prev)
                || prev.State != c.State
                || prev.Identity != c.Identity;
            if (changed)
            {
                _contactLog[kv.Key] = new ContactLogState { State = c.State, Identity = c.Identity };
            }
            if (changed && logged < 8)
            {
                logged++;
                ModEntry.Log("RADAR contact key=" + kv.Key
                    + " kind=" + c.Kind
                    + " state=" + c.State
                    + " identity=" + c.Identity
                    + " range=" + FormatMeters(c.RangeMeters)
                    + " speed=" + c.SpeedMetersPerSecond.ToString("0", CultureInfo.InvariantCulture)
                    + " revealed=" + (c.Revealed ? "1" : "0"));
            }
        }
        if (_contactLog.Count > 64)
        {
            List<string> stale = _staleLogKeys;
            stale.Clear();
            foreach (string key in _contactLog.Keys)
            {
                if (!seen.Contains(key)) stale.Add(key);
            }
            for (int i = 0; i < stale.Count; i++) _contactLog.Remove(stale[i]);
        }
    }

    private void UpdateRwrLog()
    {
        HashSet<string> seen = _rwrSeen;
        seen.Clear();
        for (int i = 0; i < _observer.Rwr.Count; i++)
        {
            RadarRwrBurst b = _observer.Rwr[i];
            seen.Add(b.SourceKey);
            if (!_rwrLog.TryGetValue(b.SourceKey, out RwrState prev) || prev != b.State)
            {
                _rwrLog[b.SourceKey] = b.State;
                ModEntry.Log("RADAR rwr source=" + b.SourceKey + " state=" + b.State + " bearing=" + b.BearingDegrees.ToString("0", CultureInfo.InvariantCulture));
            }
        }
        if (_rwrLog.Count > 32)
        {
            List<string> stale = _staleLogKeys;
            stale.Clear();
            foreach (string key in _rwrLog.Keys)
            {
                if (!seen.Contains(key)) stale.Add(key);
            }
            for (int i = 0; i < stale.Count; i++) _rwrLog.Remove(stale[i]);
        }
    }

    private static string FormatMeters(float meters)
    {
        return (meters / 1000f).ToString("0.#", CultureInfo.InvariantCulture) + "km";
    }
}
