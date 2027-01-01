using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Cosmoteer.Data;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Commands;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Ships.Parts.Defenses;
using Cosmoteer.Ships.Parts.Thrusters;
using Cosmoteer.Simulation;
using GlobalWar.Core.Tunnels;
using Halfling.Physics2D.Dynamics.Drag;

namespace GlobalWar;

internal sealed class BoostDragSolver : ILinearDragSolver, IScalarDragSolver
{
    private readonly ILinearDragSolver _inner;
    private readonly Ship _owner;

    public BoostDragSolver(ILinearDragSolver inner, Ship owner)
    {
        _inner = inner;
        _owner = owner;
    }

    public System.Numerics.Vector2 BasisVelocity
    {
        get => _inner.BasisVelocity;
        set => _inner.BasisVelocity = value;
    }

    private float Factor
    {
        get
        {
            float factor = (float)BoostManager.DragLossFactor(_owner);
            if (float.IsNaN(factor) || float.IsInfinity(factor) || factor < 0f)
            {
                return 1f;
            }
            return factor;
        }
    }

    public System.Numerics.Vector2 SolveDrag(float timeStep, System.Numerics.Vector2 initialVelocity)
    {
        return SolveDrag(timeStep, initialVelocity, 1f);
    }

    public System.Numerics.Vector2 SolveDrag(float timeStep, System.Numerics.Vector2 initialVelocity, float dampingStrengthFactor)
    {
        float factor = Factor;
        if (factor <= 1e-6f)
        {
            // Factor 0 (Recovery active brake): no drag at all.
            return initialVelocity;
        }
        if (Math.Abs(factor - 1f) < 1e-6f)
        {
            return _inner.SolveDrag(timeStep, initialVelocity, dampingStrengthFactor);
        }
        System.Numerics.Vector2 baseResult = _inner.SolveDrag(timeStep, initialVelocity, dampingStrengthFactor);
        System.Numerics.Vector2 delta = initialVelocity - baseResult;
        if (delta == System.Numerics.Vector2.Zero)
        {
            return baseResult;
        }
        float scale = factor;
        float len = initialVelocity.Length();
        float dlen = delta.Length();
        if (dlen > 1e-6f && len > 1e-6f)
        {
            // Never remove more than 90% of the speed in one step (charging slowdown must not reverse the ship).
            float maxScale = 0.9f * len / dlen;
            if (scale > maxScale)
            {
                scale = maxScale;
            }
        }
        if (scale < 0f)
        {
            scale = 0f;
        }
        return initialVelocity - delta * scale;
    }

    public float SolveDrag(float timeStep, float initialSpeed)
    {
        return SolveDrag(timeStep, initialSpeed, 1f);
    }

    public float SolveDrag(float timeStep, float initialSpeed, float dampingStrengthFactor)
    {
        float factor = Factor;
        if (factor <= 1e-6f)
        {
            return initialSpeed;
        }
        if (Math.Abs(factor - 1f) < 1e-6f)
        {
            return _inner.SolveDrag(timeStep, initialSpeed, dampingStrengthFactor);
        }
        float baseResult = _inner.SolveDrag(timeStep, initialSpeed, dampingStrengthFactor);
        return (float)BoostMath.ScaleDragScalar(initialSpeed, baseResult, factor);
    }
}

internal static class BoostManager
{
    private static readonly ConditionalWeakTable<Ship, ShipBoostState> States = new ConditionalWeakTable<Ship, ShipBoostState>();
    private static readonly Lazy<ID<PartRules>> SuperEngineIdLazy = new Lazy<ID<PartRules>>(() => new ID<PartRules>("globalwar.super_engine"));

    public static BoostTuning Cfg { get; private set; } = new BoostTuning();

    public static ID<PartRules> SuperEngineId => SuperEngineIdLazy.Value;

