using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GlobalWar.Core.Strategy;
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
    public StrategyState? Strategy { get; set; }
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
        WorldModel world = WorldGenerator.Generate(seed, worldRadiusMeters);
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
            World = world,
            WorldSpawned = false,
            Strategy = StrategyInitializer.Create(seed, worldRadiusMeters, world)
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
            foreach (string error in WorldGenerator.Validate(state.World, requireSectors: true))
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
        if (state.Strategy == null)
        {
            errors.Add("strategy is null");
        }
        else if (state.World != null)
        {
            ValidateStrategy(state.Strategy, state.Seed, state.World, errors);
        }
        return errors;
    }

    public static void ValidateStrategy(StrategyState strategy, ulong seed, WorldModel world, List<string> errors)
    {
        if (strategy.Version != 1) errors.Add("strategy.version must be 1, got " + strategy.Version);
        if (strategy.Seed != seed) errors.Add("strategy.seed does not match state.seed");
        if (strategy.Tick < 0) errors.Add("strategy.tick must be >= 0");
        if (strategy.Fleets == null) errors.Add("strategy.fleets is null");
        if (strategy.Convoys == null) errors.Add("strategy.convoys is null");
        if (strategy.Stations == null) errors.Add("strategy.stations is null");
        if (strategy.Sectors == null) errors.Add("strategy.sectors is null");
        if (strategy.Events == null) errors.Add("strategy.events is null");
        if (strategy.PendingPairs == null) errors.Add("strategy.pendingPairs is null");
        if (errors.Count > 0)
        {
            return;
        }
        float maxR = world.RadiusMeters * StrategyInitializer.MaxPositionFraction + 1f;
        var pointIds = new HashSet<int>();
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            pointIds.Add(world.StrategicPoints[i].Id);
        }
        var stationIds = new HashSet<int>();
        int maxStationId = 0;
        for (int i = 0; i < strategy.Stations.Count; i++)
        {
            StationRecord station = strategy.Stations[i];
            if (station == null) { errors.Add("strategy.stations[" + i + "] is null"); continue; }
            if (!stationIds.Add(station.Id)) errors.Add("strategy.stations duplicate id " + station.Id);
            if (station.Id > maxStationId) maxStationId = station.Id;
            if (i > 0 && strategy.Stations[i - 1] != null && strategy.Stations[i - 1].Id >= station.Id) errors.Add("strategy.stations not sorted by id at " + station.Id);
            if (station.StrategicPointId.HasValue && !pointIds.Contains(station.StrategicPointId.Value)) errors.Add("strategy.stations[" + station.Id + "] unknown strategicPointId " + station.StrategicPointId.Value);
            if (!FiniteNonNegative(station.Health)) errors.Add("strategy.stations[" + station.Id + "].health invalid");
            if (!ValidPosition(station.Position, maxR)) errors.Add("strategy.stations[" + station.Id + "] position outside 0.9R");
            if (station.Inventory == null) errors.Add("strategy.stations[" + station.Id + "].inventory is null");
            else if (!ValidCargo(station.Inventory)) errors.Add("strategy.stations[" + station.Id + "].inventory has negative/NaN");
        }
        var shipIds = new HashSet<int>();
        var fleetIds = new HashSet<int>();
        int maxFleetId = 0;
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            if (fleet == null) { errors.Add("strategy.fleets[" + i + "] is null"); continue; }
            if (!fleetIds.Add(fleet.Id)) errors.Add("strategy.fleets duplicate id " + fleet.Id);
            if (fleet.Id > maxFleetId) maxFleetId = fleet.Id;
            if (i > 0 && strategy.Fleets[i - 1] != null && strategy.Fleets[i - 1].Id >= fleet.Id) errors.Add("strategy.fleets not sorted by id at " + fleet.Id);
            if (!ValidPosition(fleet.Position, maxR)) errors.Add("strategy.fleets[" + fleet.Id + "] position outside 0.9R");
            if (fleet.TargetPosition.HasValue && !ValidPosition(fleet.TargetPosition.Value, maxR)) errors.Add("strategy.fleets[" + fleet.Id + "] target outside 0.9R");
            if (!stationIds.Contains(fleet.HomeStationId)) errors.Add("strategy.fleets[" + fleet.Id + "] unknown homeStationId " + fleet.HomeStationId);
            if (fleet.Ships == null) { errors.Add("strategy.fleets[" + fleet.Id + "].ships is null"); continue; }
            if (!Enum.IsDefined(typeof(FleetKind), fleet.Kind)) errors.Add("strategy.fleets[" + fleet.Id + "] invalid kind " + (int)fleet.Kind);
            if (!Enum.IsDefined(typeof(FleetState), fleet.State)) errors.Add("strategy.fleets[" + fleet.Id + "] invalid state " + (int)fleet.State);
            if (fleet.RetreatTicks < 0 || fleet.StateTicks < 0) errors.Add("strategy.fleets[" + fleet.Id + "] negative ticks");
            if (fleet.NextBattleTick < 0) errors.Add("strategy.fleets[" + fleet.Id + "] negative nextBattleTick");
            if (fleet.LastResupplyEventTick < 0) errors.Add("strategy.fleets[" + fleet.Id + "] negative lastResupplyEventTick");
            ValidateShips(fleet.Ships, "fleet " + fleet.Id, shipIds, errors, maxR);
        }
        var convoyIds = new HashSet<int>();
        var fieldIds = new HashSet<int>();
        int maxConvoyId = 0;
        for (int i = 0; i < world.AsteroidFields.Count; i++) fieldIds.Add(world.AsteroidFields[i].Id);
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            if (convoy == null) { errors.Add("strategy.convoys[" + i + "] is null"); continue; }
            if (!convoyIds.Add(convoy.Id)) errors.Add("strategy.convoys duplicate id " + convoy.Id);
            if (convoy.Id > maxConvoyId) maxConvoyId = convoy.Id;
            if (i > 0 && strategy.Convoys[i - 1] != null && strategy.Convoys[i - 1].Id >= convoy.Id) errors.Add("strategy.convoys not sorted by id at " + convoy.Id);
            if (!ValidPosition(convoy.Position, maxR)) errors.Add("strategy.convoys[" + convoy.Id + "] position outside 0.9R");
            if (!stationIds.Contains(convoy.FromStationId)) errors.Add("strategy.convoys[" + convoy.Id + "] unknown fromStationId " + convoy.FromStationId);
            if (!stationIds.Contains(convoy.ToStationId)) errors.Add("strategy.convoys[" + convoy.Id + "] unknown toStationId " + convoy.ToStationId);
            if (!Enum.IsDefined(typeof(ConvoyKind), convoy.Kind)) errors.Add("strategy.convoys[" + convoy.Id + "] invalid kind " + (int)convoy.Kind);
            if (!Enum.IsDefined(typeof(ConvoyState), convoy.State)) errors.Add("strategy.convoys[" + convoy.Id + "] invalid state " + (int)convoy.State);
            if (convoy.Kind == ConvoyKind.Mining && !fieldIds.Contains(convoy.FieldId)) errors.Add("strategy.convoys[" + convoy.Id + "] unknown fieldId " + convoy.FieldId);
            if (convoy.Ships == null) { errors.Add("strategy.convoys[" + convoy.Id + "].ships is null"); continue; }
            if (convoy.StateTicks < 0) errors.Add("strategy.convoys[" + convoy.Id + "] negative stateTicks");
            if (convoy.NextBattleTick < 0) errors.Add("strategy.convoys[" + convoy.Id + "] negative nextBattleTick");
            if (convoy.Cargo == null || !ValidCargo(convoy.Cargo)) errors.Add("strategy.convoys[" + convoy.Id + "].cargo has negative/NaN");
            ValidateShips(convoy.Ships, "convoy " + convoy.Id, shipIds, errors, maxR);
        }
        var seenPairs = new HashSet<string>(StringComparer.Ordinal);
        string? prevPair = null;
        for (int i = 0; i < strategy.PendingPairs.Count; i++)
        {
            string pair = strategy.PendingPairs[i] ?? "";
            if (pair.Length == 0) { errors.Add("strategy.pendingPairs[" + i + "] is empty"); continue; }
            if (!seenPairs.Add(pair)) errors.Add("strategy.pendingPairs duplicate " + pair);
            if (prevPair != null && string.CompareOrdinal(prevPair, pair) >= 0) errors.Add("strategy.pendingPairs not sorted at " + pair);
            prevPair = pair;
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1)
            {
                errors.Add("strategy.pendingPairs[" + i + "] bad format " + pair);
                continue;
            }
            string left = pair.Substring(0, colon);
            string right = pair.Substring(colon + 1);
            if (string.CompareOrdinal(left, right) >= 0) errors.Add("strategy.pendingPairs[" + i + "] units not ordered " + pair);
            if (!ValidPendingUnit(left, fleetIds, convoyIds)) errors.Add("strategy.pendingPairs[" + i + "] unknown unit " + left);
            if (!ValidPendingUnit(right, fleetIds, convoyIds)) errors.Add("strategy.pendingPairs[" + i + "] unknown unit " + right);
        }
        long prevEventId = long.MinValue;
        for (int i = 0; i < strategy.Events.Count; i++)
        {
            StrategyEvent ev = strategy.Events[i];
            if (ev == null) { errors.Add("strategy.events[" + i + "] is null"); continue; }
            if (ev.Tick < 0) errors.Add("strategy.events[" + ev.Id + "] negative tick");
            if (ev.Id <= 0 || ev.Id <= prevEventId) errors.Add("strategy.events not strictly increasing at " + ev.Id);
            if (strategy.LastEventId < ev.Id) errors.Add("strategy.lastEventId " + strategy.LastEventId + " < event id " + ev.Id);
            prevEventId = ev.Id;
        }
        if (strategy.Events.Count > StrategyConstants.EventCapacity)
        {
            errors.Add("strategy.events exceeds capacity");
        }
        for (int i = 0; i < strategy.Sectors.Count; i++)
        {
            SectorState sector = strategy.Sectors[i];
            if (sector == null) { errors.Add("strategy.sectors[" + i + "] is null"); continue; }
            if (sector.BattleCount < 0) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] negative battleCount");
            if (i > 0 && strategy.Sectors[i - 1] != null)
            {
                SectorState prev = strategy.Sectors[i - 1];
                int cmp = prev.Q != sector.Q ? prev.Q.CompareTo(sector.Q) : prev.R.CompareTo(sector.R);
                if (cmp >= 0) errors.Add("strategy.sectors not sorted at " + sector.Q + "," + sector.R);
            }
        }
        if (strategy.NextFleetId <= 0 || strategy.NextConvoyId <= 0 || strategy.NextStationId <= 0 || strategy.NextShipId <= 0)
        {
            errors.Add("strategy.next*Id must be positive");
        }
        int maxShipId = 0;
        foreach (int id in shipIds)
        {
            if (id > maxShipId) maxShipId = id;
        }
        if (strategy.NextFleetId <= maxFleetId) errors.Add("strategy.nextFleetId " + strategy.NextFleetId + " <= max fleet id " + maxFleetId);
        if (strategy.NextConvoyId <= maxConvoyId) errors.Add("strategy.nextConvoyId " + strategy.NextConvoyId + " <= max convoy id " + maxConvoyId);
        if (strategy.NextStationId <= maxStationId) errors.Add("strategy.nextStationId " + strategy.NextStationId + " <= max station id " + maxStationId);
        if (strategy.NextShipId <= maxShipId) errors.Add("strategy.nextShipId " + strategy.NextShipId + " <= max ship id " + maxShipId);
    }

    private static void ValidateShips(List<ShipRecord> ships, string owner, HashSet<int> shipIds, List<string> errors, float maxR)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord ship = ships[i];
            if (ship == null) { errors.Add("strategy." + owner + ".ships[" + i + "] is null"); continue; }
            if (!shipIds.Add(ship.Id)) errors.Add("strategy ships duplicate id " + ship.Id);
            if (i > 0 && ships[i - 1] != null && ships[i - 1].Id >= ship.Id) errors.Add("strategy." + owner + " ships not sorted at " + ship.Id);
            if (string.IsNullOrWhiteSpace(ship.BlueprintId)) errors.Add("strategy ship " + ship.Id + " empty blueprintId");
            if (!Enum.IsDefined(typeof(ShipRole), ship.Role)) errors.Add("strategy ship " + ship.Id + " invalid role " + (int)ship.Role);
            if (!Enum.IsDefined(typeof(ShipClass), ship.Class)) errors.Add("strategy ship " + ship.Id + " invalid class " + (int)ship.Class);
            if (ship.StateBytesVersion < 0 || ship.StateBytesVersion > 2) errors.Add("strategy ship " + ship.Id + " invalid stateBytesVersion " + ship.StateBytesVersion);
            // A materialized ship legitimately has version > 0 with StateBytes cleared (old saves included):
            // only bytes with a missing/bad version or broken base64 are invalid.
            if (!string.IsNullOrEmpty(ship.StateBytes))
            {
                if (ship.StateBytesVersion == 0) errors.Add("strategy ship " + ship.Id + " stateBytes without version");
                else if (!LooksLikeBase64(ship.StateBytes)) errors.Add("strategy ship " + ship.Id + " stateBytes is not base64");
            }
            if (!FiniteNonNegative(ship.HealthFraction) || ship.HealthFraction > 1f) errors.Add("strategy ship " + ship.Id + " healthFraction invalid");
            if (ship.Crew < 0) errors.Add("strategy ship " + ship.Id + " negative crew");
            if (!FiniteNonNegative(ship.Supplies) || !FiniteNonNegative(ship.Ammo) || !FiniteNonNegative(ship.Fuel) || !FiniteNonNegative(ship.Energy)) errors.Add("strategy ship " + ship.Id + " negative supplies");
            if (!ValidPosition(ship.Position, maxR)) errors.Add("strategy ship " + ship.Id + " position outside 0.9R");
            if (ship.Cargo == null || !ValidCargo(ship.Cargo)) errors.Add("strategy ship " + ship.Id + " cargo has negative/NaN");
        }
    }

    private static bool ValidPendingUnit(string key, HashSet<int> fleetIds, HashSet<int> convoyIds)
    {
        if (key.Length < 2 || key.Length > 12) return false;
        if (key[0] != 'F' && key[0] != 'C') return false;
        for (int i = 1; i < key.Length; i++)
        {
            if (key[i] < '0' || key[i] > '9') return false;
        }
        if (!int.TryParse(key.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int id)) return false;
        return key[0] == 'F' ? fleetIds.Contains(id) : convoyIds.Contains(id);
    }

    /// <summary>
    /// Load-time cleanup: older builds could save PendingPairs that reference a fleet/convoy already
    /// removed from the state (e.g. destroyed in auto-battle before pending cleanup existed). Dropping
    /// such pairs keeps old saves loadable; format/order/duplicate rules still apply via ValidateStrategy.
    /// </summary>
    public static int PruneUnknownPendingPairs(StrategyState? strategy)
    {
        if (strategy == null || strategy.PendingPairs == null || strategy.PendingPairs.Count == 0) return 0;
        var fleetIds = new HashSet<int>();
        if (strategy.Fleets != null)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i] != null) fleetIds.Add(strategy.Fleets[i].Id);
            }
        }
        var convoyIds = new HashSet<int>();
        if (strategy.Convoys != null)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i] != null) convoyIds.Add(strategy.Convoys[i].Id);
            }
        }
        return strategy.PendingPairs.RemoveAll(pair =>
        {
            if (string.IsNullOrEmpty(pair)) return false;
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) return false;
            string left = pair.Substring(0, colon);
            string right = pair.Substring(colon + 1);
            return !ValidPendingUnit(left, fleetIds, convoyIds) || !ValidPendingUnit(right, fleetIds, convoyIds);
        });
    }

    /// <summary>Cheap structural base64 check (no allocation/decoding of large StateBytes).</summary>
    private static bool LooksLikeBase64(string text)
    {
        if (text.Length == 0 || (text.Length & 3) != 0) return false;
        int pad = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '=')
            {
                // Padding is allowed only in the last two positions ("AA==" / "AAA=").
                pad++;
                if (pad > 2 || i < text.Length - 2) return false;
                continue;
            }
            if (pad > 0) return false;
            bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/';
            if (!ok) return false;
        }
        return true;
    }

    private static bool FiniteNonNegative(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;
    }

    private static bool ValidPosition(WorldVector2 pos, float maxR)
    {
        if (float.IsNaN(pos.X) || float.IsNaN(pos.Y) || float.IsInfinity(pos.X) || float.IsInfinity(pos.Y))
        {
            return false;
        }
        return pos.Length <= maxR;
    }

    private static bool ValidCargo(SortedDictionary<string, float> cargo)
    {
        foreach (KeyValuePair<string, float> kv in cargo)
        {
            if (string.IsNullOrEmpty(kv.Key) || !FiniteNonNegative(kv.Value))
            {
                return false;
            }
        }
        return true;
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
        [1] = MigrateV1ToV2,
        [2] = MigrateV2ToV3
    };

    private static void MigrateV2ToV3(JsonObject root)
    {
        if (!TryGetULong(root, "seed", out ulong seed))
        {
            throw new InvalidDataException("State JSON v2 migration missing integer 'seed'");
        }
        if (!TryGetFloat(root, "worldRadiusMeters", out float radius))
        {
            throw new InvalidDataException("State JSON v2 migration missing number 'worldRadiusMeters'");
        }
        if (!root.TryGetPropertyValue("world", out JsonNode? worldNode) || worldNode is not JsonObject)
        {
            throw new InvalidDataException("State JSON v2 migration missing world object");
        }
        WorldModel world;
        try
        {
            world = WorldGenerator.DeserializeJson(worldNode.ToJsonString());
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException("State JSON v2 migration invalid world: " + ex.Message, ex);
        }
        StrategyState strategy = StrategyInitializer.Create(seed, radius, world);
        root["strategy"] = JsonNode.Parse(StrategyHash.CanonicalJson(strategy));
    }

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
    public const int CurrentSchemaVersion = 3;

    private static readonly string[] RequiredTopLevel = { "schemaVersion", "seed", "difficulty", "worldRadiusMeters", "playMode", "profile", "world", "worldSpawned", "strategy" };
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
        // Old saves may carry pending pairs that point at already removed units: drop them before
        // validation so the rest of the state still loads.
        if (state.Strategy != null)
        {
            GlobalWarStateRules.PruneUnknownPendingPairs(state.Strategy);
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
        if (state.Strategy != null)
        {
            ulong strategyHash = Convert.ToUInt64(StrategyHash.Compute(state.Strategy), 16);
            hash = Mix(hash, (int)(strategyHash & 0xFFFFFFFFUL));
            hash = Mix(hash, (int)(strategyHash >> 32));
        }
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
