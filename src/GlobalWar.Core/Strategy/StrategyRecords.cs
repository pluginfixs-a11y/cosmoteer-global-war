using System.Collections.Generic;
using System.Text.Json.Serialization;
using GlobalWar.Core.Company;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Stations;
using GlobalWar.Core.War;

namespace GlobalWar.Core.Strategy;

public enum ShipRole
{
    Combat = 0,
    Escort = 1,
    Transport = 2,
    Miner = 3
}

public enum ShipClass
{
    Small = 0,
    Medium = 1,
    Large = 2,
    Civilian = 3
}

public enum FleetKind
{
    Large = 0,
    Medium = 1,
    Small = 2,
    Pirate = 3
}

public enum FleetState
{
    Patrol = 0,
    EnRoute = 1,
    Attack = 2,
    Retreat = 3
}

public enum ConvoyKind
{
    Trade = 0,
    Mining = 1
}

public enum ConvoyState
{
    Loading = 0,
    EnRoute = 1,
    Unloading = 2,
    Returning = 3,
    Raided = 4
}

public enum StrategyEventKind
{
    BattleResolved = 0,
    BattlePendingReal = 1,
    FleetDestroyed = 2,
    ConvoyRaided = 3,
    ShipLost = 4,
    StationResupplied = 5,
    StationDestroyed = 6,
    StationBuilt = 7,
    StationCaptured = 8,
    SectorCaptured = 9,
    SectorResettled = 10,
    Capitulation = 11,
    MotherShipLost = 12,
    PlayerThreat = 13,
    PlayerAction = 14,
    RealBattleResolved = 15,
    /// <summary>8.4: player company convoy robbed or destroyed (replaces ConvoyRaided for company convoys).</summary>
    ConvoyRobbed = 16,
    /// <summary>8.4: player company convoy delivered its cargo and sold it at the destination.</summary>
    ConvoyArrived = 17,
    /// <summary>8.6b: both tunnel gates alive and paying upkeep (pair became active).</summary>
    TunnelActivated = 18,
    /// <summary>8.6b: tunnel pair deactivated (gate lost/destroyed/captured, unpaid upkeep, limit).</summary>
    TunnelDeactivated = 19
}

public sealed class ShipRecord
{
    public int Id { get; set; }
    public string BlueprintId { get; set; } = "";
    public ShipRole Role { get; set; }
    public int FactionId { get; set; }
    public ShipClass Class { get; set; }
    public World.WorldVector2 Position { get; set; }
    public float RotationRadians { get; set; }
    public float HealthFraction { get; set; } = 1f;
    // -1: blueprint-only record without a combat summary keeps the spawned ship crew
    // (ApplySummaryFallback skips negative values; explicit 0 still removes all crew).
    public int Crew { get; set; } = -1;
    // 7.5: true only after CaptureSummary read the crew of a real ship. Blueprint-only records
    // (initializer, old v4 saves) keep the full crew spawned by LoadFullShip so the ship can operate.
    // Default false is safe for old saves; false is not written to JSON (schema stays v4).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CrewFromShip { get; set; }
    public float Supplies { get; set; }
    public float Ammo { get; set; }
    public float Fuel { get; set; }
    public float Energy { get; set; }
    public SortedDictionary<string, float> Cargo { get; set; } = new SortedDictionary<string, float>(System.StringComparer.Ordinal);
    public string? StateBytes { get; set; }
    public int StateBytesVersion { get; set; }

    [JsonIgnore]
    public bool IsPinned { get; set; }
}

public sealed class StationRecord
{
    public int Id { get; set; }
    public int? StrategicPointId { get; set; }
    public World.StrategicPointKind Kind { get; set; }
    public int FactionId { get; set; }
    public World.WorldVector2 Position { get; set; }
    public float RadiusMeters { get; set; }
    public float Health { get; set; } = 1f;
    public SortedDictionary<string, float> Inventory { get; set; } = new SortedDictionary<string, float>(System.StringComparer.Ordinal);
    /// <summary>8.2 (schema v6): insured part of the stock held while the station is destroyed (null when alive).</summary>
    public SortedDictionary<string, float>? InsuranceInventory { get; set; }
    public long LastProductionTick { get; set; }
    /// <summary>Station defense rating; destroyed stations are rebuilt with a higher defense (Q174.3).</summary>
    public float Defense { get; set; } = StrategyTuning.DefaultStationDefense;
    /// <summary>Tick the station was destroyed (0 = alive); rebuilt after StrategyTuning.StationRebuildTicks.</summary>
    public long DestroyedAtTick { get; set; }
    /// <summary>018 (recheck F42): a freshly captured station cannot be captured again before this tick.</summary>
    public long CaptureImmuneUntilTick { get; set; }

