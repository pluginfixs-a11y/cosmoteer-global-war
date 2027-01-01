using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GlobalWar.Core.AI;
using GlobalWar.Core.Company;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Territory;
using GlobalWar.Core.War;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Strategy;

public sealed class StrategyTickContext
{
    public WorldModel World { get; init; } = null!;
    /// <summary>8.2: runtime-only Q75 price snapshot cache (rebuilt every PricePeriodTicks), not serialized.</summary>
    public Dictionary<int, SortedDictionary<string, float>>? PriceCache { get; set; }
    public long PriceCacheTick { get; set; } = long.MinValue;
    public StrategyState? PriceCacheState { get; set; }
    public List<WorldVector2> PlayerAnchors { get; init; } = new List<WorldVector2>();
    public float MaterializeRadius { get; init; } = StrategyConstants.MaterializeRadiusMeters;
    public float DematerializeRadius { get; init; } = StrategyConstants.DematerializeRadiusMeters;
    /// <summary>Stage 6b (O-10): local player fleets/ships with strategic power; empty in SimHarness.</summary>
    public List<PlayerAssetInfo> PlayerAssets { get; init; } = new List<PlayerAssetInfo>();

    // Reusable per-tick scratch buffers (H4-m1): cleared at the start of every pass so a runtime
    // can keep one context instance without allocating lists/dictionaries on the strategic tick.
    public List<StationRecord> OrderedStationsScratch { get; } = new List<StationRecord>();
    public List<FleetRecord> OrderedFleetsScratch { get; } = new List<FleetRecord>();
    public List<ConvoyRecord> OrderedConvoysScratch { get; } = new List<ConvoyRecord>();
    public List<ShipRecord> OrderedShipsScratch { get; } = new List<ShipRecord>();
    public Dictionary<long, List<int>> GridScratch { get; } = new Dictionary<long, List<int>>();
    public HashSet<string> PendingScratch { get; } = new HashSet<string>(StringComparer.Ordinal);
    public HashSet<string> NearPairsScratch { get; } = new HashSet<string>(StringComparer.Ordinal);
    /// <summary>7.6: zone-broken pending pairs that left PendingPairs on this tick (runtime closes their real battles silently).</summary>
    public List<string> BrokenPendingScratch { get; } = new List<string>();
    public List<(FleetRecord, ShipRecord)> FleetShipIndexScratch { get; } = new List<(FleetRecord, ShipRecord)>();
    /// <summary>8.3: runtime-only convoy robbery alerts collected this tick for Q71/Q80 reaction.</summary>
    public List<ConvoyAlert> ConvoyAlertsScratch { get; } = new List<ConvoyAlert>();
    /// <summary>8.4: true when the player company economy is active (Main mode); false in Observer/DevShow.</summary>
    public bool CompanyActive { get; set; } = true;
    /// <summary>8.3: per-tick threat cache (threat centers + threatened station ids), not serialized.</summary>
    public long ThreatCacheTick { get; set; } = long.MinValue;
    public List<WorldVector2> ThreatCentersScratch { get; } = new List<WorldVector2>();
    public HashSet<int> ThreatenedStationsScratch { get; } = new HashSet<int>();
    // 036 (iceman-p3 major): per-tick index/destroy scratch reused instead of allocating dictionaries/lists every tick.
    public Dictionary<int, StationRecord> StationIndexScratch { get; } = new Dictionary<int, StationRecord>();
    public Dictionary<int, AsteroidFieldRecord> FieldIndexScratch { get; } = new Dictionary<int, AsteroidFieldRecord>();
    public List<FleetRecord> DestroyedFleetsScratch { get; } = new List<FleetRecord>();
    public List<ConvoyRecord> DestroyedConvoysScratch { get; } = new List<ConvoyRecord>();
    public HashSet<string> FinalPendingScratch { get; } = new HashSet<string>(StringComparer.Ordinal);
    public void ResetScratch()
    {
        OrderedStationsScratch.Clear();
        OrderedFleetsScratch.Clear();
        OrderedConvoysScratch.Clear();
        OrderedShipsScratch.Clear();
        foreach (List<int> bucket in GridScratch.Values)
        {
            bucket.Clear();
        }
        // T25: keep bucket lists for reuse; only drop the dictionary if it grew unusually large.
        if (GridScratch.Count > 8192)
        {
            GridScratch.Clear();
        }
        PendingScratch.Clear();
        NearPairsScratch.Clear();
        BrokenPendingScratch.Clear();
        FleetShipIndexScratch.Clear();
        ConvoyAlertsScratch.Clear();
        ThreatCacheTick = long.MinValue;
        ThreatCentersScratch.Clear();
        ThreatenedStationsScratch.Clear();
        StationIndexScratch.Clear();
        FieldIndexScratch.Clear();
        DestroyedFleetsScratch.Clear();
        DestroyedConvoysScratch.Clear();
        FinalPendingScratch.Clear();
    }
}

public static class StrategyConstants
{
    public const int TickSeconds = 1;
    public const float ContactMeters = 8000f;
    /// <summary>H2-m3: a pending pair with both sides pinned survives up to this distance (real ships may be chasing each other).</summary>
    public const float PinnedPendingKeepMeters = 30000f;
    public const int MaxStateBytesVersion = 2;
    public const float PatrolRadiusMeters = 25000f;
    public const float ResupplyEventThreshold = 90f;
    public const long ResupplyEventCooldownTicks = 600;
    public const float MaterializeRadiusMeters = 30000f;
    public const float DematerializeRadiusMeters = 35000f;
    public const int MinRealShipBudget = 100;
    public const int MaxRealShipBudget = 200;
    public const int RealShipBudget = 200;
    public const int CriticalOverBudgetShips = MinRealShipBudget;
    /// <summary>7.7 G2 budget tuning: cap on simultaneously pending real-battle pairs (new pairs wait).</summary>
    public const int MaxPendingPairs = 16;
    /// <summary>7.7 G2 budget tuning: cap on ships in all pending real-battle pairs together; every
    /// opened pair is guaranteed both sides materialized (no pending deadlock), so this bounds the
    /// worst-case active battle ships to RealShipBudget + CriticalOverBudgetShips.</summary>
    public const int MaxPendingShips = RealShipBudget + CriticalOverBudgetShips;
    /// <summary>7.4: separate station LOD budget (never evicts fleet ships from RealShipBudget).</summary>
    public const int StationSlotBudget = 16;
    public const float StationMaterializeRadiusMeters = 30000f;
    public const float StationDematerializeRadiusMeters = 35000f;
    public const int EventCapacity = 256;
    public const float LargeSpeed = 70f;
    public const float MediumSpeed = 90f;
    public const float SmallSpeed = 120f;
    public const float ConvoySpeed = 80f;
    /// <summary>8.3: cargo hold per transport (was hardcoded 40f in LoadCargo/LoadGood).</summary>
    public const float ConvoyHoldPerTransport = 40f;
    public const float MiningSpeed = 100f;
    public const float PirateSpeed = 110f;
    public const float StationProductionPerTick = 0.02f;
    public const float StationCap = 5000f;
    public const float SupplyDrainPerShip = 0.002f;
    public const float SupplyResupplyPerTick = 2f;
    public const float RepairPerTick = 0.01f;
    public const float MinerRatePerTransport = 0.5f;
    public const float MinerCapacityPerTransport = 200f;
    public const int LoadTicks = 30;
    public const int UnloadTicks = 30;
    public const int MiningMaxTicks = 240;
    public const int BattleCooldownTicks = 1800;
    public const int RealBattleCooldownTicks = 120;
    /// <summary>7.6: a pending real-battle pair with all anchors beyond DematerializeRadius (35 km) for this many ticks is force-broken (runtime dematerializes both sides, then auto-battle resumes after RealBattleCooldownTicks).</summary>
    public const int PendingBreakGraceTicks = 10;
}

/// <summary>One lost materialized ship (H2-m5/H4-M5 batch API).</summary>
public readonly struct ShipLoss
{
    public ShipLoss(int shipId, WorldVector2 position)
    {
        ShipId = shipId;
        Position = position;
    }

    public int ShipId { get; init; }
    public WorldVector2 Position { get; init; }
}

public static class StrategySim
{
    private const float MaxPositionFraction = 0.9f;
    private const float PinnedArrivalMeters = 2500f;

    public static void Tick(StrategyState state, StrategyTickContext ctx)
    {
        if (state == null)
        {
            throw new ArgumentNullException(nameof(state));
        }
        if (ctx == null || ctx.World == null)
        {
            throw new ArgumentNullException(nameof(ctx));
        }
        WorldModel world = ctx.World;
        float maxR = world.RadiusMeters * MaxPositionFraction;
        ctx.ResetScratch();
        state.Tick++;
        long tick = state.Tick;
        EnsureSortedLists(state);
        WarSystem.Initialize(state);
        StrategyTuning tuning = state.Tuning ??= new StrategyTuning();
        DepositRules.EnsureDeposits(state, world, tuning);
        EconomyRules.EnsureEconomy(state.Economy);
        Dictionary<int, DepositState> deposits = DepositRules.BuildIndex(state.Economy);

        // 036 (iceman-p3 major): reuse per-tick scratch indexes instead of allocating on every tick.
        Dictionary<int, StationRecord> stations = ctx.StationIndexScratch;
        stations.Clear();
        for (int i = 0; i < state.Stations.Count; i++)
        {
            stations[state.Stations[i].Id] = state.Stations[i];
        }
        TickStations(state, ctx, stations, tick);
        // 8.7: single wreck pass point - after stations rebuilt this tick, before convoys/orders.
        GlobalWar.Core.Stations.WreckRules.Tick(state, tick, tuning);
        GlobalWar.Core.Tunnels.TunnelSim.Tick(state, world, tuning, tick);

        Dictionary<int, AsteroidFieldRecord> fields = ctx.FieldIndexScratch;
        fields.Clear();
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            fields[world.AsteroidFields[i].Id] = world.AsteroidFields[i];
        }

        StrategicAI.Tick(state, ctx, stations, maxR, tick);
        TickFleets(state, ctx, stations, maxR, tick);
        DepositRules.TickDeposits(state, world, tick, tuning);
        TickConvoys(state, ctx, stations, fields, deposits, maxR, tick, tuning);

        TickContacts(state, ctx, stations, tick, maxR);
        ConvoyCycle.TickAlerts(state, ctx.ConvoyAlertsScratch, tick, tuning);
        TickStationSieges(state, ctx, stations, tick);
        PirateRespawnRules.Tick(state, world, tick);
        TerritoryState.Tick(state, world, tick);
        WarSystem.Tick(state, world, tick);

        // 8.2: shipyard cycle runs at the very end of the tick, after contacts and sieges, so new
        // fleets never fight in the tick they were built (they join next tick's passes).
        EconomyCycle.CompleteOrders(state, stations, tick, tuning);
        ConvoyCycle.CompleteConvoyOrders(state, stations, world.AsteroidFields, tick, tuning);
        int orderInterval = tuning.ShipyardOrderIntervalTicks > 0 ? tuning.ShipyardOrderIntervalTicks : 1;
        if (tick % orderInterval == 0)
        {
            Dictionary<int, SortedDictionary<string, float>> prices = EconomyCycle.Prices(state, ctx, tick, tuning);
            EconomyCycle.TryOrderShips(state, ctx.OrderedStationsScratch, prices, tick, tuning);
        }
        ConvoyCycle.TryOrderConvoys(state, ctx, stations, tick, tuning);

