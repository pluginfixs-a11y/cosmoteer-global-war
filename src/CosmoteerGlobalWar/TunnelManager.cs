using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Ships.Parts.Thrusters;
using Cosmoteer.Simulation;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Tunnels;
using GlobalWar.Core.World;

namespace GlobalWar;

/// <summary>
/// 8.6a/8.6b: tunnel zone. Detects ships inside an active capsule between two live same-faction gate
/// stations, caches the per-ship tunnel drag factor (O(1) reads from the physics drag solver),
/// suppresses boost auto-cancel inside the corridor, aligns velocity with the corridor axis
/// (<see cref="AlignTick"/>) and exposes the corridor direction for NPC routing. Enabled by default
/// since 8.6b (GlobalWarConfig.Tunnels.Enabled, config v5) and forced off in multiplayer (fail-closed).
/// </summary>
internal static class TunnelManager
{
    /// <summary>Reviewer 8.6b: how often the cached super-engine factor is refreshed while inside a corridor.</summary>
    private const double SuperFactorRefreshSeconds = 2.0;

    private sealed class ShipTunnelState
    {
        public bool Inside;
        public int TunnelId = -1;
        public long EnterTick;
        public double EnterTime;
        public double MaxSpeed;
        public double LastNow = double.NaN;
        public double NextTelemetryAt;
        public double NextSuperFactorAt;
        public int DirSign;
        public WorldVector2 AxisA;
        public WorldVector2 AxisB;
    }

    private sealed class TunnelFactorCache
    {
        public float Scale = 1f;
        public float SuperFactor = 1f;
        public bool Active;
    }

    private static readonly ConditionalWeakTable<Ship, ShipTunnelState> States = new ConditionalWeakTable<Ship, ShipTunnelState>();
    private static readonly ConditionalWeakTable<Ship, TunnelFactorCache> Factors = new ConditionalWeakTable<Ship, TunnelFactorCache>();

    public static bool Enabled { get; private set; }
    public static double SpeedMultiplier { get; private set; } = 10.0;
    public static float CorridorRadiusMeters { get; private set; } = 2000f;
    public static float TelemetryIntervalSeconds { get; private set; } = 1.0f;
    private static float _gateUpkeepSuppliesPerHour = 2f;
    private static float _activationCooldownSeconds = 30f;
    private static int _maxActiveTunnels = 3;

    // Set on every tick from sim.Game.NetManager: in multiplayer the tunnel effect is forced off
    // (fail-closed), including any cached factor left from a previous single-player state.
    private static bool _mpBlocked;
    // iceman-06 perf: true once any ship got corridor state; false skips the whole sim.Ships scan
    // while no corridor is active. _anyInside lets AlignTick exit without walking the CWT.
    private static bool _hasAnyState;
    private static bool _anyInside;

