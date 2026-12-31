using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using GlobalWar;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Radar;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Territory;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class Iteration016Tests
{
    private const ulong Seed = 20261227UL;
    private const float Radius = 425_000f;

    private static WorldModel MinimalWorld()
    {
        return new WorldModel { Seed = Seed, RadiusMeters = Radius, PlayerFactionId = 0, HomeSpawn = new WorldVector2(0f, 0f) };
    }

    private static StrategyState NewState()
    {
        return new StrategyState
        {
            Version = 1,
            Seed = Seed,
            Factions = FactionState.CreateInitial(),
            Tuning = new StrategyTuning(),
            War = new WarState()
        };
    }

    private static StrategyTickContext Context()
    {
        return new StrategyTickContext { World = MinimalWorld() };
    }

    private static StationRecord AddStation(StrategyState state, int id, int faction, WorldVector2 pos)
    {
        var station = new StationRecord
        {
            Id = id,
            FactionId = faction,
            Position = pos,
            RadiusMeters = 800f,
            Health = 1f,
            Defense = 1f,
            DestroyedAtTick = 0
        };
        state.Stations.Add(station);
        state.Stations.Sort((a, b) => a.Id.CompareTo(b.Id));
        return station;
    }

    private static FleetRecord AddFleet(StrategyState state, int id, int faction, FleetKind kind, WorldVector2 pos, int homeStationId, int ships = 1)
    {
        var fleet = new FleetRecord
        {
            Id = id,
            FactionId = faction,
            Kind = kind,
            Position = pos,
            PatrolCenter = pos,
            HomeStationId = homeStationId,
            State = FleetState.Patrol
        };
        for (int i = 0; i < ships; i++)
        {
            fleet.Ships.Add(new ShipRecord
            {
                Id = 100000 + id * 100 + i,
                BlueprintId = "Falconet",
                Role = ShipRole.Combat,
                FactionId = faction,
                Class = ShipClass.Large,
                Position = pos,
                HealthFraction = 1f,
                Supplies = 100f,
                Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal),
                IsPinned = false
            });
        }
        state.Fleets.Add(fleet);
        state.Fleets.Sort((a, b) => a.Id.CompareTo(b.Id));
        return fleet;
    }

    private static GlobalWarSaveState NewMain()
    {
        return GlobalWarStateRules.CreateNew(123456789UL, GlobalWarDifficulty.NormalPlus, 425_000f, GlobalWarPlayMode.Main);
    }

    // ---------- T47: empty world must not capitulate on mother-ship penalties ----------

    [Fact]
    public void War_EmptyWorld_WithMotherShipLosses_DoesNotCapitulate()
    {
        StrategyState state = NewState();
        state.Tuning.MinCapitulationTick = 10;
        state.Tuning.CapitulationHoldTicks = 5;
        state.War.MotherShipsLostA = 5;
        state.War.MotherShipsLostB = 5;
        state.Tick = 60000;

        StrategySim.Tick(state, Context());

        Assert.Equal(-1, state.War.WinnerFactionId);
        Assert.False(state.War.CoalitionACapitulated);
        Assert.False(state.War.CoalitionBCapitulated);
        Assert.Equal(0, state.War.ControlBelowTicksA);
        Assert.Equal(0, state.War.ControlBelowTicksB);
        Assert.Equal(0f, WarSystem.ControlShare(state, 0));
        Assert.Empty(state.Events);
    }

    // ---------- T52: zero resettlement share emits no fake events ----------

    [Fact]
    public void Territory_ZeroResettlementShare_NoFakeResettleEvents()
    {
        StrategyState state = NewState();
        state.Tuning.ResettlementMinorShare = 0f;
        state.Tuning.FullControlResettleTicks = 3;
        var sector = new SectorState { Q = 0, R = 0, OwnerFactionId = 0, ControlA = 100f, ControlB = 0f };
        state.Sectors.Add(sector);
        WorldModel world = MinimalWorld();

        for (long tick = 1; tick <= 20; tick++)
        {
            TerritoryState.Tick(state, world, tick);
        }

        Assert.Equal(0, state.War!.Stats!.SectorResettles);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.SectorResettled);
        Assert.True(sector.FullControlTicks < state.Tuning.FullControlResettleTicks);
        Assert.Equal(100f, sector.ControlA, 3);
    }

    // ---------- T17: dynamic hostility in map descriptions ----------

    [Fact]
    public void MapDescriptions_DynamicHostility_ByFactionAndCapitulation()
    {
        Assert.Equal(FactionRelation.Own, MapDescriptions.Relation(0, 0));
        Assert.Equal(FactionRelation.Other, MapDescriptions.Relation(0, 1));
        Assert.Equal(FactionRelation.Other, MapDescriptions.Relation(0, 2));
        Assert.Equal(FactionRelation.Neutral, MapDescriptions.Relation(0, -1));
        Assert.Equal(FactionRelation.Neutral, MapDescriptions.Relation(0, 3));
        Assert.Equal(FactionRelation.Neutral, MapDescriptions.Relation(0, 4));
        Assert.Equal(FactionRelation.Neutral, MapDescriptions.Relation(0, 5));

        var capitulated = new StrategyState { Version = 1, Seed = Seed, War = new WarState { CoalitionBCapitulated = true, WinnerFactionId = 0 } };
        Assert.Equal(FactionRelation.Neutral, MapDescriptions.Relation(0, 1, capitulated));
        Assert.Equal(FactionRelation.Other, MapDescriptions.Relation(0, 2, capitulated));
        Assert.Equal(FactionRelation.Own, MapDescriptions.Relation(0, 0, capitulated));
    }

    [Fact]
    public void MapSelectionPoint_ForeignStation_NeutralAndCapitulationNeutral()
    {
        WorldModel world = WorldGenerator.Generate(Seed, Radius);
        HexSectorState sector = world.Sectors.First(s => s.StrategicPointIds.Count > 0);
        sector.PlayerVisibility = SectorVisibility.Visible;
        StrategicPoint point = world.StrategicPoints.First(p => sector.StrategicPointIds.Contains(p.Id));
        var strategy = new StrategyState { Version = 1, Seed = Seed, War = new WarState() };
        var station = new StationRecord { Id = 1, StrategicPointId = point.Id, FactionId = 3, Health = 1f, Defense = 1f };
        strategy.Stations.Add(station);

        MapSelectionInfo? trader = MapSelectionInfo.BuildPointInfo(world, point, strategy);
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescPointNeutral", trader!.Description.Key);

        station.FactionId = 2;
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescPointEnemy", MapSelectionInfo.BuildPointInfo(world, point, strategy)!.Description.Key);

        station.FactionId = 1;
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescPointEnemy", MapSelectionInfo.BuildPointInfo(world, point, strategy)!.Description.Key);

        strategy.War.CoalitionBCapitulated = true;
        strategy.War.WinnerFactionId = 0;
        Assert.Equal(MapSelectionInfo.KeyPrefix + "DescPointNeutral", MapSelectionInfo.BuildPointInfo(world, point, strategy)!.Description.Key);
    }

    // ---------- T69: control shares always sum to 100 ----------

    [Fact]
    public void ControlShares_TrickyFloats_AlwaysSum100()
    {
        var sets = new[]
        {
            new SortedDictionary<int, float> { [0] = 1f / 3f, [1] = 1f / 3f, [2] = 1f / 3f },
            new SortedDictionary<int, float> { [0] = 1f / 7f, [1] = 1f / 7f, [2] = 1f / 7f, [3] = 1f / 7f, [4] = 1f / 7f, [5] = 1f / 7f },
            new SortedDictionary<int, float> { [0] = 33.333332f, [1] = 33.333332f, [2] = 33.333332f, [3] = 0.000004f },
            new SortedDictionary<int, float> { [0] = 0.1f, [1] = 0.2f, [2] = 0.3f, [3] = 0.4f },
            new SortedDictionary<int, float> { [0] = 99.9999f, [1] = 0.0001f },
            new SortedDictionary<int, float> { [0] = 1f, [1] = 1f, [2] = 1f, [3] = 1f, [4] = 1f, [5] = 1f },
            new SortedDictionary<int, float> { [0] = float.NaN, [1] = 10f, [2] = 0f, [3] = 10f }
        };
        foreach (SortedDictionary<int, float> set in sets)
        {
            List<MapInfoControlShare> shares = MapSelectionInfo.BuildControlShares(set);
            Assert.NotEmpty(shares);
            Assert.Equal(100, shares.Sum(s => s.Percent));
            Assert.All(shares, s => Assert.True(s.Percent >= 0 && s.Percent <= 100));
        }
    }

    // ---------- T24: pending pair keys are parsed canonically ----------

    [Fact]
    public void PendingPairs_RejectNonCanonicalUnitKeys()
    {
        StrategyState state = NewState();
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(10_000f, 0f), 1);
        state.PendingPairs = new List<string> { "F+1:F1" };

        StrategySim.Tick(state, Context());

        Assert.DoesNotContain("F+1:F1", state.PendingPairs);
    }

    // ---------- T28: non-finite coordinates are contained ----------

    [Fact]
    public void MoveToward_NonFiniteTarget_DoesNotPoisonPosition()
    {
        StrategyState state = NewState();
        AddStation(state, 1, 0, new WorldVector2(0f, 0f));
        FleetRecord fleet = AddFleet(state, 1, 0, FleetKind.Large, new WorldVector2(10_000f, 0f), 1);
        fleet.State = FleetState.EnRoute;
        fleet.TargetPosition = new WorldVector2(float.NaN, 0f);

        StrategySim.Tick(state, Context());

        Assert.True(float.IsFinite(fleet.Position.X));
        Assert.True(float.IsFinite(fleet.Position.Y));
    }

    [Fact]
    public void ClampToDisk_NonFinite_ReturnsOrigin()
    {
        WorldVector2 clamped = StrategyInitializer.ClampToDisk(new WorldVector2(float.NaN, 5f), 1000f);
        Assert.Equal(0f, clamped.X);
        Assert.Equal(0f, clamped.Y);
        WorldVector2 inf = StrategyInitializer.ClampToDisk(new WorldVector2(0f, float.PositiveInfinity), 1000f);
        Assert.Equal(0f, inf.X);
        Assert.Equal(0f, inf.Y);
    }

    // ---------- T27: planner duplicate winner is input-order independent ----------

    [Fact]
    public void Planner_DuplicateWinner_IndependentOfInputOrder()
    {
        var first = new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(100f, 0f), ShipCount = 1 };
        var second = new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(20_000f, 0f), ShipCount = 5 };
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };

        MaterializationPlan a = MaterializationPlanner.Plan(new[] { first, second }, Array.Empty<long>(), anchors, 100, 30_000f, 35_000f);
        MaterializationPlan b = MaterializationPlanner.Plan(new[] { second, first }, Array.Empty<long>(), anchors, 100, 30_000f, 35_000f);

        Assert.Equal(a.ToMaterialize.Select(r => (r.Kind, r.Id, r.ShipCount)), b.ToMaterialize.Select(r => (r.Kind, r.Id, r.ShipCount)));
        Assert.Equal(a.ToDematerialize.Select(r => (r.Kind, r.Id, r.ShipCount)), b.ToDematerialize.Select(r => (r.Kind, r.Id, r.ShipCount)));
        Assert.Equal(a.PinnedShipsBefore, b.PinnedShipsBefore);
        PlannerRecord chosen = a.ToMaterialize.Single(r => r.Id == 1);
        Assert.Equal(1, chosen.ShipCount);
    }

    // ---------- T29: prune protection and CoalitionA priority ----------

    [Fact]
    public void PruneRules_OnlyPinnedAndPendingProtected_CoalitionAPriorityLast()
    {
        Assert.True(StrategyRuntimeRules.IsProtectedFromPrune(true, false, false));
        Assert.True(StrategyRuntimeRules.IsProtectedFromPrune(false, true, false));
        Assert.False(StrategyRuntimeRules.IsProtectedFromPrune(false, false, false));
        Assert.False(StrategyRuntimeRules.IsProtectedFromPrune(false, false, true));
        Assert.True(StrategyRuntimeRules.IsProtectedFromPrune(true, true, true));

        // Non-priority is pruned before CoalitionA even if CoalitionA is farther.
        Assert.True(StrategyRuntimeRules.ComparePruneCandidates(true, 900_000f, 1, false, 0f, 2) > 0);
        // Same priority: farther first, then key.
        Assert.True(StrategyRuntimeRules.ComparePruneCandidates(false, 200f, 1, false, 100f, 2) < 0);
        Assert.True(StrategyRuntimeRules.ComparePruneCandidates(false, 100f, 1, false, 100f, 2) < 0);
        Assert.True(StrategyRuntimeRules.ComparePruneCandidates(true, 100f, 1, true, 200f, 2) > 0);
    }

    // ---------- T71: delta sequence must advance base ----------

    [Fact]
    public void ValidateDelta_SeqNotAboveBaseSeq_InvalidPayload()
    {
        Assert.Equal(StrategyRejectReason.InvalidPayload,
            StrategyAuthority.ValidateDelta(new StrategyDelta { Seq = 5, BaseSeq = 5, Tick = 1 }, 4)!.Reason);
        Assert.Equal(StrategyRejectReason.InvalidPayload,
            StrategyAuthority.ValidateDelta(new StrategyDelta { Seq = 4, BaseSeq = 5, Tick = 1 }, 4)!.Reason);
        StrategyDelta ok = new StrategyDelta { Seq = 6, BaseSeq = 5, Tick = 1 };
        Assert.Null(StrategyAuthority.ValidateDelta(ok, 5));
        Assert.Equal(StrategyRejectReason.StaleSeq,
            StrategyAuthority.ValidateDelta(new StrategyDelta { Seq = 6, BaseSeq = 5, Tick = 1 }, 6)!.Reason);
    }

    // ---------- T42/T39/T37: radar core guards ----------

    [Fact]
    public void RadarView_Rewind_FreezesCurrentSnapshot()
    {
        var tuning = new RadarTuning();
        var contact = new RadarContact
        {
            HasSnapshotPosition = true,
            SnapshotTime = 100f,
            SnapshotWorldX = 500f,
            SnapshotWorldY = 200f,
            SnapshotVelocityX = 10f,
            SnapshotVelocityY = 0f,
            PrevSnapshotTime = 90f,
            PrevSnapshotWorldX = 100f,
            PrevSnapshotWorldY = 100f,
            PrevSnapshotVelocityX = 1f,
            PrevSnapshotVelocityY = 0f
        };

        Assert.True(RadarView.ContactWorldPosition(contact, 50.0, tuning, out float x, out float y));
        Assert.Equal(500f, x);
        Assert.Equal(200f, y);
        Assert.True(RadarView.ContactWorldPosition(contact, double.NaN, tuning, out x, out y));
        Assert.Equal(500f, x);
        Assert.Equal(200f, y);
    }

    [Fact]
    public void BeamCrossed_FullTurn_AlwaysTrue()
    {
        Assert.True(RadarSystem.BeamCrossed(0f, 360f, 123f));
        Assert.True(RadarSystem.BeamCrossed(10f, 400f, 200f));
        Assert.True(RadarSystem.BeamCrossed(350f, 10f, 0f));
        Assert.True(RadarSystem.BeamCrossed(10f, 20f, 15f));
        Assert.False(RadarSystem.BeamCrossed(10f, 20f, 25f));
    }

    [Fact]
    public void RadarStep_NonFiniteTime_KeepsContactFieldsFinite()
    {
        // 017: public Step path with NaN/Infinity time (T37 no longer uses reflection into Snapshot).
        var tuning = new RadarTuning();
        var sys = new RadarSystem(tuning);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = new RadarEntity
        {
            Key = "own", Kind = RadarTargetKind.Ship, FactionId = 0, Position = new WorldVector2(0f, 0f),
            HeadingRadians = 0f, Velocity = new WorldVector2(0f, 0f), Signal = 0.57f, ClassName = "Ship",
            PartCount = 100, ShipCount = 1, RadarBlocks = 1, Mode = RadarMode.Cone, Active = true,
            IsAlive = true, IsObserverOwn = true
        };
        var enemy = new RadarEntity
        {
            Key = "enemy", Kind = RadarTargetKind.Ship, FactionId = 1, Position = new WorldVector2(5000f, 0f),
            HeadingRadians = 0f, Velocity = new WorldVector2(0f, 0f), Signal = 0.57f, ClassName = "Ship",
            PartCount = 100, ShipCount = 1, RadarBlocks = 0, Mode = RadarMode.Cone, Active = true,
            IsAlive = true
        };
        var entities = new System.Collections.Generic.List<RadarEntity> { own, enemy };
        double time = 0.0;
        for (int i = 0; i < 130; i++)
        {
            time += 0.1;
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = tuning });
        }
        Assert.True(obs.Contacts.TryGetValue("enemy", out RadarContact? c));
        Assert.True(c!.HasSnapshotPosition);
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity })
        {
            sys.Step(obs, new RadarStepContext { Time = bad, Dt = 0.1f, Entities = entities, Tuning = tuning });
            Assert.True(float.IsFinite(c.SnapshotTime));
            Assert.True(float.IsFinite(c.SnapshotWorldX) && float.IsFinite(c.SnapshotWorldY));
            Assert.True(float.IsFinite(c.SnapshotVelocityX) && float.IsFinite(c.SnapshotVelocityY));
            Assert.True(float.IsFinite(c.BearingDegrees) && float.IsFinite(c.RangeMeters));
            Assert.True(float.IsFinite(c.Progress) && float.IsFinite(c.Quality));
        }
        time += 1.0;
        sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = tuning });
        Assert.True(float.IsFinite(c.Progress));
        Assert.True(float.IsFinite(c.BearingDegrees));
    }

    // ---------- T12/T45/T58: state validation and legacy normalization ----------

    [Fact]
    public void State_NonMainMoney_ValidatedAndLegacyNormalized()
    {
        GlobalWarSaveState observer = GlobalWarStateRules.CreateNew(123456789UL, GlobalWarDifficulty.NormalPlus, 425_000f, GlobalWarPlayMode.Observer);
        observer.Profile.Money = 50;
        Assert.Contains(GlobalWarStateRules.ValidateState(observer), e => e.Contains("profile.money must be 0"));

        GlobalWarSaveState main = NewMain();
        JsonObject v4 = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(main))!;
        ((JsonObject)v4["profile"]!)["money"] = 50;
        v4["playMode"] = "observer";
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(v4.ToJsonString()));

        JsonObject v3 = (JsonObject)v4.DeepClone();
        v3["schemaVersion"] = 3;
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v3.ToJsonString(), out int original);
        Assert.Equal(3, original);
        Assert.Equal(GlobalWarPlayMode.Observer, loaded.PlayMode);
        Assert.Equal(0, loaded.Profile.Money);
    }

    [Fact]
    public void State_SectorOwner_OnlyCoalitionsOrNeutral_AndMatchesControl()
    {
        GlobalWarSaveState state = NewMain();
        SectorState sector = state.Strategy!.Sectors[0];
        sector.OwnerFactionId = 2;
        Assert.Contains(GlobalWarStateRules.ValidateState(state), e => e.Contains("invalid ownerFactionId 2"));

        sector.OwnerFactionId = 1;
        sector.ControlA = 100f;
        sector.ControlB = 0f;
        Assert.Contains(GlobalWarStateRules.ValidateState(state), e => e.Contains("owner does not match control"));
    }

    [Fact]
    public void State_StateBytesVersionAboveMax_Rejected()
    {
        GlobalWarSaveState state = NewMain();
        state.Strategy!.Fleets[0].Ships[0].StateBytesVersion = StrategyConstants.MaxStateBytesVersion + 1;
        Assert.Contains(GlobalWarStateRules.ValidateState(state), e => e.Contains("invalid stateBytesVersion"));
    }

    [Fact]
    public void State_V4DevShowMoney_NormalizedOnLoad()
    {
        GlobalWarSaveState dev = GlobalWarStateRules.CreateNew(123456789UL, GlobalWarDifficulty.NormalPlus, 425_000f, GlobalWarPlayMode.DevShow);
        JsonObject v4 = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(dev))!;
        // Real v4 payload: schema 4 without the 7.6 pendingGrace/pendingBreaks fields.
        v4["schemaVersion"] = 4;
        JsonObject strategyNode = (JsonObject)v4["strategy"]!;
        strategyNode.Remove("pendingGrace");
        strategyNode.Remove("pendingBreaks");
        ((JsonObject)v4["profile"]!)["money"] = 50;
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v4.ToJsonString(), out int original);
        Assert.Equal(4, original);
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(GlobalWarPlayMode.DevShow, loaded.PlayMode);
        Assert.Equal(0, loaded.Profile.Money);

        // T12 preserved for v4 Observer: non-zero money is corrupt (still rejected, not normalized).
        JsonObject observer = (JsonObject)v4.DeepClone();
        observer["playMode"] = "observer";
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(observer.ToJsonString()));
    }

    // ---------- T22: visibility sight radius guard ----------

    [Fact]
    public void HexSectors_NonFiniteOrNegativeSightRadius_Throws()
    {
        WorldModel world = WorldGenerator.Generate(Seed, Radius);
        Assert.Throws<ArgumentOutOfRangeException>(() => HexSectors.UpdatePlayerVisibility(world, new WorldVector2(0f, 0f), float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => HexSectors.UpdatePlayerVisibility(world, new WorldVector2(0f, 0f), -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => HexSectors.UpdatePlayerVisibility(world, new[] { new WorldVector2(0f, 0f) }, float.PositiveInfinity));
    }

    // ---------- T46: player action position is validated before any mutation ----------

    [Fact]
    public void RecordPlayerAction_NonFiniteOrOutsidePosition_ThrowsBeforeMutation()
    {
        StrategyState state = NewState();
        WorldModel world = MinimalWorld();
        float before = state.Factions!.Reputation[FactionModel.CoalitionB];
        Assert.Throws<ArgumentOutOfRangeException>(() => StrategySim.RecordPlayerAction(
            state, world, PlayerActionKind.AttackedFaction, FactionModel.CoalitionB, new WorldVector2(float.NaN, 0f), 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => StrategySim.RecordPlayerAction(
            state, world, PlayerActionKind.AttackedFaction, FactionModel.CoalitionB, new WorldVector2(10_000_000f, 0f), 1));
        Assert.Equal(before, state.Factions.Reputation[FactionModel.CoalitionB]);
        Assert.Empty(state.Events);
    }

    // ---------- T54: events/news carry the explicit tick argument ----------

    [Fact]
    public void AddEventAtAndNewsAt_UseExplicitTick()
    {
        StrategyState state = NewState();
        state.Tick = 5000;
        StrategySim.AddEventAt(state, 1234, StrategyEventKind.StationCaptured, 0, 1, new WorldVector2(100f, 0f), "t");
        WarSystem.AddNewsAt(state, 1234, WarNewsKind.StationCaptured, 0, 1, new WorldVector2(100f, 0f), "t");
        Assert.Equal(1234, state.Events.Last().Tick);
        Assert.Equal(1234, state.War!.News.Last().Tick);
    }

    // ---------- T13: migrated config is persisted by LoadOrCreate ----------

    [Fact]
    public void Config_LoadOrCreate_PersistsMigratedConfig_LoadStillThrowsOnMissing()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw016_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            var legacy = new GlobalWarConfig { ConfigVersion = 1, Boost = new BoostTuning { AiBoostEnabled = false } };
            File.WriteAllText(path, GlobalWarConfigIO.Serialize(legacy));
            var logs = new List<string>();

            GlobalWarConfig migrated = GlobalWarConfigIO.LoadOrCreate(path, logs.Add);

            Assert.Equal(GlobalWarConfigIO.CurrentConfigVersion, migrated.ConfigVersion);
            Assert.True(migrated.Boost.AiBoostEnabled);
            Assert.Contains(logs, l => l.Contains("CONFIG migrated", StringComparison.Ordinal));
            GlobalWarConfig reread = GlobalWarConfigIO.Load(path);
            Assert.Equal(GlobalWarConfigIO.CurrentConfigVersion, reread.ConfigVersion);
            Assert.True(reread.Boost.AiBoostEnabled);
            Assert.Throws<FileNotFoundException>(() => GlobalWarConfigIO.Load(Path.Combine(dir, "missing.json")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
