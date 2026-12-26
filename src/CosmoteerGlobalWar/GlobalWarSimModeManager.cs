using Cosmoteer.Modes;
using Cosmoteer.Simulation;
using GlobalWar.Core.Strategy;
using Halfling.Serialization;
using Halfling.Serialization.Generic;

namespace GlobalWar;

[ReflectiveSerialization(Explicit = true)]
[SerialDerivedType(TypeName = "GlobalWarSim")]
internal sealed class GlobalWarSimModeManager : SimModeManager
{
    public GlobalWarSimModeManager(SimRoot sim)
        : base(sim)
    {
    }

    [GenericConstructor]
    private GlobalWarSimModeManager(GenericSerialReader reader)
        : base(SerialState.CurrentOperation.GetCustomObject<SimRoot>())
    {
        using SerialState serialState = SerialState.BeginOperation();
        serialState.SetCustomObject((SimModeManager?)this);
        reader.ReflectiveRead(this);
    }

    public override bool AreEnemies(int player1, int player2)
    {
        return StrategyFactions.AreEnemiesByPlayerIndex(player1, player2);
    }

    public override bool AreAllies(int player1, int player2)
    {
        return StrategyFactions.AreAlliesByPlayerIndex(player1, player2);
    }
}