    public static void Configure(GlobalWarConfig config)
    {
        // BoostTimers and ShipBoostState keep a reference to Cfg, so update it in place
        // instead of replacing the object; otherwise live config changes miss existing ships.
        BoostTuning src = config.Boost ?? throw new ArgumentNullException(nameof(config.Boost));
        BoostTuning target = Cfg;
        target.ChargeSeconds = src.ChargeSeconds;
        target.BaseMultiplier = src.BaseMultiplier;
        target.BonusPerSuperEngine = src.BonusPerSuperEngine;
        target.MaxMultiplier = src.MaxMultiplier;
        target.SmallShipMassTonnes = src.SmallShipMassTonnes;
        target.HugeShipMassTonnes = src.HugeShipMassTonnes;
        target.HugeShipSizeScale = src.HugeShipSizeScale;
        target.ChargeMaxSpeedFactor = src.ChargeMaxSpeedFactor;
        target.ActiveTurnRateFactor = src.ActiveTurnRateFactor;
        target.RecoverySeconds = src.RecoverySeconds;
        target.RecoverySmallScale = src.RecoverySmallScale;
        target.RecoveryHugeScale = src.RecoveryHugeScale;
        target.Hotkey = src.Hotkey;
        bool aiWasEnabled = target.AiBoostEnabled;
        target.AiBoostEnabled = src.AiBoostEnabled;
        if (aiWasEnabled && !target.AiBoostEnabled)
        {
            // h6: turning AI boost off live must also stop already running AI boosts.
            CancelAllAiBoosts();
        }
        ModEntry.Log("BOOST config: charge=" + Cfg.ChargeSeconds + " base=" + Cfg.BaseMultiplier + " perEngine=" + Cfg.BonusPerSuperEngine + " max=" + Cfg.MaxMultiplier +
            " chargeSpeed=" + Cfg.ChargeMaxSpeedFactor + " recovery=" + Cfg.RecoverySeconds +
            " activeTurn=" + Cfg.ActiveTurnRateFactor + " hotkey=" + Cfg.Hotkey + " aiBoost=" + Cfg.AiBoostEnabled);
    }

    public static bool IsSuperEngine(Part? part)
    {
        return part != null && part.Rules != null && part.Rules.ID == SuperEngineId;
    }

    public static bool TryGetState(Ship? ship, out ShipBoostState state)
    {
        if (ship != null && States.TryGetValue(ship, out state!))
        {
            return true;
        }
        state = null!;
        return false;
    }

    public static ShipBoostState GetOrCreate(Ship ship)
    {
        if (!States.TryGetValue(ship, out ShipBoostState? state))
        {
            state = new ShipBoostState(Cfg);
            States.Add(ship, state);
        }
        return state;
    }

    public static double GetMaxAngularVelocity(Ship ship)
    {
        return ship.Physics.PhysicsWrapper.MaxAbsAngularVelocity;
    }

    public static bool IsEligible(Ship? ship)
    {
        if (ship == null || ship.Physics == null || ship.Physics.Body == null)
        {
            return false;
        }
        if (ship.IsJunk || ship.Rules.IsAsteroid)
        {
            return false;
        }
        // 8.7: strategic stations and ships holding an active anchor never enter super-boost.
        try
        {
            if (StationLodRuntime.HasStationTag(ship) || AnchorManager.HasActiveAnchor(ship))
            {
                return false;
            }
        }
        catch
        {
            // fall through to the vanilla eligibility checks
        }
        bool hasEngine = false;
        foreach (Thruster thruster in ship.Thrusters)
        {
            if (thruster.Part != null && !thruster.Part.IsDestroyed)
            {
                hasEngine = true;
                break;
            }
        }
        if (!hasEngine)
        {
            return false;
        }
        foreach (Part part in ship.Parts)
        {
            if (part.IsDestroyed)
            {
                continue;
            }
            if (part.Rules.TypeCategories.Contains(ReactorCategoryId))
            {
                return true;
            }
        }
        return false;
    }

    private static readonly Lazy<ID<PartCategory>> ReactorCategoryIdLazy =
        new Lazy<ID<PartCategory>>(() => new ID<PartCategory>("reactor"));

    private static ID<PartCategory> ReactorCategoryId => ReactorCategoryIdLazy.Value;

    public static int CountSuperEngines(Ship ship)
    {
        int count = 0;
        foreach (Part part in ship.Parts)
        {
            if (!part.IsDestroyed && IsSuperEngine(part))
            {
                count++;
            }
        }
        return count;
    }

    public static double MassOf(Ship ship)
    {
        return ship.Physics.Body != null ? ship.Physics.Body.Mass : 0.0;
    }

    public static double DragLossFactor(Ship ship)
    {
        // Called from the physics drag solver on every fixed step: O(1) lookups only, never throws.
        try
        {
            bool hasState = States.TryGetValue(ship, out ShipBoostState? state) && state.Timers.Phase != BoostPhase.Idle;
            if (!hasState)
            {
                // 8.6a spike: outside any active tunnel the tunnel factor is 1 (vanilla); inside it is 1/scale^3.
                return TunnelManager.TryGetTunnelDrag(ship, out double idleScale, out double idleSuper) && idleScale > 1.0001
                    ? TunnelRules.EffectiveDragLoss(1.0, idleScale, idleSuper, true)
                    : 1.0;
            }
            if (state!.Timers.Phase == BoostPhase.Recovery)
            {
                // Recovery is an absolute brake curve; physical drag stays off.
                return 0.0;
            }
            SimRoot? sim = ship.Sim;
            double now = sim != null ? (double)sim.LogicalTime : 0.0;
            double boostTarget = state.Timers.SpeedFactor(now);
            if (TunnelManager.TryGetTunnelDrag(ship, out double scale, out double superFactor) && scale > 1.0001)
            {
                // 8.6a decision B: combine only inside an active corridor: cap = max(boostTarget, tunnelScale * superFactor).
                return TunnelRules.EffectiveDragLoss(boostTarget, scale, superFactor, true);
            }
            return state.Timers.DragLossFactor(now);
        }
        catch
        {
            return 1.0;
        }
    }

