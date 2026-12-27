using GlobalWar.Core.Factions;

namespace GlobalWar.Core.Strategy;

/// <summary>
/// Facade over <see cref="FactionModel"/> kept for existing game callers and tests.
/// Faction ids: 0 coalition A (player side), 1 coalition B, 2 pirates, 3 traders, 4 mining companies,
/// 5 mercenaries, -1 neutral.
/// </summary>
public static class StrategyFactions
{
    public const int CoalitionA = FactionModel.CoalitionA;
    public const int CoalitionB = FactionModel.CoalitionB;
    public const int Pirates = FactionModel.Pirates;
    public const int Traders = FactionModel.Traders;
    public const int MiningCompanies = FactionModel.MiningCompanies;
    public const int Mercenaries = FactionModel.Mercenaries;
    public const int Neutral = FactionModel.Neutral;

    public const int ImperiumMilitary = FactionModel.ImperiumMilitary;
    public const int ImperiumCivilian = FactionModel.ImperiumCivilian;
    public const int CabalMilitary = FactionModel.CabalMilitary;
    public const int CabalCivilian = FactionModel.CabalCivilian;
    public const int MonolithCivilian = FactionModel.MonolithCivilian;
    public const int FringeMilitary = FactionModel.FringeMilitary;
    public const int FringeCivilian = FactionModel.FringeCivilian;
    public const int IoMilitary = FactionModel.IoMilitary;
    public const int IoCivilian = FactionModel.IoCivilian;
    public const int Barbarian = FactionModel.Barbarian;

    public static int PlayerIndexFor(int factionId, bool civilian)
    {
        return FactionModel.PlayerIndexFor(factionId, civilian);
    }

    public static string BlueprintFactionFor(int factionId)
    {
        return FactionModel.BlueprintFactionFor(factionId);
    }

    /// <summary>Team used by the mod's AreEnemies/AreAllies override.</summary>
    public static int TeamForPlayerIndex(int playerIndex)
    {
        return FactionModel.TeamForPlayerIndex(playerIndex);
    }

    public static int TeamForFaction(int factionId)
    {
        return FactionModel.TeamForFaction(factionId);
    }

    public static bool Hostile(int factionA, int factionB)
    {
        return FactionModel.BaseHostile(factionA, factionB);
    }

    /// <summary>Enemy check for vanilla player indexes used by materialized ships (mirrors Hostile).</summary>
    public static bool AreEnemiesByPlayerIndex(int playerIndexA, int playerIndexB)
    {
        return FactionModel.AreEnemiesByPlayerIndex(playerIndexA, playerIndexB);
    }

    public static bool AreAlliesByPlayerIndex(int playerIndexA, int playerIndexB)
    {
        return FactionModel.AreAlliesByPlayerIndex(playerIndexA, playerIndexB);
    }
}