    /// <summary>7.4: a live physical station ship is bound to this record (never serialized; reset on load).</summary>
    [JsonIgnore]
    public bool IsMaterialized { get; set; }
}

/// <summary>8.6b (schema v6 additive): persistent state of one tunnel pair from WorldModel.TunnelCandidates.</summary>
public sealed class TunnelRecord
{
    public int Id { get; set; }
    public bool Active { get; set; }
    /// <summary>Controlling faction while Active; -1 when inactive/contested.</summary>
    public int OwnerFactionId { get; set; } = -1;
    /// <summary>Tick of the last paid hourly upkeep (also set on activation).</summary>
    public long LastUpkeepTick { get; set; }
    /// <summary>Tick the pair became inactive (0 = never active); reactivation waits the cooldown.</summary>
    public long InactiveSinceTick { get; set; }
    public long UpkeepPaidCount { get; set; }
}

public sealed class FleetRecord
{
    public int Id { get; set; }
    public int FactionId { get; set; }
    public FleetKind Kind { get; set; }
    public World.WorldVector2 Position { get; set; }
    public int HomeStationId { get; set; }
    public World.WorldVector2? TargetPosition { get; set; }
    public FleetState State { get; set; }
    public List<ShipRecord> Ships { get; set; } = new List<ShipRecord>();
    public World.WorldVector2 PatrolCenter { get; set; }
    public int RetreatTicks { get; set; }
    public int StateTicks { get; set; }
    public long NextBattleTick { get; set; }
    /// <summary>Last tick a StationResupplied event was emitted for this fleet (rate limit).</summary>
    public long LastResupplyEventTick { get; set; }
    /// <summary>Stage 6: station id this fleet is attacking (0 = not a station siege order).</summary>
    public int TargetStationId { get; set; }
    /// <summary>Stage 6: fleet is hunting the player (O-10, player power above threshold).</summary>
    public bool HuntPlayer { get; set; }
    /// <summary>Stage 6: tick of the last StrategicAI order assignment.</summary>
    public long LastOrderTick { get; set; }
    /// <summary>8.3: fleet is responding to a convoy distress alert until this tick (0 = free).</summary>
    public long ConvoyResponseUntilTick { get; set; }
}

public sealed class ConvoyRecord
{
    public int Id { get; set; }
    public int FactionId { get; set; }
    public ConvoyKind Kind { get; set; }
    public World.WorldVector2 Position { get; set; }
    public int FromStationId { get; set; }
    public int ToStationId { get; set; }
    public int FieldId { get; set; }
    public ConvoyState State { get; set; }
    public SortedDictionary<string, float> Cargo { get; set; } = new SortedDictionary<string, float>(System.StringComparer.Ordinal);
    public List<ShipRecord> Ships { get; set; } = new List<ShipRecord>();
    public int StateTicks { get; set; }
    public long NextBattleTick { get; set; }
    // 8.3 (schema v6): route tail [hubs..., ToStationId] (empty = direct) + Q81 state + abort refund.
    public List<int> Route { get; set; } = new List<int>();
    public int RouteIndex { get; set; }
    public bool Aborted { get; set; }
    public long NextRouteCheckTick { get; set; }
    public int LastAbortedToStationId { get; set; }
    public long AbortedToUntilTick { get; set; }
    public float TripCost { get; set; }
    /// <summary>8.4: true for player company convoys (no separate faction; FactionId stays Coalition A).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsPlayerCompany { get; set; }
    /// <summary>8.5 (Q118): abstract convoy carries a super-engine module (faster, higher trip supplies).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasSuperEngine { get; set; }
    /// <summary>8.5: tick when the convoy left Loading (trip duration statistics; saved only when > 0).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long TripStartTick { get; set; }
}

public sealed class SectorState
{
    public int Q { get; set; }
    public int R { get; set; }
    public int OwnerFactionId { get; set; } = -1;
    public long LastBattleTick { get; set; }
    public int BattleCount { get; set; }
    /// <summary>Stage 6: coalition A control share in the sector (0..100).</summary>
    public float ControlA { get; set; }
    /// <summary>Stage 6: coalition B control share in the sector (0..100).</summary>
    public float ControlB { get; set; }
    /// <summary>Stage 6: consecutive ticks the sector has been 100% under one coalition (Q177).</summary>
    public int FullControlTicks { get; set; }
    /// <summary>Stage 6: tick of the last owner change.</summary>
    public long OwnerSinceTick { get; set; }
}

