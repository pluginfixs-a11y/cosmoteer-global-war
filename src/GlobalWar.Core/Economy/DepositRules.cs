using System;
using System.Collections.Generic;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Economy;

/// <summary>
/// 8.1 ore deposits: one DepositState per world asteroid field (schema v6). Mining convoys draw
/// from the deposit; an empty deposit regenerates after DepositRegenDelayTicks up to DepositMaxOre.
/// </summary>
public static class DepositRules
{
    private static readonly HashSet<string> ValidOres = BuildValidOres();

    private static HashSet<string> BuildValidOres()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < AsteroidFieldLayout.Ores.Length; i++) set.Add(AsteroidFieldLayout.Ores[i]);
        return set;
    }

    public static bool IsValidOre(string? ore)
    {
        return !string.IsNullOrEmpty(ore) && ValidOres.Contains(ore);
    }

    public static string OreForField(AsteroidFieldRecord field)
    {
        string ore = field == null ? "" : AsteroidFieldLayout.OreNameForDeposits(field.DepositsHint);
        return IsValidOre(ore) ? ore : ResourceKind.Iron;
    }

    private static float MaxOre(StrategyTuning tuning)
    {
        float max = tuning != null ? tuning.DepositMaxOre : 20000f;
        if (!float.IsFinite(max) || max <= 0f) max = 20000f;
        return max;
    }

    private static float RegenPerTick(StrategyTuning tuning)
    {
        float regen = tuning != null ? tuning.DepositRegenPerTick : 0.2f;
        return float.IsFinite(regen) && regen > 0f ? regen : 0f;
    }

    private static int RegenDelay(StrategyTuning tuning)
    {
        return tuning != null && tuning.DepositRegenDelayTicks > 0 ? tuning.DepositRegenDelayTicks : 0;
    }

    /// <summary>
    /// Ensures one valid deposit per world field (sorted by FieldId), repairs non-finite/negative
    /// values and removes unknown/duplicate entries. Idempotent; called on init, each tick and in
    /// NormalizeStage8 for v5-&gt;v6 migration.
    /// </summary>
    public static void EnsureDeposits(StrategyState state, WorldModel world, StrategyTuning tuning)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        tuning ??= state.Tuning ?? new StrategyTuning();
        state.Economy ??= new EconomyState();
        EconomyState economy = state.Economy;
        EconomyRules.EnsureEconomy(economy);
        economy.ShipOrders ??= new List<ShipOrderRecord>();
        float maxOre = MaxOre(tuning);
        var valid = new Dictionary<int, AsteroidFieldRecord>();
        if (world?.AsteroidFields != null)
        {
            for (int i = 0; i < world.AsteroidFields.Count; i++)
            {
                AsteroidFieldRecord f = world.AsteroidFields[i];
                if (f != null) valid[f.Id] = f;
            }
        }
        var byField = new Dictionary<int, DepositState>();
        if (economy.Deposits != null)
        {
            for (int i = 0; i < economy.Deposits.Count; i++)
            {
                DepositState d = economy.Deposits[i];
                if (d == null) continue;
                if (!valid.TryGetValue(d.FieldId, out AsteroidFieldRecord? field)) continue;
                if (byField.ContainsKey(d.FieldId)) continue;
                if (!float.IsFinite(d.Remaining) || d.Remaining < 0f) d.Remaining = 0f;
                if (d.Remaining > maxOre) d.Remaining = maxOre;
                d.Remaining = EconomyRules.Round3(d.Remaining);
                if (d.LastMinedTick < 0) d.LastMinedTick = 0;
                if (d.LastMinedTick > state.Tick) d.LastMinedTick = state.Tick;
                if (!IsValidOre(d.Ore)) d.Ore = OreForField(field);
                byField[d.FieldId] = d;
            }
        }
        foreach (KeyValuePair<int, AsteroidFieldRecord> kv in valid)
        {
            if (!byField.ContainsKey(kv.Key))
            {
                byField[kv.Key] = new DepositState
                {
                    FieldId = kv.Key,
                    Ore = OreForField(kv.Value),
                    Remaining = EconomyRules.Round3(maxOre),
                    LastMinedTick = 0
                };
            }
        }
        var sorted = new List<DepositState>(byField.Values);
        sorted.Sort((a, b) => a.FieldId.CompareTo(b.FieldId));
        economy.Deposits = sorted;

        int maxOrderId = 0;
        economy.ShipOrders.RemoveAll(o => o == null);
        economy.ShipOrders.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < economy.ShipOrders.Count; i++)
        {
            ShipOrderRecord o = economy.ShipOrders[i];
            if (o.Id > maxOrderId) maxOrderId = o.Id;
        }
        if (maxOrderId >= int.MaxValue) economy.NextOrderId = int.MaxValue;
        else if (economy.NextOrderId <= maxOrderId) economy.NextOrderId = maxOrderId + 1;
        if (economy.NextOrderId < 1) economy.NextOrderId = 1;
    }

    /// <summary>Index of deposits by field id; built once per tick, not stored in the state.</summary>
    public static Dictionary<int, DepositState> BuildIndex(EconomyState? economy)
    {
        var index = new Dictionary<int, DepositState>();
        if (economy?.Deposits == null) return index;
        for (int i = 0; i < economy.Deposits.Count; i++)
        {
            DepositState d = economy.Deposits[i];
            if (d != null && !index.ContainsKey(d.FieldId)) index[d.FieldId] = d;
        }
        return index;
    }

    /// <summary>Mines up to requested ore from the deposit; returns the rounded amount actually mined.</summary>
    public static float MineOre(DepositState? deposit, float requested, long tick, StrategyTuning tuning)
    {
        if (deposit == null) return 0f;
        if (!float.IsFinite(requested) || requested <= 0f) return 0f;
        if (!float.IsFinite(deposit.Remaining) || deposit.Remaining <= 0f)
        {
            deposit.Remaining = 0f;
            return 0f;
        }
        float gain = EconomyRules.Round3(MathF.Min(requested, deposit.Remaining));
        if (gain <= 0f) return 0f;
        deposit.Remaining = MathF.Max(0f, EconomyRules.Round3(deposit.Remaining - gain));
        deposit.LastMinedTick = tick < 0 ? 0 : tick;
        return gain;
    }

    /// <summary>Regenerates deposits that were idle for DepositRegenDelayTicks, capped at DepositMaxOre.</summary>
    public static void TickDeposits(StrategyState state, WorldModel world, long tick, StrategyTuning tuning)
    {
        EconomyState? economy = state?.Economy;
        if (economy?.Deposits == null) return;
        if (world?.AsteroidFields == null) return;
        var valid = new HashSet<int>();
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            if (world.AsteroidFields[i] != null) valid.Add(world.AsteroidFields[i].Id);
        }
        float maxOre = MaxOre(tuning);
        float regen = RegenPerTick(tuning);
        int delay = RegenDelay(tuning);
        for (int i = economy.Deposits.Count - 1; i >= 0; i--)
        {
            DepositState d = economy.Deposits[i];
            if (d == null || !valid.Contains(d.FieldId))
            {
                economy.Deposits.RemoveAt(i);
                continue;
            }
            if (!float.IsFinite(d.Remaining) || d.Remaining < 0f) d.Remaining = 0f;
            if (d.Remaining > maxOre) d.Remaining = maxOre;
            if (regen <= 0f || d.Remaining >= maxOre) continue;
            if (tick - d.LastMinedTick < delay) continue;
            d.Remaining = EconomyRules.Round3(MathF.Min(maxOre, d.Remaining + regen));
        }
    }
}
