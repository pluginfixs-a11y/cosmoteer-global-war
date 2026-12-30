using System;

namespace GlobalWar.Core.Strategy;

/// <summary>What a materialization attempt should do for a record with live/total mapped ships.</summary>
public enum MaterializeAction
{
    Empty = 0,
    Fresh = 1,
    Complete = 2,
    Partial = 3
}

/// <summary>What AdoptExisting should do with a tagged ship found in the loaded sim.</summary>
public enum AdoptDecision
{
    Skip = 0,
    StripTagAndKeep = 1,
    CleanupStale = 2,
    Adopt = 3
}

/// <summary>
/// Pure lifecycle decisions shared by the game-side StrategyRuntime (which cannot be covered by
/// Core unit tests because it touches Ship/SimRoot). Kept free of game types so xUnit covers them.
/// </summary>
public static class StrategyLifecycleRules
{
    public const string PartialRegistryReason = "partial registry";
    public const string RecordMissingReason = "record missing";

    public static MaterializeAction ClassifyMaterialize(int liveCount, int total)
    {
        if (total <= 0) return MaterializeAction.Empty;
        if (liveCount <= 0) return MaterializeAction.Fresh;
        if (liveCount >= total) return MaterializeAction.Complete;
        return MaterializeAction.Partial;
    }

    /// <summary>Permanent materialization failure: retrying cannot succeed without user/save changes.</summary>
    public static bool IsPermanentMaterializeFailure(string? reason)
    {
        if (string.IsNullOrEmpty(reason)) return false;
        return reason.StartsWith("blueprint missing", StringComparison.Ordinal)
            || reason.StartsWith("ai missing", StringComparison.Ordinal)
            || reason.StartsWith("LoadFullShip returned null", StringComparison.Ordinal)
            || reason.StartsWith("decode returned null", StringComparison.Ordinal)
            || reason.StartsWith("decode failed", StringComparison.Ordinal)
            || reason.StartsWith("empty record", StringComparison.Ordinal);
    }

    /// <summary>"record missing" must not leave a failed key in the retry map.</summary>
    public static bool ShouldRecordFailure(string? reason)
    {
        return !string.Equals(reason, RecordMissingReason, StringComparison.Ordinal);
    }

    /// <summary>
    /// H2-m2: when AdoptExisting strips our tag from junk that still maps to a ship record, the
    /// record must be notified lost before the tag is removed so it cannot "resurrect" from save data.
    /// </summary>
    public static bool ShouldNotifyLostOnStrip(bool recordFound)
    {
        return recordFound;
    }

    /// <summary>
    /// Classify a ship that carries our strategic tag during load.
    /// Junk is never adopted and keeps its debris tag stripped; a ship that is already the registered
    /// instance is left alone (not treated as stale duplicate); a live different ship mapped to the
    /// same record means this ship is a duplicate (cleanup); a dead/absent mapping can be replaced.
    /// </summary>
    public static AdoptDecision ClassifyAdopt(
        bool isJunk,
        bool hasOurTag,
        bool recordFound,
        bool mappedSameShip,
        bool mappedAlive,
        bool shipAlive)
    {
        if (!hasOurTag) return AdoptDecision.Skip;
        if (isJunk) return AdoptDecision.StripTagAndKeep;
        if (!shipAlive) return AdoptDecision.Skip;
        if (!recordFound) return AdoptDecision.CleanupStale;
        if (mappedSameShip) return AdoptDecision.Skip;
        if (mappedAlive) return AdoptDecision.CleanupStale;
        return AdoptDecision.Adopt;
    }
}
