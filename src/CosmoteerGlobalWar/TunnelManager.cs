using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Tunnels;
using GlobalWar.Core.World;

namespace GlobalWar;

/// <summary>
/// 8.6a spike (iteration 032): tunnel zone prototype. Detects ships inside an active capsule between
/// two live same-faction gate stations, caches the per-ship tunnel drag factor (O(1) reads from the
/// physics drag solver) and suppresses boost auto-cancel inside the corridor. Disabled by default via
/// GlobalWarConfig.Tunnels.Enabled (false keeps 8.5 behavior) and forced off in multiplayer.
/// </summary>
internal static class TunnelManager
{
    private sealed class ShipTunnelState
    {
        public bool Inside;
        public int TunnelId = -1;
        public long EnterTick;
        public double EnterTime;
        public double MaxSpeed;
        public double LastNow = double.NaN;
        public double NextTelemetryAt;
    }

    private sealed class TunnelFactorCache
    {
        public float Scale = 1f;
        public bool Active;
    }

    private static readonly ConditionalWeakTable<Ship, ShipTunnelState> States = new ConditionalWeakTable<Ship, ShipTunnelState>();
    private static readonly ConditionalWeakTable<Ship, TunnelFactorCache> Factors = new ConditionalWeakTable<Ship, TunnelFactorCache>();

    public static bool Enabled { get; private set; }
    public static double SpeedMultiplier { get; private set; } = 10.0;
    public static float CorridorRadiusMeters { get; private set; } = 2000f;
    public static float TelemetryIntervalSeconds { get; private set; } = 1.0f;

    // Set on every tick from sim.Game.NetManager: in multiplayer the tunnel effect is forced off
    // (fail-closed), including any cached factor left from a previous single-player state.
    private static bool _mpBlocked;

    public static void Configure(GlobalWarConfig config)
    {
        TunnelsConfig src = config?.Tunnels ?? new TunnelsConfig();
        Enabled = src.Enabled;
        SpeedMultiplier = src.SpeedMultiplier;
        CorridorRadiusMeters = src.CorridorRadiusMeters;
        TelemetryIntervalSeconds = src.TelemetryIntervalSeconds;
        if (!Enabled)
        {
            ClearFactors();
            // Live disable: never fake an exit with exitTick=0/simSec=0; just drop the state silently.
            ResetStates(logExit: false, reason: "disabled", now: 0.0, tick: 0);
        }
        ModEntry.Log("TUNNEL config: enabled=" + Enabled + " scale=" + SpeedMultiplier.ToString("0.##", CultureInfo.InvariantCulture)
            + " radius=" + CorridorRadiusMeters.ToString("0.#", CultureInfo.InvariantCulture)
            + " telemetry=" + TelemetryIntervalSeconds.ToString("0.##", CultureInfo.InvariantCulture));
    }

    public static void Reset()
    {
        try
        {
            ClearFactors();
            ResetStates(logExit: false, reason: "reset", now: 0.0, tick: 0);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("TUNNEL reset error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>O(1), exception-free read from the physics drag solver: true only inside an active corridor with scale > 1.</summary>
    public static bool TryGetTunnelDrag(Ship ship, out double scale)
    {
        scale = 1.0;
        if (!Enabled || _mpBlocked || ship == null)
        {
            return false;
        }
        try
        {
            if (Factors.TryGetValue(ship, out TunnelFactorCache? cache) && cache.Active && cache.Scale > 1.0001f)
            {
                scale = cache.Scale;
                return true;
            }
        }
        catch
        {
            // Never throw from the physics drag path.
        }
        return false;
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
            return;
        }
        if (game.Mode is not GlobalWarGameModeManager gm)
        {
            ClearFactors();
            ResetStates(logExit: true, reason: "inactive", now: now, tick: tick);
            return;
        }
        WorldModel? world = gm.State?.World;
        StrategyState? strategy = gm.State?.Strategy;
        if (world?.TunnelCandidates == null || world.TunnelCandidates.Count == 0 || strategy == null)
        {
            ClearFactors();
            ResetStates(logExit: true, reason: "inactive", now: now, tick: tick);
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
            active = null;
        }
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
                    cache.Scale = (float)scale;
                    cache.Active = true;
                    BoostManager.BindDragForTunnel(ship);
                    if (!state.Inside || state.TunnelId != hit.Id)
                    {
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
                        int dir = TunnelRules.DirectionSign(new WorldVector2((float)vel.X, (float)vel.Y), hit.A, hit.B);
                        ModEntry.Log("TUNNEL enter ship=" + ship.UniqueID + " tunnel=" + hit.Id + " dir=" + (dir >= 0 ? "A>B" : "B>A")
                            + " speed=" + speed.ToString("0.#", CultureInfo.InvariantCulture) + " tick=" + tick
                            + " pos=(" + pos.X.ToString("0", CultureInfo.InvariantCulture) + "," + pos.Y.ToString("0", CultureInfo.InvariantCulture) + ")");
                    }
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
                    cache.Active = false;
                    if (state.Inside)
                    {
                        LogExit(ship, state, now, tick, speed, "exit");
                        state.Inside = false;
                        state.TunnelId = -1;
                    }
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("TUNNEL ship tick error ship=" + ship.UniqueID + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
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
        foreach (KeyValuePair<Ship, TunnelFactorCache> kv in Factors)
        {
            kv.Value.Scale = 1f;
            kv.Value.Active = false;
        }
    }

    private static void ResetStates(bool logExit, string reason, double now, long tick)
    {
        foreach (KeyValuePair<Ship, ShipTunnelState> kv in States)
        {
            Ship ship = kv.Key;
            ShipTunnelState state = kv.Value;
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
            state.Inside = false;
            state.TunnelId = -1;
            state.MaxSpeed = 0.0;
            state.NextTelemetryAt = 0.0;
            state.LastNow = double.NaN;
        }
    }
}
