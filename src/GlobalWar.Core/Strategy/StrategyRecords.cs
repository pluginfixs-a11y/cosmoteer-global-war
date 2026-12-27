using System.Collections.Generic;
using System.Text.Json.Serialization;
using GlobalWar.Core.Factions;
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
    RealBattleResolved = 15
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
    public int Crew { get; set; }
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
    public long LastProductionTick { get; set; }
    /// <summary>Station defense rating; destroyed stations are rebuilt with a higher defense (Q174.3).</summary>
    public float Defense { get; set; } = StrategyTuning.DefaultStationDefense;
    /// <summary>Tick the station was destroyed (0 = alive); rebuilt after StrategyTuning.StationRebuildTicks.</summary>
    public long DestroyedAtTick { get; set; }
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
}
