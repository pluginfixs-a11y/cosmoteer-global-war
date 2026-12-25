using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GlobalWar.Core.World;

namespace GlobalWar;

public enum GlobalWarDifficulty
{
    Easy = 0,
    NormalPlus = 1,
    Hard = 2
}

public enum GlobalWarPlayMode
{
    Main = 0,
    Observer = 1,
    DevShow = 2
}

public sealed class GlobalWarProfile
{
    public int Owner { get; set; }
    public int Money { get; set; }
    public int Reputation { get; set; }
    public int ShipSlots { get; set; } = GlobalWarStateRules.DefaultShipSlots;
    public int FleetSlots { get; set; } = GlobalWarStateRules.DefaultFleetSlots;
}

public sealed class GlobalWarSaveState
{
    public int SchemaVersion { get; set; }
    public ulong Seed { get; set; }
    public GlobalWarDifficulty Difficulty { get; set; } = GlobalWarDifficulty.NormalPlus;
    public float WorldRadiusMeters { get; set; } = GlobalWarStateRules.DefaultWorldRadiusMeters;
    public GlobalWarPlayMode PlayMode { get; set; } = GlobalWarPlayMode.Main;
    public GlobalWarProfile Profile { get; set; } = new GlobalWarProfile();
    public WorldModel? World { get; set; }
    public bool WorldSpawned { get; set; }
}

public static class GlobalWarStateRules
{
    public const int DefaultStartingMoney = 100_000;
    public const int DefaultReputation = 0;
    public const int DefaultShipSlots = 1;
    public const int DefaultFleetSlots = 1;
    public const float MinWorldRadiusMeters = 100_000f;
    public const float MaxWorldRadiusMeters = 100_000_000f;
    public const float DefaultWorldRadiusMeters = 425_000f;

    public static readonly float[] WorldRadiusPresets = { 300_000f, 425_000f, 600_000f };

    public static GlobalWarSaveState CreateNew(ulong seed, GlobalWarDifficulty difficulty, float worldRadiusMeters, GlobalWarPlayMode playMode)
    {
        if (!Enum.IsDefined(typeof(GlobalWarDifficulty), difficulty))
        {
            throw new ArgumentException("Unknown difficulty: " + difficulty, nameof(difficulty));
        }
        if (!Enum.IsDefined(typeof(GlobalWarPlayMode), playMode))
        {
            throw new ArgumentException("Unknown play mode: " + playMode, nameof(playMode));
        }
        var radiusErrors = ValidateRadius(worldRadiusMeters);
        if (radiusErrors.Count > 0)
        {
            throw new ArgumentException("Invalid world radius: " + string.Join("; ", radiusErrors), nameof(worldRadiusMeters));
        }
        var state = new GlobalWarSaveState
        {
            SchemaVersion = GlobalWarStateCodec.CurrentSchemaVersion,
            Seed = seed,
            Difficulty = difficulty,
            WorldRadiusMeters = worldRadiusMeters,
            PlayMode = playMode,
            Profile = new GlobalWarProfile
            {
                Owner = 0,
                Money = playMode == GlobalWarPlayMode.Main ? DefaultStartingMoney : 0,
                Reputation = DefaultReputation,
                ShipSlots = DefaultShipSlots,
                FleetSlots = DefaultFleetSlots
            },
            World = WorldGenerator.Generate(seed, worldRadiusMeters),
            WorldSpawned = false
        };
        var errors = ValidateState(state);
        if (errors.Count > 0)
        {
            throw new ArgumentException("Invalid new game state: " + string.Join("; ", errors), nameof(state));
        }
        return state;
    }

    public static List<string> ValidateRadius(float radius)
    {
        var errors = new List<string>();
        if (float.IsNaN(radius) || float.IsInfinity(radius) || radius < MinWorldRadiusMeters || radius > MaxWorldRadiusMeters)
        {
            errors.Add("worldRadiusMeters must be a finite number >= " + MinWorldRadiusMeters + " and <= " + MaxWorldRadiusMeters);
        }
        return errors;
    }

