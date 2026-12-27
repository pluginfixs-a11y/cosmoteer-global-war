using System;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Radar;

public readonly struct RadarProfile
{
    public RadarMode Mode { get; init; }
    public float RangeMeters { get; init; }
    public float Clarity { get; init; }
    public int Blocks { get; init; }
    public bool IsStation { get; init; }
}

public static class RadarGeometry
{
    public static float NormalizeDegrees(float degrees)
    {
        float d = degrees % 360f;
        return d < 0f ? d + 360f : d;
    }

    public static float AngleDegrees(WorldVector2 from, WorldVector2 to)
    {
        return NormalizeDegrees(MathF.Atan2(to.Y - from.Y, to.X - from.X) * (180f / MathF.PI));
    }

    public static float AngleDiffDegrees(float a, float b)
    {
        float d = NormalizeDegrees(a - b);
        if (d > 180f) d -= 360f;
        return d;
    }

    public static float HalfWidthDegrees(RadarMode mode)
    {
        return mode switch
        {
            RadarMode.Cone => 45f,
            RadarMode.Hemisphere => 90f,
            _ => 180f
        };
    }

    public static bool InSector(WorldVector2 sourcePos, float headingRadians, RadarMode mode, WorldVector2 targetPos)
    {
        if (mode == RadarMode.Sphere)
        {
            return true;
        }
        float heading = NormalizeDegrees(headingRadians * (180f / MathF.PI));
        float bearing = AngleDegrees(sourcePos, targetPos);
        return MathF.Abs(AngleDiffDegrees(bearing, heading)) <= HalfWidthDegrees(mode) + 1e-4f;
    }

    public static float ModeRangeFactor(RadarMode mode, RadarTuning t)
    {
        return mode switch
        {
            RadarMode.Cone => t.ConeRangeFactor,
            RadarMode.Hemisphere => t.HemisphereRangeFactor,
            _ => t.SphereRangeFactor
        };
    }

    public static float ModeClarityFactor(RadarMode mode, RadarTuning t)
    {
        return mode switch
        {
            RadarMode.Cone => t.ConeClarity,
            RadarMode.Hemisphere => t.HemisphereClarity,
            _ => t.SphereClarity
        };
    }

    public static RadarProfile Profile(RadarEntity source, RadarTuning t)
    {
        if (source.IsStation)
        {
            float range = source.StaticRangeMeters > 0f
                ? source.StaticRangeMeters
                : source.Kind == RadarTargetKind.Tower ? t.TowerRangeMeters : t.StationRangeMeters;
            return new RadarProfile
            {
                Mode = RadarMode.Sphere,
                RangeMeters = range,
                Clarity = 1f,
                Blocks = 1,
                IsStation = true
            };
        }
        int blocks = Math.Max(0, source.RadarBlocks);
        if (blocks <= 0)
        {
            return new RadarProfile
            {
                Mode = RadarMode.Sphere,
                RangeMeters = t.CabinRangeMeters,
                Clarity = t.CabinClarity,
                Blocks = 0,
                IsStation = false
            };
        }
        RadarMode mode = source.Mode;
        float rangeMeters = t.RangeForBlocks(blocks) * ModeRangeFactor(mode, t);
        if (mode == RadarMode.Cone && rangeMeters < t.MinConeRangeMeters)
        {
            rangeMeters = t.MinConeRangeMeters;
        }
        return new RadarProfile
        {
            Mode = mode,
            RangeMeters = rangeMeters,
            Clarity = ModeClarityFactor(mode, t),
            Blocks = blocks,
            IsStation = false
        };
    }

    public static float EffectiveSignal(RadarEntity target, RadarTuning t)
    {
        float signal = target.Signal > 0f ? target.Signal : SignalForEntity(target, t);
        // Wrecks have Active=false only to suppress radar emission/RWR; they are not stealthed
        // passive ships, so their debris signal must not be halved by PassiveSignalFactor.
        if (!target.IsStation && !target.Active && target.Kind != RadarTargetKind.Wreck)
        {
            signal *= t.PassiveSignalFactor;
        }
        return signal;
    }

    public static float SignalForEntity(RadarEntity entity, RadarTuning t)
    {
        return entity.Kind switch
        {
            RadarTargetKind.Station => entity.Signal > 0f ? entity.Signal : t.SignalStation,
            RadarTargetKind.Tower => entity.Signal > 0f ? entity.Signal : t.SignalTower,
            _ => entity.Signal > 0f ? entity.Signal : t.SignalSmall
        };
    }

    public static float DetectionRange(RadarEntity source, RadarEntity target, RadarProfile profile, bool inNebula, RadarTuning t)
    {
        float signal = EffectiveSignal(target, t);
        // Cabin default is a fixed 5 km circular radar (answer 13), not scaled by target size.
        float range = (profile.Blocks == 0 && !profile.IsStation)
            ? profile.RangeMeters
            : profile.RangeMeters * MathF.Min(signal, t.MaxSignal);
        if (inNebula)
        {
            float cap = profile.Blocks >= t.StrongRadarBlocks ? t.StrongNebulaRangeCapMeters : t.NebulaRangeCapMeters;
            if (range > cap) range = cap;
        }
        return range;
    }

    public static float EffectiveClarity(RadarProfile profile, bool inNebula, RadarTuning t)
    {
        return profile.Clarity * (inNebula ? t.NebulaClarityFactor : 1f);
    }

    public static bool IsHostile(int observerFaction, int targetFaction, Func<int, int, bool>? hostileOverride = null)
    {
        return hostileOverride != null
            ? hostileOverride(observerFaction, targetFaction)
            : StrategyFactions.Hostile(observerFaction, targetFaction);
    }

    public static RadarIdentity IdentityFor(int observerFaction, int targetFaction, Func<int, int, bool>? hostileOverride = null)
    {
        if (targetFaction == observerFaction) return RadarIdentity.Ally;
        if (IsHostile(observerFaction, targetFaction, hostileOverride)) return RadarIdentity.Enemy;
        if (StrategyFactions.TeamForFaction(observerFaction) == StrategyFactions.TeamForFaction(targetFaction))
        {
            return RadarIdentity.Ally;
        }
        return RadarIdentity.Neutral;
    }
}

public readonly struct RadarCoverageCircle
{
    public RadarCoverageCircle(WorldVector2 center, float rangeMeters)
    {
        Center = center;
        RangeMeters = rangeMeters;
    }

    public WorldVector2 Center { get; }
    public float RangeMeters { get; }
}
