using System;

namespace GlobalWar.Core.World;

public enum MapHitKind
{
    None = 0,
    Sector = 1,
    Point = 2,
    Body = 3,
    Field = 4,
    Tunnel = 5
}

/// <summary>
/// Render toggles for the war map. These flags only affect drawing; hit-testing always uses the full
/// world model and sector visibility regardless of the current toggle state.
/// </summary>
[Flags]
public enum MapLayerFlags
{
    None = 0,
    Sectors = 1,
    Tunnels = 2,
    Radar = 4,
    Labels = 8
}

public readonly struct MapHit : IEquatable<MapHit>
{
    public MapHitKind Kind { get; }
    public int Id { get; }
    public int Q { get; }
    public int R { get; }
    public bool IsVisible { get; }

    public MapHit(MapHitKind kind, int id, int q, int r, bool isVisible)
    {
        Kind = kind;
        Id = id;
        Q = q;
        R = r;
        IsVisible = isVisible;
    }

    public static MapHit None => new MapHit(MapHitKind.None, 0, 0, 0, false);

    public bool IsNone => Kind == MapHitKind.None;

    public bool Equals(MapHit other)
    {
        return Kind == other.Kind && Id == other.Id && Q == other.Q && R == other.R && IsVisible == other.IsVisible;
    }

    public override bool Equals(object? obj) => obj is MapHit other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Kind, Id, Q, R, IsVisible);

    public override string ToString()
    {
        return Kind + "(id=" + Id + ",q=" + Q + ",r=" + R + ",visible=" + (IsVisible ? "true" : "false") + ")";
    }
}

/// <summary>
/// Screen-space sizing rules shared by the map renderer and hit-testing so that what is drawn is
/// exactly what can be clicked.
/// </summary>
public static class MapVisualRules
{
    public const float PointHitRadiusPixels = 12f;
    public const float BodyHitPaddingPixels = 10f;
    public const float FieldMinRadiusPixels = 8f;
    public const float TunnelHitDistancePixels = 6f;
    public const float StarMinDiameterPixels = 38f;
    public const float PlanetMinDiameterPixels = 22f;
    public const float MoonMinDiameterPixels = 13f;

    /// <summary>
    /// On-screen sprite diameter of a celestial body in UI pixels.
    /// Physical size is RadiusMeters * 2 * pixelsPerMeter (the generator already stores
    /// MaxVisualScale * ScaleFactor in RadiusMeters), clamped to a readable minimum per kind
    /// (vanilla galaxy map also draws map nodes at a fixed minimum screen size).
    /// </summary>
    public static float BodyDiameterPixels(CelestialBody body, float pixelsPerMeter)
    {
        if (body == null) throw new ArgumentNullException(nameof(body));
        MapCamera.RequireFinite(pixelsPerMeter, nameof(pixelsPerMeter));
        float diameter = body.RadiusMeters * 2f * pixelsPerMeter;
        float min = body.Kind == CelestialKind.Star
            ? StarMinDiameterPixels
            : body.Kind == CelestialKind.Moon ? MoonMinDiameterPixels : PlanetMinDiameterPixels;
        return MathF.Max(diameter, min);
    }

    public static float FieldRadiusPixels(AsteroidFieldRecord field, float pixelsPerMeter)
    {
        if (field == null) throw new ArgumentNullException(nameof(field));
        MapCamera.RequireFinite(pixelsPerMeter, nameof(pixelsPerMeter));
        return MathF.Max(field.RadiusMeters * pixelsPerMeter, FieldMinRadiusPixels);
    }
}

/// <summary>
/// Pure 2D hit-testing for the war map. Priority: strategic point -> body -> field -> tunnel -> sector.
/// Intelligence data (strategic points, tunnels) is only hittable in Visible sectors; celestial bodies
/// and asteroid fields are astronomical data and are selectable in any visibility state.
/// </summary>
public static class MapHitTest
{
    public static MapHit Hit(WorldModel world, MapCamera camera, WorldVector2 uiPoint)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (camera == null) throw new ArgumentNullException(nameof(camera));
        MapCamera.RequireFinite(uiPoint.X, nameof(uiPoint));
        MapCamera.RequireFinite(uiPoint.Y, nameof(uiPoint));

        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        float scale = camera.ScalePixelsPerMeter;