public sealed class StrategyEvent
{
    public long Id { get; set; }
    public long Tick { get; set; }
    public StrategyEventKind Kind { get; set; }
    public int FactionA { get; set; }
    public int FactionB { get; set; }
    public World.WorldVector2 Position { get; set; }
    public string Summary { get; set; } = "";
}

/// <summary>
/// 7.6: consecutive ticks a pending real-battle pair has spent outside every anchor's 35 km zone
/// (schema v5). Non-zero entries only; sorted by Pair (ordinal); each Pair is in PendingPairs.
/// </summary>
public sealed class PendingGraceEntry
{
    public string Pair { get; set; } = "";
    public int Ticks { get; set; }
}

public sealed class StrategyState
{
    public int Version { get; set; } = 1;
    public ulong Seed { get; set; }
    public long Tick { get; set; }
    public List<FleetRecord> Fleets { get; set; } = new List<FleetRecord>();
    public List<ConvoyRecord> Convoys { get; set; } = new List<ConvoyRecord>();
    public List<StationRecord> Stations { get; set; } = new List<StationRecord>();
    public List<SectorState> Sectors { get; set; } = new List<SectorState>();
    public List<StrategyEvent> Events { get; set; } = new List<StrategyEvent>();
    public List<string> PendingPairs { get; set; } = new List<string>();
    /// <summary>7.6: out-of-zone grace counters per pending pair (schema v5, sorted by Pair; empty when in zone).</summary>
    public List<PendingGraceEntry> PendingGrace { get; set; } = new List<PendingGraceEntry>();
    /// <summary>7.6: pending pairs that exceeded the grace window and wait for runtime force-dematerialization (sorted).</summary>
    public List<string> PendingBreaks { get; set; } = new List<string>();
    public long LastEventId { get; set; }
    public int NextFleetId { get; set; }
    public int NextConvoyId { get; set; }
    public int NextStationId { get; set; }
    public int NextShipId { get; set; }
    /// <summary>Stage 6: team-wide reputation toward factions (O-5) and stage 6 tuning.</summary>
    public FactionState Factions { get; set; } = FactionState.CreateInitial();
    public StrategyTuning Tuning { get; set; } = new StrategyTuning();
    /// <summary>Stage 6: capitulation, mother-ship losses, news feed and war statistics.</summary>
    public WarState War { get; set; } = new WarState();
    /// <summary>8.1 (schema v6): Core economy state - ore deposits, shipyard orders.</summary>
    public EconomyState Economy { get; set; } = new EconomyState();
    /// <summary>8.4 (schema v6): player trade company wallet, counters and loss totals.</summary>
    public CompanyState Company { get; set; } = new CompanyState();

    /// <summary>8.6b: tunnel pair runtime state (additive to schema v6; null on pre-8.6b saves until normalized).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<TunnelRecord>? Tunnels { get; set; }

    /// <summary>8.7: rubble/derelict wreck records (additive to schema v6; JSON null on manual edits is backfilled by NormalizeWrecksV6).</summary>
    public List<WreckRecord>? Wrecks { get; set; } = new List<WreckRecord>();

    /// <summary>8.7: next wreck id (sorted unique ids; 1 on fresh state, NormalizeWrecksV6 repairs missing values).</summary>
    public int NextWreckId { get; set; } = 1;


    /// <summary>8.3: runtime-only de-dup of ConvoyRaided events (one per convoy per tick); never serialized.</summary>
    [JsonIgnore]
    public long RaidEventTick { get; set; }
    [JsonIgnore]
    public List<int> RaidEventConvoyIds { get; set; } = new List<int>();

