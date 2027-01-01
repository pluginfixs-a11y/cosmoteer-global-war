using System;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Stations;

/// <summary>8.7 (O-14): life cycle of a <c>globalwar.station_anchor</c> part on one ship.</summary>
public enum AnchorPhase
{
    Off = 0,
    Activating = 1,
    Anchored = 2
}

/// <summary>Per-ship anchor memory kept by the mod (ConditionalWeakTable; never serialized).</summary>
public sealed class AnchorState
{
    public AnchorPhase Phase;
    public WorldVector2 AnchorPosition;
    public float HoldSeconds;
    public double LastNow;
}

/// <summary>
/// 8.7 (O-14, Gravity Anchor idea from Career 2.0 October 2026 dev update): pure, game-free rules.
/// An active anchor starts in Activating (pulls the ship back to the activation point, drains a lot of
/// battery), becomes Anchored after the ship stays at that point and is nearly stationary for a few
/// seconds (stronger pull, much lower drain). Toggle off / no battery / destroyed part drops the hold.
/// </summary>
public static class AnchorRules
{
    public const float ActivateMaxSpeed = 80f;
    public const float ActivateGain = 1.5f;
    public const float ArriveRadiusMeters = 60f;
    public const float ArriveSpeed = 4f;
    public const float ArriveHoldSeconds = 3f;
    public const float HoldMaxSpeed = 200f;
    public const float HoldGain = 6f;
    public const float ActivateMinBatteryFraction = 0.75f;
    public const float ActivateDrainPerSecond = 40f;
    public const float AnchoredDrainPerSecond = 4f;

    /// <summary>Battery drain per second in the given phase (0 in Off).</summary>
    public static float DrainRate(AnchorPhase phase)
    {
        return phase == AnchorPhase.Activating ? ActivateDrainPerSecond
            : phase == AnchorPhase.Anchored ? AnchoredDrainPerSecond
            : 0f;
    }

    /// <summary>Activation needs near-full battery (developer mechanic); NaN/negative -> false.</summary>
    public static bool CanActivate(float batteryFraction)
    {
        return float.IsFinite(batteryFraction) && batteryFraction >= ActivateMinBatteryFraction;
    }

    public static void Reset(AnchorState state)
    {
        if (state == null) return;
        state.Phase = AnchorPhase.Off;
        state.HoldSeconds = 0f;
        state.AnchorPosition = default;
    }

    /// <summary>
    /// Advances one anchor. Returns the velocity the ship should have this tick (the caller writes it
    /// to the physics body when the phase is not Off; when Off the input velocity is returned untouched).
    /// Any non-finite input fails closed to Off with no pull.
    /// </summary>
    public static WorldVector2 Step(
        AnchorState state,
        bool activePart,
        float batteryFraction,
        WorldVector2 position,
        WorldVector2 velocity,
        float dt,
        double now)
    {
        if (state == null)
        {
            return velocity;
        }
        bool finitePos = float.IsFinite(position.X) && float.IsFinite(position.Y);
        bool finiteVel = float.IsFinite(velocity.X) && float.IsFinite(velocity.Y);
        if (!finitePos || !finiteVel || !double.IsFinite(now) || !float.IsFinite(dt) || !float.IsFinite(batteryFraction))
        {
            Reset(state);
            return finiteVel ? velocity : default;
        }
        if (now + 1e-9 < state.LastNow)
        {
            // Logical time rewound (QuickLoad/rollback on the same Ship instance): never trust the old point;
            // stay Off for this tick and re-evaluate activation on the next one.
            Reset(state);
            state.LastNow = now;
            return velocity;
        }
        state.LastNow = now;
        if (!activePart)
        {
            Reset(state);
            return velocity;
        }
        if (!(dt > 0f))
        {
            // Paused/stalled update: keep the phase, do not integrate arrival time.
            return state.Phase == AnchorPhase.Off ? velocity : Desired(state, position);
        }
        if (dt > 0.5f) dt = 0.5f;

        if (state.Phase == AnchorPhase.Off)
        {
            if (!CanActivate(batteryFraction))
            {
                return velocity;
            }
            state.AnchorPosition = position;
            state.Phase = AnchorPhase.Activating;
            state.HoldSeconds = 0f;
        }
        if (state.Phase == AnchorPhase.Activating)
        {
            float dist = state.AnchorPosition.DistanceTo(position);
            float speed = (float)Math.Sqrt((double)velocity.X * velocity.X + (double)velocity.Y * velocity.Y);
            if (float.IsFinite(dist) && float.IsFinite(speed) && dist <= ArriveRadiusMeters && speed <= ArriveSpeed)
            {
                state.HoldSeconds += dt;
            }
            else
            {
                state.HoldSeconds = 0f;
            }
            if (state.HoldSeconds >= ArriveHoldSeconds)
            {
                state.Phase = AnchorPhase.Anchored;
                state.HoldSeconds = 0f;
            }
        }
        return Desired(state, position);
    }

    private static WorldVector2 Desired(AnchorState state, WorldVector2 position)
    {
        float gain = state.Phase == AnchorPhase.Anchored ? HoldGain : ActivateGain;
        float max = state.Phase == AnchorPhase.Anchored ? HoldMaxSpeed : ActivateMaxSpeed;
        float dx = state.AnchorPosition.X - position.X;
        float dy = state.AnchorPosition.Y - position.Y;
        float vx = dx * gain;
        float vy = dy * gain;
        if (!float.IsFinite(vx) || !float.IsFinite(vy))
        {
            Reset(state);
            return default;
        }
        float lenSq = vx * vx + vy * vy;
        if (lenSq > max * max)
        {
            float len = MathF.Sqrt(lenSq);
            if (!(len > 1e-6f) || !float.IsFinite(len))
            {
                return default;
            }
            vx = vx / len * max;
            vy = vy / len * max;
        }
        return new WorldVector2(vx, vy);
    }
}
