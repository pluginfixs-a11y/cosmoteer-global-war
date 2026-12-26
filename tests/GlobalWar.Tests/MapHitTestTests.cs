using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class MapHitTestTests
{
    private const ulong Seed = 424242UL;

    private static MapCamera Camera(WorldModel world, float width = 1000f, float height = 800f)
    {
        return new MapCamera(world.RadiusMeters, width, height);
    }

    private static MapHit HitWorld(WorldModel world, MapCamera camera, WorldVector2 worldPos)
    {
        return MapHitTest.Hit(world, camera, camera.WorldToScreen(worldPos));
    }

    private static MapHit HitWorldOffset(WorldModel world, MapCamera camera, WorldVector2 worldPos, float dxPixels, float dyPixels)
    {
        WorldVector2 screen = camera.WorldToScreen(worldPos);
        return MapHitTest.Hit(world, camera, new WorldVector2(screen.X + dxPixels, screen.Y + dyPixels));
    }

    private static HexSectorState SectorAt(WorldModel world, WorldVector2 pos)
    {
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        HexSectorState? sector = HexSectors.FindSector(world, HexSectors.WorldToHex(pos, hexRadius), includeUnknown: true);
        Assert.NotNull(sector);
        return sector!;
    }

    private static WorldModel ManualWorld()
    {
        var world = new WorldModel
        {
            Seed = 1UL,
            RadiusMeters = 100_000f,
            SoftBorderRadiusMeters = 90_000f,
            PlayerFactionId = 0,
            HomeSpawn = new WorldVector2(0f, 0f),
            Radar = new RadarModel()
        };
        world.CelestialBodies.Add(new CelestialBody
        {
            Id = 1, Kind = CelestialKind.Star, RuleId = "cosmoteer.planet_sun",
            Position = new WorldVector2(0f, 0f), RadiusMeters = 1500f, ScaleFactor = 0.5f, IsKeyPoint = true
        });
        world.CelestialBodies.Add(new CelestialBody
        {
            Id = 2, Kind = CelestialKind.Planet, RuleId = "cosmoteer.planet_terra",
            Position = new WorldVector2(40_000f, 10_000f), RadiusMeters = 1500f, ScaleFactor = 1f
        });
        world.AsteroidFields.Add(new AsteroidFieldRecord
        {
            Id = 1000, Position = new WorldVector2(-40_000f, 10_000f), RadiusMeters = 1500f, FactionId = -1
        });
        world.StrategicPoints.Add(new StrategicPoint
        {
            Id = 2000, Kind = StrategicPointKind.Hub, Position = new WorldVector2(5_000f, -10_000f),
            RadiusMeters = 100f, FactionId = 0, IsKeyPoint = true
        });
        world.StrategicPoints.Add(new StrategicPoint
        {
            Id = 2001, Kind = StrategicPointKind.Station, Position = new WorldVector2(50_000f, 30_000f),
            RadiusMeters = 100f, FactionId = 1
        });
        world.TunnelCandidates.Add(new TunnelPair
        {
            Id = 7, AId = 2000, BId = 2001,
            A = new WorldVector2(5_000f, -10_000f), B = new WorldVector2(50_000f, 30_000f)
        });
        HexSectors.Populate(world);
        return world;
    }

    private static void SetVisibility(WorldModel world, WorldVector2 pos, SectorVisibility visibility)
    {
        AreaSector(world, pos).PlayerVisibility = visibility;
    }

    private static HexSectorState AreaSector(WorldModel world, WorldVector2 pos)
    {
        return SectorAt(world, pos);
    }

    [Fact]
    public void Point_PriorityAndTolerance()
    {
        WorldModel world = ManualWorld();
        StrategicPoint point = world.StrategicPoints.First(p => p.Id == 2001);
        SetVisibility(world, point.Position, SectorVisibility.Visible);
        MapCamera camera = Camera(world);

        MapHit center = HitWorld(world, camera, point.Position);
        Assert.Equal(MapHitKind.Point, center.Kind);
        Assert.Equal(2001, center.Id);
        Assert.True(center.IsVisible);
        Assert.Equal(SectorAt(world, point.Position).Q, center.Q);
        Assert.Equal(SectorAt(world, point.Position).R, center.R);

        MapHit inside = HitWorldOffset(world, camera, point.Position, 11.5f, 0f);
        Assert.Equal(MapHitKind.Point, inside.Kind);
        Assert.Equal(2001, inside.Id);

        MapHit outside = HitWorldOffset(world, camera, point.Position, 12.5f, 0f);
        Assert.NotEqual(MapHitKind.Point, outside.Kind);
    }

    [Theory]
    [InlineData(SectorVisibility.Explored)]
    [InlineData(SectorVisibility.Unknown)]
    public void Point_IsHiddenOutsideVisibleSectors(SectorVisibility visibility)
    {
        WorldModel world = ManualWorld();
        StrategicPoint point = world.StrategicPoints.First(p => p.Id == 2001);
        SetVisibility(world, point.Position, visibility);
        MapCamera camera = Camera(world);

        MapHit hit = HitWorld(world, camera, point.Position);
        Assert.NotEqual(MapHitKind.Point, hit.Kind);
        if (visibility == SectorVisibility.Unknown)
        {
            Assert.Equal(MapHitKind.None, hit.Kind);
        }
        else
        {
            Assert.Equal(MapHitKind.Sector, hit.Kind);
            Assert.False(hit.IsVisible);
        }
    }

    [Fact]
    public void Body_IsSelectableInUnknownSector_AndBeatsSector()
    {
        WorldModel world = ManualWorld();
        CelestialBody planet = world.CelestialBodies.First(b => b.Id == 2);
        SetVisibility(world, planet.Position, SectorVisibility.Unknown);
        MapCamera camera = Camera(world);

        MapHit hit = HitWorld(world, camera, planet.Position);
        Assert.Equal(MapHitKind.Body, hit.Kind);
        Assert.Equal(2, hit.Id);
        Assert.False(hit.IsVisible);

        // Rendered minimum diameter for a planet is 22 px -> radius 11 px + 10 px padding = 21 px hit radius.
        Assert.Equal(MapHitKind.Body, HitWorldOffset(world, camera, planet.Position, 20f, 0f).Kind);
        Assert.NotEqual(MapHitKind.Body, HitWorldOffset(world, camera, planet.Position, 23f, 0f).Kind);
    }

    [Fact]
    public void Field_IsSelectableInUnknownSector_WithMinimumRadius()
    {
        WorldModel world = ManualWorld();
        AsteroidFieldRecord field = world.AsteroidFields[0];
        SetVisibility(world, field.Position, SectorVisibility.Unknown);
        MapCamera camera = Camera(world);

        MapHit hit = HitWorld(world, camera, field.Position);
        Assert.Equal(MapHitKind.Field, hit.Kind);
        Assert.Equal(1000, hit.Id);
        Assert.False(hit.IsVisible);
        Assert.Equal(MapHitKind.Field, HitWorldOffset(world, camera, field.Position, 7f, 0f).Kind);
        Assert.NotEqual(MapHitKind.Field, HitWorldOffset(world, camera, field.Position, 9f, 0f).Kind);
    }

    [Fact]
    public void Field_IsVisibleFlagTracksSector()
    {
        WorldModel world = ManualWorld();
        AsteroidFieldRecord field = world.AsteroidFields[0];
        SetVisibility(world, field.Position, SectorVisibility.Visible);
        MapCamera camera = Camera(world);
        MapHit hit = HitWorld(world, camera, field.Position);
        Assert.Equal(MapHitKind.Field, hit.Kind);
        Assert.True(hit.IsVisible);
    }

    [Fact]
    public void Tunnel_RequiresBothEndpointsVisible()
    {
        WorldModel world = ManualWorld();
        TunnelPair tunnel = world.TunnelCandidates[0];
        SetVisibility(world, tunnel.A, SectorVisibility.Visible);
        SetVisibility(world, tunnel.B, SectorVisibility.Visible);
        MapCamera camera = Camera(world);
        var mid = new WorldVector2((tunnel.A.X + tunnel.B.X) * 0.5f, (tunnel.A.Y + tunnel.B.Y) * 0.5f);

        MapHit center = HitWorld(world, camera, mid);
        Assert.Equal(MapHitKind.Tunnel, center.Kind);
        Assert.Equal(7, center.Id);
        Assert.True(center.IsVisible);

        MapHit near = HitWorldOffset(world, camera, mid, 0f, 5f);
        Assert.Equal(MapHitKind.Tunnel, near.Kind);
        MapHit far = HitWorldOffset(world, camera, mid, 0f, 9f);
        Assert.NotEqual(MapHitKind.Tunnel, far.Kind);

        SetVisibility(world, tunnel.B, SectorVisibility.Explored);
        Assert.NotEqual(MapHitKind.Tunnel, HitWorld(world, camera, mid).Kind);

        SetVisibility(world, tunnel.B, SectorVisibility.Visible);
        SetVisibility(world, tunnel.A, SectorVisibility.Unknown);
        Assert.NotEqual(MapHitKind.Tunnel, HitWorld(world, camera, mid).Kind);
    }

    [Fact]
    public void Sector_VisibleAndExploredSelectable_UnknownIsNot()
    {
        WorldModel world = ManualWorld();
        MapCamera camera = Camera(world);
        HexSectorState sector = SectorAt(world, new WorldVector2(0f, 0f));
        var center = new WorldVector2(sector.CenterX, sector.CenterY);

        sector.PlayerVisibility = SectorVisibility.Visible;
        // Keep the star out of the way: click at the sector center may overlap the star, so check a
        // point inside the hex that is offset from the star and other objects.
        WorldVector2 probe = new WorldVector2(sector.CenterX + 8000f, sector.CenterY);
        MapHit visibleHit = HitWorld(world, camera, probe);
        Assert.Equal(MapHitKind.Sector, visibleHit.Kind);
        Assert.Equal(sector.Q, visibleHit.Q);
        Assert.Equal(sector.R, visibleHit.R);
        Assert.True(visibleHit.IsVisible);

        sector.PlayerVisibility = SectorVisibility.Explored;
        MapHit exploredHit = HitWorld(world, camera, probe);
        Assert.Equal(MapHitKind.Sector, exploredHit.Kind);
        Assert.False(exploredHit.IsVisible);

        sector.PlayerVisibility = SectorVisibility.Unknown;
        MapHit unknownHit = HitWorld(world, camera, probe);
        Assert.Equal(MapHitKind.None, unknownHit.Kind);
    }

    [Fact]
    public void SectorBeyondRadius_ButInsideHexGrid_IsHittable()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        MapCamera camera = Camera(world);
        HexSectorState? outer = world.Sectors.FirstOrDefault(s =>
            new WorldVector2(s.CenterX, s.CenterY).Length > world.RadiusMeters + 1000f);
        Assert.NotNull(outer);
        outer!.PlayerVisibility = SectorVisibility.Visible;
        var center = new WorldVector2(outer.CenterX, outer.CenterY);
        Assert.NotNull(HexSectors.FindSector(world, new HexCoord(outer.Q, outer.R)));

        MapHit hit = HitWorld(world, camera, center);
        Assert.Equal(MapHitKind.Sector, hit.Kind);
        Assert.Equal(outer.Q, hit.Q);
        Assert.Equal(outer.R, hit.R);
    }

    [Fact]
    public void ClickOutsideSectors_ReturnsNone()
    {
        WorldModel world = ManualWorld();
        MapCamera camera = Camera(world);
        WorldVector2 far = camera.WorldToScreen(new WorldVector2(world.RadiusMeters * 3f, world.RadiusMeters * 3f));
        MapHit hit = MapHitTest.Hit(world, camera, far);
        Assert.Equal(MapHitKind.None, hit.Kind);
        Assert.True(hit.IsNone);
    }

    [Fact]
    public void GeneratedWorld_VisiblePointAndBodyHits_MatchModel()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        MapCamera camera = Camera(world);
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        StrategicPoint? visiblePoint = world.StrategicPoints.FirstOrDefault(p =>
        {
            HexSectorState? s = HexSectors.FindSector(world, HexSectors.WorldToHex(p.Position, hexRadius), includeUnknown: true);
            return s != null && s.PlayerVisibility == SectorVisibility.Visible;
        });
        Assert.NotNull(visiblePoint);
        MapHit pointHit = HitWorld(world, camera, visiblePoint!.Position);
        Assert.Equal(MapHitKind.Point, pointHit.Kind);
        Assert.Equal(visiblePoint.Id, pointHit.Id);

        StrategicPoint unknownPoint = world.StrategicPoints.First(p =>
        {
            HexSectorState? s = HexSectors.FindSector(world, HexSectors.WorldToHex(p.Position, hexRadius), includeUnknown: true);
            return s != null && s.PlayerVisibility == SectorVisibility.Unknown;
        });
        MapHit unknownHit = HitWorld(world, camera, unknownPoint.Position);
        Assert.NotEqual(MapHitKind.Point, unknownHit.Kind);

        CelestialBody body = world.CelestialBodies[0];
        MapHit bodyHit = HitWorld(world, camera, body.Position);
        Assert.Equal(MapHitKind.Body, bodyHit.Kind);
        Assert.Equal(body.Id, bodyHit.Id);
    }

    [Fact]
    public void FindSector_HidesUnknownByDefault()
    {
        WorldModel world = ManualWorld();
        HexSectorState sector = SectorAt(world, new WorldVector2(0f, 0f));
        sector.PlayerVisibility = SectorVisibility.Unknown;
        var coord = new HexCoord(sector.Q, sector.R);
        Assert.Null(HexSectors.FindSector(world, coord));
        Assert.Same(sector, HexSectors.FindSector(world, coord, includeUnknown: true));
        sector.PlayerVisibility = SectorVisibility.Explored;
        Assert.Same(sector, HexSectors.FindSector(world, coord));
        Assert.Null(HexSectors.FindSector(world, new HexCoord(999, 999), includeUnknown: true));
        Assert.Throws<ArgumentNullException>(() => HexSectors.FindSector(null!, coord));
    }

    [Fact]
    public void Hit_RejectsNullAndNonFiniteArguments()
    {
        WorldModel world = ManualWorld();
        MapCamera camera = Camera(world);
        Assert.Throws<ArgumentNullException>(() => MapHitTest.Hit(null!, camera, new WorldVector2(0f, 0f)));
        Assert.Throws<ArgumentNullException>(() => MapHitTest.Hit(world, null!, new WorldVector2(0f, 0f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapHitTest.Hit(world, camera, new WorldVector2(float.NaN, 0f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapHitTest.Hit(world, camera, new WorldVector2(0f, float.PositiveInfinity)));
    }

    [Fact]
    public void VisualRules_MatchModelSizes()
    {
        var planet = new CelestialBody { Kind = CelestialKind.Planet, RadiusMeters = 1500f, ScaleFactor = 1f };
        var star = new CelestialBody { Kind = CelestialKind.Star, RadiusMeters = 1500f, ScaleFactor = 0.5f };
        var moon = new CelestialBody { Kind = CelestialKind.Moon, RadiusMeters = 500f, ScaleFactor = 0.5f };
        Assert.Equal(22f, MapVisualRules.BodyDiameterPixels(planet, 0.0001f));
        Assert.Equal(38f, MapVisualRules.BodyDiameterPixels(star, 0.0001f));
        Assert.Equal(13f, MapVisualRules.BodyDiameterPixels(moon, 0.0001f));
        Assert.Equal(3000f * 0.01f, MapVisualRules.BodyDiameterPixels(planet, 0.01f), 3);
        // RadiusMeters already includes ScaleFactor (generator: MaxVisualScale * ScaleFactor).
        Assert.Equal(1500f * 2f * 0.02f, MapVisualRules.BodyDiameterPixels(star, 0.02f), 3);
        Assert.Equal(500f * 2f * 0.05f, MapVisualRules.BodyDiameterPixels(moon, 0.05f), 3);
        var field = new AsteroidFieldRecord { RadiusMeters = 100f };
        Assert.Equal(8f, MapVisualRules.FieldRadiusPixels(field, 0.001f));
        Assert.Equal(50f, MapVisualRules.FieldRadiusPixels(new AsteroidFieldRecord { RadiusMeters = 5000f }, 0.01f));
    }

    [Fact]
    public void Priority_OverlappingCategories()
    {
        // Point beats body and field at the same position (point is in a Visible sector).
        WorldModel world = ManualWorld();
        foreach (HexSectorState sector in world.Sectors)
        {
            sector.PlayerVisibility = SectorVisibility.Visible;
        }
        MapCamera camera = Camera(world);
        StrategicPoint point = world.StrategicPoints.First(p => p.Id == 2000);
        CelestialBody planet = world.CelestialBodies.First(b => b.Id == 2);
        AsteroidFieldRecord field = world.AsteroidFields[0];
        planet.Position = point.Position;
        field.Position = point.Position;
        MapHit atPoint = HitWorld(world, camera, point.Position);
        Assert.Equal(MapHitKind.Point, atPoint.Kind);
        Assert.Equal(2000, atPoint.Id);

        // Body beats field at the same position.
        WorldModel bodyWorld = ManualWorld();
        foreach (HexSectorState sector in bodyWorld.Sectors)
        {
            sector.PlayerVisibility = SectorVisibility.Visible;
        }
        CelestialBody body2 = bodyWorld.CelestialBodies.First(b => b.Id == 2);
        bodyWorld.AsteroidFields[0].Position = body2.Position;
        MapHit atBody = HitWorld(bodyWorld, Camera(bodyWorld), body2.Position);
        Assert.Equal(MapHitKind.Body, atBody.Kind);
        Assert.Equal(2, atBody.Id);

        // Field and body beat a tunnel passing through their position.
        WorldModel tunnelWorld = ManualWorld();
        foreach (HexSectorState sector in tunnelWorld.Sectors)
        {
            sector.PlayerVisibility = SectorVisibility.Visible;
        }
        TunnelPair tunnel = tunnelWorld.TunnelCandidates[0];
        var mid = new WorldVector2((tunnel.A.X + tunnel.B.X) * 0.5f, (tunnel.A.Y + tunnel.B.Y) * 0.5f);
        MapCamera tunnelCamera = Camera(tunnelWorld);
        Assert.Equal(MapHitKind.Tunnel, HitWorld(tunnelWorld, tunnelCamera, mid).Kind);
        tunnelWorld.AsteroidFields[0].Position = mid;
        Assert.Equal(MapHitKind.Field, HitWorld(tunnelWorld, tunnelCamera, mid).Kind);
        tunnelWorld.CelestialBodies.First(b => b.Id == 2).Position = mid;
        Assert.Equal(MapHitKind.Body, HitWorld(tunnelWorld, tunnelCamera, mid).Kind);
    }
}
