using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;

namespace GlobalWar.Core.Radar;

/// <summary>
/// Faction mapping for radar entities (I3-minor): a local player ship reports the observer's
/// faction (world.PlayerFactionId), materialized faction ships map by their vanilla PlayerIndex.
/// </summary>
public static class RadarFactionMapping
{
    public static int ForPlayerIndex(int playerIndex)
    {
        if (playerIndex == 0 || playerIndex == StrategyFactions.ImperiumMilitary || playerIndex == StrategyFactions.ImperiumCivilian) return StrategyFactions.CoalitionA;
        if (playerIndex == StrategyFactions.CabalMilitary || playerIndex == StrategyFactions.CabalCivilian) return StrategyFactions.CoalitionB;
        if (playerIndex == StrategyFactions.Barbarian) return StrategyFactions.Pirates;
        if (playerIndex == StrategyFactions.MonolithCivilian || playerIndex == FactionModel.MonolithMilitary) return StrategyFactions.Traders;
        if (playerIndex == StrategyFactions.IoMilitary || playerIndex == StrategyFactions.IoCivilian) return StrategyFactions.MiningCompanies;
        if (playerIndex == StrategyFactions.FringeMilitary || playerIndex == StrategyFactions.FringeCivilian) return StrategyFactions.Mercenaries;
        return StrategyFactions.Neutral;
    }

    public static int FactionForShip(bool isWreck, bool isLocalPlayerShip, int playerIndex, int observerFactionId)
    {
        if (isWreck) return StrategyFactions.Neutral;
        if (isLocalPlayerShip) return observerFactionId;
        return ForPlayerIndex(playerIndex);
    }
}
