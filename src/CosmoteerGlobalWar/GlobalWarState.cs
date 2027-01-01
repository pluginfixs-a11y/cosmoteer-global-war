using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GlobalWar.Core.Company;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Stations;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Territory;
using GlobalWar.Core.War;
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
        // 8.4: Core StrategyInitializer starts the company wallet at CompanyStartMoney; non-Main modes
        // own no money (mirrors profile.money), so zero it BEFORE ValidateState.
        if (state.Strategy?.Company != null)
        {
            state.Strategy.Company.Money = playMode == GlobalWarPlayMode.Main ? DefaultStartingMoney : 0;
        }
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
            // T12: non-Main modes own no ship and must never carry money.
            if (Enum.IsDefined(typeof(GlobalWarPlayMode), state.PlayMode)
                && state.PlayMode != GlobalWarPlayMode.Main && state.Profile.Money != 0)
            {
                errors.Add("profile.money must be 0 for playMode " + state.PlayMode + ", got " + state.Profile.Money);
            }
            if (state.Profile.ShipSlots < 0) errors.Add("profile.shipSlots must be >= 0");
            if (state.Profile.FleetSlots < 0) errors.Add("profile.fleetSlots must be >= 0");
        }
        // 8.4: non-Main modes own no company wallet either (mirror of profile.money == 0).
        if (state.Strategy?.Company != null && Enum.IsDefined(typeof(GlobalWarPlayMode), state.PlayMode)
            && state.PlayMode != GlobalWarPlayMode.Main && state.Strategy.Company.Money != 0)
        {
            errors.Add("strategy.company.money must be 0 for playMode " + state.PlayMode + ", got " + state.Strategy.Company.Money);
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
        int before = errors.Count;
        if (strategy.Version != 1) errors.Add("strategy.version must be 1, got " + strategy.Version);
        if (strategy.Seed != seed) errors.Add("strategy.seed does not match state.seed");
        if (strategy.Tick < 0) errors.Add("strategy.tick must be >= 0");
        if (strategy.Fleets == null) errors.Add("strategy.fleets is null");
        if (strategy.Convoys == null) errors.Add("strategy.convoys is null");
        if (strategy.Stations == null) errors.Add("strategy.stations is null");
        if (strategy.Sectors == null) errors.Add("strategy.sectors is null");
        if (strategy.Events == null) errors.Add("strategy.events is null");
        if (strategy.PendingPairs == null) errors.Add("strategy.pendingPairs is null");
        if (strategy.PendingGrace == null) errors.Add("strategy.pendingGrace is null");
        if (strategy.PendingBreaks == null) errors.Add("strategy.pendingBreaks is null");
        if (strategy.Factions == null) errors.Add("strategy.factions is null");
        if (strategy.War == null) errors.Add("strategy.war is null");
        if (strategy.Tuning == null) errors.Add("strategy.tuning is null");
        if (strategy.Company == null) errors.Add("strategy.company is null");
        if (errors.Count > before)
        {
            return;
        }
        StrategyTuning tuning = strategy.Tuning;
        float maxR = world.RadiusMeters * StrategyInitializer.MaxPositionFraction + 1f;
        float eventMaxR = world.RadiusMeters + HexSectors.HexRadiusMetersFor(world.RadiusMeters) + 1f;
        ValidateTuning(tuning, errors);
        ValidateFactions(strategy.Factions, errors);
        ValidateWar(strategy.War, errors, eventMaxR);
        var pointIds = new HashSet<int>();
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            pointIds.Add(world.StrategicPoints[i].Id);
        }
        var stationIds = new HashSet<int>();
        var livingStationIds = new HashSet<int>();
        int maxStationId = 0;
        for (int i = 0; i < strategy.Stations.Count; i++)
        {
            StationRecord station = strategy.Stations[i];
            if (station == null) { errors.Add("strategy.stations[" + i + "] is null"); continue; }
            if (!stationIds.Add(station.Id)) errors.Add("strategy.stations duplicate id " + station.Id);
            if (station.DestroyedAtTick <= 0 && station.Health > 0f) livingStationIds.Add(station.Id);
            if (station.Id > maxStationId) maxStationId = station.Id;
            if (i > 0 && strategy.Stations[i - 1] != null && strategy.Stations[i - 1].Id >= station.Id) errors.Add("strategy.stations not sorted by id at " + station.Id);
            if (station.StrategicPointId.HasValue && !pointIds.Contains(station.StrategicPointId.Value)) errors.Add("strategy.stations[" + station.Id + "] unknown strategicPointId " + station.StrategicPointId.Value);
            if (!Enum.IsDefined(typeof(StrategicPointKind), station.Kind)) errors.Add("strategy.stations[" + station.Id + "] invalid kind " + (int)station.Kind);
            if (!Finite(station.RadiusMeters) || station.RadiusMeters <= 0f) errors.Add("strategy.stations[" + station.Id + "].radiusMeters invalid");
            if (station.LastProductionTick < 0) errors.Add("strategy.stations[" + station.Id + "] negative lastProductionTick");
            if (!FiniteNonNegative(station.Health) || station.Health > 1f) errors.Add("strategy.stations[" + station.Id + "].health invalid");
            if (!FactionModel.IsKnown(station.FactionId)) errors.Add("strategy.stations[" + station.Id + "] unknown factionId " + station.FactionId);
            if (!Finite(station.Defense) || station.Defense <= 0f) errors.Add("strategy.stations[" + station.Id + "].defense invalid");
            if (station.DestroyedAtTick < 0) errors.Add("strategy.stations[" + station.Id + "] negative destroyedAtTick");
            if (station.CaptureImmuneUntilTick < 0) errors.Add("strategy.stations[" + station.Id + "] negative captureImmuneUntilTick");
            if (station.DestroyedAtTick > 0 && station.Health > 0f) errors.Add("strategy.stations[" + station.Id + "] destroyed station has health");
            if (!ValidPosition(station.Position, maxR)) errors.Add("strategy.stations[" + station.Id + "] position outside 0.9R");
            if (station.Inventory == null) errors.Add("strategy.stations[" + station.Id + "].inventory is null");
            else
            {
                if (!ValidCargo(station.Inventory)) errors.Add("strategy.stations[" + station.Id + "].inventory has negative/NaN");
                // BH 8.5 (iceman M-06): station inventory keys must be known resources too.
                if (!ValidCargoKeys(station.Inventory)) errors.Add("strategy.stations[" + station.Id + "].inventory unknown resource");
            }
            if (station.InsuranceInventory != null)
            {
                if (station.DestroyedAtTick <= 0) errors.Add("strategy.stations[" + station.Id + "].insuranceInventory is only allowed on a destroyed station");
                if (!ValidCargo(station.InsuranceInventory)) errors.Add("strategy.stations[" + station.Id + "].insuranceInventory has negative/NaN");
                foreach (string key in station.InsuranceInventory.Keys)
                {
                    if (!ResourceCatalog.IsKnown(key)) errors.Add("strategy.stations[" + station.Id + "].insuranceInventory unknown resource " + key);
                }
            }
        }
        // 8.7: wrecks (null on pre-8.7 saves is allowed here; Deserialize/NormalizeWrecksV6 backfills it).
        ValidateWrecks(strategy, maxR, errors);
        if (strategy.Tunnels != null)
        {
            var candidateIds = new HashSet<int>();
            for (int i = 0; i < world.TunnelCandidates.Count; i++)
            {
                if (world.TunnelCandidates[i] != null) candidateIds.Add(world.TunnelCandidates[i].Id);
            }
            var seenTunnels = new HashSet<int>();
            for (int i = 0; i < strategy.Tunnels.Count; i++)
            {
                TunnelRecord tr = strategy.Tunnels[i];
                if (tr == null) { errors.Add("strategy.tunnels[" + i + "] is null"); continue; }
                if (!seenTunnels.Add(tr.Id)) errors.Add("strategy.tunnels duplicate id " + tr.Id);
                if (i > 0 && strategy.Tunnels[i - 1] != null && strategy.Tunnels[i - 1].Id >= tr.Id) errors.Add("strategy.tunnels not sorted by id at " + tr.Id);
                if (!candidateIds.Contains(tr.Id)) errors.Add("strategy.tunnels[" + tr.Id + "] unknown tunnel id");
                if (tr.OwnerFactionId != -1 && !FactionModel.IsKnown(tr.OwnerFactionId)) errors.Add("strategy.tunnels[" + tr.Id + "] unknown ownerFactionId " + tr.OwnerFactionId);
                if (tr.Active && tr.OwnerFactionId < 0) errors.Add("strategy.tunnels[" + tr.Id + "] active without owner");
                if (tr.LastUpkeepTick < 0) errors.Add("strategy.tunnels[" + tr.Id + "] negative lastUpkeepTick");
                if (tr.InactiveSinceTick < 0) errors.Add("strategy.tunnels[" + tr.Id + "] negative inactiveSinceTick");
                if (tr.UpkeepPaidCount < 0) errors.Add("strategy.tunnels[" + tr.Id + "] negative upkeepPaidCount");
            }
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
            if (!ValidPosition(fleet.PatrolCenter, maxR)) errors.Add("strategy.fleets[" + fleet.Id + "] patrolCenter outside 0.9R");
            if (fleet.TargetPosition.HasValue && !ValidPosition(fleet.TargetPosition.Value, maxR)) errors.Add("strategy.fleets[" + fleet.Id + "] target outside 0.9R");
            if (!stationIds.Contains(fleet.HomeStationId)) errors.Add("strategy.fleets[" + fleet.Id + "] unknown homeStationId " + fleet.HomeStationId);
            if (fleet.Ships == null) { errors.Add("strategy.fleets[" + fleet.Id + "].ships is null"); continue; }
            if (!Enum.IsDefined(typeof(FleetKind), fleet.Kind)) errors.Add("strategy.fleets[" + fleet.Id + "] invalid kind " + (int)fleet.Kind);
            if (!Enum.IsDefined(typeof(FleetState), fleet.State)) errors.Add("strategy.fleets[" + fleet.Id + "] invalid state " + (int)fleet.State);
            if (fleet.RetreatTicks < 0 || fleet.StateTicks < 0) errors.Add("strategy.fleets[" + fleet.Id + "] negative ticks");
            if (fleet.NextBattleTick < 0) errors.Add("strategy.fleets[" + fleet.Id + "] negative nextBattleTick");
            if (fleet.LastResupplyEventTick < 0) errors.Add("strategy.fleets[" + fleet.Id + "] negative lastResupplyEventTick");
            if (!FactionModel.IsKnown(fleet.FactionId)) errors.Add("strategy.fleets[" + fleet.Id + "] unknown factionId " + fleet.FactionId);
            if (fleet.TargetStationId < 0) errors.Add("strategy.fleets[" + fleet.Id + "] negative targetStationId");
            else if (fleet.TargetStationId > 0 && !stationIds.Contains(fleet.TargetStationId)) errors.Add("strategy.fleets[" + fleet.Id + "] unknown targetStationId " + fleet.TargetStationId);
            if (fleet.LastOrderTick < 0) errors.Add("strategy.fleets[" + fleet.Id + "] negative lastOrderTick");
            if (fleet.ConvoyResponseUntilTick < 0) errors.Add("strategy.fleets[" + fleet.Id + "] negative convoyResponseUntilTick");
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
            if (convoy.TripStartTick < 0 || convoy.TripStartTick > strategy.Tick) errors.Add("strategy.convoys[" + convoy.Id + "] tripStartTick invalid");
            if (!FactionModel.IsKnown(convoy.FactionId)) errors.Add("strategy.convoys[" + convoy.Id + "] unknown factionId " + convoy.FactionId);
            // 8.4: player company convoys are Coalition A trade convoys with Coalition A ships.
            if (convoy.IsPlayerCompany)
            {
                if (convoy.FactionId != FactionModel.CoalitionA) errors.Add("strategy.convoys[" + convoy.Id + "] player company convoy must use faction 0");
                if (convoy.Kind != ConvoyKind.Trade) errors.Add("strategy.convoys[" + convoy.Id + "] player company convoy must be trade");
                if (convoy.Ships != null)
                {
                    for (int cs = 0; cs < convoy.Ships.Count; cs++)
                    {
                        ShipRecord? csShip = convoy.Ships[cs];
                        if (csShip != null && csShip.FactionId != FactionModel.CoalitionA) errors.Add("strategy.convoys[" + convoy.Id + "].ships[" + cs + "] player company ship faction must be 0");
                    }
                }
            }
            // 8.5 (S12): the super-engine flag is allowed only on coalition/company convoys (ConvertToPirates clears it).
            if (convoy.HasSuperEngine && !convoy.IsPlayerCompany && convoy.FactionId != FactionModel.CoalitionA && convoy.FactionId != FactionModel.CoalitionB)
            {
                errors.Add("strategy.convoys[" + convoy.Id + "] superEngine allowed only for coalition/company convoys");
            }
            if (convoy.Cargo == null || !ValidCargo(convoy.Cargo)) errors.Add("strategy.convoys[" + convoy.Id + "].cargo has negative/NaN");
            else if (!ValidCargoKeys(convoy.Cargo)) errors.Add("strategy.convoys[" + convoy.Id + "].cargo has unknown resource");
            // 8.3: route tail [hubs..., To] (empty = direct), Q81 state, abort refund.
            if (convoy.Route == null)
            {
                errors.Add("strategy.convoys[" + convoy.Id + "].route is null");
            }
            else
            {
                int maxHops = Math.Max(1, tuning.ConvoyMaxRouteHops);
                if (convoy.Route.Count > maxHops) errors.Add("strategy.convoys[" + convoy.Id + "] route too long " + convoy.Route.Count);
                if (convoy.Route.Count == 0)
                {
                    if (convoy.RouteIndex != 0) errors.Add("strategy.convoys[" + convoy.Id + "] routeIndex must be 0 for direct route");
                }
                else
                {
                    if (convoy.RouteIndex < 0 || convoy.RouteIndex >= convoy.Route.Count) errors.Add("strategy.convoys[" + convoy.Id + "] routeIndex out of range " + convoy.RouteIndex);
                    if (convoy.Route[convoy.Route.Count - 1] != convoy.ToStationId) errors.Add("strategy.convoys[" + convoy.Id + "] route must end at toStationId");
                    var seenRoute = new HashSet<int>();
                    for (int r = 0; r < convoy.Route.Count; r++)
                    {
                        int rid = convoy.Route[r];
                        if (!stationIds.Contains(rid)) errors.Add("strategy.convoys[" + convoy.Id + "] route unknown station " + rid);
                        if (!seenRoute.Add(rid)) errors.Add("strategy.convoys[" + convoy.Id + "] route duplicate station " + rid);
                    }
                }
            }
            if (convoy.NextRouteCheckTick < 0) errors.Add("strategy.convoys[" + convoy.Id + "] negative nextRouteCheckTick");
            if (convoy.AbortedToUntilTick < 0) errors.Add("strategy.convoys[" + convoy.Id + "] negative abortedToUntilTick");
            if (convoy.LastAbortedToStationId != 0 && !stationIds.Contains(convoy.LastAbortedToStationId)) errors.Add("strategy.convoys[" + convoy.Id + "] unknown lastAbortedToStationId " + convoy.LastAbortedToStationId);
            if (!FiniteNonNegative(convoy.TripCost)) errors.Add("strategy.convoys[" + convoy.Id + "] invalid tripCost");
            if (convoy.Aborted && convoy.State != ConvoyState.Returning) errors.Add("strategy.convoys[" + convoy.Id + "] aborted set outside Returning");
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
            if (!ValidPendingUnit(left, fleetIds, convoyIds, livingStationIds)) errors.Add("strategy.pendingPairs[" + i + "] unknown unit " + left);
            if (!ValidPendingUnit(right, fleetIds, convoyIds, livingStationIds)) errors.Add("strategy.pendingPairs[" + i + "] unknown unit " + right);
        }
        // 7.6 (schema v5): grace counters and breaking pairs must reference existing pending pairs,
        // be canonically sorted and within the grace window.
        string? prevGracePair = null;
        for (int i = 0; i < strategy.PendingGrace.Count; i++)
        {
            PendingGraceEntry? grace = strategy.PendingGrace[i];
            if (grace == null) { errors.Add("strategy.pendingGrace[" + i + "] is null"); continue; }
            string pair = grace.Pair ?? "";
            if (pair.Length == 0) { errors.Add("strategy.pendingGrace[" + i + "] is empty"); continue; }
            if (prevGracePair != null && string.CompareOrdinal(prevGracePair, pair) >= 0) errors.Add("strategy.pendingGrace not sorted or duplicate at " + pair);
            prevGracePair = pair;
            if (!seenPairs.Contains(pair)) errors.Add("strategy.pendingGrace[" + i + "] unknown pair " + pair);
            if (grace.Ticks <= 0 || grace.Ticks >= StrategyConstants.PendingBreakGraceTicks) errors.Add("strategy.pendingGrace[" + i + "] invalid ticks " + grace.Ticks);
        }
        // iceman-03 minor: one hash set of grace pairs instead of an O(B*G) nested scan.
        HashSet<string>? gracePairs = null;
        if (strategy.PendingGrace.Count > 0)
        {
            gracePairs = new HashSet<string>(StringComparer.Ordinal);
            for (int g = 0; g < strategy.PendingGrace.Count; g++)
            {
                PendingGraceEntry? grace = strategy.PendingGrace[g];
                if (grace != null) gracePairs.Add(grace.Pair ?? "");
            }
        }
        string? prevBreak = null;
        for (int i = 0; i < strategy.PendingBreaks.Count; i++)
        {
            string pair = strategy.PendingBreaks[i] ?? "";
            if (pair.Length == 0) { errors.Add("strategy.pendingBreaks[" + i + "] is empty"); continue; }
            if (prevBreak != null && string.CompareOrdinal(prevBreak, pair) >= 0) errors.Add("strategy.pendingBreaks not sorted or duplicate at " + pair);
            prevBreak = pair;
            if (!seenPairs.Contains(pair)) errors.Add("strategy.pendingBreaks[" + i + "] unknown pair " + pair);
            if (gracePairs != null && gracePairs.Contains(pair))
            {
                errors.Add("strategy.pendingBreaks[" + i + "] also in pendingGrace " + pair);
            }
        }
        // Bugfix (iceman-04 + Goldfish): negative LastEventId is corrupt even with an empty events list
        // (the first AddEvent would produce id 0, which ValidateStrategy then rejects).
        if (strategy.LastEventId < 0) errors.Add("strategy.lastEventId is negative: " + strategy.LastEventId);
        long prevEventId = long.MinValue;
        for (int i = 0; i < strategy.Events.Count; i++)
        {
            StrategyEvent ev = strategy.Events[i];
            if (ev == null) { errors.Add("strategy.events[" + i + "] is null"); continue; }
            if (ev.Tick < 0) errors.Add("strategy.events[" + ev.Id + "] negative tick");
            if (!Enum.IsDefined(typeof(StrategyEventKind), ev.Kind)) errors.Add("strategy.events[" + ev.Id + "] invalid kind " + (int)ev.Kind);
            if (ev.Summary == null) errors.Add("strategy.events[" + ev.Id + "] null summary");
            if (!ValidPosition(ev.Position, eventMaxR)) errors.Add("strategy.events[" + ev.Id + "] position outside world");
            if (ev.FactionA != -1 && !FactionModel.IsKnown(ev.FactionA)) errors.Add("strategy.events[" + ev.Id + "] unknown factionA " + ev.FactionA);
            if (ev.FactionB != -1 && !FactionModel.IsKnown(ev.FactionB)) errors.Add("strategy.events[" + ev.Id + "] unknown factionB " + ev.FactionB);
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
            if (sector.LastBattleTick < 0) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] negative lastBattleTick");
            if (!Finite(sector.ControlA) || sector.ControlA < 0f || sector.ControlA > 100f) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] controlA invalid");
            if (!Finite(sector.ControlB) || sector.ControlB < 0f || sector.ControlB > 100f) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] controlB invalid");
            if (Finite(sector.ControlA) && Finite(sector.ControlB) && sector.ControlA + sector.ControlB > 100.5f) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] control sum exceeds 100");
            if (sector.FullControlTicks < 0) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] negative fullControlTicks");
            if (sector.OwnerSinceTick < 0) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] negative ownerSinceTick");
            // T45: sectors can only be owned by a coalition (0/1) or be neutral (-1); every other id
            // (pirates/traders/mining/mercenaries) is invalid, and the owner must always match control.
            bool validOwner = sector.OwnerFactionId == FactionModel.Neutral
                || sector.OwnerFactionId == FactionModel.CoalitionA
                || sector.OwnerFactionId == FactionModel.CoalitionB;
            if (!validOwner) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] invalid ownerFactionId " + sector.OwnerFactionId);
            else if (Finite(sector.ControlA) && Finite(sector.ControlB) && TerritoryState.ComputeOwner(sector, tuning.OwnerControlThreshold) != sector.OwnerFactionId) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] owner does not match control");
            if (i > 0 && strategy.Sectors[i - 1] != null)
            {
                SectorState prev = strategy.Sectors[i - 1];
                int cmp = prev.Q != sector.Q ? prev.Q.CompareTo(sector.Q) : prev.R.CompareTo(sector.R);
                if (cmp >= 0) errors.Add("strategy.sectors not sorted at " + sector.Q + "," + sector.R);
            }
        }
        var worldSectorKeys = new HashSet<long>();
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            worldSectorKeys.Add(SectorKey(world.Sectors[i].Q, world.Sectors[i].R));
        }
        var strategySectorKeys = new HashSet<long>();
        for (int i = 0; i < strategy.Sectors.Count; i++)
        {
            SectorState sector = strategy.Sectors[i];
            if (sector == null) continue;
            long key = SectorKey(sector.Q, sector.R);
            strategySectorKeys.Add(key);
            if (!worldSectorKeys.Contains(key)) errors.Add("strategy.sectors[" + sector.Q + "," + sector.R + "] missing in world");
        }
        if (strategySectorKeys.Count != worldSectorKeys.Count) errors.Add("strategy.sectors count does not match world");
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
        ValidateEconomy(strategy, world, stationIds, errors);
        ValidateCompany(strategy, errors);
    }

    /// <summary>8.4 (schema v6): player company wallet, counters and loss totals.</summary>
    private static void ValidateCompany(StrategyState strategy, List<string> errors)
    {
        CompanyState? company = strategy.Company;
        if (company == null)
        {
            errors.Add("strategy.company is null");
            return;
        }
        if (company.Money < 0) errors.Add("strategy.company.money must be >= 0");
        if (company.ConvoysSent < 0) errors.Add("strategy.company.convoysSent must be >= 0");
        if (company.ConvoysArrived < 0) errors.Add("strategy.company.convoysArrived must be >= 0");
        if (company.ConvoysLost < 0) errors.Add("strategy.company.convoysLost must be >= 0");
        if (company.ConvoysRobbed < 0) errors.Add("strategy.company.convoysRobbed must be >= 0");
        if (company.ShipsLost < 0) errors.Add("strategy.company.shipsLost must be >= 0");
        if (!FiniteNonNegative(company.Income)) errors.Add("strategy.company.income invalid");
        if (!FiniteNonNegative(company.Expenses)) errors.Add("strategy.company.expenses invalid");
        if (!FiniteNonNegative(company.CargoLostUnits)) errors.Add("strategy.company.cargoLostUnits invalid");
        if (!FiniteNonNegative(company.CargoLostValue)) errors.Add("strategy.company.cargoLostValue invalid");
        if (!FiniteNonNegative(company.ShipLostValue)) errors.Add("strategy.company.shipLostValue invalid");
        // 8.5 (S6): super-engine parts and spending.
        if (company.SuperEnginesOwned < 0) errors.Add("strategy.company.superEnginesOwned must be >= 0");
        if (company.SuperEnginesBought < 0) errors.Add("strategy.company.superEnginesBought must be >= 0");
        if (company.SuperEnginesSold < 0) errors.Add("strategy.company.superEnginesSold must be >= 0");
        if (company.SuperEngineConvoysSent < 0) errors.Add("strategy.company.superEngineConvoysSent must be >= 0");
        if (company.SuperEnginesOwned != company.SuperEnginesBought - company.SuperEnginesSold - company.SuperEngineConvoysSent)
            errors.Add("strategy.company.superEnginesOwned must equal superEnginesBought - superEnginesSold - superEngineConvoysSent");
        if (!FiniteNonNegative(company.SuperEngineSpend)) errors.Add("strategy.company.superEngineSpend invalid");
    }

    /// <summary>8.1 (schema v6): Core economy invariants - ore deposits and abstract shipyard orders.</summary>
    private static void ValidateEconomy(StrategyState strategy, WorldModel world, HashSet<int> stationIds, List<string> errors)
    {
        EconomyState? economy = strategy.Economy;
        if (economy == null)
        {
            errors.Add("strategy.economy is null");
            return;
        }
        if (economy.Deposits == null)
        {
            errors.Add("strategy.economy.deposits is null");
        }
        else
        {
            var fieldById = new Dictionary<int, AsteroidFieldRecord>();
            if (world?.AsteroidFields != null)
            {
                for (int i = 0; i < world.AsteroidFields.Count; i++)
                {
                    if (world.AsteroidFields[i] != null) fieldById[world.AsteroidFields[i].Id] = world.AsteroidFields[i];
                }
            }
            int prevFieldId = int.MinValue;
            var seen = new HashSet<int>();
            float maxOre = strategy.Tuning != null && Finite(strategy.Tuning.DepositMaxOre) && strategy.Tuning.DepositMaxOre > 0f ? strategy.Tuning.DepositMaxOre : float.MaxValue;
            for (int i = 0; i < economy.Deposits.Count; i++)
            {
                DepositState? deposit = economy.Deposits[i];
                if (deposit == null)
                {
                    errors.Add("strategy.economy.deposits[" + i + "] is null");
                    continue;
                }
                if (deposit.FieldId <= prevFieldId) errors.Add("strategy.economy.deposits not strictly sorted at " + deposit.FieldId);
                prevFieldId = deposit.FieldId;
                if (!seen.Add(deposit.FieldId)) errors.Add("strategy.economy.deposits duplicate fieldId " + deposit.FieldId);
                if (!fieldById.TryGetValue(deposit.FieldId, out AsteroidFieldRecord? field))
                {
                    errors.Add("strategy.economy.deposits unknown fieldId " + deposit.FieldId);
                }
                else if (DepositRules.IsValidOre(deposit.Ore) && !string.Equals(deposit.Ore, DepositRules.OreForField(field), StringComparison.Ordinal))
                {
                    errors.Add("strategy.economy.deposits[" + deposit.FieldId + "] ore " + deposit.Ore + " does not match field ore " + DepositRules.OreForField(field));
                }
                if (!DepositRules.IsValidOre(deposit.Ore)) errors.Add("strategy.economy.deposits[" + deposit.FieldId + "] invalid ore " + (deposit.Ore ?? "null"));
                if (!FiniteNonNegative(deposit.Remaining)) errors.Add("strategy.economy.deposits[" + deposit.FieldId + "] remaining invalid");
                else if (deposit.Remaining > maxOre + 0.001f) errors.Add("strategy.economy.deposits[" + deposit.FieldId + "] remaining exceeds depositMaxOre");
                if (deposit.LastMinedTick < 0 || deposit.LastMinedTick > strategy.Tick) errors.Add("strategy.economy.deposits[" + deposit.FieldId + "] lastMinedTick invalid");
            }
            if (seen.Count != fieldById.Count)
            {
                errors.Add("strategy.economy.deposits must cover every world asteroid field (" + seen.Count + "/" + fieldById.Count + ")");
            }
        }
        if (economy.Stats == null)
        {
            errors.Add("strategy.economy.stats is null");
        }
        else
        {
            foreach (KeyValuePair<string, ResourceFlow?> kv in economy.Stats)
            {
                if (!ResourceCatalog.IsKnown(kv.Key)) errors.Add("strategy.economy.stats unknown resource " + kv.Key);
                else if (kv.Value == null) errors.Add("strategy.economy.stats[" + kv.Key + "] is null");
                else if (!kv.Value.IsValid()) errors.Add("strategy.economy.stats[" + kv.Key + "] negative/not finite");
            }
        }
        if (economy.ShipsBuilt < 0) errors.Add("strategy.economy.shipsBuilt must be >= 0");
        ValidateFlowMap(economy.ShipyardBuiltByFaction, "shipyardBuiltByFaction", errors);
        if (economy.ShipyardBuiltByFaction != null && strategy.Tuning != null && strategy.Tuning.ShipyardMaxNewShipsPerFaction > 0)
        {
            foreach (KeyValuePair<int, int> kv in economy.ShipyardBuiltByFaction)
            {
                if (kv.Value > strategy.Tuning.ShipyardMaxNewShipsPerFaction) errors.Add("strategy.economy.shipyardBuiltByFaction[" + kv.Key + "] exceeds shipyardMaxNewShipsPerFaction");
            }
        }
        ValidateFlowMap(economy.TradeRevenue, "tradeRevenue", errors);
        ValidateFlowMap(economy.TradeCost, "tradeCost", errors);
        ValidateFlowMap(economy.ShipyardSpend, "shipyardSpend", errors);
        if (economy.ShipOrders == null)
        {
            errors.Add("strategy.economy.shipOrders is null");
        }
        else
        {
            int prevId = int.MinValue;
            int maxOrderId = 0;
            for (int i = 0; i < economy.ShipOrders.Count; i++)
            {
                ShipOrderRecord? order = economy.ShipOrders[i];
                if (order == null)
                {
                    errors.Add("strategy.economy.shipOrders[" + i + "] is null");
                    continue;
                }
                if (order.Id <= 0) errors.Add("strategy.economy.shipOrders[" + i + "] id must be > 0");
                if (order.Id <= prevId) errors.Add("strategy.economy.shipOrders not strictly sorted at " + order.Id);
                prevId = order.Id;
                if (order.Id > maxOrderId) maxOrderId = order.Id;
                if (!stationIds.Contains(order.StationId)) errors.Add("strategy.economy.shipOrders[" + order.Id + "] unknown stationId " + order.StationId);
                if (!FactionModel.IsKnown(order.FactionId)) errors.Add("strategy.economy.shipOrders[" + order.Id + "] unknown factionId " + order.FactionId);
                if (string.IsNullOrWhiteSpace(order.BlueprintId)) errors.Add("strategy.economy.shipOrders[" + order.Id + "] empty blueprintId");
                if (!Enum.IsDefined(typeof(ShipRole), order.Role)) errors.Add("strategy.economy.shipOrders[" + order.Id + "] invalid role " + (int)order.Role);
                if (!Enum.IsDefined(typeof(ShipClass), order.Class)) errors.Add("strategy.economy.shipOrders[" + order.Id + "] invalid class " + (int)order.Class);
                if (order.StartTick < 0) errors.Add("strategy.economy.shipOrders[" + order.Id + "] negative startTick");
                if (order.ReadyTick < order.StartTick) errors.Add("strategy.economy.shipOrders[" + order.Id + "] readyTick before startTick");
            }
            if (economy.NextOrderId <= maxOrderId) errors.Add("strategy.economy.nextOrderId " + economy.NextOrderId + " <= max order id " + maxOrderId);
            if (economy.NextOrderId <= 0) errors.Add("strategy.economy.nextOrderId must be positive");
        }
        // 8.3 convoy counters/orders.
        if (economy.ConvoysRobbed < 0) errors.Add("strategy.economy.convoysRobbed must be >= 0");
        if (economy.ConvoysBuilt < 0) errors.Add("strategy.economy.convoysBuilt must be >= 0");
        if (economy.ConvoyResponses < 0) errors.Add("strategy.economy.convoyResponses must be >= 0");
        if (economy.ConvoysRerouted < 0) errors.Add("strategy.economy.convoysRerouted must be >= 0");
        if (economy.ConvoysAborted < 0) errors.Add("strategy.economy.convoysAborted must be >= 0");
        if (!FiniteNonNegative(economy.ConvoyCargoLost)) errors.Add("strategy.economy.convoyCargoLost negative/not finite");
        // 8.5 (S7): super-engine convoy counters and trip supply split.
        if (economy.SuperEngineConvoysBuilt < 0) errors.Add("strategy.economy.superEngineConvoysBuilt must be >= 0");
        if (economy.SuperEngineTripsCompleted < 0) errors.Add("strategy.economy.superEngineTripsCompleted must be >= 0");
        if (economy.NormalTripsCompleted < 0) errors.Add("strategy.economy.normalTripsCompleted must be >= 0");
        if (economy.SuperEngineTripTicksTotal < 0) errors.Add("strategy.economy.superEngineTripTicksTotal must be >= 0");
        if (economy.NormalTripTicksTotal < 0) errors.Add("strategy.economy.normalTripTicksTotal must be >= 0");
        if (!FiniteNonNegative(economy.SuperEngineSupplyUsed)) errors.Add("strategy.economy.superEngineSupplyUsed invalid");
        if (!FiniteNonNegative(economy.NormalSupplyUsed)) errors.Add("strategy.economy.normalSupplyUsed invalid");
        if (economy.ConvoyOrders == null)
        {
            errors.Add("strategy.economy.convoyOrders is null");
        }
        else
        {
            StrategyTuning t = strategy.Tuning ?? new StrategyTuning();
            int minT = Math.Max(1, t.ConvoyMinTransports);
            int maxT = Math.Max(minT, t.ConvoyMaxTransports);
            int minE = Math.Max(1, t.ConvoyMinEscorts);
            int maxE = Math.Max(minE, t.ConvoyMaxEscorts);
            int prevId = int.MinValue;
            int maxOrderId = 0;
            for (int i = 0; i < economy.ConvoyOrders.Count; i++)
            {
                ConvoyOrderRecord? order = economy.ConvoyOrders[i];
                if (order == null)
                {
                    errors.Add("strategy.economy.convoyOrders[" + i + "] is null");
                    continue;
                }
                if (order.Id <= 0) errors.Add("strategy.economy.convoyOrders[" + i + "] id must be > 0");
                if (order.Id <= prevId) errors.Add("strategy.economy.convoyOrders not strictly sorted at " + order.Id);
                prevId = order.Id;
                if (order.Id > maxOrderId) maxOrderId = order.Id;
                StationRecord? orderStation = null;
                for (int si = 0; si < strategy.Stations.Count; si++)
                {
                    StationRecord? st = strategy.Stations[si];
                    if (st != null && st.Id == order.StationId) { orderStation = st; break; }
                }
                if (orderStation == null)
                {
                    errors.Add("strategy.economy.convoyOrders[" + order.Id + "] unknown stationId " + order.StationId);
                }
                else if (orderStation.Kind != StrategicPointKind.Shipyard)
                {
                    errors.Add("strategy.economy.convoyOrders[" + order.Id + "] station is not a shipyard");
                }
                else if (orderStation.FactionId != order.FactionId)
                {
                    errors.Add("strategy.economy.convoyOrders[" + order.Id + "] station faction " + orderStation.FactionId + " != order faction " + order.FactionId);
                }
                if (order.FactionId != StrategyFactions.CoalitionA && order.FactionId != StrategyFactions.CoalitionB)
                {
                    errors.Add("strategy.economy.convoyOrders[" + order.Id + "] invalid factionId " + order.FactionId);
                }
                if (!Enum.IsDefined(typeof(ConvoyKind), order.Kind)) errors.Add("strategy.economy.convoyOrders[" + order.Id + "] invalid kind " + (int)order.Kind);
                if (order.Transports < minT || order.Transports > maxT) errors.Add("strategy.economy.convoyOrders[" + order.Id + "] transports out of range " + order.Transports);
                if (order.Escorts < minE || order.Escorts > maxE) errors.Add("strategy.economy.convoyOrders[" + order.Id + "] escorts out of range " + order.Escorts);
                if (order.StartTick < 0) errors.Add("strategy.economy.convoyOrders[" + order.Id + "] negative startTick");
                if (order.ReadyTick < order.StartTick) errors.Add("strategy.economy.convoyOrders[" + order.Id + "] readyTick before startTick");
            }
            if (economy.NextConvoyOrderId <= maxOrderId) errors.Add("strategy.economy.nextConvoyOrderId " + economy.NextConvoyOrderId + " <= max convoy order id " + maxOrderId);
            if (economy.NextConvoyOrderId <= 0) errors.Add("strategy.economy.nextConvoyOrderId must be positive");
        }
        // 8.7 wreck counters.
        if (economy.WrecksCreated < 0) errors.Add("strategy.economy.wrecksCreated must be >= 0");
        if (economy.WrecksSalvaged < 0) errors.Add("strategy.economy.wrecksSalvaged must be >= 0");
        if (economy.WrecksExpired < 0) errors.Add("strategy.economy.wrecksExpired must be >= 0");
        if (economy.WrecksDiscarded < 0) errors.Add("strategy.economy.wrecksDiscarded must be >= 0");
    }

    /// <summary>8.7: validates the additive Wrecks list (null is tolerated for pre-8.7 saves until backfilled).</summary>
    private static void ValidateWrecks(StrategyState strategy, float maxR, List<string> errors)
    {
        List<WreckRecord>? wrecks = strategy.Wrecks;
        if (wrecks == null) return;
        int prevId = int.MinValue;
        int maxId = 0;
        for (int i = 0; i < wrecks.Count; i++)
        {
            WreckRecord? w = wrecks[i];
            if (w == null) { errors.Add("strategy.wrecks[" + i + "] is null"); continue; }
            if (w.Id <= 0) errors.Add("strategy.wrecks[" + i + "] id must be > 0");
            if (w.Id <= prevId) errors.Add("strategy.wrecks not strictly sorted at " + w.Id);
            prevId = w.Id;
            if (w.Id > maxId) maxId = w.Id;
            if (!Enum.IsDefined(typeof(WreckKind), w.Kind)) errors.Add("strategy.wrecks[" + w.Id + "] invalid kind " + (int)w.Kind);
            if (w.SourceId < 0) errors.Add("strategy.wrecks[" + w.Id + "] negative sourceId");
            if (w.FactionId < -1 || w.FactionId > 5) errors.Add("strategy.wrecks[" + w.Id + "] unknown factionId " + w.FactionId);
            if (!ValidPosition(w.Position, maxR)) errors.Add("strategy.wrecks[" + w.Id + "] position outside 0.9R");
            if (w.Cargo == null) errors.Add("strategy.wrecks[" + w.Id + "].cargo is null");
            else
            {
                if (w.Cargo.Count == 0) errors.Add("strategy.wrecks[" + w.Id + "].cargo is empty");
                foreach (KeyValuePair<string, float> kv in w.Cargo)
                {
                    if (!ResourceCatalog.IsKnown(kv.Key)) errors.Add("strategy.wrecks[" + w.Id + "].cargo unknown resource " + kv.Key);
                    else if (!Finite(kv.Value) || kv.Value <= 0f) errors.Add("strategy.wrecks[" + w.Id + "].cargo[" + kv.Key + "] invalid");
                }
            }
            if (w.CreatedTick < 0 || w.CreatedTick > strategy.Tick) errors.Add("strategy.wrecks[" + w.Id + "] createdTick invalid");
            if (w.ExpireTick < w.CreatedTick + 1) errors.Add("strategy.wrecks[" + w.Id + "] expireTick invalid");
        }
        if (strategy.NextWreckId <= maxId) errors.Add("strategy.nextWreckId " + strategy.NextWreckId + " <= max wreck id " + maxId);
        if (strategy.NextWreckId <= 0) errors.Add("strategy.nextWreckId must be positive");
        if (strategy.Economy != null)
        {
            // 8.7 conservation (iceman-08): every created wreck is either active, salvaged, expired or discarded.
            long accounted = (long)strategy.Economy.WrecksSalvaged + strategy.Economy.WrecksExpired
                + strategy.Economy.WrecksDiscarded + wrecks.Count;
            if (strategy.Economy.WrecksCreated != accounted)
            {
                errors.Add("strategy.economy.wrecksCreated " + strategy.Economy.WrecksCreated + " != salvaged+expired+discarded+active " + accounted);
            }
        }
    }

    /// <summary>
    /// 8.7: unconditional v6 backfill (called from Deserialize beside NormalizeEconomyV6): creates the
    /// wrecks list and repairs a missing NextWreckId without touching counters or existing records.
    /// </summary>
    public static void NormalizeWrecksV6(StrategyState strategy)
    {
        if (strategy == null) return;
        strategy.Wrecks ??= new List<WreckRecord>();
        // beam-03 + Goldfish major: drop corrupt null records, but compensate the conservation counter
        // (every created wreck is active/salvaged/expired/discarded) so ValidateWrecks stays consistent.
        int removedNulls = strategy.Wrecks.RemoveAll(w => w == null);
        if (removedNulls > 0 && strategy.Economy != null)
        {
            long discarded = strategy.Economy.WrecksDiscarded;
            if (discarded < 0) discarded = 0;
            discarded = discarded > long.MaxValue - removedNulls ? long.MaxValue : discarded + removedNulls;
            strategy.Economy.WrecksDiscarded = discarded;
        }
        int maxId = 0;
        for (int i = 0; i < strategy.Wrecks.Count; i++)
        {
            WreckRecord? w = strategy.Wrecks[i];
            if (w != null && w.Id > maxId) maxId = w.Id;
        }
        int want = maxId == int.MaxValue ? int.MaxValue : maxId + 1;
        if (strategy.NextWreckId < want) strategy.NextWreckId = want;
        if (strategy.NextWreckId <= 0) strategy.NextWreckId = 1;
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
            if (!FactionModel.IsKnown(ship.FactionId)) errors.Add("strategy ship " + ship.Id + " unknown factionId " + ship.FactionId);
            if (!Enum.IsDefined(typeof(ShipRole), ship.Role)) errors.Add("strategy ship " + ship.Id + " invalid role " + (int)ship.Role);
            if (!Enum.IsDefined(typeof(ShipClass), ship.Class)) errors.Add("strategy ship " + ship.Id + " invalid class " + (int)ship.Class);
            if (ship.StateBytesVersion < 0 || ship.StateBytesVersion > StrategyConstants.MaxStateBytesVersion) errors.Add("strategy ship " + ship.Id + " invalid stateBytesVersion " + ship.StateBytesVersion);
            // A materialized ship legitimately has version > 0 with StateBytes cleared (old saves included):
            // only bytes with a missing/bad version or broken base64 are invalid.
            if (!string.IsNullOrEmpty(ship.StateBytes))
            {
                if (ship.StateBytesVersion == 0) errors.Add("strategy ship " + ship.Id + " stateBytes without version");
                else if (!LooksLikeBase64(ship.StateBytes)) errors.Add("strategy ship " + ship.Id + " stateBytes is not base64");
            }
            if (!FiniteNonNegative(ship.HealthFraction) || ship.HealthFraction > 1f) errors.Add("strategy ship " + ship.Id + " healthFraction invalid");
            if (ship.Crew < -1) errors.Add("strategy ship " + ship.Id + " negative crew");
            if (!FiniteNonNegative(ship.Supplies) || !FiniteNonNegative(ship.Ammo) || !FiniteNonNegative(ship.Fuel) || !FiniteNonNegative(ship.Energy)) errors.Add("strategy ship " + ship.Id + " negative supplies");
            if (!Finite(ship.RotationRadians)) errors.Add("strategy ship " + ship.Id + " rotation not finite");
            if (!ValidPosition(ship.Position, maxR)) errors.Add("strategy ship " + ship.Id + " position outside 0.9R");
            if (ship.Cargo == null || !ValidCargo(ship.Cargo)) errors.Add("strategy ship " + ship.Id + " cargo has negative/NaN");
        }
    }

    private static bool ValidPendingUnit(string key, HashSet<int> fleetIds, HashSet<int> convoyIds, HashSet<int> livingStationIds)
    {
        if (!StrategyUnitKey.TryParse(key, out StrategyRecordKind kind, out int id)) return false;
        // 7.5.1: canonical key only (no leading zeros like F01); TryParsePairKey requires the same.
        if (!string.Equals(key, StrategyUnitKey.Text(kind, id), StringComparison.Ordinal)) return false;
        if (kind == StrategyRecordKind.Fleet) return fleetIds.Contains(id);
        if (kind == StrategyRecordKind.Convoy) return convoyIds.Contains(id);
        return livingStationIds.Contains(id);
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
        var stationIds = new HashSet<int>();
        if (strategy.Stations != null)
        {
            for (int i = 0; i < strategy.Stations.Count; i++)
            {
                StationRecord? station = strategy.Stations[i];
                if (station != null && station.DestroyedAtTick <= 0 && station.Health > 0f) stationIds.Add(station.Id);
            }
        }
        int removed = strategy.PendingPairs.RemoveAll(pair =>
        {
            if (string.IsNullOrEmpty(pair)) return false;
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) return false;
            string left = pair.Substring(0, colon);
            string right = pair.Substring(colon + 1);
            return !ValidPendingUnit(left, fleetIds, convoyIds, stationIds) || !ValidPendingUnit(right, fleetIds, convoyIds, stationIds);
        });
        // 7.6: grace/break bookkeeping for pruned pairs is dropped as well.
        strategy.PendingGrace?.RemoveAll(g => g == null || !strategy.PendingPairs.Contains(g.Pair ?? ""));
        strategy.PendingBreaks?.RemoveAll(p => string.IsNullOrEmpty(p) || !strategy.PendingPairs.Contains(p));
        return removed;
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

    private static bool Finite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static void ValidateFlowMap(SortedDictionary<int, int>? map, string name, List<string> errors)
    {
        if (map == null) { errors.Add("strategy.economy." + name + " is null"); return; }
        foreach (KeyValuePair<int, int> kv in map)
        {
            if (!FactionModel.IsKnown(kv.Key)) errors.Add("strategy.economy." + name + " unknown faction " + kv.Key);
            if (kv.Value < 0) errors.Add("strategy.economy." + name + "[" + kv.Key + "] must be >= 0");
        }
    }

    private static void ValidateFlowMap(SortedDictionary<int, float>? map, string name, List<string> errors)
    {
        if (map == null) { errors.Add("strategy.economy." + name + " is null"); return; }
        foreach (KeyValuePair<int, float> kv in map)
        {
            if (!FactionModel.IsKnown(kv.Key)) errors.Add("strategy.economy." + name + " unknown faction " + kv.Key);
            if (!Finite(kv.Value) || kv.Value < 0f) errors.Add("strategy.economy." + name + "[" + kv.Key + "] negative/not finite");
        }
    }

    private static void ValidateTuning(StrategyTuning t, List<string> errors)
    {
        if (!Finite(t.CapitulationControlShare) || t.CapitulationControlShare < 0f || t.CapitulationControlShare > 1f) errors.Add("strategy.tuning.capitulationControlShare invalid");
        if (t.CapitulationHoldTicks <= 0) errors.Add("strategy.tuning.capitulationHoldTicks must be > 0");
        if (t.MinCapitulationTick < 0) errors.Add("strategy.tuning.minCapitulationTick must be >= 0");
        if (!Finite(t.MotherShipLossPenalty) || t.MotherShipLossPenalty < 0f || t.MotherShipLossPenalty > 1f) errors.Add("strategy.tuning.motherShipLossPenalty invalid");
        if (t.FullControlResettleTicks <= 0) errors.Add("strategy.tuning.fullControlResettleTicks must be > 0");
        if (!Finite(t.ResettlementMinorShare) || t.ResettlementMinorShare < 0f || t.ResettlementMinorShare > 50f) errors.Add("strategy.tuning.resettlementMinorShare invalid");
        if (t.StationRebuildTicks < 0) errors.Add("strategy.tuning.stationRebuildTicks must be >= 0");
        if (!Finite(t.StationRebuildDefenseBonus) || t.StationRebuildDefenseBonus < 0f) errors.Add("strategy.tuning.stationRebuildDefenseBonus invalid");
        if (!Finite(t.MaxStationDefense) || t.MaxStationDefense <= 0f) errors.Add("strategy.tuning.maxStationDefense invalid");
        // Review 018: > 0.85 leaves no room above the threshold after a capture (Health clamps to 1.0 and
        // a single 0.1 siege tick would immediately re-capture); 0.85 keeps a full 0.15 safety margin.
        if (!Finite(t.StationCaptureHealth) || t.StationCaptureHealth < 0f || t.StationCaptureHealth > 0.85f) errors.Add("strategy.tuning.stationCaptureHealth invalid");
        if (!Finite(t.StationSiegeDamagePerPower) || t.StationSiegeDamagePerPower <= 0f) errors.Add("strategy.tuning.stationSiegeDamagePerPower invalid");
        if (!Finite(t.BattleControlShift) || t.BattleControlShift < 0f || t.BattleControlShift > 100f) errors.Add("strategy.tuning.battleControlShift invalid");
        if (!Finite(t.PlayerBattleAidControlShift) || t.PlayerBattleAidControlShift < 0f || t.PlayerBattleAidControlShift > 100f) errors.Add("strategy.tuning.playerBattleAidControlShift invalid");
        if (!Finite(t.StationCaptureControlShift) || t.StationCaptureControlShift < 0f || t.StationCaptureControlShift > 100f) errors.Add("strategy.tuning.stationCaptureControlShift invalid");
        if (!Finite(t.PirateRaidControlShift) || t.PirateRaidControlShift < 0f || t.PirateRaidControlShift > 100f) errors.Add("strategy.tuning.pirateRaidControlShift invalid");
        // Resettlement must be able to lower an owner from 100% below the threshold floor (75% max).
        if (!Finite(t.OwnerControlThreshold) || t.OwnerControlThreshold <= 0f || t.OwnerControlThreshold > 75f) errors.Add("strategy.tuning.ownerControlThreshold invalid");
        if (!Finite(t.PlayerThreatThresholdPower) || t.PlayerThreatThresholdPower <= 0f) errors.Add("strategy.tuning.playerThreatThresholdPower invalid");
        if (t.PlayerThreatCooldownTicks < 0) errors.Add("strategy.tuning.playerThreatCooldownTicks must be >= 0");
        // 8.1 (schema v6): Core economy tuning ranges (mirror NormalizeStage8).
        if (!Finite(t.DepositMaxOre) || t.DepositMaxOre <= 0f) errors.Add("strategy.tuning.depositMaxOre invalid");
        if (!Finite(t.DepositRegenPerTick) || t.DepositRegenPerTick < 0f) errors.Add("strategy.tuning.depositRegenPerTick invalid");
        if (t.DepositRegenDelayTicks < 0) errors.Add("strategy.tuning.depositRegenDelayTicks must be >= 0");
        if (!Finite(t.RepairSupplyPerTick) || t.RepairSupplyPerTick < 0f) errors.Add("strategy.tuning.repairSupplyPerTick invalid");
        if (!Finite(t.SalvageFraction) || t.SalvageFraction < 0f || t.SalvageFraction > 1f) errors.Add("strategy.tuning.salvageFraction invalid");
        if (!Finite(t.PriceWarModifier) || t.PriceWarModifier < 0f || t.PriceWarModifier > 1f) errors.Add("strategy.tuning.priceWarModifier invalid");
        if (!Finite(t.PricePirateModifier) || t.PricePirateModifier < 0f || t.PricePirateModifier > 1f) errors.Add("strategy.tuning.pricePirateModifier invalid");
        if (!Finite(t.PriceDeficitModifier) || t.PriceDeficitModifier < 0f || t.PriceDeficitModifier > 1f) errors.Add("strategy.tuning.priceDeficitModifier invalid");
        if (!Finite(t.PriceSurplusModifier) || t.PriceSurplusModifier < 0f || t.PriceSurplusModifier > 1f) errors.Add("strategy.tuning.priceSurplusModifier invalid");
        if (t.PriceEventWindowTicks < 0) errors.Add("strategy.tuning.priceEventWindowTicks must be >= 0");
        if (!Finite(t.PriceWarRadiusMeters) || t.PriceWarRadiusMeters < 0f) errors.Add("strategy.tuning.priceWarRadiusMeters invalid");
        if (!Finite(t.PricePirateRadiusMeters) || t.PricePirateRadiusMeters < 0f) errors.Add("strategy.tuning.pricePirateRadiusMeters invalid");
        if (!Finite(t.PriceTargetStock) || t.PriceTargetStock <= 0f) errors.Add("strategy.tuning.priceTargetStock invalid");
        if (t.ShipyardBuildTicksSmall <= 0) errors.Add("strategy.tuning.shipyardBuildTicksSmall must be > 0");
        if (t.ShipyardBuildTicksMedium <= 0) errors.Add("strategy.tuning.shipyardBuildTicksMedium must be > 0");
        if (t.ShipyardBuildTicksLarge <= 0) errors.Add("strategy.tuning.shipyardBuildTicksLarge must be > 0");
        // 8.2 fields.
        if (!Finite(t.StationDestroyLossFraction) || t.StationDestroyLossFraction < 0f || t.StationDestroyLossFraction > 1f) errors.Add("strategy.tuning.stationDestroyLossFraction invalid");
        if (!Finite(t.StationDestroyInsuranceFraction) || t.StationDestroyInsuranceFraction < 0f || t.StationDestroyInsuranceFraction > 1f) errors.Add("strategy.tuning.stationDestroyInsuranceFraction invalid");
        if (Finite(t.StationDestroyLossFraction) && Finite(t.StationDestroyInsuranceFraction) && t.StationDestroyLossFraction + t.StationDestroyInsuranceFraction > 1.0001f) errors.Add("strategy.tuning.stationDestroy loss+insurance must be <= 1");
        if (!Finite(t.StationRebuildReturnFraction) || t.StationRebuildReturnFraction < 0f || t.StationRebuildReturnFraction > 1f) errors.Add("strategy.tuning.stationRebuildReturnFraction invalid");
        if (t.ShipyardMaxNewShipsPerFaction <= 0) errors.Add("strategy.tuning.shipyardMaxNewShipsPerFaction must be > 0");
        if (t.ShipyardOrderIntervalTicks <= 0) errors.Add("strategy.tuning.shipyardOrderIntervalTicks must be > 0");
        if (!Finite(t.FactoryRateFactor) || t.FactoryRateFactor <= 0f) errors.Add("strategy.tuning.factoryRateFactor invalid");
        if (t.FactoryPeriodTicks <= 0) errors.Add("strategy.tuning.factoryPeriodTicks must be > 0");
        if (t.PricePeriodTicks <= 0) errors.Add("strategy.tuning.pricePeriodTicks must be > 0");
        // 8.3 convoy fields (mirror NormalizeStage8 defaults).
        if (t.ConvoyMinPerFaction < 0) errors.Add("strategy.tuning.convoyMinPerFaction must be >= 0");
        if (t.ConvoyMinMiningPerFaction < 0) errors.Add("strategy.tuning.convoyMinMiningPerFaction must be >= 0");
        if (t.ConvoyMaxOrdersPerFaction < 1) errors.Add("strategy.tuning.convoyMaxOrdersPerFaction must be >= 1");
        if (t.ConvoyOrderIntervalTicks <= 0) errors.Add("strategy.tuning.convoyOrderIntervalTicks must be > 0");
        if (t.ConvoyOrderTicks <= 0) errors.Add("strategy.tuning.convoyOrderTicks must be > 0");
        if (t.ConvoyMinTransports < 1 || t.ConvoyMaxTransports < t.ConvoyMinTransports || t.ConvoyMaxTransports > 8) errors.Add("strategy.tuning.convoy transports range invalid");
        if (t.ConvoyMinEscorts < 1 || t.ConvoyMaxEscorts < t.ConvoyMinEscorts || t.ConvoyMaxEscorts > 8) errors.Add("strategy.tuning.convoy escorts range invalid");
        if (t.ConvoyMaxRouteHops < 1 || t.ConvoyMaxRouteHops > 4) errors.Add("strategy.tuning.convoyMaxRouteHops invalid");
        if (!Finite(t.RouteThreatRadiusMeters) || t.RouteThreatRadiusMeters <= 0f) errors.Add("strategy.tuning.routeThreatRadiusMeters invalid");
        if (t.RouteThreatMemoryTicks < 0) errors.Add("strategy.tuning.routeThreatMemoryTicks must be >= 0");
        if (t.RouteCheckIntervalTicks <= 0) errors.Add("strategy.tuning.routeCheckIntervalTicks must be > 0");
        if (!Finite(t.PirateRegionRadiusMeters) || t.PirateRegionRadiusMeters <= 0f) errors.Add("strategy.tuning.pirateRegionRadiusMeters invalid");
        if (!Finite(t.PirateRaidChanceInPirateRegion) || t.PirateRaidChanceInPirateRegion < 0f || t.PirateRaidChanceInPirateRegion > 1f) errors.Add("strategy.tuning.pirateRaidChanceInPirateRegion invalid");
        if (!Finite(t.PirateRaidChanceElsewhere) || t.PirateRaidChanceElsewhere < 0f || t.PirateRaidChanceElsewhere > 1f) errors.Add("strategy.tuning.pirateRaidChanceElsewhere invalid");
        if (!Finite(t.PirateRaidCargoLossFraction) || t.PirateRaidCargoLossFraction < 0f || t.PirateRaidCargoLossFraction > 1f) errors.Add("strategy.tuning.pirateRaidCargoLossFraction invalid");
        if (!Finite(t.PirateBattleRobberyChanceWin) || t.PirateBattleRobberyChanceWin < 0f || t.PirateBattleRobberyChanceWin > 1f) errors.Add("strategy.tuning.pirateBattleRobberyChanceWin invalid");
        if (!Finite(t.PirateBattleRobberyChanceLose) || t.PirateBattleRobberyChanceLose < 0f || t.PirateBattleRobberyChanceLose > 1f) errors.Add("strategy.tuning.pirateBattleRobberyChanceLose invalid");
        if (!Finite(t.ConvoyRaidShipLossChance) || t.ConvoyRaidShipLossChance < 0f || t.ConvoyRaidShipLossChance > 1f) errors.Add("strategy.tuning.convoyRaidShipLossChance invalid");
        if (!Finite(t.ConvoyDistressRadiusMeters) || t.ConvoyDistressRadiusMeters <= 0f) errors.Add("strategy.tuning.convoyDistressRadiusMeters invalid");
        if (t.ConvoyRespondersMax < 0) errors.Add("strategy.tuning.convoyRespondersMax must be >= 0");
        if (t.ConvoyResponseHoldTicks < 0) errors.Add("strategy.tuning.convoyResponseHoldTicks must be >= 0");
        if (!Finite(t.ConvoyFuelPerShipPerTrip) || t.ConvoyFuelPerShipPerTrip < 0f) errors.Add("strategy.tuning.convoyFuelPerShipPerTrip invalid");
        if (!Finite(t.ConvoySuppliesPerShipPerTrip) || t.ConvoySuppliesPerShipPerTrip < 0f) errors.Add("strategy.tuning.convoySuppliesPerShipPerTrip invalid");
        // 8.4 company fields (mirror NormalizeStage8 defaults; legal zeros kept).
        if (t.CompanyStartMoney < 0) errors.Add("strategy.tuning.companyStartMoney must be >= 0");
        if (!Finite(t.CompanyTripExpensePerShip) || t.CompanyTripExpensePerShip < 0f) errors.Add("strategy.tuning.companyTripExpensePerShip invalid");
        if (t.CompanyAutoConvoyTarget < 0 || t.CompanyAutoConvoyTarget > 64) errors.Add("strategy.tuning.companyAutoConvoyTarget invalid");
        if (t.CompanyAutoIntervalTicks < 1) errors.Add("strategy.tuning.companyAutoIntervalTicks must be >= 1");
        if (!Finite(t.CompanyDockRadiusMeters) || t.CompanyDockRadiusMeters <= 0f) errors.Add("strategy.tuning.companyDockRadiusMeters invalid");
        // 8.5 market/super-engine fields (F4: bounded base price).
        if (t.MarketMidPhaseTick < 0) errors.Add("strategy.tuning.marketMidPhaseTick must be >= 0");
        if (t.MarketLatePhaseTick < t.MarketMidPhaseTick) errors.Add("strategy.tuning.marketLatePhaseTick must be >= marketMidPhaseTick");
        if (!Finite(t.SuperEngineBasePrice) || t.SuperEngineBasePrice < 1f || t.SuperEngineBasePrice > 10_000_000f) errors.Add("strategy.tuning.superEngineBasePrice invalid");
        if (!Finite(t.SuperEngineSellFraction) || t.SuperEngineSellFraction < 0f || t.SuperEngineSellFraction > 1f) errors.Add("strategy.tuning.superEngineSellFraction invalid");
        if (!Finite(t.SuperEngineReputationThreshold) || t.SuperEngineReputationThreshold < FactionModel.ReputationMin || t.SuperEngineReputationThreshold > FactionModel.ReputationMax) errors.Add("strategy.tuning.superEngineReputationThreshold invalid");
        if (t.MarketMaxPurchase < 1 || t.MarketMaxPurchase > 100) errors.Add("strategy.tuning.marketMaxPurchase invalid");
        if (!Finite(t.ConvoySuperEngineSpeedMultiplier) || t.ConvoySuperEngineSpeedMultiplier < 1f || t.ConvoySuperEngineSpeedMultiplier > 10f) errors.Add("strategy.tuning.convoySuperEngineSpeedMultiplier invalid");
        if (!Finite(t.ConvoySuperEngineSupplyMultiplier) || t.ConvoySuperEngineSupplyMultiplier < 1f || t.ConvoySuperEngineSupplyMultiplier > 10f) errors.Add("strategy.tuning.convoySuperEngineSupplyMultiplier invalid");
        if (!Finite(t.NpcConvoySuperEngineChanceMid) || t.NpcConvoySuperEngineChanceMid < 0f || t.NpcConvoySuperEngineChanceMid > 1f) errors.Add("strategy.tuning.npcConvoySuperEngineChanceMid invalid");
        if (!Finite(t.NpcConvoySuperEngineChanceLate) || t.NpcConvoySuperEngineChanceLate < 0f || t.NpcConvoySuperEngineChanceLate > 1f) errors.Add("strategy.tuning.npcConvoySuperEngineChanceLate invalid");
        // 8.6b tunnel gate economy.
        if (!Finite(t.TunnelUpkeepSuppliesPerHour) || t.TunnelUpkeepSuppliesPerHour < 0f || t.TunnelUpkeepSuppliesPerHour > 1000f) errors.Add("strategy.tuning.tunnelUpkeepSuppliesPerHour invalid");
        if (t.TunnelActivationCooldownTicks < 0 || t.TunnelActivationCooldownTicks > 108000) errors.Add("strategy.tuning.tunnelActivationCooldownTicks invalid");
        if (t.TunnelMaxActiveTunnels < 0 || t.TunnelMaxActiveTunnels > 4) errors.Add("strategy.tuning.tunnelMaxActiveTunnels invalid");
        // 8.7 wreck tuning (mirror NormalizeStage8 defaults).
        if (t.WreckLifetimeTicks < 1 || t.WreckLifetimeTicks > 1_000_000) errors.Add("strategy.tuning.wreckLifetimeTicks invalid");
        if (t.WreckSalvageDelayTicks < 0 || t.WreckSalvageDelayTicks >= t.WreckLifetimeTicks) errors.Add("strategy.tuning.wreckSalvageDelayTicks invalid");
        if (!Finite(t.WreckSalvageRadiusMeters) || t.WreckSalvageRadiusMeters < 0f || t.WreckSalvageRadiusMeters > 1_000_000f) errors.Add("strategy.tuning.wreckSalvageRadiusMeters invalid");
        if (t.MaxWrecks < 1 || t.MaxWrecks > 4096) errors.Add("strategy.tuning.maxWrecks invalid");
        if (!Finite(t.StationWreckSalvageFraction) || t.StationWreckSalvageFraction < 0f || t.StationWreckSalvageFraction > 1f) errors.Add("strategy.tuning.stationWreckSalvageFraction invalid");
    }

    private static void ValidateFactions(FactionState factions, List<string> errors)
    {
        if (factions.Reputation == null)
        {
            errors.Add("strategy.factions.reputation is null");
            return;
        }
        foreach (KeyValuePair<int, float> kv in factions.Reputation)
        {
            if (!FactionModel.IsKnown(kv.Key))
            {
                errors.Add("strategy.factions.reputation unknown faction " + kv.Key);
                continue;
            }
            if (!Finite(kv.Value) || kv.Value < FactionModel.ReputationMin || kv.Value > FactionModel.ReputationMax)
            {
                errors.Add("strategy.factions.reputation[" + kv.Key + "] out of range");
            }
        }
        // BH 8.5 (iceman M-05): every known faction must have an explicit reputation entry;
        // GetReputation returns 0 for a missing key, which would silently bypass the 8.5 market gate.
        if (factions.Reputation.Count == 0) errors.Add("strategy.factions.reputation is empty");
        else
        {
            for (int f = FactionModel.CoalitionA; f <= FactionModel.Mercenaries; f++)
            {
                if (!factions.Reputation.ContainsKey(f)) errors.Add("strategy.factions.reputation missing faction " + f);
            }
        }
    }

    private static long SectorKey(int q, int r)
    {
        return ((long)q << 32) ^ (uint)r;
    }

    private static void ValidateWar(WarState war, List<string> errors, float eventMaxR)
    {
        if (war.News == null)
        {
            errors.Add("strategy.war.news is null");
            return;
        }
        if (war.Stats == null)
        {
            errors.Add("strategy.war.stats is null");
            return;
        }
        if (war.WinnerFactionId != -1 && war.WinnerFactionId != 0 && war.WinnerFactionId != 1) errors.Add("strategy.war.winnerFactionId invalid");
        if (war.CapitulatedTick < 0) errors.Add("strategy.war.capitulatedTick negative");
        if (war.ControlBelowTicksA < 0 || war.ControlBelowTicksB < 0) errors.Add("strategy.war.controlBelowTicks negative");
        if (war.MotherShipsLostA < 0 || war.MotherShipsLostB < 0) errors.Add("strategy.war.motherShipsLost negative");
        if (war.LastBattleTick < 0) errors.Add("strategy.war.lastBattleTick negative");
        if (war.LastPlayerThreatTick < 0) errors.Add("strategy.war.lastPlayerThreatTick negative");
        if (war.LastBattleWinner < -1 || war.LastBattleWinner > 5) errors.Add("strategy.war.lastBattleWinner invalid");
        if (war.LastBattleSummary == null) errors.Add("strategy.war.lastBattleSummary is null");
        if (war.News.Count > WarState.NewsCapacity) errors.Add("strategy.war.news exceeds capacity");
        long prevNewsId = 0;
        long maxNewsId = 0;
        for (int i = 0; i < war.News.Count; i++)
        {
            WarNews news = war.News[i];
            if (news == null) { errors.Add("strategy.war.news[" + i + "] is null"); continue; }
            if (news.Id <= prevNewsId) errors.Add("strategy.war.news ids not strictly increasing at " + news.Id);
            prevNewsId = news.Id;
            if (news.Id > maxNewsId) maxNewsId = news.Id;
            if (news.Tick < 0) errors.Add("strategy.war.news[" + news.Id + "] negative tick");
            if (!Enum.IsDefined(typeof(WarNewsKind), news.Kind)) errors.Add("strategy.war.news[" + news.Id + "] invalid kind");
            if (news.Summary == null) errors.Add("strategy.war.news[" + news.Id + "] null summary");
            if (!ValidPosition(news.Position, eventMaxR)) errors.Add("strategy.war.news[" + news.Id + "] position outside world");
            if (news.FactionA != -1 && !FactionModel.IsKnown(news.FactionA)) errors.Add("strategy.war.news[" + news.Id + "] unknown factionA " + news.FactionA);
            if (news.FactionB != -1 && !FactionModel.IsKnown(news.FactionB)) errors.Add("strategy.war.news[" + news.Id + "] unknown factionB " + news.FactionB);
        }
        if (war.LastNewsId < maxNewsId) errors.Add("strategy.war.lastNewsId < max news id");
        WarStats s = war.Stats;
        if (s.Battles < 0 || s.StationsDestroyed < 0 || s.StationsBuilt < 0 || s.StationsCaptured < 0
            || s.SectorCaptures < 0 || s.SectorResettles < 0 || s.MaxFullControlTicks < 0
            || s.PlayerThreatDispatches < 0 || s.MotherShipsLost < 0 || s.Capitulations < 0)
        {
            errors.Add("strategy.war.stats has negative values");
        }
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

    /// <summary>8.3: convoy economic cargo keys must be catalog resources (ShipRecord.Cargo keeps native keys).</summary>
    private static bool ValidCargoKeys(SortedDictionary<string, float> cargo)
    {
        foreach (KeyValuePair<string, float> kv in cargo)
        {
            if (!ResourceCatalog.IsKnown(kv.Key)) return false;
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
            try
            {
                step(root);
            }
            catch (Exception ex)
            {
                // H5-6: every migration failure is reported as InvalidDataException with the step
                // so the loader never sees raw ArgumentOutOfRange/NullReference/format exceptions.
                throw new InvalidDataException("State migration " + version + "->" + (version + 1) + " failed: " + ex.Message, ex);
            }
            root["schemaVersion"] = version + 1;
        }
    }
}

