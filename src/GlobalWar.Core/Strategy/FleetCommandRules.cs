using System;
using System.Collections.Generic;
using GlobalWar.Core.War;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Strategy;

/// <summary>
/// 7.5: pure rules for real-battle commands issued to materialized units. Core stays game-free:
/// the runtime only asks which command (Attack/Move) and with which live target/cache key.
/// </summary>
public static class FleetCommandRules
{
    public static bool IsUnitInPendingPair(StrategyState state, string? unitKey)
    {
        if (state?.PendingPairs == null || string.IsNullOrEmpty(unitKey))
        {
            return false;
        }
        for (int i = 0; i < state.PendingPairs.Count; i++)
        {
            if (PairContains(state.PendingPairs[i], unitKey!))
            {
                return true;
            }
        }
        return false;
    }

    public static bool HasPendingPair(StrategyState state, string? unitKey, string? otherUnitKey)
    {
        if (state?.PendingPairs == null || string.IsNullOrEmpty(unitKey) || string.IsNullOrEmpty(otherUnitKey))
        {
            return false;
        }
        string expected = CanonicalPair(unitKey!, otherUnitKey!);
        if (expected.Length == 0)
        {
            return false;
        }
        for (int i = 0; i < state.PendingPairs.Count; i++)
        {
            if (string.Equals(state.PendingPairs[i], expected, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 7.5: true when <paramref name="unitKey"/> participates in any pending pair other than the
    /// pair with <paramref name="otherUnitKey"/>. Used to keep a fleet already fighting a real battle
    /// from simultaneously opening/capturing a station pair.
    /// </summary>
    public static bool HasOtherPendingPair(StrategyState state, string? unitKey, string? otherUnitKey)
    {
        if (state?.PendingPairs == null || string.IsNullOrEmpty(unitKey))
        {
            return false;
        }
        return HasOtherPendingPair(state.PendingPairs, unitKey!, otherUnitKey);
    }

    public static bool HasOtherPendingPair(IEnumerable<string>? pairs, string? unitKey, string? otherUnitKey)
    {
        if (pairs == null || string.IsNullOrEmpty(unitKey))
        {
            return false;
        }
        string excluded = string.IsNullOrEmpty(otherUnitKey) ? "" : CanonicalPair(unitKey!, otherUnitKey!);
        foreach (string? raw in pairs)
        {
            string pair = raw ?? "";
            if (pair.Length == 0)
            {
                continue;
            }
            if (excluded.Length > 0 && string.Equals(pair, excluded, StringComparison.Ordinal))
            {
                continue;
            }
            if (PairContains(pair, unitKey!))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Picks the hostile unit currently in a pending pair with <paramref name="unitKey"/>.
    /// The station the unit is attacking wins; otherwise the ordinal-smallest hostile key.
    /// Returns null when the unit is not in a real battle.
    /// </summary>
    public static string? FindHostileTargetUnitKey(StrategyState state, string? unitKey, int preferredStationId)
    {
        if (state?.PendingPairs == null || string.IsNullOrEmpty(unitKey))
        {
            return null;
        }
        int ownFaction = StrategySim.TryGetUnitFaction(state, unitKey!);
        if (ownFaction < 0)
        {
            return null;
        }
        string? best = null;
        bool bestPreferred = false;
        for (int i = 0; i < state.PendingPairs.Count; i++)
        {
            string pair = state.PendingPairs[i] ?? "";
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1)
            {
                continue;
            }
            string left = pair.Substring(0, colon);
            string right = pair.Substring(colon + 1);
            string other;
            if (string.Equals(left, unitKey, StringComparison.Ordinal))
            {
                other = right;
            }
            else if (string.Equals(right, unitKey, StringComparison.Ordinal))
            {
                other = left;
            }
            else
            {
                continue;
            }
            int otherFaction = StrategySim.TryGetUnitFaction(state, other);
            if (otherFaction < 0 || !WarSystem.IsHostile(state, ownFaction, otherFaction))
            {
                continue;
            }
            bool preferred = preferredStationId > 0
                && StrategyUnitKey.TryParse(other, out StrategyRecordKind otherKind, out int otherId)
                && otherKind == StrategyRecordKind.Station
                && otherId == preferredStationId;
            if (best == null
                || (preferred && !bestPreferred)
                || (preferred == bestPreferred && string.CompareOrdinal(other, best) < 0))
            {
                best = other;
                bestPreferred = preferred;
            }
        }
        return best;
    }

    public static string BuildCacheKey(string mode, WorldVector2 destination, string? targetUnitKey, string? targetLiveKey, bool hasTarget)
    {
        // For an Attack target the destination is irrelevant (and a live target drifts), so only Move
        // keys include it; otherwise a moving target would reissue AttackCommand every pass.
        return (mode ?? "") + "|" + (hasTarget ? "-" : StrategyRuntimeRules.TargetKey(destination))
            + "|" + (targetUnitKey ?? "")
            + "|" + (targetLiveKey ?? "")
            + "|" + (hasTarget ? "A" : "M");
    }

    public static bool NeedsCommand(bool cacheChanged, bool currentMatches)
    {
        return cacheChanged || !currentMatches;
    }

    public static bool PreferAttack(bool hasTarget, bool attackValid)
    {
        return hasTarget && attackValid;
    }

    private static string CanonicalPair(string a, string b)
    {
        if (!StrategyUnitKey.TryParse(a, out _, out _) || !StrategyUnitKey.TryParse(b, out _, out _))
        {
            return "";
        }
        return string.CompareOrdinal(a, b) < 0 ? a + ":" + b : b + ":" + a;
    }

    private static bool PairContains(string? pair, string unitKey)
    {
        if (string.IsNullOrEmpty(pair))
        {
            return false;
        }
        int colon = pair!.IndexOf(':');
        if (colon <= 1 || colon >= pair.Length - 1)
        {
            return false;
        }
        return string.Equals(pair.Substring(0, colon), unitKey, StringComparison.Ordinal)
            || string.Equals(pair.Substring(colon + 1), unitKey, StringComparison.Ordinal);
    }
}
