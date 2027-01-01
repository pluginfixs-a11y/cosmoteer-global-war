using System;
using System.Collections.Generic;
using System.Globalization;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Tunnels;

/// <summary>
/// 8.6b: deterministic tunnel economy/state tick. A tunnel pair is active only while both gate
/// stations are alive and owned by the same non-neutral/non-pirate faction, the pair is within the
/// MaxActiveTunnels limit and the activation cooldown has elapsed since the last deactivation.
/// Active gates pay an hourly supplies upkeep (half from each end); an unpaid gate deactivates
/// the tunnel until the cooldown and supplies allow reactivation.
/// </summary>
public static class TunnelSim
{
    public const int TicksPerHour = 108000;

    public static List<TunnelRecord> InitialRecords(WorldModel world)
    {
        var list = new List<TunnelRecord>();
        if (world?.TunnelCandidates == null)
        {
            return list;
        }
        for (int i = 0; i < world.TunnelCandidates.Count; i++)
        {
            TunnelPair? t = world.TunnelCandidates[i];
            if (t != null)
            {
                list.Add(new TunnelRecord { Id = t.Id });
            }
        }
        list.Sort((a, b) => a.Id.CompareTo(b.Id));
        return list;
    }

    public static void EnsureRecords(StrategyState state, WorldModel world)
    {
        if (state == null || world?.TunnelCandidates == null)
        {
            return;
        }
        if (state.Tunnels == null)
        {
            state.Tunnels = InitialRecords(world);
            return;
        }
        for (int i = 0; i < world.TunnelCandidates.Count; i++)
        {
            TunnelPair? t = world.TunnelCandidates[i];
            if (t == null || TunnelRules.FindRecord(state, t.Id) != null)
            {
                continue;
            }
            state.Tunnels.Add(new TunnelRecord { Id = t.Id });
        }
        state.Tunnels.Sort((a, b) => a.Id.CompareTo(b.Id));
    }

    /// <summary>
    /// 8.6b migration/initializer: derive the initial active flags from the current gate stations so
    /// old v6 saves and fresh campaigns start consistent with the physical world (no events emitted;
    /// only pairs that have never been active are touched).
    /// </summary>
    public static void InitializeFromStations(StrategyState state, WorldModel world, StrategyTuning tuning)
    {
        if (state == null || world?.TunnelCandidates == null || tuning == null)
        {
            return;
        }
        EnsureRecords(state, world);
        int maxActive = tuning.TunnelMaxActiveTunnels;
        int activeCount = 0;
        TunnelPair[] pairs = BuildSortedPairs(world);
        for (int i = 0; i < pairs.Length; i++)
        {
            TunnelPair pair = pairs[i];
            TunnelRecord? record = TunnelRules.FindRecord(state, pair.Id);
            if (record == null)
            {
                continue;
            }
            if (record.Active)
            {
                activeCount++;
                continue;
            }
            if (record.InactiveSinceTick != 0 || maxActive <= 0 || activeCount >= maxActive)
            {
                continue;
            }
            if (ResolveGates(state, pair, out _, out _, out int faction))
            {
                record.Active = true;
                record.OwnerFactionId = faction;
                record.LastUpkeepTick = state.Tick;
                activeCount++;
            }
        }
    }