public static class GlobalWarStateMigrations
{
    public static readonly IReadOnlyDictionary<int, Action<JsonObject>> Steps = new Dictionary<int, Action<JsonObject>>
    {
        [1] = MigrateV1ToV2,
        [2] = MigrateV2ToV3,
        [3] = MigrateV3ToV4,
        [4] = MigrateV4ToV5,
        [5] = MigrateV5ToV6
    };

    /// <summary>
    /// 8.1 (schema v6): v5 had no Economy block. Absent/null economy, deposits or shipOrders are
    /// normalized explicitly before deserialization (like pendingGrace in v4-&gt;v5); NormalizeStage8
    /// then backfills one full ore deposit per world asteroid field and repairs invalid tuning values.
    /// </summary>
    private static void MigrateV5ToV6(JsonObject root)
    {
        if (!root.TryGetPropertyValue("strategy", out JsonNode? strategyNode) || strategyNode is not JsonObject)
        {
            throw new InvalidDataException("State JSON v5 migration missing strategy object");
        }
        if (!root.TryGetPropertyValue("world", out JsonNode? worldNode) || worldNode is not JsonObject)
        {
            throw new InvalidDataException("State JSON v5 migration missing world object");
        }
        WorldModel world;
        try
        {
            world = WorldGenerator.DeserializeJson(worldNode.ToJsonString());
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException("State JSON v5 migration invalid world: " + ex.Message, ex);
        }
        JsonObject cleaned = ((JsonObject)strategyNode).DeepClone().AsObject();
        NormalizeStage8Json(cleaned);
        StrategyState strategy;
        try
        {
            strategy = StrategyHash.Deserialize(cleaned.ToJsonString());
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException("State JSON v5 migration invalid strategy: " + ex.Message, ex);
        }
        // 8.4: v5 had no company block; Main starts at CompanyStartMoney, non-Main must stay 0
        // (otherwise the canonical Observer save would fail ValidateState on non-Main money == 0).
        // Missing/unparsable playMode falls back to Main (= default GlobalWarPlayMode 0, same as STJ for
        // the enum); any stray company data in a v5 JSON is dropped on purpose (v5 schema has no company block).
        bool isMain = true;
        if (root.TryGetPropertyValue("playMode", out JsonNode? playModeNode) && playModeNode is JsonValue playModeValue
            && playModeValue.TryGetValue(out string? playModeText) && !string.IsNullOrEmpty(playModeText))
        {
            isMain = Enum.TryParse(playModeText, ignoreCase: true, out GlobalWarPlayMode parsedMode) && parsedMode == GlobalWarPlayMode.Main;
        }
        NormalizeStage8(strategy, world, isMain);
        strategy.Company = new CompanyState { Money = isMain ? strategy.Tuning.CompanyStartMoney : 0 };
        root["strategy"] = JsonNode.Parse(StrategyHash.CanonicalJson(strategy));
    }

