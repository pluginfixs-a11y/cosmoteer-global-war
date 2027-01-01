using System;

namespace GlobalWar;

public enum BoostPhase
{
    Idle = 0,
    Charging = 1,
    Active = 2,
    Recovery = 3
}

/// <summary>
/// Pure state machine and math for the super-boost. No game dependencies.
/// </summary>
public sealed class BoostTimers
{
    private readonly BoostTuning _cfg;

    public BoostTimers(BoostTuning cfg)
    {
        _cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
    }

    public BoostPhase Phase { get; private set; } = BoostPhase.Idle;
    public double PhaseStart { get; private set; }
    public double Multiplier { get; private set; } = 1.0;
    public double RecoveryDuration { get; private set; } = 1.0;

    public bool IsReady(double now)
    {
        return Phase == BoostPhase.Idle;
    }

    public bool SystemsEnabled => Phase == BoostPhase.Idle;

    public bool SuperEnginesActive => Phase == BoostPhase.Charging || Phase == BoostPhase.Active;

    /// <summary>
    /// Handles a toggle request. In Idle starts Charging; in Charging or Active moves to Recovery; in Recovery does nothing.
    /// There is no cooldown: Recovery is followed immediately by Idle.
    /// </summary>
    public bool Toggle(double now, double multiplier, double recoveryDuration)
    {
        if (Phase == BoostPhase.Idle)
        {
            Phase = BoostPhase.Charging;
            PhaseStart = now;
            Multiplier = Math.Max(1.0, multiplier);
            RecoveryDuration = Math.Max(0.01, recoveryDuration);
            return true;
        }
        if (Phase == BoostPhase.Charging || Phase == BoostPhase.Active)
        {
            // 036 (iceman-b9 quickwin): a manual toggle out of Charging/Active must brake with the
            // current mass/engine recovery passed by HandleToggle, not the duration from the start.
            RecoveryDuration = Math.Max(0.01, recoveryDuration);
            EnterRecovery(now);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Interrupts charging or active flight and enters Recovery (braking, systems still offline, then cooldown).
    /// </summary>
    public bool ForceRecovery(double now)
    {
        if (Phase == BoostPhase.Charging || Phase == BoostPhase.Active)
        {
            EnterRecovery(now);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Ends an Active boost immediately without Recovery (used when Active starts at standstill
    /// with nothing to fly to, or when the destination is already reached).
    /// </summary>
    public bool CancelToIdle(double now)
    {
        if (Phase != BoostPhase.Active)
        {
            return false;
        }
        Phase = BoostPhase.Idle;
        PhaseStart = now;
        Multiplier = 1.0;
        return true;
    }

    /// <summary>Unconditional reset to Idle (time rewind / simulation change must not keep a stale phase).</summary>
    public bool ForceIdle(double now)
    {
        if (Phase == BoostPhase.Idle)
        {
            return false;
        }
        Phase = BoostPhase.Idle;
        PhaseStart = now;
        Multiplier = 1.0;
        return true;
    }

    private void EnterRecovery(double now)
    {
        Phase = BoostPhase.Recovery;
        PhaseStart = now;
    }

    /// <summary>
    /// Advances timed transitions. Returns true when the phase changed.
    /// </summary>
    public bool Update(double now)
    {
        if (Phase == BoostPhase.Charging && now - PhaseStart >= _cfg.ChargeSeconds - 1e-9)
        {
            Phase = BoostPhase.Active;
            PhaseStart = now;
            return true;
        }
        if (Phase == BoostPhase.Recovery && now - PhaseStart >= RecoveryDuration - 1e-9)
        {
            Phase = BoostPhase.Idle;
            PhaseStart = now;
            Multiplier = 1.0;
            return true;
        }
        return false;
    }

    public double PhaseFraction(double now)
    {
        return Phase switch
        {
            BoostPhase.Charging => Clamp01((now - PhaseStart) / _cfg.ChargeSeconds),
            BoostPhase.Recovery => Clamp01((now - PhaseStart) / RecoveryDuration),
            _ => 1.0
        };
    }

    /// <summary>
    /// Target terminal speed multiplier (relative to normal ship top speed) at this instant.
    /// </summary>
    public double SpeedFactor(double now)
    {
        switch (Phase)
        {
            case BoostPhase.Charging:
                return _cfg.ChargeMaxSpeedFactor;
            case BoostPhase.Active:
                return Multiplier;
            case BoostPhase.Recovery:
                // Recovery is an active brake handled in BoostManager (velocity decays exponentially);
                // drag is disabled in DragLossFactor so physics does not eat the brake curve.
                return 1.0;
            default:
                return 1.0;
        }
    }

    public double RecoveryFraction(double now)
    {
        if (Phase != BoostPhase.Recovery)
        {
            return Phase == BoostPhase.Idle ? 1.0 : 0.0;
        }
        return Clamp01((now - PhaseStart) / RecoveryDuration);
    }

    /// <summary>
    /// Multiplier applied to thruster force. Boost never multiplies thrust: acceleration stays
    /// normal, only drag changes (less drag -> higher terminal speed, more drag -> slow charge).
    /// </summary>
    public double ThrustFactor(double now)
    {
        return 1.0;
    }

    /// <summary>
    /// Factor applied to drag velocity loss (1 = normal drag, &lt;1 = less drag, &gt;1 = more drag,
    /// 0 = no drag at all). Terminal speed scales as (ThrustFactor * (1 / DragLossFactor))^(1/3).
    /// </summary>
    public double DragLossFactor(double now)
    {
        if (Phase == BoostPhase.Recovery)
        {
            // The active brake owns the velocity curve; physical drag would otherwise cut up to 80%
            // of the speed in one fixed step at high speed and break BrakeDistance.
            return 0.0;
        }
        double target = Math.Max(0.01, SpeedFactor(now));
        // terminal = (ThrustFactor * D)^(1/3) with ThrustFactor = 1 => loss factor = 1 / target^3
        return 1.0 / Math.Pow(target, 3.0);
    }

    private static double Clamp01(double v)
    {
        return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
    }
}

public static class BoostMath
{
    public static double NormalizedSize(double massTonnes, BoostTuning cfg)
    {
        if (massTonnes <= cfg.SmallShipMassTonnes)
        {
            return 0.0;
        }
        if (massTonnes >= cfg.HugeShipMassTonnes)
        {
            return 1.0;
        }
        return (massTonnes - cfg.SmallShipMassTonnes) / (cfg.HugeShipMassTonnes - cfg.SmallShipMassTonnes);
    }

    public static double SizeScale(double massTonnes, BoostTuning cfg)
    {
        return 1.0 + (cfg.HugeShipSizeScale - 1.0) * NormalizedSize(massTonnes, cfg);
    }

    public static double ComputeMultiplier(int superEngines, double massTonnes, BoostTuning cfg)
    {
        double baseValue = cfg.BaseMultiplier * SizeScale(massTonnes, cfg);
        double value = baseValue + Math.Max(0, superEngines) * cfg.BonusPerSuperEngine;
        return Math.Clamp(value, 1.0, cfg.MaxMultiplier);
    }

    public static double ComputeRecoveryDuration(double massTonnes, BoostTuning cfg)
    {
        double scale = cfg.RecoverySmallScale + (cfg.RecoveryHugeScale - cfg.RecoverySmallScale) * NormalizedSize(massTonnes, cfg);
        return cfg.RecoverySeconds * scale;
    }

    /// <summary>
    /// Scales the drag loss of one step by factor without allowing the speed to drop by more than 90% in a single step.
    /// </summary>
    public static double ScaleDragScalar(double initialSpeed, double baseResultSpeed, double factor)
    {
        double delta = initialSpeed - baseResultSpeed;
        if (delta <= 0.0 || initialSpeed <= 0.0)
        {
            return baseResultSpeed;
        }
        double scale = Math.Max(0.0, factor);
        double maxScale = 0.9 * initialSpeed / delta;
        if (scale > maxScale)
        {
            scale = maxScale;
        }
        return initialSpeed - delta * scale;
    }

    /// <summary>Fraction of the entry speed still left at the end of Recovery braking (1%).</summary>
    public const double RecoveryEndSpeedFraction = 0.01;

    /// <summary>Exponential decay rate for Recovery braking: speed(t) = v0 * exp(-rate * t).</summary>
    public static double RecoveryBrakeRate(double recoveryDuration)
    {
        return -Math.Log(RecoveryEndSpeedFraction) / Math.Max(0.01, recoveryDuration);
    }

    /// <summary>Velocity multiplier for one simulation step during Recovery braking.</summary>
    public static double RecoverySpeedFactorForStep(double timeStep, double recoveryDuration)
    {
        double dt = Math.Max(0.0, timeStep);
        return Math.Exp(-RecoveryBrakeRate(recoveryDuration) * dt);
    }

    /// <summary>Distance covered while braking from speed to 0.01*speed over recoveryDuration.</summary>
    public static double BrakeDistance(double speed, double recoveryDuration)
    {
        double v = Math.Max(0.0, speed);
        double rate = RecoveryBrakeRate(recoveryDuration);
        return v * (1.0 - RecoveryEndSpeedFraction) / rate;
    }
}

public enum AutoCancelAction
{
    None = 0,
    Recovery = 1,
    CancelToIdle = 2
}

/// <summary>Confirmed command shape relevant to boost auto-cancel.</summary>
public enum BoostCommandStatus
{
    None = 0,
    MoveWithLocation = 1,
    MoveWithoutLocation = 2,
    Attack = 3,
    OtherCommand = 4
}

/// <summary>
/// Pure AI boost policy (stage 7 Q113: AI boosts only for movement, never in combat).
/// No game dependencies.
/// </summary>
public static class BoostAiPolicy
{
    /// <summary>
    /// AI boost may start only when enabled, outside combat, from Idle, with a real
    /// MoveCommand destination (a manual boost without a destination stays a player-only feature).
    /// </summary>
    public static bool CanStart(bool aiBoostEnabled, bool inCombat, BoostPhase phase, bool hasMoveLocation, bool modeAllowsBoost = true)
    {
        return aiBoostEnabled && !inCombat && phase == BoostPhase.Idle && hasMoveLocation && modeAllowsBoost;
    }

    /// <summary>An AI boost in any non-Idle phase is cancelled as soon as combat starts.</summary>
    public static bool ShouldCancelOnCombat(bool inCombat, BoostPhase phase)
    {
        return inCombat && phase != BoostPhase.Idle;
    }

    /// <summary>7.5-prewave/Q113 guard (iceman-12): human player ships never get AI boost.</summary>
    public static bool CanStartForAiShip(bool isHumanPlayerShip, bool aiBoostEnabled, bool inCombat, BoostPhase phase, bool hasMoveLocation, bool modeAllowsBoost)
    {
        return !isHumanPlayerShip && CanStart(aiBoostEnabled, inCombat, phase, hasMoveLocation, modeAllowsBoost);
    }

    /// <summary>Combat notify cancels only a boost the AI itself started (manual/player boosts stay).</summary>
    public static bool ShouldCancelAiOnCombat(bool aiStarted, BoostPhase phase)
    {
        return aiStarted && ShouldCancelOnCombat(true, phase);
    }
}

public static class BoostAutoCancel
{
    /// <summary>
    /// Stage 7 fix (H6-1): an AttackCommand or a MoveCommand without Location would leave
    /// Charging/Active boost hanging with weapons and shields offline. Cancel to Idle for both
    /// player and AI; a manual boost with no command keeps the old behaviour (stays Active).
    /// </summary>
    public static AutoCancelAction DecideForCommand(BoostPhase phase, BoostCommandStatus command, double distance, double arriveDistance, double speed, double recoveryDuration)
    {
        if (phase != BoostPhase.Charging && phase != BoostPhase.Active)
        {
            return AutoCancelAction.None;
        }
        if (command == BoostCommandStatus.Attack || command == BoostCommandStatus.MoveWithoutLocation)
        {
            return AutoCancelAction.CancelToIdle;
        }
        return Decide(phase, command == BoostCommandStatus.MoveWithLocation, distance, arriveDistance, speed, recoveryDuration);
    }

    /// <summary>
    /// Decides what to do with Charging/Active boost when a destination exists or not.
    /// Pure decision table:
    /// - no destination: no automatic action (manual boost from standstill must stay Active
    ///   after charging; the player cancels it with K);
    /// - at destination and stopped: Charging keeps charging (a new order may come before Active),
    ///   Active is cancelled to Idle instead of hanging with systems offline;
    /// - otherwise Recovery starts when the remaining distance fits the active brake distance.
    /// No alignment gate: a ship inside its own turning circle must still be able to brake,
    /// otherwise it would orbit the target forever in Active.
    /// </summary>
    public static AutoCancelAction Decide(BoostPhase phase, bool hasDestination, double distance, double arriveDistance, double speed, double recoveryDuration)
    {
        if (phase != BoostPhase.Charging && phase != BoostPhase.Active)
        {
            return AutoCancelAction.None;
        }
        double v = Math.Max(0.0, speed);
        if (!hasDestination)
        {
            // Manual boost without a MoveCommand is never auto-cancelled: it may be started
            // from standstill and the player gives a move order after charging. Cancel with K.
            return AutoCancelAction.None;
        }
        double arrive = Math.Max(1.0, arriveDistance);
        if (distance <= arrive && v <= 1.0)
        {
            return phase == BoostPhase.Active ? AutoCancelAction.CancelToIdle : AutoCancelAction.None;
        }
        double leadDist = Math.Max(arrive, BoostMath.BrakeDistance(v, recoveryDuration));
        return distance <= leadDist ? AutoCancelAction.Recovery : AutoCancelAction.None;
    }
}
