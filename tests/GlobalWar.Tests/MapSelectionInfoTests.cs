using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class MapSelectionInfoTests
{
    private const ulong Seed = 424242UL;

    private static void SetSectorVisibility(WorldModel world, WorldVector2 pos, SectorVisibility visibility)
    {
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        HexSectorState? sector = HexSectors.FindSector(world, HexSectors.WorldToHex(pos, hexRadius), includeUnknown: true);
        Assert.NotNull(sector);
        sector!.PlayerVisibility = visibility;
    }

    [Fact]
    public void FactionKey_MapsAllFourFactions()
    {
        Assert.Equal("GlobalWar/WarMap/Faction0", MapSelectionInfo.FactionKey(0));
        Assert.Equal("GlobalWar/WarMap/Faction1", MapSelectionInfo.FactionKey(1));
        Assert.Equal("GlobalWar/WarMap/Faction2", MapSelectionInfo.FactionKey(2));
        Assert.Equal("GlobalWar/WarMap/Faction3", MapSelectionInfo.FactionKey(3));
        Assert.Equal("GlobalWar/WarMap/Faction4", MapSelectionInfo.FactionKey(4));
        Assert.Equal("GlobalWar/WarMap/Faction5", MapSelectionInfo.FactionKey(5));
        Assert.Equal("GlobalWar/WarMap/FactionNeutral", MapSelectionInfo.FactionKey(-1));
        Assert.Equal("GlobalWar/WarMap/FactionNeutral", MapSelectionInfo.FactionKey(99));
    }

    [Fact]
    public void Sector_Unknown_ReturnsNull()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        HexSectorState unknown = world.Sectors.First(s => s.PlayerVisibility == SectorVisibility.Unknown);
        Assert.Null(MapSelectionInfo.BuildSectorInfo(world, unknown));
    }

    [Fact]
    public void Sector_Explored_ShowsOnlyStatusAndDescription()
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
        Assert.Empty(info.Control);
        Assert.Empty(info.Points);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescSectorExplored", info.Description.Key);
        Assert.Equal(new[] { sector.Q.ToString(), sector.R.ToString() }, info.Description.Args);
        Assert.Equal("", info.Description.SecondKey);
    }

    [Fact]
    public void Sector_VisibleWithPoints_ShowsControlPointsAndDescription()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        HexSectorState sector = world.Sectors.First(s => s.StrategicPointIds.Count > 1);
        sector.PlayerVisibility = SectorVisibility.Visible;
        MapSelectionInfo? info = MapSelectionInfo.BuildSectorInfo(world, sector);
        Assert.NotNull(info);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "StatusVisible", info!.StatusKey);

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

        string expectedKey = HexSectors.Classify(sector) == SectorClass.Contested
            ? MapSelectionInfo.KeyPrefix + "DescSectorContested"
            : MapSelectionInfo.KeyPrefix + "DescSectorControlled";
        Assert.Equal(expectedKey, info.Description.Key);
        Assert.Equal(sector.Q.ToString(), info.Description.Args[0]);
        Assert.Equal(sector.R.ToString(), info.Description.Args[1]);
        Assert.StartsWith("@GlobalWar/WarMap/Faction", info.Description.Args[2]);
        Assert.Equal(info.Points.Count.ToString(), info.Description.Args[4]);

        string summary = info.DebugSummary();
        Assert.Contains("kind=Sector", summary);
        Assert.Contains("points=[", summary);
        Assert.Contains("control=[", summary);
        Assert.Contains("desc=", summary);
    }

    [Fact]
    public void Sector_VisibleWithoutControl_DescribesNeutralWithoutFakeControl()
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
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescSectorNeutral", info.Description.Key);
        Assert.Equal(new[] { sector.Q.ToString(), sector.R.ToString(), "0" }, info.Description.Args);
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
    public void Point_Visible_MatchesModelWithoutOldRadarSentence()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        StrategicPoint point = world.StrategicPoints.First(p => p.Kind == StrategicPointKind.RadarTower);
        SetSectorVisibility(world, point.Position, SectorVisibility.Visible);
        world.PlayerFactionId = point.FactionId;

        MapSelectionInfo? info = MapSelectionInfo.BuildPointInfo(world, point);
        Assert.NotNull(info);
        Assert.Equal(MapSelectionKind.Point, info!.Kind);
        Assert.Equal(point.Id, info.Id);
        Assert.Equal(MapSelectionInfo.KindKey(point.Kind), info.TitleKey);
        Assert.Equal("", info.TitleArg);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescPointOwn", info.Description.Key);
        Assert.Equal("@GlobalWar/WarMap/" + KindName(point.Kind), info.Description.Args[0]);
        Assert.Equal(point.IsKeyPoint ? "@GlobalWar/WarMap/DescKeyPointSuffix" : "", info.Description.Args[1]);
        Assert.Equal("", info.Description.SecondKey);
        Assert.Contains("desc=GlobalWar/WarMap/DescPointOwn", info.DebugSummary());
    }

    private static string KindName(StrategicPointKind kind)
    {
        string key = MapSelectionInfo.KindKey(kind);
        return key.Substring(MapSelectionInfo.KeyPrefix.Length);
    }

    [Fact]
    public void Point_Relation_OwnOtherNeutral()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        StrategicPoint point = world.StrategicPoints.First(p => p.Kind == StrategicPointKind.Base);
        SetSectorVisibility(world, point.Position, SectorVisibility.Visible);

        world.PlayerFactionId = 0;
        point.FactionId = 0;
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescPointOwn", MapSelectionInfo.BuildPointInfo(world, point)!.Description.Key);
        point.FactionId = 1;
        MapSelectionInfo other = MapSelectionInfo.BuildPointInfo(world, point)!;
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescPointEnemy", other.Description.Key);
        Assert.Equal("@GlobalWar/WarMap/Faction1", other.Description.Args[1]);
        point.FactionId = -1;
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescPointNeutral", MapSelectionInfo.BuildPointInfo(world, point)!.Description.Key);
    }

    [Fact]
    public void Point_HasNoLegacyRadarSentence()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        StrategicPoint point = world.StrategicPoints.First(p => p.Kind == StrategicPointKind.Deposit);
        SetSectorVisibility(world, point.Position, SectorVisibility.Visible);
        MapSelectionInfo? info = MapSelectionInfo.BuildPointInfo(world, point);
        Assert.NotNull(info);
        Assert.Equal("", info!.Description.SecondKey);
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
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescBody", info.Description.Key);
        Assert.Equal("@" + MapSelectionInfo.PlanetKeyForRuleId(planet.RuleId), info.Description.Args[0]);
        Assert.Equal("@GlobalWar/WarMap/BodyKindPlanet", info.Description.Args[1]);
        Assert.Equal(2, info.Description.Args.Length);

        CelestialBody moon = world.CelestialBodies.First(b => b.Kind == CelestialKind.Moon);
        MapSelectionInfo moonInfo = MapSelectionInfo.BuildBodyInfo(world, moon);
        Assert.Equal(MapSelectionInfo.BodyKindKey(CelestialKind.Moon), moonInfo.StatusKey);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescBodyMoon", moonInfo.Description.Key);
        CelestialBody parent = world.CelestialBodies.First(b => b.Id == moon.ParentBodyId!.Value);
        string parentKey = MapSelectionInfo.PlanetKeyForRuleId(parent.RuleId);
        Assert.Equal("@" + (parentKey.Length > 0 ? parentKey : MapSelectionInfo.KeyPrefix + "BodyTitle"), moonInfo.Description.Args[0]);
    }

    [Fact]
    public void Field_DepositsOnlyInVisibleSector()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        AsteroidFieldRecord field = world.AsteroidFields[0];
        SetSectorVisibility(world, field.Position, SectorVisibility.Unknown);
        MapSelectionInfo hidden = MapSelectionInfo.BuildFieldInfo(world, field);
        Assert.Equal(MapSelectionKind.Field, hidden.Kind);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "FieldTitle", hidden.TitleKey);
        Assert.Equal("", hidden.TitleArg);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescFieldHidden", hidden.Description.Key);
        Assert.Empty(hidden.Description.Args);

        SetSectorVisibility(world, field.Position, SectorVisibility.Explored);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescFieldHidden", MapSelectionInfo.BuildFieldInfo(world, field).Description.Key);

        SetSectorVisibility(world, field.Position, SectorVisibility.Visible);
        MapSelectionInfo shown = MapSelectionInfo.BuildFieldInfo(world, field);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescFieldVisible", shown.Description.Key);
        string expectedOre = MapSelectionInfo.OreKey(field.DepositsHint) ?? (MapSelectionInfo.KeyPrefix + "DescUnknownOre");
        Assert.Equal("@" + expectedOre, shown.Description.Args[0]);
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
        Assert.Equal(MapSelectionInfo.KeyPrefix + "TunnelTitle", info.TitleKey);
        Assert.Equal("", info.TitleArg);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescTunnel", info.Description.Key);
        StrategicPoint a = world.StrategicPoints.First(p => p.Id == tunnel.AId);
        StrategicPoint b = world.StrategicPoints.First(p => p.Id == tunnel.BId);
        Assert.Equal("@" + MapSelectionInfo.KindKey(a.Kind), info.Description.Args[0]);
        Assert.Equal("@" + MapSelectionInfo.KindKey(b.Kind), info.Description.Args[1]);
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
    public void Description_LeadingSharePicksHighestPercentAndFormatsKm()
    {
        var shares = new List<MapInfoControlShare>
        {
            new MapInfoControlShare { FactionId = 0, Percent = 40, FactionKey = MapSelectionInfo.KeyPrefix + "Faction0" },
            new MapInfoControlShare { FactionId = 1, Percent = 60, FactionKey = MapSelectionInfo.KeyPrefix + "Faction1" }
        };
        MapDescription description = MapDescriptions.ForSector(2, -1, SectorVisibility.Visible, SectorClass.Contested, shares, 3);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescSectorContested", description.Key);
        Assert.Equal("@GlobalWar/WarMap/Faction1", description.Args[2]);
        Assert.Equal("60", description.Args[3]);
        Assert.Equal("3", description.Args[4]);
        Assert.Equal("1.5", MapDescriptions.Km(1500f));
        Assert.Equal("60", MapDescriptions.Km(60_000f));
        Assert.Equal(FactionRelation.Own, MapDescriptions.Relation(0, 0));
        Assert.Equal(FactionRelation.Other, MapDescriptions.Relation(0, 1));
        Assert.Equal(FactionRelation.Neutral, MapDescriptions.Relation(0, -1));
        Assert.Equal(FactionRelation.Neutral, MapDescriptions.Relation(-1, -1));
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
    public void StrategyOverride_ShowsDynamicControlOwnerAndStationFaction()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        HexSectorState sector = world.Sectors.First(s => s.StrategicPointIds.Count > 0);
        sector.PlayerVisibility = SectorVisibility.Visible;
        StrategicPoint point = world.StrategicPoints.First(p => sector.StrategicPointIds.Contains(p.Id));
        var strategy = new StrategyState { Version = 1, Seed = Seed };
        strategy.Sectors.Add(new SectorState { Q = sector.Q, R = sector.R, OwnerFactionId = 1, ControlA = 40f, ControlB = 70f });
        StationRecord station = new StationRecord { Id = 1, StrategicPointId = point.Id, FactionId = 2, Health = 1f, Defense = 1f };
        strategy.Stations.Add(station);

        MapSelectionInfo? info = MapSelectionInfo.BuildSectorInfo(world, sector, strategy);
        Assert.NotNull(info);
        Assert.Equal(100, info!.Control.Sum(c => c.Percent));
        Assert.True(info.Control.First(c => c.FactionId == 1).Percent > info.Control.First(c => c.FactionId == 0).Percent);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescSectorControlled", info.Description.Key);
        MapInfoPointEntry entry = info.Points.First(p => p.Id == point.Id);
        Assert.Equal(2, entry.FactionId);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "Faction2", entry.FactionKey);

        MapSelectionInfo? pointInfo = MapSelectionInfo.BuildPointInfo(world, point, strategy);
        Assert.NotNull(pointInfo);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescPointEnemy", pointInfo!.Description.Key);
        Assert.Contains(pointInfo.Description.Args!, a => a.EndsWith(MapSelectionInfo.KeyPrefix + "Faction2", StringComparison.Ordinal));

        // Destroyed station: the point is neutral until rebuilt.
        station.DestroyedAtTick = 5;
        MapSelectionInfo? destroyed = MapSelectionInfo.BuildSectorInfo(world, sector, strategy);
        Assert.Equal(-1, destroyed!.Points.First(p => p.Id == point.Id).FactionId);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "FactionNeutral", destroyed.Points.First(p => p.Id == point.Id).FactionKey);
    }

    [Fact]
    public void StrategyOverride_NonCoalitionOwner_IsControlled()
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        HexSectorState sector = world.Sectors.First(s => s.StrategicPointIds.Count > 0);
        sector.PlayerVisibility = SectorVisibility.Visible;
        var strategy = new StrategyState { Version = 1, Seed = Seed };
        strategy.Sectors.Add(new SectorState { Q = sector.Q, R = sector.R, OwnerFactionId = 2, ControlA = 100f, ControlB = 0f });
        MapSelectionInfo? info = MapSelectionInfo.BuildSectorInfo(world, sector, strategy);
        Assert.NotNull(info);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescSectorControlled", info!.Description.Key);
        MapInfoControlShare share = Assert.Single(info.Control);
        Assert.Equal(2, share.FactionId);
        Assert.Equal(100, share.Percent);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ControlShares_NonCoalitionOwner(int owner)
    {
        WorldModel world = WorldGenerator.Generate(Seed, 425_000f);
        HexSectorState sector = world.Sectors.First(s => s.StrategicPointIds.Count > 0);
        sector.PlayerVisibility = SectorVisibility.Visible;
        var strategy = new StrategyState { Version = 1, Seed = Seed };
        strategy.Sectors.Add(new SectorState { Q = sector.Q, R = sector.R, OwnerFactionId = owner, ControlA = 60f, ControlB = 40f });
        MapSelectionInfo? info = MapSelectionInfo.BuildSectorInfo(world, sector, strategy);
        Assert.NotNull(info);
        MapInfoControlShare share = Assert.Single(info!.Control);
        Assert.Equal(owner, share.FactionId);
        Assert.Equal(1f, share.Fraction);
        Assert.Equal(100, share.Percent);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "Faction" + owner, share.FactionKey);
        Assert.Equal(100, info.Control.Sum(c => c.Percent));
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescSectorControlled", info.Description.Key);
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