    private static void NormalizeStage8Json(JsonObject strategy)
    {
        if (!strategy.TryGetPropertyValue("economy", out JsonNode? economyNode) || economyNode is not JsonObject economy)
        {
            economy = new JsonObject();
            strategy["economy"] = economy;
        }
        if (!economy.TryGetPropertyValue("deposits", out JsonNode? depositsNode) || depositsNode is not JsonArray)
        {
            economy["deposits"] = new JsonArray();
        }
        if (!economy.TryGetPropertyValue("shipOrders", out JsonNode? ordersNode) || ordersNode is not JsonArray)
        {
            economy["shipOrders"] = new JsonArray();
        }
        if (!economy.TryGetPropertyValue("nextOrderId", out JsonNode? nextNode) || nextNode == null)
        {
            economy["nextOrderId"] = 1;
        }
    }

    /// <summary>
    /// 8.1 (schema v6): backfills the Core economy block without losing progress. Only non-finite or
    /// out-of-range values are replaced with defaults (legal zeros are kept), matching ValidateTuning.
    /// </summary>
    public static void NormalizeStage8(StrategyState strategy, WorldModel world, bool isMain = true)
    {
        strategy.Tuning ??= new StrategyTuning();
        StrategyTuning t = strategy.Tuning;
        StrategyTuning d = new StrategyTuning();
        if (!float.IsFinite(t.DepositMaxOre) || t.DepositMaxOre <= 0f) t.DepositMaxOre = d.DepositMaxOre;
        if (!float.IsFinite(t.DepositRegenPerTick) || t.DepositRegenPerTick < 0f) t.DepositRegenPerTick = d.DepositRegenPerTick;
        if (t.DepositRegenDelayTicks < 0) t.DepositRegenDelayTicks = d.DepositRegenDelayTicks;
        if (!float.IsFinite(t.RepairSupplyPerTick) || t.RepairSupplyPerTick < 0f) t.RepairSupplyPerTick = d.RepairSupplyPerTick;
        if (!float.IsFinite(t.SalvageFraction) || t.SalvageFraction < 0f || t.SalvageFraction > 1f) t.SalvageFraction = d.SalvageFraction;
        if (!float.IsFinite(t.PriceWarModifier) || t.PriceWarModifier < 0f || t.PriceWarModifier > 1f) t.PriceWarModifier = d.PriceWarModifier;
        if (!float.IsFinite(t.PricePirateModifier) || t.PricePirateModifier < 0f || t.PricePirateModifier > 1f) t.PricePirateModifier = d.PricePirateModifier;
        if (!float.IsFinite(t.PriceDeficitModifier) || t.PriceDeficitModifier < 0f || t.PriceDeficitModifier > 1f) t.PriceDeficitModifier = d.PriceDeficitModifier;
        if (!float.IsFinite(t.PriceSurplusModifier) || t.PriceSurplusModifier < 0f || t.PriceSurplusModifier > 1f) t.PriceSurplusModifier = d.PriceSurplusModifier;
        if (t.PriceEventWindowTicks < 0) t.PriceEventWindowTicks = d.PriceEventWindowTicks;
        if (!float.IsFinite(t.PriceWarRadiusMeters) || t.PriceWarRadiusMeters < 0f) t.PriceWarRadiusMeters = d.PriceWarRadiusMeters;
        if (!float.IsFinite(t.PricePirateRadiusMeters) || t.PricePirateRadiusMeters < 0f) t.PricePirateRadiusMeters = d.PricePirateRadiusMeters;
        if (!float.IsFinite(t.PriceTargetStock) || t.PriceTargetStock <= 0f) t.PriceTargetStock = d.PriceTargetStock;
        if (t.ShipyardBuildTicksSmall <= 0) t.ShipyardBuildTicksSmall = d.ShipyardBuildTicksSmall;
        if (t.ShipyardBuildTicksMedium <= 0) t.ShipyardBuildTicksMedium = d.ShipyardBuildTicksMedium;
        if (t.ShipyardBuildTicksLarge <= 0) t.ShipyardBuildTicksLarge = d.ShipyardBuildTicksLarge;
        if (!float.IsFinite(t.StationDestroyLossFraction) || t.StationDestroyLossFraction < 0f || t.StationDestroyLossFraction > 1f) t.StationDestroyLossFraction = d.StationDestroyLossFraction;
        if (!float.IsFinite(t.StationDestroyInsuranceFraction) || t.StationDestroyInsuranceFraction < 0f || t.StationDestroyInsuranceFraction > 1f) t.StationDestroyInsuranceFraction = d.StationDestroyInsuranceFraction;
        if (t.StationDestroyLossFraction + t.StationDestroyInsuranceFraction > 1.0001f) { t.StationDestroyLossFraction = d.StationDestroyLossFraction; t.StationDestroyInsuranceFraction = d.StationDestroyInsuranceFraction; }
        if (!float.IsFinite(t.StationRebuildReturnFraction) || t.StationRebuildReturnFraction < 0f || t.StationRebuildReturnFraction > 1f) t.StationRebuildReturnFraction = d.StationRebuildReturnFraction;
        if (t.ShipyardMaxNewShipsPerFaction <= 0) t.ShipyardMaxNewShipsPerFaction = d.ShipyardMaxNewShipsPerFaction;
        if (t.ShipyardOrderIntervalTicks <= 0) t.ShipyardOrderIntervalTicks = d.ShipyardOrderIntervalTicks;
        if (!float.IsFinite(t.FactoryRateFactor) || t.FactoryRateFactor <= 0f) t.FactoryRateFactor = d.FactoryRateFactor;
        if (t.FactoryPeriodTicks <= 0) t.FactoryPeriodTicks = d.FactoryPeriodTicks;
        if (t.PricePeriodTicks <= 0) t.PricePeriodTicks = d.PricePeriodTicks;
        // 8.3 convoy tuning backfill (legal zeros are kept; only invalid values are replaced).
        if (t.ConvoyMinPerFaction < 0) t.ConvoyMinPerFaction = d.ConvoyMinPerFaction;
        if (t.ConvoyMinMiningPerFaction < 0) t.ConvoyMinMiningPerFaction = d.ConvoyMinMiningPerFaction;
        if (t.ConvoyMaxOrdersPerFaction < 1) t.ConvoyMaxOrdersPerFaction = d.ConvoyMaxOrdersPerFaction;
        if (t.ConvoyOrderIntervalTicks <= 0) t.ConvoyOrderIntervalTicks = d.ConvoyOrderIntervalTicks;
        if (t.ConvoyOrderTicks <= 0) t.ConvoyOrderTicks = d.ConvoyOrderTicks;
        if (t.ConvoyMinTransports < 1 || t.ConvoyMaxTransports < 1 || t.ConvoyMinTransports > 8 || t.ConvoyMaxTransports > 8 || t.ConvoyMinTransports > t.ConvoyMaxTransports)
        {
            t.ConvoyMinTransports = d.ConvoyMinTransports;
            t.ConvoyMaxTransports = d.ConvoyMaxTransports;
        }
        if (t.ConvoyMinEscorts < 1 || t.ConvoyMaxEscorts < 1 || t.ConvoyMinEscorts > 8 || t.ConvoyMaxEscorts > 8 || t.ConvoyMinEscorts > t.ConvoyMaxEscorts)
        {
            t.ConvoyMinEscorts = d.ConvoyMinEscorts;
            t.ConvoyMaxEscorts = d.ConvoyMaxEscorts;
        }
        if (t.ConvoyMaxRouteHops < 1 || t.ConvoyMaxRouteHops > 4) t.ConvoyMaxRouteHops = d.ConvoyMaxRouteHops;
        if (!float.IsFinite(t.RouteThreatRadiusMeters) || t.RouteThreatRadiusMeters <= 0f) t.RouteThreatRadiusMeters = d.RouteThreatRadiusMeters;
        if (t.RouteThreatMemoryTicks < 0) t.RouteThreatMemoryTicks = d.RouteThreatMemoryTicks;
        if (t.RouteCheckIntervalTicks <= 0) t.RouteCheckIntervalTicks = d.RouteCheckIntervalTicks;
        if (!float.IsFinite(t.PirateRegionRadiusMeters) || t.PirateRegionRadiusMeters <= 0f) t.PirateRegionRadiusMeters = d.PirateRegionRadiusMeters;
        if (!float.IsFinite(t.PirateRaidChanceInPirateRegion) || t.PirateRaidChanceInPirateRegion < 0f || t.PirateRaidChanceInPirateRegion > 1f) t.PirateRaidChanceInPirateRegion = d.PirateRaidChanceInPirateRegion;
        if (!float.IsFinite(t.PirateRaidChanceElsewhere) || t.PirateRaidChanceElsewhere < 0f || t.PirateRaidChanceElsewhere > 1f) t.PirateRaidChanceElsewhere = d.PirateRaidChanceElsewhere;
        if (!float.IsFinite(t.PirateRaidCargoLossFraction) || t.PirateRaidCargoLossFraction < 0f || t.PirateRaidCargoLossFraction > 1f) t.PirateRaidCargoLossFraction = d.PirateRaidCargoLossFraction;
        if (!float.IsFinite(t.PirateBattleRobberyChanceWin) || t.PirateBattleRobberyChanceWin < 0f || t.PirateBattleRobberyChanceWin > 1f) t.PirateBattleRobberyChanceWin = d.PirateBattleRobberyChanceWin;
        if (!float.IsFinite(t.PirateBattleRobberyChanceLose) || t.PirateBattleRobberyChanceLose < 0f || t.PirateBattleRobberyChanceLose > 1f) t.PirateBattleRobberyChanceLose = d.PirateBattleRobberyChanceLose;
        if (!float.IsFinite(t.ConvoyRaidShipLossChance) || t.ConvoyRaidShipLossChance < 0f || t.ConvoyRaidShipLossChance > 1f) t.ConvoyRaidShipLossChance = d.ConvoyRaidShipLossChance;
        if (!float.IsFinite(t.ConvoyDistressRadiusMeters) || t.ConvoyDistressRadiusMeters <= 0f) t.ConvoyDistressRadiusMeters = d.ConvoyDistressRadiusMeters;
        if (t.ConvoyRespondersMax < 0) t.ConvoyRespondersMax = d.ConvoyRespondersMax;
        if (t.ConvoyResponseHoldTicks < 0) t.ConvoyResponseHoldTicks = d.ConvoyResponseHoldTicks;
        if (!float.IsFinite(t.ConvoyFuelPerShipPerTrip) || t.ConvoyFuelPerShipPerTrip < 0f) t.ConvoyFuelPerShipPerTrip = d.ConvoyFuelPerShipPerTrip;
        if (!float.IsFinite(t.ConvoySuppliesPerShipPerTrip) || t.ConvoySuppliesPerShipPerTrip < 0f) t.ConvoySuppliesPerShipPerTrip = d.ConvoySuppliesPerShipPerTrip;
        // 8.4 company tuning backfill (legal zeros are kept; only invalid values are replaced).
        if (t.CompanyStartMoney < 0) t.CompanyStartMoney = d.CompanyStartMoney;
        if (!float.IsFinite(t.CompanyTripExpensePerShip) || t.CompanyTripExpensePerShip < 0f) t.CompanyTripExpensePerShip = d.CompanyTripExpensePerShip;
        if (t.CompanyAutoConvoyTarget < 0 || t.CompanyAutoConvoyTarget > 64) t.CompanyAutoConvoyTarget = d.CompanyAutoConvoyTarget;
        if (t.CompanyAutoIntervalTicks < 1) t.CompanyAutoIntervalTicks = d.CompanyAutoIntervalTicks;
        if (!float.IsFinite(t.CompanyDockRadiusMeters) || t.CompanyDockRadiusMeters <= 0f) t.CompanyDockRadiusMeters = d.CompanyDockRadiusMeters;
        // 8.5 market/super-engine tuning backfill.
        if (t.MarketMidPhaseTick < 0) t.MarketMidPhaseTick = d.MarketMidPhaseTick;
        if (t.MarketLatePhaseTick < t.MarketMidPhaseTick) t.MarketLatePhaseTick = Math.Max(d.MarketLatePhaseTick, t.MarketMidPhaseTick);
        if (!float.IsFinite(t.SuperEngineBasePrice) || t.SuperEngineBasePrice < 1f || t.SuperEngineBasePrice > 10_000_000f) t.SuperEngineBasePrice = d.SuperEngineBasePrice;
        if (!float.IsFinite(t.SuperEngineSellFraction) || t.SuperEngineSellFraction < 0f || t.SuperEngineSellFraction > 1f) t.SuperEngineSellFraction = d.SuperEngineSellFraction;
        if (!float.IsFinite(t.SuperEngineReputationThreshold) || t.SuperEngineReputationThreshold < FactionModel.ReputationMin || t.SuperEngineReputationThreshold > FactionModel.ReputationMax) t.SuperEngineReputationThreshold = d.SuperEngineReputationThreshold;
        if (t.MarketMaxPurchase < 1 || t.MarketMaxPurchase > 100) t.MarketMaxPurchase = d.MarketMaxPurchase;
        if (!float.IsFinite(t.ConvoySuperEngineSpeedMultiplier) || t.ConvoySuperEngineSpeedMultiplier < 1f || t.ConvoySuperEngineSpeedMultiplier > 10f) t.ConvoySuperEngineSpeedMultiplier = d.ConvoySuperEngineSpeedMultiplier;
        if (!float.IsFinite(t.ConvoySuperEngineSupplyMultiplier) || t.ConvoySuperEngineSupplyMultiplier < 1f || t.ConvoySuperEngineSupplyMultiplier > 10f) t.ConvoySuperEngineSupplyMultiplier = d.ConvoySuperEngineSupplyMultiplier;
        if (!float.IsFinite(t.NpcConvoySuperEngineChanceMid) || t.NpcConvoySuperEngineChanceMid < 0f || t.NpcConvoySuperEngineChanceMid > 1f) t.NpcConvoySuperEngineChanceMid = d.NpcConvoySuperEngineChanceMid;
        if (!float.IsFinite(t.NpcConvoySuperEngineChanceLate) || t.NpcConvoySuperEngineChanceLate < 0f || t.NpcConvoySuperEngineChanceLate > 1f) t.NpcConvoySuperEngineChanceLate = d.NpcConvoySuperEngineChanceLate;
        // 8.6b tunnel tuning backfill (legal zeros are kept; only invalid values are replaced).
        if (!float.IsFinite(t.TunnelUpkeepSuppliesPerHour) || t.TunnelUpkeepSuppliesPerHour < 0f || t.TunnelUpkeepSuppliesPerHour > 1000f) t.TunnelUpkeepSuppliesPerHour = d.TunnelUpkeepSuppliesPerHour;
        if (t.TunnelActivationCooldownTicks < 0 || t.TunnelActivationCooldownTicks > 108000) t.TunnelActivationCooldownTicks = d.TunnelActivationCooldownTicks;
        if (t.TunnelMaxActiveTunnels < 0 || t.TunnelMaxActiveTunnels > 4) t.TunnelMaxActiveTunnels = d.TunnelMaxActiveTunnels;
        // 8.7 wreck tuning backfill (legal values kept; only invalid ones replaced).
        if (t.WreckLifetimeTicks < 1 || t.WreckLifetimeTicks > 1_000_000) t.WreckLifetimeTicks = d.WreckLifetimeTicks;
        if (t.WreckSalvageDelayTicks < 0 || t.WreckSalvageDelayTicks >= t.WreckLifetimeTicks) t.WreckSalvageDelayTicks = Math.Min(d.WreckSalvageDelayTicks, Math.Max(0, t.WreckLifetimeTicks - 1));
        if (!float.IsFinite(t.WreckSalvageRadiusMeters) || t.WreckSalvageRadiusMeters < 0f || t.WreckSalvageRadiusMeters > 1_000_000f) t.WreckSalvageRadiusMeters = d.WreckSalvageRadiusMeters;
        if (t.MaxWrecks < 1 || t.MaxWrecks > 4096) t.MaxWrecks = d.MaxWrecks;
        if (!float.IsFinite(t.StationWreckSalvageFraction) || t.StationWreckSalvageFraction < 0f || t.StationWreckSalvageFraction > 1f) t.StationWreckSalvageFraction = d.StationWreckSalvageFraction;
        GlobalWarStateRules.NormalizeWrecksV6(strategy);
        GlobalWar.Core.Tunnels.TunnelSim.EnsureRecords(strategy, world);
        GlobalWar.Core.Tunnels.TunnelSim.InitializeFromStations(strategy, world, t);
        if (strategy.Company == null) strategy.Company = new CompanyState { Money = isMain ? t.CompanyStartMoney : 0 };
        strategy.Economy ??= new EconomyState();
        DepositRules.EnsureDeposits(strategy, world, t);
    }