    public static void Tick(StrategyState state, WorldModel world, StrategyTuning tuning, long tick)
    {
        if (state == null || world?.TunnelCandidates == null || tuning == null)
        {
            return;
        }
        EnsureRecords(state, world);
        int maxActive = tuning.TunnelMaxActiveTunnels;
        int cooldown = tuning.TunnelActivationCooldownTicks < 0 ? 0 : tuning.TunnelActivationCooldownTicks;
        float upkeep = float.IsFinite(tuning.TunnelUpkeepSuppliesPerHour) && tuning.TunnelUpkeepSuppliesPerHour > 0f
            ? tuning.TunnelUpkeepSuppliesPerHour : 0f;
        int activeCount = 0;
        TunnelPair[] pairs = BuildSortedPairs(world);
        for (int pi = 0; pi < pairs.Length; pi++)
        {
            TunnelPair pair = pairs[pi];
            TunnelRecord? record = TunnelRules.FindRecord(state, pair.Id);
            if (record == null)
            {
                continue;
            }
            bool gatesValid = ResolveGates(state, pair, out StationRecord? gateA, out StationRecord? gateB, out int faction);
            if (record.Active)
            {
                string reason = null!;
                if (activeCount >= maxActive)
                {
                    reason = "limit";
                }
                else if (!gatesValid)
                {
                    reason = "gate";
                }
                else if (record.OwnerFactionId != faction)
                {
                    reason = "owner";
                }
                else if (upkeep > 0f && tick - record.LastUpkeepTick >= TicksPerHour)
                {
                    if (PayUpkeep(gateA!, gateB!, upkeep))
                    {
                        record.LastUpkeepTick = tick;
                        record.UpkeepPaidCount++;
                    }
                    else
                    {
                        reason = "unpaid";
                    }
                }
                if (reason != null)
                {
                    record.Active = false;
                    record.OwnerFactionId = -1;
                    record.InactiveSinceTick = tick;
                    StrategySim.AddEventAt(state, tick, StrategyEventKind.TunnelDeactivated, gatesValid ? faction : -1, -1,
                        GatePosition(gateA, pair.A),
                        "tunnel-deactivated id=" + pair.Id.ToString(CultureInfo.InvariantCulture) + " reason=" + reason + " tick=" + tick.ToString(CultureInfo.InvariantCulture));
                    continue;
                }
                activeCount++;
                continue;
            }
            if (!gatesValid || maxActive <= 0 || activeCount >= maxActive)
            {
                continue;
            }
            if (record.InactiveSinceTick > 0 && tick - record.InactiveSinceTick < cooldown)
            {
                continue;
            }
            record.Active = true;
            record.OwnerFactionId = faction;
            record.LastUpkeepTick = tick;
            activeCount++;
            StrategySim.AddEventAt(state, tick, StrategyEventKind.TunnelActivated, faction, -1, pair.A,
                "tunnel-activated id=" + pair.Id.ToString(CultureInfo.InvariantCulture) + " faction=" + faction.ToString(CultureInfo.InvariantCulture) + " tick=" + tick.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Apply the mod config limits to the persisted StrategyTuning (clamped to safe ranges).</summary>
    public static void ApplyConfig(StrategyTuning tuning, bool enabled, float upkeepPerHour, int cooldownTicks, int maxActive)
    {
        if (tuning == null)
        {
            return;
        }
        tuning.TunnelUpkeepSuppliesPerHour = float.IsFinite(upkeepPerHour) && upkeepPerHour >= 0f && upkeepPerHour <= 1000f ? upkeepPerHour : 2f;
        tuning.TunnelActivationCooldownTicks = cooldownTicks < 0 ? 0 : (cooldownTicks > 108000 ? 108000 : cooldownTicks);
        int clamped = maxActive < 0 ? 0 : (maxActive > 4 ? 4 : maxActive);
        tuning.TunnelMaxActiveTunnels = enabled ? clamped : 0;
    }

    private static TunnelPair[] BuildSortedPairs(WorldModel world)
    {
        var list = new List<TunnelPair>();
        for (int i = 0; i < world.TunnelCandidates.Count; i++)
        {
            if (world.TunnelCandidates[i] != null)
            {
                list.Add(world.TunnelCandidates[i]);
            }
        }
        list.Sort((a, b) => a.Id.CompareTo(b.Id));
        return list.ToArray();
    }

    private static bool ResolveGates(StrategyState state, TunnelPair pair, out StationRecord? gateA, out StationRecord? gateB, out int faction)
    {
        gateA = null;
        gateB = null;
        faction = -1;
        if (pair.AId == pair.BId || state.Stations == null)
        {
            return false;
        }
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord? s = state.Stations[i];
            if (s == null || !s.StrategicPointId.HasValue)
            {
                continue;
            }
            int pid = s.StrategicPointId.Value;
            if (pid == pair.AId)
            {
                if (gateA != null) return false; // duplicate gate record
                gateA = s;
            }
            else if (pid == pair.BId)
            {
                if (gateB != null) return false;
                gateB = s;
            }
        }
        if (gateA == null || gateB == null)
        {
            return false;
        }
        if (!IsAlive(gateA) || !IsAlive(gateB) || gateA.FactionId != gateB.FactionId)
        {
            return false;
        }
        int f = gateA.FactionId;
        if (f == FactionModel.Neutral || f == FactionModel.Pirates || f < 0)
        {
            return false;
        }
        faction = f;
        return true;
    }

    private static bool PayUpkeep(StationRecord gateA, StationRecord gateB, float hourly)
    {
        float share = EconomyRules.Round3(hourly * 0.5f);
        if (share <= 0f)
        {
            return true;
        }
        if (!HasSupplies(gateA, share) || !HasSupplies(gateB, share))
        {
            return false;
        }
        float takenA = EconomyRules.TakeStock(gateA, ResourceKind.Supplies, share);
        float takenB = EconomyRules.TakeStock(gateB, ResourceKind.Supplies, share);
        // A same-tick race cannot happen in the single-threaded tick; fail closed if a stock vanished.
        return takenA + 1e-4f >= share && takenB + 1e-4f >= share;
    }

    private static bool HasSupplies(StationRecord gate, float share)
    {
        return gate.Inventory != null && gate.Inventory.TryGetValue(ResourceKind.Supplies, out float s)
            && float.IsFinite(s) && s + 1e-4f >= share;
    }

    private static bool IsAlive(StationRecord station)
    {
        return station.DestroyedAtTick <= 0 && float.IsFinite(station.Health) && station.Health > 0f;
    }

    private static WorldVector2 GatePosition(StationRecord? gate, WorldVector2 fallback)
    {
        return gate != null ? gate.Position : fallback;
    }
}
