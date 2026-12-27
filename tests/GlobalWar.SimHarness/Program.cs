using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.SimHarness;

internal static class Program
{
    private static int Main(string[] args)
    {
        double hours = 50.0;
        ulong seed = 123456789UL;
        float radius = 425_000f;
        string? reportPath = null;
        int recordsLimit = 0;
        double bucketMinutes = 5.0;
        bool determinism = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--hours":
                    hours = double.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--quick":
                    hours = 0.5;
                    break;
                case "--seed":
                    seed = ulong.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--radius":
                    radius = float.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--report":
                    reportPath = args[++i];
                    break;
                case "--records":
                    recordsLimit = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--bucket-minutes":
                    bucketMinutes = double.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--determinism":
                    determinism = true;
                    break;
                default:
                    Console.Error.WriteLine("Unknown argument: " + args[i]);
                    return 2;
            }
        }
        if (hours <= 0 || recordsLimit < 0)
        {
            Console.Error.WriteLine("Invalid --hours or --records");
            return 2;
        }

        WorldModel world = WorldGenerator.Generate(seed, radius);
        StrategyState state = StrategyInitializer.Create(seed, radius, world);
        if (recordsLimit > 0)
        {
            TrimRecords(state, recordsLimit);
        }
        var ctx = new StrategyTickContext { World = world };
        int recordsAtStart = CountRecords(state);
        long totalTicks = (long)Math.Round(hours * 3600.0);
        int bucketTicks = Math.Max(1, (int)Math.Round(bucketMinutes * 60.0));
        var tickTimesUs = new double[totalTicks];
        var bucketBattles = new List<long>();
        var bucketPending = new List<long>();
        var bucketEvents = new List<long>();
        var bucketLostFleets = new List<long>();
        var bucketLostConvoys = new List<long>();
        var bucketTickAvgMs = new List<double>();
        var bucketTickP99Ms = new List<double>();
        int bucketStart = 0;
        long battles = 0;
        long pending = 0;
        long eventsTotal = 0;
        long bucketBattlesCur = 0;
        long bucketPendingCur = 0;
        long bucketEventsCur = 0;
        bool negative = false;
        bool nan = false;
        bool outside = false;
        bool invariants = false;
        long lastEventId = 0;
        int fleetsAtStart = state.Fleets.Count;
        int convoysAtStart = state.Convoys.Count;
        float maxR = radius * StrategyInitializer.MaxPositionFraction + 1f;

        var sw = new Stopwatch();
        for (long t = 0; t < totalTicks; t++)
        {
            sw.Restart();
            StrategySim.Tick(state, ctx);
            sw.Stop();
            tickTimesUs[t] = sw.Elapsed.TotalMicroseconds;

            // Event accounting outside the timed section.
            if (state.Events.Count > 0)
            {
                for (int e = 0; e < state.Events.Count; e++)
                {
                    StrategyEvent ev = state.Events[e];
                    if (ev.Id <= lastEventId) continue;
                    lastEventId = ev.Id;
                    eventsTotal++;
                    bucketEventsCur++;
                    if (ev.Kind == StrategyEventKind.BattleResolved) { battles++; bucketBattlesCur++; }
                    else if (ev.Kind == StrategyEventKind.BattlePendingReal) { pending++; bucketPendingCur++; }
                }
            }

            if ((t + 1) % bucketTicks == 0 || t == totalTicks - 1)
            {
                bucketBattles.Add(bucketBattlesCur);
                bucketPending.Add(bucketPendingCur);
                bucketEvents.Add(bucketEventsCur);
                bucketLostFleets.Add(fleetsAtStart - state.Fleets.Count);
                bucketLostConvoys.Add(convoysAtStart - state.Convoys.Count);
                int bucketCount = (int)(t + 1) - bucketStart;
                double bucketAvg = 0;
                double bucketP99 = 0;
                if (bucketCount > 0)
                {
                    var slice = new double[bucketCount];
                    Array.Copy(tickTimesUs, bucketStart, slice, 0, bucketCount);
                    bucketAvg = slice.Average() / 1000.0;
                    Array.Sort(slice);
                    bucketP99 = Percentile(slice, 0.99) / 1000.0;
                }
                bucketTickAvgMs.Add(bucketAvg);
                bucketTickP99Ms.Add(bucketP99);
                bucketStart = (int)(t + 1);
                bucketBattlesCur = 0;
                bucketPendingCur = 0;
                bucketEventsCur = 0;
            }

            // Plan 006 §3.5: positions/values are checked in every tick (outside the timed section).
            Validate(state, maxR, ref negative, ref nan, ref outside, ref invariants);
            if (negative || nan || outside || invariants)
            {
                break;
            }
        }
        Validate(state, maxR, ref negative, ref nan, ref outside, ref invariants);
        long lostFleetsFinal = fleetsAtStart - state.Fleets.Count;
        long lostConvoysFinal = convoysAtStart - state.Convoys.Count;

        Array.Sort(tickTimesUs);
        double avg = tickTimesUs.Length == 0 ? 0 : tickTimesUs.Average() / 1000.0;
        double p50 = Percentile(tickTimesUs, 0.50) / 1000.0;
        double p99 = Percentile(tickTimesUs, 0.99) / 1000.0;
        double max = tickTimesUs.Length == 0 ? 0 : tickTimesUs[^1] / 1000.0;
        int records = CountRecords(state);
        double per1000Avg = records > 0 ? avg * 1000.0 / records : 0;
        double per1000P99 = records > 0 ? p99 * 1000.0 / records : 0;
        string hash = StrategyHash.Compute(state);

        string line = string.Format(
            CultureInfo.InvariantCulture,
            "SIM hours={0:0.##} ticks={1} recordsStart={2} records={3} fleets={4} convoys={5} stations={6} ships={7} battles={8} pending={9} events={10} lostFleets={11} lostConvoys={12} negative={13} nan={14} outside={15} invariants={16} tickAvgMs={17:0.0000} tickP50Ms={18:0.0000} tickP99Ms={19:0.0000} tickMaxMs={20:0.0000} per1000AvgMs={21:0.0000} per1000P99Ms={22:0.0000} stateHash={23}",
            hours, totalTicks, recordsAtStart, records, state.Fleets.Count, state.Convoys.Count, state.Stations.Count, state.Fleets.Sum(f => f.Ships.Count) + state.Convoys.Sum(c => c.Ships.Count),
            battles, pending, eventsTotal, lostFleetsFinal, lostConvoysFinal,
            negative ? 1 : 0, nan ? 1 : 0, outside ? 1 : 0, invariants ? 1 : 0, avg, p50, p99, max, per1000Avg, per1000P99, hash);
        Console.WriteLine(line);
        if (determinism)
        {
            // Second independent run with the same seed/world: state hash and counts must match.
            StrategyState second = StrategyInitializer.Create(seed, radius, world);
            if (recordsLimit > 0) TrimRecords(second, recordsLimit);
            var ctx2 = new StrategyTickContext { World = world };
            for (long t = 0; t < totalTicks; t++)
            {
                StrategySim.Tick(second, ctx2);
            }
            string hash2 = StrategyHash.Compute(second);
            bool ok = hash2 == hash && second.Fleets.Count == state.Fleets.Count && second.Convoys.Count == state.Convoys.Count
                && second.LastEventId == state.LastEventId && second.Tick == state.Tick;
            Console.WriteLine("DETERMINISM " + (ok ? "ok" : "FAIL") + " hash1=" + hash + " hash2=" + hash2);
            if (!ok) return 3;
        }
        if (recordsLimit > 0)
        {
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "SIM1000 records={0} tickAvgMs={1:0.0000} tickP99Ms={2:0.0000} tickMaxMs={3:0.0000} per1000AvgMs={4:0.0000} per1000P99Ms={5:0.0000}",
                records, avg, p99, max, per1000Avg, per1000P99));
        }

        if (!string.IsNullOrEmpty(reportPath))
        {
            var report = new Dictionary<string, object?>
            {
                ["hours"] = hours,
                ["ticks"] = totalTicks,
                ["seed"] = seed,
                ["radius"] = radius,
                ["recordsStart"] = recordsAtStart,
                ["records"] = records,
                ["fleets"] = state.Fleets.Count,
                ["convoys"] = state.Convoys.Count,
                ["stations"] = state.Stations.Count,
                ["ships"] = state.Fleets.Sum(f => f.Ships.Count) + state.Convoys.Sum(c => c.Ships.Count),
                ["battles"] = battles,
                ["pending"] = pending,
                ["events"] = eventsTotal,
                ["lostFleets"] = lostFleetsFinal,
                ["lostConvoys"] = lostConvoysFinal,
                ["negative"] = negative,
                ["nan"] = nan,
                ["outside"] = outside,
                ["invariants"] = invariants,
                ["tickAvgMs"] = avg,
                ["tickP50Ms"] = p50,
                ["tickP99Ms"] = p99,
                ["tickMaxMs"] = max,
                ["per1000AvgMs"] = per1000Avg,
                ["per1000P99Ms"] = per1000P99,
                ["stateHash"] = hash,
                ["bucketMinutes"] = bucketMinutes,
                ["bucketBattles"] = bucketBattles,
                ["bucketPending"] = bucketPending,
                ["bucketEvents"] = bucketEvents,
                ["bucketLostFleets"] = bucketLostFleets,
                ["bucketLostConvoys"] = bucketLostConvoys,
                ["bucketTickAvgMs"] = bucketTickAvgMs,
                ["bucketTickP99Ms"] = bucketTickP99Ms
            };
            string? dir = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        return negative || nan || outside || invariants ? 1 : 0;
    }

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        int index = (int)Math.Ceiling(p * sorted.Length) - 1;
        index = Math.Clamp(index, 0, sorted.Length - 1);
        return sorted[index];
    }

    private static int CountRecords(StrategyState state)
    {
        return state.Fleets.Count + state.Convoys.Count + state.Stations.Count + state.Fleets.Sum(f => f.Ships.Count) + state.Convoys.Sum(c => c.Ships.Count);
    }

    private static void TrimRecords(StrategyState state, int limit)
    {
        // Perf smoke only: trims ships of one unit to hit `limit`; ids/events/pairs are NOT renumbered
        // (the simulation still cleans them up, but this state is not a canonical save).
        // Keep all stations (they are referenced by fleets/convoys), then add whole fleets/convoys in id order.
        int count = state.Stations.Count;
        var keptFleets = new List<FleetRecord>();
        var keptConvoys = new List<ConvoyRecord>();
        var units = new List<(bool IsFleet, int Id)>();
        foreach (FleetRecord f in state.Fleets) units.Add((true, f.Id));
        foreach (ConvoyRecord c in state.Convoys) units.Add((false, c.Id));
        units.Sort((a, b) => a.IsFleet != b.IsFleet ? a.IsFleet.CompareTo(b.IsFleet) : a.Id.CompareTo(b.Id));
        foreach ((bool isFleet, int id) in units)
        {
            if (isFleet)
            {
                FleetRecord f = state.Fleets.First(x => x.Id == id);
                int add = 1 + f.Ships.Count;
                if (count + add > limit) continue;
                keptFleets.Add(f);
                count += add;
            }
            else
            {
                ConvoyRecord c = state.Convoys.First(x => x.Id == id);
                int add = 1 + c.Ships.Count;
                if (count + add > limit) continue;
                keptConvoys.Add(c);
                count += add;
            }
        }
        if (count < limit - 1)
        {
            // Top up to exactly `limit` records by including one more whole unit with a trimmed ship list.
            foreach ((bool isFleet, int id) in units)
            {
                int remaining = limit - count;
                if (remaining < 2) break;
                if (isFleet)
                {
                    FleetRecord f = state.Fleets.First(x => x.Id == id);
                    if (keptFleets.Contains(f)) continue;
                    int take = Math.Min(f.Ships.Count, remaining - 1);
                    if (take <= 0) continue;
                    f.Ships = f.Ships.Take(take).ToList();
                    keptFleets.Add(f);
                    count += 1 + take;
                    break;
                }
                else
                {
                    ConvoyRecord c = state.Convoys.First(x => x.Id == id);
                    if (keptConvoys.Contains(c)) continue;
                    int take = Math.Min(c.Ships.Count, remaining - 1);
                    if (take <= 0) continue;
                    c.Ships = c.Ships.Take(take).ToList();
                    keptConvoys.Add(c);
                    count += 1 + take;
                    break;
                }
            }
        }
        state.Fleets = keptFleets.OrderBy(f => f.Id).ToList();
        state.Convoys = keptConvoys.OrderBy(c => c.Id).ToList();
    }

    private static void CheckValue(float v, ref bool negative, ref bool nan)
    {
        if (float.IsNaN(v) || float.IsInfinity(v)) nan = true;
        else if (v < 0f) negative = true;
    }

    private static void Validate(StrategyState state, float maxR, ref bool negative, ref bool nan, ref bool outside, ref bool invariants)
    {
        if (state.Tick < 0) invariants = true;
        int maxFleetId = 0;
        int maxConvoyId = 0;
        int maxStationId = 0;
        int maxShipId = 0;
        int prevFleetId = int.MinValue;
        var fleetIds = state.PendingPairs.Count > 0 ? new HashSet<int>() : null;
        var convoyIds = state.PendingPairs.Count > 0 ? new HashSet<int>() : null;
        foreach (FleetRecord fleet in state.Fleets)
        {
            if (fleet.Id <= prevFleetId || fleet.Ships.Count == 0 || fleet.NextBattleTick < 0) invariants = true;
            prevFleetId = fleet.Id;
            if (fleet.Id > maxFleetId) maxFleetId = fleet.Id;
            fleetIds?.Add(fleet.Id);
            if (float.IsNaN(fleet.Position.X) || float.IsNaN(fleet.Position.Y) || fleet.Position.Length > maxR) outside = true;
            if (fleet.TargetPosition.HasValue)
            {
                WorldVector2 t = fleet.TargetPosition.Value;
                if (float.IsNaN(t.X) || float.IsNaN(t.Y) || t.Length > maxR) outside = true;
            }
            int prevShipId = int.MinValue;
            foreach (ShipRecord ship in fleet.Ships)
            {
                if (ship.Id <= prevShipId) invariants = true;
                prevShipId = ship.Id;
                if (ship.Id > maxShipId) maxShipId = ship.Id;
                CheckValue(ship.HealthFraction, ref negative, ref nan); CheckValue(ship.Supplies, ref negative, ref nan); CheckValue(ship.Ammo, ref negative, ref nan); CheckValue(ship.Fuel, ref negative, ref nan); CheckValue(ship.Energy, ref negative, ref nan);
                if (ship.HealthFraction > 1f) negative = true;
                if (float.IsNaN(ship.Position.X) || float.IsNaN(ship.Position.Y) || ship.Position.Length > maxR) outside = true;
                foreach (float v in ship.Cargo.Values) CheckValue(v, ref negative, ref nan);
            }
        }
        int prevConvoyId = int.MinValue;
        foreach (ConvoyRecord convoy in state.Convoys)
        {
            if (convoy.Id <= prevConvoyId || convoy.Ships.Count == 0 || convoy.NextBattleTick < 0) invariants = true;
            prevConvoyId = convoy.Id;
            if (convoy.Id > maxConvoyId) maxConvoyId = convoy.Id;
            convoyIds?.Add(convoy.Id);
            if (float.IsNaN(convoy.Position.X) || float.IsNaN(convoy.Position.Y) || convoy.Position.Length > maxR) outside = true;
            foreach (float v in convoy.Cargo.Values) CheckValue(v, ref negative, ref nan);
            int prevShipId = int.MinValue;
            foreach (ShipRecord ship in convoy.Ships)
            {
                if (ship.Id <= prevShipId) invariants = true;
                prevShipId = ship.Id;
                if (ship.Id > maxShipId) maxShipId = ship.Id;
                CheckValue(ship.HealthFraction, ref negative, ref nan); CheckValue(ship.Supplies, ref negative, ref nan); CheckValue(ship.Ammo, ref negative, ref nan); CheckValue(ship.Fuel, ref negative, ref nan); CheckValue(ship.Energy, ref negative, ref nan);
                if (float.IsNaN(ship.Position.X) || float.IsNaN(ship.Position.Y) || ship.Position.Length > maxR) outside = true;
                foreach (float v in ship.Cargo.Values) CheckValue(v, ref negative, ref nan);
            }
        }
        int prevStationId = int.MinValue;
        foreach (StationRecord station in state.Stations)
        {
            if (station.Id <= prevStationId) invariants = true;
            prevStationId = station.Id;
            if (station.Id > maxStationId) maxStationId = station.Id;
            CheckValue(station.Health, ref negative, ref nan);
            if (float.IsNaN(station.Position.X) || float.IsNaN(station.Position.Y) || station.Position.Length > maxR) outside = true;
            foreach (float v in station.Inventory.Values) CheckValue(v, ref negative, ref nan);
        }
        if (state.NextFleetId <= maxFleetId || state.NextConvoyId <= maxConvoyId || state.NextStationId <= maxStationId || state.NextShipId <= maxShipId)
        {
            invariants = true;
        }
        if (state.Events.Count > StrategyConstants.EventCapacity) invariants = true;
        long prevEventId = 0;
        long maxEventId = 0;
        for (int i = 0; i < state.Events.Count; i++)
        {
            StrategyEvent ev = state.Events[i];
            if (ev.Id <= prevEventId || ev.Tick < 0) invariants = true;
            prevEventId = ev.Id;
            if (ev.Id > maxEventId) maxEventId = ev.Id;
        }
        if (state.LastEventId != maxEventId) invariants = true;
        string? prevPair = null;
        for (int i = 0; i < state.PendingPairs.Count; i++)
        {
            string pair = state.PendingPairs[i] ?? "";
            if (prevPair != null && string.CompareOrdinal(prevPair, pair) >= 0) invariants = true;
            prevPair = pair;
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) { invariants = true; continue; }
            string left = pair.Substring(0, colon);
            string right = pair.Substring(colon + 1);
            if (string.CompareOrdinal(left, right) >= 0) invariants = true;
            if (!PendingUnitExists(left, fleetIds, convoyIds) || !PendingUnitExists(right, fleetIds, convoyIds)) invariants = true;
        }
    }

    private static bool PendingUnitExists(string key, HashSet<int>? fleetIds, HashSet<int>? convoyIds)
    {
        if (key.Length < 2 || fleetIds == null || convoyIds == null) return false;
        if (!int.TryParse(key.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) return false;
        if (key[0] == 'F') return fleetIds.Contains(id);
        return key[0] == 'C' && convoyIds.Contains(id);
    }
}