    public static List<string> ValidateState(GlobalWarSaveState? state)
    {
        var errors = new List<string>();
        if (state == null)
        {
            errors.Add("state is null");
            return errors;
        }
        if (state.SchemaVersion != GlobalWarStateCodec.CurrentSchemaVersion)
        {
            errors.Add("schemaVersion must be " + GlobalWarStateCodec.CurrentSchemaVersion + ", got " + state.SchemaVersion);
        }
        if (!Enum.IsDefined(typeof(GlobalWarDifficulty), state.Difficulty))
        {
            errors.Add("difficulty is not a valid value: " + state.Difficulty);
        }
        if (!Enum.IsDefined(typeof(GlobalWarPlayMode), state.PlayMode))
        {
            errors.Add("playMode is not a valid value: " + state.PlayMode);
        }
        errors.AddRange(ValidateRadius(state.WorldRadiusMeters));
        if (state.World == null)
        {
            errors.Add("world is null");
        }
        else
        {
            if (state.World.Seed != state.Seed)
            {
                errors.Add("world.seed " + state.World.Seed + " does not match state.seed " + state.Seed);
            }
            if (MathF.Abs(state.World.RadiusMeters - state.WorldRadiusMeters) > MathF.Max(1f, state.WorldRadiusMeters * 1e-5f))
            {
                errors.Add("world.radiusMeters " + state.World.RadiusMeters + " does not match state.worldRadiusMeters " + state.WorldRadiusMeters);
            }
            foreach (string error in WorldGenerator.Validate(state.World, requireSectors: true, requireRadar: true))
            {
                errors.Add("world: " + error);
            }
        }
        if (state.Profile == null)
        {
            errors.Add("profile is null");
        }
        else
        {
            if (state.Profile.Owner < 0) errors.Add("profile.owner must be >= 0");
            if (state.Profile.Money < 0) errors.Add("profile.money must be >= 0");
            if (state.Profile.ShipSlots < 0) errors.Add("profile.shipSlots must be >= 0");
            if (state.Profile.FleetSlots < 0) errors.Add("profile.fleetSlots must be >= 0");
        }
        return errors;
    }

    public static List<string> ValidateForMultiplayer(GlobalWarPlayMode playMode, bool isMultiplayer)
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(typeof(GlobalWarPlayMode), playMode))
        {
            errors.Add("playMode is not a valid value: " + playMode);
        }
        else if (isMultiplayer && playMode != GlobalWarPlayMode.Main)
        {
            errors.Add("only main play mode is allowed in multiplayer");
        }
        return errors;
    }
}

public static class GlobalWarStateMigrator
{
    public const int FirstSchemaVersion = 1;

    public static void Migrate(JsonObject root, int fromVersion, int toVersion, IReadOnlyDictionary<int, Action<JsonObject>> steps)
    {
        if (root == null) throw new ArgumentNullException(nameof(root));
        if (steps == null) throw new ArgumentNullException(nameof(steps));
        if (fromVersion < FirstSchemaVersion)
        {
            throw new InvalidDataException("Unsupported schema version: " + fromVersion);
        }
        if (toVersion < fromVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(toVersion), "Target schema version " + toVersion + " is lower than current " + fromVersion);
        }
        for (int version = fromVersion; version < toVersion; version++)
        {
            if (!steps.TryGetValue(version, out Action<JsonObject>? step) || step == null)
            {
                throw new InvalidDataException("No state migration registered from schema version " + version + " to " + (version + 1));
            }
            step(root);
            root["schemaVersion"] = version + 1;
        }
    }
}

public static class GlobalWarStateMigrations
{
    public static readonly IReadOnlyDictionary<int, Action<JsonObject>> Steps = new Dictionary<int, Action<JsonObject>>
    {
        [1] = MigrateV1ToV2
    };

    private static void MigrateV1ToV2(JsonObject root)
    {
        if (!TryGetULong(root, "seed", out ulong seed))
        {
            throw new InvalidDataException("State JSON v1 migration missing integer 'seed'");
        }
        if (!TryGetFloat(root, "worldRadiusMeters", out float radius))
        {
            throw new InvalidDataException("State JSON v1 migration missing number 'worldRadiusMeters'");
        }
        WorldModel world = WorldGenerator.Generate(seed, radius);
        JsonNode? worldNode = JsonNode.Parse(WorldGenerator.CanonicalJson(world));
        root["world"] = worldNode;
        root["worldSpawned"] = false;
    }

    private static bool TryGetULong(JsonObject root, string name, out ulong value)
    {
        value = 0;
        if (!root.TryGetPropertyValue(name, out JsonNode? node) || node is not JsonValue jsonValue)
        {
            return false;
        }
        return jsonValue.TryGetValue(out value);
    }

    private static bool TryGetFloat(JsonObject root, string name, out float value)
    {
        value = 0f;
        if (!root.TryGetPropertyValue(name, out JsonNode? node) || node is not JsonValue jsonValue)
        {
            return false;
        }
        if (jsonValue.TryGetValue(out double d))
        {
            value = (float)d;
            return true;
        }
        if (jsonValue.TryGetValue(out float f))
        {
            value = f;
            return true;
        }
        return false;
    }
}

public static class GlobalWarStateCodec
{
    public const int CurrentSchemaVersion = 2;

