using System;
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

    private RadarSystem _system = new RadarSystem(Cfg);
    private readonly RadarObserver _observer = new RadarObserver { Key = "player:0", FactionId = 0 };
    private readonly List<RadarEntity> _entities = new List<RadarEntity>();
    private readonly Dictionary<string, RadarMode> _modes = new Dictionary<string, RadarMode>(StringComparer.Ordinal);
    private readonly HashSet<string> _passive = new HashSet<string>(StringComparer.Ordinal);
    private readonly Dictionary<string, CachedScan> _scanCache = new Dictionary<string, CachedScan>(StringComparer.Ordinal);
    private readonly Dictionary<string, RecordPos> _recordPositions = new Dictionary<string, RecordPos>(StringComparer.Ordinal);
    private readonly Dictionary<string, ContactLogState> _contactLog = new Dictionary<string, ContactLogState>(StringComparer.Ordinal);
    private readonly Dictionary<string, RwrState> _rwrLog = new Dictionary<string, RwrState>(StringComparer.Ordinal);
    private readonly HashSet<string> _contactSeen = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _rwrSeen = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _staleLogKeys = new List<string>();
    private readonly List<RadarCoverageCircle> _coverage = new List<RadarCoverageCircle>();
    private readonly List<float> _tickMs = new List<float>(1024);
    private StrategyState? _recordInfoStrategy;
    private long _recordInfoTick = -1;
    private Dictionary<string, ShipRecordInfo>? _recordInfoCache;
    private WorldModel? _staticWorldRef;
    private StrategyState? _staticStrategyRef;
    private long _staticTick = -1;
    private readonly List<StaticRadarSource> _staticSources = new List<StaticRadarSource>();
    private readonly List<RadarEntity> _staticEntities = new List<RadarEntity>();
    private readonly Dictionary<string, RadarEntity> _shipEntities = new Dictionary<string, RadarEntity>(StringComparer.Ordinal);
    private readonly HashSet<string> _seenShipKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _liveRecordKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _seenRecordKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _pruneShipKeys = new List<string>();
    private readonly List<string> _pruneRecordKeys = new List<string>();
    private readonly List<(RadarEntity Entity, int[] ShipIds)> _farRecords = new List<(RadarEntity, int[])>();
    private StrategyState? _farStrategy;
    private long _farTick = -1;
    private double _farLastTime = -1.0;

    private CustomInput? _modeInput;
    private CustomInput? _passiveInput;
    private string _modeInputText = "";
    private string _passiveInputText = "";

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

    public static void Configure(GlobalWarConfig config)
    {
        if (config?.Radar == null) return;
        Cfg = config.Radar;
    }

    public void OnGameStarting(GameRoot? game, GlobalWarSaveState state, bool loaded)
    {
        _entities.Clear();
        _scanCache.Clear();
        _recordPositions.Clear();
        _contactLog.Clear();
        _rwrLog.Clear();
        _tickMs.Clear();
        _recordInfoStrategy = null;
        _recordInfoTick = -1;
        _recordInfoCache = null;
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
        _shipEntities.Clear();
        _seenShipKeys.Clear();
        _liveRecordKeys.Clear();
        _pruneShipKeys.Clear();
        _farRecords.Clear();
        _farStrategy = null;
        _farTick = -1;
        _farLastTime = -1.0;
        _modes.Clear();
        _passive.Clear();
        _observer.Contacts.Clear();
        _observer.Migrations.Clear();
        _observer.Locks.Clear();
        _observer.Rwr.Clear();
        _observer.EnemyTracks.Clear();
        _observer.BestShipKey = "";
        _observer.HasBestShip = false;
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
        SelectedContactKey = null;
        BestShip = null;
        BestShipName = "";
        _system = new RadarSystem(Cfg);
        _modeInputText = "";
        _passiveInputText = "";
        _modeInput = null;
        _passiveInput = null;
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
        if (game.NetManager != null && game.NetManager.IsMultiplayer)
        {
            _enabled = false;
            if (!_disabledLogged)
            {
                _disabledLogged = true;
                ModEntry.Log("RADAR disabled reason=multiplayer");
            }
            RadarGui.UpdateVisibility(game, this);
            return;
        }
        _disabledLogged = false;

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
        }
        double dtLogical = time - _lastLogicalTime;
        _lastLogicalTime = time;
        if (dtLogical < 0.0) dtLogical = 0.0;
        if (dtLogical > 2.0) dtLogical = 2.0;

        EnsureInputs();
        HandleHotkeys(game, state);

        if (!_steppedOnce)
        {
            // Build the initial picture even when the game loads paused (dt=0), so the panel is visible.
            _steppedOnce = true;
            Step(game, state, time, 0f);
            UpdateContactLog();
            UpdateRwrLog();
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
        }
        UpdateContactLog();
        UpdateRwrLog();
        LogPerformance(time);
        RadarGui.UpdateVisibility(game, this);
        RadarGui.TickInput(game, this);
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
    }

    private void HandleHotkeys(GameRoot game, GlobalWarSaveState state)
    {
        if (_modeInput == null && _passiveInput == null)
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
        Vector2 camera = sim.Camera != null ? sim.Camera.WorldLocation : Vector2.Zero;

        _entities.Clear();
        // Caches keyed by the 1 Hz strategy tick: avoids rebuilding ~800 record infos and 40+ static
        // sources 10 times per second (radar tick budget, docs/Tech_Radar.md).
        Dictionary<string, ShipRecordInfo> recordInfo;
        if (strategy != null && ReferenceEquals(_recordInfoStrategy, strategy) && _recordInfoTick == strategy.Tick && _recordInfoCache != null)
        {
            recordInfo = _recordInfoCache;
        }
        else
        {
            recordInfo = BuildRecordInfo(strategy);
            _recordInfoStrategy = strategy;
            _recordInfoTick = strategy != null ? strategy.Tick : -1;
            _recordInfoCache = recordInfo;
        }
        // Far strategic records (no materialized ships yet) as single contacts; rebuilt once per
        // 1 Hz strategy tick and reused between radar ticks (avoids ~300 entities/allocations at 10 Hz).
        // Added after the ship loop below so a live ship entity with the same RecordKey suppresses
        // the far record (no duplicate source/contact/RWR during materialization desync).
        UpdateFarRecords(strategy, time, dt);

        // Static stations/towers from strategy + neutral world points.
        if (world != null)
        {
            long staticTick = strategy != null ? strategy.Tick : -1;
            if (!ReferenceEquals(_staticWorldRef, world) || !ReferenceEquals(_staticStrategyRef, strategy) || _staticTick != staticTick)
            {
                _staticSources.Clear();
                _staticSources.AddRange(WorldRadarSources.Build(world, strategy, Cfg));
                _staticEntities.Clear();
                for (int i = 0; i < _staticSources.Count; i++)
                {
                    StaticRadarSource src = _staticSources[i];
                    RadarEntity e = WorldRadarSources.ToEntity(src, Cfg);
                    e.ClassName = src.IsTower ? "Tower" : "Station";
                    // Stage 007a deviation (documented in docs/Tech_Radar.md): static stations/towers feed
                    // fog coverage and enemy RWR but are not own contact sources yet. With 104 own stations
                    // the station network produced 178 contacts on the best ship's 5 km panel; sharing
                    // station pictures properly is deferred to 007c.
                    e.IsObserverOwn = false;
                    _staticEntities.Add(e);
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
        int bestBlocks = -1;
        float bestClarity = -1f;
        float bestCameraDistance = float.MaxValue;
        _seenShipKeys.Clear();
        _liveRecordKeys.Clear();
        bool bestActive = false;
        foreach (Ship ship in sim.Ships)
        {
            if (ship == null) continue;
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
            string key = EntityKey(ship);
            ShipRadarScan scan = GetScan(ship, key, time);
            bool wreck = IsWreckShip(ship);
            int faction = FactionForShip(ship, recordInfo);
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
            else if (TryGetShipRecordInfo(ship, recordInfo, out ShipRecordInfo info))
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
            bool own = !wreck && ship.IsLocalPlayerShip;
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
                bool candidateActive = !passive;
                bool better = candidateActive != bestActive
                    ? candidateActive
                    : blocks > bestBlocks
                        || (blocks == bestBlocks && clarity > bestClarity + 1e-4f)
                        || (blocks == bestBlocks && Math.Abs(clarity - bestClarity) <= 1e-4f && camDist < bestCameraDistance - 1f)
                        || (blocks == bestBlocks && Math.Abs(clarity - bestClarity) <= 1e-4f && Math.Abs(camDist - bestCameraDistance) <= 1f && string.CompareOrdinal(key, bestKey) < 0);
                if (better)
                {
                    bestActive = candidateActive;
                    bestBlocks = blocks;
                    bestClarity = clarity;
                    bestCameraDistance = camDist;
                    bestKey = key;
                    bestShip = ship;
                }
            }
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
            }
        }

        // Far strategic records not represented by a live ship entity in this tick.
        for (int i = 0; i < _farRecords.Count; i++)
        {
            (RadarEntity far, int[] shipIds) = _farRecords[i];
            if (_liveRecordKeys.Contains(far.Key)) continue;
            bool materialized = false;
            for (int k = 0; k < shipIds.Length; k++)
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
            _observer.BestShipKey = "";
            _observer.HasBestShip = false;
            _observer.Contacts.Clear();
            _observer.Locks.Clear();
            _observer.Rwr.Clear();
            _observer.EnemyTracks.Clear();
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
        _observer.BestShipKey = bestKey;
        BestShip = bestShip;
        _enabled = true;

        // Ensure best entity reflects current mode/passive state.
        var ctx = new RadarStepContext
        {
            Time = time,
            Dt = dt,
            Entities = _entities,
            InNebula = p => RadarEnvironment.InNebula(sim, new Vector2(p.X, p.Y)),
            // Stage 6 (O-8): after capitulation the coalitions are no longer enemies; radar
            // contacts/RWR/lock follow WarSystem.IsHostile instead of the static matrix.
            IsHostile = strategy != null ? (a, b) => WarSystem.IsHostile(strategy, a, b) : null,
            Tuning = Cfg
        };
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
            BestShipName = BestNameForKey(_entities, bestKey);
            BestMode = _observer.BestMode;
        }
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        float ms = (float)((t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        _tickMsAdd(ms);
    }

    private void _tickMsAdd(float ms)
    {
        _tickMsSum += ms;
        _tickMsCount++;
        if (_tickMs.Count < 600) _tickMs.Add(ms);
    }

    private void LogPerformance(double time)
    {
        if (_tickMsCount == 0) return;
        if (time < _nextPerfLogTime) return;
        _nextPerfLogTime = time + 30.0;
        float avg = _tickMsCount > 0 ? _tickMsSum / _tickMsCount : 0f;
        _tickMs.Sort();
        float p99 = _tickMs.Count > 0 ? _tickMs[Math.Min(_tickMs.Count - 1, (int)(_tickMs.Count * 0.99))] : 0f;
        ModEntry.Log("RADAR tick ms avg=" + avg.ToString("0.###", CultureInfo.InvariantCulture)
            + " p99=" + p99.ToString("0.###", CultureInfo.InvariantCulture)
            + " max=" + (_tickMs.Count > 0 ? _tickMs[_tickMs.Count - 1].ToString("0.###", CultureInfo.InvariantCulture) : "0")
            + " n=" + _tickMsCount
            + " contacts=" + _observer.Contacts.Count
            + " rwr=" + _observer.Rwr.Count
            + " entities=" + _entities.Count);
        _tickMsSum = 0f;
        _tickMsCount = 0;
        _tickMs.Clear();
    }

    private ShipRadarScan GetScan(Ship ship, string key, double time)
    {
        int partCount = ship.Parts != null ? ship.Parts.Count : 0;
        if (_scanCache.TryGetValue(key, out CachedScan cached)
            && time - cached.Time < 0.5
            && cached.Scan.PartSignature == partCount)
        {
            return cached.Scan;
        }
        ShipRadarScan scan = RadarShipScanner.Scan(ship);
        _scanCache[key] = new CachedScan { Scan = scan, Time = time };
        return scan;
    }

    private static string EntityKey(Ship ship)
    {
        return "ship:" + ship.UniqueID.ToString();
    }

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

    private static int FactionForPlayerIndex(int playerIndex)
    {
        if (playerIndex == 0 || playerIndex == StrategyFactions.ImperiumMilitary || playerIndex == StrategyFactions.ImperiumCivilian) return StrategyFactions.CoalitionA;
        if (playerIndex == StrategyFactions.CabalMilitary || playerIndex == StrategyFactions.CabalCivilian) return StrategyFactions.CoalitionB;
        if (playerIndex == StrategyFactions.Barbarian) return StrategyFactions.Pirates;
        if (playerIndex == StrategyFactions.MonolithCivilian || playerIndex == GlobalWar.Core.Factions.FactionModel.MonolithMilitary) return StrategyFactions.Traders;
        if (playerIndex == StrategyFactions.IoMilitary || playerIndex == StrategyFactions.IoCivilian) return StrategyFactions.MiningCompanies;
        if (playerIndex == StrategyFactions.FringeMilitary || playerIndex == StrategyFactions.FringeCivilian) return StrategyFactions.Mercenaries;
        return StrategyFactions.Neutral;
    }

    private static int FactionForShip(Ship ship, Dictionary<string, ShipRecordInfo> recordInfo)
    {
        if (IsWreckShip(ship)) return StrategyFactions.Neutral;
        int playerIndex = ship.Metadata != null ? ship.Metadata.PlayerIndex : 0;
        if (ship.IsLocalPlayerShip) return StrategyFactions.CoalitionA;
        int faction = FactionForPlayerIndex(playerIndex);
        // Player faction 0 includes player index 0; materialized coalition A ships use 300/301.
        return faction;
    }

    private sealed class ShipRecordInfo
    {
        public int ShipRecordId;
        public string RecordKey = "";
        public int FactionId;
        public float RecordSignal = 0.57f;
        public float RecordPower;
        public string ClassName = "Ship";
        public string Name = "";
    }

    private Dictionary<string, ShipRecordInfo> BuildRecordInfo(StrategyState? strategy)
    {
        var map = new Dictionary<string, ShipRecordInfo>(StringComparer.Ordinal);
        if (strategy == null) return map;
        foreach (FleetRecord fleet in strategy.Fleets)
        {
            if (fleet.Ships == null) continue;
            float power = AutoBattle.RawStrength(fleet.Ships);
            float signal = Cfg.RecordSignal(power);
            foreach (ShipRecord ship in fleet.Ships)
            {
                map[ShipRecordTag(ship.Id)] = new ShipRecordInfo
                {
                    ShipRecordId = ship.Id,
                    RecordKey = "fleet:" + fleet.Id.ToString(CultureInfo.InvariantCulture),
                    FactionId = fleet.FactionId,
                    RecordSignal = signal,
                    RecordPower = power,
                    ClassName = ship.Role.ToString() + "/" + ship.Class,
                    Name = ship.BlueprintId
                };
            }
        }
        foreach (ConvoyRecord convoy in strategy.Convoys)
        {
            if (convoy.Ships == null) continue;
            float power = AutoBattle.RawStrength(convoy.Ships);
            float signal = Cfg.RecordSignal(power);
            foreach (ShipRecord ship in convoy.Ships)
            {
                map[ShipRecordTag(ship.Id)] = new ShipRecordInfo
                {
                    ShipRecordId = ship.Id,
                    RecordKey = "convoy:" + convoy.Id.ToString(CultureInfo.InvariantCulture),
                    FactionId = convoy.FactionId,
                    RecordSignal = signal,
                    RecordPower = power,
                    ClassName = ship.Role.ToString() + "/" + ship.Class,
                    Name = ship.BlueprintId
                };
            }
        }
        return map;
    }

    private static string ShipRecordTag(int shipRecordId)
    {
        return "globalwar.strat." + shipRecordId.ToString(CultureInfo.InvariantCulture);
    }

    private bool TryGetShipRecordInfo(Ship ship, Dictionary<string, ShipRecordInfo> map, out ShipRecordInfo info)
    {
        info = null!;
        if (ship.Tags != null)
        {
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                string text = tag.ToString();
                if (map.TryGetValue(text, out ShipRecordInfo? found))
                {
                    info = found;
                    return true;
                }
            }
        }
        return false;
    }

    private void UpdateFarRecords(StrategyState? strategy, double time, float dt)
    {
        if (strategy == null)
        {
            _farRecords.Clear();
            _farStrategy = null;
            _farTick = -1;
            return;
        }
        if (ReferenceEquals(_farStrategy, strategy) && _farTick == strategy.Tick) return;
        _farStrategy = strategy;
        _farTick = strategy.Tick;
        float step = _farLastTime >= 0.0 ? (float)(time - _farLastTime) : dt;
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
            WorldVector2 vel = EstimateRecordVelocity(key, pos, fleet.Ships, time, step);
            float heading = fleet.Ships[0].RotationRadians;
            var ids = new int[fleet.Ships.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = fleet.Ships[i].Id;
            _farRecords.Add((new RadarEntity
            {
                Key = key,
                Kind = RadarTargetKind.Fleet,
                FactionId = fleet.FactionId,
                Position = pos,
                HeadingRadians = heading,
                Velocity = vel,
                Signal = signal,
                RecordKey = key,
                Name = "",
                ClassName = fleet.Kind.ToString(),
                ShipCount = fleet.Ships.Count,
                Power = power,
                RadarBlocks = 0,
                Active = true,
                IsStation = false,
                IsAlive = true,
                IsObserverOwn = false,
                IsAbstract = true
            }, ids));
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
            WorldVector2 vel = EstimateRecordVelocity(key, pos, convoy.Ships, time, step);
            float heading = convoy.Ships[0].RotationRadians;
            var ids = new int[convoy.Ships.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = convoy.Ships[i].Id;
            _farRecords.Add((new RadarEntity
            {
                Key = key,
                Kind = RadarTargetKind.Convoy,
                FactionId = convoy.FactionId,
                Position = pos,
                HeadingRadians = heading,
                Velocity = vel,
                Signal = signal,
                RecordKey = key,
                Name = "",
                ClassName = convoy.Kind.ToString(),
                ShipCount = convoy.Ships.Count,
                Power = power,
                RadarBlocks = 0,
                Active = true,
                IsStation = false,
                IsAlive = true,
                IsObserverOwn = false,
                IsAbstract = true
            }, ids));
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

    private WorldVector2 EstimateRecordVelocity(string key, WorldVector2 pos, List<ShipRecord> ships, double time, float dt)
    {
        if (_recordPositions.TryGetValue(key, out RecordPos prev) && dt > 0.001f && time > prev.Time)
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
