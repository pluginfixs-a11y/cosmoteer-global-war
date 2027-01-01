using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GlobalWar.Core.Company;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Territory;
using GlobalWar.Core.War;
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
        bool stage7Loop = false;
        bool observerZones = false;
        // 018 (F32): every value flag is bounds/format/finite checked; never throw IndexOutOfRange/FormatException.
        static bool HasValue(string[] a, int index) => index + 1 < a.Length;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--hours":
                    // Review 018: upper cap too: hours*3600 allocates a double[] of tick timings (1000 h ~ 29 MB).
                    if (!HasValue(args, i) || !double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedHours) || !double.IsFinite(parsedHours) || parsedHours <= 0 || parsedHours > 1000)
                    {
                        Console.Error.WriteLine("Invalid --hours value");
                        return 2;
                    }
                    hours = parsedHours;
                    i++;
                    break;
                case "--quick":
                    hours = 0.5;
                    break;
                case "--seed":
                    if (!HasValue(args, i) || !ulong.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsedSeed))
                    {
                        Console.Error.WriteLine("Invalid --seed value");
                        return 2;
                    }
                    seed = parsedSeed;
                    i++;
                    break;
                case "--radius":
                    if (!HasValue(args, i) || !float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedRadius) || !float.IsFinite(parsedRadius) || parsedRadius <= 0f || parsedRadius > 10_000_000f)
                    {
                        Console.Error.WriteLine("Invalid --radius value");
                        return 2;
                    }
                    radius = parsedRadius;
                    i++;
                    break;
                case "--report":
                    if (!HasValue(args, i) || string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        Console.Error.WriteLine("Invalid --report value");
                        return 2;
                    }
                    reportPath = args[i + 1];
                    i++;
                    break;
                case "--records":
                    if (!HasValue(args, i) || !int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedRecords) || parsedRecords < 0 || parsedRecords > 10_000_000)
                    {
                        Console.Error.WriteLine("Invalid --records value");
                        return 2;
                    }
                    recordsLimit = parsedRecords;
                    i++;
                    break;
                case "--bucket-minutes":
                    if (!HasValue(args, i) || !double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedBucket) || !double.IsFinite(parsedBucket) || parsedBucket <= 0 || parsedBucket > 1_000_000)
                    {
                        Console.Error.WriteLine("Invalid --bucket-minutes value");
                        return 2;
                    }
                    bucketMinutes = parsedBucket;
                    i++;
                    break;
                case "--determinism":
                    determinism = true;
                    break;
                case "--stage7-loop":
                    stage7Loop = true;
                    break;
                case "--observer-zones":
                    observerZones = true;
                    break;
                default:
                    Console.Error.WriteLine("Unknown argument: " + args[i]);
                    return 2;
            }
        }
        if (!double.IsFinite(hours) || hours <= 0)
        {
            Console.Error.WriteLine("Invalid --hours or --records");
            return 2;
        }
        // Review/recheck 018: reject a duration that rounds to 0 ticks instead of running an empty sim.
        if ((long)Math.Round(hours * 3600.0) <= 0)
        {
            Console.Error.WriteLine("Invalid --hours value (rounds to 0 ticks)");
            return 2;
        }
        if (observerZones)
        {
            return RunObserverZones(hours, seed, radius, determinism, reportPath);
        }
        if (stage7Loop)
        {
            return RunStage7Loop(hours, seed, radius, determinism, reportPath);
        }

        WorldModel world = WorldGenerator.Generate(seed, radius);
        StrategyState state = StrategyInitializer.Create(seed, radius, world);
        if (recordsLimit > 0)
        {
            TrimRecords(state, recordsLimit);
        }
        var ctx = new StrategyTickContext { World = world };
        var stationsById = new Dictionary<int, StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++)
        {
            if (state.Stations[i] != null) stationsById[state.Stations[i].Id] = state.Stations[i];
        }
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
        long stationsBuilt = 0;
        long stationsDestroyed = 0;
        long stationsCaptured = 0;
        long sectorCaptures = 0;
        long resettles = 0;
        long capitulations = 0;
        long playerThreat = 0;
        long playerActions = 0;
        long bucketBattlesCur = 0;
        long bucketPendingCur = 0;
        long bucketEventsCur = 0;
        bool negative = false;
        bool nan = false;
        bool outside = false;
        bool invariants = false;
        long lastEventId = 0;
        long companyEventsArrived = 0;
        long companyEventsRobbed = 0;
        int fleetsAtStart = state.Fleets.Count;
        int convoysAtStart = state.Convoys.Count;
        // 8.3: 30+ convoys per side while the side is alive (O-8 converts a capitulated side to pirates).
        int convoysStartA = CountFactionConvoys(state, FactionModel.CoalitionA);
        int convoysStartB = CountFactionConvoys(state, FactionModel.CoalitionB);
        int convoysMinA = convoysStartA, convoysMinB = convoysStartB;
        long convoysMinTicksA = 0, convoysMinTicksB = 0;
        float maxR = radius * StrategyInitializer.MaxPositionFraction + 1f;
        var worldSectorKeys = new HashSet<long>();
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            worldSectorKeys.Add(((long)world.Sectors[i].Q << 32) ^ (uint)world.Sectors[i].R);
        }
        var fieldIds = new HashSet<int>();
        Dictionary<int, string> fieldOres = FieldOres(world);
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            fieldIds.Add(world.AsteroidFields[i].Id);
        }

        var sw = new Stopwatch();
        for (long t = 0; t < totalTicks; t++)
        {
            sw.Restart();
            StrategySim.Tick(state, ctx);
            // 8.4: deterministic auto-player for the player company (outside the timed strategic tick).
            if (recordsLimit == 0)
            {
                CompanyRules.CompanyAutoTick(state, world, stationsById, ctx, state.Tick, state.Tuning ?? new StrategyTuning());
            }
            sw.Stop();
            tickTimesUs[t] = sw.Elapsed.TotalMicroseconds;
            // 8.3: per-tick minimum convoy count per side, tracked only while the side is not capitulated.
            if (!WarSystem.IsCapitulated(state, FactionModel.CoalitionA))
            {
                int ca = CountFactionConvoys(state, FactionModel.CoalitionA);
                if (ca < convoysMinA) convoysMinA = ca;
                convoysMinTicksA++;
            }
            if (!WarSystem.IsCapitulated(state, FactionModel.CoalitionB))
            {
                int cb = CountFactionConvoys(state, FactionModel.CoalitionB);
                if (cb < convoysMinB) convoysMinB = cb;
                convoysMinTicksB++;
            }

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
                    else if (ev.Kind == StrategyEventKind.StationBuilt) stationsBuilt++;
                    else if (ev.Kind == StrategyEventKind.StationDestroyed) stationsDestroyed++;
                    else if (ev.Kind == StrategyEventKind.StationCaptured) stationsCaptured++;
                    else if (ev.Kind == StrategyEventKind.SectorCaptured) sectorCaptures++;
                    else if (ev.Kind == StrategyEventKind.SectorResettled) resettles++;
                    else if (ev.Kind == StrategyEventKind.Capitulation) capitulations++;
                    else if (ev.Kind == StrategyEventKind.PlayerThreat) playerThreat++;
                    else if (ev.Kind == StrategyEventKind.PlayerAction) playerActions++;
                    else if (ev.Kind == StrategyEventKind.ConvoyArrived) companyEventsArrived++;
                    else if (ev.Kind == StrategyEventKind.ConvoyRobbed) companyEventsRobbed++;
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
            Validate(state, maxR, worldSectorKeys, fieldIds, fieldOres, ref negative, ref nan, ref outside, ref invariants);
            if (negative || nan || outside || invariants)
            {
                break;
            }
        }
        Validate(state, maxR, worldSectorKeys, fieldIds, fieldOres, ref negative, ref nan, ref outside, ref invariants);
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
        WarState? war = state.War;
        long capitulationTick = war != null ? war.CapitulatedTick : 0;
        int winner = war != null ? war.WinnerFactionId : -1;
        int newsCount = war != null && war.News != null ? war.News.Count : 0;
        long lastNewsId = war != null ? war.LastNewsId : 0;
        int maxFullControlTicks = war != null && war.Stats != null ? war.Stats.MaxFullControlTicks : 0;
        int fronts = 0;
        for (int i = 0; i < state.Sectors.Count; i++) if (TerritoryState.IsFront(state.Sectors[i])) fronts++;
        float shareA = WarSystem.ControlShare(state, FactionModel.CoalitionA);
        float shareB = WarSystem.ControlShare(state, FactionModel.CoalitionB);
        bool capA = war != null && war.CoalitionACapitulated;
        bool capB = war != null && war.CoalitionBCapitulated;

        string line = string.Format(
            CultureInfo.InvariantCulture,
            "SIM hours={0:0.##} ticks={1} recordsStart={2} records={3} fleets={4} convoys={5} stations={6} ships={7} battles={8} pending={9} events={10} lostFleets={11} lostConvoys={12} negative={13} nan={14} outside={15} invariants={16} tickAvgMs={17:0.0000} tickP50Ms={18:0.0000} tickP99Ms={19:0.0000} tickMaxMs={20:0.0000} per1000AvgMs={21:0.0000} per1000P99Ms={22:0.0000} stationBuilt={24} stationDestroyed={25} stationCaptured={26} sectorCaptures={27} resettles={28} capitulations={29} capitulationTick={30} winner={31} news={32} lastNewsId={33} maxFullControlTicks={34} fronts={35} shareA={36:0.000} shareB={37:0.000} capitulatedA={38} capitulatedB={39} playerThreat={40} playerActions={41} stateHash={23}",
            hours, totalTicks, recordsAtStart, records, state.Fleets.Count, state.Convoys.Count, state.Stations.Count, state.Fleets.Sum(f => f.Ships.Count) + state.Convoys.Sum(c => c.Ships.Count),
            battles, pending, eventsTotal, lostFleetsFinal, lostConvoysFinal,
            negative ? 1 : 0, nan ? 1 : 0, outside ? 1 : 0, invariants ? 1 : 0, avg, p50, p99, max, per1000Avg, per1000P99, hash,
            stationsBuilt, stationsDestroyed, stationsCaptured, sectorCaptures, resettles, capitulations, capitulationTick, winner, newsCount, lastNewsId, maxFullControlTicks, fronts, shareA, shareB, capA ? 1 : 0, capB ? 1 : 0, playerThreat, playerActions);
        Console.WriteLine(line);
        // 8.2: economy totals (console summary; the SIM line above keeps its format).
        if (state.Economy?.Stats != null)
        {
            float pTot = 0f, cTot = 0f, tTot = 0f, lTot = 0f, rTot = 0f;
            foreach (ResourceFlow flow in state.Economy.Stats.Values)
            {
                if (flow == null) continue;
                pTot += flow.Produced;
                cTot += flow.Consumed;
                tTot += flow.Transported;
                lTot += flow.Lost;
                rTot += flow.Recycled;
            }
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "ECON producedTotal={0:0.###} consumedTotal={1:0.###} transportedTotal={2:0.###} lostTotal={3:0.###} recycledTotal={4:0.###} shipsBuilt={5} stationsBuilt={6} stationsDestroyed={7}",
                pTot, cTot, tTot, lTot, rTot, state.Economy.ShipsBuilt, stationsBuilt, stationsDestroyed));
        }
        // 8.3: convoy summary (console; SIM/ECON lines keep their format).
        {
            int endA = CountFactionConvoys(state, FactionModel.CoalitionA);
            int endB = CountFactionConvoys(state, FactionModel.CoalitionB);
            EconomyState? ce = state.Economy;
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "CONVOY convoysA={0} convoysB={1} minA={2} minB={3} robbed={4} cargoLost={5} built={6} responses={7} rerouted={8} aborted={9}",
                endA, endB, convoysMinA, convoysMinB,
                ce?.ConvoysRobbed ?? 0, ce?.ConvoyCargoLost ?? 0f, ce?.ConvoysBuilt ?? 0,
                ce?.ConvoyResponses ?? 0, ce?.ConvoysRerouted ?? 0, ce?.ConvoysAborted ?? 0));
        }
        // 8.4: player company summary (console; SIM/ECON/CONVOY lines keep their format).
        {
            CompanyState? co = state.Company;
            int companyConvoysEnd = 0;
            for (int i = 0; i < state.Convoys.Count; i++)
            {
                ConvoyRecord c = state.Convoys[i];
                if (c != null && c.IsPlayerCompany && c.Ships != null && c.Ships.Count > 0) companyConvoysEnd++;
            }
            float companyLoss = (co == null ? 0f : co.Expenses + co.CargoLostValue + co.ShipLostValue);
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "COMPANY money={0} income={1:0.##} expenses={2:0.##} loss={3:0.##} cargoLostUnits={4:0.###} cargoLostValue={5:0.##} shipLostValue={6:0.##} shipsLost={7} sent={8} arrived={9} lost={10} robbed={11} live={12} eventsArrived={13} eventsRobbed={14}",
                co?.Money ?? 0, co?.Income ?? 0f, co?.Expenses ?? 0f, companyLoss,
                co?.CargoLostUnits ?? 0f, co?.CargoLostValue ?? 0f, co?.ShipLostValue ?? 0f, co?.ShipsLost ?? 0,
                co?.ConvoysSent ?? 0, co?.ConvoysArrived ?? 0, co?.ConvoysLost ?? 0, co?.ConvoysRobbed ?? 0,
                companyConvoysEnd, companyEventsArrived, companyEventsRobbed));
        }
        // 8.5 (Q125/Q118): station market and super-engine convoy metrics (console; other summary lines keep their format).
        int convoysSuperEnd = 0;
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            ConvoyRecord c = state.Convoys[i];
            if (c != null && c.HasSuperEngine) convoysSuperEnd++;
        }
        int superEngineBuilt = state.Economy?.SuperEngineConvoysBuilt ?? 0;
        int superTrips = state.Economy?.SuperEngineTripsCompleted ?? 0;
        int normalTrips = state.Economy?.NormalTripsCompleted ?? 0;
        double avgSuperTicks = superTrips > 0 ? (double)(state.Economy?.SuperEngineTripTicksTotal ?? 0) / superTrips : 0.0;
        double avgNormalTicks = normalTrips > 0 ? (double)(state.Economy?.NormalTripTicksTotal ?? 0) / normalTrips : 0.0;
        float supplySuper = state.Economy?.SuperEngineSupplyUsed ?? 0f;
        float supplyNormal = state.Economy?.NormalSupplyUsed ?? 0f;
        Console.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "MARKET superEngineBuilt={0} convoysSuperEnd={1} tripsSuper={2} avgSuperTicks={3:0.00} tripsNormal={4} avgNormalTicks={5:0.00} companyOwned={6} companyBought={7} companySpend={8:0.##} companySuperConvoys={9} supplySuper={10:0.##} supplyNormal={11:0.##}",
            superEngineBuilt, convoysSuperEnd, superTrips, avgSuperTicks, normalTrips, avgNormalTicks,
            state.Company?.SuperEnginesOwned ?? 0, state.Company?.SuperEnginesBought ?? 0,
            state.Company?.SuperEngineSpend ?? 0f, state.Company?.SuperEngineConvoysSent ?? 0,
            supplySuper, supplyNormal));
        // 8.7: wreck accounting summary (console; other summary lines keep their format).
        Console.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "WRECK active={0} created={1} salvaged={2} expired={3} discarded={4}",
            state.Wrecks?.Count ?? 0, state.Economy?.WrecksCreated ?? 0, state.Economy?.WrecksSalvaged ?? 0,
            state.Economy?.WrecksExpired ?? 0, state.Economy?.WrecksDiscarded ?? 0));
        if (determinism)
        {
            // Second independent run with the same seed/world: state hash and counts must match.
            StrategyState second = StrategyInitializer.Create(seed, radius, world);
            if (recordsLimit > 0) TrimRecords(second, recordsLimit);
            var ctx2 = new StrategyTickContext { World = world };
            var secondStations = new Dictionary<int, StationRecord>();
            for (int i = 0; i < second.Stations.Count; i++)
            {
                if (second.Stations[i] != null) secondStations[second.Stations[i].Id] = second.Stations[i];
            }
            for (long t = 0; t < totalTicks; t++)
            {
                StrategySim.Tick(second, ctx2);
                // 8.4: same auto-player call as the main run (state.Tick is the 1-based tick here too).
                if (recordsLimit == 0)
                {
                    CompanyRules.CompanyAutoTick(second, world, secondStations, ctx2, second.Tick, second.Tuning ?? new StrategyTuning());
                }
            }
            string hash2 = StrategyHash.Compute(second);
            // A4: compare the company counters explicitly too (the state hash covers them, this makes a drift obvious).
            bool companyEqual = second.Company != null && state.Company != null
                && second.Company.Money == state.Company.Money
                && second.Company.Income == state.Company.Income
                && second.Company.Expenses == state.Company.Expenses
                && second.Company.CargoLostUnits == state.Company.CargoLostUnits
                && second.Company.CargoLostValue == state.Company.CargoLostValue
                && second.Company.ShipLostValue == state.Company.ShipLostValue
                && second.Company.ShipsLost == state.Company.ShipsLost
                && second.Company.ConvoysSent == state.Company.ConvoysSent
                && second.Company.ConvoysArrived == state.Company.ConvoysArrived
                && second.Company.ConvoysLost == state.Company.ConvoysLost
                && second.Company.ConvoysRobbed == state.Company.ConvoysRobbed
                && second.Company.SuperEnginesOwned == state.Company.SuperEnginesOwned
                && second.Company.SuperEnginesBought == state.Company.SuperEnginesBought
                && second.Company.SuperEnginesSold == state.Company.SuperEnginesSold
                && second.Company.SuperEngineConvoysSent == state.Company.SuperEngineConvoysSent
                && second.Company.SuperEngineSpend == state.Company.SuperEngineSpend;
            EconomyState? e1 = state.Economy;
            EconomyState? e2 = second.Economy;
            bool marketEqual = e1 != null && e2 != null
                && e2.SuperEngineConvoysBuilt == e1.SuperEngineConvoysBuilt
                && e2.SuperEngineTripsCompleted == e1.SuperEngineTripsCompleted
                && e2.NormalTripsCompleted == e1.NormalTripsCompleted
                && e2.SuperEngineTripTicksTotal == e1.SuperEngineTripTicksTotal
                && e2.NormalTripTicksTotal == e1.NormalTripTicksTotal
                && e2.SuperEngineSupplyUsed == e1.SuperEngineSupplyUsed
                && e2.NormalSupplyUsed == e1.NormalSupplyUsed;
            bool wreckEqual = e1 != null && e2 != null
                && e2.WrecksCreated == e1.WrecksCreated
                && e2.WrecksSalvaged == e1.WrecksSalvaged
                && e2.WrecksExpired == e1.WrecksExpired
                && e2.WrecksDiscarded == e1.WrecksDiscarded
                && (state.Wrecks?.Count ?? 0) == (second.Wrecks?.Count ?? 0);
            bool ok = hash2 == hash && second.Fleets.Count == state.Fleets.Count && second.Convoys.Count == state.Convoys.Count
                && second.LastEventId == state.LastEventId && second.Tick == state.Tick && companyEqual && marketEqual && wreckEqual;
            Console.WriteLine("DETERMINISM " + (ok ? "ok" : "FAIL") + " hash1=" + hash + " hash2=" + hash2);
            if (!ok) return 3;
        }
        if (recordsLimit > 0)
        {
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "SIM1000 records={0} tickAvgMs={1:0.0000} tickP99Ms={2:0.0000} tickMaxMs={3:0.0000} per1000AvgMs={4:0.0000} per1000P99Ms={5:0.0000} perf-smoke=1",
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
                ["stationBuilt"] = stationsBuilt,
                ["stationDestroyed"] = stationsDestroyed,
                ["stationCaptured"] = stationsCaptured,
                ["sectorCaptures"] = sectorCaptures,
                ["resettles"] = resettles,
                ["capitulations"] = capitulations,
                ["capitulationTick"] = capitulationTick,
                ["winner"] = winner,
                ["news"] = newsCount,
                ["lastNewsId"] = lastNewsId,
                ["maxFullControlTicks"] = maxFullControlTicks,
                ["fronts"] = fronts,
                ["shareA"] = shareA,
                ["shareB"] = shareB,
                ["capitulatedA"] = capA,
                ["capitulatedB"] = capB,
                ["playerThreat"] = playerThreat,
                ["playerActions"] = playerActions,
                ["resources"] = ResourceTotals(state),
                ["economyDepositOre"] = state.Economy?.Deposits?.Sum(d => d != null && float.IsFinite(d.Remaining) ? d.Remaining : 0f) ?? 0f,
                ["economyDepositsDepleted"] = state.Economy?.Deposits?.Count(d => d != null && d.Remaining <= 0f) ?? 0,
                ["economyShipOrders"] = state.Economy?.ShipOrders?.Count ?? 0,
                ["resourceFlows"] = ResourceFlows(state),
                ["shipsBuilt"] = state.Economy?.ShipsBuilt ?? 0,
                ["convoysRobbed"] = state.Economy?.ConvoysRobbed ?? 0,
                ["cargoLost"] = state.Economy?.ConvoyCargoLost ?? 0f,
                ["convoysBuilt"] = state.Economy?.ConvoysBuilt ?? 0,
                ["convoyResponses"] = state.Economy?.ConvoyResponses ?? 0,
                ["convoysRerouted"] = state.Economy?.ConvoysRerouted ?? 0,
                ["convoysAborted"] = state.Economy?.ConvoysAborted ?? 0,
                ["convoysStartA"] = convoysStartA,
                ["convoysStartB"] = convoysStartB,
                ["convoysMinA"] = convoysMinA,
                ["convoysMinB"] = convoysMinB,
                ["convoysMinTicksA"] = convoysMinTicksA,
                ["convoysMinTicksB"] = convoysMinTicksB,
                ["convoysEndA"] = CountFactionConvoys(state, FactionModel.CoalitionA),
                ["convoysEndB"] = CountFactionConvoys(state, FactionModel.CoalitionB),
                ["convoyOrders"] = state.Economy?.ConvoyOrders?.Count ?? 0,
                ["companyMoney"] = state.Company?.Money ?? 0,
                ["companyIncome"] = state.Company?.Income ?? 0f,
                ["companyExpenses"] = state.Company?.Expenses ?? 0f,
                ["companyLoss"] = (state.Company == null ? 0f : state.Company.Expenses + state.Company.CargoLostValue + state.Company.ShipLostValue),
                ["companyCargoLostValue"] = state.Company?.CargoLostValue ?? 0f,
                ["companyShipLostValue"] = state.Company?.ShipLostValue ?? 0f,
                ["companyCargoLostUnits"] = state.Company?.CargoLostUnits ?? 0f,
                ["companyShipsLost"] = state.Company?.ShipsLost ?? 0,
                ["companyConvoysSent"] = state.Company?.ConvoysSent ?? 0,
                ["companyConvoysArrived"] = state.Company?.ConvoysArrived ?? 0,
                ["companyConvoysLost"] = state.Company?.ConvoysLost ?? 0,
                ["companyConvoysRobbed"] = state.Company?.ConvoysRobbed ?? 0,
                ["companyConvoysEnd"] = state.Convoys.Count(c => c != null && c.IsPlayerCompany && c.Ships != null && c.Ships.Count > 0),
                ["companyEventsArrived"] = companyEventsArrived,
                ["companyEventsRobbed"] = companyEventsRobbed,
                ["superEngineConvoysBuilt"] = superEngineBuilt,
                ["convoysSuperEngineEnd"] = convoysSuperEnd,
                ["superEngineTripsCompleted"] = superTrips,
                ["superEngineAvgTripTicks"] = avgSuperTicks,
                ["normalTripsCompleted"] = normalTrips,
                ["normalAvgTripTicks"] = avgNormalTicks,
                ["superEngineSupplyUsed"] = supplySuper,
                ["normalSupplyUsed"] = supplyNormal,
                ["wrecksActive"] = state.Wrecks?.Count ?? 0,
                ["wrecksCreated"] = state.Economy?.WrecksCreated ?? 0,
                ["wrecksSalvaged"] = state.Economy?.WrecksSalvaged ?? 0,
                ["wrecksExpired"] = state.Economy?.WrecksExpired ?? 0,
                ["wrecksDiscarded"] = state.Economy?.WrecksDiscarded ?? 0,
                ["companySuperEnginesOwned"] = state.Company?.SuperEnginesOwned ?? 0,
                ["companySuperEnginesBought"] = state.Company?.SuperEnginesBought ?? 0,
                ["companySuperEngineSpend"] = state.Company?.SuperEngineSpend ?? 0f,
                ["companySuperEngineConvoysSent"] = state.Company?.SuperEngineConvoysSent ?? 0,
                ["cargoTransportedByResource"] = CargoTransportedByResource(state),
                ["stationsDestroyed"] = state.War?.Stats?.StationsDestroyed ?? 0,
                ["stationsRebuilt"] = state.War?.Stats?.StationsBuilt ?? 0,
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

    private sealed class Stage7Result
    {
        public long Ticks;
        public long RealBattles;
        public long PendingEvents;
        public long PlayerActions;
        public long Materializations;
        public long Dematerializations;
        public bool Invariants;
        public bool Negative;
        public bool Nan;
        public bool Outside;
        public string Hash = "";
        public int PendingAtEnd;
    }

    private sealed class ObserverZonesResult
    {
        public long Ticks;
        public long PendingEvents;
        public long Autobattles;
        public long Breaks;
        public long Dematerializations;
        public long Materializations;
        public bool Invariants;
        public bool Negative;
        public bool Nan;
        public bool Outside;
        public string Hash = "";
        public int PendingAtEnd;
        public int PendingBreaksAtEnd;
    }

    /// <summary>7.6: Observer zone-transition contract smoke. Two hostile pinned fleets at HomeSpawn,
    /// camera anchor moves out (2 km/tick -> 60 km), pending pair breaks after the 10-tick grace,
    /// planner force-dematerializes it, Core closes the pair, abstract auto-battle fires after the
    /// 120-tick transition cooldown; the anchor returns -> rematerialize -> new pending pair; then
    /// the anchor jumps 60 km and the same cycle breaks the pair again.&lt;/summary&gt;
    private static int RunObserverZones(double hours, ulong seed, float radius, bool determinism, string? reportPath)
    {
        ObserverZonesResult first = RunObserverZonesOnce(hours, seed, radius);
        string line = string.Format(
            CultureInfo.InvariantCulture,
            "OBSERVER_ZONES hours={0:0.##} ticks={1} pendingEvents={2} breaks={3} demat={4} mat={5} autobattles={6} pendingEnd={7} pendingBreaksEnd={8} invariants={9} negative={10} nan={11} outside={12} stateHash={13}",
            hours, first.Ticks, first.PendingEvents, first.Breaks, first.Dematerializations, first.Materializations, first.Autobattles,
            first.PendingAtEnd, first.PendingBreaksAtEnd, first.Invariants ? 1 : 0, first.Negative ? 1 : 0, first.Nan ? 1 : 0, first.Outside ? 1 : 0, first.Hash);
        Console.WriteLine(line);
        if (determinism)
        {
            ObserverZonesResult second = RunObserverZonesOnce(hours, seed, radius);
            bool secondClean = !second.Invariants && !second.Negative && !second.Nan && !second.Outside;
            // Compare every counter the gate validates, not only the hash.
            bool ok = secondClean && second.Hash == first.Hash && second.Ticks == first.Ticks
                && second.PendingEvents == first.PendingEvents && second.Breaks == first.Breaks
                && second.Dematerializations == first.Dematerializations && second.Materializations == first.Materializations
                && second.Autobattles == first.Autobattles && second.PendingAtEnd == first.PendingAtEnd
                && second.PendingBreaksAtEnd == first.PendingBreaksAtEnd;
            Console.WriteLine("DETERMINISM " + (ok ? "ok" : "FAIL") + " hash1=" + first.Hash + " hash2=" + second.Hash);
            if (!ok) return 3;
        }
        bool failed = first.Invariants || first.Negative || first.Nan || first.Outside
            || first.PendingEvents < 2 || first.Breaks < 2 || first.Dematerializations < 2
            || first.Materializations < 1 || first.Autobattles < 1 || first.PendingAtEnd != 0
            || first.PendingBreaksAtEnd != 0;
        if (!string.IsNullOrEmpty(reportPath))
        {
            var report = new Dictionary<string, object?>
            {
                ["observerZones"] = true,
                ["hours"] = hours,
                ["ticks"] = first.Ticks,
                ["pendingEvents"] = first.PendingEvents,
                ["breaks"] = first.Breaks,
                ["materializations"] = first.Materializations,
                ["dematerializations"] = first.Dematerializations,
                ["autobattles"] = first.Autobattles,
                ["pendingEnd"] = first.PendingAtEnd,
                ["pendingBreaksEnd"] = first.PendingBreaksAtEnd,
                ["invariants"] = first.Invariants,
                ["stateHash"] = first.Hash
            };
            string? dir = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        return failed ? 1 : 0;
    }

    private static ObserverZonesResult RunObserverZonesOnce(double hours, ulong seed, float radius)
    {
        WorldModel world = WorldGenerator.Generate(seed, radius);
        StrategyState state = StrategyInitializer.Create(seed, radius, world);
        // 8.3: the observer zone smoke isolates the two synthetic fleets; unrelated convoy auto-battles
        // must not satisfy the "synthetic pair resolved" snapshot check early.
        state.Convoys.Clear();
        FleetRecord? fleetA = state.Fleets.FirstOrDefault(f => f.FactionId == FactionModel.CoalitionA && f.Ships.Count > 0);
        FleetRecord? fleetB = state.Fleets.FirstOrDefault(f => f.FactionId == FactionModel.CoalitionB && f.Ships.Count > 0);
        if (fleetA == null || fleetB == null)
        {
            throw new InvalidOperationException("Initial strategy state has no fleets for both coalitions");
        }
        WorldVector2 home = world.HomeSpawn;
        const float halfGap = 1500f; // 3 km apart, well inside ContactMeters (8 km)
        for (int i = 0; i < fleetA.Ships.Count; i++) fleetA.Ships[i].IsPinned = true;
        for (int i = 0; i < fleetB.Ships.Count; i++) fleetB.Ships[i].IsPinned = true;
        state.Fleets = new List<FleetRecord> { fleetA, fleetB }.OrderBy(f => f.Id).ToList();
        var fleetIds = new HashSet<int>(state.Fleets.Select(f => f.Id));
        state.PendingPairs = state.PendingPairs.Where(p =>
        {
            int c = p.IndexOf(':');
            if (c <= 1) return false;
            string l = p.Substring(0, c);
            string r = p.Substring(c + 1);
            return l[0] == 'F' && r[0] == 'F' && fleetIds.Contains(int.Parse(l.Substring(1), CultureInfo.InvariantCulture))
                && fleetIds.Contains(int.Parse(r.Substring(1), CultureInfo.InvariantCulture));
        }).ToList();
        int lowFleetId = Math.Min(fleetA.Id, fleetB.Id);
        int highFleetId = Math.Max(fleetA.Id, fleetB.Id);
        string pairKey = "F" + lowFleetId.ToString(CultureInfo.InvariantCulture) + ":F" + highFleetId.ToString(CultureInfo.InvariantCulture);

        var ctx = new StrategyTickContext { World = world };
        ctx.PlayerAnchors.Add(home);
        var result = new ObserverZonesResult();
        float maxR = radius * StrategyInitializer.MaxPositionFraction + 1f;
        var worldSectorKeys = new HashSet<long>();
        for (int i = 0; i < world.Sectors.Count; i++) worldSectorKeys.Add(((long)world.Sectors[i].Q << 32) ^ (uint)world.Sectors[i].R);
        var fieldIds = new HashSet<int>();
        Dictionary<int, string> fieldOres = FieldOres(world);
        for (int i = 0; i < world.AsteroidFields.Count; i++) fieldIds.Add(world.AsteroidFields[i].Id);

        // Phases: 0 wait first pending; 1 anchor slides out 2 km/tick; 2 wait break + auto-battle;
        // 3 anchor back -> materialize -> new pending; 4 anchor jumps 60 km; 5 wait pair closed.
        int stage = 0;
        float anchorOffset = 0f;
        bool wasBreaking = false;
        bool stateBytesChecked = false;
        long lastEventId = 0;
        long totalTicks = (long)Math.Round(hours * 3600.0);
        for (long t = 0; t < totalTicks; t++)
        {
            // Keep the two synthetic fleets in contact next to HomeSpawn; the AI must not walk them away.
            fleetA.Position = new WorldVector2(home.X - halfGap, home.Y);
            fleetB.Position = new WorldVector2(home.X + halfGap, home.Y);
            foreach (FleetRecord f in new[] { fleetA, fleetB })
            {
                f.State = FleetState.Patrol;
                f.TargetPosition = null;
                f.TargetStationId = 0;
                f.HuntPlayer = false;
            }
            ctx.PlayerAnchors[0] = new WorldVector2(home.X + anchorOffset, home.Y);

            StrategySim.Tick(state, ctx);
            result.Ticks++;

            for (int e = 0; e < state.Events.Count; e++)
            {
                StrategyEvent ev = state.Events[e];
                if (ev.Id <= lastEventId) continue;
                lastEventId = ev.Id;
                if (ev.Kind == StrategyEventKind.BattlePendingReal) result.PendingEvents++;
                if (ev.Kind == StrategyEventKind.BattleResolved) result.Autobattles++;
            }
            bool breakingNow = state.PendingBreaks.Count > 0;
            if (breakingNow && !wasBreaking) result.Breaks++;
            wasBreaking = breakingNow;
            // After the abstract auto-battle both sides' stale StateBytes (emulated capture marker)
            // must be dropped so a later rematerialization falls back to blueprint + summary.
            // 8.3: unrelated convoys may auto-battle earlier; only the synthetic pair's battle (stage 2)
            // clears the two fleets' snapshots.
            if (result.Autobattles > 0 && stage >= 2 && state.PendingPairs.Count == 0 && !stateBytesChecked)
            {
                stateBytesChecked = true;
                foreach (FleetRecord f in new[] { fleetA, fleetB })
                {
                    foreach (ShipRecord s in f.Ships)
                    {
                        if (s.StateBytes != null || s.StateBytesVersion != 0) result.Invariants = true;
                    }
                }
            }

            // Exercise the real Core planner contour every tick (same shape as the live runtime).
            var plannerRecords = new List<PlannerRecord>(2);
            var pendingKeys = new HashSet<long>();
            for (int i = 0; i < state.PendingPairs.Count; i++)
            {
                if (StrategySim.TryParsePairKey(state.PendingPairs[i], out StrategyRecordKind pka, out int pia, out StrategyRecordKind pkb, out int pib))
                {
                    pendingKeys.Add(MaterializationPlanner.Key(pka, pia));
                    pendingKeys.Add(MaterializationPlanner.Key(pkb, pib));
                }
            }
            var pinnedKeys = new HashSet<long>();
            foreach (FleetRecord f in new[] { fleetA, fleetB })
            {
                long fk = MaterializationPlanner.Key(StrategyRecordKind.Fleet, f.Id);
                plannerRecords.Add(new PlannerRecord
                {
                    Kind = StrategyRecordKind.Fleet,
                    Id = f.Id,
                    Position = f.Position,
                    ShipCount = f.Ships.Count,
                    IsCritical = StrategyRules.IsCritical(f.FactionId),
                    IsPendingPair = pendingKeys.Contains(fk),
                    IsBreaking = StrategySim.IsUnitInPendingBreak(state, RealBattleTracker.UnitKey(StrategyRecordKind.Fleet, f.Id))
                });
                if (StrategySim.IsPinned(f.Ships)) pinnedKeys.Add(fk);
            }
            var anchorList = new List<WorldVector2> { ctx.PlayerAnchors[0] };
            MaterializationPlan plan = MaterializationPlanner.Plan(plannerRecords, pinnedKeys, anchorList, StrategyConstants.RealShipBudget, StrategyConstants.MaterializeRadiusMeters, StrategyConstants.DematerializeRadiusMeters, Array.Empty<long>());
            foreach (PlannerRecord demat in plan.ToDematerialize)
            {
                FleetRecord? f = demat.Id == fleetA.Id ? fleetA : demat.Id == fleetB.Id ? fleetB : null;
                if (f == null || !StrategySim.IsPinned(f.Ships)) continue;
                // Emulate runtime dematerialization: unpin + capture StateBytes marker.
                for (int i = 0; i < f.Ships.Count; i++)
                {
                    f.Ships[i].IsPinned = false;
                    f.Ships[i].StateBytes = "ctr76";
                    f.Ships[i].StateBytesVersion = StrategyConstants.MaxStateBytesVersion;
                }
                result.Dematerializations++;
            }
            foreach (PlannerRecord mat in plan.ToMaterialize)
            {
                FleetRecord? f = mat.Id == fleetA.Id ? fleetA : mat.Id == fleetB.Id ? fleetB : null;
                if (f == null || f.Ships.Count == 0 || StrategySim.IsPinned(f.Ships)) continue;
                // Emulate runtime materialization: pin the abstract ships.
                for (int i = 0; i < f.Ships.Count; i++) f.Ships[i].IsPinned = true;
                result.Materializations++;
            }

            switch (stage)
            {
                case 0:
                    if (state.PendingPairs.Contains(pairKey) && state.PendingBreaks.Count == 0)
                    {
                        stage = 1;
                    }
                    break;
                case 1:
                    anchorOffset = MathF.Min(60_000f, anchorOffset + 2_000f);
                    if (result.Breaks >= 1) stage = 2;
                    break;
                case 2:
                    if (state.PendingPairs.Count == 0 && result.Autobattles >= 1)
                    {
                        // Anchor returns home; synthetic fast-forward of the 1800-tick abstract
                        // battle cooldown so the second near real battle fits the 0.1 h gate.
                        anchorOffset = 0f;
                        fleetA.NextBattleTick = 0;
                        fleetB.NextBattleTick = 0;
                        stage = 3;
                    }
                    break;
                case 3:
                    if (result.Materializations >= 1 && state.PendingPairs.Contains(pairKey))
                    {
                        anchorOffset = 60_000f; // jump 60 km out of the zone in one tick
                        stage = 4;
                    }
                    break;
                case 4:
                    if (result.Breaks >= 2) stage = 5;
                    break;
            }

            if (t % 60 == 0 && state.Tick > 100)
            {
                string copyJson = StrategyHash.CanonicalJson(state);
                StrategyState copy = StrategyHash.Deserialize(copyJson);
                if (StrategyHash.Compute(copy) != StrategyHash.Compute(state)) result.Invariants = true;
            }
            Validate(state, maxR, worldSectorKeys, fieldIds, fieldOres, ref result.Negative, ref result.Nan, ref result.Outside, ref result.Invariants);
            if (result.Negative || result.Nan || result.Outside || result.Invariants) break;
            if (stage == 5 && state.PendingPairs.Count == 0 && state.PendingBreaks.Count == 0) break;
        }
        result.PendingAtEnd = state.PendingPairs.Count;
        result.PendingBreaksAtEnd = state.PendingBreaks != null ? state.PendingBreaks.Count : 0;
        result.Hash = StrategyHash.Compute(state);
        return result;
    }

    private static int RunStage7Loop(double hours, ulong seed, float radius, bool determinism, string? reportPath)
    {
        Stage7Result first = RunStage7Once(hours, seed, radius);
        bool perfSmoke = false; // stage7 loop has no perf sampling/record trimming
        // T79: this is a synthetic contract smoke (RealBattleTracker + StrategySim.ResolveRealBattle on
        // Core records), NOT the live game runtime contour (StrategyRuntime/physical ships); stage 7.
        string line = string.Format(
            CultureInfo.InvariantCulture,
            "STAGE7 hours={0:0.##} ticks={1} realBattles={2} materializations={3} dematerializations={4} pendingEvents={5} pendingEnd={6} playerActions={7} invariants={8} negative={9} nan={10} outside={11} perfSmoke={12} syntheticContract=1 stateHash={13}",
            hours, first.Ticks, first.RealBattles, first.Materializations, first.Dematerializations, first.PendingEvents, first.PendingAtEnd, first.PlayerActions,
            first.Invariants ? 1 : 0, first.Negative ? 1 : 0, first.Nan ? 1 : 0, first.Outside ? 1 : 0, perfSmoke ? 1 : 0, first.Hash);
        Console.WriteLine(line);
        if (determinism)
        {
            Stage7Result second = RunStage7Once(hours, seed, radius);
            bool secondClean = !second.Invariants && !second.Negative && !second.Nan && !second.Outside;
            // T80: compare every counter a successful run reports, not only hash/battles/ticks.
            bool ok = secondClean && second.Hash == first.Hash && second.RealBattles == first.RealBattles && second.Ticks == first.Ticks
                && second.PendingAtEnd == first.PendingAtEnd && second.PlayerActions == first.PlayerActions
                && second.PendingEvents == first.PendingEvents
                && second.Materializations == first.Materializations
                && second.Dematerializations == first.Dematerializations;
            Console.WriteLine("DETERMINISM " + (ok ? "ok" : "FAIL") + " hash1=" + first.Hash + " hash2=" + second.Hash);
            if (!ok) return 3;
        }
        bool failed = first.Invariants || first.Negative || first.Nan || first.Outside || first.RealBattles < 1;
        if (!string.IsNullOrEmpty(reportPath))
        {
            var report = new Dictionary<string, object?>
            {
                ["stage7Loop"] = true,
                ["syntheticContract"] = true,
                ["hours"] = hours,
                ["ticks"] = first.Ticks,
                ["realBattles"] = first.RealBattles,
                ["materializations"] = first.Materializations,
                ["dematerializations"] = first.Dematerializations,
                ["pendingEvents"] = first.PendingEvents,
                ["pendingEnd"] = first.PendingAtEnd,
                ["playerActions"] = first.PlayerActions,
                ["invariants"] = first.Invariants,
                ["stateHash"] = first.Hash,
                ["perfSmoke"] = perfSmoke
            };
            string? dir = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        return failed ? 1 : 0;
    }

    private static Stage7Result RunStage7Once(double hours, ulong seed, float radius)
    {
        WorldModel world = WorldGenerator.Generate(seed, radius);
        StrategyState state = StrategyInitializer.Create(seed, radius, world);
        // Synthetic stage-7 scenario on HomeSpawn: two hostile materialized fleets in contact.
        FleetRecord? fleetA = state.Fleets.FirstOrDefault(f => f.FactionId == FactionModel.CoalitionA && f.Ships.Count > 0);
        FleetRecord? fleetB = state.Fleets.FirstOrDefault(f => f.FactionId == FactionModel.CoalitionB && f.Ships.Count > 0);
        if (fleetA == null || fleetB == null)
        {
            throw new InvalidOperationException("Initial strategy state has no fleets for both coalitions");
        }
        WorldVector2 home = world.HomeSpawn;
        fleetA.Position = new WorldVector2(home.X - 2500f, home.Y);
        fleetA.State = FleetState.Patrol;
        fleetA.TargetPosition = null;
        fleetA.TargetStationId = 0;
        fleetA.HuntPlayer = false;
        fleetB.Position = new WorldVector2(home.X + 2500f, home.Y);
        fleetB.State = FleetState.Patrol;
        fleetB.TargetPosition = null;
        fleetB.TargetStationId = 0;
        fleetB.HuntPlayer = false;
        int materializations = 0;
        for (int i = 0; i < fleetA.Ships.Count; i++) { fleetA.Ships[i].IsPinned = true; materializations++; }
        for (int i = 0; i < fleetB.Ships.Count; i++) { fleetB.Ships[i].IsPinned = true; materializations++; }
        state.Fleets = new List<FleetRecord> { fleetA, fleetB }.OrderBy(f => f.Id).ToList();
        // Make sure pending pairs referencing removed fleets don't fail validation.
        var fleetIds = new HashSet<int>(state.Fleets.Select(f => f.Id));
        state.PendingPairs = state.PendingPairs.Where(p =>
        {
            int c = p.IndexOf(':');
            if (c <= 1) return false;
            string l = p.Substring(0, c);
            string r = p.Substring(c + 1);
            return (l[0] == 'F' && fleetIds.Contains(int.Parse(l.Substring(1), CultureInfo.InvariantCulture)))
                && (r[0] == 'F' && fleetIds.Contains(int.Parse(r.Substring(1), CultureInfo.InvariantCulture)));
        }).ToList();

        var tracker = new RealBattleTracker();
        var ctx = new StrategyTickContext { World = world };
        ctx.PlayerAnchors.Add(home);
        ctx.PlayerAssets.Add(new PlayerAssetInfo { Position = home, Power = 12f });

        float maxR = radius * StrategyInitializer.MaxPositionFraction + 1f;
        var worldSectorKeys = new HashSet<long>();
        for (int i = 0; i < world.Sectors.Count; i++) worldSectorKeys.Add(((long)world.Sectors[i].Q << 32) ^ (uint)world.Sectors[i].R);
        var fieldIds = new HashSet<int>();
        Dictionary<int, string> fieldOres = FieldOres(world);
        for (int i = 0; i < world.AsteroidFields.Count; i++) fieldIds.Add(world.AsteroidFields[i].Id);

        var result = new Stage7Result { Materializations = materializations };
        long lastEventId = 0;
        long totalTicks = (long)Math.Round(hours * 3600.0);
        int pendingTicks = 0;
        bool battleDone = false;
        string? lastPendingPair = null;
        string? engagedLoserKey = null;
        long playerActionsBefore = state.Events.Count(e => e.Kind == StrategyEventKind.PlayerAction);
        for (long t = 0; t < totalTicks; t++)
        {
            StrategySim.Tick(state, ctx);
            result.Ticks++;
            // I5 major3: exercise the real planner contour every tick (both synthetic units pinned,
            // pending pairs marked IsPendingPair); counts come from actual plan output.
            var plannerRecords = new List<PlannerRecord>();
            var pendingKeys = new HashSet<long>();
            for (int i = 0; i < state.PendingPairs.Count; i++)
            {
                if (StrategySim.TryParsePairKey(state.PendingPairs[i], out StrategyRecordKind pka, out int pia, out StrategyRecordKind pkb, out int pib))
                {
                    pendingKeys.Add(MaterializationPlanner.Key(pka, pia));
                    pendingKeys.Add(MaterializationPlanner.Key(pkb, pib));
                }
            }
            var pinnedKeys = new HashSet<long>();
            for (int i = 0; i < state.Fleets.Count; i++)
            {
                FleetRecord f = state.Fleets[i];
                long fk = MaterializationPlanner.Key(StrategyRecordKind.Fleet, f.Id);
                plannerRecords.Add(new PlannerRecord
                {
                    Kind = StrategyRecordKind.Fleet,
                    Id = f.Id,
                    Position = f.Position,
                    ShipCount = f.Ships.Count,
                    IsCritical = StrategyRules.IsCritical(f.FactionId),
                    IsPendingPair = pendingKeys.Contains(fk)
                });
                if (StrategySim.IsPinned(f.Ships)) pinnedKeys.Add(fk);
            }
            MaterializationPlan plan = MaterializationPlanner.Plan(plannerRecords, pinnedKeys, new List<WorldVector2> { home }, StrategyConstants.RealShipBudget, StrategyConstants.MaterializeRadiusMeters, StrategyConstants.DematerializeRadiusMeters, Array.Empty<long>());
            result.Materializations += plan.ToMaterialize.Sum(r => r.ShipCount);
            result.Dematerializations += plan.ToDematerialize.Count;
            // Sync real battles: both synthetic units are materialized (pinned).
            var materialized = new List<string>();
            for (int i = 0; i < state.Fleets.Count; i++)
            {
                if (StrategySim.IsPinned(state.Fleets[i].Ships)) materialized.Add(RealBattleTracker.UnitKey(StrategyRecordKind.Fleet, state.Fleets[i].Id));
            }
            Func<string, float> strengthOf = key => Stage7Strength(state, key);
            Func<string, int> factionOf = key => Stage7Faction(state, key);
            foreach (RealBattleResolution r in tracker.Sync(state, materialized, strengthOf, factionOf))
            {
                if (StrategySim.ResolveRealBattle(state, world, r.KindA, r.IdA, r.KindB, r.IdB, r.WinnerFaction, state.Tick, r.LostA, r.LostB))
                {
                    result.RealBattles++;
                    battleDone = true;
                }
                else
                {
                    // T59: a rejected resolution is a contract failure, never a silent success.
                    Console.Error.WriteLine("STAGE7 resolve rejected pair=" + r.PairKey + " tick=" + state.Tick.ToString(CultureInfo.InvariantCulture));
                    result.Invariants = true;
                }
            }
            if (state.PendingPairs.Count > 0)
            {
                string pair = state.PendingPairs[0];
                if (pair != lastPendingPair)
                {
                    lastPendingPair = pair;
                    pendingTicks = 0;
                }
                pendingTicks++;
                if (!battleDone && engagedLoserKey == null && pendingTicks >= 5)
                {
                    var weakened = ChooseWeakerUnit(state, strengthOf);
                    if (weakened.Kind != null)
                    {
                        engagedLoserKey = RealBattleTracker.UnitKey(weakened.Kind.Value, weakened.Id);
                    }
                }
                if (!battleDone && engagedLoserKey != null)
                {
                    // Lose one ship per tick from the weaker side; the last loss wipes the unit,
                    // tracker closes the battle and ResolveRealBattle runs BEFORE NotifyShipsLost.
                    List<ShipRecord>? loserShips = ParseStage7Ships(state, engagedLoserKey);
                    if (loserShips != null && loserShips.Count > 0)
                    {
                        ShipRecord lost = loserShips[loserShips.Count - 1];
                        var loss = new ShipLoss(lost.Id, lost.Position);
                        tracker.RecordLoss(engagedLoserKey, 1);
                        if (loserShips.Count == 1)
                        {
                            var res = tracker.CloseForWipedUnits(new[] { engagedLoserKey }, strengthOf);
                            if (res.Count > 0)
                            {
                                RealBattleResolution r = res[0];
                                if (StrategySim.ResolveRealBattle(state, world, r.KindA, r.IdA, r.KindB, r.IdB, r.WinnerFaction, state.Tick, r.LostA, r.LostB))
                                {
                                    result.RealBattles++;
                                    battleDone = true;
                                    engagedLoserKey = null;
                                }
                                else
                                {
                                    // T59: wiped unit closed but resolution rejected -> stop as a failure.
                                    Console.Error.WriteLine("STAGE7 resolve rejected pair=" + r.PairKey + " tick=" + state.Tick.ToString(CultureInfo.InvariantCulture));
                                    result.Invariants = true;
                                }
                            }
                        }
                        StrategySim.NotifyShipsLost(state, new[] { loss }, state.Tick);
                    }
                }
            }
            for (int e = 0; e < state.Events.Count; e++)
            {
                StrategyEvent ev = state.Events[e];
                if (ev.Id <= lastEventId) continue;
                lastEventId = ev.Id;
                if (ev.Kind == StrategyEventKind.BattlePendingReal) result.PendingEvents++;
            }
            if (t % 60 == 0 && state.Tick > 100)
            {
                // Roundtrip hash check on a copy (never replaces the live state).
                string copyJson = StrategyHash.CanonicalJson(state);
                StrategyState copy = StrategyHash.Deserialize(copyJson);
                if (StrategyHash.Compute(copy) != StrategyHash.Compute(state)) result.Invariants = true;
            }
            Validate(state, maxR, worldSectorKeys, fieldIds, fieldOres, ref result.Negative, ref result.Nan, ref result.Outside, ref result.Invariants);
            if (result.Negative || result.Nan || result.Outside || result.Invariants) break;
        }
        result.PlayerActions = state.Events.Count(e => e.Kind == StrategyEventKind.PlayerAction) - playerActionsBefore;
        result.PendingAtEnd = state.PendingPairs.Count;
        result.Hash = StrategyHash.Compute(state);
        return result;
    }

    private static float Stage7Strength(StrategyState state, string unitKey)
    {
        if (unitKey.Length < 2 || !int.TryParse(unitKey.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) return 0f;
        if (unitKey[0] == 'F')
        {
            FleetRecord? f = state.Fleets.FirstOrDefault(x => x.Id == id);
            return f == null ? 0f : AutoBattle.RawStrength(f.Ships);
        }
        ConvoyRecord? c = state.Convoys.FirstOrDefault(x => x.Id == id);
        return c == null ? 0f : AutoBattle.RawStrength(c.Ships);
    }

    private static int Stage7Faction(StrategyState state, string unitKey)
    {
        if (unitKey.Length < 2 || !int.TryParse(unitKey.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) return -1;
        if (unitKey[0] == 'F')
        {
            FleetRecord? f = state.Fleets.FirstOrDefault(x => x.Id == id);
            return f == null ? -1 : f.FactionId;
        }
        ConvoyRecord? c = state.Convoys.FirstOrDefault(x => x.Id == id);
        return c == null ? -1 : c.FactionId;
    }

    private static (StrategyRecordKind? Kind, int Id, List<ShipRecord>? Ships) ChooseWeakerUnit(StrategyState state, Func<string, float> strengthOf)
    {
        if (state.PendingPairs.Count == 0) return (null, 0, null);
        if (!StrategySim.TryParsePairKey(state.PendingPairs[0], out StrategyRecordKind ka, out int ia, out StrategyRecordKind kb, out int ib)) return (null, 0, null);
        string keyA = RealBattleTracker.UnitKey(ka, ia);
        string keyB = RealBattleTracker.UnitKey(kb, ib);
        float sa = strengthOf(keyA);
        float sb = strengthOf(keyB);
        return sa <= sb ? (ka, ia, Stage7Ships(state, ka, ia)) : (kb, ib, Stage7Ships(state, kb, ib));
    }

    private static List<ShipRecord>? ParseStage7Ships(StrategyState state, string unitKey)
    {
        if (unitKey.Length < 2 || !int.TryParse(unitKey.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) return null;
        if (unitKey[0] == 'F') return state.Fleets.FirstOrDefault(x => x.Id == id)?.Ships;
        if (unitKey[0] == 'C') return state.Convoys.FirstOrDefault(x => x.Id == id)?.Ships;
        return null;
    }

    private static List<ShipRecord>? Stage7Ships(StrategyState state, StrategyRecordKind kind, int id)
    {
        if (kind == StrategyRecordKind.Fleet) return state.Fleets.FirstOrDefault(x => x.Id == id)?.Ships;
        if (kind == StrategyRecordKind.Convoy) return state.Convoys.FirstOrDefault(x => x.Id == id)?.Ships;
        return null;
    }

    private static int CountFactionConvoys(StrategyState state, int faction)
    {
        int n = 0;
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            ConvoyRecord c = state.Convoys[i];
            // 8.4: player company convoys are excluded from the NPC convoy counts per coalition.
            if (c != null && c.FactionId == faction && !c.IsPlayerCompany) n++;
        }
        return n;
    }

    private static SortedDictionary<string, float> CargoTransportedByResource(StrategyState state)
    {
        var result = new SortedDictionary<string, float>(StringComparer.Ordinal);
        foreach (string id in ResourceCatalog.Ids)
        {
            float transported = 0f;
            if (state.Economy?.Stats != null && state.Economy.Stats.TryGetValue(id, out ResourceFlow? flow) && flow != null && float.IsFinite(flow.Transported))
            {
                transported = flow.Transported;
            }
            result[id] = transported;
        }
        return result;
    }

    private static bool IsUnitProb(float v)
    {
        return float.IsFinite(v) && v >= 0f && v <= 1f;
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

    private static Dictionary<int, string> FieldOres(WorldModel world)
    {
        var ores = new Dictionary<int, string>();
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[i];
            if (field != null) ores[field.Id] = DepositRules.OreForField(field);
        }
        return ores;
    }

    private static void Validate(StrategyState state, float maxR, HashSet<long> worldSectorKeys, HashSet<int> fieldIds, Dictionary<int, string> fieldOres, ref bool negative, ref bool nan, ref bool outside, ref bool invariants)
    {
        if (state.Tick < 0) invariants = true;
        int maxFleetId = 0;
        int pirateRaids = 0;
        int maxConvoyId = 0;
        int maxStationId = 0;
        int maxShipId = 0;
        int prevFleetId = int.MinValue;
        var fleetIds = state.PendingPairs.Count > 0 ? new HashSet<int>() : null;
        var convoyIds = state.PendingPairs.Count > 0 ? new HashSet<int>() : null;
        var stationRefs = new HashSet<int>();
        var livingStationIds = new HashSet<int>();
        for (int i = 0; i < state.Stations.Count; i++)
        {
            stationRefs.Add(state.Stations[i].Id);
            if (state.Stations[i].DestroyedAtTick <= 0 && state.Stations[i].Health > 0f) livingStationIds.Add(state.Stations[i].Id);
        }
        var shipIds = new HashSet<int>();
        foreach (FleetRecord fleet in state.Fleets)
        {
            if (fleet.Id <= prevFleetId || fleet.Ships.Count == 0 || fleet.NextBattleTick < 0) invariants = true;
            prevFleetId = fleet.Id;
            if (fleet.Id > maxFleetId) maxFleetId = fleet.Id;
            fleetIds?.Add(fleet.Id);
            if (fleet.TargetStationId < 0 || fleet.LastOrderTick < 0 || fleet.StateTicks < 0 || fleet.RetreatTicks < 0 || fleet.LastResupplyEventTick < 0 || fleet.ConvoyResponseUntilTick < 0) invariants = true;
            if (fleet.TargetStationId > 0 && !stationRefs.Contains(fleet.TargetStationId)) invariants = true;
            if (!stationRefs.Contains(fleet.HomeStationId)) invariants = true;
            if (!Enum.IsDefined(typeof(FleetKind), fleet.Kind) || !Enum.IsDefined(typeof(FleetState), fleet.State)) invariants = true;
            if (!FactionModel.IsKnown(fleet.FactionId)) invariants = true;
            if (float.IsNaN(fleet.PatrolCenter.X) || float.IsNaN(fleet.PatrolCenter.Y) || fleet.PatrolCenter.Length > maxR) outside = true;
            if (float.IsNaN(fleet.Position.X) || float.IsNaN(fleet.Position.Y) || fleet.Position.Length > maxR) outside = true;
            if (fleet.TargetPosition.HasValue)
            {
                WorldVector2 t = fleet.TargetPosition.Value;
                if (float.IsNaN(t.X) || float.IsNaN(t.Y) || t.Length > maxR) outside = true;
            }
            // 7.5.1: pirate raid fleets (Kind=Pirate; converted capitulation fleets keep their original
            // Kind) stay within the cap and pirate faction. Spawn placement (field/giant/sun/station gap)
            // is checked by Stage75Tests and PirateRespawnRules tests at the moment of creation.
            if (fleet.Kind == FleetKind.Pirate)
            {
                pirateRaids++;
                if (fleet.FactionId != FactionModel.Pirates) invariants = true;
            }
            int prevShipId = int.MinValue;
            foreach (ShipRecord ship in fleet.Ships)
            {
                if (ship.Id <= prevShipId) invariants = true;
                prevShipId = ship.Id;
                if (!shipIds.Add(ship.Id)) invariants = true;
                if (ship.Id > maxShipId) maxShipId = ship.Id;
                CheckShip(ship, maxR, ref negative, ref nan, ref outside, ref invariants);
            }
        }
        // 8.4: player company wallet/counters/loss totals mirror GlobalWarStateRules.ValidateCompany.
        CompanyState? company = state.Company;
        if (company == null) invariants = true;
        else
        {
            if (company.Money < 0 || company.ConvoysSent < 0 || company.ConvoysArrived < 0 || company.ConvoysLost < 0
                || company.ConvoysRobbed < 0 || company.ShipsLost < 0) invariants = true;
            if (company.SuperEnginesOwned < 0 || company.SuperEnginesBought < 0 || company.SuperEnginesSold < 0
                || company.SuperEngineConvoysSent < 0) invariants = true;
            CheckValue(company.Income, ref negative, ref nan);
            CheckValue(company.Expenses, ref negative, ref nan);
            CheckValue(company.CargoLostUnits, ref negative, ref nan);
            CheckValue(company.CargoLostValue, ref negative, ref nan);
            CheckValue(company.ShipLostValue, ref negative, ref nan);
            CheckValue(company.SuperEngineSpend, ref negative, ref nan);
            // 8.5: owned parts must equal bought minus sold minus parts spent on convoys.
            if (company.SuperEnginesOwned != company.SuperEnginesBought - company.SuperEnginesSold - company.SuperEngineConvoysSent) invariants = true;
        }
        int prevConvoyId = int.MinValue;
        foreach (ConvoyRecord convoy in state.Convoys)
        {
            if (convoy.Id <= prevConvoyId || convoy.Ships.Count == 0 || convoy.NextBattleTick < 0) invariants = true;
            if (convoy.IsPlayerCompany)
            {
                if (convoy.FactionId != FactionModel.CoalitionA || convoy.Kind != ConvoyKind.Trade) invariants = true;
                foreach (ShipRecord companyShip in convoy.Ships) if (companyShip.FactionId != FactionModel.CoalitionA) invariants = true;
            }
            prevConvoyId = convoy.Id;
            if (convoy.Id > maxConvoyId) maxConvoyId = convoy.Id;
            convoyIds?.Add(convoy.Id);
            if (convoy.StateTicks < 0 || convoy.NextBattleTick < 0) invariants = true;
            if (convoy.TripStartTick < 0 || convoy.TripStartTick > state.Tick) invariants = true;
            if (!stationRefs.Contains(convoy.FromStationId) || !stationRefs.Contains(convoy.ToStationId)) invariants = true;
            if (!Enum.IsDefined(typeof(ConvoyKind), convoy.Kind) || !Enum.IsDefined(typeof(ConvoyState), convoy.State)) invariants = true;
            if (convoy.Kind == ConvoyKind.Mining && !fieldIds.Contains(convoy.FieldId)) invariants = true;
            if (!FactionModel.IsKnown(convoy.FactionId)) invariants = true;
            if (float.IsNaN(convoy.Position.X) || float.IsNaN(convoy.Position.Y) || convoy.Position.Length > maxR) outside = true;
            foreach (string key in convoy.Cargo.Keys) if (!ResourceCatalog.IsKnown(key)) invariants = true;
            foreach (float v in convoy.Cargo.Values) CheckValue(v, ref negative, ref nan);
            // 8.3 convoy route/Q81 validation (mirror of GlobalWarStateRules.ValidateStrategy).
            if (convoy.Route == null) invariants = true;
            else
            {
                int maxHops = state.Tuning != null ? Math.Max(1, state.Tuning.ConvoyMaxRouteHops) : 2;
                if (convoy.Route.Count > maxHops) invariants = true;
                if (convoy.Route.Count == 0)
                {
                    if (convoy.RouteIndex != 0) invariants = true;
                }
                else
                {
                    if (convoy.RouteIndex < 0 || convoy.RouteIndex >= convoy.Route.Count) invariants = true;
                    if (convoy.Route[convoy.Route.Count - 1] != convoy.ToStationId) invariants = true;
                    var seenRoute = new HashSet<int>();
                    foreach (int rid in convoy.Route)
                    {
                        if (!stationRefs.Contains(rid) || !seenRoute.Add(rid)) invariants = true;
                    }
                }
            }
            if (convoy.NextRouteCheckTick < 0 || convoy.AbortedToUntilTick < 0) invariants = true;
            if (convoy.LastAbortedToStationId != 0 && !stationRefs.Contains(convoy.LastAbortedToStationId)) invariants = true;
            if (float.IsNaN(convoy.TripCost) || float.IsInfinity(convoy.TripCost) || convoy.TripCost < 0f) invariants = true;
            if (convoy.Aborted && convoy.State != ConvoyState.Returning) invariants = true;
            // 8.5 (G1/F2/S12): the super-engine flag is allowed only on coalition/company convoys.
            if (convoy.HasSuperEngine && !convoy.IsPlayerCompany && convoy.FactionId != FactionModel.CoalitionA && convoy.FactionId != FactionModel.CoalitionB) invariants = true;
            int prevShipId = int.MinValue;
            foreach (ShipRecord ship in convoy.Ships)
            {
                if (ship.Id <= prevShipId) invariants = true;
                prevShipId = ship.Id;
                if (!shipIds.Add(ship.Id)) invariants = true;
                if (ship.Id > maxShipId) maxShipId = ship.Id;
                CheckShip(ship, maxR, ref negative, ref nan, ref outside, ref invariants);
            }
        }
        int prevStationId = int.MinValue;
        foreach (StationRecord station in state.Stations)
        {
            if (station.Id <= prevStationId) invariants = true;
            prevStationId = station.Id;
            if (station.Id > maxStationId) maxStationId = station.Id;
            CheckValue(station.Health, ref negative, ref nan);
            if (station.Health > 1f) invariants = true;
            if (float.IsNaN(station.Defense) || float.IsInfinity(station.Defense) || station.Defense <= 0f) invariants = true;
            if (!Enum.IsDefined(typeof(StrategicPointKind), station.Kind)) invariants = true;
            if (float.IsNaN(station.RadiusMeters) || float.IsInfinity(station.RadiusMeters) || station.RadiusMeters <= 0f) invariants = true;
            if (station.LastProductionTick < 0) invariants = true;
            if (station.DestroyedAtTick < 0 || station.DestroyedAtTick > state.Tick || (station.DestroyedAtTick > 0 && station.Health > 0f)) invariants = true;
            if (!FactionModel.IsKnown(station.FactionId)) invariants = true;
            if (float.IsNaN(station.Position.X) || float.IsNaN(station.Position.Y) || station.Position.Length > maxR) outside = true;
            foreach (float v in station.Inventory.Values) CheckValue(v, ref negative, ref nan);
        }
        if (state.NextFleetId <= maxFleetId || state.NextConvoyId <= maxConvoyId || state.NextStationId <= maxStationId || state.NextShipId <= maxShipId)
        {
            invariants = true;
        }
        if (pirateRaids > StrategyInitializer.PirateFleets) invariants = true;
        if (state.Events.Count > StrategyConstants.EventCapacity) invariants = true;
        long prevEventId = 0;
        long maxEventId = 0;
        for (int i = 0; i < state.Events.Count; i++)
        {
            StrategyEvent ev = state.Events[i];
            if (ev.Id <= prevEventId || ev.Tick < 0 || ev.Tick > state.Tick) invariants = true;
            if (ev.Summary == null || !Enum.IsDefined(typeof(StrategyEventKind), ev.Kind)) invariants = true;
            if (ev.FactionA != -1 && !FactionModel.IsKnown(ev.FactionA)) invariants = true;
            if (ev.FactionB != -1 && !FactionModel.IsKnown(ev.FactionB)) invariants = true;
            prevEventId = ev.Id;
            if (ev.Id > maxEventId) maxEventId = ev.Id;
        }
        if (state.LastEventId != maxEventId) invariants = true;

        // Stage 6 invariants: control/owner consistency, reputation bounds, war/news, tuning.
        if (state.Tuning == null || state.War == null || state.War.Stats == null || state.War.News == null || state.Factions == null || state.Factions.Reputation == null)
        {
            invariants = true;
        }
        else
        {
            StrategyTuning tuning = state.Tuning;
            // 8.3 convoy tuning mirror (ranges only; defaults come from STJ/NormalizeStage8).
            if (tuning.ConvoyMinPerFaction < 0 || tuning.ConvoyMinMiningPerFaction < 0 || tuning.ConvoyMaxOrdersPerFaction < 1 || tuning.ConvoyOrderIntervalTicks <= 0 || tuning.ConvoyOrderTicks <= 0) invariants = true;
            if (tuning.ConvoyMinTransports < 1 || tuning.ConvoyMaxTransports < tuning.ConvoyMinTransports || tuning.ConvoyMaxTransports > 8 || tuning.ConvoyMinEscorts < 1 || tuning.ConvoyMaxEscorts < tuning.ConvoyMinEscorts || tuning.ConvoyMaxEscorts > 8) invariants = true;
            if (tuning.ConvoyMaxRouteHops < 1 || tuning.ConvoyMaxRouteHops > 4 || tuning.RouteThreatMemoryTicks < 0 || tuning.RouteCheckIntervalTicks <= 0 || tuning.RouteThreatRadiusMeters <= 0f || !float.IsFinite(tuning.RouteThreatRadiusMeters)) invariants = true;
            if (tuning.PirateRegionRadiusMeters <= 0f || !float.IsFinite(tuning.PirateRegionRadiusMeters) || tuning.ConvoyDistressRadiusMeters <= 0f || !float.IsFinite(tuning.ConvoyDistressRadiusMeters)) invariants = true;
            if (!IsUnitProb(tuning.PirateRaidChanceInPirateRegion) || !IsUnitProb(tuning.PirateRaidChanceElsewhere) || !IsUnitProb(tuning.PirateRaidCargoLossFraction) || !IsUnitProb(tuning.PirateBattleRobberyChanceWin) || !IsUnitProb(tuning.PirateBattleRobberyChanceLose) || !IsUnitProb(tuning.ConvoyRaidShipLossChance)) invariants = true;
            if (tuning.ConvoyRespondersMax < 0 || tuning.ConvoyResponseHoldTicks < 0 || tuning.ConvoyFuelPerShipPerTrip < 0f || !float.IsFinite(tuning.ConvoyFuelPerShipPerTrip) || tuning.ConvoySuppliesPerShipPerTrip < 0f || !float.IsFinite(tuning.ConvoySuppliesPerShipPerTrip)) invariants = true;
            // 8.4 company tuning mirror (GlobalWarStateRules.ValidateTuning).
            if (tuning.CompanyStartMoney < 0 || tuning.CompanyTripExpensePerShip < 0f || !float.IsFinite(tuning.CompanyTripExpensePerShip) || tuning.CompanyAutoConvoyTarget < 0 || tuning.CompanyAutoConvoyTarget > 64 || tuning.CompanyAutoIntervalTicks < 1 || tuning.CompanyDockRadiusMeters <= 0f || !float.IsFinite(tuning.CompanyDockRadiusMeters)) invariants = true;
            // 8.5 market/super-engine tuning mirror.
            if (tuning.MarketMidPhaseTick < 0 || tuning.MarketLatePhaseTick < tuning.MarketMidPhaseTick) invariants = true;
            if (!float.IsFinite(tuning.SuperEngineBasePrice) || tuning.SuperEngineBasePrice < 1f || tuning.SuperEngineBasePrice > 10_000_000f) invariants = true;
            if (!float.IsFinite(tuning.SuperEngineSellFraction) || tuning.SuperEngineSellFraction < 0f || tuning.SuperEngineSellFraction > 1f) invariants = true;
            if (!float.IsFinite(tuning.SuperEngineReputationThreshold) || tuning.SuperEngineReputationThreshold < FactionModel.ReputationMin || tuning.SuperEngineReputationThreshold > FactionModel.ReputationMax) invariants = true;
            if (tuning.MarketMaxPurchase < 1 || tuning.MarketMaxPurchase > 100) invariants = true;
            if (!float.IsFinite(tuning.ConvoySuperEngineSpeedMultiplier) || tuning.ConvoySuperEngineSpeedMultiplier < 1f || tuning.ConvoySuperEngineSpeedMultiplier > 10f) invariants = true;
            if (!float.IsFinite(tuning.ConvoySuperEngineSupplyMultiplier) || tuning.ConvoySuperEngineSupplyMultiplier < 1f || tuning.ConvoySuperEngineSupplyMultiplier > 10f) invariants = true;
            if (!IsUnitProb(tuning.NpcConvoySuperEngineChanceMid) || !IsUnitProb(tuning.NpcConvoySuperEngineChanceLate)) invariants = true;
            if (state.War.Stats.MaxFullControlTicks > tuning.FullControlResettleTicks) invariants = true;
            if (state.War.WinnerFactionId != -1 && state.War.WinnerFactionId != 0 && state.War.WinnerFactionId != 1) invariants = true;
            if (state.War.CapitulatedTick < 0 || state.War.LastBattleTick < 0 || state.War.LastNewsId < 0) invariants = true;
            if (state.War.ControlBelowTicksA < 0 || state.War.ControlBelowTicksB < 0 || state.War.MotherShipsLostA < 0 || state.War.MotherShipsLostB < 0) invariants = true;
            if (state.War.WinnerFactionId != -1 && state.War.CapitulatedTick < tuning.MinCapitulationTick) invariants = true;
            if (state.War.WinnerFactionId != -1 && state.War.Stats.Capitulations != 1) invariants = true;
            if (state.War.WinnerFactionId == -1 && state.War.Stats.Capitulations != 0) invariants = true;
            WarStats ws = state.War.Stats;
            if (ws.Battles < 0 || ws.StationsDestroyed < 0 || ws.StationsBuilt < 0 || ws.StationsCaptured < 0 || ws.SectorCaptures < 0 || ws.SectorResettles < 0 || ws.PlayerThreatDispatches < 0 || ws.MotherShipsLost < 0 || ws.Capitulations < 0) invariants = true;
            if (state.War.News.Count > WarState.NewsCapacity) invariants = true;
            long prevNewsId = 0;
            long maxNewsId = 0;
            for (int i = 0; i < state.War.News.Count; i++)
            {
                WarNews news = state.War.News[i];
                if (news == null || news.Id <= prevNewsId || news.Tick < 0) { invariants = true; continue; }
                prevNewsId = news.Id;
                if (news.Id > maxNewsId) maxNewsId = news.Id;
            }
            if (state.War.LastNewsId < maxNewsId) invariants = true;
            foreach (KeyValuePair<int, float> kv in state.Factions.Reputation)
            {
                if (!FactionModel.IsKnown(kv.Key) || float.IsNaN(kv.Value) || float.IsInfinity(kv.Value) || kv.Value < FactionModel.ReputationMin || kv.Value > FactionModel.ReputationMax) invariants = true;
            }
            for (int f = 0; f <= 5; f++)
            {
                if (!state.Factions.Reputation.ContainsKey(f)) invariants = true;
            }
            var sectorKeys = new HashSet<long>();
            for (int i = 0; i < state.Sectors.Count; i++)
            {
                SectorState sector = state.Sectors[i];
                if (float.IsNaN(sector.ControlA) || float.IsNaN(sector.ControlB) || sector.ControlA < 0f || sector.ControlA > 100f || sector.ControlB < 0f || sector.ControlB > 100f || sector.ControlA + sector.ControlB > 100.5f) invariants = true;
                if (sector.FullControlTicks < 0 || sector.OwnerSinceTick < 0 || sector.LastBattleTick < 0) invariants = true;
                // T45: sector owner may only be neutral or a coalition and must always match ComputeOwner
                // (same rule as GlobalWarStateRules.ValidateStrategy).
                if (sector.OwnerFactionId != FactionModel.Neutral && sector.OwnerFactionId != FactionModel.CoalitionA && sector.OwnerFactionId != FactionModel.CoalitionB) invariants = true;
                else if (!float.IsNaN(sector.ControlA) && !float.IsNaN(sector.ControlB) && TerritoryState.ComputeOwner(sector, tuning.OwnerControlThreshold) != sector.OwnerFactionId) invariants = true;
                long key = ((long)sector.Q << 32) ^ (uint)sector.R;
                if (!sectorKeys.Add(key) || !worldSectorKeys.Contains(key)) invariants = true;
                if (i > 0)
                {
                    SectorState prev = state.Sectors[i - 1];
                    int cmp = prev.Q != sector.Q ? prev.Q.CompareTo(sector.Q) : prev.R.CompareTo(sector.R);
                    if (cmp >= 0) invariants = true;
                }
            }
            if (sectorKeys.Count != worldSectorKeys.Count) invariants = true;
        }
        var pendingSet = new HashSet<string>(StringComparer.Ordinal);
        string? prevPair = null;
        for (int i = 0; i < state.PendingPairs.Count; i++)
        {
            string pair = state.PendingPairs[i] ?? "";
            if (prevPair != null && string.CompareOrdinal(prevPair, pair) >= 0) invariants = true;
            prevPair = pair;
            pendingSet.Add(pair);
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) { invariants = true; continue; }
            string left = pair.Substring(0, colon);
            string right = pair.Substring(colon + 1);
            if (string.CompareOrdinal(left, right) >= 0) invariants = true;
            if (!PendingUnitExists(left, fleetIds, convoyIds, livingStationIds) || !PendingUnitExists(right, fleetIds, convoyIds, livingStationIds)) invariants = true;
        }
        // 7.6: pending grace/break bookkeeping must reference existing pending pairs, stay sorted and disjoint.
        string? prevGrace = null;
        for (int i = 0; i < state.PendingGrace.Count; i++)
        {
            PendingGraceEntry? grace = state.PendingGrace[i];
            if (grace == null || string.IsNullOrEmpty(grace.Pair) || !pendingSet.Contains(grace.Pair)
                || grace.Ticks <= 0 || grace.Ticks >= StrategyConstants.PendingBreakGraceTicks)
            {
                invariants = true;
                continue;
            }
            if (prevGrace != null && string.CompareOrdinal(prevGrace, grace.Pair) >= 0) invariants = true;
            prevGrace = grace.Pair;
        }
        string? prevBreak = null;
        for (int i = 0; i < state.PendingBreaks.Count; i++)
        {
            string broken = state.PendingBreaks[i] ?? "";
            if (broken.Length == 0 || !pendingSet.Contains(broken))
            {
                invariants = true;
                continue;
            }
            if (prevBreak != null && string.CompareOrdinal(prevBreak, broken) >= 0) invariants = true;
            prevBreak = broken;
            for (int g = 0; g < state.PendingGrace.Count; g++)
            {
                if (state.PendingGrace[g] != null && state.PendingGrace[g].Pair == broken) invariants = true;
            }
        }
        ValidateEconomy(state, fieldIds, fieldOres, stationRefs, maxR, ref outside, ref invariants);
    }

    /// <summary>8.1 (schema v6): harness mirror of GlobalWarStateRules.ValidateEconomy.</summary>
    private static void ValidateEconomy(StrategyState state, HashSet<int> fieldIds, Dictionary<int, string> fieldOres, HashSet<int> stationRefs, float maxR, ref bool outside, ref bool invariants)
    {
        EconomyState? economy = state.Economy;
        if (economy == null || economy.Deposits == null || economy.ShipOrders == null)
        {
            invariants = true;
            return;
        }
        int prevFieldId = int.MinValue;
        var seenFields = new HashSet<int>();
        foreach (DepositState deposit in economy.Deposits)
        {
            if (deposit == null)
            {
                invariants = true;
                continue;
            }
            if (deposit.FieldId <= prevFieldId) invariants = true;
            prevFieldId = deposit.FieldId;
            if (!seenFields.Add(deposit.FieldId) || !fieldIds.Contains(deposit.FieldId)) invariants = true;
            if (!DepositRules.IsValidOre(deposit.Ore)) invariants = true;
            else if (fieldOres.TryGetValue(deposit.FieldId, out string? expectedOre) && !string.Equals(deposit.Ore, expectedOre, StringComparison.Ordinal)) invariants = true;
            if (float.IsNaN(deposit.Remaining) || float.IsInfinity(deposit.Remaining) || deposit.Remaining < 0f) invariants = true;
            float maxOre = state.Tuning != null && float.IsFinite(state.Tuning.DepositMaxOre) && state.Tuning.DepositMaxOre > 0f ? state.Tuning.DepositMaxOre : float.MaxValue;
            if (deposit.Remaining > maxOre + 0.001f) invariants = true;
            if (deposit.LastMinedTick < 0 || deposit.LastMinedTick > state.Tick) invariants = true;
        }
        if (seenFields.Count != fieldIds.Count) invariants = true;
        int prevOrderId = int.MinValue;
        int maxOrderId = 0;
        foreach (ShipOrderRecord order in economy.ShipOrders)
        {
            if (order == null)
            {
                invariants = true;
                continue;
            }
            if (order.Id <= 0 || order.Id <= prevOrderId) invariants = true;
            prevOrderId = order.Id;
            if (order.Id > maxOrderId) maxOrderId = order.Id;
            if (!stationRefs.Contains(order.StationId) || !FactionModel.IsKnown(order.FactionId)) invariants = true;
            if (string.IsNullOrWhiteSpace(order.BlueprintId)) invariants = true;
            if (!Enum.IsDefined(typeof(ShipRole), order.Role) || !Enum.IsDefined(typeof(ShipClass), order.Class)) invariants = true;
            if (order.StartTick < 0 || order.ReadyTick < order.StartTick) invariants = true;
        }
        if (economy.NextOrderId <= maxOrderId || economy.NextOrderId <= 0) invariants = true;
        // 8.3 convoy counters and orders.
        if (economy.ConvoysRobbed < 0 || economy.ConvoysBuilt < 0 || economy.ConvoyResponses < 0 || economy.ConvoysRerouted < 0 || economy.ConvoysAborted < 0) invariants = true;
        if (float.IsNaN(economy.ConvoyCargoLost) || float.IsInfinity(economy.ConvoyCargoLost) || economy.ConvoyCargoLost < 0f) invariants = true;
        // 8.5 super-engine convoy counters and trip supply split.
        if (economy.SuperEngineConvoysBuilt < 0 || economy.SuperEngineTripsCompleted < 0 || economy.NormalTripsCompleted < 0
            || economy.SuperEngineTripTicksTotal < 0 || economy.NormalTripTicksTotal < 0) invariants = true;
        if (!float.IsFinite(economy.SuperEngineSupplyUsed) || economy.SuperEngineSupplyUsed < 0f) invariants = true;
        if (!float.IsFinite(economy.NormalSupplyUsed) || economy.NormalSupplyUsed < 0f) invariants = true;
        // 8.7 wrecks: counters, sorted ids, cargo, ticks, NextWreckId.
        if (economy.WrecksCreated < 0 || economy.WrecksSalvaged < 0 || economy.WrecksExpired < 0 || economy.WrecksDiscarded < 0) invariants = true;
        // 8.7 conservation (iceman-08): created == salvaged + expired + discarded + active.
        long wrecksAccounted = (long)economy.WrecksSalvaged + economy.WrecksExpired + economy.WrecksDiscarded + (state.Wrecks?.Count ?? 0);
        if (economy.WrecksCreated != wrecksAccounted) invariants = true;
        if (state.Wrecks != null)
        {
            int prevWreckId = int.MinValue;
            int maxWreckId = 0;
            foreach (GlobalWar.Core.Stations.WreckRecord? w in state.Wrecks)
            {
                if (w == null) { invariants = true; continue; }
                if (w.Id <= 0 || w.Id <= prevWreckId) invariants = true;
                prevWreckId = w.Id;
                if (w.Id > maxWreckId) maxWreckId = w.Id;
                if (!Enum.IsDefined(typeof(GlobalWar.Core.Stations.WreckKind), w.Kind)) invariants = true;
                if (w.SourceId < 0 || w.FactionId < -1 || w.FactionId > 5) invariants = true;
                if (float.IsNaN(w.Position.X) || float.IsNaN(w.Position.Y) || w.Position.Length > maxR) outside = true;
                if (w.CreatedTick < 0 || w.CreatedTick > state.Tick || w.ExpireTick < w.CreatedTick + 1) invariants = true;
                if (w.Cargo == null || w.Cargo.Count == 0) invariants = true;
                else
                {
                    foreach (KeyValuePair<string, float> kv in w.Cargo)
                    {
                        if (!ResourceCatalog.IsKnown(kv.Key) || !float.IsFinite(kv.Value) || kv.Value <= 0f) invariants = true;
                    }
                }
            }
            if (state.NextWreckId <= maxWreckId || state.NextWreckId <= 0) invariants = true;
        }
        if (economy.ConvoyOrders == null) invariants = true;
        else
        {
            StrategyTuning? ct = state.Tuning;
            int minT = ct != null ? Math.Max(1, ct.ConvoyMinTransports) : 2;
            int maxT = ct != null ? Math.Max(minT, ct.ConvoyMaxTransports) : 4;
            int minE = ct != null ? Math.Max(1, ct.ConvoyMinEscorts) : 2;
            int maxE = ct != null ? Math.Max(minE, ct.ConvoyMaxEscorts) : 4;
            int prevConvoyOrderId = int.MinValue;
            int maxConvoyOrderId = 0;
            foreach (ConvoyOrderRecord order in economy.ConvoyOrders)
            {
                if (order == null) { invariants = true; continue; }
                if (order.Id <= 0 || order.Id <= prevConvoyOrderId) invariants = true;
                prevConvoyOrderId = order.Id;
                if (order.Id > maxConvoyOrderId) maxConvoyOrderId = order.Id;
                StationRecord? orderStation = null;
                for (int si = 0; si < state.Stations.Count; si++)
                {
                    if (state.Stations[si]?.Id == order.StationId) { orderStation = state.Stations[si]; break; }
                }
                if (orderStation == null || orderStation.Kind != StrategicPointKind.Shipyard || orderStation.FactionId != order.FactionId) invariants = true;
                if (order.FactionId != FactionModel.CoalitionA && order.FactionId != FactionModel.CoalitionB) invariants = true;
                if (!Enum.IsDefined(typeof(ConvoyKind), order.Kind)) invariants = true;
                if (order.Transports < minT || order.Transports > maxT || order.Escorts < minE || order.Escorts > maxE) invariants = true;
                if (order.StartTick < 0 || order.ReadyTick < order.StartTick) invariants = true;
            }
            if (economy.NextConvoyOrderId <= maxConvoyOrderId || economy.NextConvoyOrderId <= 0) invariants = true;
        }
        if (economy.Stats == null || economy.Stats.Count != ResourceCatalog.Ids.Count) invariants = true;
        else
        {
            foreach (string id in ResourceCatalog.Ids)
            {
                if (!economy.Stats.TryGetValue(id, out ResourceFlow? flow) || flow == null || !flow.IsValid()) invariants = true;
            }
            foreach (string key in economy.Stats.Keys) if (!ResourceCatalog.IsKnown(key)) invariants = true;
        }
        if (economy.ShipsBuilt < 0) invariants = true;
        if (economy.ShipyardBuiltByFaction == null || economy.TradeRevenue == null || economy.TradeCost == null || economy.ShipyardSpend == null) invariants = true;
        else
        {
            int fleetCap = state.Tuning != null && state.Tuning.ShipyardMaxNewShipsPerFaction > 0 ? state.Tuning.ShipyardMaxNewShipsPerFaction : 0;
            foreach (KeyValuePair<int, int> kv in economy.ShipyardBuiltByFaction)
            {
                if (!FactionModel.IsKnown(kv.Key) || kv.Value < 0) invariants = true;
                if (fleetCap > 0 && kv.Value > fleetCap) invariants = true;
            }
            foreach (SortedDictionary<int, float> map in new[] { economy.TradeRevenue, economy.TradeCost, economy.ShipyardSpend })
            {
                foreach (KeyValuePair<int, float> kv in map)
                {
                    if (!FactionModel.IsKnown(kv.Key) || float.IsNaN(kv.Value) || float.IsInfinity(kv.Value) || kv.Value < 0f) invariants = true;
                }
            }
        }
        foreach (StationRecord station in state.Stations)
        {
            if (station.InsuranceInventory == null) continue;
            if (station.DestroyedAtTick <= 0) invariants = true;
            foreach (KeyValuePair<string, float> kv in station.InsuranceInventory)
            {
                if (!ResourceCatalog.IsKnown(kv.Key) || float.IsNaN(kv.Value) || float.IsInfinity(kv.Value) || kv.Value < 0f) invariants = true;
            }
        }
    }

    private static SortedDictionary<string, Dictionary<string, float>> ResourceFlows(StrategyState state)
    {
        var flows = new SortedDictionary<string, Dictionary<string, float>>(StringComparer.Ordinal);
        foreach (string id in ResourceCatalog.Ids)
        {
            ResourceFlow? flow = null;
            state.Economy?.Stats?.TryGetValue(id, out flow);
            flows[id] = new Dictionary<string, float>
            {
                ["produced"] = flow?.Produced ?? 0f,
                ["consumed"] = flow?.Consumed ?? 0f,
                ["transported"] = flow?.Transported ?? 0f,
                ["lost"] = flow?.Lost ?? 0f,
                ["recycled"] = flow?.Recycled ?? 0f
            };
        }
        return flows;
    }

    private static SortedDictionary<string, float> ResourceTotals(StrategyState state)
    {
        var totals = new SortedDictionary<string, float>(StringComparer.Ordinal);
        for (int i = 0; i < ResourceCatalog.Ids.Count; i++) totals[ResourceCatalog.Ids[i]] = 0f;
        void Add(SortedDictionary<string, float>? stock)
        {
            if (stock == null) return;
            foreach (KeyValuePair<string, float> kv in stock)
            {
                if (!float.IsFinite(kv.Value) || kv.Value <= 0f) continue;
                totals.TryGetValue(kv.Key, out float cur);
                totals[kv.Key] = cur + kv.Value;
            }
        }
        foreach (StationRecord station in state.Stations) Add(station.Inventory);
        foreach (ConvoyRecord convoy in state.Convoys)
        {
            Add(convoy.Cargo);
            foreach (ShipRecord ship in convoy.Ships) Add(ship.Cargo);
        }
        foreach (FleetRecord fleet in state.Fleets)
        {
            foreach (ShipRecord ship in fleet.Ships) Add(ship.Cargo);
        }
        return totals;
    }

    private static void CheckShip(ShipRecord ship, float maxR, ref bool negative, ref bool nan, ref bool outside, ref bool invariants)
    {
        if (string.IsNullOrWhiteSpace(ship.BlueprintId) || !FactionModel.IsKnown(ship.FactionId)
            || !Enum.IsDefined(typeof(ShipRole), ship.Role) || !Enum.IsDefined(typeof(ShipClass), ship.Class)) invariants = true;
        if (ship.StateBytesVersion < 0 || ship.StateBytesVersion > 2) invariants = true;
        if (float.IsNaN(ship.RotationRadians) || float.IsInfinity(ship.RotationRadians)) invariants = true;
        if (ship.Crew < -1) invariants = true;
        CheckValue(ship.HealthFraction, ref negative, ref nan); CheckValue(ship.Supplies, ref negative, ref nan); CheckValue(ship.Ammo, ref negative, ref nan); CheckValue(ship.Fuel, ref negative, ref nan); CheckValue(ship.Energy, ref negative, ref nan);
        if (ship.HealthFraction > 1f) negative = true;
        if (float.IsNaN(ship.Position.X) || float.IsNaN(ship.Position.Y) || ship.Position.Length > maxR) outside = true;
        foreach (float v in ship.Cargo.Values) CheckValue(v, ref negative, ref nan);
    }

    private static bool PendingUnitExists(string key, HashSet<int>? fleetIds, HashSet<int>? convoyIds, HashSet<int>? livingStationIds)
    {
        if (key.Length < 2 || fleetIds == null || convoyIds == null || livingStationIds == null) return false;
        if (key.Length > 2 && key[1] == '0') return false; // canonical keys only (no leading zeros)
        if (!int.TryParse(key.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0) return false;
        if (key[0] == 'F') return fleetIds.Contains(id);
        if (key[0] == 'C') return convoyIds.Contains(id);
        return key[0] == 'S' && livingStationIds.Contains(id);
    }
}
