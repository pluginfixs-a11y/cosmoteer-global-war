using System;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Tunnels;

/// <summary>
/// 8.6a spike: pure, game-free rules for a speed tunnel between two gate stations
/// (capsule corridor along A->B, gate ownership/destruction activity, combined drag cap).
/// </summary>
public static class TunnelRules
{
    public const float MinRadiusMeters = 100f;
    public const float MaxRadiusMeters = 50000f;
    public const double MinScale = 1.0;
    public const double MaxTunnelScale = 20.0;

    /// <summary>Length of segment A-B in meters; 0 when non-finite or degenerate.</summary>
    public static float Length(WorldVector2 a, WorldVector2 b)
    {
        if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(b.X) || !float.IsFinite(b.Y))
        {
            return 0f;
        }
        double dx = (double)b.X - a.X;
        double dy = (double)b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        return double.IsFinite(len) ? (float)len : 0f;
    }

    /// <summary>
    /// Distance squared from p to the segment A-B (clamped to the endpoints outside [0, L]) and the
    /// signed projection distance <paramref name="along"/> from A towards B (0 at A, Length at B;
    /// can be negative or beyond B). Degenerate/non-finite input yields NaN distance and along 0.
    /// </summary>
    public static float DistanceToSegmentSq(WorldVector2 p, WorldVector2 a, WorldVector2 b, out float along)
    {
        along = 0f;
        if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(b.X) || !float.IsFinite(b.Y))
        {
            return float.NaN;
        }
        double abx = (double)b.X - a.X;
        double aby = (double)b.Y - a.Y;
        double lenSq = abx * abx + aby * aby;
        if (lenSq <= 1e-9)
        {
            return float.NaN;
        }
        double apx = (double)p.X - a.X;
        double apy = (double)p.Y - a.Y;
        double t = (apx * abx + apy * aby) / lenSq;
        double len = Math.Sqrt(lenSq);
        double rawAlong = t * len;
        along = (float)rawAlong;
        double tc = t < 0.0 ? 0.0 : (t > 1.0 ? 1.0 : t);
        double cx = apx - abx * tc;
        double cy = apy - aby * tc;
        double distSq = cx * cx + cy * cy;
        return (float)distSq;
    }

    /// <summary>True when pos lies inside the capsule of radius around segment A-B (projection in [0, L] and distSq &lt;= radius^2).</summary>
    public static bool Contains(WorldVector2 pos, float radius, WorldVector2 a, WorldVector2 b)
    {
        if (!float.IsFinite(radius) || radius < MinRadiusMeters || radius > MaxRadiusMeters)
        {
            return false;
        }
        float len = Length(a, b);
        if (len <= 1e-3f || !float.IsFinite(len))
        {
            return false;
        }
        float distSq = DistanceToSegmentSq(pos, a, b, out float along);
        if (!float.IsFinite(distSq) || !float.IsFinite(along))
        {
            return false;
        }
        if (along < 0f || along > len)
        {
            return false;
        }
        return distSq <= radius * radius;
    }

    public static bool Contains(TunnelPair? tunnel, WorldVector2 pos, float radius)
    {
        if (tunnel == null)
        {
            return false;
        }
        return Contains(pos, radius, tunnel.A, tunnel.B);
    }

    /// <summary>+1 when velocity points A->B, -1 when B->A, 0 when zero/NaN.</summary>
    public static int DirectionSign(WorldVector2 velocity, WorldVector2 a, WorldVector2 b)
    {
        if (!float.IsFinite(velocity.X) || !float.IsFinite(velocity.Y))
        {
            return 0;
        }
        double abx = (double)b.X - a.X;
        double aby = (double)b.Y - a.Y;
        double dot = (double)velocity.X * abx + (double)velocity.Y * aby;
        if (!double.IsFinite(dot) || Math.Abs(dot) < 1e-6)
        {
            return 0;
        }
        return dot > 0.0 ? 1 : -1;
    }

    /// <summary>
    /// Combined drag loss factor (1 = vanilla drag, &lt;1 = less drag -> higher terminal speed).
    /// Outside an active tunnel only the boost target applies (boostTarget 1 = no boost, 0.5 = Charging, M = Active).
    /// Inside an active tunnel the effective target is max(boostTarget, clamp(tunnelScale, 1, 20)):
    /// the tunnel cap is separate and never multiplies with the boost multiplier.
    /// Recovery (loss 0) is handled by the caller before this function.
    /// </summary>
    public static double EffectiveDragLoss(double boostTarget, double tunnelScale, bool inActiveTunnel)
    {
        if (!double.IsFinite(boostTarget) || !double.IsFinite(tunnelScale))
        {
            return 1.0;
        }
        double target = Math.Max(0.01, boostTarget);
        if (inActiveTunnel)
        {
            double scale = tunnelScale < MinScale ? MinScale : (tunnelScale > MaxTunnelScale ? MaxTunnelScale : tunnelScale);
            target = Math.Max(target, scale);
        }
        double loss = 1.0 / Math.Pow(target, 3.0);
        return double.IsFinite(loss) ? loss : 1.0;
    }

    /// <summary>
    /// A tunnel is active only while both gate stations exist, are alive, and belong to the same
    /// non-neutral, non-pirate faction. Missing state or data (fail-closed) => false.
    /// </summary>
    public static bool IsTunnelActive(StrategyState? state, WorldModel? world, TunnelPair? tunnel)
    {
        if (state == null || world == null || tunnel == null)
        {
            return false;
        }
        if (tunnel.AId == tunnel.BId)
        {
            return false;
        }
        System.Collections.Generic.List<StationRecord>? stations = state.Stations;
        if (stations == null)
        {
            return false;
        }
        StationRecord? a = null;
        StationRecord? b = null;
        for (int i = 0; i < stations.Count; i++)
        {
            StationRecord? s = stations[i];
            if (s == null || !s.StrategicPointId.HasValue)
            {
                continue;
            }
            int pid = s.StrategicPointId.Value;
            if (pid == tunnel.AId)
            {
                if (a != null)
                {
                    return false; // duplicate gate record: ambiguous ownership
                }
                a = s;
            }
            else if (pid == tunnel.BId)
            {
                if (b != null)
                {
                    return false;
                }
                b = s;
            }
        }
        if (a == null || b == null)
        {
            return false;
        }
        if (!IsAlive(a) || !IsAlive(b))
        {
            return false;
        }
        int faction = a.FactionId;
        if (faction != b.FactionId)
        {
            return false;
        }
        if (faction == FactionModel.Neutral || faction == FactionModel.Pirates || faction < 0)
        {
            return false;
        }
        return true;
    }

    /// <summary>Auto-cancel of boost (Recovery/CancelToIdle) is suppressed only inside an active corridor while tunnels are enabled.</summary>
    public static bool SuppressAutoCancel(bool enabled, bool inActiveTunnel)
    {
        return enabled && inActiveTunnel;
    }

    private static bool IsAlive(StationRecord station)
    {
        return station.DestroyedAtTick <= 0 && float.IsFinite(station.Health) && station.Health > 0f;
    }
}