    /// <summary>
    /// 7.6 (H5-8): v5 adds the pending-pair zone-break bookkeeping to strategy. A v4 save had none of
    /// it (pairs never broke by zone), so the step only adds explicit empty lists and keeps every
    /// other field untouched.
    /// </summary>
    private static void MigrateV4ToV5(JsonObject root)
    {
        if (!root.TryGetPropertyValue("strategy", out JsonNode? strategyNode) || strategyNode is not JsonObject strategy)
        {
            throw new InvalidDataException("State JSON v4 migration missing strategy object");
        }
        if (!strategy.ContainsKey("pendingGrace"))
        {
            strategy["pendingGrace"] = new JsonArray();
        }
        if (!strategy.ContainsKey("pendingBreaks"))
        {
            strategy["pendingBreaks"] = new JsonArray();
        }
    }

    private static void MigrateV3ToV4(JsonObject root)
    {
        if (!root.TryGetPropertyValue("strategy", out JsonNode? strategyNode) || strategyNode is not JsonObject)
        {
            throw new InvalidDataException("State JSON v3 migration missing strategy object");
        }
        if (!root.TryGetPropertyValue("world", out JsonNode? worldNode) || worldNode is not JsonObject)
        {
            throw new InvalidDataException("State JSON v3 migration missing world object");
        }
        WorldModel world;
        try
        {
            world = WorldGenerator.DeserializeJson(worldNode.ToJsonString());
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException("State JSON v3 migration invalid world: " + ex.Message, ex);
        }
        StrategyState strategy;
        try
        {
            // v3 had none of the stage 6 fields: explicit nulls for new value properties (defense,
            // controlA, tuning fields, ...) are dropped so STJ fills defaults; old nullable fields
            // (stateBytes, targetPosition, strategicPointId) behave identically when missing.
            JsonNode cleaned = strategyNode.DeepClone();
            RemoveNullProperties(cleaned);
            strategy = StrategyHash.Deserialize(cleaned.ToJsonString());
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException("State JSON v3 migration invalid strategy: " + ex.Message, ex);
        }
        NormalizeStage6(strategy, world);
        root["strategy"] = JsonNode.Parse(StrategyHash.CanonicalJson(strategy));
    }