    public static void Configure(GlobalWarConfig config)
    {
        TunnelsConfig src = config?.Tunnels ?? new TunnelsConfig();
        Enabled = src.Enabled;
        SpeedMultiplier = src.SpeedMultiplier;
        CorridorRadiusMeters = src.CorridorRadiusMeters;
        TelemetryIntervalSeconds = src.TelemetryIntervalSeconds;
        _gateUpkeepSuppliesPerHour = src.GateUpkeepSuppliesPerHour;
        _activationCooldownSeconds = src.ActivationCooldownSeconds;
        _maxActiveTunnels = src.MaxActiveTunnels;
        _mpBlocked = false;
        if (!Enabled)
        {
            ClearFactors();
            // Live disable: never fake an exit with exitTick=0/simSec=0; just drop the state silently.
            ResetStates(logExit: false, reason: "disabled", now: 0.0, tick: 0);
            _hasAnyState = false;
        }
        ModEntry.Log("TUNNEL config: enabled=" + Enabled + " scale=" + SpeedMultiplier.ToString("0.##", CultureInfo.InvariantCulture)
            + " radius=" + CorridorRadiusMeters.ToString("0.#", CultureInfo.InvariantCulture)
            + " telemetry=" + TelemetryIntervalSeconds.ToString("0.##", CultureInfo.InvariantCulture)
            + " upkeep=" + _gateUpkeepSuppliesPerHour.ToString("0.##", CultureInfo.InvariantCulture)
            + " cooldown=" + _activationCooldownSeconds.ToString("0.##", CultureInfo.InvariantCulture)
            + " maxActive=" + _maxActiveTunnels.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>8.6b: push the configured gate economy/limits into the persisted strategy tuning.</summary>
    public static void ApplyToStrategy(StrategyState? strategy)
    {
        if (strategy?.Tuning == null)
        {
            return;
        }
        int cooldownTicks = (int)Math.Round(Math.Max(0f, _activationCooldownSeconds) * 30.0);
        TunnelSim.ApplyConfig(strategy.Tuning, Enabled, _gateUpkeepSuppliesPerHour, cooldownTicks, _maxActiveTunnels);
    }

    public static void Reset()
    {
        try
        {
            _mpBlocked = false;
            ClearFactors();
            ResetStates(logExit: false, reason: "reset", now: 0.0, tick: 0);
            _hasAnyState = false;
            _anyInside = false;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("TUNNEL reset error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>O(1), exception-free read from the physics drag solver: true only inside an active corridor with scale > 1.</summary>
    public static bool TryGetTunnelDrag(Ship ship, out double scale)
    {
        return TryGetTunnelDrag(ship, out scale, out _);
    }

    /// <summary>O(1), exception-free read: base tunnel scale and cached super-engine thrust factor (1 = none).</summary>
    public static bool TryGetTunnelDrag(Ship ship, out double scale, out double superFactor)
    {
        scale = 1.0;
        superFactor = 1.0;
        if (!Enabled || _mpBlocked || ship == null)
        {
            return false;
        }
        try
        {
            if (Factors.TryGetValue(ship, out TunnelFactorCache? cache) && cache.Active && cache.Scale > 1.0001f)
            {
                scale = cache.Scale;
                superFactor = cache.SuperFactor;
                return true;
            }
        }
        catch
        {
            // Never throw from the physics drag path.
        }
        return false;
    }

    /// <summary>
    /// 8.6a decision B (01.01.2027): super engines add their thrust potential inside a tunnel.
    /// Computed once per corridor entry: sum of super-engine Force vs normal thruster Force.
    /// </summary>
    private static double ComputeSuperEngineFactor(Ship ship)
    {
        try
        {
            double super = 0.0;
            double normal = 0.0;
            foreach (Thruster thruster in ship.Thrusters)
            {
                Part? part = thruster?.Part;
                if (part == null || part.IsDestroyed)
                {
                    continue;
                }
                float force = thruster.Force;
                if (!float.IsFinite(force) || force <= 0f)
                {
                    continue;
                }
                if (BoostManager.IsSuperEngine(part))
                {
                    super += force;
                }
                else
                {
                    normal += force;
                }
            }
            return TunnelRules.SuperEngineSpeedFactor(super, normal);
        }
        catch
        {
            return 1.0;
        }
    }

    /// <summary>8.6b routing: current tunnel id and direction (+1 A->B, -1 B->A) while the ship is inside.</summary>
    public static bool TryGetTunnelState(Ship ship, out int tunnelId, out int direction)
    {
        tunnelId = -1;
        direction = 0;
        if (!Enabled || _mpBlocked || ship == null)
        {
            return false;
        }
        try
        {
            if (States.TryGetValue(ship, out ShipTunnelState? state) && state.Inside)
            {
                tunnelId = state.TunnelId;
                direction = state.DirSign;
                return true;
            }
        }
        catch
        {
            // Fail-closed: no routing state when lookup fails.
        }
        return false;
    }

    /// <summary>
    /// 8.6b corridor guidance: inside an active corridor align the ship's velocity with the tunnel
    /// axis (keeps speed, removes the lateral drift that pushed small ships out at x10+). Boost
    /// Recovery owns the velocity curve and is left alone.
    /// </summary>
    public static void AlignTick(SimRoot sim)
    {
        if (!Enabled || _mpBlocked || sim == null || !_anyInside)
        {
            return;
        }
        foreach (KeyValuePair<Ship, ShipTunnelState> kv in States)
        {
            Ship ship = kv.Key;
            ShipTunnelState state = kv.Value;
            if (ship == null || !state.Inside || ship.IsDisposed || !ship.ExistsInSim(sim))
            {
                continue;
            }
            try
            {
                if (BoostManager.TryGetState(ship, out ShipBoostState boost) && boost.Timers.Phase == BoostPhase.Recovery)
                {
                    continue;
                }
                // 8.7 seam: stations/anchor holds are never aligned by a tunnel corridor.
                if (StationLodRuntime.HasStationTag(ship) || AnchorManager.HasActiveAnchor(ship))
                {
                    continue;
                }
                var body = ship.Physics?.Body;
                if (body == null)
                {
                    continue;
                }
                var vel = body.LinearVelocity;
                double speed = Math.Sqrt((double)vel.X * vel.X + (double)vel.Y * vel.Y);
                if (!(speed > 1.0) || !double.IsFinite(speed))
                {
                    continue;
                }
                double abx = (double)state.AxisB.X - state.AxisA.X;
                double aby = (double)state.AxisB.Y - state.AxisA.Y;
                double len = Math.Sqrt(abx * abx + aby * aby);
                if (!(len > 1e-3) || !double.IsFinite(len))
                {
                    continue;
                }
                double ux = abx / len;
                double uy = aby / len;
                double dot = (double)vel.X * ux + (double)vel.Y * uy;
                double sign = dot < 0.0 ? -1.0 : 1.0;
                body.LinearVelocity = new System.Numerics.Vector2((float)(ux * sign * speed), (float)(uy * sign * speed));
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("TUNNEL align error ship=" + ship.UniqueID + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    /// <summary>True while the ship is inside an active corridor; suppresses boost auto-cancel (returns after exit).</summary>
    public static bool SuppressAutoCancel(Ship ship)
    {
        if (!Enabled || _mpBlocked || ship == null)
        {
            return false;
        }
        try
        {
            if (States.TryGetValue(ship, out ShipTunnelState? state))
            {
                return TunnelRules.SuppressAutoCancel(Enabled, state.Inside);
            }
        }
        catch
        {
            // Fail-closed: no suppression when state is unavailable.
        }
        return false;
    }

    public static void Tick(SimRoot sim)
    {
        if (!Enabled || sim == null)
        {
            return;
        }
        Cosmoteer.Game.GameRoot? game = sim.Game;
        if (game == null)
        {
            return;
        }
        double now = sim.LogicalTime.Seconds;
        long tick = sim.Tick;
        // 8.6a: multiplayer tunnels are forced off (local config is not synced between peers, stage 13).
        // Clear any cached corridor state so a factor/suppression from SP can never leak into MP.
        _mpBlocked = game.NetManager != null && game.NetManager.IsMultiplayer;
        if (_mpBlocked)
        {
            ClearFactors();
            ResetStates(logExit: false, reason: "multiplayer", now: now, tick: tick);
            _hasAnyState = false;
            return;
        }
        if (game.Mode is not GlobalWarGameModeManager gm)
        {
            ClearFactors();
            ResetStates(logExit: true, reason: "inactive", now: now, tick: tick);
            _hasAnyState = false;
            return;
        }
        WorldModel? world = gm.State?.World;
        StrategyState? strategy = gm.State?.Strategy;
        if (world?.TunnelCandidates == null || world.TunnelCandidates.Count == 0 || strategy == null)
        {
            ClearFactors();
            ResetStates(logExit: true, reason: "inactive", now: now, tick: tick);
            _hasAnyState = false;
            return;
        }
        List<TunnelPair>? active = null;
        for (int i = 0; i < world.TunnelCandidates.Count; i++)
        {
            TunnelPair? t = world.TunnelCandidates[i];
            if (t != null && TunnelRules.IsTunnelActive(strategy, world, t))
            {
                (active ??= new List<TunnelPair>()).Add(t);
            }
        }
        float radius = CorridorRadiusMeters;
        double scale = SpeedMultiplier;
        if (!double.IsFinite(scale) || scale < TunnelRules.MinScale || scale > TunnelRules.MaxTunnelScale)
        {
            scale = TunnelRules.MinScale;
        }
        if (!float.IsFinite(radius) || radius < TunnelRules.MinRadiusMeters || radius > TunnelRules.MaxRadiusMeters)
        {
            radius = 2000f;
        }
        if (scale <= 1.0001)
        {
            // SpeedMultiplier 1.0 is a no-op tunnel: do not enter/suppress auto-cancel for zero speed gain.
            // beam-01 + Goldfish major: also drop existing corridor state (Inside/boost suppression) and
            // the scan latch so a re-enabled corridor never skips LogExit/entry or keeps suppressing.
            ClearFactors();
            ResetStates(logExit: true, reason: "inactive", now: now, tick: tick);
            _hasAnyState = false;
            return;
        }
        if (active == null && !_hasAnyState)
        {
            // iceman-06 perf: no active corridor and no corridor state is inside - nothing to do.
            _anyInside = false;
            return;
        }
        bool anyInside = false;
        foreach (Ship ship in sim.Ships)
        {
            if (ship == null)
            {
                continue;
            }
            try
            {
                if (ship.IsDisposed || !ship.ExistsInSim(sim))
                {
                    ClearShip(ship, now, tick, "lost");
                    continue;
                }
                if (ship.IsJunk || ship.Rules.IsAsteroid)
                {
                    ClearShip(ship, now, tick, "junk");
                    continue;
                }
                var body = ship.Physics?.Body;
                if (body == null)
                {
                    ClearShip(ship, now, tick, "no-body");
                    continue;
                }
                var wc = body.WorldCenter;
                var pos = new WorldVector2((float)wc.X, (float)wc.Y);
                var vel = body.LinearVelocity;
                double speed = Math.Sqrt((double)vel.X * vel.X + (double)vel.Y * vel.Y);
                TunnelPair? hit = null;
                if (active != null)
                {
                    for (int i = 0; i < active.Count; i++)
                    {
                        if (TunnelRules.Contains(active[i], pos, radius))
                        {
                            hit = active[i];
                            break;
                        }
                    }
                }
                // iceman-02 minor: avoid creating corridor state/cache for ships with no hit and no prior state.
                bool hasState = States.TryGetValue(ship, out ShipTunnelState? existingState);
                bool needsRewindCheck = hasState && existingState != null && !double.IsNaN(existingState.LastNow) && now + 1e-6 < existingState.LastNow;
                if (hit == null && !hasState)
                {
                    // iceman-03 major: a tick that threw between cache.Active=true and Inside=true could
                    // leave a stale active factor cache on a ship with no state: never skip that case.
                    bool staleCache = Factors.TryGetValue(ship, out TunnelFactorCache? existingCache) && existingCache != null && existingCache.Active;
                    if (!staleCache)
                    {
                        continue;
                    }
                }
                if (hit == null && hasState && !existingState!.Inside && !needsRewindCheck)
                {
                    bool staleCache = Factors.TryGetValue(ship, out TunnelFactorCache? existingCache) && existingCache != null && existingCache.Active;
                    if (!staleCache)
                    {
                        existingState.LastNow = now;
                        continue;
                    }
                }
                // 8.7 seam (iceman-02 / iceman-06 perf): station/anchor tag scan only for ships that have
                // a corridor hit, prior state or a stale factor cache (not every ship every tick).
                if (StationLodRuntime.HasStationTag(ship) || AnchorManager.HasActiveAnchor(ship))
                {
                    ClearShip(ship, now, tick, "station");
                    continue;
                }
                _hasAnyState = true;
                ShipTunnelState state = States.GetValue(ship, _ => new ShipTunnelState());
                TunnelFactorCache cache = Factors.GetValue(ship, _ => new TunnelFactorCache());
                if (!double.IsNaN(state.LastNow) && now + 1e-6 < state.LastNow)
                {
                    // Logical time rewound (rollback/load onto an existing ship): drop the corridor state.
                    if (state.Inside)
                    {
                        LogExit(ship, state, now, tick, speed, "rewind");
                    }
                    state.Inside = false;
                    state.TunnelId = -1;
                    state.MaxSpeed = 0.0;
                    state.NextTelemetryAt = 0.0;
                }
                state.LastNow = now;
                if (hit != null)
                {
                    bool entering = !state.Inside || state.TunnelId != hit.Id;
                    var velVec = new WorldVector2((float)vel.X, (float)vel.Y);
                    int dir = TunnelRules.DirectionSign(velVec, hit.A, hit.B);
                    if (entering)
                    {
                        cache.SuperFactor = (float)ComputeSuperEngineFactor(ship);
                        state.NextSuperFactorAt = now + SuperFactorRefreshSeconds;
                    }
                    else if (now >= state.NextSuperFactorAt)
                    {
                        // Reviewer 8.6b: super engines can be destroyed or added during a long transit;
                        // refresh the cached thrust factor periodically instead of freezing it at entry.
                        cache.SuperFactor = (float)ComputeSuperEngineFactor(ship);
                        state.NextSuperFactorAt = now + SuperFactorRefreshSeconds;
                    }
                    cache.Scale = (float)scale;
                    cache.Active = true;
                    BoostManager.BindDragForTunnel(ship);
                    if (entering)
                    {
                        int prevDir = state.Inside && state.TunnelId == hit.Id ? state.DirSign : 0;
                        if (state.Inside)
                        {
                            LogExit(ship, state, now, tick, speed, "inactive");
                        }
                        state.Inside = true;
                        state.TunnelId = hit.Id;
                        state.EnterTick = tick;
                        state.EnterTime = now;
                        state.MaxSpeed = speed;
                        state.NextTelemetryAt = now + Math.Max(0.05f, TelemetryIntervalSeconds);
                        state.AxisA = hit.A;
                        state.AxisB = hit.B;
                        // Reviewer 8.6b (major): a zero-velocity sample (Recovery braking, impact) must
                        // not flip the direction to +1; keep the previous direction of this corridor or
                        // fall back to the nearer gate.
                        if (dir == 0)
                        {
                            dir = TunnelRules.ResolveDirectionSign(prevDir, velVec, pos, hit.A, hit.B);
                        }
                        state.DirSign = dir;
                        ModEntry.Log("TUNNEL enter ship=" + ship.UniqueID + " tunnel=" + hit.Id + " dir=" + (dir >= 0 ? "A>B" : "B>A")
                            + " speed=" + speed.ToString("0.#", CultureInfo.InvariantCulture) + " tick=" + tick
                            + " pos=(" + pos.X.ToString("0", CultureInfo.InvariantCulture) + "," + pos.Y.ToString("0", CultureInfo.InvariantCulture) + ")");
                    }
                    // Only a moving sample updates the direction; a stopped ship keeps the one it had.
                    if (dir != 0)
                    {
                        state.DirSign = dir;
                    }
                    state.AxisA = hit.A;
                    state.AxisB = hit.B;
                    if (speed > state.MaxSpeed)
                    {
                        state.MaxSpeed = speed;
                    }
                    if (now >= state.NextTelemetryAt)
                    {
                        state.NextTelemetryAt = now + Math.Max(0.05f, TelemetryIntervalSeconds);
                        if (speed > 5.0)
                        {
                            float along;
                            float distSq = TunnelRules.DistanceToSegmentSq(pos, hit.A, hit.B, out along);
                            double lat = float.IsFinite(distSq) && distSq >= 0f ? Math.Sqrt(distSq) : 0.0;
                            double abx = (double)hit.B.X - hit.A.X;
                            double aby = (double)hit.B.Y - hit.A.Y;
                            double abLen = Math.Sqrt(abx * abx + aby * aby);
                            double vAlong = abLen > 1e-3 ? ((double)vel.X * abx + (double)vel.Y * aby) / abLen : 0.0;
                            string boostPhase = BoostManager.TryGetState(ship, out ShipBoostState bs) ? bs.Timers.Phase.ToString() : "none";
                            ModEntry.Log("TUNNEL tele ship=" + ship.UniqueID + " tunnel=" + hit.Id
                                + " along=" + along.ToString("0", CultureInfo.InvariantCulture)
                                + " lat=" + lat.ToString("0", CultureInfo.InvariantCulture)
                                + " speed=" + speed.ToString("0.#", CultureInfo.InvariantCulture)
                                + " vAlong=" + vAlong.ToString("0.#", CultureInfo.InvariantCulture)
                                + " factor=" + BoostManager.DragLossFactor(ship).ToString("0.######", CultureInfo.InvariantCulture)
                                + " boost=" + boostPhase + " tick=" + tick);
                        }
                    }
                }
                else
                {
                    cache.Scale = 1f;
                    cache.SuperFactor = 1f;
                    cache.Active = false;
                    if (state.Inside)
                    {
                        LogExit(ship, state, now, tick, speed, "exit");
                        state.Inside = false;
                        state.TunnelId = -1;
                    }
                }
                if (state.Inside)
                {
                    anyInside = true;
                }
            }
            catch (Exception ex)
            {
                // Conservative: keep AlignTick running when a ship tick threw mid-way.
                anyInside = true;
                ModEntry.LogOnce("TUNNEL ship tick error ship=" + ship.UniqueID + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        // beam-01 minor: the scan latch follows the actual inside set instead of latching forever.
        _anyInside = anyInside;
        _hasAnyState = anyInside;
    }

    private static void LogExit(Ship ship, ShipTunnelState state, double now, long tick, double speed, string reason)
    {
        // Snapshot and reset the corridor state BEFORE logging, so a logging failure can never
        // leave auto-cancel suppression stuck on a ship that already left the tunnel.
        int tunnelId = state.TunnelId;
        long enterTick = state.EnterTick;
        double enterTime = state.EnterTime;
        double maxSpeed = state.MaxSpeed;
        state.Inside = false;
        state.TunnelId = -1;
        state.MaxSpeed = 0.0;
        state.NextTelemetryAt = 0.0;
        double simSec = now - enterTime;
        if (!double.IsFinite(simSec) || simSec < 0.0)
        {
            simSec = 0.0;
        }
        ModEntry.Log("TUNNEL exit ship=" + ship.UniqueID + " tunnel=" + tunnelId
            + " enterTick=" + enterTick + " exitTick=" + tick
            + " simSec=" + simSec.ToString("0.###", CultureInfo.InvariantCulture)
            + " ms=" + (simSec * 1000.0).ToString("0", CultureInfo.InvariantCulture)
            + " maxSpeed=" + maxSpeed.ToString("0.#", CultureInfo.InvariantCulture)
            + " endSpeed=" + speed.ToString("0.#", CultureInfo.InvariantCulture)
            + " reason=" + reason);
    }

    /// <summary>Clears cached drag factor and corridor state for a ship that can no longer use the tunnel.</summary>
    private static void ClearShip(Ship ship, double now, long tick, string reason)
    {
        try
        {
            if (Factors.TryGetValue(ship, out TunnelFactorCache? cache))
            {
                cache.Scale = 1f;
                cache.SuperFactor = 1f;
                cache.Active = false;
            }
            if (States.TryGetValue(ship, out ShipTunnelState? state) && state.Inside)
            {
                LogExit(ship, state, now, tick, 0.0, reason);
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("TUNNEL clear ship error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void ClearFactors()
    {
        try
        {
            foreach (KeyValuePair<Ship, TunnelFactorCache> kv in Factors)
            {
                kv.Value.Scale = 1f;
                kv.Value.SuperFactor = 1f;
                kv.Value.Active = false;
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("TUNNEL clear factors error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void ResetStates(bool logExit, string reason, double now, long tick)
    {
        foreach (KeyValuePair<Ship, ShipTunnelState> kv in States)
        {
            Ship ship = kv.Key;
            ShipTunnelState state = kv.Value;
            try
            {
                if (logExit && state.Inside && ship != null)
                {
                    double speed = 0.0;
                    try
                    {
                        var body = ship.Physics?.Body;
                        if (body != null)
                        {
                            var vel = body.LinearVelocity;
                            speed = Math.Sqrt((double)vel.X * vel.X + (double)vel.Y * vel.Y);
                        }
                    }
                    catch
                    {
                        speed = 0.0;
                    }
                    LogExit(ship, state, now, tick, speed, reason);
                }
            }
            catch (Exception ex)
            {
                // beam-01 major: one bad ship must not abort the reset and leave stale Inside/suppression.
                ModEntry.LogOnce("TUNNEL reset ship error: " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                state.Inside = false;
                state.TunnelId = -1;
                state.MaxSpeed = 0.0;
                state.NextTelemetryAt = 0.0;
                state.LastNow = double.NaN;
            }
        }
        _anyInside = false;
    }
}
