using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using Cosmoteer.Simulation.Doodads;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Halfling.Geometry;
using Halfling.Random;

namespace GlobalWar;

/// <summary>
/// Single-player LOD for asteroid fields (plan 005): rocks exist as physical Ships only near
/// the player (or the camera in Observer/DevShow); everywhere else they are pure layout data
/// from AsteroidFieldLayout. Giant megaroid slots take four slots of the active budget.
/// Disabled in multiplayer until stage 13 (WorldSpawner keeps the layout-based 3-rocks-per-field
/// fallback there).
/// </summary>
internal sealed class AsteroidFieldLod
{
    public const float ActiveRadiusMeters = 2500f;
    public const float HysteresisMeters = 300f;
    public const int ActiveRockSlots = AsteroidLodRules.ActiveRockSlots;
    public const int MaxActiveRocks = ActiveRockSlots;
    public const int SpawnBatchPerTick = 4;
    public const double TickIntervalSeconds = 0.25;
    public const float AdoptToleranceMeters = 500f;
    public const float ShipSafetyMarginMeters = 300f;

    private readonly Dictionary<(int FieldId, int RockIndex), ActiveRock> _active = new Dictionary<(int, int), ActiveRock>();
    private readonly Dictionary<(ulong Seed, int FieldId), List<AsteroidRockSpec>> _layouts = new Dictionary<(ulong, int), List<AsteroidRockSpec>>();
    private readonly Dictionary<string, GeneratedShipDoodadRules> _rules = new Dictionary<string, GeneratedShipDoodadRules>(StringComparer.Ordinal);
    private readonly List<Vector2> _anchors = new List<Vector2>(4);
    private readonly List<Vector2> _humanShips = new List<Vector2>(4);
    private readonly List<Vector2> _rawAnchors = new List<Vector2>(4);
    private readonly List<Vector2> _prevAnchors = new List<Vector2>(4);
    private readonly List<Candidate> _candidates = new List<Candidate>(32);
    private readonly List<(int FieldId, int RockIndex)> _toRemove = new List<(int, int)>();
    private readonly HashSet<(int FieldId, int RockIndex)> _destroyedRocks = new HashSet<(int, int)>();
    private bool _initialized;
    private bool _worldBound;
    private ulong _worldSeed;
    private float _worldRadius;
    private bool _disabledLogged;
    private bool _settledLogged;
    private Vector2 _observerAnchor;
    private bool _hasObserverAnchor;
    private int _insideFieldId;
    private int _activeSlots;
    private double _lastTickSeconds = -1000.0;
    private double _lastUpdateSeconds = -1000.0;
    private double _lastLogSeconds = -1000.0;
    private int _spawnedSinceLog;
    private int _removedSinceLog;
    private int _totalSpawned;
    private int _totalRemoved;

    public int ActiveCount => _active.Count;
    public int ActiveSlots => _activeSlots;

    /// <summary>Called when a game starts/loads: destroyed rocks of a previous visit are back in the loaded world.</summary>
    public void OnGameStarting()
    {
        _destroyedRocks.Clear();
        _active.Clear();
        _activeSlots = 0;
        _layouts.Clear();
        _candidates.Clear();
        _toRemove.Clear();
        _prevAnchors.Clear();
        _rawAnchors.Clear();
        _hasObserverAnchor = false;
        _insideFieldId = 0;
        _worldBound = false;
        _initialized = false;
        _settledLogged = false;
        _lastTickSeconds = -1000.0;
        _lastUpdateSeconds = -1000.0;
        _lastLogSeconds = -1000.0;
        _spawnedSinceLog = 0;
        _removedSinceLog = 0;
    }

