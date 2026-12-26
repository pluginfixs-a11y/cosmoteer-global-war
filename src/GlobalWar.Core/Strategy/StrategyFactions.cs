namespace GlobalWar.Core.Strategy;

/// <summary>
/// Strategic factions and their mapping to vanilla player indexes and teams.
/// Faction ids: 0 coalition A (player side), 1 coalition B, 2 pirates, 3 traders/companies, -1 neutral.
/// </summary>
public static class StrategyFactions
{
    public const int CoalitionA = 0;
    public const int CoalitionB = 1;
    public const int Pirates = 2;
    public const int Traders = 3;
    public const int Neutral = -1;

    public const int ImperiumMilitary = 300;
    public const int ImperiumCivilian = 301;
    public const int CabalMilitary = 200;
    public const int CabalCivilian = 201;
    public const int MonolithCivilian = 101;
    public const int Barbarian = -2;

    public static int PlayerIndexFor(int factionId, bool civilian)
    {
        return factionId switch
        {
            CoalitionA => civilian ? ImperiumCivilian : ImperiumMilitary,
            CoalitionB => civilian ? CabalCivilian : CabalMilitary,
            Pirates => Barbarian,
            Traders => MonolithCivilian,
            _ => -1
        };
    }

    public static string BlueprintFactionFor(int factionId)
    {
        return factionId switch
        {
            CoalitionA => "imperium",
            CoalitionB => "cabal",
            Pirates => "fringe",
            _ => "monolith"
        };
    }

    /// <summary>Team used by the mod's AreEnemies/AreAllies override. </summary>
    public static int TeamForPlayerIndex(int playerIndex)
    {
        return playerIndex switch
        {
            0 => 0,
            ImperiumMilitary or ImperiumCivilian => 0,
            CabalMilitary or CabalCivilian => 1,
            Barbarian => 2,
            MonolithCivilian => 3,
            _ => playerIndex
        };
    }

    public static int TeamForFaction(int factionId)
    {
        return factionId switch
        {
            CoalitionA => 0,
            CoalitionB => 1,
            Pirates => 2,
            Traders => 3,
            _ => Neutral
        };
    }

    public static bool Hostile(int factionA, int factionB)
    {
        if (factionA == factionB)
        {
            return false;
        }
        if (factionA == Pirates || factionB == Pirates)
        {
            return true;
        }
        return (factionA == CoalitionA && factionB == CoalitionB) || (factionA == CoalitionB && factionB == CoalitionA);
    }

    /// <summary>Enemy check for vanilla player indexes used by materialized ships (mirrors Hostile).</summary>
    public static bool AreEnemiesByPlayerIndex(int playerIndexA, int playerIndexB)
    {
        if (playerIndexA == -3 || playerIndexB == -3)
        {
            return false;
        }
        if (playerIndexA == -4 || playerIndexB == -4)
        {
            return false;
        }
        if (playerIndexA == playerIndexB)
        {
            return false;
        }
        if (playerIndexA == Barbarian || playerIndexB == Barbarian)
        {
            return true;
        }
        if (playerIndexA < 0 || playerIndexB < 0)
        {
            return false;
        }
        int teamA = TeamForPlayerIndex(playerIndexA);
        int teamB = TeamForPlayerIndex(playerIndexB);
        if (teamA == 3 || teamB == 3)
        {
            // Traders/companies are neutral and never enemies of anyone.
            return false;
        }
        return (teamA == 0 && teamB == 1) || (teamA == 1 && teamB == 0);
    }

    public static bool AreAlliesByPlayerIndex(int playerIndexA, int playerIndexB)
    {
        if (playerIndexA == -4 || playerIndexB == -4)
        {
            return true;
        }
        if (playerIndexA < 0 || playerIndexB < 0)
        {
            return false;
        }
        int teamA = TeamForPlayerIndex(playerIndexA);
        if (teamA == 3)
        {
            return TeamForPlayerIndex(playerIndexB) == 3;
        }
        return teamA == TeamForPlayerIndex(playerIndexB) && teamA != 2;
    }
}
