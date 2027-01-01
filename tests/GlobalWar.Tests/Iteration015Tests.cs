using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using GlobalWar.Core.AI;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Stations;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class Iteration015Tests
{
    private const ulong Seed = 20261227UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static ShipRecord Ship(int id, int faction, ShipRole role = ShipRole.Combat, ShipClass cls = ShipClass.Large)
    {
        return new ShipRecord
        {
            Id = id,
            BlueprintId = "bp",
            Role = role,
            Class = cls,
            FactionId = faction,
            HealthFraction = 1f,
            Supplies = 100f,
            Crew = 10
        };
    }

    private static FleetRecord Fleet(int id, int faction, WorldVector2 pos, params int[] shipIds)
    {
        var fleet = new FleetRecord
        {
            Id = id,
            FactionId = faction,
            Kind = FleetKind.Small,
            Position = pos,
            PatrolCenter = pos,
            HomeStationId = 0,
            State = FleetState.Patrol,
            Ships = shipIds.Select(sid => Ship(sid, faction)).ToList()
        };
        return fleet;
    }

    private static StationRecord Station(int id, int faction, WorldVector2 pos)
    {
        return new StationRecord
        {
            Id = id,
            Kind = StrategicPointKind.Station,
            FactionId = faction,
            Position = pos,
            RadiusMeters = 500f,
            Health = 1f,
            Defense = 1f,
            Inventory = new SortedDictionary<string, float>(StringComparer.Ordinal)
        };
    }

    private static StrategyState BaseState()
    {
        var state = new StrategyState { Version = 1, Seed = Seed, Tick = 0 };
        state.Factions = FactionState.CreateInitial();
        state.Tuning = new StrategyTuning { MinCapitulationTick = 1_000_000 };
        return state;
    }

    private static StrategyTickContext Ctx() => new StrategyTickContext { World = World.Value };

    // ---------- H2-m3: pinned pending pair survives 8..30 km ----------

    [Fact]
    public void PendingPair_PinnedBothSides_SurvivesBeyondContactRadius()
    {
        StrategyState state = BaseState();
        FleetRecord a = Fleet(1, 0, new WorldVector2(0f, 0f), 1);
        FleetRecord b = Fleet(2, 1, new WorldVector2(10_000f, 0f), 2);
        a.Ships[0].IsPinned = true;
        b.Ships[0].IsPinned = true;
        state.Fleets.Add(a);
        state.Fleets.Add(b);
        state.PendingPairs.Add("F1:F2");
        StrategySim.Tick(state, Ctx());
        Assert.Contains("F1:F2", state.PendingPairs);

        // Beyond PinnedPendingKeepMeters (30 km) the pair is dropped even when both are pinned.
        b.Position = new WorldVector2(40_000f, 0f);
        StrategySim.Tick(state, Ctx());
        Assert.DoesNotContain("F1:F2", state.PendingPairs);
    }

    // ---------- H2-M6: pinned logistics/siege without abstract movement ----------

    [Fact]
    public void PinnedFleet_ResuppliesAndRetreats_WithoutAbstractMove()
    {
        StrategyState state = BaseState();
        state.Stations.Add(Station(1, 0, new WorldVector2(0f, 0f)));
        FleetRecord fleet = Fleet(1, 0, new WorldVector2(2_000f, 0f), 1);
        fleet.HomeStationId = 1;
        fleet.Ships[0].IsPinned = true;
        fleet.Ships[0].Supplies = 10f;
        state.Fleets.Add(fleet);
        StrategySim.Tick(state, Ctx());
        Assert.Equal(new WorldVector2(2_000f, 0f), fleet.Position);
        Assert.True(fleet.Ships[0].Supplies > 10f);

        // Retreat far from home: pinned record must not be moved by the abstract tick.
        fleet.State = FleetState.Retreat;
        fleet.Position = new WorldVector2(20_000f, 0f);
        fleet.Ships[0].Supplies = 10f;
        StrategySim.Tick(state, Ctx());
        Assert.Equal(new WorldVector2(20_000f, 0f), fleet.Position);
        Assert.Equal(FleetState.Retreat, fleet.State);
    }

    [Fact]
    public void PinnedFleet_SiegesStation()
    {
        StrategyState state = BaseState();
        state.Stations.Add(Station(1, 1, new WorldVector2(0f, 0f)));
        FleetRecord fleet = Fleet(1, 0, new WorldVector2(0f, 0f), 1, 2);
        fleet.State = FleetState.Attack;
        fleet.TargetStationId = 1;
        fleet.TargetPosition = new WorldVector2(0f, 0f);
        foreach (ShipRecord ship in fleet.Ships) ship.IsPinned = true;
        state.Fleets.Add(fleet);
        StrategySim.Tick(state, Ctx());
        Assert.True(state.Stations[0].Health < 1f);
    }

    // ---------- I1-minor: defense intercepts the attacker ----------

    [Fact]
    public void AI_Defense_TargetsApproachingAttacker()
    {
        StrategyState state = BaseState();
        WorldVector2 stationPos = new WorldVector2(0f, 0f);
        WorldVector2 attackerPos = new WorldVector2(10_000f, 0f);
        state.Stations.Add(Station(1, 0, stationPos));
        FleetRecord defender = Fleet(1, 0, new WorldVector2(1_000f, 0f), 1);
        FleetRecord attacker = Fleet(2, 1, attackerPos, 2);
        state.Fleets.Add(defender);
        state.Fleets.Add(attacker);
        StrategicAI.Tick(state, Ctx(), state.Stations.ToDictionary(s => s.Id), Radius * StrategyInitializer.MaxPositionFraction, 1);
        Assert.Equal(FleetState.EnRoute, defender.State);
        Assert.True(defender.TargetPosition.HasValue);
        Assert.Equal(attackerPos, defender.TargetPosition!.Value);
    }

    // ---------- H2-m5/H4-M5/H2-m2: batch loss equivalence ----------

    [Fact]
    public void NotifyShipsLost_Batch_MatchesSingleCalls()
    {
        StrategyState a = BaseState();
        StrategyState b = BaseState();
        foreach (StrategyState s in new[] { a, b })
        {
            s.Fleets.Add(Fleet(1, 0, new WorldVector2(0f, 0f), 1, 2, 3));
            s.Fleets.Add(Fleet(2, 1, new WorldVector2(100f, 0f), 4, 5));
            var convoy = new ConvoyRecord
            {
                Id = 1,
                FactionId = 3,
                Kind = ConvoyKind.Trade,
                Position = new WorldVector2(10f, 0f),
                FromStationId = 1,
                ToStationId = 2,
                Ships = new List<ShipRecord> { Ship(6, 3, ShipRole.Transport, ShipClass.Civilian), Ship(7, 3, ShipRole.Transport, ShipClass.Civilian) }
            };
            s.Convoys.Add(convoy);
            s.PendingPairs.Add("F1:F2");
        }
        var lossList = new List<ShipLoss>
        {
            new ShipLoss(2, new WorldVector2(1f, 1f)),
            new ShipLoss(4, new WorldVector2(2f, 2f)),
            new ShipLoss(1, new WorldVector2(3f, 3f)),
            new ShipLoss(3, new WorldVector2(3.5f, 3.5f)),
            new ShipLoss(5, new WorldVector2(4f, 4f)),
            new ShipLoss(6, new WorldVector2(5f, 5f)),
            new ShipLoss(7, new WorldVector2(6f, 6f))
        };
        // 8.7: wrecks get sequential ids in loss order; compare batch and single calls for the same input order.
        StrategyState shuffled = a.CloneForSave();
        List<ShipLoss> orderedLosses = lossList.OrderBy(l => l.ShipId).ToList();
        foreach (ShipLoss loss in orderedLosses)
        {
            Assert.True(StrategySim.NotifyShipLost(a, loss.ShipId, 50, loss.Position));
        }
        Assert.Equal(orderedLosses.Count, StrategySim.NotifyShipsLost(b, orderedLosses, 50));
        Assert.Equal(StrategyHash.Compute(a), StrategyHash.Compute(b));
        // 8.7 (goldfish drift minor): a shuffled single-call order assigns different sequential wreck ids
        // (hash differs by design), but the wreck set (source, kind, cargo) must be identical to the ordered run.
        foreach (ShipLoss loss in lossList)
        {
            Assert.True(StrategySim.NotifyShipLost(shuffled, loss.ShipId, 50, loss.Position));
        }
        static string WreckSignature(StrategyState s)
        {
            return string.Join("|", s.Wrecks!.OrderBy(w => w.SourceId).Select(w =>
                w.SourceId + ":" + w.Kind + ":" + string.Join(",", w.Cargo.Select(kv => kv.Key + "=" + kv.Value))));
        }
        Assert.Equal(a.Wrecks!.Count, shuffled.Wrecks!.Count);
        Assert.Equal(WreckSignature(a), WreckSignature(shuffled));
        Assert.Equal(a.Wrecks!.Count, a.Wrecks!.Select(w => w.Id).Distinct().Count());
        Assert.Empty(a.Fleets);
        Assert.Empty(a.Convoys);
        Assert.Empty(a.PendingPairs);
        Assert.Equal(0, StrategySim.NotifyShipsLost(b, new[] { new ShipLoss(999, new WorldVector2(0f, 0f)) }, 50));
    }

    [Fact]
    public void LifecycleRules_StripJunk_NotifiesLostOnlyWhenRecordFound()
    {
        Assert.True(StrategyLifecycleRules.ShouldNotifyLostOnStrip(true));
        Assert.False(StrategyLifecycleRules.ShouldNotifyLostOnStrip(false));
    }

    // ---------- H2-M7: pinned records kept after capitulation, loser convoy orders reset ----------

    [Fact]
    public void War_Capitulation_PinnedConvoy_OrdersCleared()
    {
        StrategyState state = BaseState();
        state.Tuning.CapitulationHoldTicks = 1;
        state.Tuning.MinCapitulationTick = 0;
        state.Tuning.CapitulationControlShare = 0.4f;
        state.Stations.Add(Station(1, 1, new WorldVector2(1000f, 0f)));
        state.Stations.Add(Station(2, 1, new WorldVector2(2000f, 0f)));
        state.Stations.Add(Station(3, 1, new WorldVector2(3000f, 0f)));
        var convoy = new ConvoyRecord
        {
            Id = 1,
            FactionId = 0,
            Kind = ConvoyKind.Trade,
            Position = new WorldVector2(0f, 0f),
            FromStationId = 1,
            ToStationId = 2,
            State = ConvoyState.Unloading,
            StateTicks = 5,
            Ships = new List<ShipRecord> { Ship(1, 0, ShipRole.Transport, ShipClass.Civilian) }
        };
        convoy.Ships[0].IsPinned = true;
        state.Convoys.Add(convoy);
        WarSystem.Tick(state, World.Value, 1);
        Assert.True(state.War.CoalitionACapitulated);
        Assert.Equal(FactionModel.CoalitionA, convoy.FactionId);
        Assert.Equal(ConvoyState.Returning, convoy.State);
        Assert.Equal(0, convoy.StateTicks);
    }

    // ---------- H1-B2/H2-M1: RealBattleTracker ----------

    private static StrategyState BattleState(out FleetRecord a, out FleetRecord b)
    {
        StrategyState state = BaseState();
        a = Fleet(1, 0, new WorldVector2(0f, 0f), 1, 2);
        b = Fleet(2, 1, new WorldVector2(5000f, 0f), 3, 4);
        state.Fleets.Add(a);
        state.Fleets.Add(b);
        state.PendingPairs.Add("F1:F2");
        return state;
    }

    [Fact]
    public void RealBattleTracker_WipeResolvesWinnerBeforeLoss()
    {
        StrategyState state = BattleState(out FleetRecord a, out FleetRecord b);
        var tracker = new RealBattleTracker();
        var mat = new[] { "F1", "F2" };
        Func<string, float> strength = key => key == "F1" ? 20f : 5f;
        Func<string, int> faction = key => key == "F1" ? 0 : 1;
        Assert.Empty(tracker.Sync(state, mat, strength, faction));
        Assert.Equal(1, tracker.ActiveCount);
        tracker.RecordLoss("F2", 2);
        List<RealBattleResolution> res = tracker.CloseForWipedUnits(new[] { "F2" }, strength);
        Assert.Single(res);
        Assert.Equal(0, res[0].WinnerFaction);
        Assert.Equal(0, res[0].LostA);
        Assert.Equal(2, res[0].LostB);
        Assert.True(StrategySim.ResolveRealBattle(state, World.Value, res[0].KindA, res[0].IdA, res[0].KindB, res[0].IdB, res[0].WinnerFaction, 100, res[0].LostA, res[0].LostB));
        Assert.Empty(state.PendingPairs);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.RealBattleResolved);
    }

    [Fact]
    public void RealBattleTracker_DoubleWipe_UsesPreLossStrength()
    {
        StrategyState state = BattleState(out _, out _);
        var tracker = new RealBattleTracker();
        tracker.Sync(state, new[] { "F1", "F2" }, key => key == "F1" ? 10f : 30f, key => key == "F1" ? 0 : 1);
        tracker.RecordLoss("F1", 2);
        tracker.RecordLoss("F2", 1);
        List<RealBattleResolution> res = tracker.CloseForWipedUnits(new[] { "F1", "F2" }, key => key == "F1" ? 10f : 30f);
        Assert.Single(res);
        Assert.Equal(1, res[0].WinnerFaction);
        Assert.Equal(2, res[0].LostA);
        Assert.Equal(1, res[0].LostB);
    }

    [Fact]
    public void RealBattleTracker_CleanSeparation_NoResolution()
    {
        StrategyState state = BattleState(out _, out _);
        var tracker = new RealBattleTracker();
        Func<string, float> strength = key => key == "F1" ? 10f : 10f;
        Func<string, int> faction = key => key == "F1" ? 0 : 1;
        tracker.Sync(state, new[] { "F1", "F2" }, strength, faction);
        state.PendingPairs.Clear();
        Assert.Empty(tracker.Sync(state, new[] { "F1", "F2" }, strength, faction));
        Assert.Equal(0, tracker.ActiveCount);
    }

    // ---------- H1-B1 / H4-m1: runtime rules, clone, planner busy, hash ----------

    [Fact]
    public void RuntimeRules_FallbackScalingAndRoundtrip()
    {
        Assert.Equal(100, StrategyRuntimeRules.ScalePartHealth(100, 1f));
        Assert.Equal(50, StrategyRuntimeRules.ScalePartHealth(100, 0.5f));
        Assert.Equal(1, StrategyRuntimeRules.ScalePartHealth(100, 0f));
        Assert.Equal(100, StrategyRuntimeRules.ScalePartHealth(100, float.NaN));
        Assert.Equal(0, StrategyRuntimeRules.CrewToRemove(10, 12));
        Assert.Equal(4, StrategyRuntimeRules.CrewToRemove(10, 6));
        Assert.True(StrategyRuntimeRules.RoundtripMatches(0.5f, 8, 0.51f, 8));
        Assert.False(StrategyRuntimeRules.RoundtripMatches(0.5f, 8, 0.6f, 8));
        Assert.False(StrategyRuntimeRules.FrameBudgetExceeded(1.0, 8.0, 0));
        Assert.True(StrategyRuntimeRules.FrameBudgetExceeded(8.0, 8.0, 1));
        Assert.True(StrategyRuntimeRules.IsProtectedFromPrune(true, false, false));
        Assert.False(StrategyRuntimeRules.IsProtectedFromPrune(false, false, false));
        // 018 (F44): a mixed record in a pending real battle or an active job must not be dematerialized.
        Assert.True(StrategyRuntimeRules.ShouldDematerializeMixed(isMixed: true, isPending: false, isBusy: false));
        Assert.False(StrategyRuntimeRules.ShouldDematerializeMixed(isMixed: true, isPending: true, isBusy: false));
        Assert.False(StrategyRuntimeRules.ShouldDematerializeMixed(isMixed: true, isPending: false, isBusy: true));
        Assert.False(StrategyRuntimeRules.ShouldDematerializeMixed(isMixed: false, isPending: false, isBusy: false));
        Assert.Equal(1, StrategyRuntimeRules.DecideWinnerOnDoubleWipe(0, 1, 5f, 5f, 2, 1, "F1", "F2"));
        Assert.Equal(0, StrategyRuntimeRules.DecideWinnerOnDoubleWipe(0, 1, 5f, 5f, 1, 1, "F1", "F2"));
        Assert.Equal(1, StrategyRuntimeRules.DecideWinnerOnWipe(0, 1, true, false, 0f, 5f, 2, 0, "F1", "F2"));
    }

    [Fact]
    public void CloneForSave_EqualHash_AndIsolated()
    {
        StrategyState state = StrategyInitializer.Create(Seed, Radius, World.Value);
        // iceman-03: also cover the 7.6 pending metadata lists in the clone isolation check.
        state.PendingPairs.Add("F1:F2");
        state.PendingGrace.Add(new PendingGraceEntry { Pair = "F1:F2", Ticks = 3 });
        state.PendingBreaks.Add("F1:F2");
        string before = StrategyHash.Compute(state);
        StrategyState clone = state.CloneForSave();
        Assert.Equal(before, StrategyHash.Compute(clone));
        Assert.Equal(3, clone.PendingGrace[0].Ticks);
        Assert.Equal(new[] { "F1:F2" }, clone.PendingBreaks.ToArray());
        clone.Tick += 10;
        clone.Fleets[0].Position = new WorldVector2(1f, 2f);
        clone.Fleets[0].Ships[0].IsPinned = !clone.Fleets[0].Ships[0].IsPinned;
        clone.Factions.Reputation[0] = 50f;
        clone.War.Stats.Battles += 5;
        clone.PendingGrace[0].Ticks = 99;
        clone.PendingBreaks.Add("F3:F4");
        Assert.Equal(before, StrategyHash.Compute(state));
        Assert.NotEqual(state.Tick, clone.Tick);
        Assert.Equal(3, state.PendingGrace[0].Ticks);
        Assert.Equal(new[] { "F1:F2" }, state.PendingBreaks.ToArray());
    }

    [Fact]
    public void Planner_BusyKeys_ExcludedAndBudgetReserved()
    {
        var records = new List<PlannerRecord>
        {
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = new WorldVector2(0f, 0f), ShipCount = 120 },
            new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 2, Position = new WorldVector2(0f, 0f), ShipCount = 90 }
        };
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        long busy = MaterializationPlanner.Key(StrategyRecordKind.Fleet, 1);
        MaterializationPlan plan = MaterializationPlanner.Plan(records, Array.Empty<long>(), anchors, shipBudget: 100, 30_000f, 35_000f, new[] { busy });
        Assert.DoesNotContain(plan.ToMaterialize, r => r.Id == 1);
        Assert.DoesNotContain(plan.ToDematerialize, r => r.Id == 1);
        // Busy record reserves 120 ships, so fleet 2 cannot be materialized within budget 100.
        Assert.DoesNotContain(plan.ToMaterialize, r => r.Id == 2);
        Assert.Equal(120, plan.PinnedShipsBefore);
    }

    [Fact]
    public void RecordKind_Station_KeyStable_AcceptedInPendingPair()
    {
        long key = MaterializationPlanner.Key(StrategyRecordKind.Station, 7);
        Assert.Equal(StrategyRecordKind.Station, (StrategyRecordKind)(int)(key >> 32));
        Assert.Equal(7, (int)(uint)key);
        // 7.5: stations join pending pairs; the pair key is canonical (ordinal: "F1" < "S7").
        Assert.Equal("F1:S7", StrategySim.PairKeyFor(StrategyRecordKind.Station, 7, StrategyRecordKind.Fleet, 1));
        Assert.True(StrategySim.TryParsePairKey("F1:S7", out StrategyRecordKind kindA, out int idA, out StrategyRecordKind kindB, out int idB));
        Assert.Equal(StrategyRecordKind.Fleet, kindA);
        Assert.Equal(1, idA);
        Assert.Equal(StrategyRecordKind.Station, kindB);
        Assert.Equal(7, idB);
        Assert.False(StrategySim.TryParsePairKey("S7:F1", out _, out _, out _, out _));
    }

    [Fact]
    public void StrategyHash_IgnoresJsonIgnore_AndSortedDictionaryOrderIndependent()
    {
        StrategyState state = StrategyInitializer.Create(Seed, Radius, World.Value);
        string a = StrategyHash.Compute(state);
        state.Fleets[0].Ships[0].IsPinned = true;
        Assert.Equal(a, StrategyHash.Compute(state));
        state.Fleets[0].Ships[0].IsPinned = false;

        var s1 = new StrategyState { Version = 1, Seed = 1 };
        s1.Factions.Reputation = new SortedDictionary<int, float> { [0] = 5f, [1] = 7f };
        var s2 = new StrategyState { Version = 1, Seed = 1 };
        s2.Factions.Reputation = new SortedDictionary<int, float>();
        s2.Factions.Reputation[1] = 7f;
        s2.Factions.Reputation[0] = 5f;
        Assert.Equal(StrategyHash.Compute(s1), StrategyHash.Compute(s2));
    }

    [Fact]
    public void StrategyHash_ListOrderMatters()
    {
        StrategyState state = StrategyInitializer.Create(Seed, Radius, World.Value);
        string a = StrategyHash.Compute(state);
        FleetRecord first = state.Fleets[0];
        state.Fleets.RemoveAt(0);
        state.Fleets.Add(first);
        Assert.NotEqual(a, StrategyHash.Compute(state));
    }

    [Fact]
    public void Tick_ReusesContextScratch_NoStateLeak()
    {
        StrategyState a = StrategyInitializer.Create(Seed, Radius, World.Value);
        StrategyState b = StrategyInitializer.Create(Seed, Radius, World.Value);
        StrategyTickContext reused = Ctx();
        StrategyTickContext fresh = Ctx();
        for (int i = 0; i < 30; i++)
        {
            StrategySim.Tick(a, reused);
            StrategySim.Tick(b, fresh);
        }
        Assert.Equal(StrategyHash.Compute(a), StrategyHash.Compute(b));
        reused.ResetScratch();
        Assert.Empty(reused.PendingScratch);
        // T25: GridScratch keeps cleared bucket lists for reuse (reset only above 8192 cells); no stale entries.
        Assert.All(reused.GridScratch.Values, bucket => Assert.Empty(bucket));
        Assert.True(reused.GridScratch.Count <= 8192);
    }

    // ---------- T3: save codec H5-5/6/7/10, migration step ----------

    private static GlobalWarSaveState NewMain() => GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);

    private static JsonObject ToNode(GlobalWarSaveState state) => (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(state))!;

    [Fact]
    public void Deserialize_InvalidLegacyRadiusOrSeed_ThrowsInvalidData()
    {
        GlobalWarSaveState state = NewMain();
        JsonObject badRadius = ToNode(state);
        badRadius["schemaVersion"] = 2;
        badRadius.Remove("strategy");
        badRadius["worldRadiusMeters"] = 10;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(badRadius.ToJsonString()));

        JsonObject badSeed = ToNode(state);
        badSeed["schemaVersion"] = 1;
        badSeed.Remove("world");
        badSeed.Remove("worldSpawned");
        badSeed.Remove("strategy");
        badSeed["seed"] = "not-a-number";
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(badSeed.ToJsonString()));
    }

    [Fact]
    public void Deserialize_LegacyRadiiAbovePresets_StillAccepted()
    {
        GlobalWarSaveState state = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, 1_000_000f, GlobalWarPlayMode.Main);
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(GlobalWarStateCodec.Serialize(state));
        Assert.Equal(1_000_000f, loaded.WorldRadiusMeters);
    }

    [Fact]
    public void Deserialize_V4_UnknownPendingPair_Rejected_NotPruned()
    {
        GlobalWarSaveState state = NewMain();
        int a = state.Strategy!.Fleets[0].Id;
        int b = state.Strategy.Fleets[1].Id;
        JsonObject root = ToNode(state);
        root["strategy"]!["pendingPairs"] = new JsonArray("F" + a + ":F999999");
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(root.ToJsonString()));

        // Legacy v3 root: prune unknown pairs, keep valid ones through migration.
        JsonObject v3 = ToNode(state);
        v3["schemaVersion"] = 3;
        string valid = "F" + a + ":F" + b;
        v3["strategy"]!["pendingPairs"] = new JsonArray("F" + a + ":F999999", valid);
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v3.ToJsonString(), out int orig);
        Assert.Equal(3, orig);
        Assert.Equal(new[] { valid }, loaded.Strategy!.PendingPairs.ToArray());
    }

    [Fact]
    public void Deserialize_ExplicitNullSummary_Rejected()
    {
        GlobalWarSaveState state = NewMain();
        StrategySim.AddEvent(state.Strategy!, StrategyEventKind.ShipLost, 0, -1, new WorldVector2(0f, 0f), "x");
        JsonObject root = ToNode(state);
        JsonArray events = (JsonArray)root["strategy"]!["events"]!;
        Assert.NotEmpty(events);
        ((JsonObject)events[0]!)["summary"] = null;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(root.ToJsonString()));
    }

    [Fact]
    public void Migrate_MissingStep4_ThrowsInvalidData()
    {
        // 7.6: production steps now contain 4->5; a registry without step 4 must fail explicitly.
        JsonObject root = ToNode(NewMain());
        var missing4 = new Dictionary<int, Action<JsonObject>>();
        var ex = Assert.Throws<InvalidDataException>(() => GlobalWarStateMigrator.Migrate(root, 4, 5, missing4));
        Assert.Contains("No state migration", ex.Message);
        // And the next unregistered version (5->6) is rejected by the production table.
        var exNext = Assert.Throws<InvalidDataException>(() => GlobalWarStateMigrator.Migrate(root, 6, 7, GlobalWarStateMigrations.Steps));
        Assert.Contains("No state migration", exNext.Message);
    }

    [Fact]
    public void ValidateState_RejectsStateBytesVersionAboveSharedMax()
    {
        GlobalWarSaveState state = NewMain();
        ShipRecord ship = state.Strategy!.Fleets[0].Ships[0];
        ship.StateBytes = null;
        ship.StateBytesVersion = StrategyConstants.MaxStateBytesVersion + 1;
        List<string> errors = GlobalWarStateRules.ValidateState(state);
        Assert.Contains(errors, e => e.Contains("invalid stateBytesVersion"));
    }

    // ---------- I5 module coverage gaps (FactionModel, WarSystem, TerritoryState) ----------

    [Fact]
    public void FactionModel_PlayerActions_GuardsAndTiers()
    {
        var state = FactionState.CreateInitial();
        Assert.True(StrategyFactions.AreAlliesByPlayerIndex(300, 301));
        Assert.False(StrategyFactions.AreAlliesByPlayerIndex(0, 200));
        FactionModel.ApplyPlayerAction(state, PlayerActionKind.BattleAid, 0);
        float before = state.Reputation[0];
        Assert.True(before > 0f);
        Assert.Throws<ArgumentOutOfRangeException>(() => FactionModel.ApplyPlayerAction(state, PlayerActionKind.BattleAid, 99));
        Assert.Throws<ArgumentOutOfRangeException>(() => FactionModel.ApplyPlayerAction(state, (PlayerActionKind)99, 0));
        foreach (FactionDefinition def in FactionModel.All)
        {
            Assert.Contains(def.Id, state.Reputation.Keys);
            Assert.InRange(state.Reputation[def.Id], FactionModel.ReputationMin, FactionModel.ReputationMax);
        }
    }

    [Fact]
    public void WarSystem_EmptyWorldAndMotherShipGuards()
    {
        StrategyState state = BaseState();
        Assert.Equal(0f, WarSystem.ControlShare(state, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => WarSystem.NotifyMotherShipLost(state, 99, 1, new WorldVector2(0f, 0f)));
        WarSystem.RecordBattle(state, 10, 0, 1, new WorldVector2(1f, 0f), "summary");
        Assert.Equal(1, state.War!.Stats.Battles);
        Assert.Equal(10, state.War.LastBattleTick);
        Assert.Equal(0, state.War.LastBattleWinner);
        Assert.Equal("summary", state.War.LastBattleSummary);
        Assert.Contains(state.War.News, n => n.Kind == WarNewsKind.Battle && n.Summary == "summary");
    }

    [Fact]
    public void Territory_EmptyTick_AndNaNGlobals_DoNotCrash()
    {
        StrategyState state = BaseState();
        // Empty strategy must tick cleanly without inventing sectors or owners.
        StrategySim.Tick(state, Ctx());
        Assert.Empty(state.Sectors);
        Assert.Equal(0f, WarSystem.ControlShare(state, 0));
        // Non-finite sector control is rejected, not silently accepted by validation.
        GlobalWarSaveState save = NewMain();
        save.Strategy!.Sectors[0].ControlA = float.NaN;
        List<string> errors = GlobalWarStateRules.ValidateState(save);
        Assert.Contains(errors, e => e.Contains("controlA invalid"));
    }
}