    public static void BindDrag(Ship ship, ShipBoostState state)
    {
        try
        {
            var body = ship.Physics.Body;
            if (body == null)
            {
                state.DragBound = false;
                return;
            }
            ILinearDragSolver? inner = body.LinearDragSolver;
            if (inner == null)
            {
                state.DragBound = false;
                return;
            }
            if (inner is BoostDragSolver)
            {
                state.DragBound = true;
                return;
            }
            body.LinearDragSolver = new BoostDragSolver(inner, ship);
            state.DragBound = true;
        }
        catch (Exception ex)
        {
            ModEntry.Log("BOOST bind drag error ship=" + ShipId(ship) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>
    /// 8.6a spike: wrap the ship's drag solver for the tunnel prototype without creating a ShipBoostState.
    /// Shared with BoostManager via BoostDragSolver (its factor reads both boost and tunnel caches).
    /// </summary>
    public static void BindDragForTunnel(Ship ship)
    {
        try
        {
            var body = ship.Physics?.Body;
            if (body == null)
            {
                return;
            }
            ILinearDragSolver? inner = body.LinearDragSolver;
            if (inner == null || inner is BoostDragSolver)
            {
                return;
            }
            body.LinearDragSolver = new BoostDragSolver(inner, ship);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("TUNNEL bind drag error ship=" + ShipId(ship) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public static string ShipId(Ship ship)
    {
        return ship.UniqueID.ToString();
    }

    public static string ShipName(Ship ship)
    {
        try
        {
            return ship.Metadata.PlainShipName ?? "";
        }
        catch
        {
            return "";
        }
    }

    public static void Tick(SimRoot sim)
    {
        if (sim == null)
        {
            return;
        }
        double now = (double)sim.LogicalTime;
        double fixedInterval = (double)sim.FixedUpdater.Interval;
        List<Ship>? disposed = null;
        // Iterate only ships that actually have a boost state: never create states for the whole
        // fleet (perf gate G2), and drop states of disposed ships.
        foreach (KeyValuePair<Ship, ShipBoostState> entry in States)
        {
            Ship ship = entry.Key;
            ShipBoostState state = entry.Value;
            if (ship == null || ship.IsDisposed)
            {
                if (ship != null)
                {
                    (disposed ??= new List<Ship>()).Add(ship);
                }
                continue;
            }
            if (ship.Physics == null || ship.Physics.Body == null || !ship.ExistsInSim(sim))
            {
                continue;
            }
            // iceman-01 major: ScenePhysicsWrapper.OnComponentActivated recreates the physics body with a
            // fresh vanilla drag solver; DragBound alone would keep the stale flag and lose the wrapper.
            if (!state.DragBound || ship.Physics.Body.LinearDragSolver is not BoostDragSolver)
            {
                BindDrag(ship, state);
            }
            if (!double.IsNaN(state.LastNow) && now < state.LastNow)
            {
                // Logical time rewound (rollback/load onto an existing ship): never feed a negative
                // elapsed into phase transitions/Recovery; cancel to Idle with shield snapshot restore
                // and AiStarted reset (bugfix iceman-07 minor: ForceIdle alone zeroed shields).
                ForceCancelToIdle(ship, state, now, "BOOST rewind cancel", "time-rewind");
            }
            state.LastNow = now;

            state.Timers.Update(now);
            if (state.Timers.Phase != state.LastPhase)
            {
                SyncPhase(ship, state, now);
            }
            // Bugfix (iceman-07 major): if the ship became ineligible during Charging/Active (lost its
            // last engine/reactor), HandleToggle rejects and nothing else exited the boost, leaving
            // weapons/shields disabled forever. Cancel to Idle and restore shields/AI flag.
            if ((state.Timers.Phase == BoostPhase.Charging || state.Timers.Phase == BoostPhase.Active) && !IsEligible(ship))
            {
                ForceCancelToIdle(ship, state, now, "BOOST forced cancel", "ineligible");
            }
            if (state.Timers.Phase == BoostPhase.Active)
            {
                // T03: ApplyTurnCap is idempotent (always derived from the stored vanilla base); re-apply
                // every tick so an external physics/rollback reset of MaxAbsAngularVelocity heals itself.
                ApplyTurnCap(ship, state);
            }

            ApplyFlightAssist(ship, state, now, fixedInterval);
            TryAutoCancelOnArrival(ship, state, now);
            Telemetry(ship, state, now);
        }
        if (disposed != null)
        {
            foreach (Ship ship in disposed)
            {
                States.Remove(ship);
            }
        }
    }

    private static void TryAutoCancelOnArrival(Ship ship, ShipBoostState state, double now)
    {
        BoostPhase phase = state.Timers.Phase;
        if (phase != BoostPhase.Charging && phase != BoostPhase.Active)
        {
            return;
        }
        // 8.6a spike: inside an active tunnel corridor auto-braking is suppressed; once the ship leaves
        // the corridor SuppressAutoCancel returns false and the normal arrival logic resumes.
        if (TunnelManager.SuppressAutoCancel(ship))
        {
            return;
        }
        var body = ship.Physics.Body;
        if (body == null)
        {
            return;
        }
        var vel = body.LinearVelocity;
        double speed = Math.Sqrt((double)vel.X * vel.X + (double)vel.Y * vel.Y);
        bool hasDestination = false;
        double dist = 0.0;
        double arriveDist = 1.0;
        double leadDist = 0.0;
        Command? command = ship.Commands?.CurConfirmedCommand;
        BoostCommandStatus commandStatus;
        if (command is MoveCommand move)
        {
            if (move.Location.HasValue)
            {
                commandStatus = BoostCommandStatus.MoveWithLocation;
                hasDestination = true;
                var dest = move.Location.Value;
                var pos = body.WorldCenter;
                double dx = (double)dest.X - pos.X;
                double dy = (double)dest.Y - pos.Y;
                dist = Math.Sqrt(dx * dx + dy * dy);
                arriveDist = Math.Max(1.0, (double)ship.WorldBoundingRadius * 2.0 * ship.Rules.TargetReachedDistanceSizeRatio);
                leadDist = Math.Max(arriveDist, BoostMath.BrakeDistance(speed, state.Timers.RecoveryDuration));
            }
            else
            {
                commandStatus = BoostCommandStatus.MoveWithoutLocation;
            }
        }
        else if (command is AttackCommand)
        {
            commandStatus = BoostCommandStatus.Attack;
        }
        else
        {
            commandStatus = command == null ? BoostCommandStatus.None : BoostCommandStatus.OtherCommand;
        }
        AutoCancelAction action = BoostAutoCancel.DecideForCommand(phase, commandStatus, dist, arriveDist, speed, state.Timers.RecoveryDuration);
        if (action == AutoCancelAction.CancelToIdle)
        {
            bool changed = phase == BoostPhase.Active ? state.Timers.CancelToIdle(now) : state.Timers.ForceIdle(now);
            if (changed)
            {
                if (commandStatus == BoostCommandStatus.Attack || commandStatus == BoostCommandStatus.MoveWithoutLocation)
                {
                    if (ship.IsHumanPlayerShip) ModEntry.Log("BOOST auto-cancel: command without destination ship=" + ShipId(ship) + " command=" + (commandStatus == BoostCommandStatus.Attack ? "Attack" : "MoveWithoutLocation") +
                        " phase=" + phase + " at=" + now.ToString("0.###"));
                }
                else
                {
                    if (ship.IsHumanPlayerShip) ModEntry.Log("BOOST auto-cancel: parked without active destination ship=" + ShipId(ship) + " phase=" + phase + " dist=" + dist.ToString("0") + " speed=" + speed.ToString("0") + " at=" + now.ToString("0.###"));
                }
                SyncPhase(ship, state, now);
            }
            return;
        }
        if (action == AutoCancelAction.Recovery)
        {
            if (state.Timers.ForceRecovery(now))
            {
                if (ship.IsHumanPlayerShip) ModEntry.Log("BOOST auto-cancel: approaching destination ship=" + ShipId(ship) + " dist=" + dist.ToString("0") + " speed=" + speed.ToString("0") + " lead=" + leadDist.ToString("0") + " phase=" + phase + " at=" + now.ToString("0.###"));
                SyncPhase(ship, state, now);
            }
        }
    }

    /// <summary>
    /// Boost flight assist:
    /// - Charging/Active: while a MoveCommand destination exists, smoothly rotate the velocity vector
    ///   towards the destination (keeps the path straight, removes lateral drift and prevents spiraling).
    /// - Recovery: active brake, velocity(t) = BrakeVelocity * exp(-rate * t) over RecoveryDuration.
    ///   The curve is absolute (overrides autopilot thrust and drag), so the distance covered
    ///   matches BoostMath.BrakeDistance and the auto-cancel lead.
    /// </summary>
    private static void ApplyFlightAssist(Ship ship, ShipBoostState state, double now, double fixedInterval)
    {
        try
        {
            var body = ship.Physics.Body;
            if (body == null)
            {
                return;
            }
            BoostPhase phase = state.Timers.Phase;
            if (phase == BoostPhase.Recovery)
            {
                double elapsed = Math.Max(0.0, now - state.Timers.PhaseStart);
                double rate = BoostMath.RecoveryBrakeRate(state.Timers.RecoveryDuration);
                float scale = (float)Math.Exp(-rate * elapsed);
                body.LinearVelocity = state.BrakeVelocity * scale;
                return;
            }
            if (phase != BoostPhase.Charging && phase != BoostPhase.Active)
            {
                return;
            }
            if (ship.Commands == null || ship.Commands.CurConfirmedCommand is not MoveCommand move || !move.Location.HasValue)
            {
                return;
            }
            var dest = move.Location.Value;
            var pos = body.WorldCenter;
            double dx = (double)dest.X - pos.X;
            double dy = (double)dest.Y - pos.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-3)
            {
                return;
            }
            dx /= len;
            dy /= len;
            var vel = body.LinearVelocity;
            double speed = Math.Sqrt((double)vel.X * vel.X + (double)vel.Y * vel.Y);
            if (speed < 1e-3)
            {
                return;
            }
            double vx = (double)vel.X / speed;
            double vy = (double)vel.Y / speed;
            double cross = vx * dy - vy * dx;
            double dot = vx * dx + vy * dy;
            double angle = Math.Atan2(cross, dot);
            double blend = 1.0 - Math.Exp(-fixedInterval / 0.35);
            double maxTurn = 1.0 * fixedInterval;
            double step = Math.Clamp(angle * blend, -maxTurn, maxTurn);
            double c = Math.Cos(step);
            double s = Math.Sin(step);
            double nx = vx * c - vy * s;
            double ny = vx * s + vy * c;
            body.LinearVelocity = new System.Numerics.Vector2((float)(nx * speed), (float)(ny * speed));
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("BOOST assist error ship=" + ShipId(ship) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void SyncPhase(Ship ship, ShipBoostState state, double now)
    {
        int guard = 0;
        while (state.Timers.Phase != state.LastPhase && guard++ < 4)
        {
            BoostPhase prev = state.LastPhase;
            BoostPhase next = state.Timers.Phase;
            OnTransition(ship, state, prev, next, now);
            state.LastPhase = next;
        }
    }

    private static void OnTransition(Ship ship, ShipBoostState state, BoostPhase prev, BoostPhase next, double now)
    {
        if (next == BoostPhase.Charging)
        {
            // H6-3: remember shield charge before the boost drains it, so forced cancels
            // (save snapshot / dematerialization / AI combat) can restore it.
            CaptureShieldSnapshot(ship, state);
            ZeroShields(ship);
        }
        if (next == BoostPhase.Active)
        {
            ApplyTurnCap(ship, state);
        }
        if (next == BoostPhase.Recovery || next == BoostPhase.Idle)
        {
            RestoreTurnCap(ship, state);
        }
        if (next == BoostPhase.Recovery)
        {
            var body = ship.Physics.Body;
            state.BrakeVelocity = body != null ? body.LinearVelocity : default;
        }
        if (next == BoostPhase.Idle)
        {
            state.BrakeVelocity = default;
            ZeroShields(ship);
            state.ShieldSnapshots.Clear();
        }
        ClearThrusterCaches(ship);
        if (ship.IsHumanPlayerShip)
        {
            ModEntry.Log("BOOST ship=" + ShipId(ship) + " name=\"" + ShipName(ship) + "\" " + prev + "->" + next +
                " m=" + state.Timers.Multiplier.ToString("0.###") + " super=" + CountSuperEngines(ship) + " mass=" + MassOf(ship).ToString("0.#") +
                " v=" + SpeedOf(ship).ToString("0.#") + " pos=" + PosOf(ship) + " at=" + now.ToString("0.###"));
        }
    }

    private static void ClearThrusterCaches(Ship ship)
    {
        try
        {
            ship.Thrusters._cachedAccelerations.Clear();
        }
        catch
        {
            // Non-fatal: only affects stale acceleration estimates.
        }
    }

    private static void ZeroShields(Ship ship)
    {
        try
        {
            foreach (ArcShield shield in ArcShield.GetAllOnShip(ship))
            {
                var storage = shield.ResourceStorage;
                if (storage != null)
                {
                    storage.Resources = 0;
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.Log("BOOST zero shields error ship=" + ShipId(ship) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void CaptureShieldSnapshot(Ship ship, ShipBoostState state)
    {
        state.ShieldSnapshots.Clear();
        try
        {
            foreach (ArcShield shield in ArcShield.GetAllOnShip(ship))
            {
                var storage = shield.ResourceStorage;
                if (storage != null)
                {
                    state.ShieldSnapshots.Add(new ShieldResourceSnapshot(shield, storage.Resources));
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.Log("BOOST shield snapshot error ship=" + ShipId(ship) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void RestoreShieldSnapshot(Ship ship, List<ShieldResourceSnapshot> saved)
    {
        if (saved.Count == 0)
        {
            return;
        }
        try
        {
            foreach (ShieldResourceSnapshot snapshot in saved)
            {
                var storage = snapshot.Shield.ResourceStorage;
                if (storage == null)
                {
                    continue;
                }
                int target = Math.Min(snapshot.Resources, storage.MaxResources);
                if (target < 0)
                {
                    target = 0;
                }
                if (storage.Resources != target)
                {
                    storage.Resources = target;
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.Log("BOOST shield restore error ship=" + ShipId(ship) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>
    /// Forced cancel to Idle with shield restore: ForceIdle -> SyncPhase (fires the Idle transition,
    /// including the standard ZeroShields and turn cap restore) -> restore the Charging snapshot.
    /// Used by snapshot/dematerialization (PrepareForSnapshot) and AI cancels.
    /// </summary>
    private static bool ForceCancelToIdle(Ship ship, ShipBoostState state, double now, string logPrefix, string reason)
    {
        BoostPhase phase = state.Timers.Phase;
        if (phase == BoostPhase.Idle)
        {
            return false;
        }
        var saved = new List<ShieldResourceSnapshot>(state.ShieldSnapshots);
        bool aiStarted = state.AiStarted;
        if (state.Timers.ForceIdle(now))
        {
            SyncPhase(ship, state, now);
        }
        RestoreShieldSnapshot(ship, saved);
        state.AiStarted = false;
        state.LastNow = now;
        // 7.8: AI cancels (BOOST ai cancel ... reason=combat/cancel/damaged) must be visible in the
        // log even though coalition AI ships are not human-player ships; human snapshot cancels keep
        // their existing line.
        if (ship.IsHumanPlayerShip || aiStarted)
        {
            ModEntry.Log(logPrefix + " ship=" + ShipId(ship) + " name=\"" + ShipName(ship) + "\" phase=" + phase + " reason=" + reason + " at=" + now.ToString("0.###"));
        }
        return true;
    }

    /// <summary>
    /// H6-3: called before EncodeShipState/dematerialization and before a save snapshot for every
    /// live boost ship. Boost itself is never serialized: a non-Idle boost is cancelled to Idle
    /// (turn cap restored) and its shields are restored from the Charging snapshot, so StateBytes/save
    /// never receive zeroed shields. Normal boost end still goes through Recovery and ZeroShields.
    /// </summary>
    public static void PrepareForSnapshot(Ship ship, double now)
    {
        if (ship == null || !TryGetState(ship, out ShipBoostState state))
        {
            return;
        }
        ForceCancelToIdle(ship, state, now, "BOOST snapshot cancel", "snapshot");
    }

    /// <summary>
    /// iceman-01 major: Career/Creative saves run outside GlobalWarGameModeManager and never reached
    /// PrepareBoostSnapshotsForSave, so saving during Charging/Active persisted zeroed shields and lost
    /// the boost state. Cancel every live boost (restoring shields) before any single-player save.
    /// Multiplayer saves are skipped (local cancel without an MPInput would desync peers, stage 13).
    /// </summary>
    public static void PrepareAllForSnapshot(Cosmoteer.Game.GameRoot? game)
    {
        if (game == null || game.Sim == null)
        {
            return;
        }
        if (game.NetManager != null && game.NetManager.IsMultiplayer)
        {
            return;
        }
        double now = game.Sim.LogicalTime.Seconds;
        foreach (Ship ship in game.Sim.Ships)
        {
            try
            {
                if (ship != null && !ship.IsDisposed && ship.ExistsInSim(game.Sim))
                {
                    PrepareForSnapshot(ship, now);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("BOOST snapshot error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    /// <summary>
    /// H6-1 (Q113): AI may start boost only outside combat and only with a MoveCommand.Location.
    /// Gated by Boost.AiBoostEnabled, requires an eligible ship in Idle phase.
    /// </summary>
    public static bool TryStartAiBoost(Ship ship, bool inCombat, double now, bool modeAllowsBoost = true)
    {
        if (ship == null)
        {
            return false;
        }
        BoostPhase phase = TryGetState(ship, out ShipBoostState existing) ? existing.Timers.Phase : BoostPhase.Idle;
        bool hasMoveLocation = ship.Commands != null && ship.Commands.CurConfirmedCommand is MoveCommand move && move.Location.HasValue;
        if (!BoostAiPolicy.CanStartForAiShip(ship.IsHumanPlayerShip, Cfg.AiBoostEnabled, inCombat, phase, hasMoveLocation, modeAllowsBoost))
        {
            return false;
        }
        if (!IsEligible(ship))
        {
            return false;
        }
        ShipBoostState state = GetOrCreate(ship);
        BindDrag(ship, state);
        double mass = MassOf(ship);
        int super = CountSuperEngines(ship);
        double multiplier = BoostMath.ComputeMultiplier(super, mass, Cfg);
        double recovery = BoostMath.ComputeRecoveryDuration(mass, Cfg);
        state.LastMultiplier = multiplier;
        state.LastSuperEngineCount = super;
        if (!state.Timers.Toggle(now, multiplier, recovery))
        {
            return false;
        }
        state.LastNow = now;
        state.AiStarted = true;
        // 7.8: AI boost start is not a human ship transition (OnTransition logs human ships only),
        // so log the start explicitly for Q113 evidence: AI boosts only out of combat on a MoveCommand.
        ModEntry.Log("BOOST ai start ship=" + ShipId(ship) + " name=\"" + ShipName(ship) + "\" -> Charging plannedM=" + multiplier.ToString("0.###") + " super=" + super + " mass=" + mass.ToString("0.#") + " recovery=" + recovery.ToString("0.##") + " at=" + now.ToString("0.###"));
        SyncPhase(ship, state, now);
        return true;
    }

    /// <summary>H6-1: combat contact cancels an AI boost immediately (same restore order as snapshot cancel).</summary>
    public static bool NotifyAiCombat(Ship ship, double now)
    {
        if (ship == null || !TryGetState(ship, out ShipBoostState state))
        {
            return false;
        }
        if (!BoostAiPolicy.ShouldCancelAiOnCombat(state.AiStarted, state.Timers.Phase))
        {
            return false;
        }
        return ForceCancelToIdle(ship, state, now, "BOOST ai cancel", "combat");
    }

    /// <summary>H6-1: explicit AI cancel of the current boost (Idle shutdown, controls and shields restored).</summary>
    public static bool CancelAiBoost(Ship ship, double now)
    {
        if (ship == null || !TryGetState(ship, out ShipBoostState state) || !state.AiStarted)
        {
            return false;
        }
        return ForceCancelToIdle(ship, state, now, "BOOST ai cancel", "cancel");
    }

    private static void CancelAllAiBoosts()
    {
        var ships = new List<Ship>();
        foreach (KeyValuePair<Ship, ShipBoostState> kv in States)
        {
            if (kv.Value.AiStarted && kv.Value.Timers.Phase != BoostPhase.Idle)
            {
                ships.Add(kv.Key);
            }
        }
        for (int i = 0; i < ships.Count; i++)
        {
            Ship ship = ships[i];
            double now = ship.Sim != null ? (double)ship.Sim.LogicalTime : 0.0;
            CancelAiBoost(ship, now);
        }
    }

    private static void ApplyTurnCap(Ship ship, ShipBoostState state)
    {
        try
        {
            var wrapper = ship.Physics.PhysicsWrapper;
            if (!state.BaseAngularCaptured)
            {
                state.StoredBaseAngularVelocity = wrapper.MaxAbsAngularVelocity;
                state.BaseAngularCaptured = true;
            }
            // Always derive from the stored vanilla base (never capture a capped value), so re-applying
            // every pass is idempotent and an unrestored cap heals itself.
            wrapper.MaxAbsAngularVelocity = state.StoredBaseAngularVelocity * (float)Cfg.ActiveTurnRateFactor;
            state.TurnCapApplied = true;
        }
        catch (Exception ex)
        {
            ModEntry.Log("BOOST turn cap error ship=" + ShipId(ship) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void RestoreTurnCap(Ship ship, ShipBoostState state)
    {
        try
        {
            if (state.TurnCapApplied)
            {
                ship.Physics.PhysicsWrapper.MaxAbsAngularVelocity = state.StoredBaseAngularVelocity;
                state.TurnCapApplied = false;
            }
        }
        catch (Exception ex)
        {
            ModEntry.Log("BOOST restore turn cap error ship=" + ShipId(ship) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public static void HandleToggle(Ship ship, double now)
    {
        // 036 (iceman-b9 major): a disposed ship or one already removed from the sim has no valid
        // physics/parts to toggle; fail closed before creating state or binding the drag solver.
        if (ship == null || ship.IsDisposed)
        {
            ModEntry.LogOnce("BOOST toggle ignored reason=ship disposed");
            return;
        }
        SimRoot? simRef = ship.Sim;
        if (simRef == null || !ship.ExistsInSim(simRef))
        {
            ModEntry.LogOnce("BOOST toggle ignored reason=ship not in sim");
            return;
        }
        // Review-3 minor: reject ineligible ships (junk/asteroid/no engine+reactor) before creating
        // state or attaching the drag solver; a Creative MP client may target any ship id (-4 wildcard).
        if (!IsEligible(ship))
        {
            ModEntry.LogOnce("BOOST toggle ignored ship=" + ShipId(ship) + " reason=not eligible (need engine + reactor, not junk/asteroid)");
            return;
        }
        ShipBoostState state = GetOrCreate(ship);
        BindDrag(ship, state);
        double mass = MassOf(ship);
        int super = CountSuperEngines(ship);
        double multiplier = BoostMath.ComputeMultiplier(super, mass, Cfg);
        double recovery = BoostMath.ComputeRecoveryDuration(mass, Cfg);
        state.LastMultiplier = multiplier;
        state.LastSuperEngineCount = super;
        bool changed = state.Timers.Toggle(now, multiplier, recovery);
        if (!changed)
        {
            ModEntry.Log("BOOST toggle ignored ship=" + ShipId(ship) + " phase=" + state.Timers.Phase);
            return;
        }
        state.AiStarted = false;
        ModEntry.Log("BOOST toggle ship=" + ShipId(ship) + " -> " + state.Timers.Phase + " plannedM=" + multiplier.ToString("0.###") + " super=" + super + " mass=" + mass.ToString("0.#") + " recovery=" + state.Timers.RecoveryDuration.ToString("0.##"));
        SyncPhase(ship, state, now);
    }

    public static void OnPartDamaged(Part part, bool damaged)
    {
        if (!damaged)
        {
            return;
        }
        Ship? ship = part.Ship;
        if (ship == null || !States.TryGetValue(ship, out ShipBoostState? state))
        {
            return;
        }
        SimRoot? sim = ship.Sim;
        double now = sim != null ? (double)sim.LogicalTime : 0.0;
        // h6 major: an AI boost under real fire (not only a pending pair) must stop at once, in
        // Charging, Active or Recovery, restoring shields instead of leaving weapons/shields off.
        if (state.AiStarted && state.Timers.Phase != BoostPhase.Idle)
        {
            ForceCancelToIdle(ship, state, now, "BOOST ai cancel", "damaged");
            return;
        }
        if (state.Timers.Phase != BoostPhase.Charging)
        {
            return;
        }
        if (state.Timers.ForceRecovery(now))
        {
            // 7.8: explicit evidence for the damage-interrupt negative scenario; SyncPhase then logs the
            // Charging->Recovery transition for the human ship.
            if (ship.IsHumanPlayerShip)
            {
                ModEntry.Log("BOOST charge cancelled by damage ship=" + ShipId(ship) + " name=\"" + ShipName(ship) + "\" phase=Charging at=" + now.ToString("0.###"));
            }
            SyncPhase(ship, state, now);
        }
    }

    private static void Telemetry(Ship ship, ShipBoostState state, double now)
    {
        // Human ship only: AI boost telemetry every second was a synchronous file append per AI ship.
        if (!ship.IsHumanPlayerShip) return;
        BoostPhase phase = state.Timers.Phase;
        float speed = SpeedOf(ship);
        var loc = ship.Physics.PhysicsWrapper.Location;
        float dist = loc.Length;
        if (!state.LoggedOver600 && speed > 600f)
        {
            state.LoggedOver600 = true;
            ModEntry.Log("LIMIT SPEED>600 ship=" + ShipId(ship) + " v=" + speed.ToString("0.#") + " phase=" + phase + " maxAbsLinearVelocity=" + ship.Physics.PhysicsWrapper.MaxAbsLinearVelocity);
        }
        if (!state.LoggedOver100km && dist > 100000f)
        {
            state.LoggedOver100km = true;
            ModEntry.Log("LIMIT DIST>100km ship=" + ShipId(ship) + " dist=" + dist.ToString("0") + " pos=" + PosOf(ship) + " phase=" + phase);
        }
        if (phase != BoostPhase.Idle && now >= state.NextTelemetryAt)
        {
            state.NextTelemetryAt = now + 1.0;
            ModEntry.Log("TELEMETRY ship=" + ShipId(ship) + " phase=" + phase + " v=" + speed.ToString("0.0") + " vx=" + ship.Physics.Body.LinearVelocity.X.ToString("0.0") + " vy=" + ship.Physics.Body.LinearVelocity.Y.ToString("0.0") +
                " pos=" + PosOf(ship) + " dist=" + dist.ToString("0") + " m=" + state.Timers.Multiplier.ToString("0.###") +
                " thrustFactor=" + state.Timers.ThrustFactor(now).ToString("0.###") + " dragFactor=" + DragLossFactor(ship).ToString("0.####") +
                " maxLinear=" + ship.Physics.PhysicsWrapper.MaxAbsLinearVelocity + " maxAngular=" + ship.Physics.PhysicsWrapper.MaxAbsAngularVelocity.ToString("0.##") +
                " super=" + CountSuperEngines(ship) + " mass=" + MassOf(ship).ToString("0.#"));
        }
    }

    private static float SpeedOf(Ship ship)
    {
        var body = ship.Physics.Body;
        if (body == null)
        {
            return 0f;
        }
        return body.LinearVelocity.Length();
    }

    private static string PosOf(Ship ship)
    {
        var loc = ship.Physics.PhysicsWrapper.Location;
        return "(" + loc.X.ToString("0") + "," + loc.Y.ToString("0") + ")";
    }
}
