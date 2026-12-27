using System.Collections.Generic;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Ships.Parts.Defenses;

namespace GlobalWar;

/// <summary>Shield charge captured on entering Charging, before ZeroShields.</summary>
internal readonly struct ShieldResourceSnapshot
{
    public ShieldResourceSnapshot(ArcShield shield, int resources)
    {
        Shield = shield;
        Resources = resources;
    }

    public ArcShield Shield { get; }

    public int Resources { get; }
}

internal sealed class ShipBoostState
{
    public ShipBoostState(BoostTuning cfg)
    {
        Timers = new BoostTimers(cfg);
    }

    public BoostTimers Timers { get; }

    public BoostPhase LastPhase { get; set; } = BoostPhase.Idle;

    public double LastNow { get; set; } = double.NaN;

    public double NextTelemetryAt { get; set; }

    public bool TurnCapApplied { get; set; }

    public float StoredMaxAngularVelocity { get; set; }

    public float StoredBaseAngularVelocity { get; set; }

    public bool BaseAngularCaptured { get; set; }

    public bool DragBound { get; set; }

    public int LastSuperEngineCount { get; set; }

    public double LastMultiplier { get; set; } = 1.0;

    public bool LoggedOver600 { get; set; }

    public bool LoggedOver100km { get; set; }

    /// <summary>h6: true when the current boost was started by the AI (cancelled on damage/config off).</summary>
    public bool AiStarted { get; set; }

    /// <summary>Velocity at the moment Recovery braking started; brake curve = this * exp(-rate * elapsed).</summary>
    public System.Numerics.Vector2 BrakeVelocity { get; set; }

    /// <summary>
    /// Shield resources captured on entering Charging (before ZeroShields). Restored only on a forced
    /// cancel for snapshot/AI; the normal Idle transition keeps ZeroShields as the master contract.
    /// </summary>
    public List<ShieldResourceSnapshot> ShieldSnapshots { get; } = new List<ShieldResourceSnapshot>();
}
