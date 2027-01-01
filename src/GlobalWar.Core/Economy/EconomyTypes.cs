using System;
using System.Collections.Generic;
using GlobalWar.Core.Convoys;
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

/// <summary>8.1/8.2: Core economy state stored in StrategyState.Economy (schema v6).</summary>
public sealed class EconomyState
{
    public List<DepositState> Deposits { get; set; } = new List<DepositState>();
    public List<ShipOrderRecord> ShipOrders { get; set; } = new List<ShipOrderRecord>();
    public int NextOrderId { get; set; } = 1;
    /// <summary>8.2: per-resource flow counters (keys from ResourceCatalog.Ids).</summary>
    public SortedDictionary<string, ResourceFlow> Stats { get; set; } = new SortedDictionary<string, ResourceFlow>(StringComparer.Ordinal);
    public int ShipsBuilt { get; set; }
    public SortedDictionary<int, int> ShipyardBuiltByFaction { get; set; } = new SortedDictionary<int, int>();
    /// <summary>8.2: cumulative trade/shipyard money flows per faction (valued at PriceTable).</summary>
    public SortedDictionary<int, float> TradeRevenue { get; set; } = new SortedDictionary<int, float>();
    public SortedDictionary<int, float> TradeCost { get; set; } = new SortedDictionary<int, float>();
    public SortedDictionary<int, float> ShipyardSpend { get; set; } = new SortedDictionary<int, float>();
    // 8.3 (schema v6): convoy robbery/replenishment counters and orders.
    public int ConvoysRobbed { get; set; }
    public float ConvoyCargoLost { get; set; }
    public int ConvoysBuilt { get; set; }
    public int ConvoyResponses { get; set; }
    public int ConvoysRerouted { get; set; }
    public int ConvoysAborted { get; set; }
    public List<ConvoyOrderRecord> ConvoyOrders { get; set; } = new List<ConvoyOrderRecord>();
    public int NextConvoyOrderId { get; set; } = 1;
    // 8.5 (Q118): super-engine convoy counters and trip supply usage split (fuel + supplies).
    public int SuperEngineConvoysBuilt { get; set; }
    public int SuperEngineTripsCompleted { get; set; }
    public int NormalTripsCompleted { get; set; }
    public long SuperEngineTripTicksTotal { get; set; }
    public long NormalTripTicksTotal { get; set; }
    public float SuperEngineSupplyUsed { get; set; }
    public float NormalSupplyUsed { get; set; }
    // 8.7: wreck accounting counters (active wrecks live in StrategyState.Wrecks).
    public long WrecksCreated { get; set; }
    public long WrecksSalvaged { get; set; }
    public long WrecksExpired { get; set; }
    public long WrecksDiscarded { get; set; }
}

/// <summary>
/// 8.2: multi-input/multi-output factory recipe. 8.1's single-input recipe was extended instead of
/// adding a second recipe type; inputs and outputs scale with ticks * FactoryRateFactor.
/// </summary>
public sealed class ProductionRecipe
{
    public string Id { get; }
    public (string Resource, float PerTick)[] Inputs { get; }
    public (string Resource, float PerTick)[] Outputs { get; }

    public ProductionRecipe(string id, (string Resource, float PerTick)[] inputs, (string Resource, float PerTick)[] outputs)
    {
        Id = id;
        Inputs = inputs;
        Outputs = outputs;
    }
}

public sealed class ShipCost
{
    public SortedDictionary<string, float> Resources { get; } = new SortedDictionary<string, float>(StringComparer.Ordinal);
    public long BuildTicks { get; set; }
}
