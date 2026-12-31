using System;
using System.Collections.Generic;

namespace GlobalWar.Core.Strategy;

/// <summary>
/// Pure runtime-side decisions (iteration 015): frame budgets, blueprint-fallback scaling,
/// roundtrip tolerance and StateBytes prune policy. Kept in Core so xUnit covers them without game types.
/// </summary>
public static class StrategyRuntimeRules
{
    public const double MaterializationFrameBudgetMs = 8.0;
    public const double DematerializationFrameBudgetMs = 6.0;
    /// <summary>7.4: separate per-frame budget for station LOD jobs (never shared with fleet jobs).</summary>
    public const double StationFrameBudgetMs = 8.0;
    /// <summary>7.7 G2: time budget per RunPass for issuing ship commands (MoveCommand/AttackCommand).
    /// A 100-ship 50v50 first order burst took ~110 ms in one frame; commands are now spread over
    /// passes (at least one command per pass) so frame time stays bounded.</summary>
    public const double CommandIssueBudgetMs = 4.0;
    /// <summary>7.7-prep (05-B2): shared fail-closed threshold for fleet and station breaking demat.</summary>
    public const int BreakingDematMaxAttempts = 3;
    public const float RoundtripHealthTolerance = 0.02f;
    public const float PendingPairDamageEpsilon = 0.001f;

    /// <summary>H1-B1: scaled part health when a materialized record falls back to its blueprint.</summary>
    public static int ScalePartHealth(int partMaxHealth, float healthFraction)
    {
        if (partMaxHealth <= 0)
        {
            return 0;
        }
        if (float.IsNaN(healthFraction) || float.IsInfinity(healthFraction))
        {
            return partMaxHealth;
        }
        float clamped = Math.Clamp(healthFraction, 0f, 1f);
        if (clamped >= 1f)
        {
            return partMaxHealth;
        }
        int scaled = (int)MathF.Round(partMaxHealth * clamped, MidpointRounding.AwayFromZero);
        return Math.Clamp(scaled, 1, partMaxHealth);
    }

    /// <summary>H1-B1: how many crew members to remove when falling back to a blueprint.</summary>
    public static int CrewToRemove(int currentCrew, int targetCrew)
    {
        if (targetCrew < 0) targetCrew = 0;
        return Math.Max(0, currentCrew - targetCrew);
    }

    /// <summary>H1-n3: roundtrip check compares restored hp/crew with the saved summary.</summary>
    public static bool RoundtripMatches(float actualHealth, int actualCrew, float expectedHealth, int expectedCrew)
    {
        // expectedCrew < 0 (-1) means "crew unknown" (legacy save without crew field / blueprint-only
        // record), so only health is compared; explicit 0+ still requires an exact crew match.
        return MathF.Abs(actualHealth - expectedHealth) <= RoundtripHealthTolerance
            && (expectedCrew < 0 || actualCrew == expectedCrew);
    }

    /// <summary>H1-M1/H4-B1: should a frame budget stop processing more ships/records?</summary>
    public static bool FrameBudgetExceeded(double elapsedMs, double budgetMs, int processedCount)
    {
        if (processedCount <= 0)
        {
            return false; // always make progress: at least one ship/record per frame
        }
        return elapsedMs >= budgetMs;
    }

    /// <summary>
    /// T29/H1-B1: StateBytes candidates that must never be pruned. Only pinned records and units in an
    /// active pending pair are hard-protected; CoalitionA (the third flag) is a priority, not immunity,
    /// so the 2 MB cap always holds (see ComparePruneCandidates).
    /// </summary>
    public static bool IsProtectedFromPrune(bool pinned, bool pendingPair, bool critical)
    {
        return pinned || pendingPair;
    }

    /// <summary>T29: cap order - non-priority records first, farther first, then by key (CoalitionA is pruned last).</summary>
    public static int ComparePruneCandidates(bool priorityA, float distA, long keyA, bool priorityB, float distB, long keyB)
    {
        if (priorityA != priorityB)
        {
            return priorityA ? 1 : -1;
        }
        int d = distB.CompareTo(distA);
        return d != 0 ? d : keyA.CompareTo(keyB);
    }

    /// <summary>H1-B2/RealBattle: deterministic winner when both sides of a battle are wiped in one frame.</summary>
    public static int DecideWinnerOnDoubleWipe(int factionA, int factionB, float strengthA, float strengthB, int lostA, int lostB, string keyA, string keyB)
    {
        float a = float.IsFinite(strengthA) ? strengthA : 0f;
        float b = float.IsFinite(strengthB) ? strengthB : 0f;
        if (a > b) return factionA;
        if (b > a) return factionB;
        if (lostA != lostB) return lostA < lostB ? factionA : factionB;
        return string.CompareOrdinal(keyA, keyB) <= 0 ? factionA : factionB;
    }

    /// <summary>H1-B2: winner when one side of a pending pair is wiped while the other still has live ships.</summary>
    public static int DecideWinnerOnWipe(int factionA, int factionB, bool wipedA, bool wipedB, float strengthA, float strengthB, int lostA, int lostB, string keyA, string keyB)
    {
        if (wipedA && !wipedB) return factionB;
        if (wipedB && !wipedA) return factionA;
        if (wipedA && wipedB) return DecideWinnerOnDoubleWipe(factionA, factionB, strengthA, strengthB, lostA, lostB, keyA, keyB);
        // Neither wiped (pair separated after losses/damage): remaining strength decides.
        float a = float.IsFinite(strengthA) ? strengthA : 0f;
        float b = float.IsFinite(strengthB) ? strengthB : 0f;
        if (a > b) return factionA;
        if (b > a) return factionB;
        return DecideWinnerOnDoubleWipe(factionA, factionB, a, b, lostA, lostB, keyA, keyB);
    }

    /// <summary>
    /// 018 (F44): half-live (mixed) records are rolled back to snapshots, except when the record is in a
    /// pending real-battle pair or an active materialization/dematerialization job: removing its live
    /// ships there would desync the real battle tracker and the strategic records.
    /// </summary>
    public static bool ShouldDematerializeMixed(bool isMixed, bool isPending, bool isBusy)
    {
        return isMixed && !isPending && !isBusy;
    }

    /// <summary>7.6 bughunt (iceman-08/12): consecutive demat failures accumulate across backoff
    /// windows (retries happen only after backoff expires); a breaking record fails closed at max.</summary>
    public static int NextDematFailureCount(int previous)
    {
        return previous < 0 ? 1 : previous + 1;
    }

    public static bool ShouldFailClosedBreakingDemat(int consecutiveFailures, bool inPendingBreak, int maxAttempts)
    {
        return inPendingBreak && maxAttempts > 0 && consecutiveFailures >= maxAttempts;
    }

    /// <summary>H2-M6: pinned log/command target key for a position (stable text for change detection).</summary>
    public static string TargetKey(World.WorldVector2 target)
    {
        return ((int)MathF.Round(target.X)).ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "," + ((int)MathF.Round(target.Y)).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>7.5: station strength for real-battle resolution (0 when destroyed/dead).</summary>
    public const float StationBattleStrengthPerHealth = 10f;

    public static float StationBattleStrength(float health, long destroyedAtTick)
    {
        if (destroyedAtTick != 0 || !float.IsFinite(health) || health <= 0f)
        {
            return 0f;
        }
        return health * StationBattleStrengthPerHealth;
    }
}
