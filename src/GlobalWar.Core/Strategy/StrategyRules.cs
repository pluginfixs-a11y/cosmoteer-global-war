using GlobalWar.Core.Factions;

namespace GlobalWar.Core.Strategy;

/// <summary>7.5: shared strategy rules used by both Core and the game-side runtime.</summary>
public static class StrategyRules
{
    /// <summary>
    /// Critical (eviction-priority) units: both coalitions (A and B). Critical records are evicted
    /// only after all non-critical records when the materialization ship budget overflows.
    /// </summary>
    public static bool IsCritical(int factionId)
    {
        return factionId == FactionModel.CoalitionA || factionId == FactionModel.CoalitionB;
    }
}
