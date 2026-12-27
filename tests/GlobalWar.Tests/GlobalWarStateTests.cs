using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using GlobalWar;
using GlobalWar.Core.Strategy;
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
        Assert.Empty(GlobalWarStateRules.ValidateState(state));
        // Build a genuine v2 payload (schema 2, no strategy block) from the same world.
        JsonObject v2 = ToNode(state);
        v2["schemaVersion"] = 2;
        v2.Remove("strategy");
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v2.ToJsonString(), out int originalVersion);
        Assert.Equal(2, originalVersion);
        Assert.Equal(3, loaded.SchemaVersion);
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
        Assert.Equal(3, loaded.SchemaVersion);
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
            Assert.Contains("\"schemaVersion\": 3", json);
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
    public void Production_Migrations_SchemaV3ContainsV1AndV2Steps()
    {
        Assert.Equal(3, GlobalWarStateCodec.CurrentSchemaVersion);
        Assert.True(GlobalWarStateMigrations.Steps.ContainsKey(1));
        Assert.True(GlobalWarStateMigrations.Steps.ContainsKey(2));

        JsonObject v1 = ToNode(NewMain());
        v1["schemaVersion"] = 1;
        v1.Remove("world");
        v1.Remove("worldSpawned");
        v1.Remove("strategy");
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v1.ToJsonString(), out int originalVersion);
        Assert.Equal(1, originalVersion);
        Assert.Equal(3, loaded.SchemaVersion);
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
        // Old saves could contain pairs referencing removed units: load drops only those.
        string valid = "F" + a.ToString() + ":F" + b.ToString();
        root["strategy"]!["pendingPairs"] = new JsonArray("F" + a.ToString() + ":F999999", "F" + a.ToString() + ":C888888", valid);
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(root.ToJsonString());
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
}