        // 1. Strategic points in Visible sectors (nearest within PointHitRadiusPixels).
        StrategicPoint? bestPoint = null;
        float bestPointDist = float.MaxValue;
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint point = world.StrategicPoints[i];
            HexSectorState? sector = FindSectorAt(world, point.Position, hexRadius, out _);
            if (sector == null || sector.PlayerVisibility != SectorVisibility.Visible)
            {
                continue;
            }
            WorldVector2 screen = camera.WorldToScreen(point.Position);
            float dist = Distance(uiPoint, screen);
            if (dist <= MapVisualRules.PointHitRadiusPixels &&
                (bestPoint == null || dist < bestPointDist || (dist == bestPointDist && point.Id < bestPoint.Id)))
            {
                bestPoint = point;
                bestPointDist = dist;
            }
        }
        if (bestPoint != null)
        {
            HexSectorState? sector = FindSectorAt(world, bestPoint.Position, hexRadius, out _);
            return new MapHit(MapHitKind.Point, bestPoint.Id, sector?.Q ?? 0, sector?.R ?? 0, true);
        }

        // 2. Celestial bodies (selectable in any visibility state).
        CelestialBody? bestBody = null;
        float bestBodyDist = float.MaxValue;
        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            CelestialBody body = world.CelestialBodies[i];
            WorldVector2 screen = camera.WorldToScreen(body.Position);
            float hitRadius = MapVisualRules.BodyDiameterPixels(body, scale) * 0.5f + MapVisualRules.BodyHitPaddingPixels;
            float dist = Distance(uiPoint, screen);
            if (dist <= hitRadius &&
                (bestBody == null || dist < bestBodyDist || (dist == bestBodyDist && body.Id < bestBody.Id)))
            {
                bestBody = body;
                bestBodyDist = dist;
            }
        }
        if (bestBody != null)
        {
            HexSectorState? sector = FindSectorAt(world, bestBody.Position, hexRadius, out SectorVisibility visibility);
            return new MapHit(
                MapHitKind.Body,
                bestBody.Id,
                sector?.Q ?? 0,
                sector?.R ?? 0,
                sector != null && visibility == SectorVisibility.Visible);
        }

        // 3. Asteroid fields (selectable in any visibility state).
        AsteroidFieldRecord? bestField = null;
        float bestFieldDist = float.MaxValue;
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[i];
            WorldVector2 screen = camera.WorldToScreen(field.Position);
            float hitRadius = MapVisualRules.FieldRadiusPixels(field, scale);
            float dist = Distance(uiPoint, screen);
            if (dist <= hitRadius &&
                (bestField == null || dist < bestFieldDist || (dist == bestFieldDist && field.Id < bestField.Id)))
            {
                bestField = field;
                bestFieldDist = dist;
            }
        }
        if (bestField != null)
        {
            HexSectorState? sector = FindSectorAt(world, bestField.Position, hexRadius, out SectorVisibility visibility);
            return new MapHit(
                MapHitKind.Field,
                bestField.Id,
                sector?.Q ?? 0,
                sector?.R ?? 0,
                sector != null && visibility == SectorVisibility.Visible);
        }

        // 4. Tunnels: both endpoints must be in Visible sectors.
        TunnelPair? bestTunnel = null;
        float bestTunnelDist = float.MaxValue;
        for (int i = 0; i < world.TunnelCandidates.Count; i++)
        {
            TunnelPair tunnel = world.TunnelCandidates[i];
            HexSectorState? sectorA = FindSectorAt(world, tunnel.A, hexRadius, out SectorVisibility visA);
            HexSectorState? sectorB = FindSectorAt(world, tunnel.B, hexRadius, out SectorVisibility visB);
            if (sectorA == null || sectorB == null ||
                visA != SectorVisibility.Visible || visB != SectorVisibility.Visible)
            {
                continue;
            }
            WorldVector2 a = camera.WorldToScreen(tunnel.A);
            WorldVector2 b = camera.WorldToScreen(tunnel.B);
            float dist = DistanceToSegment(uiPoint, a, b);
            if (dist <= MapVisualRules.TunnelHitDistancePixels &&
                (bestTunnel == null || dist < bestTunnelDist || (dist == bestTunnelDist && tunnel.Id < bestTunnel.Id)))
            {
                bestTunnel = tunnel;
                bestTunnelDist = dist;
            }
        }
        if (bestTunnel != null)
        {
            HexSectorState? sector = FindSectorAt(world, bestTunnel.A, hexRadius, out _);
            return new MapHit(MapHitKind.Tunnel, bestTunnel.Id, sector?.Q ?? 0, sector?.R ?? 0, true);
        }

        // 5. Sector under the cursor: Explored and Visible are selectable, Unknown is not.
        WorldVector2 worldPoint = camera.ScreenToWorld(uiPoint);
        HexCoord coord = HexSectors.WorldToHex(worldPoint, hexRadius);
        HexSectorState? cursorSector = HexSectors.FindSector(world, coord, includeUnknown: true);
        if (cursorSector != null && cursorSector.PlayerVisibility != SectorVisibility.Unknown)
        {
            return new MapHit(
                MapHitKind.Sector,
                0,
                cursorSector.Q,
                cursorSector.R,
                cursorSector.PlayerVisibility == SectorVisibility.Visible);
        }

        return MapHit.None;
    }

    private static HexSectorState? FindSectorAt(WorldModel world, WorldVector2 position, float hexRadius, out SectorVisibility visibility)
    {
        HexCoord coord = HexSectors.WorldToHex(position, hexRadius);
        HexSectorState? sector = HexSectors.FindSector(world, coord, includeUnknown: true);
        visibility = sector?.PlayerVisibility ?? SectorVisibility.Unknown;
        return sector;
    }

    private static float Distance(WorldVector2 a, WorldVector2 b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static float DistanceToSegment(WorldVector2 p, WorldVector2 a, WorldVector2 b)
    {
        float abx = b.X - a.X;
        float aby = b.Y - a.Y;
        float lengthSq = abx * abx + aby * aby;
        if (lengthSq <= 1e-6f)
        {
            return Distance(p, a);
        }
        float t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / lengthSq;
        t = Math.Clamp(t, 0f, 1f);
        return Distance(p, new WorldVector2(a.X + abx * t, a.Y + aby * t));
    }
}
