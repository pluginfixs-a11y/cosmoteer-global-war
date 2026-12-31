using System;
using System.Collections.Generic;

namespace GlobalWar.Core.Combat;

/// <summary>
/// Stage 7.2 combat tuning (game-free): sun heat law, weapon range x4 damage falloff and
/// beam range/time decay. Constants live here so tests and the mod Harmony patches share one source.
/// </summary>
public static class CombatRules
{
    public const float SunHeatFullRangeMeters = 10_000f;
    public const float SunHeatMaxRangeMeters = 30_000f;
    public const float WeaponRangeMultiplier = 4f;
    public const float MinRangeDamageFraction = 0.01f;
    public const float BeamDecaySeconds = 10f;

    /// <summary>Sun burn scale from the sun center: 100% at &lt;= 10 km, 0 at &gt;= 30 km, linear between.</summary>
    public static float SunHeatScale(float distanceMeters)
    {
        if (!float.IsFinite(distanceMeters))
        {
            return 0f; // NaN/Inf: no heat (fail-safe; -Inf must not read as <= 10 km = full heat)
        }
        if (distanceMeters <= SunHeatFullRangeMeters)
        {
            return 1f;
        }
        if (distanceMeters >= SunHeatMaxRangeMeters)
        {
            return 0f;
        }
        return (SunHeatMaxRangeMeters - distanceMeters) / (SunHeatMaxRangeMeters - SunHeatFullRangeMeters);
    }

    /// <summary>
    /// Weapon damage factor at the given traveled distance for a shot whose rules max range is
    /// maxRangeMeters (= 4x vanilla). 100% until vanilla range (R/4), then linear down to 1% at R.
    /// </summary>
    public static float WeaponFalloff(float distanceMeters, float maxRangeMeters)
    {
        if (!float.IsFinite(distanceMeters) || !float.IsFinite(maxRangeMeters) || maxRangeMeters <= 0f)
        {
            return 1f;
        }
        float vanillaRange = maxRangeMeters / WeaponRangeMultiplier;
        if (distanceMeters <= vanillaRange)
        {
            return 1f;
        }
        if (distanceMeters >= maxRangeMeters)
        {
            return MinRangeDamageFraction;
        }
        float t = (distanceMeters - vanillaRange) / (maxRangeMeters - vanillaRange);
        return 1f + (MinRangeDamageFraction - 1f) * t;
    }

    /// <summary>
    /// Remaps raw BeamEmitter.GetRangeT (distance / max range, 0..1) so the range curve stays
    /// at 100% until the vanilla range (1/4 of the x4 range) and descends linearly to 1% at max range.
    /// </summary>
    public static float BeamRangeT(float rawRangeT)
    {
        if (!float.IsFinite(rawRangeT))
        {
            return 1f; // same safe floor as LerpFullToOnePercent(NaN): minimum effect (-Inf must not give 100%)
        }
        float t = (rawRangeT - 0.25f) / 0.75f;
        return t <= 0f ? 0f : t >= 1f ? 1f : t;
    }

    /// <summary>Lerp([1, 1%], t) used by beam rules Hit/MediaEffectsScaleOverRange and OverRampUp.</summary>
    public static float LerpFullToOnePercent(float t)
    {
        if (!float.IsFinite(t))
        {
            return MinRangeDamageFraction; // NaN/Inf: minimum effect (fail-safe)
        }
        t = t <= 0f ? 0f : t >= 1f ? 1f : t;
        return 1f + (MinRangeDamageFraction - 1f) * t;
    }

    /// <summary>Combined beam scale: distance curve from raw GetRangeT plus ramp-up time T.</summary>
    public static float BeamCombinedEffectScale(float rawRangeT, float rampUpT)
    {
        return LerpFullToOnePercent(BeamRangeT(rawRangeT)) * LerpFullToOnePercent(rampUpT);
    }

    // Bullet rules whose Range was multiplied by 4 in mod/mod.rules. Missiles, mines, utility beams and
    // the flak AoE field are intentionally excluded (vanilla behaviour).
    private static readonly HashSet<string> FalloffBulletIds = new HashSet<string>(StringComparer.Ordinal)
    {
        "cosmoteer.bullet_deck",
        "cosmoteer.bullet_deck_overclock",
        "cosmoteer.bullet_large",
        "cosmoteer.bullet_large_overclock",
        "cosmoteer.bullet_large_overclock_shrapnel",
        "cosmoteer.bullet_med",
        "cosmoteer.bullet_railgun",
        // Vanilla typo in Data/shots/bullet_railgun/overclock/bullet_railgun_overclock*.rules.
        "cosomoteer.bullet_railgun_overclock",
        "cosomoteer.bullet_railgun_overclock_fragment",
        "cosmoteer.laser_bolt_small",
        "cosmoteer.laser_bolt_large",
        "cosmoteer.laser_bolt_large_overclock",
        "cosmoteer.disruptor_bolt",
        "cosmoteer.disruptor_bolt_overclock",
        "cosmoteer.pd_shot",
    };

    public static IReadOnlyCollection<string> BulletFalloffIds => FalloffBulletIds;

    /// <summary>True only for the combat bullet rules whose range is scaled x4 and damage decays with distance.</summary>
    public static bool ShouldFalloffBullet(string ruleId)
    {
        return !string.IsNullOrEmpty(ruleId) && FalloffBulletIds.Contains(ruleId);
    }
}
