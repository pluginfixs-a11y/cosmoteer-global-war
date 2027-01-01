using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using GlobalWar;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Territory;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class GlobalWarStateTests
{
    private static GlobalWarSaveState NewMain() => GlobalWarStateRules.CreateNew(123456789UL, GlobalWarDifficulty.NormalPlus, 425_000f, GlobalWarPlayMode.Main);

    private static JsonObject ToNode(GlobalWarSaveState state) => (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(state))!;

    [Fact]
    public void CreateNew_Main_HasExpectedDefaults()
    {
        var state = NewMain();
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, state.SchemaVersion);
        Assert.NotNull(state.Strategy);
        Assert.Equal(123456789UL, state.Seed);
        Assert.Equal(GlobalWarDifficulty.NormalPlus, state.Difficulty);
        Assert.Equal(425_000f, state.WorldRadiusMeters);
        Assert.NotNull(state.World);
        Assert.Equal(123456789UL, state.World!.Seed);
        Assert.Equal(425_000f, state.World.RadiusMeters);
        Assert.False(state.WorldSpawned);
        Assert.Equal(GlobalWarPlayMode.Main, state.PlayMode);
        Assert.NotNull(state.Profile);
        Assert.Equal(0, state.Profile.Owner);
        Assert.Equal(100_000, state.Profile.Money);
        Assert.Equal(0, state.Profile.Reputation);
        Assert.Equal(1, state.Profile.ShipSlots);
        Assert.Equal(1, state.Profile.FleetSlots);
        Assert.Empty(GlobalWarStateRules.ValidateState(state));
    }

    [Fact]
    public void WorldSizeDefaultsAndPresets_MatchOwnerDecision()
    {
        Assert.Equal(425_000f, GlobalWarStateRules.DefaultWorldRadiusMeters);
        Assert.Equal(new[] { 300_000f, 425_000f, 600_000f }, GlobalWarStateRules.WorldRadiusPresets);
        Assert.Empty(GlobalWarStateRules.ValidateRadius(100_000f));
        Assert.Empty(GlobalWarStateRules.ValidateRadius(2_000_000f));
        Assert.Empty(GlobalWarStateRules.ValidateRadius(4_000_000f));
        Assert.NotEmpty(GlobalWarStateRules.ValidateRadius(99_999f));
    }

    [Theory]
    [InlineData(GlobalWarPlayMode.Observer)]
    [InlineData(GlobalWarPlayMode.DevShow)]
    public void CreateNew_NonMainModes_HaveZeroMoney(GlobalWarPlayMode mode)
    {
        var state = GlobalWarStateRules.CreateNew(42UL, GlobalWarDifficulty.Hard, 4_000_000f, mode);
        Assert.Equal(0, state.Profile.Money);
        Assert.Equal(1, state.Profile.ShipSlots);
        Assert.Equal(1, state.Profile.FleetSlots);
        Assert.Empty(GlobalWarStateRules.ValidateState(state));
    }

    [Fact]
    public void CreateNew_InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentException>(() => GlobalWarStateRules.CreateNew(1UL, (GlobalWarDifficulty)99, 2_000_000f, GlobalWarPlayMode.Main));
        Assert.Throws<ArgumentException>(() => GlobalWarStateRules.CreateNew(1UL, GlobalWarDifficulty.NormalPlus, 2_000_000f, (GlobalWarPlayMode)99));
        Assert.Throws<ArgumentException>(() => GlobalWarStateRules.CreateNew(1UL, GlobalWarDifficulty.NormalPlus, 99_999f, GlobalWarPlayMode.Main));
        Assert.Throws<ArgumentException>(() => GlobalWarStateRules.CreateNew(1UL, GlobalWarDifficulty.NormalPlus, 100_000_008f, GlobalWarPlayMode.Main));
        Assert.Throws<ArgumentException>(() => GlobalWarStateRules.CreateNew(1UL, GlobalWarDifficulty.NormalPlus, float.NaN, GlobalWarPlayMode.Main));
        Assert.Throws<ArgumentException>(() => GlobalWarStateRules.CreateNew(1UL, GlobalWarDifficulty.NormalPlus, float.PositiveInfinity, GlobalWarPlayMode.Main));
    }

    [Fact]
    public void Codec_LoadsLegacyV2Save_WithSmallFieldCrossingTunnel()
    {
        var state = NewMain();
        WorldModel world = state.World!;
        TunnelPair tunnel = world.TunnelCandidates[0];
        float radius = 0.003f * world.RadiusMeters;
        WorldVector2 spot = default;
        bool found = false;
        for (int step = 1; step < 20 && !found; step++)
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
            if (ok)
            {
                spot = p;
                found = true;
            }
        }
        Assert.True(found);
        world.AsteroidFields.Add(new AsteroidFieldRecord
        {
            Id = 9001,
            Position = spot,
            RadiusMeters = radius,
            DepositsHint = "copper",
            FactionId = -1
        });
        state.WorldSpawned = true;
        // 8.1 (schema v6): the test adds a field after strategy init, so backfill its deposit.
        DepositRules.EnsureDeposits(state.Strategy!, world, state.Strategy!.Tuning);
        Assert.Empty(GlobalWarStateRules.ValidateState(state));
        // Build a genuine v2 payload (schema 2, no strategy block) from the same world.
        JsonObject v2 = ToNode(state);
        v2["schemaVersion"] = 2;
        v2.Remove("strategy");
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v2.ToJsonString(), out int originalVersion);
        Assert.Equal(2, originalVersion);
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.NotNull(loaded.Strategy);
        Assert.True(loaded.WorldSpawned);
        Assert.Contains(loaded.World!.AsteroidFields, f => f.Id == 9001 && f.RadiusMeters == radius);
    }

    [Fact]
    public void Codec_MigratesV2ToV3_PreservesWorldAndWorldSpawned()
    {
        var state = NewMain();
        state.WorldSpawned = true;
        string originalWorldJson = WorldGenerator.CanonicalJson(state.World!);
        JsonObject v2 = ToNode(state);
        v2["schemaVersion"] = 2;
        v2.Remove("strategy");
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v2.ToJsonString(), out int originalVersion);
        Assert.Equal(2, originalVersion);
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.True(loaded.WorldSpawned);
        Assert.Equal(originalWorldJson, WorldGenerator.CanonicalJson(loaded.World!));
        Assert.NotNull(loaded.Strategy);
        Assert.Equal(state.Seed, loaded.Strategy!.Seed);
        Assert.Equal(StrategyInitializer.LargeFleetsPerSide, loaded.Strategy.Fleets.Count(f => f.FactionId == 0 && f.Kind == FleetKind.Large));
    }

    [Fact]
    public void ValidateStrategy_RejectsNullNegativeAndOutOfDisk()
    {
        var state = NewMain();
        StrategyState strategy = state.Strategy!;
        var errors = new List<string>();
        strategy.Fleets[0].Position = new WorldVector2(1_000_000f, 0f);
        GlobalWarStateRules.ValidateStrategy(strategy, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("outside 0.9R"));

        errors.Clear();
        strategy.Fleets[0].Position = new WorldVector2(0f, 0f);
        strategy.Convoys[0].Ships[0].Supplies = float.NaN;
        GlobalWarStateRules.ValidateStrategy(strategy, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("negative supplies"));

        errors.Clear();
        strategy.Convoys[0].Ships[0].Supplies = 1f;
        strategy.Stations[0].Health = -1f;
        GlobalWarStateRules.ValidateStrategy(strategy, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("health invalid"));

        // Review 018: capture threshold above 0.85 leaves no margin after a capture (instant re-capture loop).
        errors.Clear();
        strategy.Stations[0].Health = 1f;
        strategy.Tuning.StationCaptureHealth = 0.9f;
        GlobalWarStateRules.ValidateStrategy(strategy, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("stationCaptureHealth"));
        errors.Clear();
        strategy.Tuning.StationCaptureHealth = 0.85f;
        GlobalWarStateRules.ValidateStrategy(strategy, state.Seed, state.World!, errors);
        Assert.DoesNotContain(errors, e => e.Contains("stationCaptureHealth"));

        JsonObject nullStrategy = ToNode(NewMain());
        nullStrategy["strategy"] = null;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(nullStrategy.ToJsonString()));
    }

    [Fact]
    public void Codec_Roundtrip_PreservesAllFields_ForEveryPlayMode()
    {
        foreach (GlobalWarPlayMode mode in new[] { GlobalWarPlayMode.Main, GlobalWarPlayMode.Observer, GlobalWarPlayMode.DevShow })
        {
            var state = GlobalWarStateRules.CreateNew(ulong.MaxValue - 5, GlobalWarDifficulty.Hard, 3_000_000f, mode);
            state.Profile.Owner = 2;
            state.Profile.Money = mode == GlobalWarPlayMode.Main ? 777 : 0;
            state.Profile.Reputation = -15;
            state.Profile.ShipSlots = 3;
            state.Profile.FleetSlots = 4;

            string json = GlobalWarStateCodec.Serialize(state);
            Assert.Contains("\"schemaVersion\": " + GlobalWarStateCodec.CurrentSchemaVersion, json);
            Assert.Contains("\"world\":", json);
            Assert.Contains("\"strategy\":", json);
            Assert.Contains("\"difficulty\": \"hard\"", json);
            Assert.Contains("\"playMode\": \"" + mode.ToString().Substring(0, 1).ToLowerInvariant() + mode.ToString().Substring(1) + "\"", json);

            var loaded = GlobalWarStateCodec.Deserialize(json);
            Assert.Equal(state.SchemaVersion, loaded.SchemaVersion);
            Assert.Equal(state.Seed, loaded.Seed);
            Assert.Equal(state.Difficulty, loaded.Difficulty);
            Assert.Equal(state.WorldRadiusMeters, loaded.WorldRadiusMeters);
            Assert.Equal(state.PlayMode, loaded.PlayMode);
            Assert.Equal(state.Profile.Owner, loaded.Profile.Owner);
            Assert.Equal(state.Profile.Money, loaded.Profile.Money);
            Assert.Equal(state.Profile.Reputation, loaded.Profile.Reputation);
            Assert.Equal(state.Profile.ShipSlots, loaded.Profile.ShipSlots);
            Assert.Equal(state.Profile.FleetSlots, loaded.Profile.FleetSlots);
            Assert.NotNull(loaded.Strategy);
            Assert.Equal(StrategyHash.Compute(state.Strategy!), StrategyHash.Compute(loaded.Strategy!));
        }
    }

    [Fact]
    public void Deserialize_RejectsUnsupportedSchemaVersions()
    {
        foreach (int badVersion in new[] { 0, -1 })
        {
            JsonObject root = ToNode(NewMain());
            root["schemaVersion"] = badVersion;
            Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(root.ToJsonString()));
        }
        JsonObject future = ToNode(NewMain());
        future["schemaVersion"] = 99;
        var ex = Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(future.ToJsonString()));
        Assert.Contains("newer than supported", ex.Message);
    }

    [Fact]
    public void Deserialize_RejectsMissingAndBrokenFields()
    {
        JsonObject noVersion = ToNode(NewMain());
        noVersion.Remove("schemaVersion");
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(noVersion.ToJsonString()));

        JsonObject noSeed = ToNode(NewMain());
        noSeed.Remove("seed");
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(noSeed.ToJsonString()));

        JsonObject noProfile = ToNode(NewMain());
        noProfile["profile"] = null;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(noProfile.ToJsonString()));

        JsonObject noMoney = ToNode(NewMain());
        ((JsonObject)noMoney["profile"]!).Remove("money");
        var ex = Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(noMoney.ToJsonString()));
        Assert.Contains("profile.money", ex.Message);

        JsonObject badDifficulty = ToNode(NewMain());
        badDifficulty["difficulty"] = "insane";
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(badDifficulty.ToJsonString()));

        JsonObject numericDifficulty = ToNode(NewMain());
        numericDifficulty["difficulty"] = 1;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(numericDifficulty.ToJsonString()));

        JsonObject badPlayMode = ToNode(NewMain());
        badPlayMode["playMode"] = "sandbox";
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(badPlayMode.ToJsonString()));

        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize("not json"));
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize("[1,2,3]"));
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(""));
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(null));
    }

    [Fact]
    public void Deserialize_RejectsInvalidProfileAndRadius()
    {
        JsonObject negativeMoney = ToNode(NewMain());
        ((JsonObject)negativeMoney["profile"]!)["money"] = -1;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(negativeMoney.ToJsonString()));

        JsonObject negativeSlots = ToNode(NewMain());
        ((JsonObject)negativeSlots["profile"]!)["shipSlots"] = -1;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(negativeSlots.ToJsonString()));

        JsonObject smallRadius = ToNode(NewMain());
        smallRadius["worldRadiusMeters"] = 50_000f;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(smallRadius.ToJsonString()));

        JsonObject negativeOwner = ToNode(NewMain());
        ((JsonObject)negativeOwner["profile"]!)["owner"] = -2;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(negativeOwner.ToJsonString()));
    }

    [Fact]
    public void Serialize_InvalidState_Throws()
    {
        var state = NewMain();
        state.Profile.Money = -1;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Serialize(state));
    }

    [Theory]
    [InlineData(99_999f, false)]
    [InlineData(100_000f, true)]
    [InlineData(100_000.1f, true)]
    [InlineData(2_000_000f, true)]
    [InlineData(100_000_000f, true)]
    [InlineData(100_000_008f, false)]
    [InlineData(float.NaN, false)]
    [InlineData(float.PositiveInfinity, false)]
    [InlineData(float.NegativeInfinity, false)]
    public void ValidateRadius_Bounds(float radius, bool valid)
    {
        Assert.Equal(valid, GlobalWarStateRules.ValidateRadius(radius).Count == 0);
    }

    [Fact]
    public void Migrator_MigratesSyntheticChain_1_To_3()
    {
        JsonObject root = ToNode(NewMain());
        var steps = new Dictionary<int, Action<JsonObject>>
        {
            [1] = obj => obj["addedField"] = 42,
            [2] = obj =>
            {
                obj["renamedField"] = obj["addedField"]!.DeepClone();
                obj.Remove("addedField");
            }
        };

        GlobalWarStateMigrator.Migrate(root, 1, 3, steps);

        Assert.Equal(3, (int)root["schemaVersion"]!);
        Assert.Equal(42, (int)root["renamedField"]!);
        Assert.False(root.ContainsKey("addedField"));
    }

    [Fact]
    public void Migrator_MissingStep_Throws()
    {
        JsonObject root = ToNode(NewMain());
        var steps = new Dictionary<int, Action<JsonObject>>();
        var ex = Assert.Throws<InvalidDataException>(() => GlobalWarStateMigrator.Migrate(root, 1, 2, steps));
        Assert.Contains("No state migration", ex.Message);
        Assert.Throws<InvalidDataException>(() => GlobalWarStateMigrator.Migrate(root, 0, 1, steps));
        Assert.Throws<ArgumentOutOfRangeException>(() => GlobalWarStateMigrator.Migrate(root, 2, 1, steps));
    }

    [Fact]
    public void Production_Migrations_CurrentSchemaHasAllSteps()
    {
        Assert.True(GlobalWarStateCodec.CurrentSchemaVersion >= 5);
        for (int version = 1; version < GlobalWarStateCodec.CurrentSchemaVersion; version++)
        {
            Assert.True(GlobalWarStateMigrations.Steps.ContainsKey(version), "missing migration step " + version + "->" + (version + 1));
        }

        JsonObject v1 = ToNode(NewMain());
        v1["schemaVersion"] = 1;
        v1.Remove("world");
        v1.Remove("worldSpawned");
        v1.Remove("strategy");
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v1.ToJsonString(), out int originalVersion);
        Assert.Equal(1, originalVersion);
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(123456789UL, loaded.Seed);
        Assert.Equal(425_000f, loaded.WorldRadiusMeters);
        Assert.NotNull(loaded.World);
        Assert.Equal(123456789UL, loaded.World!.Seed);
        Assert.Equal(425_000f, loaded.World.RadiusMeters);
        Assert.False(loaded.WorldSpawned);
        Assert.NotNull(loaded.Strategy);
        Assert.Equal(123456789UL, loaded.Strategy!.Seed);
        Assert.Equal(100_000, loaded.Profile.Money);
    }

    [Fact]
    public void ShipRecord_DefaultCrewIsMinusOne_AndValidatorAllowsOnlyThatNegative()
    {
        Assert.Equal(-1, new ShipRecord().Crew);
        var state = NewMain();
        ShipRecord ship = state.Strategy!.Fleets[0].Ships[0];
        ship.Crew = -1;
        string json = GlobalWarStateCodec.Serialize(state);
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(json);
        Assert.Equal(-1, loaded.Strategy!.Fleets[0].Ships[0].Crew);
        Assert.Empty(GlobalWarStateRules.ValidateState(loaded));
        ship.Crew = -2;
        Assert.Contains(GlobalWarStateRules.ValidateState(state), e => e.Contains("negative crew"));
        Assert.True(StrategyRuntimeRules.RoundtripMatches(1f, 10, 1f, -1));
        Assert.True(StrategyRuntimeRules.RoundtripMatches(1f, 10, 1f, 10));
        Assert.False(StrategyRuntimeRules.RoundtripMatches(1f, 10, 1f, 9));
        Assert.True(StrategyRuntimeRules.RoundtripMatches(1f, 0, 1f, 0));
    }

    [Fact]
    public void ValidateForMultiplayer_AllowsOnlyMainInMultiplayer()
    {
        Assert.Empty(GlobalWarStateRules.ValidateForMultiplayer(GlobalWarPlayMode.Main, true));
        Assert.NotEmpty(GlobalWarStateRules.ValidateForMultiplayer(GlobalWarPlayMode.Observer, true));
        Assert.NotEmpty(GlobalWarStateRules.ValidateForMultiplayer(GlobalWarPlayMode.DevShow, true));
        Assert.Empty(GlobalWarStateRules.ValidateForMultiplayer(GlobalWarPlayMode.Observer, false));
        Assert.Empty(GlobalWarStateRules.ValidateForMultiplayer(GlobalWarPlayMode.DevShow, false));
        Assert.NotEmpty(GlobalWarStateRules.ValidateForMultiplayer((GlobalWarPlayMode)99, false));
    }

    [Fact]
    public void IntegrityHash_IsStable_AndSensitiveToStaticWorldFields()
    {
        var state = NewMain();
        int baseline = GlobalWarStateCodec.IntegrityHash(state);
        Assert.Equal(baseline, GlobalWarStateCodec.IntegrityHash(GlobalWarStateCodec.Deserialize(GlobalWarStateCodec.Serialize(state))));

        var mutations = new List<Action<GlobalWarSaveState>>
        {
            s => s.Seed = s.Seed + 1,
            s => s.Difficulty = GlobalWarDifficulty.Easy,
            s => s.WorldRadiusMeters = 4_000_000f,
            s => s.PlayMode = GlobalWarPlayMode.Observer,
            s => s.WorldSpawned = true,
            s => s.World!.Seed = s.World.Seed + 1,
            s => s.Strategy!.Tick = s.Strategy.Tick + 1,
            s => s.Strategy!.Fleets[0].Position = new WorldVector2(s.Strategy.Fleets[0].Position.X + 10f, s.Strategy.Fleets[0].Position.Y)
        };
        foreach (Action<GlobalWarSaveState> mutate in mutations)
        {
            var copy = GlobalWarStateCodec.Deserialize(GlobalWarStateCodec.Serialize(state));
            mutate(copy);
            Assert.NotEqual(baseline, GlobalWarStateCodec.IntegrityHash(copy));
        }
    }

    [Fact]
    public void ValidateStrategy_RejectsBrokenPendingPairsEnumsCooldownsAndStateBytes()
    {
        var state = NewMain();
        StrategyState s = state.Strategy!;
        var errors = new List<string>();
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Empty(errors);
        Assert.Empty(GlobalWarStateRules.ValidateState(GlobalWarStateCodec.Deserialize(GlobalWarStateCodec.Serialize(state))));

        int a = s.Fleets[0].Id;
        int b = s.Fleets[1].Id;
        s.PendingPairs.Clear();
        s.PendingPairs.Add("F" + a + ":F" + b);
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Empty(errors);

        s.PendingPairs.Clear();
        s.PendingPairs.Add("F" + b + ":F" + a);
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("units not ordered"));
        errors.Clear();

        s.PendingPairs.Clear();
        s.PendingPairs.Add("garbage");
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("bad format"));
        errors.Clear();

        s.PendingPairs.Clear();
        s.PendingPairs.Add("F" + a + ":F999999");
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("unknown unit F999999"));
        errors.Clear();

        s.PendingPairs.Clear();
        s.PendingPairs.Add("F" + a + ":F" + b);
        s.PendingPairs.Add("F" + a + ":F" + b);
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("duplicate"));
        errors.Clear();
        s.PendingPairs.Clear();

        s.Fleets[0].NextBattleTick = -1;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("negative nextBattleTick"));
        errors.Clear();
        s.Fleets[0].NextBattleTick = 0;

        s.Fleets[0].Kind = (FleetKind)99;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("invalid kind"));
        errors.Clear();
        s.Fleets[0].Kind = FleetKind.Small;

        s.Fleets[0].Ships[0].Role = (ShipRole)42;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("invalid role"));
        errors.Clear();
        s.Fleets[0].Ships[0].Role = ShipRole.Combat;

        ShipRecord ship = s.Fleets[0].Ships[0];
        ship.StateBytes = "not base64!";
        ship.StateBytesVersion = 2;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("not base64"));
        errors.Clear();

        ship.StateBytes = null;
        ship.StateBytesVersion = 0;
        ship.StateBytes = "AAAA";
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("stateBytes without version"));
        errors.Clear();

        // Materialized ships from old saves keep StateBytesVersion > 0 with StateBytes cleared: valid.
        ship.StateBytes = null;
        ship.StateBytesVersion = 2;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Empty(errors);

        ship.StateBytesVersion = 3;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("invalid stateBytesVersion"));
        errors.Clear();
        ship.StateBytesVersion = 0;

        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void Deserialize_PrunesPendingPairsWithUnknownUnits_ButKeepsValidOnes()
    {
        var state = NewMain();
        int a = state.Strategy!.Fleets[0].Id;
        int b = state.Strategy.Fleets[1].Id;
        JsonObject root = ToNode(state);
        // H5-10: only pre-v4 saves may carry pending pairs referencing removed units; load drops only those.
        root["schemaVersion"] = 3;
        string valid = "F" + a.ToString() + ":F" + b.ToString();
        root["strategy"]!["pendingPairs"] = new JsonArray("F" + a.ToString() + ":F999999", "F" + a.ToString() + ":C888888", valid);
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(root.ToJsonString(), out int legacyVersion);
        Assert.Equal(3, legacyVersion);
        Assert.Equal(new[] { valid }, loaded.Strategy!.PendingPairs.ToArray());

        // Malformed pairs are still rejected (only unknown units are pruned).
        JsonObject bad = ToNode(state);
        bad["strategy"]!["pendingPairs"] = new JsonArray("garbage");
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(bad.ToJsonString()));
    }

    [Fact]
    public void IntegrityHash_IgnoresLocalProfileMirror()
    {
        var state = NewMain();
        int baseline = GlobalWarStateCodec.IntegrityHash(state);
        var copy = GlobalWarStateCodec.Deserialize(GlobalWarStateCodec.Serialize(state));
        copy.Profile.Owner = 1;
        copy.Profile.Money = 999_999;
        copy.Profile.Reputation = 50;
        copy.Profile.ShipSlots = 4;
        copy.Profile.FleetSlots = 4;
        Assert.Equal(baseline, GlobalWarStateCodec.IntegrityHash(copy));
    }

    [Fact]
    public void Codec_MigratesV3ToV4_BackfillsFactionsWarSectorControl()
    {
        var state = NewMain();
        state.WorldSpawned = true;
        GlobalWarSaveState original = GlobalWarStateCodec.Deserialize(GlobalWarStateCodec.Serialize(state));
        StrategyState originalStrategy = original.Strategy!;
        int originalFleets = originalStrategy.Fleets.Count;
        int originalConvoys = originalStrategy.Convoys.Count;
        int originalStations = originalStrategy.Stations.Count;
        long originalLastEventId = originalStrategy.LastEventId;
        int originalEvents = originalStrategy.Events.Count;
        long originalTick = originalStrategy.Tick;

        JsonObject v3 = ToNode(state);
        v3["schemaVersion"] = 3;
        JsonObject strategy = (JsonObject)v3["strategy"]!;
        strategy["tick"] = 123;
        strategy.Remove("factions");
        strategy["war"] = null;
        strategy["tuning"] = null;
        foreach (JsonNode? node in (JsonArray)strategy["stations"]!)
        {
            ((JsonObject)node!)["defense"] = null;
            ((JsonObject)node!)["destroyedAtTick"] = null;
        }
        foreach (JsonNode? node in (JsonArray)strategy["fleets"]!)
        {
            ((JsonObject)node!)["targetStationId"] = null;
            ((JsonObject)node!)["huntPlayer"] = null;
            ((JsonObject)node!)["lastOrderTick"] = null;
        }
        int bogus = 0;
        foreach (JsonNode? node in (JsonArray)strategy["sectors"]!)
        {
            var sectorNode = (JsonObject)node!;
            sectorNode["controlA"] = null;
            sectorNode["controlB"] = null;
            sectorNode["fullControlTicks"] = null;
            sectorNode["ownerSinceTick"] = null;
            sectorNode["ownerFactionId"] = bogus++ % 2; // deliberately inconsistent with world control
        }

        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v3.ToJsonString(), out int originalVersion);

        Assert.Equal(3, originalVersion);
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        StrategyState s = loaded.Strategy!;
        Assert.Equal(0, originalTick);
        Assert.Equal(123L, s.Tick);
        Assert.Equal(originalFleets, s.Fleets.Count);
        Assert.Equal(originalConvoys, s.Convoys.Count);
        Assert.Equal(originalStations, s.Stations.Count);
        Assert.Equal(originalLastEventId, s.LastEventId);
        Assert.Equal(originalEvents, s.Events.Count);
        Assert.NotNull(s.Factions);
        Assert.Equal(6, s.Factions.Reputation.Count);
        foreach (FactionDefinition def in FactionModel.All)
        {
            Assert.Equal(0f, s.Factions.Reputation[def.Id]);
        }
        Assert.NotNull(s.Tuning);
        Assert.Equal(0.40f, s.Tuning.CapitulationControlShare);
        Assert.NotNull(s.War);
        Assert.Equal(-1, s.War.WinnerFactionId);
        Assert.Equal(0, s.War.Stats.Capitulations);
        Assert.All(s.Stations, st =>
        {
            Assert.Equal(1f, st.Defense);
            Assert.Equal(0, st.DestroyedAtTick);
        });
        Assert.All(s.Fleets, f =>
        {
            Assert.Equal(0, f.TargetStationId);
            Assert.False(f.HuntPlayer);
            Assert.Equal(0, f.LastOrderTick);
        });
        // Sector control is backfilled from world.ControlByFaction (TryGetValue, neutral points stay in the denominator)
        // and the owner is recomputed from control (not the stale v3 owner).
        var worldSectors = loaded.World!.Sectors.ToDictionary(w => (w.Q, w.R));
        foreach (SectorState sector in s.Sectors)
        {
            HexSectorState ws = worldSectors[(sector.Q, sector.R)];
            ws.ControlByFaction.TryGetValue(FactionModel.CoalitionA, out float a);
            ws.ControlByFaction.TryGetValue(FactionModel.CoalitionB, out float b);
            Assert.Equal(a * 100f, sector.ControlA, 3);
            Assert.Equal(b * 100f, sector.ControlB, 3);
            Assert.True(sector.ControlA + sector.ControlB <= 100.01f);
            Assert.Equal(TerritoryState.ComputeOwner(sector, s.Tuning.OwnerControlThreshold), sector.OwnerFactionId);
            Assert.Equal(0, sector.FullControlTicks);
            Assert.Equal(0, sector.OwnerSinceTick);
        }
        Assert.Empty(GlobalWarStateRules.ValidateState(loaded));
        Assert.Contains(loaded.Strategy!.Sectors, sec => sec.OwnerFactionId != -1);

        // A v3 payload with strategy=null is rejected explicitly.
        JsonObject missing = ToNode(state);
        missing["schemaVersion"] = 3;
        missing["strategy"] = null;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(missing.ToJsonString()));
    }

    [Fact]
    public void ValidateStrategy_RejectsBrokenStage6Fields()
    {
        var state = NewMain();
        StrategyState s = state.Strategy!;
        var errors = new List<string>();
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Empty(errors);

        SectorState sector = s.Sectors[0];
        int savedOwner = sector.OwnerFactionId;
        float savedA = sector.ControlA;
        float savedB = sector.ControlB;

        sector.ControlA = 150f;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("controlA invalid"));
        errors.Clear();
        sector.ControlA = 100f;
        sector.ControlB = 50f;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("control sum exceeds 100"));
        errors.Clear();
        sector.ControlA = savedA;
        sector.ControlB = savedB;
        sector.OwnerFactionId = savedOwner == 0 ? 1 : 0;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("owner does not match control"));
        errors.Clear();
        sector.OwnerFactionId = savedOwner;

        s.Factions.Reputation[0] = 200f;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("reputation[0] out of range"));
        errors.Clear();
        s.Factions.Reputation[99] = 0f;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("unknown faction 99"));
        errors.Clear();
        s.Factions.Reputation.Remove(99);
        s.Factions.Reputation[0] = 0f;

        WarState war = s.War;
        war.News.Add(new WarNews { Id = 2, Tick = 1, Kind = WarNewsKind.Battle, Summary = "a" });
        war.News.Add(new WarNews { Id = 1, Tick = 2, Kind = WarNewsKind.Battle, Summary = "b" });
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("news ids not strictly increasing"));
        errors.Clear();
        war.News.Clear();
        war.LastNewsId = 0;
        for (int i = 1; i <= WarState.NewsCapacity + 1; i++)
        {
            war.News.Add(new WarNews { Id = i, Tick = 1, Kind = WarNewsKind.Battle, Summary = "n" + i });
        }
        war.LastNewsId = WarState.NewsCapacity + 1;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("news exceeds capacity"));
        errors.Clear();
        war.News.Clear();
        war.LastNewsId = 0;
        war.LastBattleSummary = null;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("lastBattleSummary is null"));
        errors.Clear();
        war.LastBattleSummary = "";

        StationRecord station = s.Stations[0];
        station.Defense = 0f;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("defense invalid"));
        errors.Clear();
        station.Defense = 1f;
        station.DestroyedAtTick = 5;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("destroyed station has health"));
        errors.Clear();
        station.DestroyedAtTick = 0;

        FleetRecord fleet = s.Fleets[0];
        fleet.TargetStationId = 9_999_999;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("unknown targetStationId"));
        errors.Clear();
        fleet.TargetStationId = 0;
        fleet.LastOrderTick = -1;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("negative lastOrderTick"));
        errors.Clear();
        fleet.LastOrderTick = 0;

        s.Tuning.CapitulationHoldTicks = 0;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("capitulationHoldTicks"));
        errors.Clear();
        s.Tuning.CapitulationHoldTicks = 7200;
        s.Tuning.MinCapitulationTick = -1;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("minCapitulationTick"));
        errors.Clear();
        s.Tuning.MinCapitulationTick = 36000;
        s.Tuning.OwnerControlThreshold = 90f;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("ownerControlThreshold"));
        errors.Clear();
        s.Tuning.OwnerControlThreshold = 60f;

        if (s.Events.Count == 0)
        {
            StrategySim.AddEvent(s, StrategyEventKind.BattleResolved, 0, 1, default, "battle tick=1 winner=0 lostA=0 lostB=0");
        }
        {
            StrategyEvent ev = s.Events[^1];
            StrategyEventKind savedKind = ev.Kind;
            ev.Kind = (StrategyEventKind)99;
            GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
            Assert.Contains(errors, e => e.Contains("invalid kind"));
            errors.Clear();
            ev.Kind = savedKind;
        }
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateStrategy_RejectsPreviouslyUncheckedFields_AndRunsWithForeignErrors()
    {
        void Rejected(Action<GlobalWarSaveState> mutate, string fragment)
        {
            var st = NewMain();
            mutate(st);
            List<string> errs = GlobalWarStateRules.ValidateState(st);
            Assert.Contains(errs, e => e.Contains(fragment));
        }

        Rejected(st => st.Strategy!.Stations[0].Kind = (StrategicPointKind)99, "invalid kind");
        Rejected(st => st.Strategy!.Stations[0].RadiusMeters = 0f, "radiusMeters");
        Rejected(st => st.Strategy!.Stations[0].LastProductionTick = -1, "lastProductionTick");
        Rejected(st => st.Strategy!.Fleets[0].PatrolCenter = new WorldVector2(999_999f, 0f), "patrolCenter");
        Rejected(st => st.Strategy!.Sectors[0].LastBattleTick = -1, "lastBattleTick");
        Rejected(st => st.Strategy!.Fleets[0].Ships[0].RotationRadians = float.NaN, "rotation not finite");
        Rejected(st => st.Strategy!.Sectors.RemoveAt(0), "count does not match world");
        Rejected(st => st.Strategy!.Sectors[0].Q = 9999, "missing in world");
        Rejected(st =>
        {
            StrategySim.AddEvent(st.Strategy!, StrategyEventKind.ShipLost, 0, -1, new WorldVector2(0f, 0f), "x");
            st.Strategy!.Events[0].Summary = null;
        }, "null summary");
        Rejected(st =>
        {
            StrategySim.AddEvent(st.Strategy!, StrategyEventKind.ShipLost, 0, -1, new WorldVector2(2_000_000f, 0f), "x");
        }, "position outside world");

        // Foreign errors already in the list must not stop strategy validation (H5-4).
        var state = NewMain();
        state.Strategy!.Fleets[0].Kind = (FleetKind)99;
        var errors = new List<string> { "foreign error" };
        GlobalWarStateRules.ValidateStrategy(state.Strategy, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("invalid kind"));
    }

    [Fact]
    public void NormalizeStage6_NonFiniteWorldControl_BackfillsAsZero()
    {
        GlobalWarSaveState state = GlobalWarStateRules.CreateNew(424242UL, GlobalWarDifficulty.NormalPlus, 425_000f, GlobalWarPlayMode.Main);
        StrategyState strategy = state.Strategy!;
        WorldModel world = state.World!;
        HexSectorState ws = world.Sectors[0];
        ws.ControlByFaction[0] = float.NaN;
        ws.ControlByFaction[1] = float.PositiveInfinity;
        SectorState sector = strategy.Sectors.First(s => s.Q == ws.Q && s.R == ws.R);

        GlobalWarStateMigrations.NormalizeStage6(strategy, world);

        Assert.Equal(0f, sector.ControlA);
        Assert.Equal(0f, sector.ControlB);
        Assert.False(float.IsNaN(sector.ControlA));
        Assert.False(float.IsNaN(sector.ControlB));
        Assert.Equal(-1, sector.OwnerFactionId);
    }

    [Fact]
    public void Strategy_StationHealthAboveOne_Rejected_AndStationPendingPairValid()
    {
        GlobalWarSaveState state = NewMain();
        StrategyState strategy = state.Strategy!;
        StationRecord station = strategy.Stations[0];
        FleetRecord fleet = strategy.Fleets[0];
        station.Health = 1.5f;
        Assert.Contains(GlobalWarStateRules.ValidateState(state), e => e.Contains("health invalid"));
        station.Health = 1f;
        Assert.Empty(GlobalWarStateRules.ValidateState(state));

        // 7.5: S<id> is a valid pending-pair unit; canonical order keeps F before S.
        string pair = "F" + fleet.Id.ToString() + ":S" + station.Id.ToString();
        strategy.PendingPairs.Add(pair);
        strategy.PendingPairs.Sort(StringComparer.Ordinal);
        Assert.Empty(GlobalWarStateRules.ValidateState(state));
        string json = GlobalWarStateCodec.Serialize(state);
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(json);
        Assert.Contains(pair, loaded.Strategy!.PendingPairs);

        // Unknown station reference is pruned at load; the known S pair stays.
        strategy.PendingPairs.Add("F" + fleet.Id.ToString() + ":S999999");
        strategy.PendingPairs.Sort(StringComparer.Ordinal);
        Assert.Equal(1, GlobalWarStateRules.PruneUnknownPendingPairs(strategy));
        Assert.Contains(pair, strategy.PendingPairs);
        Assert.DoesNotContain(strategy.PendingPairs, p => p.Contains("S999999"));
    }

    [Fact]
    public void PendingPairs_DeadStationAndLeadingZero_RejectedAndPruned()
    {
        GlobalWarSaveState state = NewMain();
        StrategyState strategy = state.Strategy!;
        StationRecord station = strategy.Stations[0];
        FleetRecord fleet = strategy.Fleets[0];
        string canonical = "F" + fleet.Id.ToString() + ":S" + station.Id.ToString();

        // 7.5.1: a pending pair with a destroyed station is invalid and pruned.
        station.DestroyedAtTick = 1;
        station.Health = 0f;
        strategy.PendingPairs.Clear();
        strategy.PendingPairs.Add(canonical);
        var errors = new List<string>();
        GlobalWarStateRules.ValidateStrategy(strategy, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("unknown unit S" + station.Id.ToString()));
        Assert.Equal(1, GlobalWarStateRules.PruneUnknownPendingPairs(strategy));
        Assert.Empty(strategy.PendingPairs);

        // 7.5.1: non-canonical key (leading zero) is invalid and pruned.
        station.DestroyedAtTick = 0;
        station.Health = 1f;
        string nonCanonical = "F0" + fleet.Id.ToString() + ":S" + station.Id.ToString();
        strategy.PendingPairs.Clear();
        strategy.PendingPairs.Add(nonCanonical);
        errors.Clear();
        GlobalWarStateRules.ValidateStrategy(strategy, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("unknown unit F0" + fleet.Id.ToString()));
        Assert.Equal(1, GlobalWarStateRules.PruneUnknownPendingPairs(strategy));
        Assert.Empty(strategy.PendingPairs);
    }

    [Fact]
    public void Serialize_WrongSchemaVersion_ThrowsWithoutMutating()
    {
        GlobalWarSaveState state = NewMain();
        state.SchemaVersion = 3;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Serialize(state));
        Assert.Equal(3, state.SchemaVersion);
    }

    [Fact]
    public void Deserialize_LegacyDevShowWithMoney_ClearsCompanyMoneyToo()
    {
        // 036 (iceman-b1 major): T12 legacy/DevShow normalization must clear Strategy.Company.Money
        // as well, otherwise ValidateState rejects the save (company money must be 0 for non-Main).
        var state = GlobalWarStateRules.CreateNew(123456789UL, GlobalWarDifficulty.NormalPlus, 425_000f, GlobalWarPlayMode.DevShow);
        JsonObject root = ToNode(state);
        ((JsonObject)root["profile"]!)["money"] = 12345;
        ((JsonObject)root["strategy"]!["company"]!)["money"] = 12345;
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(root.ToJsonString());
        Assert.Equal(0, loaded.Profile.Money);
        Assert.Equal(0, loaded.Strategy!.Company!.Money);
        Assert.Empty(GlobalWarStateRules.ValidateState(loaded));
    }

    [Fact]
    public void Deserialize_ObserverV6WithCompanyMoney_StaysRejected()
    {
        // v6 Observer with non-zero company money is corrupt (not legacy): fail closed as before.
        var state = GlobalWarStateRules.CreateNew(123456789UL, GlobalWarDifficulty.NormalPlus, 425_000f, GlobalWarPlayMode.Observer);
        JsonObject root = ToNode(state);
        ((JsonObject)root["strategy"]!["company"]!)["money"] = 500;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(root.ToJsonString()));
    }
}