    private static readonly string[] RequiredTopLevel = { "schemaVersion", "seed", "difficulty", "worldRadiusMeters", "playMode", "profile", "world", "worldSpawned" };
    private static readonly string[] RequiredProfile = { "owner", "money", "reputation", "shipSlots", "fleetSlots" };

    private static readonly JsonSerializerOptions JsonOptions = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }

    public static string Serialize(GlobalWarSaveState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        state.SchemaVersion = CurrentSchemaVersion;
        var errors = GlobalWarStateRules.ValidateState(state);
        if (errors.Count > 0)
        {
            throw new InvalidDataException("Invalid state: " + string.Join("; ", errors));
        }
        return JsonSerializer.Serialize(state, JsonOptions);
    }

    public static GlobalWarSaveState Deserialize(string? json)
    {
        return Deserialize(json, out _);
    }

    public static GlobalWarSaveState Deserialize(string? json, out int originalSchemaVersion)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("State JSON is empty");
        }
        JsonObject root = ParseObject(json);
        if (!TryGetInt(root, "schemaVersion", out int version))
        {
            throw new InvalidDataException("State JSON missing integer 'schemaVersion'");
        }
        originalSchemaVersion = version;
        if (version < GlobalWarStateMigrator.FirstSchemaVersion)
        {
            throw new InvalidDataException("Unsupported schema version: " + version);
        }
        if (version > CurrentSchemaVersion)
        {
            throw new InvalidDataException("State schema version " + version + " is newer than supported " + CurrentSchemaVersion);
        }
        bool migrated = version < CurrentSchemaVersion;
        if (migrated)
        {
            GlobalWarStateMigrator.Migrate(root, version, CurrentSchemaVersion, GlobalWarStateMigrations.Steps);
        }
        ValidateRequiredFields(root);
        GlobalWarSaveState? state;
        try
        {
            state = JsonSerializer.Deserialize<GlobalWarSaveState>(root.ToJsonString(), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("State JSON deserialize failed: " + ex.Message, ex);
        }
        if (state == null)
        {
            throw new InvalidDataException("State JSON deserialized to null");
        }
        var errors = GlobalWarStateRules.ValidateState(state);
        if (errors.Count > 0)
        {
            throw new InvalidDataException("Invalid state: " + string.Join("; ", errors));
        }
        return state;
    }

    public static int IntegrityHash(GlobalWarSaveState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        uint hash = 2166136261u;
        hash = Mix(hash, state.SchemaVersion);
        hash = Mix(hash, (int)(state.Seed & 0xFFFFFFFFUL));
        hash = Mix(hash, (int)(state.Seed >> 32));
        hash = Mix(hash, (int)state.Difficulty);
        hash = Mix(hash, BitConverter.SingleToInt32Bits(state.WorldRadiusMeters));
        hash = Mix(hash, (int)state.PlayMode);
        // Profile (money, owner, reputation, slots) is a per-player mirror of PlayerState and is already
        // covered by GameRoot.GetIntegrityHash; mixing it here desyncs peers with different wallets.
        hash = Mix(hash, state.World == null ? 0 : WorldGenerator.StaticHash(state.World));
        hash = Mix(hash, state.WorldSpawned ? 1 : 0);
        return unchecked((int)hash);
    }

    private static uint Mix(uint hash, int value)
    {
        return (hash ^ (uint)value) * 16777619u;
    }

    private static JsonObject ParseObject(string json)
    {
        try
        {
            JsonNode? node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
            if (node is not JsonObject obj)
            {
                throw new InvalidDataException("State JSON root must be an object");
            }
            return obj;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("State JSON is malformed: " + ex.Message, ex);
        }
    }

    private static bool TryGetInt(JsonObject root, string name, out int value)
    {
        value = 0;
        if (!root.TryGetPropertyValue(name, out JsonNode? node) || node is not JsonValue jsonValue)
        {
            return false;
        }
        return jsonValue.TryGetValue(out value);
    }

    private static void ValidateRequiredFields(JsonObject root)
    {
        var missing = new List<string>();
        foreach (string name in RequiredTopLevel)
        {
            if (!root.TryGetPropertyValue(name, out JsonNode? node) || node == null)
            {
                missing.Add(name);
            }
        }
        if (root.TryGetPropertyValue("profile", out JsonNode? profileNode) && profileNode is JsonObject profile)
        {
            foreach (string name in RequiredProfile)
            {
                if (!profile.TryGetPropertyValue(name, out JsonNode? node) || node == null)
                {
                    missing.Add("profile." + name);
                }
            }
        }
        else if (profileNode != null)
        {
            missing.Add("profile (must be an object)");
        }
        if (missing.Count > 0)
        {
            throw new InvalidDataException("State JSON missing required field(s): " + string.Join(", ", missing));
        }
    }
}