    /// <summary>
    /// H4-M4: deep copy of the strategy state (no JSON) taken on the main thread before a
    /// background save serializes it. Isolated from the live state; produces the same StrategyHash.
    /// </summary>
    public StrategyState CloneForSave()
    {
        var clone = new StrategyState
        {
            Version = Version,
            Seed = Seed,
            Tick = Tick,
            LastEventId = LastEventId,
            NextFleetId = NextFleetId,
            NextConvoyId = NextConvoyId,
            NextStationId = NextStationId,
            NextShipId = NextShipId,
            NextWreckId = NextWreckId,
            // Preserve a null Economy as null (do not mask corruption by inventing an empty block).
            Economy = Economy == null ? null! : CloneEconomy(Economy),
            // 8.4: same fail-closed rule for the company block.
            Company = Company == null ? null! : CloneCompany(Company),
            Factions = new FactionState
            {
                Reputation = Factions == null || Factions.Reputation == null
                    ? new SortedDictionary<int, float>()
                    : new SortedDictionary<int, float>(Factions.Reputation)
            },
            Tuning = Tuning == null ? new StrategyTuning() : CloneTuning(Tuning),
            War = CloneWar(War),
            PendingPairs = PendingPairs == null ? new List<string>() : new List<string>(PendingPairs),
            PendingGrace = ClonePendingGrace(PendingGrace),
            PendingBreaks = PendingBreaks == null ? new List<string>() : new List<string>(PendingBreaks)
        };
        if (Fleets != null)
        {
            for (int i = 0; i < Fleets.Count; i++)
            {
                FleetRecord f = Fleets[i];
                if (f == null) { clone.Fleets.Add(null!); continue; }
                clone.Fleets.Add(new FleetRecord
                {
                    Id = f.Id,
                    FactionId = f.FactionId,
                    Kind = f.Kind,
                    Position = f.Position,
                    HomeStationId = f.HomeStationId,
                    TargetPosition = f.TargetPosition,
                    State = f.State,
                    Ships = CloneShips(f.Ships),
                    PatrolCenter = f.PatrolCenter,
                    RetreatTicks = f.RetreatTicks,
                    StateTicks = f.StateTicks,
                    NextBattleTick = f.NextBattleTick,
                    LastResupplyEventTick = f.LastResupplyEventTick,
                    TargetStationId = f.TargetStationId,
                    HuntPlayer = f.HuntPlayer,
                    LastOrderTick = f.LastOrderTick,
                    ConvoyResponseUntilTick = f.ConvoyResponseUntilTick
                });
            }
        }
        if (Convoys != null)
        {
            for (int i = 0; i < Convoys.Count; i++)
            {
                ConvoyRecord c = Convoys[i];
                if (c == null) { clone.Convoys.Add(null!); continue; }
                clone.Convoys.Add(new ConvoyRecord
                {
                    Id = c.Id,
                    FactionId = c.FactionId,
                    Kind = c.Kind,
                    Position = c.Position,
                    FromStationId = c.FromStationId,
                    ToStationId = c.ToStationId,
                    FieldId = c.FieldId,
                    State = c.State,
                    Cargo = c.Cargo == null ? new SortedDictionary<string, float>(System.StringComparer.Ordinal) : new SortedDictionary<string, float>(c.Cargo, System.StringComparer.Ordinal),
                    Ships = CloneShips(c.Ships),
                    StateTicks = c.StateTicks,
                    NextBattleTick = c.NextBattleTick,
                    Route = c.Route == null ? new List<int>() : new List<int>(c.Route),
                    RouteIndex = c.RouteIndex,
                    Aborted = c.Aborted,
                    NextRouteCheckTick = c.NextRouteCheckTick,
                    LastAbortedToStationId = c.LastAbortedToStationId,
                    AbortedToUntilTick = c.AbortedToUntilTick,
                    TripCost = c.TripCost,
                    IsPlayerCompany = c.IsPlayerCompany,
                    HasSuperEngine = c.HasSuperEngine,
                    TripStartTick = c.TripStartTick
                });
            }
        }
        if (Wrecks != null)
        {
            clone.Wrecks = new List<WreckRecord>();
            for (int i = 0; i < Wrecks.Count; i++)
            {
                WreckRecord w = Wrecks[i];
                if (w == null) { clone.Wrecks.Add(null!); continue; }
                clone.Wrecks.Add(new WreckRecord
                {
                    Id = w.Id,
                    Kind = w.Kind,
                    SourceId = w.SourceId,
                    FactionId = w.FactionId,
                    Position = w.Position,
                    Cargo = w.Cargo == null ? new SortedDictionary<string, float>(System.StringComparer.Ordinal) : new SortedDictionary<string, float>(w.Cargo, System.StringComparer.Ordinal),
                    CreatedTick = w.CreatedTick,
                    ExpireTick = w.ExpireTick
                });
            }
        }
        if (Tunnels != null)
        {
            clone.Tunnels = new List<TunnelRecord>();
            for (int i = 0; i < Tunnels.Count; i++)
            {
                TunnelRecord t = Tunnels[i];
                if (t == null) { clone.Tunnels.Add(null!); continue; }
                clone.Tunnels.Add(new TunnelRecord
                {
                    Id = t.Id,
                    Active = t.Active,
                    OwnerFactionId = t.OwnerFactionId,
                    LastUpkeepTick = t.LastUpkeepTick,
                    InactiveSinceTick = t.InactiveSinceTick,
                    UpkeepPaidCount = t.UpkeepPaidCount
                });
            }
        }
        if (Stations != null)
        {
            for (int i = 0; i < Stations.Count; i++)
            {
                StationRecord s = Stations[i];
                if (s == null) { clone.Stations.Add(null!); continue; }
                clone.Stations.Add(new StationRecord
                {
                    Id = s.Id,
                    StrategicPointId = s.StrategicPointId,
                    Kind = s.Kind,
                    FactionId = s.FactionId,
                    Position = s.Position,
                    RadiusMeters = s.RadiusMeters,
                    Health = s.Health,
                    Inventory = s.Inventory == null ? new SortedDictionary<string, float>(System.StringComparer.Ordinal) : new SortedDictionary<string, float>(s.Inventory, System.StringComparer.Ordinal),
                    InsuranceInventory = s.InsuranceInventory == null ? null : new SortedDictionary<string, float>(s.InsuranceInventory, System.StringComparer.Ordinal),
                    LastProductionTick = s.LastProductionTick,
                    Defense = s.Defense,
                    DestroyedAtTick = s.DestroyedAtTick,
                    CaptureImmuneUntilTick = s.CaptureImmuneUntilTick
                });
            }
        }
        if (Sectors != null)
        {
            for (int i = 0; i < Sectors.Count; i++)
            {
                SectorState s = Sectors[i];
                if (s == null) { clone.Sectors.Add(null!); continue; }
                clone.Sectors.Add(new SectorState
                {
                    Q = s.Q,
                    R = s.R,
                    OwnerFactionId = s.OwnerFactionId,
                    LastBattleTick = s.LastBattleTick,
                    BattleCount = s.BattleCount,
                    ControlA = s.ControlA,
                    ControlB = s.ControlB,
                    FullControlTicks = s.FullControlTicks,
                    OwnerSinceTick = s.OwnerSinceTick
                });
            }
        }
        if (Events != null)
        {
            for (int i = 0; i < Events.Count; i++)
            {
                StrategyEvent e = Events[i];
                if (e == null) { clone.Events.Add(null!); continue; }
                clone.Events.Add(new StrategyEvent
                {
                    Id = e.Id,
                    Tick = e.Tick,
                    Kind = e.Kind,
                    FactionA = e.FactionA,
                    FactionB = e.FactionB,
                    Position = e.Position,
                    Summary = e.Summary
                });
            }
        }
        return clone;
    }