        // Drop any fleet/convoy whose ships were all lost (order independent: sort by id first).
        List<FleetRecord> destroyedFleets = ctx.DestroyedFleetsScratch;
        destroyedFleets.Clear();
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            if (state.Fleets[i].Ships.Count == 0)
            {
                destroyedFleets.Add(state.Fleets[i]);
            }
        }
        destroyedFleets.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < destroyedFleets.Count; i++)
        {
            FleetRecord fleet = destroyedFleets[i];
            AddEvent(state, StrategyEventKind.FleetDestroyed, fleet.FactionId, -1, fleet.Position,
                "fleet-destroyed faction=" + fleet.FactionId.ToString(CultureInfo.InvariantCulture) + " id=" + fleet.Id.ToString(CultureInfo.InvariantCulture));
            state.Fleets.Remove(fleet);
            RemovePendingForUnit(state, "F" + fleet.Id.ToString(CultureInfo.InvariantCulture));
        }
        List<ConvoyRecord> destroyedConvoys = ctx.DestroyedConvoysScratch;
        destroyedConvoys.Clear();
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            if (state.Convoys[i].Ships.Count == 0)
            {
                destroyedConvoys.Add(state.Convoys[i]);
            }
        }
        destroyedConvoys.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < destroyedConvoys.Count; i++)
        {
            ConvoyRecord convoy = destroyedConvoys[i];
            // 8.4: the removal point is the single place where a lost company convoy is counted.
            if (convoy.IsPlayerCompany && state.Company != null) state.Company.ConvoysLost++;
            ConvoyRaidRules.OnConvoyDestroyed(state, convoy);
            ConvoyRaidRules.EmitRaidEventOnce(state, convoy, state.Tick, convoy.Position,
                "convoy-lost faction=" + convoy.FactionId.ToString(CultureInfo.InvariantCulture) + " id=" + convoy.Id.ToString(CultureInfo.InvariantCulture));
            state.Convoys.Remove(convoy);
            RemovePendingForUnit(state, "C" + convoy.Id.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>8.2: state lists are canonically sorted by Id; re-sort in place if a caller shuffled them.</summary>
    private static void EnsureSortedLists(StrategyState state)
    {
        // Fail closed: null entries in a corrupt state are rejected instead of being silently dropped.
        for (int i = 0; i < state.Stations.Count; i++) if (state.Stations[i] == null) throw new InvalidOperationException("strategy state contains a null station record");
        for (int i = 0; i < state.Fleets.Count; i++) if (state.Fleets[i] == null) throw new InvalidOperationException("strategy state contains a null fleet record");
        for (int i = 0; i < state.Convoys.Count; i++) if (state.Convoys[i] == null) throw new InvalidOperationException("strategy state contains a null convoy record");
        if (!IsSorted(state.Stations, s => s.Id)) state.Stations.Sort((a, b) => a.Id.CompareTo(b.Id));
        if (!IsSorted(state.Fleets, f => f.Id)) state.Fleets.Sort((a, b) => a.Id.CompareTo(b.Id));
        if (!IsSorted(state.Convoys, c => c.Id)) state.Convoys.Sort((a, b) => a.Id.CompareTo(b.Id));
        if (state.Wrecks != null && state.Wrecks.Count > 0)
        {
            for (int i = 0; i < state.Wrecks.Count; i++) if (state.Wrecks[i] == null) throw new InvalidOperationException("strategy state contains a null wreck record");
            if (!IsSorted(state.Wrecks, w => w.Id)) state.Wrecks.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            List<ShipRecord>? ships = state.Fleets[i].Ships;
            if (ships == null) continue;
            for (int s = 0; s < ships.Count; s++) if (ships[s] == null) throw new InvalidOperationException("strategy state contains a null ship record");
            if (!IsSorted(ships, s => s.Id)) ships.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            List<ShipRecord>? ships = state.Convoys[i].Ships;
            if (ships == null) continue;
            for (int s = 0; s < ships.Count; s++) if (ships[s] == null) throw new InvalidOperationException("strategy state contains a null ship record");
            if (!IsSorted(ships, s => s.Id)) ships.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
    }

    private static bool IsSorted<T>(List<T> list, Func<T, int> id)
    {
        for (int i = 1; i < list.Count; i++)
        {
            if (id(list[i - 1]) > id(list[i])) return false;
        }
        return true;
    }

    private static void TickStations(StrategyState state, StrategyTickContext ctx, Dictionary<int, StationRecord> stations, long tick)
    {
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        // Deterministic order by station id: rebuild events/news must not depend on list order.
        List<StationRecord> ordered = ctx.OrderedStationsScratch;
        ordered.Clear();
        ordered.AddRange(state.Stations);
        ordered.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < ordered.Count; i++)
        {
            StationRecord station = ordered[i];
            if (station.DestroyedAtTick > 0)
            {
                if (tick - station.DestroyedAtTick >= tuning.StationRebuildTicks)
                {
                    station.DestroyedAtTick = 0;
                    station.Health = 1f;
                    // beam-03: a rebuilt station is a fresh one; never inherit capture immunity from its past life.
                    station.CaptureImmuneUntilTick = 0;
                    station.Defense = MathF.Min(tuning.MaxStationDefense, station.Defense + tuning.StationRebuildDefenseBonus);
                    station.Inventory = StrategyInitializer.NewStationInventory();
                    // 8.2: return the contractual share of the insured stock on rebuild (recycled metric).
                    if (station.InsuranceInventory != null)
                    {
                        float returnFraction = float.IsFinite(tuning.StationRebuildReturnFraction) ? Math.Clamp(tuning.StationRebuildReturnFraction, 0f, 1f) : 0f;
                        foreach (KeyValuePair<string, float> kv in station.InsuranceInventory)
                        {
                            if (InsuredEntryInvalid(kv.Key, kv.Value)) continue;
                            float returned = EconomyRules.Round3(kv.Value * returnFraction);
                            float added = returned > 0f ? EconomyRules.AddStock(station, kv.Key, returned, EconomyRules.OverflowCap) : 0f;
                            if (added > 0f) EconomyRules.RecordRecycled(state.Economy, kv.Key, added);
                            // Unreturned insurance share (and any overflow) is written off as lost.
                            float writtenOff = EconomyRules.Round3(kv.Value - added);
                            if (writtenOff > 0f) EconomyRules.RecordLost(state.Economy, kv.Key, writtenOff);
                        }
                        station.InsuranceInventory = null;
                    }
                    station.LastProductionTick = tick;
                    string summary = "station-built station=" + station.Id + " faction=" + station.FactionId + " defense=" + station.Defense.ToString("0.0", CultureInfo.InvariantCulture) + " tick=" + tick;
                    AddEventAt(state, tick, StrategyEventKind.StationBuilt, station.FactionId, -1, station.Position, summary);
                    WarSystem.AddNewsAt(state, tick, WarNewsKind.StationBuilt, station.FactionId, -1, station.Position, summary);
                    WarState war = state.War ??= new WarState();
                    war.Stats ??= new WarStats();
                    war.Stats.StationsBuilt++;
                }
                continue;
            }
            // 8.2: base production (produced metrics) + factories every FactoryPeriodTicks (consumed/produced).
            EconomyCycle.ApplyStationTick(state, station, tick, tuning);
        }
    }

    private static bool InsuredEntryInvalid(string key, float value)
    {
        return !ResourceCatalog.IsKnown(key) || !float.IsFinite(value) || value <= 0f;
    }

    private static void ResetOrder(FleetRecord fleet)
    {
        fleet.State = FleetState.Patrol;
        fleet.TargetPosition = null;
        fleet.TargetStationId = 0;
        fleet.HuntPlayer = false;
        fleet.ConvoyResponseUntilTick = 0;
    }


    private static void TickFleets(StrategyState state, StrategyTickContext ctx, Dictionary<int, StationRecord> stations, float maxR, long tick)
    {
        float materializeRadius = ctx.MaterializeRadius;
        // Deterministic order by fleet id: same-tick resupply/battle events must not depend on list order.
        List<FleetRecord> ordered = ctx.OrderedFleetsScratch;
        ordered.Clear();
        ordered.AddRange(state.Fleets);
        ordered.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int fi = 0; fi < ordered.Count; fi++)
        {
            FleetRecord fleet = ordered[fi];
            if (fleet.Ships.Count == 0)
            {
                continue;
            }
            // H2-M6: pinned (materialized) records still run logistics, retreat, patrol and
            // siege orders, but their abstract Position is owned by the live ship sync and never moved here.
            bool pinned = IsPinned(fleet.Ships);
            stations.TryGetValue(fleet.HomeStationId, out StationRecord? home);
            if (home != null && (home.DestroyedAtTick > 0 || home.FactionId != fleet.FactionId))
            {
                // Destroyed or captured home station cannot resupply/repair the fleet; it patrols around PatrolCenter.
                home = null;
            }
            WorldVector2 homePos = home != null ? home.Position : fleet.PatrolCenter;
            float speed = FleetSpeed(fleet.Kind);

            if (fleet.State == FleetState.Retreat)
            {
                fleet.TargetPosition = homePos;
                fleet.TargetStationId = 0;
                fleet.HuntPlayer = false;
                bool arrivedHome = MoveTowardPinned(pinned, fleet.Position, homePos, speed, out WorldVector2 homeNext);
                fleet.Position = homeNext;
                if (arrivedHome)
                {
                    fleet.State = FleetState.Patrol;
                    fleet.PatrolCenter = homePos;
                    fleet.TargetPosition = null;
                    fleet.ConvoyResponseUntilTick = 0;
                }
            }
            else if (fleet.State == FleetState.Attack && fleet.TargetStationId != 0)
            {
                if (!stations.TryGetValue(fleet.TargetStationId, out StationRecord? targetStation)
                    || targetStation.DestroyedAtTick > 0
                    || targetStation.FactionId == fleet.FactionId
                    || !WarSystem.IsHostile(state, fleet.FactionId, targetStation.FactionId))
                {
                    ResetOrder(fleet);
                }
                else
                {
                    WorldVector2 targetPos = StrategyInitializer.ClampToDisk(targetStation.Position, maxR);
                    fleet.TargetPosition = targetPos;
                    MoveTowardPinned(pinned, fleet.Position, targetPos, speed, out WorldVector2 stationNext);
                    fleet.Position = stationNext;
                }
            }
            else if (fleet.HuntPlayer && fleet.TargetPosition.HasValue)
            {
                WorldVector2 huntTarget = StrategyInitializer.ClampToDisk(fleet.TargetPosition.Value, maxR);
                fleet.TargetPosition = huntTarget;
                bool huntArrived = MoveTowardPinned(pinned, fleet.Position, huntTarget, speed, out WorldVector2 huntNext);
                fleet.Position = huntNext;
                if (huntArrived)
                {
                    // The player asset that triggered the hunt is a snapshot; once the fleet reaches it
                    // the order is spent (a new decision tick may dispatch another hunt).
                    fleet.HuntPlayer = false;
                    fleet.State = FleetState.Patrol;
                    fleet.TargetPosition = null;
                    fleet.LastOrderTick = 0;
                    fleet.ConvoyResponseUntilTick = 0;
                }
            }
            else
            {
                if (fleet.State == FleetState.Patrol)
                {
                    if ((tick + fleet.Id) % 300 == 0)
                    {
                        ulong rngSeed = state.Seed ^ (ulong)tick * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)fleet.Id;
                        var rng = new SplitMix64(rngSeed);
                        WorldVector2 target = StrategyInitializer.ClampToDisk(
                            fleet.PatrolCenter + WorldVector2.FromPolar(rng.NextFloat(0f, MathF.PI * 2f), rng.NextFloat(5000f, StrategyConstants.PatrolRadiusMeters)), maxR);
                        fleet.TargetPosition = target;
                        fleet.State = FleetState.EnRoute;
                    }
                }
                else if (fleet.TargetPosition.HasValue)
                {
                    WorldVector2 target = StrategyInitializer.ClampToDisk(fleet.TargetPosition.Value, maxR);
                    bool arrived = MoveTowardPinned(pinned, fleet.Position, target, speed, out WorldVector2 next);
                    fleet.Position = next;
                    if (arrived)
                    {
                        fleet.State = FleetState.Patrol;
                        fleet.TargetPosition = null;
                        fleet.ConvoyResponseUntilTick = 0;
                    }
                }
                else
                {
                    fleet.State = FleetState.Patrol;
                    fleet.ConvoyResponseUntilTick = 0;
                }
            }

            fleet.Position = StrategyInitializer.ClampToDisk(fleet.Position, maxR);
            float homeDist = fleet.Position.DistanceTo(homePos);
            if (home != null && homeDist <= 5000f)
            {
                float avgBeforeSupplies = AverageSupplies(fleet.Ships);
                if (avgBeforeSupplies < StrategyConstants.ResupplyEventThreshold
                    && fleet.Ships.Count > 0
                    && (fleet.LastResupplyEventTick == 0 || tick - fleet.LastResupplyEventTick >= StrategyConstants.ResupplyEventCooldownTicks))
                {
                    // Only genuinely depleted fleets (e.g. back from a long campaign/retreat) emit the
                    // event, at most once per cooldown; short home patrols refill silently.
                    fleet.LastResupplyEventTick = tick;
                    AddEvent(state, StrategyEventKind.StationResupplied, fleet.FactionId, -1, home.Position,
                        string.Format(CultureInfo.InvariantCulture, "station-resupplied station={0} fleet={1} tick={2}", home.Id, fleet.Id, tick));
                }
                float avgSupplies = ResupplyAndRepair(state, home, fleet.Ships, state.Tuning ?? new StrategyTuning());
                if (avgSupplies < 99f && fleet.State != FleetState.Attack && !fleet.HuntPlayer)
                {
                    // Stay docked until fully supplied (an active attack/hunt order is kept until its target changes).
                    fleet.State = FleetState.Patrol;
                    fleet.TargetPosition = null;
                    fleet.ConvoyResponseUntilTick = 0;
                    continue;
                }
            }
            else
            {
                DrainSupplies(fleet.Ships);
            }

            float avg = AverageSupplies(fleet.Ships);
            if (avg < 20f && home != null && fleet.State != FleetState.Retreat)
            {
                fleet.State = FleetState.Retreat;
                fleet.TargetPosition = homePos;
                fleet.TargetStationId = 0;
                fleet.HuntPlayer = false;
                fleet.ConvoyResponseUntilTick = 0;
            }
        }
    }

    private static void TickConvoys(StrategyState state, StrategyTickContext ctx, Dictionary<int, StationRecord> stations, Dictionary<int, AsteroidFieldRecord> fields, Dictionary<int, DepositState> deposits, float maxR, long tick, StrategyTuning tuning)
    {
        List<ConvoyRecord> ordered = ctx.OrderedConvoysScratch;
        ordered.Clear();
        ordered.AddRange(state.Convoys);
        ordered.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int ci = 0; ci < ordered.Count; ci++)
        {
            ConvoyRecord convoy = ordered[ci];
            if (convoy.Ships.Count == 0)
            {
                continue;
            }
            bool pinned = IsPinned(convoy.Ships);
            bool removed = false;
            if (convoy.Kind == ConvoyKind.Trade)
            {
                removed = TickTradeConvoy(state, ctx, convoy, pinned, stations, maxR, tick, tuning);
            }
            else
            {
                removed = TickMiningConvoy(state, convoy, pinned, stations, fields, deposits, maxR, tick, tuning);
            }
            if (removed) continue;
            // 8.3: single post-case point for Q81 reroute and Q74 in-transit robbery.
            // Pinned (O-8) convoys keep their run: no reroute/abort decision on materialized convoys.
            if (convoy.Kind == ConvoyKind.Trade && !pinned)
            {
                ConvoyRoutes.RerouteOnDanger(state, ctx, stations, convoy, tick, tuning);
            }
            ConvoyRaidRules.TryRobInTransit(state, convoy, tick, tuning, ctx.ConvoyAlertsScratch);
            convoy.Position = StrategyInitializer.ClampToDisk(convoy.Position, maxR);
        }
    }

    /// <summary>8.3: returns true when the convoy was removed (no endpoints) so TickConvoys skips post-case hooks.</summary>
    private static bool TickTradeConvoy(StrategyState state, StrategyTickContext ctx, ConvoyRecord convoy, bool pinned, Dictionary<int, StationRecord> stations, float maxR, long tick, StrategyTuning tuning)
    {
        bool fromOk = stations.TryGetValue(convoy.FromStationId, out StationRecord? from) && from != null;
        bool toOk = stations.TryGetValue(convoy.ToStationId, out StationRecord? to) && to != null;
        if (pinned)
        {
            // h2 (O-8): a pinned convoy of a capitulated coalition keeps its faction while its stations
            // became pirates; it may finish its run (no retargeting/removal for pinned records).
            if (!fromOk || !toOk) return false;
            if (from!.DestroyedAtTick > 0 || to!.DestroyedAtTick > 0) return false;
            if (convoy.IsPlayerCompany)
            {
                if (!CompanyRules.IsAllowedStation(state, from) || !CompanyRules.IsAllowedStation(state, to)) return false;
            }
            else if (convoy.FactionId != FactionModel.Traders && (from.FactionId != convoy.FactionId || to.FactionId != convoy.FactionId)) return false;
        }
        else
        {
            bool fromLive = fromOk && ConvoyRoutes.IsConvoyStation(state, convoy, from);
            if (!fromLive)
            {
                from = NearestLivingStationFor(state, stations, convoy, convoy.Position, convoy.ToStationId);
                if (from == null)
                {
                    // No living station of the faction: drop the convoy instead of freezing it in live counts.
                    return DropLostConvoy(state, convoy, tick, "no-endpoints");
                }
                convoy.FromStationId = from.Id;
                if (convoy.State == ConvoyState.Loading)
                {
                    // The home died while loading: never load remotely at the new station; travel there first.
                    convoy.State = ConvoyState.Returning;
                    convoy.StateTicks = 0;
                    convoy.Route.Clear();
                    convoy.RouteIndex = 0;
                }
            }
            bool toLive = toOk && ConvoyRoutes.IsConvoyStation(state, convoy, to);
            if (!toLive && !convoy.Aborted && convoy.State != ConvoyState.Returning)
            {
                if (convoy.State == ConvoyState.Loading)
                {
                    // Keep the old endpoint id (the station record still exists; validation requires a known
                    // station id). PlanTrip picks a fresh living destination on the next LoadTicks.
                    to = null;
                }
                else if (convoy.State == ConvoyState.Unloading)
                {
                    // Destination died/captured while unloading: never unload remotely; abort the trip and
                    // bring the cargo back home.
                    AbortTradeTrip(state, convoy, tuning, tick);
                    to = null;
                }
                else
                {
                    // Only a destroyed station of the convoy's own faction is retargeted; a foreign/dead-pirate
                    // endpoint (e.g. before O-8 capitulation conversion) aborts the trip and keeps the record
                    // for ConvertToPirates/RetargetStationReferences to handle.
                    bool ownStation = toOk && to != null && (convoy.IsPlayerCompany
                        ? CompanyRules.IsAllowedFaction(state, to.FactionId)
                        : ConvoyRoutes.IsFactionStation(convoy.FactionId, to.FactionId));
                    StationRecord? alt = ownStation ? NearestLivingStationFor(state, stations, convoy, convoy.Position, from.Id) : null;
                    if (alt != null)
                    {
                        convoy.ToStationId = alt.Id;
                        to = alt;
                        convoy.Route.Clear();
                        convoy.RouteIndex = 0;
                        convoy.NextRouteCheckTick = 0;
                    }
                    else
                    {
                        AbortTradeTrip(state, convoy, tuning, tick);
                        to = null;
                    }
                }
            }
        }
        switch (convoy.State)
        {
            case ConvoyState.Loading:
                convoy.StateTicks++;
                if (convoy.StateTicks >= StrategyConstants.LoadTicks)
                {
                    if (!ConvoyRoutes.PlanTrip(state, stations, convoy, ctx, tick, tuning))
                    {
                        // No destination: stay in Loading, do not charge fuel/supplies.
                        break;
                    }
                    if (stations.TryGetValue(convoy.ToStationId, out StationRecord? plannedTo) && plannedTo != null) to = plannedTo;
                    if (convoy.IsPlayerCompany)
                    {
                        // 8.4: buy cargo first (money/stock); fuel/supplies are charged only when the convoy departs.
                        // iceman-02 major: use the 600-tick Q75 price cache instead of a full rebuild per load.
                        Dictionary<int, SortedDictionary<string, float>> companyPrices = EconomyCycle.Prices(state, ctx, tick, tuning);
                        if (!CompanyCycle.LoadCompanyCargo(state, ctx, convoy, from!, tick, tuning, companyPrices))
                        {
                            // No money/stock: stay Loading and retry after another LoadTicks window
                            // (never re-run PlanTrip + price build every tick while the company waits).
                            convoy.StateTicks = 0;
                            break;
                        }
                        ConsumeTripSupplies(state, from!, convoy, tuning);
                    }
                    else
                    {
                        ConsumeTripSupplies(state, from!, convoy, tuning);
                        LoadCargo(state, ctx, convoy, from!, tick, tuning);
                    }
                    convoy.State = ConvoyState.EnRoute;
                    convoy.StateTicks = 0;
                    // 8.5 (Q118): trip duration statistics start when the convoy departs.
                    convoy.TripStartTick = tick;
                }
                break;
            case ConvoyState.EnRoute:
                StationRecord? legTarget = null;
                if (convoy.Route != null && convoy.Route.Count > 0 && convoy.RouteIndex >= 0 && convoy.RouteIndex < convoy.Route.Count)
                {
                    stations.TryGetValue(convoy.Route[convoy.RouteIndex], out legTarget);
                }
                else
                {
                    stations.TryGetValue(convoy.ToStationId, out legTarget);
                }
                bool legOk = legTarget != null && ConvoyRoutes.IsLiveStation(legTarget)
                    && (pinned || ConvoyRoutes.IsConvoyStation(state, convoy, legTarget));
                if (!legOk)
                {
                    if (pinned)
                    {
                        // O-8: a pinned convoy keeps its run; a dead/foreign hub record still gives a waypoint.
                        if (legTarget == null) break;
                    }
                    else
                    {
                        // Dead/captured hub: try an immediate safe reroute before aborting the trip.
                        convoy.NextRouteCheckTick = 0;
                        ConvoyRoutes.RerouteOnDanger(state, ctx, stations, convoy, tick, tuning);
                        if (convoy.State != ConvoyState.EnRoute) break;
                        legTarget = null;
                        if (convoy.Route != null && convoy.Route.Count > 0 && convoy.RouteIndex >= 0 && convoy.RouteIndex < convoy.Route.Count)
                        {
                            stations.TryGetValue(convoy.Route[convoy.RouteIndex], out legTarget);
                        }
                        else
                        {
                            stations.TryGetValue(convoy.ToStationId, out legTarget);
                        }
                        if (legTarget == null || !ConvoyRoutes.IsConvoyStation(state, convoy, legTarget))
                        {
                            AbortTradeTrip(state, convoy, tuning, tick);
                            break;
                        }
                    }
                }
                float tradeSpeed = ConvoyRules.SpeedWithSuperEngine(convoy, StrategyConstants.ConvoySpeed, tuning);
                bool tradeArrived = MoveTowardPinned(pinned, convoy.Position, legTarget!.Position, tradeSpeed, out WorldVector2 tradeNext);
                convoy.Position = tradeNext;
                if (tradeArrived)
                {
                    if (convoy.Route != null && convoy.Route.Count > 0 && convoy.RouteIndex < convoy.Route.Count - 1)
                    {
                        convoy.RouteIndex++;
                    }
                    else
                    {
                        // 8.5 (Q118): record trip duration split by super-engine flag.
                        if (state.Economy != null && convoy.TripStartTick > 0 && tick >= convoy.TripStartTick)
                        {
                            long dur = tick - convoy.TripStartTick;
                            if (convoy.HasSuperEngine)
                            {
                                state.Economy.SuperEngineTripsCompleted++;
                                state.Economy.SuperEngineTripTicksTotal += dur;
                            }
                            else
                            {
                                state.Economy.NormalTripsCompleted++;
                                state.Economy.NormalTripTicksTotal += dur;
                            }
                        }
                        convoy.TripStartTick = 0;
                        convoy.State = ConvoyState.Unloading;
                        convoy.StateTicks = 0;
                    }
                }
                break;
            case ConvoyState.Unloading:
                convoy.StateTicks++;
                if (convoy.StateTicks >= StrategyConstants.UnloadTicks)
                {
                    if (to != null && ConvoyRoutes.IsLiveStation(to))
                    {
                        if (convoy.IsPlayerCompany)
                        {
                            // iceman-02 major: same shared 600-tick price cache as the load path.
                            Dictionary<int, SortedDictionary<string, float>> companyPrices = EconomyCycle.Prices(state, ctx, tick, tuning);
                            CompanyCycle.UnloadCompanyCargo(state, ctx, convoy, to, tick, tuning, companyPrices);
                        }
                        else
                        {
                            UnloadCargo(state, ctx, convoy, to, tick, tuning);
                        }
                    }
                    convoy.TripCost = 0f;
                    convoy.Aborted = false;
                    convoy.State = ConvoyState.Returning;
                    convoy.StateTicks = 0;
                    convoy.Route.Clear();
                    convoy.RouteIndex = 0;
                }
                break;
            case ConvoyState.Returning:
                float returnSpeed = ConvoyRules.SpeedWithSuperEngine(convoy, StrategyConstants.ConvoySpeed, tuning);
                bool returnedArrived = MoveTowardPinned(pinned, convoy.Position, from!.Position, returnSpeed, out WorldVector2 returnedNext);
                convoy.Position = returnedNext;
                if (returnedArrived)
                {
                    convoy.TripStartTick = 0;
                    if (convoy.Aborted)
                    {
                        // 8.4: a company convoy never returns aborted cargo to the stock: the cargo stays on
                        // board (TripCost is 0, TradeCost is untouched) and departs on the next safe trip.
                        if (!convoy.IsPlayerCompany) ReturnAbortedCargo(state, ctx, convoy, from, tick, tuning);
                        convoy.Aborted = false;
                    }
                    convoy.State = ConvoyState.Loading;
                    convoy.StateTicks = 0;
                    convoy.Route.Clear();
                    convoy.RouteIndex = 0;
                }
                break;
            default:
                convoy.State = ConvoyState.Returning;
                break;
        }
        return false;
    }

    /// <summary>
    /// 8.3/8.7: drops a trade or mining convoy that has no valid endpoints/field. Company money loss is
    /// recorded for company convoys and BOTH company and NPC ships go through EconomyCycle.RecordShipLosses
    /// (iceman-03 major: previously economy salvage/lost missed dropped convoys entirely).
    /// </summary>
    private static bool DropLostConvoy(StrategyState state, ConvoyRecord convoy, long tick, string cause)
    {
        long eventTick = tick >= 0 ? tick : state.Tick;
        if (convoy.IsPlayerCompany && state.Company != null)
        {
            state.Company.ConvoysLost++;
            // R1: ships of a dropped company convoy are gone too (no NotifyShipsLost path here).
            CompanyCycle.RecordCompanyShipLosses(state, convoy.Ships);
        }
        EconomyCycle.RecordShipLosses(state, convoy.Ships, state.Tuning ?? new StrategyTuning());
        // 8.7 (iceman-08): dropped ships emit the same per-ship ShipLost event as NotifyShipsLost.
        for (int i = 0; i < convoy.Ships.Count; i++)
        {
            ShipRecord ship = convoy.Ships[i];
            if (ship == null) continue;
            AddEventAt(state, eventTick, StrategyEventKind.ShipLost, convoy.FactionId, -1, convoy.Position,
                string.Format(CultureInfo.InvariantCulture, "ship-lost convoy={0} ship={1} tick={2}", convoy.Id, ship.Id, eventTick));
        }
        ConvoyRaidRules.OnConvoyDestroyed(state, convoy);
        ConvoyRaidRules.EmitRaidEventOnce(state, convoy, tick, convoy.Position,
            "convoy-lost faction=" + convoy.FactionId.ToString(CultureInfo.InvariantCulture) + " id=" + convoy.Id.ToString(CultureInfo.InvariantCulture) + " cause=" + cause);
        state.Convoys.Remove(convoy);
        RemovePendingForUnit(state, "C" + convoy.Id.ToString(CultureInfo.InvariantCulture));
        return true;
    }

    private static StationRecord? NearestLivingStationFor(StrategyState state, Dictionary<int, StationRecord> stations, ConvoyRecord convoy, WorldVector2 pos, int excludeId)
    {
        StationRecord? best = null;
        float bestSq = float.MaxValue;
        foreach (KeyValuePair<int, StationRecord> kv in stations)
        {
            StationRecord s = kv.Value;
            if (s == null || s.Id == excludeId) continue;
            // 8.4: the player company retargets to its allowed stations only; NPC convoys keep the faction rule.
            if (!ConvoyRoutes.IsConvoyStation(state, convoy, s)) continue;
            float dSq = s.Position.DistanceSquaredTo(pos);
            if (best == null || dSq < bestSq - 1e-3f || (MathF.Abs(dSq - bestSq) <= 1e-3f && s.Id < best.Id))
            {
                best = s;
                bestSq = dSq;
            }
        }
        return best;
    }

    private static void AbortTradeTrip(StrategyState state, ConvoyRecord convoy, StrategyTuning tuning, long tick)
    {
        convoy.Aborted = true;
        convoy.State = ConvoyState.Returning;
        convoy.StateTicks = 0;
        convoy.Route.Clear();
        convoy.RouteIndex = 0;
        convoy.LastAbortedToStationId = convoy.ToStationId;
        int memory = tuning != null ? Math.Max(0, tuning.RouteThreatMemoryTicks) : 900;
        convoy.AbortedToUntilTick = tick + memory;
        convoy.TripStartTick = 0;
        if (state.Economy != null) state.Economy.ConvoysAborted++;
    }

    private static void ConsumeTripSupplies(StrategyState state, StationRecord station, ConvoyRecord convoy, StrategyTuning tuning)
    {
        int ships = convoy.Ships.Count;
        if (ships <= 0 || station == null || station.Inventory == null) return;
        float fuelPer = tuning != null && float.IsFinite(tuning.ConvoyFuelPerShipPerTrip) && tuning.ConvoyFuelPerShipPerTrip > 0f ? tuning.ConvoyFuelPerShipPerTrip : 0f;
        float suppliesPer = tuning != null && float.IsFinite(tuning.ConvoySuppliesPerShipPerTrip) && tuning.ConvoySuppliesPerShipPerTrip > 0f ? tuning.ConvoySuppliesPerShipPerTrip : 0f;
        // 8.5 (Q118): a super-engine convoy burns more trip fuel/supplies on departure.
        float factor = ConvoyRules.SupplyFactor(convoy, tuning);
        fuelPer *= factor;
        suppliesPer *= factor;
        float used = 0f;
        if (fuelPer > 0f)
        {
            float taken = EconomyRules.TakeStock(station, ResourceKind.Fuel, EconomyRules.Round3(fuelPer * ships));
            if (taken > 0f)
            {
                EconomyRules.RecordConsumed(state.Economy, ResourceKind.Fuel, taken);
                used += taken;
            }
        }
        if (suppliesPer > 0f)
        {
            float taken = EconomyRules.TakeStock(station, ResourceKind.Supplies, EconomyRules.Round3(suppliesPer * ships));
            if (taken > 0f)
            {
                EconomyRules.RecordConsumed(state.Economy, ResourceKind.Supplies, taken);
                used += taken;
            }
        }
        if (used > 0f && state.Economy != null)
        {
            if (convoy.HasSuperEngine) state.Economy.SuperEngineSupplyUsed = EconomyRules.Round3(state.Economy.SuperEngineSupplyUsed + used);
            else state.Economy.NormalSupplyUsed = EconomyRules.Round3(state.Economy.NormalSupplyUsed + used);
        }
    }

    /// <summary>8.3 Q81: abort arrival - cargo back into From (overflow lost), booked TripCost refunded from TradeCost.</summary>
    private static void ReturnAbortedCargo(StrategyState state, StrategyTickContext ctx, ConvoyRecord convoy, StationRecord from, long tick, StrategyTuning tuning)
    {
        float tripCost = float.IsFinite(convoy.TripCost) && convoy.TripCost > 0f ? convoy.TripCost : 0f;
        float lostValue = 0f;
        if (convoy.Cargo != null && convoy.Cargo.Count > 0)
        {
            Dictionary<int, SortedDictionary<string, float>> prices = EconomyCycle.Prices(state, ctx, tick, tuning);
            var keys = new List<string>(convoy.Cargo.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                if (!convoy.Cargo.TryGetValue(key, out float value) || !float.IsFinite(value) || value <= 0f) continue;
                float added = EconomyRules.AddStock(from, key, value, EconomyRules.OverflowCap);
                float lost = EconomyRules.Round3(value - added);
                if (lost > 0f)
                {
                    EconomyRules.RecordLost(state.Economy, key, lost);
                    // 8.4 (old-seam bughunt M1): the TradeCost refund is reduced by the Q75 value of the
                    // overflow cargo lost at the home station (clamped >= 0), never paying out money
                    // for goods that did not return to the stock.
                    lostValue = EconomyRules.Round2(lostValue + lost * EconomyCycle.PriceAt(prices, from.Id, key));
                }
            }
            convoy.Cargo.Clear();
        }
        float refund = MathF.Max(0f, tripCost - lostValue);
        if (refund > 0f && state.Economy != null)
        {
            state.Economy.TradeCost ??= new SortedDictionary<int, float>();
            state.Economy.TradeCost.TryGetValue(convoy.FactionId, out float cur);
            if (!float.IsFinite(cur) || cur < 0f) cur = 0f;
            state.Economy.TradeCost[convoy.FactionId] = EconomyRules.Round2(MathF.Max(0f, cur - refund));
        }
        convoy.TripCost = 0f;
    }

    /// <summary>8.7 (iceman-03 major): returns true when the convoy was dropped (no home/field).</summary>
    private static bool TickMiningConvoy(StrategyState state, ConvoyRecord convoy, bool pinned, Dictionary<int, StationRecord> stations, Dictionary<int, AsteroidFieldRecord> fields, Dictionary<int, DepositState> deposits, float maxR, long tick, StrategyTuning tuning)
    {
        bool homeOk = stations.TryGetValue(convoy.FromStationId, out StationRecord? home) && home != null;
        bool fieldOk = fields.TryGetValue(convoy.FieldId, out AsteroidFieldRecord? field) && field != null;
        if (pinned)
        {
            // Pinned (O-8) convoys keep their run; missing/dead home or field is left alone as before.
            if (!homeOk || !fieldOk || home!.DestroyedAtTick > 0) return false;
        }
        else
        {
            bool homeLive = homeOk && ConvoyRoutes.IsConvoyStation(state, convoy, home);
            if (!homeLive)
            {
                StationRecord? alt = NearestLivingStationFor(state, stations, convoy, convoy.Position, 0);
                if (alt == null)
                {
                    // No living station of the faction: never freeze the convoy in live counts.
                    return DropLostConvoy(state, convoy, tick, "no-endpoints");
                }
                // The home died/was captured while the convoy was out: retarget it, never unload remotely.
                convoy.FromStationId = alt.Id;
                home = alt;
                if (convoy.State == ConvoyState.Unloading)
                {
                    // iceman-01 major: an unloading convoy whose home was lost must travel to the new
                    // home first instead of crediting its hold to a station it is not at.
                    convoy.State = ConvoyState.Returning;
                    convoy.StateTicks = 0;
                }
            }
            if (!fieldOk)
            {
                return DropLostConvoy(state, convoy, tick, "no-field");
            }
        }
        int transports = 0;
        for (int i = 0; i < convoy.Ships.Count; i++)
        {
            if (convoy.Ships[i].Role == ShipRole.Transport)
            {
                transports++;
            }
        }
        if (transports <= 0)
        {
            transports = 1;
        }
        float capacity = StrategyConstants.MinerCapacityPerTransport * transports;
        deposits.TryGetValue(convoy.FieldId, out DepositState? deposit);
        switch (convoy.State)
        {
            case ConvoyState.EnRoute:
                if (convoy.StateTicks == 0)
                {
                    // 8.3: leaving home for the field consumes trip fuel/supplies (deficit does not block);
                    // charged once per departure, including the first trip after spawn.
                    ConsumeTripSupplies(state, home, convoy, tuning);
                    convoy.StateTicks = 1;
                }
                float toFieldSpeed = ConvoyRules.SpeedWithSuperEngine(convoy, StrategyConstants.MiningSpeed, tuning);
                bool toFieldArrived = MoveTowardPinned(pinned, convoy.Position, field.Position, toFieldSpeed, out WorldVector2 toFieldNext);
                convoy.Position = toFieldNext;
                if (toFieldArrived)
                {
                    convoy.State = ConvoyState.Loading;
                    convoy.StateTicks = 0;
                }
                break;
            case ConvoyState.Loading:
                convoy.StateTicks++;
                if (!convoy.Cargo.TryGetValue(ResourceKind.Ore, out float ore) || !float.IsFinite(ore) || ore < 0f)
                {
                    ore = 0f;
                }
                // 8.2: ore comes from the field deposit (depletes, regenerates); produced=ore mined,
                // transported=ore actually loaded (bounded by the hold).
                float gain = DepositRules.MineOre(deposit, StrategyConstants.MinerRatePerTransport * transports, tick, tuning);
                if (gain > 0f)
                {
                    float added = MathF.Min(gain, MathF.Max(0f, capacity - ore));
                    ore = MathF.Min(capacity, ore + added);
                    EconomyRules.RecordProduced(state.Economy, ResourceKind.Ore, gain);
                    EconomyRules.RecordTransported(state.Economy, ResourceKind.Ore, added);
                    float spilled = EconomyRules.Round3(gain - added);
                    if (spilled > 0f) EconomyRules.RecordLost(state.Economy, ResourceKind.Ore, spilled);
                }
                convoy.Cargo[ResourceKind.Ore] = ore;
                if (ore >= capacity - 0.001f || convoy.StateTicks >= StrategyConstants.MiningMaxTicks)
                {
                    convoy.State = ConvoyState.Returning;
                    convoy.StateTicks = 0;
                }
                break;
            case ConvoyState.Returning:
                float toHomeSpeed = ConvoyRules.SpeedWithSuperEngine(convoy, StrategyConstants.MiningSpeed, tuning);
                bool toHomeArrived = MoveTowardPinned(pinned, convoy.Position, home.Position, toHomeSpeed, out WorldVector2 toHomeNext);
                convoy.Position = toHomeNext;
                if (toHomeArrived)
                {
                    convoy.State = ConvoyState.Unloading;
                    convoy.StateTicks = 0;
                }
                break;
            case ConvoyState.Unloading:
                convoy.StateTicks++;
                if (convoy.StateTicks >= StrategyConstants.UnloadTicks)
                {
                    if (convoy.Cargo.TryGetValue(ResourceKind.Ore, out float oreUnload))
                    {
                        // 8.2: raw ore goes to the home stock (smelt factory converts ore -> iron);
                        // anything above the overflow cap is lost, not silently dropped.
                        float addedOre = EconomyRules.AddStock(home, ResourceKind.Ore, oreUnload, EconomyRules.OverflowCap);
                        float lostOre = EconomyRules.Round3(oreUnload - addedOre);
                        if (lostOre > 0f) EconomyRules.RecordLost(state.Economy, ResourceKind.Ore, lostOre);
                    }
                    convoy.Cargo.Clear();
                    // 8.3: supplies are charged once on departure in EnRoute (StateTicks == 0).
                    convoy.State = ConvoyState.EnRoute;
                    convoy.StateTicks = 0;
                }
                break;
            default:
                convoy.State = ConvoyState.EnRoute;
                break;
        }
        return false;
    }

    private static void LoadCargo(StrategyState state, StrategyTickContext ctx, ConvoyRecord convoy, StationRecord from, long tick, StrategyTuning tuning)
    {
        int transports = 0;
        for (int i = 0; i < convoy.Ships.Count; i++)
        {
            if (convoy.Ships[i].Role == ShipRole.Transport)
            {
                transports++;
            }
        }
        float capacity = StrategyConstants.ConvoyHoldPerTransport * Math.Max(1, transports);
        float perGoodCap = MathF.Max(StrategyConstants.ConvoyHoldPerTransport, capacity * 0.5f);
        Dictionary<int, SortedDictionary<string, float>> prices = EconomyCycle.Prices(state, ctx, tick, tuning);
        string[] goods = StrategyInitializer.TradeGoods;
        string goodA = goods[(int)((uint)convoy.Id % (uint)goods.Length)];
        string goodB = goods[(int)(((uint)convoy.Id + 3u) % (uint)goods.Length)];
        float booked = LoadGood(state, convoy, from, goodA, capacity, prices, perGoodCap);
        if (goodB != goodA)
        {
            // 8.1: the total hold is capacity (40 * transports), not 40*N + 20*N.
            float used = CargoTotal(convoy.Cargo);
            float remaining = capacity - used;
            if (remaining > 0f)
            {
                booked += LoadGood(state, convoy, from, goodB, MathF.Min(capacity * 0.5f, remaining), prices, perGoodCap);
            }
        }
        convoy.TripCost = EconomyRules.Round2(booked);
    }

    private static float CargoTotal(SortedDictionary<string, float> cargo)
    {
        float total = 0f;
        foreach (KeyValuePair<string, float> kv in cargo)
        {
            if (float.IsFinite(kv.Value) && kv.Value > 0f) total += kv.Value;
        }
        return total;
    }

    private static float LoadGood(StrategyState state, ConvoyRecord convoy, StationRecord from, string good, float capacity, Dictionary<int, SortedDictionary<string, float>> prices, float perGoodCap)
    {
        if (capacity <= 0f || !float.IsFinite(capacity)) return 0f;
        from.Inventory.TryGetValue(good, out float available);
        if (!float.IsFinite(available) || available <= 0f)
        {
            return 0f;
        }
        float current = convoy.Cargo.TryGetValue(good, out float c) && float.IsFinite(c) && c > 0f ? c : 0f;
        float take = MathF.Min(MathF.Min(available, capacity - current), perGoodCap);
        if (!float.IsFinite(take) || take <= 0f)
        {
            return 0f;
        }
        float taken = EconomyRules.TakeStock(from, good, take);
        if (taken <= 0f) return 0f;
        convoy.Cargo[good] = EconomyRules.Round3(current + taken);
        EconomyRules.RecordTransported(state.Economy, good, taken);
        // 8.2: the source station sells the cargo at its Q75 price.
        float booked = 0f;
        if (state.Economy != null)
        {
            booked = EconomyRules.Round2(taken * EconomyCycle.PriceAt(prices, from.Id, good));
            EconomyCycle.AddTradeCost(state.Economy, convoy.FactionId, booked);
        }
        return booked;
    }

    private static void UnloadCargo(StrategyState state, StrategyTickContext ctx, ConvoyRecord convoy, StationRecord to, long tick, StrategyTuning tuning)
    {
        Dictionary<int, SortedDictionary<string, float>> prices = EconomyCycle.Prices(state, ctx, tick, tuning);
        foreach (KeyValuePair<string, float> kv in convoy.Cargo)
        {
            if (!float.IsFinite(kv.Value) || kv.Value <= 0f) continue;
            float added = EconomyRules.AddStock(to, kv.Key, kv.Value, EconomyRules.OverflowCap);
            // 8.2: the destination station pays only for what it actually accepted (overflow is lost).
            if (state.Economy != null)
            {
                if (added > 0f) EconomyCycle.AddTradeRevenue(state.Economy, convoy.FactionId, EconomyRules.Round2(added * EconomyCycle.PriceAt(prices, to.Id, kv.Key)));
                float lost = EconomyRules.Round3(kv.Value - added);
                if (lost > 0f) EconomyRules.RecordLost(state.Economy, kv.Key, lost);
            }
        }
        convoy.Cargo.Clear();
    }
    private sealed class UnitRef
    {
        public bool IsFleet;
        public bool IsStation;
        public FleetRecord? Fleet;
        public ConvoyRecord? Convoy;
        public StationRecord? Station;
        public int Id;
        public int Faction;
        public WorldVector2 Position;

        public StrategyRecordKind Kind => IsStation ? StrategyRecordKind.Station : (IsFleet ? StrategyRecordKind.Fleet : StrategyRecordKind.Convoy);
    }

    private static void TickContacts(StrategyState state, StrategyTickContext ctx, Dictionary<int, StationRecord> stations, long tick, float maxR)
    {
        var units = new List<UnitRef>(state.Fleets.Count + state.Convoys.Count);
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord fleet = state.Fleets[i];
            if (fleet.Ships.Count == 0) continue;
            units.Add(new UnitRef { IsFleet = true, Fleet = fleet, Id = fleet.Id, Faction = fleet.FactionId, Position = fleet.Position });
        }
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            ConvoyRecord convoy = state.Convoys[i];
            if (convoy.Ships.Count == 0) continue;
            units.Add(new UnitRef { IsFleet = false, Convoy = convoy, Id = convoy.Id, Faction = convoy.FactionId, Position = convoy.Position });
        }
        // Fleet and convoy ids are separate namespaces: tie-break by kind (fleets first) so a
        // fleet and a convoy with the same id never swap depending on list order.
        units.Sort((a, b) =>
        {
            int c = a.Id.CompareTo(b.Id);
            if (c != 0) return c;
            if (a.IsFleet == b.IsFleet) return 0;
            return a.IsFleet ? -1 : 1;
        });
        if (state.PendingPairs.Count > 0)
        {
            var fleetIdSet = new HashSet<int>();
            var convoyIdSet = new HashSet<int>();
            var stationIdSet = new HashSet<int>();
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i].IsFleet)
                {
                    fleetIdSet.Add(units[i].Id);
                }
                else
                {
                    convoyIdSet.Add(units[i].Id);
                }
            }
            for (int i = 0; i < state.Stations.Count; i++)
            {
                StationRecord station = state.Stations[i];
                // Bugfix (iceman-07 major): an existing live station record keeps the pair even after the
                // runtime dematerialized its ship (IsMaterialized=false): a breaking station pair must be
                // closed by CloseCompletedBreaks, not pruned here before it can run.
                if (station.DestroyedAtTick <= 0 && station.Health > 0f)
                {
                    stationIdSet.Add(station.Id);
                }
            }
            state.PendingPairs.RemoveAll(pair => !PendingPairExists(pair, fleetIdSet, convoyIdSet, stationIdSet));
        }
        // 7.6: breaking pairs close as soon as runtime dematerialized both sides (or a side vanished),
        // before contact/zone logic: a returning anchor must never keep a broken pair in PendingPairs.
        List<string>? breakingAtStart = null;
        if (state.PendingBreaks != null && state.PendingBreaks.Count > 0)
        {
            breakingAtStart = new List<string>(state.PendingBreaks);
            CloseCompletedBreaks(state, ctx);
        }
        PrunePendingMeta(state);

        const float cell = StrategyConstants.ContactMeters;
        Dictionary<long, List<int>> grid = ctx.GridScratch;
        // T25: ResetScratch already cleared every bucket this tick; reuse the lists instead of reallocating.
        for (int i = 0; i < units.Count; i++)
        {
            long key = CellKey(units[i].Position, cell);
            if (!grid.TryGetValue(key, out List<int>? bucket))
            {
                bucket = new List<int>();
                grid[key] = bucket;
            }
            bucket.Add(i);
        }

        HashSet<string> pending = ctx.PendingScratch;
        pending.Clear();
        for (int i = 0; i < state.PendingPairs.Count; i++)
        {
            pending.Add(state.PendingPairs[i]);
        }
        // 7.7-prep (04-CORE-01/02): cap counts DISTINCT unit ships (a unit may appear in two pairs),
        // and the running total is recomputed after in-tick removals so freed capacity is reusable.
        int pendingShipTotal = PendingShipsOf(state, pending, out HashSet<string> pendingCovered);
        HashSet<string> nearPairs = ctx.NearPairsScratch;
        nearPairs.Clear();
        float contactSq = StrategyConstants.ContactMeters * StrategyConstants.ContactMeters;
        float materializeSq = ctx.MaterializeRadius * ctx.MaterializeRadius;

        var resolved = new List<(UnitRef A, UnitRef B)>();
        for (int i = 0; i < units.Count; i++)
        {
            UnitRef a = units[i];
            int cx = (int)MathF.Floor(a.Position.X / cell);
            int cy = (int)MathF.Floor(a.Position.Y / cell);
            for (int ox = -1; ox <= 1; ox++)
            {
                for (int oy = -1; oy <= 1; oy++)
                {
                    long key = ((long)(cx + ox) << 32) ^ (uint)(cy + oy);
                    if (!grid.TryGetValue(key, out List<int>? bucket))
                    {
                        continue;
                    }
                    for (int k = 0; k < bucket.Count; k++)
                    {
                        int j = bucket[k];
                        if (j <= i)
                        {
                            continue;
                        }
                        UnitRef b = units[j];
                        if (!WarSystem.IsHostile(state, a.Faction, b.Faction))
                        {
                            continue;
                        }
                        if (a.Position.DistanceSquaredTo(b.Position) > contactSq)
                        {
                            continue;
                        }
                        string pairKey = PairKey(a, b);
                        if (HasPendingBreak(state, pairKey))
                        {
                            // 7.6: pair is being force-dematerialized; keep it pending (ignoring the
                            // transition cooldown) until CloseCompletedBreaks sees both sides unpinned.
                            nearPairs.Add(pairKey);
                            continue;
                        }
                        // Bugfix (iceman-11 major): a fleet already holding a pending pair with a
                        // materialized station (real siege) must not open a second pending pair or
                        // abstract auto-battle another contact (would damage it and set a 1800-tick
                        // cooldown, breaking the siege).
                        if ((a.IsFleet && UnitLockedByOtherStationPair(pending, pairKey, KeyText(a.Kind, a.Id)))
                            || (b.IsFleet && UnitLockedByOtherStationPair(pending, pairKey, KeyText(b.Kind, b.Id))))
                        {
                            continue;
                        }
                        nearPairs.Add(pairKey);
                        long cooldownA = a.IsFleet ? a.Fleet!.NextBattleTick : a.Convoy!.NextBattleTick;
                        long cooldownB = b.IsFleet ? b.Fleet!.NextBattleTick : b.Convoy!.NextBattleTick;
                        if (tick < cooldownA || tick < cooldownB)
                        {
                            continue;
                        }
                        // A pinned (materialized) record has real ships in the sim: abstract auto-battle
                        // must never remove its records behind the real ships' back (that left stale tags
                        // and desynced StateJson). Such contacts stay pending until the real fight.
                        bool anyPinned = a.IsFleet ? IsPinned(a.Fleet!.Ships) : IsPinned(a.Convoy!.Ships);
                        if (!anyPinned)
                        {
                            anyPinned = b.IsFleet ? IsPinned(b.Fleet!.Ships) : IsPinned(b.Convoy!.Ships);
                        }
                        // 7.6: a pending real battle only exists inside the 35 km zone of some anchor.
                        bool inZone = PairInZone(ctx, a.Position, b.Position);
                        bool nearPlayer = inZone && anyPinned;
                        if (nearPlayer == false && inZone && ctx.PlayerAnchors.Count > 0)
                        {
                            WorldVector2 mid = new WorldVector2((a.Position.X + b.Position.X) * 0.5f, (a.Position.Y + b.Position.Y) * 0.5f);
                            for (int p = 0; p < ctx.PlayerAnchors.Count; p++)
                            {
                                if (ctx.PlayerAnchors[p].DistanceSquaredTo(mid) <= materializeSq)
                                {
                                    nearPlayer = true;
                                    break;
                                }
                            }
                        }
                        if (nearPlayer)
                        {
                            if (!pending.Contains(pairKey))
                            {
                                // 7.7 G2: cap simultaneous pending pairs and their distinct ships so every
                                // opened pair is guaranteed both sides materialized (no pending deadlock).
                                string aKeyText = KeyText(a.Kind, a.Id);
                                string bKeyText = KeyText(b.Kind, b.Id);
                                int addedShips = 0;
                                if (!pendingCovered.Contains(aKeyText)) addedShips += UnitShipsForPendingCap(state, a.Kind, a.Id);
                                if (!pendingCovered.Contains(bKeyText)) addedShips += UnitShipsForPendingCap(state, b.Kind, b.Id);
                                // Review round 2 minor: the cap must never strand a contact that cannot
                                // be resolved by auto-battle. Allow an oversized pair when it is the only
                                // pending pair or both sides are already pinned; multiple heavy pairs stay capped.
                                bool aPinned = a.IsFleet ? IsPinned(a.Fleet!.Ships) : IsPinned(a.Convoy!.Ships);
                                bool bPinned = b.IsFleet ? IsPinned(b.Fleet!.Ships) : IsPinned(b.Convoy!.Ships);
                                bool allowOverCap = pending.Count == 0 || (aPinned && bPinned);
                                if (pending.Count >= StrategyConstants.MaxPendingPairs
                                    || (!allowOverCap && pendingShipTotal + addedShips > StrategyConstants.MaxPendingShips))
                                {
                                    continue;
                                }
                                if (pending.Add(pairKey))
                                {
                                    pendingCovered.Add(aKeyText);
                                    pendingCovered.Add(bKeyText);
                                    pendingShipTotal += addedShips;
                                    WorldVector2 mid = new WorldVector2((a.Position.X + b.Position.X) * 0.5f, (a.Position.Y + b.Position.Y) * 0.5f);
                                    AddEvent(state, StrategyEventKind.BattlePendingReal, a.Faction, b.Faction, mid,
                                        string.Format(CultureInfo.InvariantCulture, "battle-pending tick={0} a={1} b={2} pair={3}", tick, a.Id, b.Id, pairKey));
                                }
                            }
                            continue;
                        }
                        if (anyPinned)
                        {
                            // 7.6: pinned units outside the zone (live ships awaiting dematerialization):
                            // an existing pending pair survives only through its grace window (kept via
                            // nearPairs above); never start a new pending pair and never auto-battle live ships.
                            if (pending.Contains(pairKey)) nearPairs.Add(pairKey);
                            continue;
                        }
                        if (pending.Remove(pairKey))
                        {
                            pendingShipTotal = PendingShipsOf(state, pending, out pendingCovered);
                        }
                        resolved.Add((a, b));
                    }
                }
            }
        }

        // 7.5: materialized stations never enter the contact grid or abstract auto-battle. A station
        // forms a pending real-battle pair only with a hostile fleet explicitly attacking it.
        // Bugfix (iceman-11 minor): process stations in Id order so BattlePendingReal event order/ids
        // stay deterministic regardless of the serialized list order.
        var stationOrder = new List<int>(state.Stations.Count);
        for (int s = 0; s < state.Stations.Count; s++) stationOrder.Add(s);
        stationOrder.Sort((x, y) => state.Stations[x].Id.CompareTo(state.Stations[y].Id));
        for (int so = 0; so < stationOrder.Count; so++)
        {
            StationRecord station = state.Stations[stationOrder[so]];
            if (!station.IsMaterialized || station.DestroyedAtTick > 0 || station.Health <= 0f)
            {
                continue;
            }
            for (int i = 0; i < units.Count; i++)
            {
                UnitRef fleetUnit = units[i];
                if (!fleetUnit.IsFleet)
                {
                    continue;
                }
                FleetRecord fleet = fleetUnit.Fleet!;
                if (fleet.State != FleetState.Attack || fleet.TargetStationId != station.Id || fleet.HuntPlayer)
                {
                    continue;
                }
                if (!WarSystem.IsHostile(state, station.FactionId, fleet.FactionId))
                {
                    continue;
                }
                string pairKey = PairKeyFor(StrategyRecordKind.Station, station.Id, StrategyRecordKind.Fleet, fleet.Id);
                if (HasPendingBreak(state, pairKey))
                {
                    // 7.6: breaking station pair stays pending until runtime dematerializes both sides.
                    nearPairs.Add(pairKey);
                    continue;
                }
                bool inZone = PairInZone(ctx, station.Position, fleet.Position);
                if (!inZone)
                {
                    // 7.6: an existing pending station pair survives its grace window; a new one is
                    // never opened outside the 35 km zone (the materialized station will dematerialize).
                    if (pending.Contains(pairKey)) nearPairs.Add(pairKey);
                    continue;
                }
                if (tick < fleet.NextBattleTick)
                {
                    continue; // 7.5.1: station pairs respect the fleet real-battle cooldown
                }
                string stationKeyText = StrategyUnitKey.Text(StrategyRecordKind.Station, station.Id);
                string fleetKeyText = StrategyUnitKey.Text(StrategyRecordKind.Fleet, fleet.Id);
                if (FleetCommandRules.HasOtherPendingPair(pending, fleetKeyText, stationKeyText))
                {
                    continue; // 7.5.1: a fleet already in another real battle does not open a station pair
                }
                if (station.Position.DistanceSquaredTo(fleet.Position) > contactSq)
                {
                    continue;
                }
                int addedShips = pendingCovered.Contains(fleetKeyText) ? 0 : fleet.Ships.Count;
                if (!pending.Contains(pairKey))
                {
                    // Review round 2 minor: both already-pinned sides (materialized station + pinned
                    // fleet) cannot auto-battle, and neither can the first oversized pair alone.
                    bool allowOverCap = pending.Count == 0 || (station.IsMaterialized && IsPinned(fleet.Ships));
                    if (pending.Count >= StrategyConstants.MaxPendingPairs
                        || (!allowOverCap && pendingShipTotal + addedShips > StrategyConstants.MaxPendingShips))
                    {
                        continue;
                    }
                }
                nearPairs.Add(pairKey);
                if (pending.Add(pairKey))
                {
                    pendingCovered.Add(stationKeyText);
                    pendingCovered.Add(fleetKeyText);
                    pendingShipTotal += addedShips;
                    WorldVector2 mid = new WorldVector2((station.Position.X + fleet.Position.X) * 0.5f, (station.Position.Y + fleet.Position.Y) * 0.5f);
                    AddEvent(state, StrategyEventKind.BattlePendingReal, station.FactionId, fleet.FactionId, mid,
                        string.Format(CultureInfo.InvariantCulture, "battle-pending tick={0} a={1} b={2} pair={3}", tick, station.Id, fleet.Id, pairKey));
                }
            }
        }

        foreach ((UnitRef a, UnitRef b) in resolved)
        {
            List<ShipRecord> shipsA = a.IsFleet ? a.Fleet!.Ships : a.Convoy!.Ships;
            List<ShipRecord> shipsB = b.IsFleet ? b.Fleet!.Ships : b.Convoy!.Ships;
            if (shipsA.Count == 0 || shipsB.Count == 0)
            {
                continue;
            }
            // One unit can be in contact with several enemies in the same tick. The cooldown was
            // checked before collecting pairs, so re-check it now: after its first battle a unit's
            // NextBattleTick moves into the future and stale pairs must be skipped (no double fight).
            long nextA = a.IsFleet ? a.Fleet!.NextBattleTick : a.Convoy!.NextBattleTick;
            long nextB = b.IsFleet ? b.Fleet!.NextBattleTick : b.Convoy!.NextBattleTick;
            if (tick < nextA || tick < nextB)
            {
                continue;
            }
            WorldVector2 mid = new WorldVector2((a.Position.X + b.Position.X) * 0.5f, (a.Position.Y + b.Position.Y) * 0.5f);
            long nextBattle = tick + StrategyConstants.BattleCooldownTicks;
            if (AutoBattle.RawStrength(shipsA) <= 0f || AutoBattle.RawStrength(shipsB) <= 0f)
            {
                // Zero-strength/empty records cannot fight (no winner with 0 ships / no events).
                if (a.IsFleet) a.Fleet!.NextBattleTick = nextBattle; else a.Convoy!.NextBattleTick = nextBattle;
                if (b.IsFleet) b.Fleet!.NextBattleTick = nextBattle; else b.Convoy!.NextBattleTick = nextBattle;
                continue;
            }
            // 8.4: snapshot company convoy ships before the abstract auto-battle: AutoBattle.Resolve
            // removes the lost ships without calling NotifyShipsLost, so losses are diffed after it.
            List<ShipRecord>? companySnapshot = null;
            if ((a.Convoy != null && a.Convoy.IsPlayerCompany) || (b.Convoy != null && b.Convoy.IsPlayerCompany))
            {
                companySnapshot = new List<ShipRecord>();
                if (a.Convoy != null && a.Convoy.IsPlayerCompany) companySnapshot.AddRange(a.Convoy.Ships);
                if (b.Convoy != null && b.Convoy.IsPlayerCompany) companySnapshot.AddRange(b.Convoy.Ships);
            }
            AutoBattleResult result = AutoBattle.Resolve(shipsA, a.Faction, shipsB, b.Faction, state.Seed, tick, a.Id, b.Id);
            // 8.2: abstract battle losses are salvaged/lost without adding new ShipLost events.
            EconomyCycle.RecordBattleLosses(state, result.LostShips, state.Tuning ?? new StrategyTuning());
            if (companySnapshot != null && companySnapshot.Count > 0)
            {
                var companyLost = new List<ShipRecord>();
                for (int cs = 0; cs < companySnapshot.Count; cs++)
                {
                    ShipRecord ship = companySnapshot[cs];
                    bool alive = false;
                    if (a.Convoy != null && a.Convoy.IsPlayerCompany) alive = a.Convoy.Ships.Contains(ship);
                    if (!alive && b.Convoy != null && b.Convoy.IsPlayerCompany) alive = b.Convoy.Ships.Contains(ship);
                    if (!alive) companyLost.Add(ship);
                }
                if (companyLost.Count > 1) companyLost.Sort((x, y) => x.Id.CompareTo(y.Id));
                if (companyLost.Count > 0) CompanyCycle.RecordCompanyShipLosses(state, companyLost);
            }
            // 8.4: any hostile contact of a company convoy (B before capitulation, or pirates even when the
            // robbery roll failed) raises a distress alert so Coalition A patrols react (R3; TickAlerts dedups by ConvoyId).
            if (a.Convoy != null && a.Convoy.IsPlayerCompany)
            {
                ctx.ConvoyAlertsScratch.Add(CompanyConvoyAlert(a.Convoy, b.Position));
            }
            else if (b.Convoy != null && b.Convoy.IsPlayerCompany)
            {
                ctx.ConvoyAlertsScratch.Add(CompanyConvoyAlert(b.Convoy, a.Position));
            }
            // 8.3 Q74: pirate vs convoy robbery uses the same rule as real battles.
            if (a.Convoy != null && !b.IsStation && b.Faction == StrategyFactions.Pirates)
            {
                ConvoyRaidRules.RollBattleRobbery(state, a.Convoy, b.Id, result.Winner == StrategyFactions.Pirates, tick, state.Tuning ?? new StrategyTuning(), ctx.ConvoyAlertsScratch);
            }
            else if (b.Convoy != null && !a.IsStation && a.Faction == StrategyFactions.Pirates)
            {
                ConvoyRaidRules.RollBattleRobbery(state, b.Convoy, a.Id, result.Winner == StrategyFactions.Pirates, tick, state.Tuning ?? new StrategyTuning(), ctx.ConvoyAlertsScratch);
            }
            if (a.IsFleet) a.Fleet!.NextBattleTick = nextBattle; else a.Convoy!.NextBattleTick = nextBattle;
            if (b.IsFleet) b.Fleet!.NextBattleTick = nextBattle; else b.Convoy!.NextBattleTick = nextBattle;
            AddEvent(state, StrategyEventKind.BattleResolved, a.Faction, b.Faction, mid, result.Summary);
            int loserFaction = result.Winner == a.Faction ? b.Faction : a.Faction;
            TerritoryState.OnBattle(state, ctx.World, mid, tick, result.Winner, loserFaction);
            WarSystem.RecordBattle(state, tick, result.Winner, loserFaction, mid, result.Summary);
            RetreatIfBroken(a, result.RawPowerA, result.RawPowerB, result.Winner, stations);
            RetreatIfBroken(b, result.RawPowerB, result.RawPowerA, result.Winner, stations);
        }

        // H2-m3: once both sides of a pending pair are pinned (real ships fighting), the pair is
        // held while the live ships are still within PinnedPendingKeepMeters, even outside the 8 km
        // contact radius (the pair is closed by ResolveRealBattle, ship loss or drifting >30 km).
        Dictionary<string, UnitRef>? unitByKey = null;
        if (pending.Count > 0)
        {
            unitByKey = new Dictionary<string, UnitRef>(StringComparer.Ordinal);
            for (int i = 0; i < units.Count; i++)
            {
                unitByKey[KeyText(units[i].Kind, units[i].Id)] = units[i];
            }
            for (int i = 0; i < state.Stations.Count; i++)
            {
                StationRecord station = state.Stations[i];
                if (station.IsMaterialized && station.DestroyedAtTick <= 0 && station.Health > 0f)
                {
                    unitByKey[StrategyUnitKey.Text(StrategyRecordKind.Station, station.Id)] = new UnitRef
                    {
                        IsStation = true,
                        Station = station,
                        Id = station.Id,
                        Faction = station.FactionId,
                        Position = station.Position
                    };
                }
            }
            float keepSq = StrategyConstants.PinnedPendingKeepMeters * StrategyConstants.PinnedPendingKeepMeters;
            foreach (string pair in pending)
            {
                if (nearPairs.Contains(pair))
                {
                    continue;
                }
                if (!TryParsePairKey(pair, out StrategyRecordKind kindA, out int idA, out StrategyRecordKind kindB, out int idB))
                {
                    continue;
                }
                if (!unitByKey.TryGetValue(KeyText(kindA, idA), out UnitRef? ua)
                    || !unitByKey.TryGetValue(KeyText(kindB, idB), out UnitRef? ub))
                {
                    continue;
                }
                if (!IsPinnedUnit(ua) || !IsPinnedUnit(ub))
                {
                    continue;
                }
                // Bugfix (iceman-11 major): a station pair respects the fleet's battle cooldown even
                // while held by the pinned keep-block (creation/capture already check it). A 7.6
                // breaking station pair never reaches this block: the station contact branch keeps it
                // in nearPairs unconditionally while it is in PendingBreaks.
                if (ua.IsStation && ub.IsFleet && ub.Fleet != null && tick < ub.Fleet.NextBattleTick) continue;
                if (ub.IsStation && ua.IsFleet && ua.Fleet != null && tick < ua.Fleet.NextBattleTick) continue;
                if (!WarSystem.IsHostile(state, ua.Faction, ub.Faction)
                    || ua.Position.DistanceSquaredTo(ub.Position) > keepSq)
                {
                    continue;
                }
                // A station pair is kept only while the fleet still explicitly attacks this station.
                if (ua.IsStation && !StationPairAttacking(ua.Station!, ub))
                {
                    continue;
                }
                if (ub.IsStation && !StationPairAttacking(ub.Station!, ua))
                {
                    continue;
                }
                // 7.5.1: a fleet already in another real battle must not keep a station pair open.
                if (ua.IsStation && HasOtherPendingPair(pending, ub, ua))
                {
                    continue;
                }
                if (ub.IsStation && HasOtherPendingPair(pending, ua, ub))
                {
                    continue;
                }
                nearPairs.Add(pair);
            }
        }
        // Bugfix (iceman-09 minor): a pair already marked PendingBreaks must stay pending until
        // CloseCompletedBreaks sees both sides unpinned, regardless of hostility (capitulation),
        // station order resets or the transition cooldown; otherwise the break path would drop it as
        // if it were a normal separation.
        if (state.PendingBreaks != null && state.PendingBreaks.Count > 0)
        {
            for (int i = 0; i < state.PendingBreaks.Count; i++)
            {
                string breakingPair = state.PendingBreaks[i] ?? "";
                if (breakingPair.Length > 0 && pending.Contains(breakingPair)) nearPairs.Add(breakingPair);
            }
        }
        // Pending pairs survive while the two records remain in contact range (or pinned within
        // PinnedPendingKeepMeters); separated or empty records drop out of PendingPairs.
        pending.IntersectWith(nearPairs);
        pendingShipTotal = PendingShipsOf(state, pending, out pendingCovered);
        PrunePendingMeta(state);
        // 7.6: grace window and zone break for surviving pending pairs (deterministic pair order).
        if (pending.Count > 0 && unitByKey != null)
        {
            var sortedPairs = new List<string>(pending);
            sortedPairs.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sortedPairs.Count; i++)
            {
                string pair = sortedPairs[i];
                if (HasPendingBreak(state, pair))
                {
                    continue; // already breaking: waits for runtime force-dematerialization
                }
                if (!TryParsePairKey(pair, out StrategyRecordKind kindA, out int idA, out StrategyRecordKind kindB, out int idB))
                {
                    continue;
                }
                if (!unitByKey.TryGetValue(KeyText(kindA, idA), out UnitRef? ua)
                    || !unitByKey.TryGetValue(KeyText(kindB, idB), out UnitRef? ub))
                {
                    continue;
                }
                if (PairInZone(ctx, ua.Position, ub.Position))
                {
                    SetPendingGrace(state, pair, 0);
                    continue;
                }
                int ticks = GetPendingGrace(state, pair) + 1;
                if (ticks >= StrategyConstants.PendingBreakGraceTicks)
                {
                    // 7.6: grace exceeded - mark the pair breaking and set the single transition
                    // cooldown (RealBattleCooldownTicks) on both fleet/convoy sides. The pair stays in
                    // PendingPairs until runtime dematerializes both sides (IsPinned false).
                    AddPendingBreak(state, pair);
                    long transitionCooldown = tick + StrategyConstants.RealBattleCooldownTicks;
                    if (ua.IsFleet) ua.Fleet!.NextBattleTick = transitionCooldown;
                    else if (!ua.IsStation) ua.Convoy!.NextBattleTick = transitionCooldown;
                    if (ub.IsFleet) ub.Fleet!.NextBattleTick = transitionCooldown;
                    else if (!ub.IsStation) ub.Convoy!.NextBattleTick = transitionCooldown;
                }
                else
                {
                    SetPendingGrace(state, pair, ticks);
                }
            }
        }
        // 036 (iceman-p3 major): sort the existing PendingPairs list in place instead of LINQ
        // OrderBy(...).ToList() on every tick (identical sorted content and list ownership).
        state.PendingPairs.Clear();
        foreach (string pair in pending)
        {
            state.PendingPairs.Add(pair);
        }
        state.PendingPairs.Sort(StringComparer.Ordinal);
        // 7.6: breaking pairs that left PendingPairs this tick (dematerialized earlier in the tick or
        // separated/vanished while breaking) are reported to the runtime for a silent battle close.
        if (breakingAtStart != null)
        {
            HashSet<string> finalPending = ctx.FinalPendingScratch;
            finalPending.Clear();
            for (int i = 0; i < state.PendingPairs.Count; i++) finalPending.Add(state.PendingPairs[i]);
            for (int i = 0; i < breakingAtStart.Count; i++)
            {
                string pair = breakingAtStart[i] ?? "";
                if (pair.Length == 0 || finalPending.Contains(pair)) continue;
                if (!ctx.BrokenPendingScratch.Contains(pair)) ctx.BrokenPendingScratch.Add(pair);
            }
        }
        if (ctx.BrokenPendingScratch.Count > 1)
        {
            ctx.BrokenPendingScratch.Sort(StringComparer.Ordinal);
        }
        PrunePendingMeta(state);
    }

    private static List<ShipRecord> ShipsOf(UnitRef unit)
    {
        return unit.IsFleet ? unit.Fleet!.Ships : unit.Convoy!.Ships;
    }

    /// <summary>7.7 G2: distinct ships currently covered by pending pairs (0 for stations);
    /// <paramref name="covered"/> receives the deduplicated unit keys for incremental cap checks.</summary>
    private static int PendingShipsOf(StrategyState state, HashSet<string> pending, out HashSet<string> covered)
    {
        covered = new HashSet<string>(StringComparer.Ordinal);
        if (pending.Count == 0)
        {
            return 0;
        }
        int total = 0;
        foreach (string pair in pending)
        {
            if (!TryParsePairKey(pair, out StrategyRecordKind ka, out int ia, out StrategyRecordKind kb, out int ib))
            {
                continue;
            }
            if (covered.Add(KeyText(ka, ia)))
            {
                total += UnitShipsForPendingCap(state, ka, ia);
            }
            if (covered.Add(KeyText(kb, ib)))
            {
                total += UnitShipsForPendingCap(state, kb, ib);
            }
        }
        return total;
    }

    private static int UnitShipsForPendingCap(StrategyState state, StrategyRecordKind kind, int id)
    {
        if (kind == StrategyRecordKind.Station)
        {
            return 0;
        }
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < state.Fleets.Count; i++) if (state.Fleets[i].Id == id) return state.Fleets[i].Ships.Count;
            return 0;
        }
        for (int i = 0; i < state.Convoys.Count; i++) if (state.Convoys[i].Id == id) return state.Convoys[i].Ships.Count;
        return 0;
    }

    private static bool IsPinnedUnit(UnitRef unit)
    {
        if (unit.IsStation)
        {
            return unit.Station != null && unit.Station.IsMaterialized;
        }
        return IsPinned(ShipsOf(unit));
    }

    private static bool HasOtherPendingPair(HashSet<string> pending, UnitRef fleet, UnitRef station)
    {
        if (!fleet.IsFleet || fleet.Fleet == null) return false;
        string fleetKey = StrategyUnitKey.Text(StrategyRecordKind.Fleet, fleet.Id);
        string stationKey = StrategyUnitKey.Text(StrategyRecordKind.Station, station.Id);
        return FleetCommandRules.HasOtherPendingPair(pending, fleetKey, stationKey);
    }

    /// <summary>Bugfix (iceman-11 major): true when the fleet key is a side of a pending pair other
    /// than <paramref name="pairKey"/> whose other side is a station (materialized real siege).</summary>
    private static bool UnitLockedByOtherStationPair(HashSet<string> pending, string pairKey, string unitKey)
    {
        foreach (string pair in pending)
        {
            if (pair == null || pair == pairKey) continue;
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) continue;
            string left = pair.Substring(0, colon);
            string right = pair.Substring(colon + 1);
            if (left == unitKey)
            {
                if (right.Length > 0 && right[0] == 'S') return true;
            }
            else if (right == unitKey)
            {
                if (left.Length > 0 && left[0] == 'S') return true;
            }
        }
        return false;
    }

    private static bool StationPairAttacking(StationRecord station, UnitRef other)
    {
        return other.IsFleet
            && other.Fleet != null
            && other.Fleet.State == FleetState.Attack
            && other.Fleet.TargetStationId == station.Id
            && !other.Fleet.HuntPlayer;
    }

    private static string KeyText(StrategyRecordKind kind, int id)
    {
        return StrategyUnitKey.Text(kind, id);
    }

    private static void RetreatIfBroken(UnitRef unit, float ownRaw, float otherRaw, int winnerFaction, Dictionary<int, StationRecord> stations)
    {
        if (winnerFaction == unit.Faction || otherRaw <= 0f)
        {
            return;
        }
        float ratio = ownRaw / otherRaw;
        if (ratio >= AutoBattle.RetreatThreshold)
        {
            return;
        }
        if (unit.IsFleet && unit.Fleet != null)
        {
            FleetRecord fleet = unit.Fleet;
            stations.TryGetValue(fleet.HomeStationId, out StationRecord? home);
            fleet.State = FleetState.Retreat;
            fleet.RetreatTicks = 0;
            fleet.TargetPosition = home != null ? home.Position : fleet.PatrolCenter;
            fleet.TargetStationId = 0;
            fleet.HuntPlayer = false;
            fleet.LastOrderTick = 0;
        }
        else if (unit.Convoy != null)
        {
            unit.Convoy.State = ConvoyState.Returning;
            unit.Convoy.StateTicks = 0;
        }
    }

    private static void TickStationSieges(StrategyState state, StrategyTickContext ctx, Dictionary<int, StationRecord> stations, long tick)
    {
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        float siegeRange = StrategyConstants.ContactMeters;
        float siegeRangeSq = siegeRange * siegeRange;
        // Defender must be within 4 km of the station (half the 8 km contact range); otherwise contact
        // battles between defender and attacker at the 8 km edges would not resolve while the siege is blocked.
        float defendRange = StrategyConstants.ContactMeters * 0.5f;
        float defendRangeSq = defendRange * defendRange;
        // Deterministic order by fleet id: when a coalition fleet and a pirate fleet besiege the same
        // station in one tick, the lower id resolves first (documented tie-break, order independent).
        List<FleetRecord> ordered = ctx.OrderedFleetsScratch;
        ordered.Clear();
        ordered.AddRange(state.Fleets);
        ordered.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < ordered.Count; i++)
        {
            FleetRecord fleet = ordered[i];
            // H2-M6: pinned fleets also siege/capture stations (their synced live position is checked).
            if (fleet.Ships.Count == 0 || fleet.State != FleetState.Attack || fleet.TargetStationId == 0 || fleet.HuntPlayer)
            {
                continue;
            }
            if (!stations.TryGetValue(fleet.TargetStationId, out StationRecord? station))
            {
                ResetOrder(fleet);
                continue;
            }
            string fleetKey = StrategyUnitKey.Text(StrategyRecordKind.Fleet, fleet.Id);
            string stationKey = StrategyUnitKey.Text(StrategyRecordKind.Station, station.Id);
            bool fleetPending = FleetCommandRules.IsUnitInPendingPair(state, fleetKey);
            bool stationPair = fleetPending && FleetCommandRules.HasPendingPair(state, stationKey, fleetKey);
            if (station.IsMaterialized)
            {
                // 7.5: a materialized station is governed by its live ship: no abstract damage or pirate
                // destruction. A coalition fleet captures it only through a real pending pair with it.
                if (station.DestroyedAtTick > 0
                    || station.FactionId == fleet.FactionId
                    || !WarSystem.IsHostile(state, fleet.FactionId, station.FactionId))
                {
                    // 7.5.1: an invalid station target always drops the attack order, even if a stale
                    // station pair is still present for this tick.
                    ResetOrder(fleet);
                    continue;
                }
                if (!stationPair)
                {
                    // Fleet is busy in another real battle (iceman-03) or not yet in contact with the station.
                    continue;
                }
                if (!PairInZone(ctx, station.Position, fleet.Position))
                {
                    // Bugfix (iceman-10 minor): no abstract capture/siege of a materialized station while
                    // the pair is out of the 35 km zone (grace window / zone break is in progress).
                    continue;
                }
                if (tick < fleet.NextBattleTick)
                {
                    continue; // 7.5.1: no capture/siege through the fleet real-battle cooldown
                }
                if (FleetCommandRules.HasOtherPendingPair(state, fleetKey, stationKey))
                {
                    continue; // 7.5.1: fleet is fighting another real battle simultaneously
                }
                if (fleet.Position.DistanceSquaredTo(station.Position) > siegeRangeSq)
                {
                    continue;
                }
                if (StationDefended(state, fleet, station, defendRangeSq))
                {
                    continue;
                }
                if ((fleet.FactionId == FactionModel.CoalitionA || fleet.FactionId == FactionModel.CoalitionB)
                    && station.Health <= tuning.StationCaptureHealth
                    && tick >= station.CaptureImmuneUntilTick)
                {
                    CaptureStationByShip(state, ctx.World, station, fleet, tick);
                }
                continue;
            }
            // Non-materialized station: no abstract siege while the fleet is in any pending real battle.
            if (fleetPending)
            {
                continue;
            }
            if (station.DestroyedAtTick > 0
                || station.FactionId == fleet.FactionId
                || !WarSystem.IsHostile(state, fleet.FactionId, station.FactionId))
            {
                ResetOrder(fleet);
                continue;
            }
            if (fleet.Position.DistanceSquaredTo(station.Position) > siegeRangeSq)
            {
                continue;
            }
            // A defending fleet within contact range prevents the siege this tick (fleets fight in TickContacts).
            if (StationDefended(state, fleet, station, defendRangeSq))
            {
                continue;
            }
            float power = AutoBattle.RawStrength(fleet.Ships);
            if (power <= 0f)
            {
                continue;
            }
            float damage = power * tuning.StationSiegeDamagePerPower / MathF.Max(0.5f, station.Defense);
            station.Health = MathF.Max(0f, station.Health - damage);
            if (fleet.FactionId == FactionModel.Pirates)
            {
                if (station.Health <= 0f)
                {
                    DestroyStation(state, ctx.World, station, fleet.FactionId, tick);
                    ResetOrder(fleet);
                }
            }
            else if (fleet.FactionId == FactionModel.CoalitionA || fleet.FactionId == FactionModel.CoalitionB)
            {
                // Recheck 018: a just-captured station is immune to a second capture for a short window,
                // so a strong enemy fleet arriving on the next tick cannot ping-pong it instantly.
                if (station.Health <= tuning.StationCaptureHealth && tick >= station.CaptureImmuneUntilTick)
                {
                    CaptureStation(state, ctx.World, station, fleet, tick);
                    ResetOrder(fleet);
                }
            }
        }
    }

    private static bool StationDefended(StrategyState state, FleetRecord fleet, StationRecord station, float defendRangeSq)
    {
        for (int d = 0; d < state.Fleets.Count; d++)
        {
            FleetRecord other = state.Fleets[d];
            if (other.Id == fleet.Id || other.Ships.Count == 0 || other.FactionId == fleet.FactionId)
            {
                continue;
            }
            if (!WarSystem.IsHostile(state, fleet.FactionId, other.FactionId))
            {
                continue;
            }
            if (other.FactionId == station.FactionId && other.Position.DistanceSquaredTo(station.Position) <= defendRangeSq)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 7.5: real siege capture - a coalition fleet captures a materialized station through its pending
    /// pair S&lt;id&gt;:F&lt;fleetId&gt;. Same transition as the abstract path (event, news, stats, territory,
    /// retarget, health=1, immunity) plus pending-pair cleanup and order reset.
    /// </summary>
    public static bool CaptureStationByShip(StrategyState state, WorldModel world, StationRecord station, FleetRecord fleet, long tick)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (station == null) throw new ArgumentNullException(nameof(station));
        if (fleet == null) throw new ArgumentNullException(nameof(fleet));
        if (station.DestroyedAtTick > 0 || station.FactionId == fleet.FactionId)
        {
            return false;
        }
        if (fleet.FactionId != FactionModel.CoalitionA && fleet.FactionId != FactionModel.CoalitionB)
        {
            return false;
        }
        if (!WarSystem.IsHostile(state, fleet.FactionId, station.FactionId))
        {
            return false;
        }
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        if (station.Health > tuning.StationCaptureHealth || tick < station.CaptureImmuneUntilTick)
        {
            return false;
        }
        string stationKey = StrategyUnitKey.Text(StrategyRecordKind.Station, station.Id);
        string fleetKey = StrategyUnitKey.Text(StrategyRecordKind.Fleet, fleet.Id);
        if (!FleetCommandRules.HasPendingPair(state, stationKey, fleetKey))
        {
            return false;
        }
        CaptureStation(state, world, station, fleet, tick);
        // iceman-01 minor: the fleet also gets the real-battle cooldown even if no tracker resolution follows.
        fleet.NextBattleTick = Math.Max(fleet.NextBattleTick, tick + StrategyConstants.RealBattleCooldownTicks);
        ResetOrder(fleet);
        return true;
    }

    /// <summary>Recheck 018 (F42): capture immunity window (1 min at 1 tick/s).</summary>
    public const long StationCaptureImmunityTicks = 60;

    private static void CaptureStation(StrategyState state, WorldModel world, StationRecord station, FleetRecord fleet, long tick)
    {
        int oldOwner = station.FactionId;
        station.FactionId = fleet.FactionId;
        // 018 (F42) + recheck: one Large fleet deals ~0.25 siege damage per tick, more than any fixed
        // margin above StationCaptureHealth. Restore full health and add a short capture immunity so a
        // fresh capture can never be instantly re-captured on the next tick (no ping-pong).
        station.Health = 1f;
        station.CaptureImmuneUntilTick = tick + StationCaptureImmunityTicks;
        station.DestroyedAtTick = 0;
        station.LastProductionTick = tick;
        // 8.3: a captured yard cannot finish its pending convoy orders (resources stay consumed, no refund).
        if (state.Economy?.ConvoyOrders != null && state.Economy.ConvoyOrders.Count > 0)
        {
            state.Economy.ConvoyOrders.RemoveAll(o => o != null && o.StationId == station.Id);
        }
        string summary = "station-captured station=" + station.Id + " from=" + oldOwner + " to=" + fleet.FactionId + " tick=" + tick;
        AddEventAt(state, tick, StrategyEventKind.StationCaptured, fleet.FactionId, oldOwner, station.Position, summary);
        WarSystem.AddNewsAt(state, tick, WarNewsKind.StationCaptured, fleet.FactionId, oldOwner, station.Position, summary);
        WarState war = state.War ??= new WarState();
        war.Stats ??= new WarStats();
        war.Stats.StationsCaptured++;
        TerritoryState.OnStationCaptured(state, world, station, oldOwner, fleet.FactionId, tick);
        RetargetStationReferences(state, station, oldOwner);
        RemovePendingForUnit(state, StrategyUnitKey.Text(StrategyRecordKind.Station, station.Id));
        fleet.HomeStationId = station.Id;
        fleet.PatrolCenter = station.Position;
    }

    /// <summary>
    /// Moves fleet home stations and convoy endpoints that referenced <paramref name="station"/> to the nearest
    /// other living station of <paramref name="ownerFaction"/>. When the owner has no other living station,
    /// references stay (fleet patrols around PatrolCenter; convoy pauses) until a station is rebuilt/created.
    /// </summary>
    private static void RetargetStationReferences(StrategyState state, StationRecord station, int ownerFaction)
    {
        var living = new List<StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord s = state.Stations[i];
            if (s.Id != station.Id && s.FactionId == ownerFaction && s.DestroyedAtTick == 0)
            {
                living.Add(s);
            }
        }
        living.Sort((a, b) => a.Id.CompareTo(b.Id));
        if (living.Count > 0)
        {
            for (int i = 0; i < state.Fleets.Count; i++)
            {
                FleetRecord fleet = state.Fleets[i];
                if (fleet.HomeStationId == station.Id && fleet.FactionId == ownerFaction)
                {
                    StationRecord? nextHome = NearestLiving(living, fleet.Position, excludeId: 0);
                    if (nextHome != null)
                    {
                        fleet.HomeStationId = nextHome.Id;
                        fleet.PatrolCenter = nextHome.Position;
                        if (fleet.State == FleetState.Retreat)
                        {
                            fleet.TargetPosition = nextHome.Position;
                        }
                    }
                }
            }
            for (int i = 0; i < state.Convoys.Count; i++)
            {
                ConvoyRecord convoy = state.Convoys[i];
                // 8.4: company convoys pick/repair endpoints themselves (company station predicate);
                // the route cleanup below still strips the lost station from their route tail.
                if (convoy.IsPlayerCompany) continue;
                // Any convoy (including traders) whose endpoint was the lost station is retargeted
                // to a living station of the station's owner.
                if (convoy.FromStationId == station.Id)
                {
                    // Symmetric to the To retarget: never move From onto the current To endpoint.
                    StationRecord? nextFrom = NearestLiving(living, convoy.Position, excludeId: convoy.ToStationId);
                    if (nextFrom != null)
                    {
                        convoy.FromStationId = nextFrom.Id;
                    }
                }
                if (convoy.ToStationId == station.Id)
                {
                    // Never collapse an endpoint onto the other endpoint (From == To loops forever when
                    // it was the owner's only other station): keep the destroyed/foreign reference so
                    // the convoy pauses until another station of that faction exists.
                    StationRecord? nextTo = NearestLiving(living, convoy.Position, excludeId: convoy.FromStationId);
                    if (nextTo != null)
                    {
                        convoy.ToStationId = nextTo.Id;
                        // 8.3: the route tail ends at To; a retargeted destination invalidates it.
                        if (convoy.Route != null) convoy.Route.Clear();
                        convoy.RouteIndex = 0;
                    }
                }
            }
        }
        // 8.3: strip the lost/captured station from every convoy route (intermediate hubs included);
        // a route that no longer ends at the convoy destination becomes a direct leg.
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            ConvoyRecord convoy = state.Convoys[i];
            if (convoy == null) continue;
            if (convoy.Route == null)
            {
                convoy.Route = new List<int>();
                convoy.RouteIndex = 0;
                continue;
            }
            int removedAt = convoy.Route.IndexOf(station.Id);
            if (removedAt >= 0)
            {
                convoy.Route.RemoveAt(removedAt);
                if (removedAt < convoy.RouteIndex) convoy.RouteIndex--;
            }
            if (convoy.Route.Count == 0)
            {
                convoy.RouteIndex = 0;
            }
            else if (convoy.Route[convoy.Route.Count - 1] != convoy.ToStationId || convoy.RouteIndex < 0 || convoy.RouteIndex >= convoy.Route.Count)
            {
                convoy.Route.Clear();
                convoy.RouteIndex = 0;
            }
        }
    }

    /// <summary>7.4: a live station ship was destroyed by damage; emit the same strategic transition
    /// as the abstract path (idempotent for an already destroyed record). Stage 7.5 passes the attacker faction.</summary>
    public static void MarkStationDestroyedByShip(StrategyState state, WorldModel world, StationRecord station, int byFaction, long tick)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (station == null) throw new ArgumentNullException(nameof(station));
        if (station.DestroyedAtTick > 0)
        {
            return;
        }
        DestroyStation(state, world, station, byFaction, tick);
    }

    private static void DestroyStation(StrategyState state, WorldModel world, StationRecord station, int byFaction, long tick)
    {
        // 8.2: idempotent guard - two besiegers in the same tick must not destroy/loot the station twice.
        if (station.DestroyedAtTick > 0) return;
        int owner = station.FactionId;
        station.Health = 0f;
        // DestroyedAtTick == 0 means alive (rebuild/radar/planner checks use > 0): never let tick 0 look alive.
        station.DestroyedAtTick = tick > 0 ? tick : 1;
        station.IsMaterialized = false;
        // 8.2: part of the stock is lost, the insured part is held until rebuild (exact split, no rounding leak).
        EconomyState? economy = state.Economy;
        if (economy != null) EconomyRules.EnsureEconomy(economy);
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        float lossFraction = float.IsFinite(tuning.StationDestroyLossFraction) ? Math.Clamp(tuning.StationDestroyLossFraction, 0f, 1f) : 0f;
        float insuranceFraction = float.IsFinite(tuning.StationDestroyInsuranceFraction) ? Math.Clamp(tuning.StationDestroyInsuranceFraction, 0f, 1f) : 0f;
        if (station.Inventory != null && station.Inventory.Count > 0)
        {
            var insured = new SortedDictionary<string, float>(StringComparer.Ordinal);
            var keys = new List<string>(station.Inventory.Keys);
            keys.Sort(StringComparer.Ordinal);
            bool insuranceCoversRest = insuranceFraction >= 1f - lossFraction - 1e-5f;
            float wreckShare = float.IsFinite(tuning.StationWreckSalvageFraction) ? Math.Clamp(tuning.StationWreckSalvageFraction, 0f, 1f) : 0f;
            var wreckCargo = new SortedDictionary<string, float>(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                float stock = station.Inventory[key];
                if (!float.IsFinite(stock) || stock <= 0f) continue;
                float lost = lossFraction <= 0f ? 0f : EconomyRules.Round3(stock * lossFraction);
                if (lost > stock) lost = stock;
                float keep = EconomyRules.Round3(stock - lost);
                float ins = insuranceCoversRest ? keep : EconomyRules.Round3(stock * insuranceFraction);
                if (ins > keep) ins = keep;
                // 8.7: a share of the lost stock becomes salvageable wreck cargo (credited later by
                // WreckRules.Tick); the rest is recorded as Lost now so Lost+Recycled stays conserved.
                float wreckPart = lost > 0f && wreckShare > 0f ? EconomyRules.Round3(lost * wreckShare) : 0f;
                if (wreckPart > lost) wreckPart = lost;
                if (wreckPart > 0f && ResourceCatalog.IsKnown(key))
                {
                    wreckCargo[key] = wreckPart;
                }
                float lostNow = EconomyRules.Round3(lost - wreckPart);
                if (lostNow > 0f) EconomyRules.RecordLost(economy, key, lostNow);
                float uninsured = EconomyRules.Round3(keep - ins);
                if (uninsured > 0f) EconomyRules.RecordLost(economy, key, uninsured);
                if (ins > 0f) insured[key] = ins;
            }
            station.Inventory.Clear();
            station.InsuranceInventory = insured.Count > 0 ? insured : null;
            if (wreckCargo.Count > 0)
            {
                GlobalWar.Core.Stations.WreckRules.AddWreck(state, GlobalWar.Core.Stations.WreckKind.Station, station.Id, owner, station.Position, wreckCargo, tick, tuning);
            }
        }
        // 8.2: a destroyed yard cannot finish its orders - cancel them (resources stay consumed, no refund)
        // so dead yards never block the faction shipyard cap until ReadyTick.
        if (state.Economy?.ShipOrders != null && state.Economy.ShipOrders.Count > 0)
        {
            state.Economy.ShipOrders.RemoveAll(o => o != null && o.StationId == station.Id);
        }
        if (state.Economy?.ConvoyOrders != null && state.Economy.ConvoyOrders.Count > 0)
        {
            state.Economy.ConvoyOrders.RemoveAll(o => o != null && o.StationId == station.Id);
        }
        // 7.5.1: clear S<id> pairs before events/territory so a throwing bookkeeping step cannot
        // leave an orphan pending pair for a dead station.
        RemovePendingForUnit(state, StrategyUnitKey.Text(StrategyRecordKind.Station, station.Id));
        string summary = "station-destroyed station=" + station.Id + " owner=" + owner + " by=" + byFaction + " tick=" + tick;
        AddEventAt(state, tick, StrategyEventKind.StationDestroyed, owner, byFaction, station.Position, summary);
        WarSystem.AddNewsAt(state, tick, WarNewsKind.StationDestroyed, owner, byFaction, station.Position, summary);
        WarState war = state.War ??= new WarState();
        war.Stats ??= new WarStats();
        war.Stats.StationsDestroyed++;
        TerritoryState.OnStationDestroyed(state, world, station, byFaction, tick);

        // Keep fleet home / convoy endpoint references valid: retarget to the nearest living station of the same faction.
        RetargetStationReferences(state, station, owner);
    }

    /// <summary>
    /// 7.5: attacker faction for a destroyed station (fallback for the game-side damage attribution):
    /// the hostile unit in a pending S&lt;id&gt; pair, else the lowest-id fleet explicitly attacking the
    /// station within contact range. -1 when unknown.
    /// </summary>
    public static int GetStationAttackerFaction(StrategyState state, int stationId)
    {
        if (state == null || stationId <= 0)
        {
            return -1;
        }
        int stationFaction = -1;
        for (int i = 0; i < state.Stations.Count; i++)
        {
            if (state.Stations[i].Id == stationId)
            {
                stationFaction = state.Stations[i].FactionId;
                break;
            }
        }
        if (stationFaction < 0)
        {
            return -1;
        }
        string stationKey = StrategyUnitKey.Text(StrategyRecordKind.Station, stationId);
        string? bestKey = null;
        int bestFaction = -1;
        for (int i = 0; i < state.PendingPairs.Count; i++)
        {
            string pair = state.PendingPairs[i] ?? "";
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1)
            {
                continue;
            }
            string left = pair.Substring(0, colon);
            string right = pair.Substring(colon + 1);
            string other;
            if (string.Equals(left, stationKey, StringComparison.Ordinal)) other = right;
            else if (string.Equals(right, stationKey, StringComparison.Ordinal)) other = left;
            else continue;
            int otherFaction = TryGetUnitFaction(state, other);
            if (otherFaction < 0 || otherFaction == stationFaction || !FactionModel.BaseHostile(otherFaction, stationFaction))
            {
                continue;
            }
            if (bestKey == null || string.CompareOrdinal(other, bestKey) < 0)
            {
                bestKey = other;
                bestFaction = otherFaction;
            }
        }
        if (bestFaction >= 0)
        {
            return bestFaction;
        }
        float rangeSq = StrategyConstants.ContactMeters * StrategyConstants.ContactMeters;
        StationRecord? station = null;
        for (int i = 0; i < state.Stations.Count; i++)
        {
            if (state.Stations[i].Id == stationId)
            {
                station = state.Stations[i];
                break;
            }
        }
        if (station == null)
        {
            return -1;
        }
        int bestId = int.MaxValue;
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord fleet = state.Fleets[i];
            if (fleet.Ships.Count == 0 || fleet.State != FleetState.Attack || fleet.TargetStationId != stationId || fleet.HuntPlayer)
            {
                continue;
            }
            if (fleet.FactionId == stationFaction || !FactionModel.BaseHostile(fleet.FactionId, stationFaction))
            {
                continue;
            }
            if (fleet.Position.DistanceSquaredTo(station.Position) > rangeSq)
            {
                continue;
            }
            if (fleet.Id < bestId)
            {
                bestId = fleet.Id;
                bestFaction = fleet.FactionId;
            }
        }
        return bestFaction;
    }

    /// <summary>7.5: faction of any unit key (F/C/S), -1 when unknown.</summary>
    public static int TryGetUnitFaction(StrategyState state, string? unitKey)
    {
        if (state == null || !StrategyUnitKey.TryParse(unitKey, out StrategyRecordKind kind, out int id))
        {
            return -1;
        }
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < state.Fleets.Count; i++)
            {
                if (state.Fleets[i].Id == id) return state.Fleets[i].FactionId;
            }
            return -1;
        }
        if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < state.Convoys.Count; i++)
            {
                if (state.Convoys[i].Id == id) return state.Convoys[i].FactionId;
            }
            return -1;
        }
        for (int i = 0; i < state.Stations.Count; i++)
        {
            if (state.Stations[i].Id == id) return state.Stations[i].FactionId;
        }
        return -1;
    }

    private static StationRecord? NearestLiving(List<StationRecord> living, WorldVector2 pos, int excludeId)
    {
        StationRecord? best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < living.Count; i++)
        {
            StationRecord s = living[i];
            if (s.Id == excludeId) continue;
            float dist = s.Position.DistanceSquaredTo(pos);
            if (best == null || dist < bestDist || (dist == bestDist && s.Id < best.Id))
            {
                best = s;
                bestDist = dist;
            }
        }
        return best;
    }

    /// <summary>O-9: player helps/attacks a faction - shared reputation and sector control change together.</summary>
    public static void RecordPlayerAction(StrategyState state, WorldModel world, PlayerActionKind action, int factionId, WorldVector2 pos, long tick)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (world == null) throw new ArgumentNullException(nameof(world));
        // T46: reject non-finite/out-of-world positions before any reputation/sector/event mutation
        // (AddEventAt/ValidateStrategy would otherwise persist an invalid event position).
        float eventMaxR = world.RadiusMeters + HexSectors.HexRadiusMetersFor(world.RadiusMeters) + 1f;
        if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y) || pos.Length > eventMaxR)
        {
            throw new ArgumentOutOfRangeException(nameof(pos), "Player action position must be finite and inside the world");
        }
        state.Factions ??= FactionState.CreateInitial();
        WarSystem.Initialize(state);
        if (tick < 0) tick = state.Tick;
        FactionModel.ApplyPlayerAction(state.Factions, action, factionId);
        TerritoryState.OnPlayerAction(state, world, action, factionId, pos, tick);
        string summary = "player-action kind=" + action + " faction=" + factionId + " tick=" + tick;
        AddEventAt(state, tick, StrategyEventKind.PlayerAction, factionId, -1, pos, summary);
        WarSystem.AddNewsAt(state, tick, WarNewsKind.PlayerAction, factionId, -1, pos, summary);
    }

    /// <summary>Canonical pending-pair key ("C12:F3", "F10:F2" by ordinal order of full unit keys).</summary>
    public static string PairKeyFor(StrategyRecordKind kindA, int idA, StrategyRecordKind kindB, int idB)
    {
        string ka = UnitKey(kindA, idA);
        string kb = UnitKey(kindB, idB);
        return string.CompareOrdinal(ka, kb) < 0 ? ka + ":" + kb : kb + ":" + ka;
    }

    public static bool TryParsePairKey(string? pairKey, out StrategyRecordKind kindA, out int idA, out StrategyRecordKind kindB, out int idB)
    {
        kindA = StrategyRecordKind.Fleet;
        kindB = StrategyRecordKind.Fleet;
        idA = 0;
        idB = 0;
        if (string.IsNullOrEmpty(pairKey))
        {
            return false;
        }
        int colon = pairKey!.IndexOf(':');
        if (colon <= 1 || colon >= pairKey.Length - 1 || pairKey.IndexOf(':', colon + 1) >= 0)
        {
            return false;
        }
        if (!TryParseUnitKey(pairKey.Substring(0, colon), out kindA, out idA)
            || !TryParseUnitKey(pairKey.Substring(colon + 1), out kindB, out idB))
        {
            return false;
        }
        return string.Equals(pairKey, PairKeyFor(kindA, idA, kindB, idB), StringComparison.Ordinal);
    }

    private static string UnitKey(StrategyRecordKind kind, int id)
    {
        return StrategyUnitKey.Text(kind, id);
    }

    private static bool TryParseUnitKey(string key, out StrategyRecordKind kind, out int id)
    {
        return StrategyUnitKey.TryParse(key, out kind, out id);
    }

    /// <summary>
    /// Stage 7 contract: closes a real (materialized) battle between two existing units. Abstract
    /// losses are not applied here: the caller removes ships via NotifyShipLost AFTER this call
    /// (while both units still exist). Updates cooldown, pending pairs, event, territory, war and retreat.
    /// </summary>
    public static bool ResolveRealBattle(
        StrategyState state,
        WorldModel world,
        StrategyRecordKind kindA,
        int idA,
        StrategyRecordKind kindB,
        int idB,
        int winnerFaction,
        long tick,
        int lostA,
        int lostB,
        List<ConvoyAlert>? alerts = null)
    {
        return ResolveRealBattle(state, world, kindA, idA, kindB, idB, winnerFaction, tick, lostA, lostB, factionA: -1, factionB: -1, alerts: alerts);
    }

    /// <summary>
    /// 7.5: overload with the factions recorded when the real battle opened. A station captured or
    /// destroyed during the fight changes its current faction, so the resolution must use the
    /// original sides for event/territory/war accounting.
    /// </summary>
    public static bool ResolveRealBattle(
        StrategyState state,
        WorldModel world,
        StrategyRecordKind kindA,
        int idA,
        StrategyRecordKind kindB,
        int idB,
        int winnerFaction,
        long tick,
        int lostA,
        int lostB,
        int factionA,
        int factionB,
        List<ConvoyAlert>? alerts = null)
    {
        if (state == null || world == null)
        {
            return false;
        }
        if (tick < 0 || lostA < 0 || lostB < 0)
        {
            return false;
        }
        if (!TryGetUnit(state, kindA, idA, out UnitRef? a) || !TryGetUnit(state, kindB, idB, out UnitRef? b))
        {
            return false;
        }
        if (a == null || b == null || (a.Id == b.Id && a.Kind == b.Kind))
        {
            return false;
        }
        int sideA = factionA >= 0 ? factionA : a.Faction;
        int sideB = factionB >= 0 ? factionB : b.Faction;
        // 7.5: base hostility, not the live IsHostile, so a real battle already in progress between A and B
        // still closes (event/territory/war/cooldown) when capitulation flips IsHostile to false.
        if (sideA == sideB || !FactionModel.BaseHostile(sideA, sideB))
        {
            return false;
        }
        if (winnerFaction != sideA && winnerFaction != sideB)
        {
            return false;
        }
        string pairKey;
        try
        {
            pairKey = PairKeyFor(kindA, idA, kindB, idB);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
        List<ShipRecord>? shipsA = a.IsStation ? null : (a.IsFleet ? a.Fleet!.Ships : a.Convoy!.Ships);
        List<ShipRecord>? shipsB = b.IsStation ? null : (b.IsFleet ? b.Fleet!.Ships : b.Convoy!.Ships);
        long nextBattle = tick + StrategyConstants.RealBattleCooldownTicks;
        if (a.IsFleet) a.Fleet!.NextBattleTick = nextBattle;
        else if (!a.IsStation) a.Convoy!.NextBattleTick = nextBattle;
        if (b.IsFleet) b.Fleet!.NextBattleTick = nextBattle;
        else if (!b.IsStation) b.Convoy!.NextBattleTick = nextBattle;
        state.PendingPairs.RemoveAll(p => string.Equals(p, pairKey, StringComparison.Ordinal));
        state.PendingPairs.Sort(StringComparer.Ordinal);
        // 7.6: a resolved battle is never a zone break: drop any grace/break bookkeeping for the pair.
        state.PendingGrace?.RemoveAll(g => g == null || string.Equals(g.Pair, pairKey, StringComparison.Ordinal));
        state.PendingBreaks?.Remove(pairKey);

        int loserFaction = winnerFaction == sideA ? sideB : sideA;
        WorldVector2 mid = new WorldVector2((a.Position.X + b.Position.X) * 0.5f, (a.Position.Y + b.Position.Y) * 0.5f);
        string summary = string.Format(CultureInfo.InvariantCulture,
            "real-battle tick={0} winner={1} lostA={2} lostB={3}", tick, winnerFaction, lostA, lostB);
        AddEventAt(state, tick, StrategyEventKind.RealBattleResolved, sideA, sideB, mid, summary);
        // 8.3 Q74: real battle between a convoy and pirates applies the same robbery rule (before ship removal).
        if (a.Convoy != null && sideB == StrategyFactions.Pirates)
        {
            ConvoyRaidRules.RollBattleRobbery(state, a.Convoy, b.Id, winnerFaction == StrategyFactions.Pirates, tick, state.Tuning ?? new StrategyTuning(), alerts);
        }
        else if (b.Convoy != null && sideA == StrategyFactions.Pirates)
        {
            ConvoyRaidRules.RollBattleRobbery(state, b.Convoy, a.Id, winnerFaction == StrategyFactions.Pirates, tick, state.Tuning ?? new StrategyTuning(), alerts);
        }
        // 8.4: a company convoy in a real battle against any hostile attacker (B before capitulation or
        // pirates, even when the robbery roll failed - R4) raises a distress alert to Coalition A patrols.
        if (a.Convoy != null && a.Convoy.IsPlayerCompany)
        {
            alerts?.Add(CompanyConvoyAlert(a.Convoy, b.Position));
        }
        else if (b.Convoy != null && b.Convoy.IsPlayerCompany)
        {
            alerts?.Add(CompanyConvoyAlert(b.Convoy, a.Position));
        }
        TerritoryState.OnBattle(state, world, mid, tick, winnerFaction, loserFaction);
        WarSystem.RecordBattle(state, tick, winnerFaction, loserFaction, mid, summary);
        var stations = new Dictionary<int, StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++)
        {
            if (!stations.ContainsKey(state.Stations[i].Id))
            {
                stations[state.Stations[i].Id] = state.Stations[i];
            }
        }
        float rawA = a.IsStation
            ? StrategyRuntimeRules.StationBattleStrength(a.Station!.Health, a.Station.DestroyedAtTick)
            : AutoBattle.RawStrength(shipsA!);
        float rawB = b.IsStation
            ? StrategyRuntimeRules.StationBattleStrength(b.Station!.Health, b.Station.DestroyedAtTick)
            : AutoBattle.RawStrength(shipsB!);
        RetreatIfBroken(a, rawA, rawB, winnerFaction, stations);
        RetreatIfBroken(b, rawB, rawA, winnerFaction, stations);
        return true;
    }

    /// <summary>8.4: distress alert for an attack on a player company convoy (Coalition A patrols respond).</summary>
    private static ConvoyAlert CompanyConvoyAlert(ConvoyRecord convoy, WorldVector2 attackerPos)
    {
        return new ConvoyAlert
        {
            ConvoyId = convoy.Id,
            FactionId = FactionModel.CoalitionA,
            Position = convoy.Position,
            AttackerPosition = attackerPos,
            PirateFleetId = 0
        };
    }

    private static bool TryGetUnit(StrategyState state, StrategyRecordKind kind, int id, out UnitRef? unit)
    {
        unit = null;
        if (id <= 0)
        {
            return false;
        }
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < state.Fleets.Count; i++)
            {
                FleetRecord fleet = state.Fleets[i];
                if (fleet.Id == id)
                {
                    unit = new UnitRef { IsFleet = true, Fleet = fleet, Id = fleet.Id, Faction = fleet.FactionId, Position = fleet.Position };
                    return true;
                }
            }
            return false;
        }
        if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < state.Convoys.Count; i++)
            {
                ConvoyRecord convoy = state.Convoys[i];
                if (convoy.Id == id)
                {
                    unit = new UnitRef { IsFleet = false, Convoy = convoy, Id = convoy.Id, Faction = convoy.FactionId, Position = convoy.Position };
                    return true;
                }
            }
            return false;
        }
        if (kind == StrategyRecordKind.Station)
        {
            for (int i = 0; i < state.Stations.Count; i++)
            {
                StationRecord station = state.Stations[i];
                if (station.Id == id)
                {
                    unit = new UnitRef { IsStation = true, Station = station, Id = station.Id, Faction = station.FactionId, Position = station.Position };
                    return true;
                }
            }
            return false;
        }
        return false;
    }

    public static bool NotifyShipLost(StrategyState state, int shipRecordId, long tick, WorldVector2 pos)
    {
        return NotifyShipsLost(state, new[] { new ShipLoss(shipRecordId, pos) }, tick) > 0;
    }

    /// <summary>
    /// H2-m5/H4-M5: batch ship losses with one O(records + ships) index and O(1) removal per ship.
    /// Produces the same ShipLost/FleetDestroyed/ConvoyRaided events in the same order as sequential
    /// NotifyShipLost calls. Returns the number of ships removed.
    /// </summary>
    public static int NotifyShipsLost(StrategyState state, IReadOnlyList<ShipLoss> losses, long tick)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (losses == null) throw new ArgumentNullException(nameof(losses));
        if (losses.Count == 0)
        {
            return 0;
        }
        // 8.2: events/removal keep the caller's order (batch == sequential single calls); the salvage
        // pass below sorts the lost ships by ShipRecordId so recycled/lost distribution is deterministic.
        var lostShips = new List<ShipRecord>();
        var companyLostShips = new List<ShipRecord>();
        var index = new Dictionary<int, (FleetRecord? Fleet, ConvoyRecord? Convoy, ShipRecord Ship)>();
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord fleet = state.Fleets[i];
            for (int s = 0; s < fleet.Ships.Count; s++)
            {
                ShipRecord ship = fleet.Ships[s];
                if (!index.ContainsKey(ship.Id))
                {
                    index[ship.Id] = (fleet, null, ship);
                }
            }
        }
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            ConvoyRecord convoy = state.Convoys[i];
            for (int s = 0; s < convoy.Ships.Count; s++)
            {
                ShipRecord ship = convoy.Ships[s];
                if (!index.ContainsKey(ship.Id))
                {
                    index[ship.Id] = (null, convoy, ship);
                }
            }
        }
        int removed = 0;
        for (int l = 0; l < losses.Count; l++)
        {
            ShipLoss loss = losses[l];
            if (!index.TryGetValue(loss.ShipId, out (FleetRecord? Fleet, ConvoyRecord? Convoy, ShipRecord Ship) entry))
            {
                continue;
            }
            index.Remove(loss.ShipId);
            if (entry.Ship != null) lostShips.Add(entry.Ship);
            long eventTick = tick >= 0 ? tick : state.Tick;
            if (entry.Fleet != null)
            {
                FleetRecord fleet = entry.Fleet;
                fleet.Ships.Remove(entry.Ship);
                removed++;
                AddEventAt(state, eventTick, StrategyEventKind.ShipLost, fleet.FactionId, -1, loss.Position,
                    string.Format(CultureInfo.InvariantCulture, "ship-lost fleet={0} ship={1} tick={2}", fleet.Id, loss.ShipId, eventTick));
                if (fleet.Ships.Count == 0)
                {
                    state.Fleets.Remove(fleet);
                    RemovePendingForUnit(state, "F" + fleet.Id.ToString(CultureInfo.InvariantCulture));
                    AddEventAt(state, eventTick, StrategyEventKind.FleetDestroyed, fleet.FactionId, -1, fleet.Position,
                        string.Format(CultureInfo.InvariantCulture, "fleet-destroyed faction={0} id={1}", fleet.FactionId, fleet.Id));
                }
            }
            else if (entry.Convoy != null)
            {
                ConvoyRecord convoy = entry.Convoy;
                bool companyConvoy = convoy.IsPlayerCompany;
                convoy.Ships.Remove(entry.Ship);
                removed++;
                if (companyConvoy) companyLostShips.Add(entry.Ship);
                AddEventAt(state, eventTick, StrategyEventKind.ShipLost, convoy.FactionId, -1, loss.Position,
                    string.Format(CultureInfo.InvariantCulture, "ship-lost convoy={0} ship={1} tick={2}", convoy.Id, loss.ShipId, eventTick));
                if (convoy.Ships.Count == 0)
                {
                    // 8.4: the removal point is the single place where a lost company convoy is counted.
                    if (companyConvoy && state.Company != null) state.Company.ConvoysLost++;
                    ConvoyRaidRules.OnConvoyDestroyed(state, convoy);
                    state.Convoys.Remove(convoy);
                    RemovePendingForUnit(state, "C" + convoy.Id.ToString(CultureInfo.InvariantCulture));
                    ConvoyRaidRules.EmitRaidEventOnce(state, convoy, eventTick, convoy.Position,
                        string.Format(CultureInfo.InvariantCulture, "convoy-lost faction={0} id={1}", convoy.FactionId, convoy.Id));
                }
            }
        }
        // 8.4: lost company ships (pirate battle robberies, real battles, materialized ship deaths).
        // R2: sorted by ship Id so the Round2 sum of ShipLostValue does not depend on the loss list order.
        if (companyLostShips.Count > 1) companyLostShips.Sort((x, y) => x.Id.CompareTo(y.Id));
        if (companyLostShips.Count > 0) CompanyCycle.RecordCompanyShipLosses(state, companyLostShips);
        // 8.2: lost ships are salvaged into the nearest living station (recycled) and the remainder is lost.
        if (state.Economy != null && lostShips.Count > 0)
        {
            lostShips.Sort((x, y) => x.Id.CompareTo(y.Id));
            EconomyCycle.RecordShipLosses(state, lostShips, state.Tuning ?? new StrategyTuning());
        }
        return removed;
    }

    public static void AddEvent(StrategyState state, StrategyEventKind kind, int factionA, int factionB, WorldVector2 pos, string summary)
    {
        AddEventAt(state, state.Tick, kind, factionA, factionB, pos, summary);
    }

    public static void AddEventAt(StrategyState state, long tick, StrategyEventKind kind, int factionA, int factionB, WorldVector2 pos, string summary)
    {
        var ev = new StrategyEvent
        {
            Id = ++state.LastEventId,
            Tick = tick,
            Kind = kind,
            FactionA = factionA,
            FactionB = factionB,
            Position = pos,
            Summary = summary
        };
        state.Events.Add(ev);
        while (state.Events.Count > StrategyConstants.EventCapacity)
        {
            state.Events.RemoveAt(0);
        }
    }

    public static bool IsPinned(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            if (ships[i].IsPinned)
            {
                return true;
            }
        }
        return false;
    }

    public static float FleetSpeed(FleetKind kind)
    {
        return kind switch
        {
            FleetKind.Large => StrategyConstants.LargeSpeed,
            FleetKind.Medium => StrategyConstants.MediumSpeed,
            FleetKind.Small => StrategyConstants.SmallSpeed,
            _ => StrategyConstants.PirateSpeed
        };
    }

    /// <summary>
    /// H2-M6: pinned records are materialized and their Position follows live ships, so the abstract
    /// tick only checks arrival (dist &lt;= speed) and leaves Position untouched.
    /// </summary>
    private static bool MoveTowardPinned(bool pinned, WorldVector2 pos, WorldVector2 target, float speed, out WorldVector2 next)
    {
        if (!pinned)
        {
            return MoveToward(pos, target, speed, out next);
        }
        float dx = target.X - pos.X;
        float dy = target.Y - pos.Y;
        next = pos;
        // h2: live ships dock at a station radius (hundreds of metres) and cannot approach closer
        // than the abstract 70..120 m step; use a docking tolerance so pinned units do not loop in EnRoute.
        // BH 8.5 (iceman Q118-01): the pinned tolerance must not grow with the (boosted) abstract speed.
        float tolerance = PinnedArrivalMeters;
        return dx * dx + dy * dy <= tolerance * tolerance;
    }

    private static bool MoveToward(WorldVector2 pos, WorldVector2 target, float speed, out WorldVector2 next)
    {
        // T28: never propagate NaN/Infinity from corrupt waypoints into fleet positions.
        bool posFinite = float.IsFinite(pos.X) && float.IsFinite(pos.Y);
        bool targetFinite = float.IsFinite(target.X) && float.IsFinite(target.Y);
        if (!targetFinite || !posFinite)
        {
            next = targetFinite ? target : posFinite ? pos : default;
            return true;
        }
        if (!float.IsFinite(speed) || speed <= 0f)
        {
            next = pos;
            return false;
        }
        float dx = target.X - pos.X;
        float dy = target.Y - pos.Y;
        float distSq = dx * dx + dy * dy;
        if (distSq <= speed * speed)
        {
            next = target;
            return true;
        }
        float dist = MathF.Sqrt(distSq);
        float inv = speed / dist;
        next = new WorldVector2(pos.X + dx * inv, pos.Y + dy * inv);
        return false;
    }

    private static void DrainSupplies(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord ship = ships[i];
            ship.Supplies = MathF.Max(0f, ship.Supplies - StrategyConstants.SupplyDrainPerShip);
        }
    }

    private static void ResupplyAndRepairInternal(StationRecord home, List<ShipRecord> ships, StrategyTuning tuning)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord ship = ships[i];
            ship.Supplies = MathF.Min(100f, ship.Supplies + StrategyConstants.SupplyResupplyPerTick);
            ship.Ammo = MathF.Min(100f, ship.Ammo + StrategyConstants.SupplyResupplyPerTick);
            ship.Fuel = MathF.Min(100f, ship.Fuel + StrategyConstants.SupplyResupplyPerTick);
            ship.Energy = MathF.Min(100f, ship.Energy + StrategyConstants.SupplyResupplyPerTick);
            // 8.1: paid repair at the station (single RepairStep call; no direct +RepairPerTick here).
            EconomyRules.RepairStep(home, ship, tuning);
        }
    }

    private static float ResupplyAndRepair(StrategyState state, StationRecord home, List<ShipRecord> ships, StrategyTuning tuning)
    {
        float suppliesBefore = 0f;
        if (home.Inventory != null && home.Inventory.TryGetValue(ResourceKind.Supplies, out float sb) && float.IsFinite(sb) && sb > 0f) suppliesBefore = sb;
        ResupplyAndRepairInternal(home, ships, tuning);
        float suppliesAfter = 0f;
        if (home.Inventory != null && home.Inventory.TryGetValue(ResourceKind.Supplies, out float sa) && float.IsFinite(sa) && sa > 0f) suppliesAfter = sa;
        float spent = EconomyRules.Round3(suppliesBefore - suppliesAfter);
        if (spent > 0f) EconomyRules.RecordConsumed(state.Economy, ResourceKind.Supplies, spent);
        return AverageSupplies(ships);
    }

    public static float AverageSupplies(List<ShipRecord> ships)
    {
        if (ships.Count == 0)
        {
            return 0f;
        }
        float total = 0f;
        for (int i = 0; i < ships.Count; i++)
        {
            total += ships[i].Supplies;
        }
        return total / ships.Count;
    }

    /// <summary>7.5.1: public cleanup used by the runtime fail-closed station destruction path.</summary>
    public static void RemovePendingPairsForStation(StrategyState state, int stationId)
    {
        if (state == null || stationId <= 0) return;
        RemovePendingForUnit(state, StrategyUnitKey.Text(StrategyRecordKind.Station, stationId));
    }

    private static void RemovePendingForUnit(StrategyState state, string unitKey)
    {
        if (state.PendingPairs == null || state.PendingPairs.Count == 0) return;
        for (int i = state.PendingPairs.Count - 1; i >= 0; i--)
        {
            string pair = state.PendingPairs[i];
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) continue;
            if (string.Equals(pair.Substring(0, colon), unitKey, StringComparison.Ordinal)
                || string.Equals(pair.Substring(colon + 1), unitKey, StringComparison.Ordinal))
            {
                state.PendingPairs.RemoveAt(i);
            }
        }
        PrunePendingMeta(state);
    }

    /// <summary>7.6: true when the unit is a side of a pending pair marked in PendingBreaks
    /// (grace exceeded; runtime/StationLod must force-dematerialize it bypassing IsPendingPair).</summary>
    public static bool IsUnitInPendingBreak(StrategyState state, string? unitKey)
    {
        if (state?.PendingBreaks == null || string.IsNullOrEmpty(unitKey)) return false;
        for (int i = 0; i < state.PendingBreaks.Count; i++)
        {
            string pair = state.PendingBreaks[i] ?? "";
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) continue;
            if (string.Equals(pair.Substring(0, colon), unitKey, StringComparison.Ordinal)
                || string.Equals(pair.Substring(colon + 1), unitKey, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>7.6: a pair is in the materialization zone while some anchor is within DematerializeRadius
    /// (35 km) of either side; an empty anchor list means no anchor data (rule disabled, 7.5 behaviour).</summary>
    private static bool PairInZone(StrategyTickContext ctx, WorldVector2 a, WorldVector2 b)
    {
        if (ctx.PlayerAnchors.Count == 0) return true;
        float radius = ctx.DematerializeRadius;
        if (!float.IsFinite(radius) || radius <= 0f) radius = StrategyConstants.DematerializeRadiusMeters;
        float radiusSq = radius * radius;
        for (int i = 0; i < ctx.PlayerAnchors.Count; i++)
        {
            WorldVector2 anchor = ctx.PlayerAnchors[i];
            if (anchor.DistanceSquaredTo(a) <= radiusSq || anchor.DistanceSquaredTo(b) <= radiusSq)
            {
                return true;
            }
        }
        return false;
    }

    private static int GetPendingGrace(StrategyState state, string pair)
    {
        if (state.PendingGrace == null) return 0;
        for (int i = 0; i < state.PendingGrace.Count; i++)
        {
            PendingGraceEntry? entry = state.PendingGrace[i];
            if (entry != null && string.Equals(entry.Pair, pair, StringComparison.Ordinal))
            {
                return entry.Ticks;
            }
        }
        return 0;
    }

    private static void SetPendingGrace(StrategyState state, string pair, int ticks)
    {
        state.PendingGrace ??= new List<PendingGraceEntry>();
        int index = -1;
        for (int i = 0; i < state.PendingGrace.Count; i++)
        {
            if (state.PendingGrace[i] != null && string.Equals(state.PendingGrace[i].Pair, pair, StringComparison.Ordinal))
            {
                index = i;
                break;
            }
        }
        if (ticks <= 0)
        {
            if (index >= 0) state.PendingGrace.RemoveAt(index);
            return;
        }
        if (index >= 0)
        {
            state.PendingGrace[index].Ticks = ticks;
            return;
        }
        var entry = new PendingGraceEntry { Pair = pair, Ticks = ticks };
        int insert = state.PendingGrace.Count;
        for (int i = 0; i < state.PendingGrace.Count; i++)
        {
            PendingGraceEntry? existing = state.PendingGrace[i];
            if (existing == null || string.CompareOrdinal(existing.Pair, pair) > 0)
            {
                insert = i;
                break;
            }
        }
        state.PendingGrace.Insert(insert, entry);
    }

    private static bool HasPendingBreak(StrategyState state, string pair)
    {
        return state.PendingBreaks != null && state.PendingBreaks.Contains(pair);
    }

    /// <summary>7.6: closes breaking pairs whose sides are no longer pinned (runtime dematerialized both)
    /// or whose units vanished, regardless of anchor positions; records them in BrokenPendingScratch.</summary>
    private static void CloseCompletedBreaks(StrategyState state, StrategyTickContext ctx)
    {
        if (state.PendingBreaks == null || state.PendingBreaks.Count == 0) return;
        for (int i = state.PendingBreaks.Count - 1; i >= 0; i--)
        {
            string pair = state.PendingBreaks[i] ?? "";
            if (string.IsNullOrEmpty(pair) || !state.PendingPairs.Contains(pair)
                || !TryParsePairKey(pair, out StrategyRecordKind kindA, out int idA, out StrategyRecordKind kindB, out int idB))
            {
                state.PendingBreaks.RemoveAt(i);
                continue;
            }
            bool anyPinned = false;
            if (TryGetUnit(state, kindA, idA, out UnitRef? ua) && ua != null) anyPinned |= IsPinnedUnit(ua);
            if (TryGetUnit(state, kindB, idB, out UnitRef? ub) && ub != null) anyPinned |= IsPinnedUnit(ub);
            if (anyPinned)
            {
                continue; // runtime force-dematerialization is still in progress
            }
            state.PendingBreaks.RemoveAt(i);
            state.PendingPairs.Remove(pair);
            ctx.BrokenPendingScratch.Add(pair);
        }
    }

    private static void AddPendingBreak(StrategyState state, string pair)
    {
        state.PendingBreaks ??= new List<string>();
        if (!state.PendingBreaks.Contains(pair))
        {
            int insert = state.PendingBreaks.Count;
            for (int i = 0; i < state.PendingBreaks.Count; i++)
            {
                if (string.CompareOrdinal(state.PendingBreaks[i], pair) > 0)
                {
                    insert = i;
                    break;
                }
            }
            state.PendingBreaks.Insert(insert, pair);
        }
        SetPendingGrace(state, pair, 0);
    }

    /// <summary>7.6: removes grace/break entries whose pair is no longer in PendingPairs.</summary>
    private static void PrunePendingMeta(StrategyState state)
    {
        List<string> pending = state.PendingPairs;
        if (state.PendingGrace != null && state.PendingGrace.Count > 0)
        {
            state.PendingGrace.RemoveAll(g => g == null || !pending.Contains(g.Pair ?? ""));
        }
        if (state.PendingBreaks != null && state.PendingBreaks.Count > 0)
        {
            state.PendingBreaks.RemoveAll(p => string.IsNullOrEmpty(p) || !pending.Contains(p));
        }
    }

    private static bool PendingPairExists(string pair, HashSet<int> fleetIds, HashSet<int> convoyIds, HashSet<int> stationIds)
    {
        int colon = pair.IndexOf(':');
        if (colon <= 1 || colon >= pair.Length - 1)
        {
            return false;
        }
        return PendingUnitExists(pair.Substring(0, colon), fleetIds, convoyIds, stationIds)
            && PendingUnitExists(pair.Substring(colon + 1), fleetIds, convoyIds, stationIds);
    }

    private static bool PendingUnitExists(string key, HashSet<int> fleetIds, HashSet<int> convoyIds, HashSet<int> stationIds)
    {
        if (!TryParseUnitKey(key, out StrategyRecordKind kind, out int id))
        {
            return false;
        }
        if (kind == StrategyRecordKind.Fleet) return fleetIds.Contains(id);
        if (kind == StrategyRecordKind.Convoy) return convoyIds.Contains(id);
        return stationIds.Contains(id);
    }

    private static string PairKey(UnitRef a, UnitRef b)
    {
        return PairKeyFor(a.Kind, a.Id, b.Kind, b.Id);
    }

    private static long CellKey(WorldVector2 pos, float cell)
    {
        int cx = (int)MathF.Floor(pos.X / cell);
        int cy = (int)MathF.Floor(pos.Y / cell);
        return ((long)cx << 32) ^ (uint)cy;
    }
}
