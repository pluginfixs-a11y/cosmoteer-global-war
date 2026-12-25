using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class RadarModelTests
{
    private static WorldModel TinyWorld()
    {
        return new WorldModel
        {
            RadiusMeters = 425_000f,
            SoftBorderRadiusMeters = 0.9f * 425_000f,
            HomeSpawn = new WorldVector2(85_000f, 0f),
            PlayerFactionId = 0,
            Radar = new RadarModel()
        };
    }

    [Fact]
    public void Coverage_RespectsRangeAndEnemyAntiRadar()
    {
        WorldModel world = TinyWorld();
        world.Radar.AddSource(new RadarSource
        {
            Id = 1,
            FactionId = 0,
            Position = new WorldVector2(0f, 0f),
            RangeMeters = 10_000f,
            Kind = RadarSourceKind.Tower
        });
        world.Radar.AddSource(new RadarSource
        {
            Id = 2,
            FactionId = 1,
            Position = new WorldVector2(5_000f, 0f),
            RangeMeters = 10_000f,
            AntiRadarRangeMeters = 3_000f,
            Kind = RadarSourceKind.Tower
        });
        Assert.False(world.Radar.CoverageAt(world, new WorldVector2(6_000f, 0f), 0)); // inside enemy anti-radar
        Assert.True(world.Radar.CoverageAt(world, new WorldVector2(9_000f, 0f), 0)); // own range, outside anti-radar
        Assert.False(world.Radar.CoverageAt(world, new WorldVector2(20_000f, 0f), 0)); // outside own range
        Assert.True(world.Radar.GetContactVisible(world, new WorldVector2(9_000f, 0f), 0));
        Assert.True(world.Radar.CoverageAt(world, new WorldVector2(2_000f, 0f), 1)); // enemy sees at own position
    }

    [Fact]
    public void OwnAntiRadar_DoesNotSuppressOwnCoverage()
    {
        WorldModel world = TinyWorld();
        world.Radar.AddSource(new RadarSource
        {
            Id = 1,
            FactionId = 0,
            Position = new WorldVector2(0f, 0f),
            RangeMeters = 10_000f,
            AntiRadarRangeMeters = 5_000f,
            Kind = RadarSourceKind.Tower
        });
        Assert.True(world.Radar.CoverageAt(world, new WorldVector2(4_000f, 0f), 0));
    }

    [Fact]
    public void RemoveAndDeactivate_StopCoverage()
    {
        WorldModel world = TinyWorld();
        world.Radar.AddSource(new RadarSource
        {
            Id = 1,
            FactionId = 0,
            Position = new WorldVector2(0f, 0f),
            RangeMeters = 10_000f,
            Kind = RadarSourceKind.Tower
        });
        Assert.True(world.Radar.CoverageAt(world, new WorldVector2(3_000f, 0f), 0));
        Assert.True(world.Radar.SetActive(1, false));
        Assert.False(world.Radar.CoverageAt(world, new WorldVector2(3_000f, 0f), 0));
        Assert.True(world.Radar.SetActive(1, true));
        Assert.True(world.Radar.RemoveSource(1));
        Assert.False(world.Radar.CoverageAt(world, new WorldVector2(3_000f, 0f), 0));
        Assert.Throws<InvalidOperationException>(() =>
        {
            world.Radar.AddSource(new RadarSource { Id = 3 });
            world.Radar.AddSource(new RadarSource { Id = 3 });
        });
    }

    [Fact]
    public void GetCoveredSectors_MatchesCoverageAt()
    {
        WorldModel world = WorldGenerator.Generate(12345UL, 425_000f);
        List<HexSectorState> covered = world.Radar.GetCoveredSectors(world, world.PlayerFactionId);
        var coveredKeys = covered.Select(s => (s.Q, s.R)).ToHashSet();
        foreach (HexSectorState sector in world.Sectors)
        {
            bool expected = world.Radar.CoverageAt(world, new WorldVector2(sector.CenterX, sector.CenterY), world.PlayerFactionId);
            Assert.Equal(expected, coveredKeys.Contains((sector.Q, sector.R)));
        }
        Assert.NotEmpty(world.Radar.Sources);
        Assert.Contains(world.Radar.Sources, s => s.Kind == RadarSourceKind.Tower);
        Assert.Contains(world.Radar.Sources, s => s.Kind == RadarSourceKind.Station);
        int antiRadar = world.Radar.Sources.Count(s => s.AntiRadarRangeMeters > 0f);
        Assert.InRange(antiRadar, RadarRules.MinAntiRadarTowers, RadarRules.MaxAntiRadarTowers);
        StrategicPoint homeHub = world.StrategicPoints.Single(p => p.IsKeyPoint && p.Kind == StrategicPointKind.Hub && p.FactionId == world.PlayerFactionId);
        Assert.InRange(homeHub.Position.DistanceTo(world.HomeSpawn), 0.005f * world.RadiusMeters, 0.03f * world.RadiusMeters);
    }

    [Fact]
    public void Radar_JsonRoundtrip_AndValidation()
    {
        WorldModel world = WorldGenerator.Generate(444UL, 425_000f);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        string json = JsonSerializer.Serialize(world.Radar, options);
        RadarModel copy = JsonSerializer.Deserialize<RadarModel>(json, options)!;
        Assert.Equal(world.Radar.Sources.Count, copy.Sources.Count);
        Assert.Equal(world.Radar.ShipRadarRangeMeters, copy.ShipRadarRangeMeters);
        Assert.Equal(world.Radar.Sources[0].Position.X, copy.Sources[0].Position.X);
        Assert.Empty(WorldGenerator.Validate(world, requireSectors: true, requireRadar: true));

        foreach (float radius in new[] { 100_000f, 600_000f })
        {
            WorldModel m = WorldGenerator.Generate(445UL, radius);
            Assert.Empty(WorldGenerator.Validate(m, requireSectors: true, requireRadar: true));
            Assert.True(m.Radar.Sources.Count > 0);
        }
    }
}