    private static List<PendingGraceEntry> ClonePendingGrace(List<PendingGraceEntry>? grace)
    {
        var list = new List<PendingGraceEntry>();
        if (grace == null) return list;
        for (int i = 0; i < grace.Count; i++)
        {
            PendingGraceEntry g = grace[i];
            if (g == null) { list.Add(null!); continue; }
            list.Add(new PendingGraceEntry { Pair = g.Pair, Ticks = g.Ticks });
        }
        return list;
    }

    private static List<ShipRecord> CloneShips(List<ShipRecord>? ships)
    {
        var list = new List<ShipRecord>();
        if (ships == null) return list;
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord s = ships[i];
            if (s == null) { list.Add(null!); continue; }
            list.Add(new ShipRecord
            {
                Id = s.Id,
                BlueprintId = s.BlueprintId,
                Role = s.Role,
                FactionId = s.FactionId,
                Class = s.Class,
                Position = s.Position,
                RotationRadians = s.RotationRadians,
                HealthFraction = s.HealthFraction,
                Crew = s.Crew,
                CrewFromShip = s.CrewFromShip,
                Supplies = s.Supplies,
                Ammo = s.Ammo,
                Fuel = s.Fuel,
                Energy = s.Energy,
                Cargo = s.Cargo == null ? new SortedDictionary<string, float>(System.StringComparer.Ordinal) : new SortedDictionary<string, float>(s.Cargo, System.StringComparer.Ordinal),
                StateBytes = s.StateBytes,
                StateBytesVersion = s.StateBytesVersion,
                IsPinned = s.IsPinned
            });
        }
        return list;
    }

    private static EconomyState CloneEconomy(EconomyState economy)
    {
        var clone = new EconomyState();
        clone.NextOrderId = economy.NextOrderId;
        clone.ShipsBuilt = economy.ShipsBuilt;
        if (economy.Stats != null)
        {
            foreach (KeyValuePair<string, ResourceFlow> kv in economy.Stats)
            {
                clone.Stats[kv.Key] = kv.Value == null ? new ResourceFlow() : kv.Value.Clone();
            }
        }
        if (economy.ShipyardBuiltByFaction != null) clone.ShipyardBuiltByFaction = new SortedDictionary<int, int>(economy.ShipyardBuiltByFaction);
        if (economy.TradeRevenue != null) clone.TradeRevenue = new SortedDictionary<int, float>(economy.TradeRevenue);
        if (economy.TradeCost != null) clone.TradeCost = new SortedDictionary<int, float>(economy.TradeCost);
        if (economy.ShipyardSpend != null) clone.ShipyardSpend = new SortedDictionary<int, float>(economy.ShipyardSpend);
        if (economy.Deposits != null)
        {
            for (int i = 0; i < economy.Deposits.Count; i++)
            {
                DepositState d = economy.Deposits[i];
                if (d == null) { clone.Deposits.Add(null!); continue; }
                clone.Deposits.Add(new DepositState
                {
                    FieldId = d.FieldId,
                    Ore = d.Ore,
                    Remaining = d.Remaining,
                    LastMinedTick = d.LastMinedTick
                });
            }
        }
        if (economy.ShipOrders != null)
        {
            for (int i = 0; i < economy.ShipOrders.Count; i++)
            {
                ShipOrderRecord o = economy.ShipOrders[i];
                if (o == null) { clone.ShipOrders.Add(null!); continue; }
                clone.ShipOrders.Add(new ShipOrderRecord
                {
                    Id = o.Id,
                    StationId = o.StationId,
                    FactionId = o.FactionId,
                    BlueprintId = o.BlueprintId,
                    Role = o.Role,
                    Class = o.Class,
                    StartTick = o.StartTick,
                    ReadyTick = o.ReadyTick
                });
            }
        }
        clone.ConvoysRobbed = economy.ConvoysRobbed;
        clone.ConvoyCargoLost = economy.ConvoyCargoLost;
        clone.ConvoysBuilt = economy.ConvoysBuilt;
        clone.ConvoyResponses = economy.ConvoyResponses;
        clone.ConvoysRerouted = economy.ConvoysRerouted;
        clone.ConvoysAborted = economy.ConvoysAborted;
        clone.NextConvoyOrderId = economy.NextConvoyOrderId;
        // 8.5 (Q118/Q125): super-engine counters and trip supply split.
        clone.SuperEngineConvoysBuilt = economy.SuperEngineConvoysBuilt;
        clone.SuperEngineTripsCompleted = economy.SuperEngineTripsCompleted;
        clone.NormalTripsCompleted = economy.NormalTripsCompleted;
        clone.SuperEngineTripTicksTotal = economy.SuperEngineTripTicksTotal;
        clone.NormalTripTicksTotal = economy.NormalTripTicksTotal;
        clone.SuperEngineSupplyUsed = economy.SuperEngineSupplyUsed;
        clone.NormalSupplyUsed = economy.NormalSupplyUsed;
        clone.WrecksCreated = economy.WrecksCreated;
        clone.WrecksSalvaged = economy.WrecksSalvaged;
        clone.WrecksExpired = economy.WrecksExpired;
        clone.WrecksDiscarded = economy.WrecksDiscarded;
        if (economy.ConvoyOrders != null)
        {
            for (int i = 0; i < economy.ConvoyOrders.Count; i++)
            {
                ConvoyOrderRecord o = economy.ConvoyOrders[i];
                if (o == null) { clone.ConvoyOrders.Add(null!); continue; }
                clone.ConvoyOrders.Add(new ConvoyOrderRecord
                {
                    Id = o.Id,
                    StationId = o.StationId,
                    FactionId = o.FactionId,
                    Kind = o.Kind,
                    Transports = o.Transports,
                    Escorts = o.Escorts,
                    StartTick = o.StartTick,
                    ReadyTick = o.ReadyTick
                });
            }
        }
        return clone;
    }

    private static CompanyState CloneCompany(CompanyState c)
    {
        return new CompanyState
        {
            Money = c.Money,
            ConvoysSent = c.ConvoysSent,
            ConvoysArrived = c.ConvoysArrived,
            ConvoysLost = c.ConvoysLost,
            ConvoysRobbed = c.ConvoysRobbed,
            ShipsLost = c.ShipsLost,
            Income = c.Income,
            Expenses = c.Expenses,
            CargoLostUnits = c.CargoLostUnits,
            CargoLostValue = c.CargoLostValue,
            ShipLostValue = c.ShipLostValue,
            SuperEnginesOwned = c.SuperEnginesOwned,
            SuperEnginesBought = c.SuperEnginesBought,
            SuperEnginesSold = c.SuperEnginesSold,
            SuperEngineConvoysSent = c.SuperEngineConvoysSent,
            SuperEngineSpend = c.SuperEngineSpend
        };
    }

    private static StrategyTuning CloneTuning(StrategyTuning t)
    {
        return new StrategyTuning
        {
            CapitulationControlShare = t.CapitulationControlShare,
            CapitulationHoldTicks = t.CapitulationHoldTicks,
            MinCapitulationTick = t.MinCapitulationTick,
            MotherShipLossPenalty = t.MotherShipLossPenalty,
            FullControlResettleTicks = t.FullControlResettleTicks,
            ResettlementMinorShare = t.ResettlementMinorShare,
            StationRebuildTicks = t.StationRebuildTicks,
            StationRebuildDefenseBonus = t.StationRebuildDefenseBonus,
            MaxStationDefense = t.MaxStationDefense,
            StationCaptureHealth = t.StationCaptureHealth,
            StationSiegeDamagePerPower = t.StationSiegeDamagePerPower,
            BattleControlShift = t.BattleControlShift,
            PlayerBattleAidControlShift = t.PlayerBattleAidControlShift,
            StationCaptureControlShift = t.StationCaptureControlShift,
            PirateRaidControlShift = t.PirateRaidControlShift,
            OwnerControlThreshold = t.OwnerControlThreshold,
            PlayerThreatThresholdPower = t.PlayerThreatThresholdPower,
            PlayerThreatCooldownTicks = t.PlayerThreatCooldownTicks,
            DepositMaxOre = t.DepositMaxOre,
            DepositRegenPerTick = t.DepositRegenPerTick,
            DepositRegenDelayTicks = t.DepositRegenDelayTicks,
            RepairSupplyPerTick = t.RepairSupplyPerTick,
            SalvageFraction = t.SalvageFraction,
            PriceWarModifier = t.PriceWarModifier,
            PricePirateModifier = t.PricePirateModifier,
            PriceDeficitModifier = t.PriceDeficitModifier,
            PriceSurplusModifier = t.PriceSurplusModifier,
            PriceEventWindowTicks = t.PriceEventWindowTicks,
            PriceWarRadiusMeters = t.PriceWarRadiusMeters,
            PricePirateRadiusMeters = t.PricePirateRadiusMeters,
            PriceTargetStock = t.PriceTargetStock,
            ShipyardBuildTicksSmall = t.ShipyardBuildTicksSmall,
            ShipyardBuildTicksMedium = t.ShipyardBuildTicksMedium,
            ShipyardBuildTicksLarge = t.ShipyardBuildTicksLarge,
            StationDestroyLossFraction = t.StationDestroyLossFraction,
            StationDestroyInsuranceFraction = t.StationDestroyInsuranceFraction,
            StationRebuildReturnFraction = t.StationRebuildReturnFraction,
            ShipyardMaxNewShipsPerFaction = t.ShipyardMaxNewShipsPerFaction,
            ShipyardOrderIntervalTicks = t.ShipyardOrderIntervalTicks,
            FactoryRateFactor = t.FactoryRateFactor,
            FactoryPeriodTicks = t.FactoryPeriodTicks,
            PricePeriodTicks = t.PricePeriodTicks,
            ConvoyMinPerFaction = t.ConvoyMinPerFaction,
            ConvoyMinMiningPerFaction = t.ConvoyMinMiningPerFaction,
            ConvoyMaxOrdersPerFaction = t.ConvoyMaxOrdersPerFaction,
            ConvoyOrderIntervalTicks = t.ConvoyOrderIntervalTicks,
            ConvoyOrderTicks = t.ConvoyOrderTicks,
            ConvoyMinTransports = t.ConvoyMinTransports,
            ConvoyMaxTransports = t.ConvoyMaxTransports,
            ConvoyMinEscorts = t.ConvoyMinEscorts,
            ConvoyMaxEscorts = t.ConvoyMaxEscorts,
            ConvoyMaxRouteHops = t.ConvoyMaxRouteHops,
            RouteThreatRadiusMeters = t.RouteThreatRadiusMeters,
            RouteThreatMemoryTicks = t.RouteThreatMemoryTicks,
            RouteCheckIntervalTicks = t.RouteCheckIntervalTicks,
            PirateRegionRadiusMeters = t.PirateRegionRadiusMeters,
            PirateRaidChanceInPirateRegion = t.PirateRaidChanceInPirateRegion,
            PirateRaidChanceElsewhere = t.PirateRaidChanceElsewhere,
            PirateRaidCargoLossFraction = t.PirateRaidCargoLossFraction,
            PirateBattleRobberyChanceWin = t.PirateBattleRobberyChanceWin,
            PirateBattleRobberyChanceLose = t.PirateBattleRobberyChanceLose,
            ConvoyRaidShipLossChance = t.ConvoyRaidShipLossChance,
            ConvoyDistressRadiusMeters = t.ConvoyDistressRadiusMeters,
            ConvoyRespondersMax = t.ConvoyRespondersMax,
            ConvoyResponseHoldTicks = t.ConvoyResponseHoldTicks,
            ConvoyFuelPerShipPerTrip = t.ConvoyFuelPerShipPerTrip,
            ConvoySuppliesPerShipPerTrip = t.ConvoySuppliesPerShipPerTrip,
            CompanyStartMoney = t.CompanyStartMoney,
            CompanyTripExpensePerShip = t.CompanyTripExpensePerShip,
            CompanyAutoConvoyTarget = t.CompanyAutoConvoyTarget,
            CompanyAutoIntervalTicks = t.CompanyAutoIntervalTicks,
            CompanyDockRadiusMeters = t.CompanyDockRadiusMeters,
            MarketMidPhaseTick = t.MarketMidPhaseTick,
            MarketLatePhaseTick = t.MarketLatePhaseTick,
            SuperEngineBasePrice = t.SuperEngineBasePrice,
            SuperEngineSellFraction = t.SuperEngineSellFraction,
            SuperEngineReputationThreshold = t.SuperEngineReputationThreshold,
            MarketMaxPurchase = t.MarketMaxPurchase,
            ConvoySuperEngineSpeedMultiplier = t.ConvoySuperEngineSpeedMultiplier,
            ConvoySuperEngineSupplyMultiplier = t.ConvoySuperEngineSupplyMultiplier,
            NpcConvoySuperEngineChanceMid = t.NpcConvoySuperEngineChanceMid,
            NpcConvoySuperEngineChanceLate = t.NpcConvoySuperEngineChanceLate,
            TunnelUpkeepSuppliesPerHour = t.TunnelUpkeepSuppliesPerHour,
            TunnelActivationCooldownTicks = t.TunnelActivationCooldownTicks,
            TunnelMaxActiveTunnels = t.TunnelMaxActiveTunnels,
            WreckLifetimeTicks = t.WreckLifetimeTicks,
            WreckSalvageDelayTicks = t.WreckSalvageDelayTicks,
            WreckSalvageRadiusMeters = t.WreckSalvageRadiusMeters,
            MaxWrecks = t.MaxWrecks,
            StationWreckSalvageFraction = t.StationWreckSalvageFraction
        };
    }

    private static WarState CloneWar(WarState? w)
    {
        if (w == null) return new WarState();
        var clone = new WarState
        {
            CoalitionACapitulated = w.CoalitionACapitulated,
            CoalitionBCapitulated = w.CoalitionBCapitulated,
            WinnerFactionId = w.WinnerFactionId,
            CapitulatedTick = w.CapitulatedTick,
            ControlBelowTicksA = w.ControlBelowTicksA,
            ControlBelowTicksB = w.ControlBelowTicksB,
            MotherShipsLostA = w.MotherShipsLostA,
            MotherShipsLostB = w.MotherShipsLostB,
            LastBattleTick = w.LastBattleTick,
            LastBattleWinner = w.LastBattleWinner,
            LastBattleSummary = w.LastBattleSummary,
            LastPlayerThreatTick = w.LastPlayerThreatTick,
            LastNewsId = w.LastNewsId,
            Stats = w.Stats == null ? new WarStats() : new WarStats
            {
                Battles = w.Stats.Battles,
                StationsDestroyed = w.Stats.StationsDestroyed,
                StationsBuilt = w.Stats.StationsBuilt,
                StationsCaptured = w.Stats.StationsCaptured,
                SectorCaptures = w.Stats.SectorCaptures,
                SectorResettles = w.Stats.SectorResettles,
                MaxFullControlTicks = w.Stats.MaxFullControlTicks,
                PlayerThreatDispatches = w.Stats.PlayerThreatDispatches,
                MotherShipsLost = w.Stats.MotherShipsLost,
                Capitulations = w.Stats.Capitulations
            }
        };
        if (w.News != null)
        {
            for (int i = 0; i < w.News.Count; i++)
            {
                WarNews n = w.News[i];
                if (n == null) { clone.News.Add(null!); continue; }
                clone.News.Add(new WarNews
                {
                    Id = n.Id,
                    Tick = n.Tick,
                    Kind = n.Kind,
                    FactionA = n.FactionA,
                    FactionB = n.FactionB,
                    Position = n.Position,
                    Summary = n.Summary
                });
            }
        }
        return clone;
    }
}