    public void Tick(GameRoot game, GlobalWarSaveState state)
    {
        if (game == null || state == null || state.World == null || !state.WorldSpawned)
        {
            return;
        }
        SimRoot? sim = game.Sim;
        if (sim == null)
        {
            return;
        }
        // Only real multiplayer disables LOD; NetManager == null is a single-player context (the
        // spawner already treats it as SP and leaves rocks to the LOD), so it must keep working.
        if (game.NetManager != null && game.NetManager.IsMultiplayer)
        {
            if (!_disabledLogged)
            {
                _disabledLogged = true;
                ModEntry.Log("WORLD asteroids disabled reason=multiplayer");
            }
            return;
        }
        // Layouts and active rocks belong to one world: loading another save (different seed/radius)
        // must drop them, otherwise same field ids would reuse a foreign layout / stale state.
        if (!_worldBound || _worldSeed != state.Seed || MathF.Abs(_worldRadius - state.WorldRadiusMeters) > 0.5f)
        {
            if (_worldBound)
            {
                ModEntry.Log("WORLD asteroids reset seed=" + state.Seed.ToString(CultureInfo.InvariantCulture)
                    + " radius=" + state.WorldRadiusMeters.ToString("0", CultureInfo.InvariantCulture));
            }
            _worldBound = true;
            _worldSeed = state.Seed;
            _worldRadius = state.WorldRadiusMeters;
            foreach (KeyValuePair<(int FieldId, int RockIndex), ActiveRock> pair in _active)
            {
                Ship old = pair.Value.Ship;
                try
                {
                    if (old != null && old.ExistsInSim(sim))
                    {
                        sim.Ships.Remove(old, dispose: true, handleLostShip: false);
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("WORLD asteroids reset remove error: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            _active.Clear();
            _activeSlots = 0;
            _destroyedRocks.Clear();
            _layouts.Clear();
            _rules.Clear();
            _candidates.Clear();
            _toRemove.Clear();
            _prevAnchors.Clear();
            _rawAnchors.Clear();
            _hasObserverAnchor = false;
            _insideFieldId = 0;
            _initialized = false;
            _settledLogged = false;
            _lastTickSeconds = -1000.0;
            _lastUpdateSeconds = -1000.0;
            _lastLogSeconds = -1000.0;
            _spawnedSinceLog = 0;
            _removedSinceLog = 0;
        }
        if (!_initialized)
        {
            try
            {
                AdoptExisting(sim, state);
                _initialized = true;
            }
            catch (Exception ex)
            {
                // Retry adoption on the next tick instead of marking the world initialized with
                // stale/orphaned tagged rocks still in the sim.
                ModEntry.LogOnce("WORLD asteroids adopt error: " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
        }
        double now = sim.LogicalTime.Seconds;
        if (now - _lastTickSeconds < TickIntervalSeconds)
        {
            return;
        }
        _lastTickSeconds = now;
        try
        {
            Update(game, sim, state, now);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WORLD asteroids error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void Update(GameRoot game, SimRoot sim, GlobalWarSaveState state, double now)
    {
        WorldModel world = state.World!;
        List<Vector2> anchors = _anchors;
        List<Vector2> humanShips = _humanShips;
        WorldAnchors.Collect(game, state.PlayMode, anchors, humanShips);

        // Observer deband is applied only here in the consumer, not in WorldAnchors.Collect, so
        // visibility/strategy anchors are not delayed.
        List<Vector2> rawAnchors = _rawAnchors;
        rawAnchors.Clear();
        for (int i = 0; i < anchors.Count; i++)
        {
            rawAnchors.Add(anchors[i]);
        }
        if (state.PlayMode == GlobalWarPlayMode.Observer)
        {
            Vector2 raw = rawAnchors.Count > 0 ? rawAnchors[0] : Vector2.Zero;
            if (!_hasObserverAnchor)
            {
                _observerAnchor = raw;
                _hasObserverAnchor = true;
            }
            else if ((raw - _observerAnchor).Length > AsteroidLodRules.ObserverDebandMeters)
            {
                _observerAnchor = raw;
            }
            anchors.Clear();
            anchors.Add(_observerAnchor);
        }
        else
        {
            _hasObserverAnchor = false;
        }
        // T19: anchor speed is measured from the SAME debanded anchors the LOD consumes (Observer
        // camera jitter no longer inflates the lead radius); dt is clamped against hitches/zero steps.
        float dt = _lastUpdateSeconds > -500.0 ? Math.Clamp((float)(now - _lastUpdateSeconds), 0.001f, 1.0f) : 0f;
        float speed = ComputeAnchorSpeed(anchors, _prevAnchors, dt);
        _lastUpdateSeconds = now;
        // Previous anchors are updated only AFTER the speed sample (otherwise speed is always 0).
        _prevAnchors.Clear();
        for (int i = 0; i < anchors.Count; i++)
        {
            _prevAnchors.Add(anchors[i]);
        }

        float leadRadius = AsteroidLodRules.LeadRadiusMeters(speed, ActiveRadiusMeters);

        // Additional perf probes (H3-m6): traversal at speed, entering a field, combat at a field.
        if (speed > AsteroidLodRules.FastSpeedThresholdMetersPerSecond
            && HasFieldNear(world, anchors, leadRadius)
            && !WorldPerfProbe.IsActive("field-traverse"))
        {
            WorldPerfProbe.Begin("field-traverse", state.WorldRadiusMeters);
        }
        int insideFieldId = FindInsideField(world, anchors);
        if (insideFieldId != 0 && insideFieldId != _insideFieldId
            && !WorldPerfProbe.IsActive("field-edge"))
        {
            WorldPerfProbe.Begin("field-edge", state.WorldRadiusMeters);
        }
        _insideFieldId = insideFieldId;
        if (!WorldPerfProbe.IsActive("field-combat") && HasFieldCombatNear(state, world, anchors, leadRadius))
        {
            WorldPerfProbe.Begin("field-combat", state.WorldRadiusMeters);
        }

        // Dematerialize rocks that left the active radius (or were destroyed).
        if (_active.Count > 0)
        {
            List<(int FieldId, int RockIndex)> toRemove = _toRemove;
            toRemove.Clear();
            foreach (KeyValuePair<(int FieldId, int RockIndex), ActiveRock> pair in _active)
            {
                Ship ship = pair.Value.Ship;
                if (!ship.ExistsInSim(sim))
                {
                    // Destroyed in a battle/mined: remember the slot so the rock does not respawn
                    // 0.25 s later at the same layout position (until a new game/load resets it).
                    _destroyedRocks.Add(pair.Key);
                    toRemove.Add(pair.Key);
                    continue;
                }
                if (MinDistance(ship.WorldCenter, anchors) > leadRadius + HysteresisMeters)
                {
                    toRemove.Add(pair.Key);
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                (int FieldId, int RockIndex) key = toRemove[i];
                if (!_active.TryGetValue(key, out ActiveRock active))
                {
                    continue;
                }
                _active.Remove(key);
                _activeSlots -= active.Weight;
                if (_activeSlots < 0) _activeSlots = 0;
                Ship ship = active.Ship;
                if (ship.ExistsInSim(sim))
                {
                    sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                }
                _removedSinceLog++;
                _totalRemoved++;
            }
        }

        // Materialize the nearest missing rocks, in small slot-budgeted batches.
        int roomSlots = AsteroidLodRules.RemainingSlots(_activeSlots);
        if (roomSlots > 0)
        {
            List<Candidate> candidates = _candidates;
            candidates.Clear();
            for (int i = 0; i < world.AsteroidFields.Count; i++)
            {
                AsteroidFieldRecord field = world.AsteroidFields[i];
                if (MinDistance(new Vector2(field.Position.X, field.Position.Y), anchors) > field.RadiusMeters + leadRadius)
                {
                    continue;
                }
                List<AsteroidRockSpec> layout = GetLayout(state.Seed, field);
                for (int j = 0; j < layout.Count; j++)
                {
                    AsteroidRockSpec spec = layout[j];
                    if (_active.ContainsKey((field.Id, spec.Index)) || _destroyedRocks.Contains((field.Id, spec.Index)))
                    {
                        continue;
                    }
                    var pos = new Vector2(field.Position.X + spec.OffsetX, field.Position.Y + spec.OffsetY);
                    float dist = MinDistance(pos, anchors);
                    if (dist > leadRadius)
                    {
                        continue;
                    }
                    if (IsBlockedByShip(sim, pos, spec.SpawnRadiusMeters))
                    {
                        continue;
                    }
                    candidates.Add(new Candidate(dist, field, spec, pos, AsteroidLodRules.SlotWeight(spec)));
                }
            }
            candidates.Sort((a, b) =>
            {
                int c = a.Distance.CompareTo(b.Distance);
                if (c != 0) return c;
                c = a.Field.Id.CompareTo(b.Field.Id);
                return c != 0 ? c : a.Spec.Index.CompareTo(b.Spec.Index);
            });
            int batchSlots = AsteroidLodRules.SpawnBatchSlots(speed, SpawnBatchPerTick, roomSlots);
            // h3/reviewer major: giants are spawned FIRST so closer regular rocks can never fill the
            // 80-slot budget (or a small per-tick batch) and starve megaroids forever.
            for (int pass = 0; pass < 2; pass++)
            {
                bool giantPass = pass == 0;
                for (int i = 0; i < candidates.Count && batchSlots > 0; i++)
                {
                    Candidate candidate = candidates[i];
                    bool isGiant = candidate.SlotWeight > 1;
                    if (isGiant != giantPass)
                    {
                        continue;
                    }
                    if (!AsteroidLodRules.CanFit(_activeSlots, candidate.Spec))
                    {
                        continue;
                    }
                    if (SpawnRock(sim, state.Seed, candidate))
                    {
                        batchSlots -= candidate.SlotWeight;
                    }
                }
            }
            candidates.Clear();
        }

        if (!_settledLogged && _activeSlots >= ActiveRockSlots)
        {
            _settledLogged = true;
            ModEntry.Log("WORLD asteroids settled active=" + _active.Count.ToString(CultureInfo.InvariantCulture)
                + " slots=" + _activeSlots.ToString(CultureInfo.InvariantCulture) + "/" + ActiveRockSlots.ToString(CultureInfo.InvariantCulture));
            WorldPerfProbe.Begin("asteroid-field", state.WorldRadiusMeters);
        }

        bool changed = _spawnedSinceLog > 0 || _removedSinceLog > 0;
        if (changed && now - _lastLogSeconds >= 1.0)
        {
            _lastLogSeconds = now;
            ModEntry.Log("WORLD asteroids active=" + _active.Count.ToString(CultureInfo.InvariantCulture)
                + " slots=" + _activeSlots.ToString(CultureInfo.InvariantCulture) + "/" + ActiveRockSlots.ToString(CultureInfo.InvariantCulture)
                + " spawned=+" + _spawnedSinceLog.ToString(CultureInfo.InvariantCulture)
                + " -" + _removedSinceLog.ToString(CultureInfo.InvariantCulture)
                + " totalSpawned=" + _totalSpawned.ToString(CultureInfo.InvariantCulture)
                + " totalRemoved=" + _totalRemoved.ToString(CultureInfo.InvariantCulture));
            _spawnedSinceLog = 0;
            _removedSinceLog = 0;
        }
    }

    private bool SpawnRock(SimRoot sim, ulong worldSeed, Candidate candidate)
    {
        // Re-check occupancy right before spawning: another ship/rock of this batch may have
        // appeared after candidate collection, and force-snapping onto a ship is not allowed.
        if (IsBlockedByShip(sim, candidate.Position, candidate.Spec.SpawnRadiusMeters))
        {
            return false;
        }
        GeneratedShipDoodadRules? rule = ResolveRule(candidate.Spec.RuleId);
        if (rule == null)
        {
            return false;
        }
        var tags = new HashSet<ID<SimObjectSpawner>>();
        if (rule.Tags != null)
        {
            foreach (ID<SimObjectSpawner> tag in rule.Tags)
            {
                tags.Add(tag);
            }
        }
        var ourTag = new ID<SimObjectSpawner>(AsteroidFieldLayout.TagFor(candidate.Field.Id, candidate.Spec.Index));
        tags.Add(ourTag);
        // Dedicated deterministic RNG per rock: shape does not depend on and does not consume the
        // game's sim.Rand stream from the LOD side (seed = world seed, field id, rock index).
        ulong rockSeed = AsteroidLodRules.RockSeed(worldSeed, candidate.Field.Id, candidate.Spec.Index);
        SimObject? spawned = rule.SpawnAt(
            sim, candidate.Position, new Direction(candidate.Spec.RotationRadians), new FastRand(rockSeed),
            null, null, null, loadInstantly: false, default, 1f, tags);
        if (!(spawned is Ship ship) || !ship.Rules.IsAsteroid)
        {
            ModEntry.LogOnce("WORLD asteroids spawn error rule=" + candidate.Spec.RuleId + " field=" + candidate.Field.Id);
            return false;
        }
        if (ship.Tags == null || !ship.Tags.Contains(ourTag))
        {
            // Without our tag the rock would not be adopted after QuickLoad and would duplicate;
            // remove it instead of registering an untracked ship.
            ModEntry.LogOnce("WORLD asteroids spawn error missing tag field=" + candidate.Field.Id + " rock=" + candidate.Spec.Index);
            if (ship.ExistsInSim(sim))
            {
                sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
            }
            return false;
        }
        // The candidate position was verified free of ships; snap to the exact layout point so the
        // rock matches the deterministic layout (layout itself guarantees rock-rock spacing).
        try
        {
            ship.WorldCenter = candidate.Position;
            sim.Ships.RefreshShipPosition(ship);
        }
        catch (Exception ex)
        {
            // 018 (F48): never leave an orphan tagged rock in the sim without an active slot.
            ModEntry.LogOnce("WORLD asteroids spawn error field=" + candidate.Field.Id + " rock=" + candidate.Spec.Index + ": " + ex.GetType().Name + ": " + ex.Message);
            try
            {
                if (ship.ExistsInSim(sim))
                {
                    sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                }
            }
            catch
            {
                // Cleanup is best-effort.
            }
            return false;
        }
        _active[(candidate.Field.Id, candidate.Spec.Index)] = new ActiveRock(ship, candidate.SlotWeight);
        _activeSlots += candidate.SlotWeight;
        _spawnedSinceLog++;
        _totalSpawned++;
        return true;
    }

    /// <summary>
    /// True when a non-asteroid ship (player, NPC fleet, station) is closer to the slot than its
    /// bounding radius + rock spawn radius + safety margin. Other LOD rocks are skipped here: their
    /// mutual spacing is guaranteed by AsteroidFieldLayout.
    /// </summary>
    private static bool IsBlockedByShip(SimRoot sim, Vector2 pos, float rockRadiusMeters)
    {
        foreach (Ship other in sim.Ships)
        {
            if (other == null || other.IsDisposed)
            {
                continue;
            }
            try
            {
                if (other.Rules != null && other.Rules.IsAsteroid)
                {
                    continue;
                }
                Vector2 c = other.WorldCenter;
                float dx = c.X - pos.X;
                float dy = c.Y - pos.Y;
                float minDist = rockRadiusMeters + ShipSafetyMarginMeters + (float)other.WorldBoundingRadius;
                if (dx * dx + dy * dy < minDist * minDist)
                {
                    return true;
                }
            }
            catch
            {
                // A disposed ship is not an obstacle.
            }
        }
        return false;
    }

    private static bool IsBlockedByShipExcept(SimRoot sim, Vector2 pos, float rockRadiusMeters, Ship self)
    {
        foreach (Ship other in sim.Ships)
        {
            if (ReferenceEquals(other, self) || other == null || other.IsDisposed)
            {
                continue;
            }
            try
            {
                if (other.Rules != null && other.Rules.IsAsteroid)
                {
                    continue;
                }
                Vector2 c = other.WorldCenter;
                float dx = c.X - pos.X;
                float dy = c.Y - pos.Y;
                float minDist = rockRadiusMeters + ShipSafetyMarginMeters + (float)other.WorldBoundingRadius;
                if (dx * dx + dy * dy < minDist * minDist)
                {
                    return true;
                }
            }
            catch
            {
            }
        }
        return false;
    }

    private GeneratedShipDoodadRules? ResolveRule(string ruleId)
    {
        if (_rules.TryGetValue(ruleId, out GeneratedShipDoodadRules? cached))
        {
            return cached;
        }
        if (!GameApp.Rules.TryGetDoodadRules(new ID<DoodadRules>(ruleId), out DoodadRules? raw) || !(raw is GeneratedShipDoodadRules rule))
        {
            ModEntry.LogOnce("WORLD asteroids missing rule " + ruleId);
            return null;
        }
        _rules[ruleId] = rule;
        return rule;
    }

    private List<AsteroidRockSpec> GetLayout(ulong seed, AsteroidFieldRecord field)
    {
        (ulong Seed, int FieldId) key = (seed, field.Id);
        if (!_layouts.TryGetValue(key, out List<AsteroidRockSpec>? layout))
        {
            layout = AsteroidFieldLayout.Generate(seed, field);
            _layouts[key] = layout;
        }
        return layout;
    }

    private sealed class AdoptCandidate
    {
        public Ship Ship = null!;
        public int FieldId;
        public int RockIndex;
        public AsteroidRockSpec Spec = null!;
        public Vector2 LayoutPos;
        public int Weight;
    }

    private void AdoptExisting(SimRoot sim, GlobalWarSaveState state)
    {
        WorldModel world = state.World!;
        int adopted = 0;
        int snapped = 0;
        var candidates = new List<AdoptCandidate>();
        var tagged = new List<Ship>();
        var keep = new HashSet<Ship>(ReferenceEqualityComparer.Instance);
        foreach (Ship ship in sim.Ships)
        {
            if (!ship.Rules.IsAsteroid || ship.Tags == null || ship.Tags.Count == 0)
            {
                continue;
            }
            bool hasOurTag = false;
            bool alreadyAdopted = false;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (!AsteroidFieldLayout.TryParseTag(tag.ToString(), out int fieldId, out int rockIndex))
                {
                    continue;
                }
                hasOurTag = true;
                AsteroidFieldRecord? field = FindField(world, fieldId);
                if (field == null)
                {
                    continue;
                }
                var pos = new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y);
                List<AsteroidRockSpec> layout = GetLayout(state.Seed, field);
                if (!AsteroidFieldLayout.TryMatchTaggedRock(layout, field, rockIndex, pos, AdoptToleranceMeters, out AsteroidRockSpec? spec) || spec == null)
                {
                    continue;
                }
                var key = (fieldId, rockIndex);
                if (_active.TryGetValue(key, out ActiveRock active))
                {
                    if (ReferenceEquals(active.Ship, ship))
                    {
                        // Retry after an exception mid-adopt: this rock was already adopted by
                        // this same ship, so keep it instead of treating it as stale.
                        alreadyAdopted = true;
                    }
                    // Duplicate tagged ship: keep the first adopted/accepted one; the extra tagged copy
                    // is a stale LOD rock and is removed below so it cannot duplicate the layout.
                    break;
                }
                candidates.Add(new AdoptCandidate
                {
                    Ship = ship,
                    FieldId = fieldId,
                    RockIndex = rockIndex,
                    Spec = spec,
                    LayoutPos = new Vector2(field.Position.X + spec.OffsetX, field.Position.Y + spec.OffsetY),
                    Weight = AsteroidLodRules.SlotWeight(spec)
                });
                break;
            }
            if (hasOurTag)
            {
                tagged.Add(ship);
                if (alreadyAdopted)
                {
                    keep.Add(ship);
                }
            }
        }
        // T18: deterministic order (field, rock, ship id) and a strict ActiveRockSlots cap: excess
        // or duplicate tagged rocks go to cleanup so the slot budget cannot be exceeded on load.
        candidates.Sort((a, b) =>
        {
            int c = a.FieldId.CompareTo(b.FieldId);
            if (c != 0) return c;
            c = a.RockIndex.CompareTo(b.RockIndex);
            if (c != 0) return c;
            return ((uint)a.Ship.UniqueID._id).CompareTo((uint)b.Ship.UniqueID._id);
        });
        for (int i = 0; i < candidates.Count; i++)
        {
            AdoptCandidate cand = candidates[i];
            var key = (cand.FieldId, cand.RockIndex);
            if (_active.ContainsKey(key))
            {
                continue;
            }
            if (_activeSlots + cand.Weight > ActiveRockSlots)
            {
                continue;
            }
            Ship ship = cand.Ship;
            try
            {
                if ((ship.WorldCenter - cand.LayoutPos).Length > 0.01f
                    && !IsBlockedByShipExcept(sim, cand.LayoutPos, cand.Spec.SpawnRadiusMeters, ship))
                {
                    ship.WorldCenter = cand.LayoutPos;
                    sim.Ships.RefreshShipPosition(ship);
                    snapped++;
                }
            }
            catch
            {
                // Disposed/partially loaded rock: leave it for cleanup below.
                continue;
            }
            _active[key] = new ActiveRock(ship, cand.Weight);
            _activeSlots += cand.Weight;
            adopted++;
            keep.Add(ship);
        }
        var cleanup = new List<Ship>();
        for (int i = 0; i < tagged.Count; i++)
        {
            if (!keep.Contains(tagged[i]))
            {
                cleanup.Add(tagged[i]);
            }
        }
        for (int i = 0; i < cleanup.Count; i++)
        {
            Ship stale = cleanup[i];
            if (stale.ExistsInSim(sim))
            {
                sim.Ships.Remove(stale, dispose: true, handleLostShip: false);
                _totalRemoved++;
            }
        }
        if (adopted > 0 || snapped > 0 || cleanup.Count > 0)
        {
            ModEntry.Log("WORLD asteroids adopt tagged=" + adopted.ToString(CultureInfo.InvariantCulture)
                + " snapped=" + snapped.ToString(CultureInfo.InvariantCulture)
                + " stale=" + cleanup.Count.ToString(CultureInfo.InvariantCulture)
                + " slots=" + _activeSlots.ToString(CultureInfo.InvariantCulture) + "/" + ActiveRockSlots.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static float ComputeAnchorSpeed(List<Vector2> current, List<Vector2> previous, float dt)
    {
        if (current.Count == 0 || previous.Count == 0 || dt <= 0.0001f)
        {
            return 0f;
        }
        float maxDistSq = 0f;
        for (int i = 0; i < current.Count; i++)
        {
            Vector2 c = current[i];
            float best = float.PositiveInfinity;
            for (int j = 0; j < previous.Count; j++)
            {
                float dx = c.X - previous[j].X;
                float dy = c.Y - previous[j].Y;
                float d = dx * dx + dy * dy;
                if (d < best) best = d;
            }
            if (best > maxDistSq) maxDistSq = best;
        }
        return MathF.Sqrt(maxDistSq) / dt;
    }

    private static bool HasFieldNear(WorldModel world, List<Vector2> anchors, float leadRadius)
    {
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[i];
            if (MinDistance(new Vector2(field.Position.X, field.Position.Y), anchors) <= field.RadiusMeters + leadRadius)
            {
                return true;
            }
        }
        return false;
    }

    private static int FindInsideField(WorldModel world, List<Vector2> anchors)
    {
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[i];
            if (MinDistance(new Vector2(field.Position.X, field.Position.Y), anchors) <= field.RadiusMeters)
            {
                return field.Id;
            }
        }
        return 0;
    }

    private static bool HasFieldCombatNear(GlobalWarSaveState state, WorldModel world, List<Vector2> anchors, float leadRadius)
    {
        StrategyState? strategy = state.Strategy;
        if (strategy == null || (strategy.Fleets.Count == 0 && strategy.Convoys.Count == 0))
        {
            return false;
        }
        float maxDistBase = AsteroidLodRules.FieldCombatRadiusMeters;
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[i];
            if (MinDistance(new Vector2(field.Position.X, field.Position.Y), anchors) > field.RadiusMeters + maxDistBase + leadRadius)
            {
                continue;
            }
            float maxDist = field.RadiusMeters + maxDistBase;
            float maxDistSq = maxDist * maxDist;
            for (int j = 0; j < strategy.Fleets.Count; j++)
            {
                FleetRecord fleet = strategy.Fleets[j];
                float dx = fleet.Position.X - field.Position.X;
                float dy = fleet.Position.Y - field.Position.Y;
                if (dx * dx + dy * dy <= maxDistSq)
                {
                    return true;
                }
            }
            for (int j = 0; j < strategy.Convoys.Count; j++)
            {
                ConvoyRecord convoy = strategy.Convoys[j];
                float dx = convoy.Position.X - field.Position.X;
                float dy = convoy.Position.Y - field.Position.Y;
                if (dx * dx + dy * dy <= maxDistSq)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static AsteroidFieldRecord? FindField(WorldModel world, int fieldId)
    {
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            if (world.AsteroidFields[i].Id == fieldId)
            {
                return world.AsteroidFields[i];
            }
        }
        return null;
    }

    private static float MinDistance(Vector2 point, List<Vector2> others)
    {
        float best = float.PositiveInfinity;
        for (int i = 0; i < others.Count; i++)
        {
            float dx = others[i].X - point.X;
            float dy = others[i].Y - point.Y;
            float d = dx * dx + dy * dy;
            if (d < best)
            {
                best = d;
            }
        }
        return MathF.Sqrt(best);
    }

    private readonly struct ActiveRock
    {
        public readonly Ship Ship;
        public readonly int Weight;

        public ActiveRock(Ship ship, int weight)
        {
            Ship = ship;
            Weight = weight;
        }
    }

    private readonly struct Candidate
    {
        public readonly float Distance;
        public readonly AsteroidFieldRecord Field;
        public readonly AsteroidRockSpec Spec;
        public readonly Vector2 Position;
        public readonly int SlotWeight;

        public Candidate(float distance, AsteroidFieldRecord field, AsteroidRockSpec spec, Vector2 position, int slotWeight)
        {
            Distance = distance;
            Field = field;
            Spec = spec;
            Position = position;
            SlotWeight = slotWeight;
        }
    }
}
