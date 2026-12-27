using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class HexSectorsTests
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

    [Fact]
    public void HexRadiusFormula_MatchesExpected()
    {
        Assert.Equal(42_500f, HexSectors.HexRadiusMetersFor(425_000f));
        Assert.Equal(60_000f, HexSectors.HexRadiusMetersFor(600_000f));
        Assert.Equal(30_000f, HexSectors.HexRadiusMetersFor(300_000f));
        Assert.Equal(10_000f, HexSectors.HexRadiusMetersFor(100_000f));
        Assert.Equal(200_000f, HexSectors.HexRadiusMetersFor(2_000_000f));
    }

    [Fact]
    public void HexGrid_RejectsNonPositiveOrNonFiniteRadius()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HexSectors.WorldToHex(new WorldVector2(1f, 2f), 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => HexSectors.WorldToHex(new WorldVector2(1f, 2f), float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => HexSectors.WorldToHex(new WorldVector2(1f, 2f), float.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => HexSectors.HexToWorldCenter(new HexCoord(0, 0), -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => HexSectors.Populate(new WorldModel { RadiusMeters = 1000f }));
    }

    [Theory]
    [InlineData(100_000f)]
    [InlineData(425_000f)]
    [InlineData(2_000_000f)]
    [InlineData(4_000_000f)]
    public void Sectors_CoverAllPoints_WithValidControl(float radius)
    {
        WorldModel model = WorldGenerator.Generate(31337UL, radius);
        float hexRadius = HexSectors.HexRadiusMetersFor(radius);
        Assert.InRange(model.Sectors.Count, 40, 300);
        var seen = new HashSet<int>();
        foreach (HexSectorState sector in model.Sectors)
        {
            WorldVector2 center = new WorldVector2(sector.CenterX, sector.CenterY);
            HexCoord roundtrip = HexSectors.WorldToHex(center, hexRadius);
            Assert.Equal(sector.Q, roundtrip.Q);
            Assert.Equal(sector.R, roundtrip.R);
            float sum = sector.ControlByFaction.Values.Sum();
            if (sector.StrategicPointIds.Count == 0)
            {
                Assert.Empty(sector.ControlByFaction);
            }
            else
            {
                Assert.InRange(sum, 0.9999f, 1.0001f);
            }
            foreach (float value in sector.ControlByFaction.Values)
            {
                Assert.InRange(value, 0f, 1f);
            }
            foreach (int id in sector.StrategicPointIds)
            {
                Assert.True(seen.Add(id), "point assigned twice: " + id);
            }
        }
        Assert.Equal(model.StrategicPoints.Count, seen.Count);
        Assert.Empty(WorldGenerator.Validate(model, requireSectors: true));
    }

    [Fact]
    public void InitialVisibility_IsNotWiderThanSight()
    {
        WorldModel model = WorldGenerator.Generate(888UL, 425_000f);
        float sight = 0.12f * model.RadiusMeters;
        var before = model.Sectors.ToDictionary(s => (s.Q, s.R), s => s.PlayerVisibility);
        foreach (HexSectorState sector in model.Sectors)
        {
            if (sector.PlayerVisibility == SectorVisibility.Visible)
            {
                float dist = new WorldVector2(sector.CenterX, sector.CenterY).DistanceTo(model.HomeSpawn);
                Assert.True(dist <= sight + 1f, "visible sector outside sight: " + dist);
            }
        }
        HexSectors.UpdatePlayerVisibility(model, model.HomeSpawn, sight);
        foreach (HexSectorState sector in model.Sectors)
        {
            Assert.Equal(before[(sector.Q, sector.R)], sector.PlayerVisibility);
        }
    }

    [Fact]
    public void Classification_UsesThresholds()
    {
        Assert.Equal(SectorClass.Controlled, HexSectors.Classify(MakeSector(0.6f, 0.4f)));
        Assert.Equal(0, HexSectors.ControllingFaction(MakeSector(0.6f, 0.4f)));
        Assert.Equal(SectorClass.Contested, HexSectors.Classify(MakeSector(0.59f, 0.41f)));
        Assert.Equal(-1, HexSectors.ControllingFaction(MakeSector(0.59f, 0.41f)));
        Assert.Equal(SectorClass.Contested, HexSectors.Classify(MakeSector(0.5f, 0.25f, 0.25f)));
        Assert.Equal(SectorClass.Neutral, HexSectors.Classify(MakeSector(0.59f, 0.24f, 0.17f)));
        Assert.Equal(SectorClass.Neutral, HexSectors.Classify(MakeSector()));
        Assert.True(HexSectors.CanFlipControl(MakeSector(0.6f, 0.4f), 0));
        Assert.False(HexSectors.CanFlipControl(MakeSector(0.59f, 0.41f), 0));
        Assert.Equal(0.65f, HexSectors.CaptureProgressPerHour(MakeSector(0.6f, 0.4f), 0), 3);
    }

    private static HexSectorState MakeSector(params float[] controls)
    {
        var sector = new HexSectorState();
        for (int i = 0; i < controls.Length; i++)
        {
            sector.ControlByFaction[i < 2 ? i : -1] = controls[i];
        }
        return sector;
    }

    [Fact]
    public void Fog_MovesBetweenVisibleExploredUnknown()
    {
        var sectorNear = new HexSectorState { Q = -1, R = 0, CenterX = 20_000f, CenterY = 0f, PlayerVisibility = SectorVisibility.Unknown };
        var sectorFar = new HexSectorState { Q = 1, R = 0, CenterX = 100_000f, CenterY = 0f, PlayerVisibility = SectorVisibility.Unknown };
        var model = new WorldModel
        {
            RadiusMeters = 425_000f,
            PlayerFactionId = 0,
            HomeSpawn = new WorldVector2(0f, 0f),
            Sectors = new List<HexSectorState> { sectorNear, sectorFar }
        };
        HexSectors.UpdatePlayerVisibility(model, new WorldVector2(0f, 0f), 40_000f);
        Assert.Equal(SectorVisibility.Visible, sectorNear.PlayerVisibility);
        Assert.Equal(SectorVisibility.Unknown, sectorFar.PlayerVisibility);

        // Move far away: Visible becomes Explored, Explored never returns to Unknown.
        HexSectors.UpdatePlayerVisibility(model, new WorldVector2(300_000f, 0f), 40_000f);
        Assert.Equal(SectorVisibility.Explored, sectorNear.PlayerVisibility);
        Assert.Equal(SectorVisibility.Unknown, sectorFar.PlayerVisibility);

        // Friendly radar coverage (new shipborne/static model) turns Unknown into Explored, but does not make Visible.
        var coverage = new List<GlobalWar.Core.Radar.RadarCoverageCircle>
        {
            new GlobalWar.Core.Radar.RadarCoverageCircle(new WorldVector2(100_000f, 0f), 10_000f)
        };
        HexSectors.UpdatePlayerVisibility(model, new WorldVector2(300_000f, 0f), 40_000f, coverage);
        Assert.Equal(SectorVisibility.Explored, sectorFar.PlayerVisibility);
        Assert.Equal(SectorVisibility.Explored, sectorNear.PlayerVisibility);

        // Returning makes both Visible.
        HexSectors.UpdatePlayerVisibility(model, new WorldVector2(0f, 0f), 200_000f);
        Assert.Equal(SectorVisibility.Visible, sectorNear.PlayerVisibility);
        Assert.Equal(SectorVisibility.Visible, sectorFar.PlayerVisibility);
    }

    [Fact]
    public void Fog_MultiAnchor_KeepsVisibilityOfAllAnchors()
    {
        var nearA = new HexSectorState { Q = -1, R = 0, CenterX = 20_000f, CenterY = 0f, PlayerVisibility = SectorVisibility.Unknown };
        var nearB = new HexSectorState { Q = 2, R = 0, CenterX = 100_000f, CenterY = 0f, PlayerVisibility = SectorVisibility.Unknown };
        var middle = new HexSectorState { Q = 1, R = 0, CenterX = 60_000f, CenterY = 0f, PlayerVisibility = SectorVisibility.Unknown };
        var model = new WorldModel
        {
            RadiusMeters = 425_000f,
            PlayerFactionId = 0,
            HomeSpawn = new WorldVector2(0f, 0f),
            Sectors = new List<HexSectorState> { nearA, middle, nearB }
        };
        var both = new List<WorldVector2> { new WorldVector2(20_000f, 0f), new WorldVector2(100_000f, 0f) };
        HexSectors.UpdatePlayerVisibility(model, both, 30_000f);
        Assert.Equal(SectorVisibility.Visible, nearA.PlayerVisibility);
        Assert.Equal(SectorVisibility.Visible, nearB.PlayerVisibility);
        Assert.Equal(SectorVisibility.Unknown, middle.PlayerVisibility);

        // Single anchor near A: B becomes Explored, A stays Visible, middle stays Unknown.
        HexSectors.UpdatePlayerVisibility(model, new WorldVector2(20_000f, 0f), 30_000f);
        Assert.Equal(SectorVisibility.Visible, nearA.PlayerVisibility);
        Assert.Equal(SectorVisibility.Explored, nearB.PlayerVisibility);
        Assert.Equal(SectorVisibility.Unknown, middle.PlayerVisibility);

        // Two anchors again: both are Visible at the same time (the previous anchor is not demoted).
        HexSectors.UpdatePlayerVisibility(model, both, 30_000f);
        Assert.Equal(SectorVisibility.Visible, nearA.PlayerVisibility);
        Assert.Equal(SectorVisibility.Visible, nearB.PlayerVisibility);

        // Empty anchor list means "no observer": nothing is Visible (no fallback to world origin),
        // previously Visible sectors drop to Explored and never-visible stay Unknown.
        HexSectors.UpdatePlayerVisibility(model, new List<WorldVector2>(), 30_000f);
        Assert.Equal(SectorVisibility.Explored, nearA.PlayerVisibility);
        Assert.Equal(SectorVisibility.Explored, nearB.PlayerVisibility);
        Assert.Equal(SectorVisibility.Unknown, middle.PlayerVisibility);
    }

    [Fact]
    public void AiSeesFullSectorInfo_EvenWhenUnknown()
    {
        WorldModel model = WorldGenerator.Generate(999UL, 425_000f);
        HexSectorState? unknown = model.Sectors.FirstOrDefault(s => s.PlayerVisibility == SectorVisibility.Unknown && s.StrategicPointIds.Count > 0);
        Assert.NotNull(unknown);
        SectorFullInfo info = HexSectors.GetFullSectorInfo(model, unknown!);
        Assert.Equal(unknown!.StrategicPointIds.Count, info.StrategicPoints.Count);
        Assert.Equal(unknown.ControlByFaction.Count, info.ControlByFaction.Count);
    }

    [Fact]
    public void Sectors_JsonRoundtrip_PreservesData()
    {
        WorldModel model = WorldGenerator.Generate(2024UL, 425_000f);
        string json = JsonSerializer.Serialize(model.Sectors, ModelJson);
        List<HexSectorState> copy = JsonSerializer.Deserialize<List<HexSectorState>>(json, ModelJson)!;
        Assert.Equal(model.Sectors.Count, copy.Count);
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            HexSectorState a = model.Sectors[i];
            HexSectorState b = copy[i];
            Assert.Equal((a.Q, a.R), (b.Q, b.R));
            Assert.Equal(a.StrategicPointIds, b.StrategicPointIds);
            Assert.Equal(a.ControlByFaction.OrderBy(p => p.Key), b.ControlByFaction.OrderBy(p => p.Key));
            Assert.Equal(a.PlayerVisibility, b.PlayerVisibility);
        }
    }
}
