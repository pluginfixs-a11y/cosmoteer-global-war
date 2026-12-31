using System;
using System.Collections.Generic;
using System.Globalization;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Strategy;

/// <summary>
/// 7.4: station tag format (<c>globalwar.strat.S&lt;id&gt;</c>). Fleet tags are
/// <c>globalwar.strat.&lt;numericShipRecordId&gt;</c> and never match this parser.
/// </summary>
public static class StationTagRules
{
    public const string Prefix = "globalwar.strat.S";

    public static string TagFor(int stationId)
    {
        return Prefix + stationId.ToString(CultureInfo.InvariantCulture);
    }

    public static bool TryParse(string? tag, out int stationId)
    {
        stationId = 0;
        if (string.IsNullOrEmpty(tag) || !tag.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }
        string digits = tag.Substring(Prefix.Length);
        if (digits.Length == 0)
        {
            return false;
        }
        for (int i = 0; i < digits.Length; i++)
        {
            if (digits[i] < '0' || digits[i] > '9')
            {
                return false;
            }
        }
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) || parsed <= 0)
        {
            return false;
        }
        stationId = parsed;
        return true;
    }
}

/// <summary>
/// 7.4: station record kind/faction -> vanilla builtin station blueprint ID.
/// IDs are file names from Data/builtin_ships/*/Stations/*.rules (verified at startup by the game adapter).
/// </summary>
public static class StationBlueprintCatalog
{
    private sealed class FactionStations
    {
        public string TradeSmall = "";
        public string TradeMed = "";
        public string MilSmall = "";
        public string MilMed = "";
    }

    private static readonly Dictionary<string, FactionStations> Table = new Dictionary<string, FactionStations>(StringComparer.Ordinal)
    {
        ["imperium"] = new FactionStations
        {
            TradeSmall = "Small Imperium Trade Station",
            TradeMed = "Med Imperium Trade Station",
            MilSmall = "Small Imperium Arms Depot",
            MilMed = "Med Imperium Arms Depot"
        },
        ["cabal"] = new FactionStations
        {
            TradeSmall = "Small Cabal Trade Station",
            TradeMed = "Med Cabal Trade Station",
            MilSmall = "Small Cabal Arms Depot",
            MilMed = "Med Cabal Arms Depot"
        },
        ["fringe"] = new FactionStations
        {
            TradeSmall = "Small Fringe Trade Station",
            TradeMed = "Med Fringe Trade Station",
            MilSmall = "Promise of Providence",
            MilMed = "Inconspicuous Wreckage"
        },
        ["monolith"] = new FactionStations
        {
            TradeSmall = "Small Monolith Trade Station",
            TradeMed = "Med Monolith Trade Station",
            MilSmall = "Small Monolith Arms Depot",
            MilMed = "Med Monolith Arms Depot"
        }
    };

    public static bool IsCivilian(StrategicPointKind kind)
    {
        return kind == StrategicPointKind.Station
            || kind == StrategicPointKind.Hub
            || kind == StrategicPointKind.Deposit;
    }

    public static string BlueprintFor(int factionId, StrategicPointKind kind)
    {
        if (factionId < 0 || factionId > StrategyFactions.Mercenaries)
        {
            throw new ArgumentOutOfRangeException(nameof(factionId), "Unknown station faction " + factionId.ToString(CultureInfo.InvariantCulture));
        }
        string blueprintFaction = StrategyFactions.BlueprintFactionFor(factionId);
        if (!Table.TryGetValue(blueprintFaction, out FactionStations? stations))
        {
            throw new InvalidOperationException("No station blueprints for faction " + blueprintFaction);
        }
        if (!IsCivilian(kind))
        {
            return kind == StrategicPointKind.Base ? stations.MilMed : stations.MilSmall;
        }
        return kind == StrategicPointKind.Station ? stations.TradeMed : stations.TradeSmall;
    }

    public static IReadOnlyList<string> AllIds()
    {
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (FactionStations s in Table.Values)
        {
            foreach (string id in new[] { s.TradeSmall, s.TradeMed, s.MilSmall, s.MilMed })
            {
                if (seen.Add(id))
                {
                    ids.Add(id);
                }
            }
        }
        return ids;
    }
}

public sealed class StationMaterializationPlan
{
    public List<StationRecord> ToMaterialize { get; } = new List<StationRecord>();
    public List<StationRecord> ToDematerialize { get; } = new List<StationRecord>();
}

