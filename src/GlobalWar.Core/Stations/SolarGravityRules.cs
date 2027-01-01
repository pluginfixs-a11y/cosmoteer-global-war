using System;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Stations;

/// <summary>
/// 8.7: GlobalWar solar gravity. Vanilla Cosmoteer 0.30.5a has no gravity on ships (only heat in
/// PlanetDoodad.ProximityEffects), so GlobalWar adds a small pull toward the sun for anchor-capable
/// stations near it: the anchor holds against it, an unanchored/disabled/destroyed anchor drifts.
/// Linear falloff 0 at MaxRangeMeters -> MaxAcceleration at FullStrengthRangeMeters (and below).
/// </summary>
public static class SolarGravityRules
{
    public const float MaxRangeMeters = 60_000f;
    public const float FullStrengthRangeMeters = 30_000f;
    public const float MaxAcceleration = 3.0f;

    public static float AccelerationAt(float distanceMeters)
    {
        if (!float.IsFinite(distanceMeters))
        {
            return 0f;
        }
        if (distanceMeters >= MaxRangeMeters)
        {
            return 0f;
        }
        if (distanceMeters <= FullStrengthRangeMeters)
        {
            return MaxAcceleration;
        }
        return MaxAcceleration * (MaxRangeMeters - distanceMeters) / (MaxRangeMeters - FullStrengthRangeMeters);
    }

    /// <summary>Acceleration vector toward the world origin (sun at 0,0). Zero for non-finite input.</summary>
    public static WorldVector2 AccelerationAt(WorldVector2 position)
    {
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y))
        {
            return default;
        }
        double d = Math.Sqrt((double)position.X * position.X + (double)position.Y * position.Y);
        if (!double.IsFinite(d) || d < 1.0)
        {
            return default;
        }
        float mag = AccelerationAt((float)d);
        if (mag <= 0f)
        {
            return default;
        }
        float inv = (float)(mag / d);
        return new WorldVector2(-position.X * inv, -position.Y * inv);
    }
}
