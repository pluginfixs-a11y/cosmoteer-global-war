using System;
using System.Collections.Generic;
using System.Globalization;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Stations;

public enum WreckKind
{
    Ship = 0,
    Station = 1
}

/// <summary>
/// 8.7: salvageable debris left by a lost ship or a destroyed station. Stored in
/// <see cref="StrategyState.Wrecks"/> (schema v6 additive). Cargo is credited to the nearest living
/// station (any faction, Q47) after WreckSalvageDelayTicks, or lost on expiry/cap eviction.
/// </summary>
public sealed class WreckRecord
{
    public int Id { get; set; }
    public WreckKind Kind { get; set; }
    public int SourceId { get; set; }
    public int FactionId { get; set; } = -1;
    public WorldVector2 Position { get; set; }
    public SortedDictionary<string, float> Cargo { get; set; } = new SortedDictionary<string, float>(StringComparer.Ordinal);
    public long CreatedTick { get; set; }
    public long ExpireTick { get; set; }
}

/// <summary>8.7: pure wreck accounting rules (game-free, deterministic).</summary>
public static class WreckRules
{
    /// <summary>Physical junk cleanup in the mod: matches Core WreckLifetimeTicks = 7200 (ticks/s).</summary>
    public const int PhysicalWreckLifetimeSeconds = 7200;
    public const int MaxPhysicalWrecks = 12;
    /// <summary>Mod policy (8.7 perf): linked physical wrecks with a live Core record are capped separately.</summary>
    public const int MaxLinkedPhysicalWrecks = 4;
    public const string WreckTagPrefix = "globalwar.wreck.";

    public static string TagFor(int wreckId)
    {
        return WreckTagPrefix + wreckId.ToString(CultureInfo.InvariantCulture);
    }

