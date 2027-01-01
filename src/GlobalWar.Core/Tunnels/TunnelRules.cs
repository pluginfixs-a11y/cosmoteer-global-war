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
    /// <summary>8.6a decision B (01.01.2027): cap for the super-engine thrust contribution inside a tunnel.</summary>
    public const double MaxSuperEngineFactor = 3.0;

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
    /// 8.6b (reviewer fix): corridor direction for a ship state. A moving sample uses its velocity
    /// sign; a zero-velocity sample (Recovery braking, impact) keeps <paramref name="previousDir"/>
    /// when known instead of flipping to A->B, and only a first-ever zero sample falls back to the
    /// nearer gate. Always returns +1 or -1.
    /// </summary>
    public static int ResolveDirectionSign(int previousDir, WorldVector2 velocity, WorldVector2 pos, WorldVector2 a, WorldVector2 b)
    {
        int dir = DirectionSign(velocity, a, b);
        if (dir != 0)
        {
            return dir;
        }
        if (previousDir != 0)
        {
            return previousDir >= 0 ? 1 : -1;
        }
        float len = Length(a, b);
        if (!(len > 1f) || !float.IsFinite(len))
        {
            return 1;
        }
        float distSq = DistanceToSegmentSq(pos, a, b, out float along);
        if (!float.IsFinite(distSq) || !float.IsFinite(along))
        {
            return 1;
        }
        return along <= len * 0.5f ? 1 : -1;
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
        return EffectiveDragLoss(boostTarget, tunnelScale, 1.0, inActiveTunnel);
    }

    /// <summary>
    /// 8.6a decision B (01.01.2027): super engines add their thrust potential inside a tunnel (their
    /// force relative to the ship's normal thrusters), so the effective tunnel multiplier is
    /// clamp(tunnelScale, 1, 20) * clamp(superEngineFactor, 1, MaxSuperEngineFactor). Outside a tunnel
    /// only boostTarget applies, exactly as before. Recovery (loss 0) is handled by the caller.
    /// </summary>
    public static double EffectiveDragLoss(double boostTarget, double tunnelScale, double superEngineFactor, bool inActiveTunnel)
    {
        if (!double.IsFinite(boostTarget) || !double.IsFinite(tunnelScale))
        {
            return 1.0;
        }
        double target = Math.Max(0.01, boostTarget);
        if (inActiveTunnel)
        {
            double scale = tunnelScale < MinScale ? MinScale : (tunnelScale > MaxTunnelScale ? MaxTunnelScale : tunnelScale);
            double sf = !double.IsFinite(superEngineFactor) ? 1.0
                : (superEngineFactor < 1.0 ? 1.0 : (superEngineFactor > MaxSuperEngineFactor ? MaxSuperEngineFactor : superEngineFactor));
            target = Math.Max(target, scale * sf);
        }
        double loss = 1.0 / Math.Pow(target, 3.0);
        return double.IsFinite(loss) ? loss : 1.0;
    }

    /// <summary>
    /// Speed multiplier contributed by super engines when active: cbrt((normal + super) / normal).
    /// Returns 1 when there are no super engines, the ship has no normal thrusters, or input is invalid.
    /// </summary>
    public static double SuperEngineSpeedFactor(double superEngineForce, double normalThrustForce)
    {
        if (!double.IsFinite(superEngineForce) || !double.IsFinite(normalThrustForce)
            || superEngineForce <= 0.0 || normalThrustForce <= 1e-6)
        {
            return 1.0;
        }
        double ratio = superEngineForce / normalThrustForce;
        if (!double.IsFinite(ratio) || ratio <= 0.0)
        {
            return 1.0;
        }
        double factor = Math.Cbrt(1.0 + ratio);
        if (!double.IsFinite(factor) || factor < 1.0)
        {
            return 1.0;
        }
        return factor > MaxSuperEngineFactor ? MaxSuperEngineFactor : factor;
    }

    /// <summary>
    /// 8.6b: resolve the tunnel record by pair id when the state has a Tunnels list. A state without
    /// the list (legacy/unit fixtures) falls back to station ownership only.
    /// </summary>
    public static TunnelRecord? FindRecord(StrategyState? state, int tunnelId)
    {
        if (state?.Tunnels == null)
        {
            return null;
        }
        for (int i = 0; i < state.Tunnels.Count; i++)
        {
            TunnelRecord? r = state.Tunnels[i];
            if (r != null && r.Id == tunnelId)
            {
                return r;
            }
        }
        return null;
    }

    /// <summary>
    /// A tunnel is active only while both gate stations exist, are alive, and belong to the same
    /// non-neutral, non-pirate faction; when the state has a Tunnels list the pair record must also
    /// be Active. Missing state or data (fail-closed) => false.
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
        if (state.Tunnels != null)
        {
            TunnelRecord? record = FindRecord(state, tunnel.Id);
            if (record == null || !record.Active)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Single active tunnel route: ship -> Entry gate -> Exit gate -> target.</summary>
    public sealed class TunnelRoute
    {
        public int TunnelId { get; init; }
        public bool FromA { get; init; }
        public WorldVector2 Entry { get; init; }
        public WorldVector2 Exit { get; init; }
        public double DirectMeters { get; init; }
        public double EffectiveMeters { get; init; }
    }

    /// <summary>
    /// 8.6b routing: pick the active tunnel that minimizes travel time (corridor length divided by
    /// speedMultiplier) if it beats the direct path by at least minSavingMeters. Fail-closed: returns
    /// null without state/world/active tunnels or on non-finite coordinates.
    /// </summary>
    public static TunnelRoute? FindRoute(WorldModel? world, StrategyState? state, WorldVector2 from, WorldVector2 to, double speedMultiplier, float minSavingMeters = 1000f)
    {
        if (world?.TunnelCandidates == null || state == null)
        {
            return null;
        }
        if (!IsFinite(from) || !IsFinite(to) || !double.IsFinite(speedMultiplier) || speedMultiplier < 1.0)
        {
            return null;
        }
        double direct = Distance(from, to);
        if (!(direct > 1.0))
        {
            return null;
        }
        TunnelRoute? best = null;
        for (int i = 0; i < world.TunnelCandidates.Count; i++)
        {
            TunnelPair? t = world.TunnelCandidates[i];
            if (t == null || !IsTunnelActive(state, world, t))
            {
                continue;
            }
            double len = Length(t.A, t.B);
            if (!(len > 1.0) || !double.IsFinite(len))
            {
                continue;
            }
            double corridorTime = len / speedMultiplier;
            // Direction A->B.
            double costAB = Distance(from, t.A) + corridorTime + Distance(t.B, to);
            if (direct - costAB >= minSavingMeters && (best == null || costAB < best.EffectiveMeters))
            {
                best = new TunnelRoute { TunnelId = t.Id, FromA = true, Entry = t.A, Exit = t.B, DirectMeters = direct, EffectiveMeters = costAB };
            }
            // Direction B->A.
            double costBA = Distance(from, t.B) + corridorTime + Distance(t.A, to);
            if (direct - costBA >= minSavingMeters && (best == null || costBA < best.EffectiveMeters))
            {
                best = new TunnelRoute { TunnelId = t.Id, FromA = false, Entry = t.B, Exit = t.A, DirectMeters = direct, EffectiveMeters = costBA };
            }
        }
        return best;
    }

    /// <summary>
    /// 8.6b waypoint leg for a ship following a tunnel route: approach the entry mouth (inside the
    /// capsule) when outside, then aim far beyond the exit while inside the corridor. A ship that is
    /// outside the radius but already past the entry plane (knocked sideways out of the corridor)
    /// is aimed ahead on the axis instead of turning back to the entry gate. Returns false once the
    /// ship is past the exit (route finished; go to the final target).
    /// </summary>
    public static bool TryNextWaypoint(WorldModel? world, TunnelRoute route, WorldVector2 pos, float corridorRadius, bool insideCorridor,
        out WorldVector2 waypoint, float entryMouthMeters = 1500f, float exitLeadMeters = 30000f)
    {
        waypoint = default;
        if (route == null || !IsFinite(pos))
        {
            return false;
        }
        float len = Length(route.Entry, route.Exit);
        if (!(len > 1.0) || !float.IsFinite(len))
        {
            return false;
        }
        double dx = ((double)route.Exit.X - route.Entry.X) / len;
        double dy = ((double)route.Exit.Y - route.Entry.Y) / len;
        if (insideCorridor)
        {
            double wx = route.Exit.X + dx * exitLeadMeters;
            double wy = route.Exit.Y + dy * exitLeadMeters;
            float maxR = world != null && world.RadiusMeters > 0f ? world.RadiusMeters * 0.9f : float.MaxValue;
            waypoint = ClampDisk(wx, wy, maxR);
            return true;
        }
        // Past the exit plane (beyond the far gate): route is done.
        double beyondExit = ((double)pos.X - route.Exit.X) * dx + ((double)pos.Y - route.Exit.Y) * dy;
        if (beyondExit > 500.0)
        {
            return false;
        }
        float maxRadius = world != null && world.RadiusMeters > 0f ? world.RadiusMeters * 0.9f : float.MaxValue;
        double along = ((double)pos.X - route.Entry.X) * dx + ((double)pos.Y - route.Entry.Y) * dy;
        if (along > 0.0)
        {
            // Reviewer 8.6b: already past the entry mouth (e.g. knocked sideways out of the corridor) -
            // re-enter ahead on the axis, never turn tens of km back to the entry gate.
            double ahead = Math.Min(along + entryMouthMeters, (double)len);
            waypoint = ClampDisk(route.Entry.X + dx * ahead, route.Entry.Y + dy * ahead, maxRadius);
            return true;
        }
        waypoint = ClampDisk(route.Entry.X + dx * entryMouthMeters, route.Entry.Y + dy * entryMouthMeters, maxRadius);
        return true;
    }

    private static bool IsFinite(WorldVector2 v)
    {
        return float.IsFinite(v.X) && float.IsFinite(v.Y);
    }

    private static double Distance(WorldVector2 a, WorldVector2 b)
    {
        if (!IsFinite(a) || !IsFinite(b))
        {
            return double.PositiveInfinity;
        }
        double dx = (double)b.X - a.X;
        double dy = (double)b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static WorldVector2 ClampDisk(double x, double y, float maxRadius)
    {
        double dist = Math.Sqrt(x * x + y * y);
        if (dist > maxRadius && dist > 1e-6)
        {
            double k = maxRadius / dist;
            x *= k;
            y *= k;
        }
        return new WorldVector2((float)x, (float)y);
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
