using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class MapSelectionInfoTests
{
    private const ulong Seed = 424242UL;

    private static MapInfoField Field(MapSelectionInfo info, string label)
    {
        MapInfoField? field = info.Fields.FirstOrDefault(f => f.LabelKey == MapSelectionInfo.KeyPrefix + label);
        Assert.NotNull(field);
        return field!;
    }

    private static MapInfoField? OptionalField(MapSelectionInfo info, string label)
    {
        return info.Fields.FirstOrDefault(f => f.LabelKey == MapSelectionInfo.KeyPrefix + label);
    }

    private static string Inv(float value, string format) => value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);

    private static void SetSectorVisibility(WorldModel world, WorldVector2 pos, SectorVisibility visibility)
    {
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        HexSectorState? sector = HexSectors.FindSector(world, HexSectors.WorldToHex(pos, hexRadius), includeUnknown: true);
        Assert.NotNull(sector);
        sector!.PlayerVisibility = visibility;
    }

    [Fact]
    public void Sector_Unknown_ReturnsNull()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        HexSectorState unknown = world.Sectors.First(s => s.PlayerVisibility == SectorVisibility.Unknown);
        Assert.Null(MapSelectionInfo.BuildSectorInfo(world, unknown));
    }

    [Fact]
    public void Sector_Explored_ShowsOnlyStatusAndNote()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        HexSectorState sector = world.Sectors.First(s => s.StrategicPointIds.Count > 0);
        sector.PlayerVisibility = SectorVisibility.Explored;
        MapSelectionInfo? info = MapSelectionInfo.BuildSectorInfo(world, sector);
        Assert.NotNull(info);
        Assert.Equal(MapSelectionKind.Sector, info!.Kind);
        Assert.Equal(sector.Q, info.Q);
        Assert.Equal(sector.R, info.R);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "SectorTitle", info.TitleKey);
        Assert.Equal(sector.Q + ", " + sector.R, info.TitleArg);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "StatusExplored", info.StatusKey);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "NoteNoExactData", info.NoteKey);
        Assert.Empty(info.Fields);
        Assert.Empty(info.Control);
        Assert.Empty(info.Points);
    }

    [Fact]
    public void Sector_VisibleWithPoints_ShowsControlAndPoints()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        HexSectorState sector = world.Sectors.First(s => s.StrategicPointIds.Count > 1);
        sector.PlayerVisibility = SectorVisibility.Visible;
        MapSelectionInfo? info = MapSelectionInfo.BuildSectorInfo(world, sector);
        Assert.NotNull(info);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "StatusVisible", info!.StatusKey);
        Assert.Equal("", info.NoteKey);

        MapInfoField center = Field(info, "FieldCenter");
        Assert.Equal(Inv(sector.CenterX / 1000f, "0.0") + ", " + Inv(sector.CenterY / 1000f, "0.0"), center.ValueText);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "UnitKm", center.UnitKey);
        MapInfoField cls = Field(info, "FieldClass");
        Assert.Equal(MapSelectionInfo.ClassKey(HexSectors.Classify(sector)), cls.ValueKey);

        Assert.NotEmpty(info.Control);
        Assert.Equal(100, info.Control.Sum(c => c.Percent));
        foreach (MapInfoControlShare share in info.Control)
        {
            Assert.True(sector.ControlByFaction.ContainsKey(share.FactionId));
            Assert.Equal(sector.ControlByFaction[share.FactionId], share.Fraction, 5);
            Assert.Equal(MapSelectionInfo.FactionKey(share.FactionId), share.FactionKey);
        }

        Assert.Equal(sector.StrategicPointIds, info.Points.Select(p => p.Id).ToList());
        foreach (MapInfoPointEntry entry in info.Points)
        {
            StrategicPoint model = world.StrategicPoints.First(p => p.Id == entry.Id);
            Assert.Equal(model.Kind, entry.Kind);
            Assert.Equal(model.FactionId, entry.FactionId);
            Assert.Equal(model.IsKeyPoint, entry.IsKeyPoint);
            Assert.Equal(MapSelectionInfo.KindKey(model.Kind), entry.KindKey);
            Assert.Equal(MapSelectionInfo.FactionKey(model.FactionId), entry.FactionKey);
        }
        string summary = info.DebugSummary();
        Assert.Contains("kind=Sector", summary);
        Assert.Contains("points=[", summary);
        Assert.Contains("control=[", summary);
    }

    [Fact]
    public void Sector_VisibleWithoutPoints_HasNoFakeControl()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        HexSectorState? sector = world.Sectors.FirstOrDefault(s =>
            s.StrategicPointIds.Count == 0 && s.ControlByFaction.Count == 0);
        Assert.NotNull(sector);
        sector!.PlayerVisibility = SectorVisibility.Visible;
        MapSelectionInfo? info = MapSelectionInfo.BuildSectorInfo(world, sector);
        Assert.NotNull(info);
        Assert.Empty(info!.Control);
        Assert.Empty(info.Points);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "NoteNoControl", info.NoteKey);
        Assert.Empty(MapSelectionInfo.BuildControlShares(sector.ControlByFaction));
    }

    [Theory]
    [InlineData(SectorVisibility.Explored)]
    [InlineData(SectorVisibility.Unknown)]
    public void Point_HiddenOutsideVisibleSectors(SectorVisibility visibility)
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        StrategicPoint point = world.StrategicPoints[5];
        SetSectorVisibility(world, point.Position, visibility);
        Assert.Null(MapSelectionInfo.BuildPointInfo(world, point));
    }

    [Fact]
    public void Point_Visible_MatchesModelAndJoinsRadarSourceById()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        RadarSource source = world.Radar.Sources.First(s => s.Kind == RadarSourceKind.Tower);
        StrategicPoint point = world.StrategicPoints.First(p => p.Id == source.Id);
        SetSectorVisibility(world, point.Position, SectorVisibility.Visible);

        MapSelectionInfo? info = MapSelectionInfo.BuildPointInfo(world, point);
        Assert.NotNull(info);
        Assert.Equal(MapSelectionKind.Point, info!.Kind);
        Assert.Equal(point.Id, info.Id);
        Assert.Equal(MapSelectionInfo.KindKey(point.Kind), info.TitleKey);
        Assert.Equal(point.Id.ToString(), info.TitleArg);
        Assert.Equal(MapSelectionInfo.KindKey(point.Kind), Field(info, "FieldKind").ValueKey);
        Assert.Equal(MapSelectionInfo.FactionKey(point.FactionId), Field(info, "FieldFaction").ValueKey);
        Assert.Equal(point.Id.ToString(), Field(info, "FieldId").ValueText);
        Assert.Equal(Inv(point.Position.X / 1000f, "0.0") + ", " + Inv(point.Position.Y / 1000f, "0.0"), Field(info, "FieldCoords").ValueText);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "UnitKm", Field(info, "FieldCoords").UnitKey);
        Assert.Equal(point.IsKeyPoint ? MapSelectionInfo.KeyPrefix + "Yes" : MapSelectionInfo.KeyPrefix + "No", Field(info, "FieldKeyPoint").ValueKey);

        Assert.Equal(((int)MathF.Round(point.RadiusMeters)).ToString(), Field(info, "FieldRadius").ValueText);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "UnitMeters", Field(info, "FieldRadius").UnitKey);

        Assert.Equal(MapSelectionInfo.RadarKindKey(RadarSourceKind.Tower), Field(info, "FieldRadarKind").ValueKey);
        Assert.Equal(Inv(source.RangeMeters / 1000f, "0.0"), Field(info, "FieldRadarRange").ValueText);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "UnitKm", Field(info, "FieldRadarRange").UnitKey);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "RadarActive", Field(info, "FieldRadarActive").ValueKey);
        MapInfoField? anti = OptionalField(info, "FieldAntiRadarRange");
        if (source.AntiRadarRangeMeters > 0f)
        {
            Assert.NotNull(anti);
            Assert.Equal(Inv(source.AntiRadarRangeMeters / 1000f, "0.0"), anti!.ValueText);
        }
        else
        {
            Assert.Null(anti);
        }
        Assert.Contains("FieldRadarRange=" + Inv(source.RangeMeters / 1000f, "0.0"), info.DebugSummary());
    }

    [Fact]
    public void Point_WithoutRadarSource_HasNoRadarFields()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        StrategicPoint point = world.StrategicPoints.First(p => p.Kind == StrategicPointKind.Deposit);
        SetSectorVisibility(world, point.Position, SectorVisibility.Visible);
        MapSelectionInfo? info = MapSelectionInfo.BuildPointInfo(world, point);
        Assert.NotNull(info);
        Assert.Null(OptionalField(info!, "FieldRadarRange"));
        Assert.Null(OptionalField(info!, "FieldRadarKind"));
        Assert.Null(OptionalField(info!, "FieldRadarActive"));
    }

    [Fact]
    public void Body_MatchesModel_IncludingUnknownSector()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        CelestialBody planet = world.CelestialBodies.First(b => b.Kind == CelestialKind.Planet);
        SetSectorVisibility(world, planet.Position, SectorVisibility.Unknown);
        MapSelectionInfo info = MapSelectionInfo.BuildBodyInfo(world, planet);
        Assert.Equal(MapSelectionKind.Body, info.Kind);
        Assert.Equal(planet.Id, info.Id);
        Assert.Equal(MapSelectionInfo.PlanetKeyForRuleId(planet.RuleId), info.TitleKey);
        Assert.Equal(MapSelectionInfo.BodyKindKey(CelestialKind.Planet), info.StatusKey);
        Assert.Equal(planet.Id.ToString(), Field(info, "FieldId").ValueText);
        Assert.Equal(Inv(planet.Position.X / 1000f, "0.0") + ", " + Inv(planet.Position.Y / 1000f, "0.0"), Field(info, "FieldCoords").ValueText);
        Assert.Equal(Inv(planet.ScaleFactor, "0.00"), Field(info, "FieldScale").ValueText);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "ParentNone", Field(info, "FieldParent").ValueKey);
        Assert.Null(OptionalField(info, "FieldDeposits"));

        CelestialBody moon = world.CelestialBodies.First(b => b.Kind == CelestialKind.Moon);
        MapSelectionInfo moonInfo = MapSelectionInfo.BuildBodyInfo(world, moon);
        Assert.Equal(MapSelectionInfo.BodyKindKey(CelestialKind.Moon), moonInfo.StatusKey);
        Assert.Equal("#" + moon.ParentBodyId!.Value, Field(moonInfo, "FieldParent").ValueText);
    }

    [Fact]
    public void Field_DepositsOnlyInVisibleSector()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        AsteroidFieldRecord field = world.AsteroidFields[0];
        SetSectorVisibility(world, field.Position, SectorVisibility.Unknown);
        MapSelectionInfo hidden = MapSelectionInfo.BuildFieldInfo(world, field);
        Assert.Equal(MapSelectionKind.Field, hidden.Kind);
        Assert.Equal(field.Id.ToString(), hidden.TitleArg);
        Assert.Null(OptionalField(hidden, "FieldDeposits"));
        Assert.Equal(MapSelectionInfo.FactionKey(field.FactionId), Field(hidden, "FieldFaction").ValueKey);
        Assert.Equal(Inv(field.Position.X / 1000f, "0.0") + ", " + Inv(field.Position.Y / 1000f, "0.0"), Field(hidden, "FieldCoords").ValueText);

        SetSectorVisibility(world, field.Position, SectorVisibility.Explored);
        Assert.Null(OptionalField(MapSelectionInfo.BuildFieldInfo(world, field), "FieldDeposits"));

        SetSectorVisibility(world, field.Position, SectorVisibility.Visible);
        MapSelectionInfo shown = MapSelectionInfo.BuildFieldInfo(world, field);
        MapInfoField deposits = Field(shown, "FieldDeposits");
        Assert.True(deposits.ValueKey.Length > 0 || deposits.ValueText == field.DepositsHint);
    }

    [Fact]
    public void Tunnel_RequiresBothEndpointsVisible()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        TunnelPair tunnel = world.TunnelCandidates[0];
        SetSectorVisibility(world, tunnel.A, SectorVisibility.Unknown);
        SetSectorVisibility(world, tunnel.B, SectorVisibility.Unknown);
        Assert.Null(MapSelectionInfo.BuildTunnelInfo(world, tunnel));

        SetSectorVisibility(world, tunnel.A, SectorVisibility.Visible);
        Assert.Null(MapSelectionInfo.BuildTunnelInfo(world, tunnel));

        SetSectorVisibility(world, tunnel.B, SectorVisibility.Visible);
        MapSelectionInfo? info = MapSelectionInfo.BuildTunnelInfo(world, tunnel);
        Assert.NotNull(info);
        Assert.Equal(MapSelectionKind.Tunnel, info!.Kind);
        Assert.Equal(tunnel.Id.ToString(), info.TitleArg);
        Assert.Equal(tunnel.Id.ToString(), Field(info, "FieldId").ValueText);
        MapInfoField a = Field(info, "FieldTunnelA");
        Assert.Equal(" #" + tunnel.AId + " (" + Inv(tunnel.A.X / 1000f, "0.0") + ", " + Inv(tunnel.A.Y / 1000f, "0.0") + ")", a.ValueSuffix);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "UnitKm", a.UnitKey);
        Assert.StartsWith(MapSelectionInfo.KeyPrefix, a.ValueKey);
        MapInfoField b = Field(info, "FieldTunnelB");
        Assert.Equal(" #" + tunnel.BId, b.ValueSuffix.Substring(0, (" #" + tunnel.BId).Length));
    }

    [Fact]
    public void ControlShares_SumTo100_AndUseLargestRemainder()
    {
        var thirds = new SortedDictionary<int, float> { [0] = 1f / 3f, [1] = 1f / 3f, [2] = 1f / 3f };
        List<MapInfoControlShare> shares = MapSelectionInfo.BuildControlShares(thirds);
        Assert.Equal(100, shares.Sum(s => s.Percent));
        Assert.Equal(3, shares.Count);
        Assert.True(shares.Max(s => s.Percent) - shares.Min(s => s.Percent) <= 1);
        Assert.Equal(new[] { 34, 33, 33 }, shares.Select(s => s.Percent).ToArray());

        var half = new SortedDictionary<int, float> { [0] = 0.5f, [1] = 0.5f };
        List<MapInfoControlShare> two = MapSelectionInfo.BuildControlShares(half);
        Assert.Equal(new[] { 50, 50 }, two.Select(s => s.Percent).ToArray());
        Assert.Equal(new[] { 0, 1 }, two.Select(s => s.FactionId).ToArray());

        var single = new SortedDictionary<int, float> { [1] = 1f };
        Assert.Equal(100, MapSelectionInfo.BuildControlShares(single)[0].Percent);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "Faction1", MapSelectionInfo.BuildControlShares(single)[0].FactionKey);

        var tiny = new SortedDictionary<int, float> { [0] = 0.995f, [1] = 0.005f };
        List<MapInfoControlShare> rounding = MapSelectionInfo.BuildControlShares(tiny);
        Assert.Equal(100, rounding.Sum(s => s.Percent));

        Assert.Empty(MapSelectionInfo.BuildControlShares(new SortedDictionary<int, float>()));
        Assert.Empty(MapSelectionInfo.BuildControlShares(null));
        Assert.Empty(MapSelectionInfo.BuildControlShares(new SortedDictionary<int, float> { [0] = 0f }));
        Assert.Equal("[0:50%,1:50%]", MapSelectionInfo.FactionSummary(two));
    }

    [Fact]
    public void PlanetRuleMapping_CoversAllVanillaAssets()
    {
        string[] ruleIds = WorldRulesTable.PlanetRuleIds.Concat(WorldRulesTable.MoonRuleIds).Append(WorldRulesTable.StarRuleId).ToArray();
        foreach (string ruleId in ruleIds)
        {
            string file = MapSelectionInfo.PlanetSpriteFileForRuleId(ruleId);
            Assert.StartsWith("planet_", file);
            Assert.EndsWith(".png", file);
            string key = MapSelectionInfo.PlanetKeyForRuleId(ruleId);
            Assert.StartsWith(MapSelectionInfo.KeyPrefix + "Planet", key);
        }
        Assert.Equal("planet_gas_ringed.png", MapSelectionInfo.PlanetSpriteFileForRuleId("cosmoteer.planet_gas_ringed"));
        Assert.Equal("planet_sun.png", MapSelectionInfo.PlanetSpriteFileForRuleId("cosmoteer.planet_sun"));
        Assert.Equal("planet_mini_sun.png", MapSelectionInfo.PlanetSpriteFileForRuleId("cosmoteer.planet_mini_sun"));
        Assert.Equal("", MapSelectionInfo.PlanetSpriteFileForRuleId("cosmoteer.other"));
        Assert.Equal("", MapSelectionInfo.PlanetSpriteFileForRuleId(null));
        Assert.Equal("", MapSelectionInfo.PlanetSpriteFileForRuleId("cosmoteer.planet_../x"));
        Assert.Equal("", MapSelectionInfo.PlanetKeyForRuleId("cosmoteer.planet_unknown"));
        Assert.Equal(MapSelectionInfo.KeyPrefix + "PlanetTerra", MapSelectionInfo.PlanetKeyForRuleId("cosmoteer.planet_terra"));
    }

    [Fact]
    public void Builders_RejectNullArguments()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        Assert.Throws<ArgumentNullException>(() => MapSelectionInfo.BuildSectorInfo(null!, world.Sectors[0]));
        Assert.Throws<ArgumentNullException>(() => MapSelectionInfo.BuildSectorInfo(world, null!));
        Assert.Throws<ArgumentNullException>(() => MapSelectionInfo.BuildPointInfo(null!, world.StrategicPoints[0]));
        Assert.Throws<ArgumentNullException>(() => MapSelectionInfo.BuildBodyInfo(world, null!));
        Assert.Throws<ArgumentNullException>(() => MapSelectionInfo.BuildFieldInfo(null!, world.AsteroidFields[0]));
        Assert.Throws<ArgumentNullException>(() => MapSelectionInfo.BuildTunnelInfo(world, null!));
    }
}