/// <summary>
/// 7.4: pure station LOD policy (30 km enter / 35 km exit hysteresis, separate slot budget,
/// deterministic farthest-first eviction by station id tie-break). Stations never enter pending pairs.
/// </summary>
public static class StationMaterializationPlanner
{
    public static StationMaterializationPlan Plan(
        IReadOnlyList<StationRecord> stations,
        IReadOnlyList<WorldVector2> anchors,
        IReadOnlyCollection<int>? busyIds = null,
        int budget = StrategyConstants.StationSlotBudget,
        float materializeRadiusMeters = StrategyConstants.StationMaterializeRadiusMeters,
        float dematerializeRadiusMeters = StrategyConstants.StationDematerializeRadiusMeters,
        IReadOnlyCollection<int>? breakingIds = null)
    {
        if (stations == null) throw new ArgumentNullException(nameof(stations));
        if (anchors == null) throw new ArgumentNullException(nameof(anchors));
        if (budget < 0) throw new ArgumentOutOfRangeException(nameof(budget));
        if (!float.IsFinite(materializeRadiusMeters) || materializeRadiusMeters < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(materializeRadiusMeters));
        }
        if (!float.IsFinite(dematerializeRadiusMeters) || dematerializeRadiusMeters < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(dematerializeRadiusMeters));
        }
        if (materializeRadiusMeters > dematerializeRadiusMeters)
        {
            throw new ArgumentOutOfRangeException(nameof(materializeRadiusMeters), "materialize radius must not exceed dematerialize radius");
        }
        var busy = busyIds == null ? new HashSet<int>() : new HashSet<int>(busyIds);
        // 7.6: stations in a zone-broken pending pair are force-dematerialized (breaking beats busy/pending protection).
        var breaking = breakingIds == null ? new HashSet<int>() : new HashSet<int>(breakingIds);
        var distances = new Dictionary<int, float>(stations.Count);
        for (int i = 0; i < stations.Count; i++)
        {
            StationRecord station = stations[i];
            if (station == null)
            {
                throw new ArgumentException("Station record is null", nameof(stations));
            }
            if (distances.ContainsKey(station.Id))
            {
                throw new ArgumentException("Duplicate station id " + station.Id.ToString(CultureInfo.InvariantCulture), nameof(stations));
            }
            distances[station.Id] = NearestDistance(station.Position, anchors);
        }

        var plan = new StationMaterializationPlan();
        var dematIds = new HashSet<int>();
        var kept = new List<StationRecord>();
        // 1. Dematerialize materialized stations that are dead, out of the exit radius, or have no anchors.
        for (int i = 0; i < stations.Count; i++)
        {
            StationRecord station = stations[i];
            if (!station.IsMaterialized)
            {
                continue;
            }
            if (breaking.Contains(station.Id))
            {
                // 7.6: force-dematerialize a station whose pending pair exceeded the out-of-zone grace.
                plan.ToDematerialize.Add(station);
                dematIds.Add(station.Id);
                continue;
            }
            if (busy.Contains(station.Id))
            {
                kept.Add(station);
                continue;
            }
            bool alive = station.DestroyedAtTick <= 0 && station.Health > 0f;
            if (!alive || anchors.Count == 0 || distances[station.Id] > dematerializeRadiusMeters)
            {
                plan.ToDematerialize.Add(station);
                dematIds.Add(station.Id);
            }
            else
            {
                kept.Add(station);
            }
        }

        // 2. Evict farthest materialized stations until the station budget fits.
        if (kept.Count > budget)
        {
            kept.Sort((a, b) =>
            {
                int d = distances[b.Id].CompareTo(distances[a.Id]);
                return d != 0 ? d : a.Id.CompareTo(b.Id);
            });
            for (int i = 0; i < kept.Count && kept.Count > budget; i++)
            {
                StationRecord station = kept[i];
                if (busy.Contains(station.Id))
                {
                    continue;
                }
                plan.ToDematerialize.Add(station);
                dematIds.Add(station.Id);
                kept.RemoveAt(i);
                i--;
            }
        }

        // 3. Materialize alive stations inside the enter radius, nearest first, within the same budget.
        var candidates = new List<StationRecord>();
        for (int i = 0; i < stations.Count; i++)
        {
            StationRecord station = stations[i];
            if (station.IsMaterialized || dematIds.Contains(station.Id) || busy.Contains(station.Id) || breaking.Contains(station.Id))
            {
                continue;
            }
            if (station.DestroyedAtTick > 0 || station.Health <= 0f)
            {
                continue;
            }
            if (anchors.Count == 0 || distances[station.Id] > materializeRadiusMeters)
            {
                continue;
            }
            candidates.Add(station);
        }
        candidates.Sort((a, b) =>
        {
            int d = distances[a.Id].CompareTo(distances[b.Id]);
            return d != 0 ? d : a.Id.CompareTo(b.Id);
        });
        int total = kept.Count;
        for (int i = 0; i < candidates.Count; i++)
        {
            StationRecord cand = candidates[i];
            if (total < budget)
            {
                plan.ToMaterialize.Add(cand);
                total++;
                continue;
            }
            // Budget is full: a nearer candidate evicts the farthest materialized non-busy station.
            float candDist = distances[cand.Id];
            int farIdx = -1;
            for (int k = 0; k < kept.Count; k++)
            {
                StationRecord keptStation = kept[k];
                if (busy.Contains(keptStation.Id))
                {
                    continue;
                }
                float kd = distances[keptStation.Id];
                bool farther = kd > candDist || (kd == candDist && keptStation.Id > cand.Id);
                if (!farther)
                {
                    continue;
                }
                if (farIdx < 0)
                {
                    farIdx = k;
                    continue;
                }
                float farDist = distances[kept[farIdx].Id];
                if (kd > farDist || (kd == farDist && keptStation.Id > kept[farIdx].Id))
                {
                    farIdx = k;
                }
            }
            if (farIdx < 0)
            {
                break;
            }
            StationRecord evicted = kept[farIdx];
            kept.RemoveAt(farIdx);
            plan.ToDematerialize.Add(evicted);
            dematIds.Add(evicted.Id);
            plan.ToMaterialize.Add(cand);
        }
        return plan;
    }

    private static float NearestDistance(WorldVector2 pos, IReadOnlyList<WorldVector2> anchors)
    {
        if (anchors.Count == 0)
        {
            return float.MaxValue;
        }
        float best = float.MaxValue;
        for (int i = 0; i < anchors.Count; i++)
        {
            float d = pos.DistanceSquaredTo(anchors[i]);
            if (d < best)
            {
                best = d;
            }
        }
        return best == float.MaxValue ? float.MaxValue : MathF.Sqrt(best);
    }
}
