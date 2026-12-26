using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class MapOrderTests
{
    private const ulong Seed = 424242UL;

    [Fact]
    public void TryResolveTarget_UsesObjectPositions_MidpointForTunnel_AndFreePointOtherwise()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        StrategicPoint point = world.StrategicPoints[0];
        Assert.True(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.Point, point.Id, 0, 0, true), new WorldVector2(1f, 2f), out WorldVector2 pointTarget));
        Assert.Equal(point.Position.X, pointTarget.X);
        Assert.Equal(point.Position.Y, pointTarget.Y);

        CelestialBody body = world.CelestialBodies[0];
        Assert.True(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.Body, body.Id, 0, 0, false), new WorldVector2(1f, 2f), out WorldVector2 bodyTarget));
        Assert.Equal(body.Position.X, bodyTarget.X);
        Assert.Equal(body.Position.Y, bodyTarget.Y);

        AsteroidFieldRecord field = world.AsteroidFields[0];
        Assert.True(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.Field, field.Id, 0, 0, false), new WorldVector2(1f, 2f), out WorldVector2 fieldTarget));
        Assert.Equal(field.Position.X, fieldTarget.X);
        Assert.Equal(field.Position.Y, fieldTarget.Y);

        TunnelPair tunnel = world.TunnelCandidates[0];
        Assert.True(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.Tunnel, tunnel.Id, 0, 0, true), new WorldVector2(1f, 2f), out WorldVector2 tunnelTarget));
        Assert.Equal((tunnel.A.X + tunnel.B.X) * 0.5f, tunnelTarget.X);
        Assert.Equal((tunnel.A.Y + tunnel.B.Y) * 0.5f, tunnelTarget.Y);

        var free = new WorldVector2(12_345f, -6_789f);
        Assert.True(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.None, 0, 0, 0, false), free, out WorldVector2 freeTarget));
        Assert.Equal(free.X, freeTarget.X);
        Assert.Equal(free.Y, freeTarget.Y);
        Assert.True(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.Sector, 0, 1, 1, true), free, out WorldVector2 sectorTarget));
        Assert.Equal(free.X, sectorTarget.X);
        Assert.Equal(free.Y, sectorTarget.Y);
    }

    [Fact]
    public void TryResolveTarget_RejectsMissingObjectsOutsideRadiusAndNonFinitePoints()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        Assert.False(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.Point, 999_999, 0, 0, true), new WorldVector2(0f, 0f), out _));
        Assert.False(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.Body, 999_999, 0, 0, false), new WorldVector2(0f, 0f), out _));
        Assert.False(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.Field, 999_999, 0, 0, false), new WorldVector2(0f, 0f), out _));
        Assert.False(MapOrder.TryResolveTarget(world, new MapHit(MapHitKind.Tunnel, 999_999, 0, 0, true), new WorldVector2(0f, 0f), out _));

        float outside = world.RadiusMeters + 1000f;
        Assert.False(MapOrder.TryResolveTarget(world, MapHit.None, new WorldVector2(outside, 0f), out _));
        Assert.False(MapOrder.TryResolveTarget(world, MapHit.None, new WorldVector2(0f, -outside), out _));
        Assert.False(MapOrder.TryResolveTarget(world, MapHit.None, new WorldVector2(float.NaN, 0f), out _));
        Assert.False(MapOrder.TryResolveTarget(world, MapHit.None, new WorldVector2(0f, float.PositiveInfinity), out _));
        Assert.Throws<ArgumentNullException>(() => MapOrder.TryResolveTarget(null!, MapHit.None, new WorldVector2(0f, 0f), out _));
    }

    [Fact]
    public void SimplifyPath_DropsDuplicatesAndCollinearInteriorPoints()
    {
        var points = new List<WorldVector2>
        {
            new WorldVector2(0f, 0f),
            new WorldVector2(0f, 0f),
            new WorldVector2(1000f, 0f),
            new WorldVector2(2000f, 0f),
            new WorldVector2(2000f, 1000f),
            new WorldVector2(2000f, 2000f),
            new WorldVector2(2000f, 2000f)
        };
        List<WorldVector2> simplified = MapOrder.SimplifyPath(points, 1f);
        Assert.Equal(3, simplified.Count);
        Assert.Equal(new WorldVector2(0f, 0f), simplified[0]);
        Assert.Equal(new WorldVector2(2000f, 0f), simplified[1]);
        Assert.Equal(new WorldVector2(2000f, 2000f), simplified[2]);

        Assert.Empty(MapOrder.SimplifyPath(new List<WorldVector2>(), 1f));
        List<WorldVector2> single = MapOrder.SimplifyPath(new List<WorldVector2> { new WorldVector2(5f, 5f) }, 1f);
        Assert.Single(single);
        Assert.Equal(new WorldVector2(5f, 5f), single[0]);

        // A point clearly off the line is kept; NaN points are skipped.
        var bent = new List<WorldVector2>
        {
            new WorldVector2(0f, 0f),
            new WorldVector2(1000f, 500f),
            new WorldVector2(2000f, 0f),
            new WorldVector2(float.NaN, 10f),
            new WorldVector2(3000f, 0f)
        };
        List<WorldVector2> bentResult = MapOrder.SimplifyPath(bent, 1f);
        Assert.Equal(4, bentResult.Count);
        Assert.Contains(bentResult, p => p.X == 1000f && p.Y == 500f);
        Assert.Throws<ArgumentNullException>(() => MapOrder.SimplifyPath(null!, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapOrder.SimplifyPath(points, -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapOrder.SimplifyPath(points, float.NaN));
    }
}
