using System.Collections.Generic;

namespace GlobalWar.Core.Company;

/// <summary>8.4: player trade company wallet, flows and loss counters (schema v6).</summary>
public sealed class CompanyState
{
    public int Money { get; set; }
    public int ConvoysSent { get; set; }
    public int ConvoysArrived { get; set; }
    public int ConvoysLost { get; set; }
    public int ConvoysRobbed { get; set; }
    public int ShipsLost { get; set; }
    public float Income { get; set; }
    public float Expenses { get; set; }
    public float CargoLostUnits { get; set; }
    public float CargoLostValue { get; set; }
    public float ShipLostValue { get; set; }
    // 8.5 (Q125/Q118): super-engine parts bought/sold/spent and company convoys sent with one.
    public int SuperEnginesOwned { get; set; }
    public int SuperEnginesBought { get; set; }
    public int SuperEnginesSold { get; set; }
    public int SuperEngineConvoysSent { get; set; }
    public float SuperEngineSpend { get; set; }
}

/// <summary>8.4: request to assemble one company trade convoy at a station.</summary>
public sealed class CompanyConvoyRequest
{
    public int FromStationId { get; set; }
    public int ToStationId { get; set; }
    public int Transports { get; set; }
    public int Escorts { get; set; }
    public SortedDictionary<string, float>? Cargo { get; set; }
    public string? TransportBlueprintId { get; set; }
    public string? EscortBlueprintId { get; set; }
    /// <summary>8.5 (Q118): spend one owned super-engine part to mark the convoy.</summary>
    public bool SuperEngine { get; set; }
}

/// <summary>8.4: minimal adapter contract for future UI (9/12); game-free command record.</summary>
public sealed class CompanyCommand
{
    public string Op { get; set; } = "";
    // assemble
    public int From { get; set; }
    public int To { get; set; }
    public int Transports { get; set; }
    public int Escorts { get; set; }
    public SortedDictionary<string, float>? Cargo { get; set; }
    public string? TransportBlueprintId { get; set; }
    public string? EscortBlueprintId { get; set; }
    // sell / buy
    public int Station { get; set; }
    public int Convoy { get; set; }
    public string? Resource { get; set; }
    public float Amount { get; set; }
    public int Dest { get; set; }
    // 8.5: assemble with a super-engine module (buy-engine/sell-engine reuse Station/Amount).
    public bool SuperEngine { get; set; }
}

/// <summary>8.4: result of one company command (never throws on bad input).</summary>
public sealed class CompanyCommandResult
{
    public bool Ok { get; set; }
    public string Error { get; set; } = "";
    public int ConvoyId { get; set; }
    public float Amount { get; set; }
    public string Summary { get; set; } = "";
}
