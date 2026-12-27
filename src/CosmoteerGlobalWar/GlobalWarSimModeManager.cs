using Cosmoteer.Modes;
using Cosmoteer.Simulation;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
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
        if (!StrategyFactions.AreEnemiesByPlayerIndex(player1, player2))
        {
            return false;
        }
        // Stage 6 (O-8): after capitulation the coalitions no longer fight in the real sim either.
        // Pinned live coalition ships keep their old player index; the static matrix alone would
        // keep them at war with the winner. The war state lives in the active mode manager.
        int teamA = StrategyFactions.TeamForPlayerIndex(player1);
        int teamB = StrategyFactions.TeamForPlayerIndex(player2);
        if ((teamA == StrategyFactions.CoalitionA && teamB == StrategyFactions.CoalitionB)
            || (teamA == StrategyFactions.CoalitionB && teamB == StrategyFactions.CoalitionA))
        {
            StrategyState? strategy = GlobalWarGameModeManager.Active?.State.Strategy;
            if (strategy != null)
            {
                return WarSystem.IsHostile(strategy, teamA, teamB);
            }
        }
        return true;
    }

    public override bool AreAllies(int player1, int player2)
    {
        return StrategyFactions.AreAlliesByPlayerIndex(player1, player2);
    }
}
