using System;
using System.Collections.Generic;

namespace GlobalWar.Core.World;

/// <summary>
/// Pure helpers for right-click move orders on the war map: resolving the world-space target of a
/// hit and simplifying the autopilot route polyline. No game types are referenced.
/// </summary>
public static class MapOrder
{
    /// <summary>
    /// Resolves the world-space destination for a map hit: Point/Body/Field use the object position,
    /// Tunnel uses the far gate (direction from the player HomeSpawn towards the opposite end) so a
    /// map order flies through the corridor, None/Sector use the free world point under the cursor.
    /// Returns false when the object is missing, coordinates are non-finite, or the target lies
    /// outside the world radius.
    /// </summary>
    public static bool TryResolveTarget(WorldModel world, MapHit hit, WorldVector2 freePoint, out WorldVector2 target)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        target = default;
        switch (hit.Kind)
        {
            case MapHitKind.Point:
            {
                StrategicPoint? point = MapSelectionInfo.FindPoint(world, hit.Id);
                if (point == null) return false;
                target = point.Position;
                break;
            }
            case MapHitKind.Body:
            {
                CelestialBody? body = FindBody(world, hit.Id);
                if (body == null) return false;
                target = body.Position;
                break;
            }
            case MapHitKind.Field:
            {
                AsteroidFieldRecord? field = FindField(world, hit.Id);
                if (field == null) return false;
                target = field.Position;
                break;
            }
            case MapHitKind.Tunnel:
            {
                TunnelPair? tunnel = FindTunnel(world, hit.Id);
                if (tunnel == null) return false;
                // 8.6b: directed tunnel target - the far gate from the player home side.
                WorldVector2 home = world.HomeSpawn;
                float dHomeA = home.DistanceTo(tunnel.A);
                float dHomeB = home.DistanceTo(tunnel.B);
                target = dHomeA <= dHomeB ? tunnel.B : tunnel.A;
                break;
            }
            default:
                target = freePoint;
                break;
        }
        if (float.IsNaN(target.X) || float.IsNaN(target.Y) || float.IsInfinity(target.X) || float.IsInfinity(target.Y))
        {
            target = default;
            return false;
        }
        float radius = world.RadiusMeters;
        if (!(radius > 0f) || float.IsNaN(radius) || float.IsInfinity(radius))
        {
            target = default;
            return false;
        }
        double lengthSquared = (double)target.X * target.X + (double)target.Y * target.Y;
        if (lengthSquared > (double)radius * radius)
        {
            target = default;
            return false;
        }
        return true;
    }

    /// <summary>
    /// Simplifies a route polyline: removes consecutive duplicate points and interior points whose
    /// distance to the segment between its kept neighbours is below collinearToleranceMeters.
    /// The first and last points are always kept (when present).
    /// </summary>
    public static List<WorldVector2> SimplifyPath(IReadOnlyList<WorldVector2> points, float collinearToleranceMeters = 1f)
    {
        if (points == null) throw new ArgumentNullException(nameof(points));
        if (float.IsNaN(collinearToleranceMeters) || float.IsInfinity(collinearToleranceMeters) || collinearToleranceMeters < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(collinearToleranceMeters), "Tolerance must be finite and non-negative.");
        }
        var result = new List<WorldVector2>();
        for (int i = 0; i < points.Count; i++)
        {
            WorldVector2 p = points[i];
            if (float.IsNaN(p.X) || float.IsNaN(p.Y) || float.IsInfinity(p.X) || float.IsInfinity(p.Y))
            {
                continue;
            }
            if (result.Count > 0 && SamePoint(result[result.Count - 1], p))
            {
                continue;
            }
            result.Add(p);
        }
        if (result.Count <= 2)
        {
            return result;
        }
        var simplified = new List<WorldVector2> { result[0] };
        for (int i = 1; i < result.Count - 1; i++)
        {
            WorldVector2 prev = simplified[simplified.Count - 1];
            WorldVector2 current = result[i];
            WorldVector2 next = result[i + 1];
            if (DistanceToSegment(current, prev, next) > collinearToleranceMeters)
            {
                simplified.Add(current);
            }
        }
        simplified.Add(result[result.Count - 1]);
        return simplified;
    }

    private static bool SamePoint(WorldVector2 a, WorldVector2 b)
    {
        return a.X == b.X && a.Y == b.Y;
    }

    private static double DistanceToSegment(WorldVector2 p, WorldVector2 a, WorldVector2 b)
    {
        double abx = b.X - a.X;
        double aby = b.Y - a.Y;
        double lengthSquared = abx * abx + aby * aby;
        if (lengthSquared <= 1e-9)
        {
            double dx0 = p.X - a.X;
            double dy0 = p.Y - a.Y;
            return Math.Sqrt(dx0 * dx0 + dy0 * dy0);
        }
        double t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / lengthSquared;
        if (t < 0.0) t = 0.0;
        else if (t > 1.0) t = 1.0;
        double px = a.X + abx * t;
        double py = a.Y + aby * t;
        double dx = p.X - px;
        double dy = p.Y - py;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static CelestialBody? FindBody(WorldModel world, int id)
    {
        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            if (world.CelestialBodies[i].Id == id)
            {
                return world.CelestialBodies[i];
            }
        }
        return null;
    }

    private static AsteroidFieldRecord? FindField(WorldModel world, int id)
    {
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            if (world.AsteroidFields[i].Id == id)
            {
                return world.AsteroidFields[i];
            }
        }
        return null;
    }

    private static TunnelPair? FindTunnel(WorldModel world, int id)
    {
        for (int i = 0; i < world.TunnelCandidates.Count; i++)
        {
            if (world.TunnelCandidates[i].Id == id)
            {
                return world.TunnelCandidates[i];
            }
        }
        return null;
    }
}
