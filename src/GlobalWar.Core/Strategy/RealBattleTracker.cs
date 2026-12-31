using System;
using System.Collections.Generic;
using System.Globalization;

namespace GlobalWar.Core.Strategy;

public sealed class RealBattleResolution
{
    public string PairKey { get; init; } = "";
    public StrategyRecordKind KindA { get; init; }
    public int IdA { get; init; }
    public StrategyRecordKind KindB { get; init; }
    public int IdB { get; init; }
    public int FactionA { get; init; }
    public int FactionB { get; init; }
    public int WinnerFaction { get; init; }
    public int LostA { get; init; }
    public int LostB { get; init; }
    public string Reason { get; init; } = "";
}

/// <summary>
/// H1-B2/H2-M1: tracks real (materialized) battles between pending-pair units. Pure Core class:
/// the runtime feeds materialized unit keys, losses and unit wipes; the tracker decides when a
/// pending pair must be closed via StrategySim.ResolveRealBattle (before the last ship is removed).
/// </summary>
public sealed class RealBattleTracker
{
    private sealed class Battle
    {
        public string PairKey = "";
        public StrategyRecordKind KindA;
        public int IdA;
        public StrategyRecordKind KindB;
        public int IdB;
        public int FactionA;
        public int FactionB;
        public int LostA;
        public int LostB;
        public float StartStrengthA;
        public float StartStrengthB;
    }

    private readonly Dictionary<string, Battle> _battles = new Dictionary<string, Battle>(StringComparer.Ordinal);

    public int ActiveCount => _battles.Count;

    public static string UnitKey(StrategyRecordKind kind, int id)
    {
        return StrategyUnitKey.Text(kind, id);
    }

    public void Reset()
    {
        _battles.Clear();
    }

    /// <summary>
    /// Opens real battles for pending pairs whose both sides are materialized and closes battles
    /// whose pair left PendingPairs (or a side was dematerialized). Closing with losses or damage
    /// produces a resolution; a clean separation (no losses, no damage) is simply dropped.
    /// </summary>
    private readonly HashSet<string> _materializedScratch = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _pendingScratch = new HashSet<string>(StringComparer.Ordinal);

    public List<RealBattleResolution> Sync(
        StrategyState state,
        IReadOnlyCollection<string> materializedUnitKeys,
        Func<string, float> strengthOf,
        Func<string, int> factionOf,
        IReadOnlyCollection<string>? silentClosePairs = null)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (materializedUnitKeys == null) throw new ArgumentNullException(nameof(materializedUnitKeys));
        if (strengthOf == null) throw new ArgumentNullException(nameof(strengthOf));
        if (factionOf == null) throw new ArgumentNullException(nameof(factionOf));
        var silent = silentClosePairs == null || silentClosePairs.Count == 0
            ? null
            : new HashSet<string>(silentClosePairs, StringComparer.Ordinal);
        HashSet<string> materialized = _materializedScratch;
        materialized.Clear();
        foreach (string unitKey in materializedUnitKeys)
        {
            materialized.Add(unitKey);
        }
        HashSet<string> pending = _pendingScratch;
        pending.Clear();
        for (int i = 0; i < state.PendingPairs.Count; i++)
        {
            string pair = state.PendingPairs[i];
            if (pair != null) pending.Add(pair);
        }
        var result = new List<RealBattleResolution>();

        // Close battles whose pair is gone or a side is no longer materialized.
        var toClose = new List<string>();
        foreach (KeyValuePair<string, Battle> kv in _battles)
        {
            Battle b = kv.Value;
            string keyA = UnitKey(b.KindA, b.IdA);
            string keyB = UnitKey(b.KindB, b.IdB);
            if (!pending.Contains(kv.Key) || !materialized.Contains(keyA) || !materialized.Contains(keyB))
            {
                toClose.Add(kv.Key);
            }
        }
        toClose.Sort(StringComparer.Ordinal);
        var capturedStations = new HashSet<int>();
        for (int i = 0; i < toClose.Count; i++)
        {
            string pairKey = toClose[i];
            Battle b = _battles[pairKey];
            _battles.Remove(pairKey);
            // 7.6: a pair broken because every anchor left the 35 km zone is handed to the abstract
            // layer instead: drop the tracked battle silently (no double RealBattleResolved).
            if (silent != null && silent.Contains(pairKey))
            {
                continue;
            }
            string keyA = UnitKey(b.KindA, b.IdA);
            string keyB = UnitKey(b.KindB, b.IdB);
            float sA = strengthOf(keyA);
            float sB = strengthOf(keyB);
            int factionNowA = factionOf(keyA);
            int factionNowB = factionOf(keyB);
            // 7.5: a materialized station captured through the real siege changes owner to the attacking
            // fleet's faction and resets health to 1 before Sync runs. Only that owner change is a
            // "captured" outcome for this pair: a third-party capture or a capitulation conversion to
            // pirates is not a victory of one of the original sides. A station captured once resolves
            // only its first canonical pair; sibling battles with the same station close without a
            // second RealBattleResolved/cooldown/territory.
            bool stationSideA = b.KindA == StrategyRecordKind.Station;
            bool stationSideB = b.KindB == StrategyRecordKind.Station;
            int stationId = stationSideA ? b.IdA : stationSideB ? b.IdB : 0;
            int stationNewFaction = -1;
            if (stationSideA && factionNowA != b.FactionA) stationNewFaction = factionNowA;
            else if (stationSideB && factionNowB != b.FactionB) stationNewFaction = factionNowB;
            int otherFaction = stationSideA ? b.FactionB : b.FactionA;
            bool stationCaptured = stationNewFaction >= 0 && stationNewFaction == otherFaction;
            if (stationCaptured && !capturedStations.Add(stationId))
            {
                continue; // sibling battle of an already resolved capture: close silently
            }
            bool damaged = stationCaptured
                || sA < b.StartStrengthA - StrategyRuntimeRules.PendingPairDamageEpsilon
                || sB < b.StartStrengthB - StrategyRuntimeRules.PendingPairDamageEpsilon;
            if (b.LostA == 0 && b.LostB == 0 && !damaged)
            {
                continue; // clean separation: not a battle
            }
            int winner;
            string reason;
            if (stationCaptured)
            {
                winner = stationNewFaction;
                reason = "captured";
            }
            else
            {
                winner = StrategyRuntimeRules.DecideWinnerOnWipe(
                    b.FactionA, b.FactionB, wipedA: false, wipedB: false, sA, sB, b.LostA, b.LostB, keyA, keyB);
                reason = "separated";
            }
            result.Add(MakeResolution(b, winner, reason));
        }

