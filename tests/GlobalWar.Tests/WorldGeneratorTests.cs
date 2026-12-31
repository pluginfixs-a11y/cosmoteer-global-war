using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GlobalWar;
using GlobalWar.Core.Combat;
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
        Assert.Empty(WorldGenerator.Validate(model, requireSectors: true));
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
    public void StaticHash_IgnoresSectorControl()
    {
        WorldModel model = WorldGenerator.Generate(777UL, 425_000f);
        WorldModel copy = Clone(model);
        int before = WorldGenerator.StaticHash(model);
        copy.Sectors[0].ControlByFaction[0] = 0.77f;
        Assert.Equal(before, WorldGenerator.StaticHash(copy));
    }

    [Fact]
    public void GeneratedTunnels_EndsInsideMidRing()
    {
        float radius = 425_000f;
        WorldModel model = WorldGenerator.Generate(777UL, radius);
        foreach (TunnelPair pair in model.TunnelCandidates)
        {
            Assert.InRange(pair.A.Length, 0.2f * radius, 0.8f * radius);
            Assert.InRange(pair.B.Length, 0.2f * radius, 0.8f * radius);
        }
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(5UL)]
    [InlineData(5141UL)]
    [InlineData(193204UL)]
    public void RadarTowers_TenPointsAndCoalitionsCovered(ulong seed)
    {
        WorldModel model = WorldGenerator.Generate(seed, 425_000f);
        Assert.Empty(WorldGenerator.Validate(model, requireSectors: true));
        Assert.Equal(10, model.StrategicPoints.Count(p => p.Kind == StrategicPointKind.RadarTower));
        Assert.Contains(model.StrategicPoints, p => p.Kind == StrategicPointKind.RadarTower && p.FactionId == 0);
        Assert.Contains(model.StrategicPoints, p => p.Kind == StrategicPointKind.RadarTower && p.FactionId == 1);
    }

    [Fact]
    public void Validate_NullLists_ReturnErrorInsteadOfThrowing()
    {
        WorldModel model = WorldGenerator.Generate(777UL, 425_000f);
        model.Sectors = null!;
        Assert.NotEmpty(WorldGenerator.Validate(model, requireSectors: true));

        model = WorldGenerator.Generate(777UL, 425_000f);
        model.Sectors[0].StrategicPointIds = null!;
        Assert.NotEmpty(WorldGenerator.Validate(model, requireSectors: true));

        model = WorldGenerator.Generate(777UL, 425_000f);
        model.StrategicPoints[0] = null!;
        Assert.NotEmpty(WorldGenerator.Validate(model, requireSectors: true));
    }

    [Fact]
    public void Validate_RejectsUnknownSectorPointAndPointInWrongHex()
    {
        WorldModel ok = WorldGenerator.Generate(777UL, 425_000f);
        Assert.Empty(WorldGenerator.Validate(ok, requireSectors: true));

        WorldModel unknown = WorldGenerator.Generate(777UL, 425_000f);
        HexSectorState sector = unknown.Sectors.First(s => s.StrategicPointIds.Count > 0);
        sector.StrategicPointIds[0] = 999_999;
        Assert.Contains(WorldGenerator.Validate(unknown, requireSectors: true), e => e.Contains("unknown strategic point 999999"));

        WorldModel wrongHex = WorldGenerator.Generate(777UL, 425_000f);
        HexSectorState source = wrongHex.Sectors.First(s => s.StrategicPointIds.Count > 0);
        HexSectorState other = wrongHex.Sectors.First(s => s.Q != source.Q || s.R != source.R);
        int pointId = source.StrategicPointIds[0];
        StrategicPoint point = wrongHex.StrategicPoints.First(p => p.Id == pointId);
        point.Position = new WorldVector2(other.CenterX, other.CenterY);
        Assert.Contains(WorldGenerator.Validate(wrongHex, requireSectors: true), e => e.Contains("is in hex"));
    }

    [Fact]
    public void Migration_V1ToV2_GeneratesWorldAndKeepsLegacySaveUnspawned()
    {
        GlobalWarSaveState v2 = GlobalWarStateRules.CreateNew(555UL, GlobalWarDifficulty.NormalPlus, 600_000f, GlobalWarPlayMode.Main);
        JsonObject root = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(v2))!;
        root["schemaVersion"] = 1;
        root.Remove("world");
        root.Remove("worldSpawned");
        root.Remove("strategy");
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(root.ToJsonString());
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.NotNull(loaded.Strategy);
        Assert.Equal(555UL, loaded.Seed);
        Assert.Equal(600_000f, loaded.WorldRadiusMeters, 3);
        Assert.NotNull(loaded.World);
        Assert.Equal(555UL, loaded.World!.Seed);
        Assert.Equal(600_000f, loaded.World.RadiusMeters, 3);
        Assert.False(loaded.WorldSpawned);
        Assert.Empty(WorldGenerator.Validate(loaded.World, requireSectors: true));
    }

    [Fact]
    public void LegacyRadii_StayValid()
    {
        foreach (float radius in new[] { 500_000f, 1_000_000f, 1_500_000f, 2_000_000f, 4_000_000f })
        {
            Assert.Empty(GlobalWarStateRules.ValidateRadius(radius));
        }
    }

    [Fact]
    public void AsteroidFields_At425k_HaveRealBeltRadius()
    {
        WorldModel model = WorldGenerator.Generate(5287687102695221974UL, 425_000f);
        Assert.Equal(34, model.AsteroidFields.Count);
        foreach (AsteroidFieldRecord field in model.AsteroidFields)
        {
            Assert.InRange(field.RadiusMeters, 0.010f * 425_000f - 1f, 0.012f * 425_000f + 1f);
        }
    }

    [Theory]
    [InlineData(100_000f)]
    [InlineData(300_000f)]
    [InlineData(425_000f)]
    [InlineData(600_000f)]
    public void NewWorlds_Validate_AndHostGiant(float radius)
    {
        for (ulong s = 0; s < 2; s++)
        {
            ulong seed = 7_310_000UL + s * 131UL + (ulong)radius;
            WorldModel model = WorldGenerator.Generate(seed, radius);
            Assert.Empty(WorldGenerator.Validate(model, requireSectors: true));
            foreach (AsteroidFieldRecord field in model.AsteroidFields)
            {
                Assert.True(AsteroidFieldLayout.GiantFitsField(field), "field " + field.Id + " cannot host giant");
                AsteroidRockSpec giant = AsteroidFieldLayout.Generate(seed, field).Single(r => r.IsGiant);
                double offset = Math.Sqrt((double)giant.OffsetX * giant.OffsetX + (double)giant.OffsetY * giant.OffsetY);
                Assert.True(offset + giant.SpawnRadiusMeters <= field.RadiusMeters + 1e-3);
            }
        }
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(5UL)]
    [InlineData(777UL)]
    [InlineData(5287687102695221974UL)]
    [InlineData(1844674407370955161UL)]
    public void AsteroidFields_PlacementClearances_HoldOnSeveralSeeds(ulong seed)
    {
        const float R = 425_000f;
        WorldModel model = WorldGenerator.Generate(seed, R);
        Assert.Equal(34, model.AsteroidFields.Count);
        Assert.Empty(WorldGenerator.Validate(model, requireSectors: true));
        float margin = 0.005f * R;
        StrategicPoint homeHub = model.StrategicPoints.Single(p => p.IsKeyPoint && p.Kind == StrategicPointKind.Hub && p.FactionId == 0);
        foreach (AsteroidFieldRecord field in model.AsteroidFields)
        {
            Assert.True(field.Position.DistanceTo(model.HomeSpawn) >= field.RadiusMeters + 0.012f * R - 0.1f, "home field " + field.Id);
            Assert.True(field.Position.DistanceTo(homeHub.Position) >= field.RadiusMeters + 0.012f * R - 0.1f, "home hub field " + field.Id);
            foreach (CelestialBody body in model.CelestialBodies)
            {
                Assert.True(field.Position.DistanceTo(body.Position) >= field.RadiusMeters + body.RadiusMeters + margin - 0.1f, "body overlap field " + field.Id);
            }
            foreach (StrategicPoint point in model.StrategicPoints)
            {
                Assert.True(field.Position.DistanceTo(point.Position) >= field.RadiusMeters + point.RadiusMeters + margin - 0.1f, "point overlap field " + field.Id);
            }
            foreach (TunnelPair tunnel in model.TunnelCandidates)
            {
                Assert.True(PointToSegment(field.Position, tunnel.A, tunnel.B) >= field.RadiusMeters + margin - 0.1f, "tunnel overlap field " + field.Id);
            }
            foreach (AsteroidFieldRecord other in model.AsteroidFields)
            {
                if (ReferenceEquals(field, other)) continue;
                Assert.True(field.Position.DistanceTo(other.Position) >= field.RadiusMeters + other.RadiusMeters + margin - 0.1f, "field overlap " + field.Id + "/" + other.Id);
                foreach (AsteroidRockSpec rock in AsteroidFieldLayout.Generate(seed, field))
                {
                    var worldPos = new WorldVector2(field.Position.X + rock.OffsetX, field.Position.Y + rock.OffsetY);
                    // 7.3: giants included; the rock edge (giant body radius 792 m) must stay outside the other field.
                    Assert.True(worldPos.DistanceTo(other.Position) - rock.SpawnRadiusMeters >= other.RadiusMeters - 0.1f,
                        "rock inside another field: giant=" + rock.IsGiant + " field=" + field.Id + " other=" + other.Id);
                }
            }
        }
    }

    private static float PointToSegment(WorldVector2 p, WorldVector2 a, WorldVector2 b)
    {
        float abx = b.X - a.X;
        float aby = b.Y - a.Y;
        float len2 = abx * abx + aby * aby;
        if (len2 <= 1e-6f) return p.DistanceTo(a);
        float t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / len2;
        if (t < 0f) t = 0f;
        else if (t > 1f) t = 1f;
        float px = a.X + abx * t;
        float py = a.Y + aby * t;
        float dx = p.X - px;
        float dy = p.Y - py;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    [Fact]
    public void Fields_DoNotShiftRestOfWorld()
    {
        const ulong seed = 5287687102695221974UL;
        const float R = 425_000f;
        WorldModel withFields = WorldGenerator.Generate(seed, R, placeFields: true, validate: true);
        WorldModel withoutFields = WorldGenerator.Generate(seed, R, placeFields: false, validate: false);
        Assert.Equal(34, withFields.AsteroidFields.Count);
        Assert.Empty(withoutFields.AsteroidFields);
        withFields.AsteroidFields.Clear();
        withoutFields.AsteroidFields.Clear();
        Assert.Equal(WorldGenerator.CanonicalJson(withoutFields), WorldGenerator.CanonicalJson(withFields));
    }

    [Fact]
    public void Validate_TunnelOverlap_OnlyForNewBigFields()
    {
        const float R = 425_000f;
        WorldModel world = WorldGenerator.Generate(777UL, R);
        TunnelPair tunnel = world.TunnelCandidates[0];
        float smallRadius = 0.003f * R;
        WorldVector2 spot = FindTunnelSpot(world, tunnel, smallRadius);
        var legacy = new AsteroidFieldRecord
        {
            Id = 9001,
            Position = spot,
            RadiusMeters = smallRadius,
            DepositsHint = "iron",
            FactionId = -1
        };
        world.AsteroidFields.Add(legacy);
        List<string> legacyErrors = WorldGenerator.Validate(world, requireSectors: true);
        Assert.DoesNotContain(legacyErrors, e => e.Contains("tunnel"));

        legacy.RadiusMeters = 0.0105f * R;
        List<string> bigErrors = WorldGenerator.Validate(world, requireSectors: true);
        Assert.Contains(bigErrors, e => e.Contains("tunnel"));
    }

    private static WorldVector2 FindTunnelSpot(WorldModel world, TunnelPair tunnel, float radius)
    {
        for (int step = 1; step < 20; step++)
        {
            float t = step / 20f;
            var p = new WorldVector2(tunnel.A.X + (tunnel.B.X - tunnel.A.X) * t, tunnel.A.Y + (tunnel.B.Y - tunnel.A.Y) * t);
            bool ok = p.DistanceTo(world.HomeSpawn) > radius + 0.012f * world.RadiusMeters + 10f;
            foreach (StrategicPoint point in world.StrategicPoints)
            {
                if (p.DistanceTo(point.Position) < radius + point.RadiusMeters + 10f) ok = false;
            }
            foreach (CelestialBody body in world.CelestialBodies)
            {
                if (p.DistanceTo(body.Position) < radius + body.RadiusMeters + 10f) ok = false;
            }
            if (ok) return p;
        }
        throw new InvalidOperationException("No free point on tunnel segment");
    }

    [Theory]
    [InlineData(300_000f)]
    [InlineData(600_000f)]
    public void AsteroidFields_PlacedAtOtherRadii(float radius)
    {
        WorldModel world = WorldGenerator.Generate(555UL, radius);
        Assert.Equal(34, world.AsteroidFields.Count);
        Assert.Empty(WorldGenerator.Validate(world, requireSectors: true));
        foreach (AsteroidFieldRecord field in world.AsteroidFields)
        {
            Assert.InRange(field.RadiusMeters, 0.010f * radius - 1f, 0.012f * radius + 1f);
            List<AsteroidRockSpec> rocks = AsteroidFieldLayout.Generate(555UL, field);
            Assert.True(rocks.Count(r => !r.IsGiant) >= 8);
        }
    }

    [Fact]
    public void Validate_RejectsNonFiniteTunnelAndSectorCenter()
    {
        WorldModel nanTunnel = WorldGenerator.Generate(777UL, 425_000f);
        nanTunnel.TunnelCandidates[0].A = new WorldVector2(float.NaN, 0f);
        Assert.Contains(WorldGenerator.Validate(nanTunnel, requireSectors: true), e => e.Contains("not finite"));

        WorldModel badSector = WorldGenerator.Generate(777UL, 425_000f);
        badSector.Sectors[0].CenterX = float.NaN;
        Assert.Contains(WorldGenerator.Validate(badSector, requireSectors: true), e => e.Contains("center is not finite"));

        WorldModel shifted = WorldGenerator.Generate(777UL, 425_000f);
        shifted.Sectors[0].CenterX += 5000f;
        Assert.Contains(WorldGenerator.Validate(shifted, requireSectors: true), e => e.Contains("does not match its hex"));

        WorldModel badId = WorldGenerator.Generate(777UL, 425_000f);
        badId.AsteroidFields[0].Id = 0;
        Assert.Contains(WorldGenerator.Validate(badId, requireSectors: true), e => e.Contains("non-positive id"));
    }

    [Theory]
    [InlineData(100_000f)]
    [InlineData(300_000f)]
    [InlineData(425_000f)]
    [InlineData(600_000f)]
    public void Generate_KeepsSunHeatZoneClear(float radius)
    {
        ulong seed = 777_000UL + (ulong)radius;
        WorldModel model = WorldGenerator.Generate(seed, radius);
        Assert.True(model.HomeSpawn.Length >= WorldGenerator.SunSafeRadiusMeters - 1f,
            "homeSpawn inside sun zone: " + model.HomeSpawn.Length + " radius=" + radius);
        foreach (StrategicPoint point in model.StrategicPoints)
        {
            Assert.True(point.Position.Length >= CombatRules.SunHeatMaxRangeMeters + 5_000f,
                "point " + point.Id + " inside sun heat zone: " + point.Position.Length + " radius=" + radius);
        }
        foreach (AsteroidFieldRecord field in model.AsteroidFields)
        {
            Assert.True(field.Position.Length - field.RadiusMeters >= CombatRules.SunHeatMaxRangeMeters,
                "field " + field.Id + " inside sun heat zone: " + (field.Position.Length - field.RadiusMeters) + " radius=" + radius);
        }
    }

    [Fact]
    public void Validate_AcceptsLegacyWorldWithHotPoint()
    {
        // Old saves are loaded as-is: Validate must not reject points inside the 30 km heat zone
        // (only new generation avoids it; materialization pushes ships out via StrategyAdapter).
        WorldModel model = WorldGenerator.Generate(424242UL, 425_000f);
        var tunnelIds = new HashSet<int>();
        foreach (TunnelPair t in model.TunnelCandidates)
        {
            tunnelIds.Add(t.AId);
            tunnelIds.Add(t.BId);
        }
        StrategicPoint point = model.StrategicPoints.First(p => !p.IsKeyPoint && !tunnelIds.Contains(p.Id));
        WorldVector2 spot = default;
        bool found = false;
        for (int step = 0; step < 72 && !found; step++)
        {
            WorldVector2 candidate = WorldVector2.FromPolar(step * MathF.PI * 2f / 72f, 25_000f);
            bool ok = true;
            foreach (CelestialBody body in model.CelestialBodies)
            {
                if (candidate.DistanceTo(body.Position) < point.RadiusMeters + body.RadiusMeters + 100f) { ok = false; break; }
            }
            if (!ok) continue;
            foreach (AsteroidFieldRecord field in model.AsteroidFields)
            {
                if (candidate.DistanceTo(field.Position) < point.RadiusMeters + field.RadiusMeters + 100f) { ok = false; break; }
            }
            if (!ok) continue;
            foreach (StrategicPoint other in model.StrategicPoints)
            {
                if (other.Id != point.Id && candidate.DistanceTo(other.Position) < point.RadiusMeters + other.RadiusMeters + 100f) { ok = false; break; }
            }
            if (!ok) continue;
            spot = candidate;
            found = true;
        }
        Assert.True(found, "no free hot spot for legacy test");
        point.Position = spot;
        model.Sectors.Clear();
        Assert.Empty(WorldGenerator.Validate(model, requireSectors: false));
    }

    [Fact]
    public void Generate_PlaceFieldsFalse_ProducesNoFields_AndValidates()
    {
        WorldModel model = WorldGenerator.Generate(42UL, 425_000f, placeFields: false, validate: false);
        Assert.Empty(model.AsteroidFields);
        Assert.True(model.StrategicPoints.Count >= 100);
        Assert.True(model.CelestialBodies.Count >= 30);
        Assert.False(model.Sectors.Count == 0);
        // iceman-05: a fieldless model is valid only for the layout/tests that asked for no fields;
        // the normal world validator still requires the asteroid fields (documented contract).
        Assert.Contains(WorldGenerator.Validate(model, requireSectors: true), e => e.Contains("asteroid fields"));
        Assert.Empty(WorldGenerator.Validate(WorldGenerator.Generate(42UL, 425_000f), requireSectors: true));
    }
}