    // Bugfix (iceman-04 major): only stage-6 (schema v4) additions may have explicit nulls in a v3
    // save (new value properties on old records / new nested objects). A null anywhere else (position,
    // health, id, enum number, ...) must stay and fail deserialization instead of silently becoming
    // the C# default (0 / Vector2.Zero), which could pass ValidateState.
    private static readonly HashSet<string> Stage6NullAllowedKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "defense", "destroyedAtTick", "targetStationId", "huntPlayer", "lastOrderTick",
        "controlA", "controlB", "fullControlTicks", "ownerSinceTick"
    };

    private static readonly HashSet<string> Stage6NewObjects = new HashSet<string>(StringComparer.Ordinal)
    {
        "factions", "tuning", "war"
    };

    private static void RemoveNullProperties(JsonNode? node, bool stage6Object = false)
    {
        if (node is JsonObject obj)
        {
            var keys = new List<string>();
            var children = new List<KeyValuePair<string, JsonNode>>();
            foreach (KeyValuePair<string, JsonNode?> kv in obj)
            {
                if (kv.Value == null)
                {
                    if (stage6Object || Stage6NullAllowedKeys.Contains(kv.Key)) keys.Add(kv.Key);
                }
                else
                {
                    children.Add(new KeyValuePair<string, JsonNode>(kv.Key, kv.Value));
                }
            }
            foreach (string key in keys) obj.Remove(key);
            foreach (KeyValuePair<string, JsonNode> child in children)
            {
                RemoveNullProperties(child.Value, stage6Object || Stage6NewObjects.Contains(child.Key));
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (JsonNode? item in arr) RemoveNullProperties(item, stage6Object);
        }
    }

    /// <summary>Backfills stage 6 fields of a v3 strategy state without losing progress.</summary>
    public static void NormalizeStage6(StrategyState strategy, WorldModel world)
    {
        strategy.Factions ??= FactionState.CreateInitial();
        if (strategy.Factions.Reputation == null)
        {
            strategy.Factions.Reputation = FactionState.CreateInitial().Reputation;
        }
        foreach (FactionDefinition def in FactionModel.All)
        {
            if (!strategy.Factions.Reputation.ContainsKey(def.Id))
            {
                strategy.Factions.Reputation[def.Id] = 0f;
            }
        }
        strategy.Tuning ??= new StrategyTuning();
        strategy.War ??= new WarState();
        strategy.War.News ??= new List<WarNews>();
        strategy.War.Stats ??= new WarStats();
        if (strategy.War.LastBattleSummary == null) strategy.War.LastBattleSummary = "";

        var worldSectors = new Dictionary<long, HexSectorState>();
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            HexSectorState ws = world.Sectors[i];
            worldSectors[((long)ws.Q << 32) ^ (uint)ws.R] = ws;
        }
        for (int i = 0; i < strategy.Stations.Count; i++)
        {
            StationRecord? station = strategy.Stations[i];
            if (station == null) continue;
            if (!(station.Defense > 0f)) station.Defense = StrategyTuning.DefaultStationDefense;
            if (station.DestroyedAtTick < 0) station.DestroyedAtTick = 0;
        }
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord? fleet = strategy.Fleets[i];
            if (fleet == null) continue;
            if (fleet.TargetStationId < 0) fleet.TargetStationId = 0;
            if (fleet.LastOrderTick < 0) fleet.LastOrderTick = 0;
        }
        for (int i = 0; i < strategy.Sectors.Count; i++)
        {
            SectorState? sector = strategy.Sectors[i];
            if (sector == null) continue;
            if (worldSectors.TryGetValue(((long)sector.Q << 32) ^ (uint)sector.R, out HexSectorState? ws))
            {
                ws.ControlByFaction.TryGetValue(FactionModel.CoalitionA, out float a);
                ws.ControlByFaction.TryGetValue(FactionModel.CoalitionB, out float b);
                // Corrupted world data (NaN/Infinity/negative) backfills as no control instead of
                // poisoning the sector and failing validation on load.
                float a100 = float.IsNaN(a) || float.IsInfinity(a) ? 0f : Math.Clamp(a * 100f, 0f, 100f);
                float b100 = float.IsNaN(b) || float.IsInfinity(b) ? 0f : Math.Clamp(b * 100f, 0f, 100f);
                sector.ControlA = a100;
                sector.ControlB = b100;
                float sum = sector.ControlA + sector.ControlB;
                if (sum > 100f && sum > 0f)
                {
                    float scale = 100f / sum;
                    sector.ControlA *= scale;
                    sector.ControlB *= scale;
                }
            }
            sector.FullControlTicks = 0;
            sector.OwnerSinceTick = 0;
            sector.OwnerFactionId = TerritoryState.ComputeOwner(sector, strategy.Tuning.OwnerControlThreshold);
        }
    }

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

    internal static bool TryGetULong(JsonObject root, string name, out ulong value)
    {
        value = 0;
        if (!root.TryGetPropertyValue(name, out JsonNode? node) || node is not JsonValue jsonValue)
        {
            return false;
        }
        return jsonValue.TryGetValue(out value);
    }

    internal static bool TryGetFloat(JsonObject root, string name, out float value)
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
    public const int CurrentSchemaVersion = 6;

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
        // Do not mutate the caller's object: a wrong schema version is a caller bug, not something to stamp over.
        if (state.SchemaVersion != CurrentSchemaVersion)
        {
            throw new InvalidDataException("Invalid state: schemaVersion must be " + CurrentSchemaVersion + ", got " + state.SchemaVersion);
        }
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
        // H5-6: validate seed/radius before any migration so corrupt legacy saves fail with
        // InvalidDataException instead of ArgumentOutOfRange/format exceptions inside migration steps.
        if (!GlobalWarStateMigrations.TryGetULong(root, "seed", out _))
        {
            throw new InvalidDataException("State JSON missing or invalid integer 'seed'");
        }
        if (!GlobalWarStateMigrations.TryGetFloat(root, "worldRadiusMeters", out float savedRadius))
        {
            throw new InvalidDataException("State JSON missing or invalid number 'worldRadiusMeters'");
        }
        List<string> radiusErrors = GlobalWarStateRules.ValidateRadius(savedRadius);
        if (radiusErrors.Count > 0)
        {
            throw new InvalidDataException("State JSON invalid worldRadiusMeters: " + string.Join("; ", radiusErrors));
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
        // H5-10: only pre-v4 saves carried pending pairs pointing at already removed units.
        // From v4 on an unknown pair is a corrupt state and must be rejected by ValidateStrategy.
        if (state.Strategy != null && version < 4)
        {
            GlobalWarStateRules.PruneUnknownPendingPairs(state.Strategy);
        }
        // T12: only legacy saves (pre-v4) may carry non-zero money in Observer/DevShow; normalize them
        // on load. A v4 save with non-zero non-Main money is corrupt and rejected by ValidateState.
        // T12-fix: 015 v4 DevShow saves still copied the player's money (SyncProfileFromGame), so DevShow
        // is normalized regardless of schema version; Observer v4 with money != 0 stays rejected.
        // 036 (iceman-b1 major): the same legacy/DevShow normalization must also clear the 8.4 company
        // wallet, else ValidateState rejects the save on strategy.company.money must be 0 for non-Main.
        if (state.Profile != null && state.Profile.Money != 0
            && Enum.IsDefined(typeof(GlobalWarPlayMode), state.PlayMode) && state.PlayMode != GlobalWarPlayMode.Main
            && (version < 4 || state.PlayMode == GlobalWarPlayMode.DevShow))
        {
            state.Profile.Money = 0;
        }
        if (Enum.IsDefined(typeof(GlobalWarPlayMode), state.PlayMode) && state.PlayMode != GlobalWarPlayMode.Main
            && (version < 4 || state.PlayMode == GlobalWarPlayMode.DevShow)
            && state.Strategy?.Company != null && state.Strategy.Company.Money != 0)
        {
            state.Strategy.Company.Money = 0;
        }
        // Review 018: older/manually edited saves may carry StationCaptureHealth in (0.85, 1]; clamp on
        // load so the new safety cap (capture margin) does not reject a save that used to be valid.
        if (state.Strategy?.Tuning != null && float.IsFinite(state.Strategy.Tuning.StationCaptureHealth) && state.Strategy.Tuning.StationCaptureHealth > 0.85f)
        {
            state.Strategy.Tuning.StationCaptureHealth = 0.85f;
        }
        // 8.2 (schema v6 without bump): a v6 save written by 8.1 lacks Stats/ShipyardBuiltByFaction/Trade*;
        // create only missing containers/keys (corrupt values are still rejected by ValidateState).
        if (state.Strategy != null)
        {
            // 036 retraction (Goldfish plan review): a v6 save without the company key deserializes
            // StrategyState.Company via its Core default initializer (new CompanyState { Money = 0 }),
            // so it is not null; 8.4 deliberately pinned that default in
            // Stage84Tests.SchemaV6_OldSaveWithoutCompany_Loads_Defaults_AndNegatives. No backfill.
            NormalizeEconomyV6(state.Strategy);
            // 8.7: unconditional backfill on every v6 load (NormalizeStage8 only runs in v5->v6 migration).
            GlobalWarStateRules.NormalizeWrecksV6(state.Strategy);
        }
        // 8.6b (reviewer): a v6 save written before 8.6b has no strategy.tunnels list; backfill it
        // here (not only on the first StrategySim.Tick) so the corridor never runs without
        // upkeep/limit/cooldown bookkeeping for a frame.
        // beam-03: an empty list (Count == 0) is as uninitialized as null for a v6 save.
        if (state.Strategy != null && (state.Strategy.Tunnels == null || state.Strategy.Tunnels.Count == 0) && state.World != null)
        {
            state.Strategy.Tuning ??= new StrategyTuning();
            GlobalWar.Core.Tunnels.TunnelSim.EnsureRecords(state.Strategy, state.World);
            GlobalWar.Core.Tunnels.TunnelSim.InitializeFromStations(state.Strategy, state.World, state.Strategy.Tuning);
        }
        var errors = GlobalWarStateRules.ValidateState(state);
        if (errors.Count > 0)
        {
            throw new InvalidDataException("Invalid state: " + string.Join("; ", errors));
        }
        return state;
    }

    /// <summary>8.2: fills missing economy containers/keys for current v6 saves (does not repair corrupt values).</summary>
    public static void NormalizeEconomyV6(StrategyState strategy)
    {
        if (strategy == null) return;
        if (strategy.Economy == null) return;
        EconomyRules.EnsureEconomy(strategy.Economy);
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