        // Open new battles for pending pairs with both sides materialized.
        for (int i = 0; i < state.PendingPairs.Count; i++)
        {
            string pairKey = state.PendingPairs[i] ?? "";
            if (_battles.ContainsKey(pairKey))
            {
                continue;
            }
            // 7.6: a breaking pair (zone break in progress) is handed to the abstract layer and must
            // never (re)open a tracked real battle.
            if (silent != null && silent.Contains(pairKey))
            {
                continue;
            }
            if (!StrategySim.TryParsePairKey(pairKey, out StrategyRecordKind kindA, out int idA, out StrategyRecordKind kindB, out int idB))
            {
                continue;
            }
            string keyA = UnitKey(kindA, idA);
            string keyB = UnitKey(kindB, idB);
            if (!materialized.Contains(keyA) || !materialized.Contains(keyB))
            {
                continue;
            }
            _battles[pairKey] = new Battle
            {
                PairKey = pairKey,
                KindA = kindA,
                IdA = idA,
                KindB = kindB,
                IdB = idB,
                FactionA = factionOf(keyA),
                FactionB = factionOf(keyB),
                StartStrengthA = strengthOf(keyA),
                StartStrengthB = strengthOf(keyB)
            };
        }
        return result;
    }

    public void RecordLoss(string unitKey, int count = 1)
    {
        if (string.IsNullOrEmpty(unitKey) || count <= 0)
        {
            return;
        }
        foreach (KeyValuePair<string, Battle> kv in _battles)
        {
            Battle b = kv.Value;
            if (string.Equals(UnitKey(b.KindA, b.IdA), unitKey, StringComparison.Ordinal)) b.LostA += count;
            if (string.Equals(UnitKey(b.KindB, b.IdB), unitKey, StringComparison.Ordinal)) b.LostB += count;
        }
    }

    /// <summary>
    /// Resolves battles where at least one side's unit was wiped this frame. Strength is read from
    /// the state before NotifyShipsLost, so a double wipe uses pre-loss strengths (deterministic).
    /// </summary>
    public List<RealBattleResolution> CloseForWipedUnits(
        IReadOnlyCollection<string> wipedUnitKeys,
        Func<string, float> strengthOf)
    {
        if (wipedUnitKeys == null) throw new ArgumentNullException(nameof(wipedUnitKeys));
        if (strengthOf == null) throw new ArgumentNullException(nameof(strengthOf));
        var wiped = new HashSet<string>(wipedUnitKeys, StringComparer.Ordinal);
        var resolvedWiped = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<RealBattleResolution>();
        var keys = new List<string>(_battles.Keys);
        keys.Sort(StringComparer.Ordinal);
        for (int i = 0; i < keys.Count; i++)
        {
            Battle b = _battles[keys[i]];
            string keyA = UnitKey(b.KindA, b.IdA);
            string keyB = UnitKey(b.KindB, b.IdB);
            bool wipedA = wiped.Contains(keyA);
            bool wipedB = wiped.Contains(keyB);
            if (!wipedA && !wipedB)
            {
                continue;
            }
            _battles.Remove(keys[i]);
            // h2: a wiped unit may be in several 30 km pending pairs at once; only the first
            // canonical battle (lowest pair key) earns the resolution, the rest close without a winner.
            if ((wipedA && resolvedWiped.Contains(keyA)) || (wipedB && resolvedWiped.Contains(keyB)))
            {
                continue;
            }
            int winner = StrategyRuntimeRules.DecideWinnerOnWipe(
                b.FactionA, b.FactionB, wipedA, wipedB, strengthOf(keyA), strengthOf(keyB), b.LostA, b.LostB, keyA, keyB);
            if (wipedA) resolvedWiped.Add(keyA);
            if (wipedB) resolvedWiped.Add(keyB);
            result.Add(MakeResolution(b, winner, wipedA && wipedB ? "both-wiped" : "wiped"));
        }
        return result;
    }

    private static RealBattleResolution MakeResolution(Battle b, int winner, string reason)
    {
        return new RealBattleResolution
        {
            PairKey = b.PairKey,
            KindA = b.KindA,
            IdA = b.IdA,
            KindB = b.KindB,
            IdB = b.IdB,
            FactionA = b.FactionA,
            FactionB = b.FactionB,
            WinnerFaction = winner,
            LostA = b.LostA,
            LostB = b.LostB,
            Reason = reason
        };
    }
}
