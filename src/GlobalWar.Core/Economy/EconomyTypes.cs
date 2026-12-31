using System.Collections.Generic;
using GlobalWar.Core.Strategy;

namespace GlobalWar.Core.Economy;

/// <summary>8.1: one ore deposit per world asteroid field (schema v6).</summary>
public sealed class DepositState
{
    public int FieldId { get; set; }
    public string Ore { get; set; } = ResourceKind.Iron;
    public float Remaining { get; set; }
    public long LastMinedTick { get; set; }
}

/// <summary>8.1: abstract shipyard build order (no physical shipyard part until 11b).</summary>
public sealed class ShipOrderRecord
{
    public int Id { get; set; }
    public int StationId { get; set; }
    public int FactionId { get; set; }
    public string BlueprintId { get; set; } = "";
    public ShipRole Role { get; set; }
    public ShipClass Class { get; set; }
    public long StartTick { get; set; }
    public long ReadyTick { get; set; }
}

/// <summary>8.1: Core economy state stored in StrategyState.Economy (schema v6).</summary>
public sealed class EconomyState
{
    public List<DepositState> Deposits { get; set; } = new List<DepositState>();
    public List<ShipOrderRecord> ShipOrders { get; set; } = new List<ShipOrderRecord>();
    public int NextOrderId { get; set; } = 1;
}

public sealed record ProductionRecipe(string Id, string Input, float InputPerTick, string Output, float OutputPerTick);

public sealed class ShipCost
{
    public SortedDictionary<string, float> Resources { get; } = new SortedDictionary<string, float>(System.StringComparer.Ordinal);
    public long BuildTicks { get; set; }
}
