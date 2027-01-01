using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Convoys;

/// <summary>8.3: abstract convoy build order at a coalition shipyard (schema v6).</summary>
public sealed class ConvoyOrderRecord
{
    public int Id { get; set; }
    public int StationId { get; set; }
    public int FactionId { get; set; }
    public ConvoyKind Kind { get; set; }
    public int Transports { get; set; }
    public int Escorts { get; set; }
    public long StartTick { get; set; }
    public long ReadyTick { get; set; }
}

/// <summary>8.3: convoy composition (2-4 transports + 2-4 escorts).</summary>
public readonly struct ConvoyComposition
{
    public int Transports { get; }
    public int Escorts { get; }

    public ConvoyComposition(int transports, int escorts)
    {
        Transports = transports;
        Escorts = escorts;
    }

    public int ShipCount => Transports + Escorts;
}

/// <summary>8.3: runtime-only distress alert raised by a robbery for Q71/Q80 patrol reaction.</summary>
public sealed class ConvoyAlert
{
    public int ConvoyId { get; set; }
    public int FactionId { get; set; }
    public WorldVector2 Position { get; set; }
    public WorldVector2 AttackerPosition { get; set; }
    public int PirateFleetId { get; set; }
}
