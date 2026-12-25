using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GlobalWar;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class WorldGeneratorTests
{
    private static readonly JsonSerializerOptions ModelJson = CreateModelJson();

    private static JsonSerializerOptions CreateModelJson()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }

    private static WorldModel Clone(WorldModel model)
    {
        string json = JsonSerializer.Serialize(model, ModelJson);
        return JsonSerializer.Deserialize<WorldModel>(json, ModelJson)!;
    }

    [Fact]
    public void Generate_SameSeedAndRadius_IsDeterministic()
    {
        WorldModel a = WorldGenerator.Generate(123456789UL, 425_000f);
        WorldModel b = WorldGenerator.Generate(123456789UL, 425_000f);
        Assert.Equal(WorldGenerator.CanonicalJson(a), WorldGenerator.CanonicalJson(b));
        Assert.Equal(WorldGenerator.StaticHash(a), WorldGenerator.StaticHash(b));
    }

    [Fact]
    public void Generate_DifferentSeeds_Differ()
    {
        WorldModel a = WorldGenerator.Generate(123456789UL, 425_000f);
        WorldModel b = WorldGenerator.Generate(987654321UL, 425_000f);
        Assert.NotEqual(WorldGenerator.CanonicalJson(a), WorldGenerator.CanonicalJson(b));
        Assert.NotEqual(WorldGenerator.StaticHash(a), WorldGenerator.StaticHash(b));
    }

    [Theory]
    [InlineData(100_000f)]
    [InlineData(300_000f)]
    [InlineData(425_000f)]
    [InlineData(600_000f)]
    [InlineData(2_000_000f)]
    [InlineData(4_000_000f)]
    public void Generate_AllRadii_ValidAndMeetMinimums(float radius)
    {
        ulong seed = 424242UL + (ulong)radius;
        WorldModel model = WorldGenerator.Generate(seed, radius);
        Assert.Empty(WorldGenerator.Validate(model, requireSectors: true, requireRadar: true));
        Assert.Equal(radius, model.RadiusMeters, 3);
        Assert.Equal(0.9f * radius, model.SoftBorderRadiusMeters, 3);
        Assert.Equal(0, model.PlayerFactionId);
        int nonStarBodies = model.CelestialBodies.Count(b => b.Kind != CelestialKind.Star);
        Assert.True(nonStarBodies >= 30, "bodies=" + nonStarBodies + " radius=" + radius);
        Assert.True(model.AsteroidFields.Count >= 30);
        Assert.True(model.StrategicPoints.Count >= 100);
        Assert.Equal(10, model.StrategicPoints.Count(p => p.Kind == StrategicPointKind.RadarTower));
        foreach (StrategicPointKind kind in new[]
                 {
                     StrategicPointKind.Station, StrategicPointKind.Base, StrategicPointKind.Shipyard,
                     StrategicPointKind.Hub, StrategicPointKind.Deposit, StrategicPointKind.RadarTower
                 })
        {
            Assert.Contains(model.StrategicPoints, p => p.Kind == kind);
        }
        Assert.InRange(model.TunnelCandidates.Count, 2, 4);
        Assert.Equal(1, model.CelestialBodies.Count(b => b.Kind == CelestialKind.Star));
        foreach (CelestialBody body in model.CelestialBodies)
        {
            Assert.True(body.RadiusMeters > 0f);
            Assert.False(float.IsNaN(body.RadiusMeters));
            Assert.False(float.IsInfinity(body.RadiusMeters));
            Assert.True(body.Position.Length <= 0.84f * radius + 1f);
            Assert.True(body.Position.Length + body.RadiusMeters <= 0.89f * radius + 1f);
        }
        foreach (AsteroidFieldRecord field in model.AsteroidFields)
        {
            Assert.True(field.RadiusMeters > 0f);
            Assert.True(field.Position.Length <= 0.84f * radius + 1f);
            Assert.True(field.Position.Length + field.RadiusMeters <= 0.89f * radius + 1f);
        }
        foreach (TunnelPair pair in model.TunnelCandidates)
        {
            Assert.Contains(model.StrategicPoints, p => p.Id == pair.AId);
            Assert.Contains(model.StrategicPoints, p => p.Id == pair.BId);
        }
        StrategicPoint homeHub = model.StrategicPoints.Single(p => p.IsKeyPoint && p.Kind == StrategicPointKind.Hub && p.FactionId == 0);
        float gap = homeHub.Position.DistanceTo(model.HomeSpawn);
        Assert.True(gap >= 0.005f * radius + homeHub.RadiusMeters);
        Assert.True(model.HomeSpawn.Length > 0.08f * radius);
        Assert.Contains(model.StrategicPoints, p => p.IsKeyPoint && p.FactionId == 0 && p.Kind == StrategicPointKind.Base);
        Assert.Contains(model.StrategicPoints, p => p.IsKeyPoint && p.FactionId == 0 && p.Kind == StrategicPointKind.Shipyard);
        Assert.Contains(model.StrategicPoints, p => p.IsKeyPoint && p.FactionId == 1 && p.Kind == StrategicPointKind.Base);
        Assert.Contains(model.StrategicPoints, p => p.IsKeyPoint && p.FactionId == 1 && p.Kind == StrategicPointKind.Shipyard);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(50_000f)]
    [InlineData(99_999f)]
    [InlineData(100_000_008f)]
    [InlineData(float.PositiveInfinity)]
    public void Generate_InvalidRadius_Throws(float radius)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WorldGenerator.Generate(1UL, radius));
    }

    [Fact]
    public void Model_JsonRoundtrip_PreservesCanonicalJson()
    {
        WorldModel model = WorldGenerator.Generate(777UL, 425_000f);
        string json = WorldGenerator.CanonicalJson(model);
        WorldModel copy = JsonSerializer.Deserialize<WorldModel>(json, ModelJson)!;
        Assert.Equal(json, WorldGenerator.CanonicalJson(copy));
        Assert.Equal(WorldGenerator.StaticHash(model), WorldGenerator.StaticHash(copy));
    }

    [Fact]
    public void StaticHash_IgnoresFogOfWar()
    {
        WorldModel model = WorldGenerator.Generate(777UL, 425_000f);
        WorldModel copy = Clone(model);
        int before = WorldGenerator.StaticHash(model);
        foreach (HexSectorState sector in copy.Sectors)
        {
            sector.PlayerVisibility = SectorVisibility.Visible;
        }
        Assert.Equal(before, WorldGenerator.StaticHash(copy));
        Assert.NotEqual(WorldGenerator.CanonicalJson(model), WorldGenerator.CanonicalJson(copy));
    }

    [Fact]
    public void StaticHash_IgnoresSectorControlAndRadarActivity()
    {
        WorldModel model = WorldGenerator.Generate(777UL, 425_000f);
        WorldModel copy = Clone(model);
        int before = WorldGenerator.StaticHash(model);
        copy.Sectors[0].ControlByFaction[0] = 0.77f;
        copy.Radar.Sources[0].IsActive = false;
        Assert.Equal(before, WorldGenerator.StaticHash(copy));
    }

    [Fact]
    public void GeneratedTunnels_EndsInsideMidRing_AndAntiRadarCoversBothCoalitions()
    {
        float radius = 425_000f;
        WorldModel model = WorldGenerator.Generate(777UL, radius);
        foreach (TunnelPair pair in model.TunnelCandidates)
        {
            Assert.InRange(pair.A.Length, 0.2f * radius, 0.8f * radius);
            Assert.InRange(pair.B.Length, 0.2f * radius, 0.8f * radius);
        }
        var antiFactions = model.Radar.Sources.Where(s => s.AntiRadarRangeMeters > 0f).Select(s => s.FactionId).Distinct().ToList();
        Assert.Contains(0, antiFactions);
        Assert.Contains(1, antiFactions);
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(5UL)]
    [InlineData(5141UL)]
    [InlineData(193204UL)]
    public void RadarTowerDistribution_AlwaysHasTwoAntiRadarTowersPerCoalition(ulong seed)
    {
        WorldModel model = WorldGenerator.Generate(seed, 425_000f);
        Assert.Empty(WorldGenerator.Validate(model, requireSectors: true, requireRadar: true));
        var anti = model.Radar.Sources.Where(s => s.AntiRadarRangeMeters > 0f).ToList();
        Assert.Equal(2, anti.Count(s => s.FactionId == 0));
        Assert.Equal(2, anti.Count(s => s.FactionId == 1));
    }

    [Fact]
    public void Validate_NullLists_ReturnErrorInsteadOfThrowing()
    {
        WorldModel model = WorldGenerator.Generate(777UL, 425_000f);
        model.Sectors = null!;
        Assert.NotEmpty(WorldGenerator.Validate(model, requireSectors: true, requireRadar: true));

        model = WorldGenerator.Generate(777UL, 425_000f);
        model.Sectors[0].StrategicPointIds = null!;
        Assert.NotEmpty(WorldGenerator.Validate(model, requireSectors: true, requireRadar: true));

        model = WorldGenerator.Generate(777UL, 425_000f);
        model.Radar.Sources[0] = null!;
        Assert.NotEmpty(WorldGenerator.Validate(model, requireSectors: true, requireRadar: true));
    }

    [Fact]
    public void Migration_V1ToV2_GeneratesWorldAndKeepsLegacySaveUnspawned()
    {
        GlobalWarSaveState v2 = GlobalWarStateRules.CreateNew(555UL, GlobalWarDifficulty.NormalPlus, 600_000f, GlobalWarPlayMode.Main);
        JsonObject root = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(v2))!;
        root["schemaVersion"] = 1;
        root.Remove("world");
        root.Remove("worldSpawned");
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(root.ToJsonString());
        Assert.Equal(2, loaded.SchemaVersion);
        Assert.Equal(555UL, loaded.Seed);
        Assert.Equal(600_000f, loaded.WorldRadiusMeters, 3);
        Assert.NotNull(loaded.World);
        Assert.Equal(555UL, loaded.World!.Seed);
        Assert.Equal(600_000f, loaded.World.RadiusMeters, 3);
        Assert.False(loaded.WorldSpawned);
        Assert.Empty(WorldGenerator.Validate(loaded.World, requireSectors: true, requireRadar: true));
    }

    [Fact]
    public void LegacyRadii_StayValid()
    {
        foreach (float radius in new[] { 500_000f, 1_000_000f, 1_500_000f, 2_000_000f, 4_000_000f })
        {
            Assert.Empty(GlobalWarStateRules.ValidateRadius(radius));
        }
    }
}