    public static bool TryParseTag(string? tag, out int wreckId)
    {
        wreckId = 0;
        if (string.IsNullOrEmpty(tag) || !tag.StartsWith(WreckTagPrefix, StringComparison.Ordinal))
        {
            return false;
        }
        string digits = tag.Substring(WreckTagPrefix.Length);
        if (digits.Length == 0) return false;
        for (int i = 0; i < digits.Length; i++)
        {
            if (digits[i] < '0' || digits[i] > '9') return false;
        }
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out wreckId) && wreckId > 0;
    }

    /// <summary>Keeps only known resources with finite positive amounts rounded to 3 decimals, sorted.</summary>
    public static SortedDictionary<string, float> NormalizeCargo(IDictionary<string, float>? raw)
    {
        var result = new SortedDictionary<string, float>(StringComparer.Ordinal);
        if (raw == null) return result;
        foreach (KeyValuePair<string, float> kv in raw)
        {
            if (string.IsNullOrEmpty(kv.Key) || !ResourceCatalog.IsKnown(kv.Key)) continue;
            if (!float.IsFinite(kv.Value) || kv.Value <= 0f) continue;
            float amount = EconomyRules.Round3(kv.Value);
            if (!float.IsFinite(amount) || amount <= 0f) continue;
            result.TryGetValue(kv.Key, out float cur);
            float sum = EconomyRules.Round3(cur + amount);
            if (float.IsFinite(sum) && sum > 0f) result[kv.Key] = sum;
        }
        return result;
    }

    /// <summary>
    /// Creates a wreck (id = NextWreckId, sorted insert) and enforces MaxWrecks: the oldest wrecks
    /// (smallest Id) are evicted and their cargo recorded as Lost (WrecksDiscarded++). Returns null
    /// when the normalised cargo is empty.
    /// </summary>
    public static WreckRecord? AddWreck(
        StrategyState state,
        WreckKind kind,
        int sourceId,
        int factionId,
        WorldVector2 position,
        IDictionary<string, float>? cargo,
        long tick,
        StrategyTuning? tuning)
    {
        if (state == null) return null;
        SortedDictionary<string, float> normalized = NormalizeCargo(cargo);
        if (normalized.Count == 0) return null;
        tuning ??= new StrategyTuning();
        state.Wrecks ??= new List<WreckRecord>();
        int maxId = 0;
        for (int i = 0; i < state.Wrecks.Count; i++)
        {
            WreckRecord? w = state.Wrecks[i];
            if (w != null && w.Id > maxId) maxId = w.Id;
        }
        if (maxId == int.MaxValue)
        {
            // No id space left: fail closed rather than wrapping around to a duplicate id. The cargo
            // is still lost (no phantom WrecksDiscarded: no record was ever created).
            DiscardCargo(state, normalized, wrecksDiscarded: false);
            return null;
        }
        int next = state.NextWreckId;
        if (next <= maxId) next = maxId + 1;
        if (next <= 0) next = 1;
        if (next >= int.MaxValue)
        {
            // Creating a record with id int.MaxValue would leave NextWreckId == id (invalid state:
            // NextWreckId must be > max wreck id). Treat the id space as exhausted.
            DiscardCargo(state, normalized, wrecksDiscarded: false);
            return null;
        }
        int id = next;
        state.NextWreckId = next + 1;
        int lifetime = tuning.WreckLifetimeTicks > 0 ? tuning.WreckLifetimeTicks : 7200;
        long created = tick > 0 ? tick : 0;
        var record = new WreckRecord
        {
            Id = id,
            Kind = Enum.IsDefined(typeof(WreckKind), kind) ? kind : WreckKind.Ship,
            SourceId = sourceId >= 0 ? sourceId : 0,
            FactionId = factionId >= -1 && factionId <= 5 ? factionId : -1,
            Position = float.IsFinite(position.X) && float.IsFinite(position.Y) ? position : default,
            Cargo = normalized,
            CreatedTick = created,
            ExpireTick = created + lifetime
        };
        int insertAt = state.Wrecks.Count;
        while (insertAt > 0 && state.Wrecks[insertAt - 1] != null && state.Wrecks[insertAt - 1].Id > record.Id) insertAt--;
        state.Wrecks.Insert(insertAt, record);
        if (state.Economy != null) state.Economy.WrecksCreated++;
        EnforceCap(state, tuning);
        return record;
    }

    private static void EnforceCap(StrategyState state, StrategyTuning tuning)
    {
        int cap = tuning.MaxWrecks > 0 ? tuning.MaxWrecks : 64;
        List<WreckRecord>? list = state.Wrecks;
        if (list == null) return;
        while (list.Count > cap)
        {
            int oldestIdx = -1;
            int oldestId = int.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                WreckRecord? w = list[i];
                if (w == null) { oldestIdx = i; oldestId = int.MinValue; break; }
                if (w.Id < oldestId) { oldestId = w.Id; oldestIdx = i; }
            }
            if (oldestIdx < 0) break;
            WreckRecord? evicted = list[oldestIdx];
            list.RemoveAt(oldestIdx);
            if (evicted != null)
            {
                DiscardCargo(state, evicted.Cargo, wrecksDiscarded: true);
            }
        }
    }

    private static void DiscardCargo(StrategyState state, SortedDictionary<string, float>? cargo, bool wrecksDiscarded)
    {
        if (state?.Economy == null) return;
        if (cargo != null)
        {
            foreach (KeyValuePair<string, float> kv in cargo)
            {
                if (kv.Value > 0f && float.IsFinite(kv.Value))
                {
                    EconomyRules.RecordLost(state.Economy, kv.Key, kv.Value);
                }
            }
        }
        if (wrecksDiscarded)
        {
            state.Economy.WrecksDiscarded++;
        }
    }

    /// <summary>
    /// One deterministic pass: wrecks at least WreckSalvageDelayTicks old salvage into the nearest
    /// living station within WreckSalvageRadiusMeters (overflow/remainder -> Lost), otherwise wrecks
    /// past ExpireTick are lost. Removes in reverse order so no entry is skipped.
    /// </summary>
    public static void Tick(StrategyState state, long tick, StrategyTuning? tuning)
    {
        if (state?.Wrecks == null || state.Wrecks.Count == 0) return;
        tuning ??= new StrategyTuning();
        if (state.Economy != null)
        {
            EconomyRules.EnsureEconomy(state.Economy);
        }
        int delay = tuning.WreckSalvageDelayTicks;
        if (delay < 0) delay = 0;
        float radius = float.IsFinite(tuning.WreckSalvageRadiusMeters) && tuning.WreckSalvageRadiusMeters >= 0f ? tuning.WreckSalvageRadiusMeters : 0f;
        List<WreckRecord> wrecks = state.Wrecks;
        for (int i = wrecks.Count - 1; i >= 0; i--)
        {
            WreckRecord? wreck = wrecks[i];
            if (wreck == null)
            {
                wrecks.RemoveAt(i);
                continue;
            }
            // Expiry wins over a late salvage (e.g. a station rebuilt long after the wreck's lifetime).
            if (tick >= wreck.ExpireTick)
            {
                DiscardCargo(state, wreck.Cargo, wrecksDiscarded: false);
                wrecks.RemoveAt(i);
                if (state.Economy != null) state.Economy.WrecksExpired++;
                continue;
            }
            if (tick - wreck.CreatedTick >= delay)
            {
                StationRecord? station = EconomyCycle.NearestLivingStation(state, wreck.Position);
                if (station != null)
                {
                    float dist = station.Position.DistanceTo(wreck.Position);
                    if (float.IsFinite(dist) && dist <= radius)
                    {
                        SalvageToStation(state, wreck, station);
                        wrecks.RemoveAt(i);
                        if (state.Economy != null) state.Economy.WrecksSalvaged++;
                    }
                }
            }
        }
    }

    private static void SalvageToStation(StrategyState state, WreckRecord wreck, StationRecord station)
    {
        if (wreck.Cargo == null) return;
        foreach (KeyValuePair<string, float> kv in wreck.Cargo)
        {
            float amount = kv.Value;
            if (!float.IsFinite(amount) || amount <= 0f || !ResourceCatalog.IsKnown(kv.Key)) continue;
            float added = EconomyRules.AddStock(station, kv.Key, amount, EconomyRules.OverflowCap);
            if (!float.IsFinite(added) || added < 0f) added = 0f;
            if (added > amount) added = amount;
            if (added > 0f) EconomyRules.RecordRecycled(state.Economy, kv.Key, added);
            float leftover = EconomyRules.Round3(amount - added);
            if (leftover > 0f) EconomyRules.RecordLost(state.Economy, kv.Key, leftover);
        }
    }
}
