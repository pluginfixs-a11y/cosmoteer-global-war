using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>7.6: Observer zone transitions - out-of-zone pending grace/break, force demat, cooldown, schema v5.</summary>
public class Stage76Tests
{
    private const ulong Seed = 20261231UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static ShipRecord Ship(int id, int faction, ShipClass cls = ShipClass.Small, int? healthSeed = null)
    {
        return new ShipRecord
        {
            Id = id,
            BlueprintId = "bp",
            Role = ShipRole.Combat,
            Class = cls,
            FactionId = faction,
            HealthFraction = 1f,
            Supplies = 100f,
            Crew = 10
        };
    }

    private static FleetRecord Fleet(int id, int faction, WorldVector2 pos, bool pinned = false, int ships = 1)
    {
        var fleet = new FleetRecord
        {
            Id = id,
            FactionId = faction,
            Kind = FleetKind.Small,
            Position = pos,
            PatrolCenter = pos,
            HomeStationId = 0,
            State = FleetState.Patrol
        };
        for (int i = 0; i < ships; i++)
        {
            ShipRecord ship = Ship(100000 + id * 100 + i, faction);
            ship.IsPinned = pinned;
            fleet.Ships.Add(ship);
        }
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

    private static StrategyTickContext Ctx(params WorldVector2[] anchors)
    {
        var ctx = new StrategyTickContext { World = World.Value };
        for (int i = 0; i < anchors.Length; i++) ctx.PlayerAnchors.Add(anchors[i]);
        return ctx;
    }

    private static FleetRecord[] OutOfZonePair(StrategyState state, bool pinned = true)
    {
        FleetRecord a = Fleet(1, 0, new WorldVector2(100_000f, 100_000f), pinned, ships: 5);
        FleetRecord b = Fleet(2, 1, new WorldVector2(102_000f, 100_000f), pinned, ships: 5);
        state.Fleets.Add(a);
        state.Fleets.Add(b);
        return new[] { a, b };
    }

    // ---------- grace window and zone break ----------

    [Fact]
    public void PendingBreak_GraceExpires_MarksBreaking_SetsCooldown_ThenScratchAfterUnpin()
    {
        StrategyState state = BaseState();
        FleetRecord[] pair = OutOfZonePair(state);
        StrategyTickContext ctx = Ctx(new WorldVector2(0f, 0f));
        state.PendingPairs.Add("F1:F2");
        string pairKey = "F1:F2";

        // 9 out-of-zone ticks: pair stays pending, grace grows, no break yet.
        for (int i = 1; i <= StrategyConstants.PendingBreakGraceTicks - 1; i++)
        {
            StrategySim.Tick(state, ctx);
            Assert.Contains(pairKey, state.PendingPairs);
            Assert.Empty(state.PendingBreaks);
            PendingGraceEntry grace = Assert.Single(state.PendingGrace);
            Assert.Equal(i, grace.Ticks);
            Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattlePendingReal && e.Tick > 1);
        }
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);

        // 10th tick: grace exceeded -> breaking, transition cooldown 120 ticks on both sides.
        StrategySim.Tick(state, ctx);
        Assert.Contains(pairKey, state.PendingPairs); // still pending until runtime dematerializes both sides
        Assert.Equal(new[] { pairKey }, state.PendingBreaks.ToArray());
        Assert.Empty(state.PendingGrace);
        Assert.Equal(state.Tick + StrategyConstants.RealBattleCooldownTicks, pair[0].NextBattleTick);
        Assert.Equal(state.Tick + StrategyConstants.RealBattleCooldownTicks, pair[1].NextBattleTick);
        Assert.Empty(ctx.BrokenPendingScratch);
        Assert.Equal(5, pair[0].Ships.Count);
        Assert.Equal(5, pair[1].Ships.Count);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);

        // Breaking pair stays pending while pinned, even with a returning anchor, and never auto-battles.
        StrategySim.Tick(state, ctx);
        Assert.Contains(pairKey, state.PendingPairs);
        Assert.Contains(pairKey, state.PendingBreaks);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);

        // Runtime dematerialized both sides (IsPinned=false): Core closes the pair on the next tick.
        Assert.All(pair[0].Ships, s => s.IsPinned = false);
        Assert.All(pair[1].Ships, s => s.IsPinned = false);
        StrategySim.Tick(state, ctx);
        Assert.Empty(state.PendingPairs);
        Assert.Empty(state.PendingBreaks);
        Assert.Equal(new[] { pairKey }, ctx.BrokenPendingScratch.ToArray());
        Assert.False(StrategySim.IsUnitInPendingBreak(state, "F1"));
    }

    [Fact]
    public void PendingBreak_AnchorInside35km_ResetsGrace_AndBreakWaitsForTenOutTicks()
    {
        StrategyState state = BaseState();
        OutOfZonePair(state);
        WorldVector2 nearAnchor = new WorldVector2(101_000f, 100_000f);
        WorldVector2 farAnchor = new WorldVector2(0f, 0f);
        StrategyTickContext ctx = Ctx(nearAnchor);
        StrategySim.Tick(state, ctx);
        Assert.Contains("F1:F2", state.PendingPairs);
        Assert.Empty(state.PendingGrace);

        // Anchor leaves: grace counts while out of zone.
        ctx.PlayerAnchors[0] = farAnchor;
        for (int i = 0; i < 5; i++) StrategySim.Tick(state, ctx);
        Assert.Single(state.PendingGrace);
        Assert.Equal(5, state.PendingGrace[0].Ticks);
        Assert.Empty(state.PendingBreaks);

        // Anchor returns inside 35 km of either side: grace resets, pair stays pending.
        ctx.PlayerAnchors[0] = nearAnchor;
        StrategySim.Tick(state, ctx);
        Assert.Contains("F1:F2", state.PendingPairs);
        Assert.Empty(state.PendingGrace);
        Assert.Empty(state.PendingBreaks);

        // Leave again: full grace window is required.
        ctx.PlayerAnchors[0] = farAnchor;
        for (int i = 0; i < StrategyConstants.PendingBreakGraceTicks - 1; i++)
        {
            StrategySim.Tick(state, ctx);
            Assert.Empty(state.PendingBreaks);
        }
        StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:F2" }, state.PendingBreaks.ToArray());
    }

    [Fact]
    public void PendingBreak_EmptyAnchors_PreservesLegacyPending()
    {
        StrategyState state = BaseState();
        FleetRecord a = Fleet(1, 0, new WorldVector2(1000f, 1000f), pinned: true);
        FleetRecord b = Fleet(2, 1, new WorldVector2(2000f, 1000f), pinned: true);
        state.Fleets.Add(a);
        state.Fleets.Add(b);
        StrategyTickContext ctx = Ctx();
        StrategySim.Tick(state, ctx);
        Assert.Contains("F1:F2", state.PendingPairs);
        for (int i = 0; i < 25; i++) StrategySim.Tick(state, ctx);
        Assert.Contains("F1:F2", state.PendingPairs);
        Assert.Empty(state.PendingGrace);
        Assert.Empty(state.PendingBreaks);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
    }

    [Fact]
    public void PinnedContact_OutsideZone_NoPendingNoAutoBattle_UnpinnedResolvesAfterCooldown()
    {
        StrategyState state = BaseState();
        FleetRecord[] pair = OutOfZonePair(state, pinned: true);
        StrategyTickContext ctx = Ctx(new WorldVector2(0f, 0f));
        for (int i = 0; i < 15; i++)
        {
            StrategySim.Tick(state, ctx);
            Assert.Empty(state.PendingPairs);
            Assert.Empty(state.PendingBreaks);
        }
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattlePendingReal);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.Equal(5, pair[0].Ships.Count);
        Assert.Equal(5, pair[1].Ships.Count);

        // Runtime dematerialized both: far contact auto-battles as soon as both are unpinned.
        Assert.All(pair[0].Ships, s => s.IsPinned = false);
        Assert.All(pair[1].Ships, s => s.IsPinned = false);
        StrategySim.Tick(state, ctx);
        Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.Empty(state.PendingPairs);
        Assert.True(state.Fleets.Count <= 2);
    }

    [Fact]
    public void PendingBreak_AnchorReturnsDuringBreaking_ClosesAndRematerializesAfterCooldown()
    {
        StrategyState state = BaseState();
        FleetRecord[] pair = OutOfZonePair(state, pinned: true);
        WorldVector2 far = new WorldVector2(0f, 0f);
        WorldVector2 near = new WorldVector2(101_000f, 100_000f);
        StrategyTickContext ctx = Ctx(near);
        StrategySim.Tick(state, ctx);
        Assert.Contains("F1:F2", state.PendingPairs);

        // Camera leaves for the full grace window -> breaking + cooldown.
        ctx.PlayerAnchors[0] = far;
        for (int i = 0; i < StrategyConstants.PendingBreakGraceTicks; i++) StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:F2" }, state.PendingBreaks.ToArray());
        long cooldownUntil = pair[0].NextBattleTick;

        // Camera returns while the pair is still breaking (ships pinned): it stays breaking, not re-armed.
        ctx.PlayerAnchors[0] = near;
        StrategySim.Tick(state, ctx);
        Assert.Contains("F1:F2", state.PendingBreaks);
        Assert.Contains("F1:F2", state.PendingPairs);

        // Runtime force-dematerializes both sides; Core closes the broken pair even though the anchor is back.
        Assert.All(pair[0].Ships, s => s.IsPinned = false);
        Assert.All(pair[1].Ships, s => s.IsPinned = false);
        StrategySim.Tick(state, ctx);
        Assert.Empty(state.PendingPairs);
        Assert.Empty(state.PendingBreaks);
        Assert.Contains("F1:F2", ctx.BrokenPendingScratch);
        // Not a new pending pair during the transition cooldown (returning anchor does not re-pend it).
        Assert.Equal(1, state.Events.Count(e => e.Kind == StrategyEventKind.BattlePendingReal));

        // Planner may rematerialize both records when the anchor is back (breaking flag is gone).
        var records = new List<PlannerRecord>();
        var pinned = new HashSet<long>();
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord f = state.Fleets[i];
            records.Add(new PlannerRecord
            {
                Kind = StrategyRecordKind.Fleet,
                Id = f.Id,
                Position = f.Position,
                ShipCount = f.Ships.Count,
                IsPendingPair = false,
                IsBreaking = StrategySim.IsUnitInPendingBreak(state, StrategyUnitKey.Text(StrategyRecordKind.Fleet, f.Id))
            });
        }
        MaterializationPlan plan = MaterializationPlanner.Plan(records, pinned, new List<WorldVector2> { near }, StrategyConstants.RealShipBudget, StrategyConstants.MaterializeRadiusMeters, StrategyConstants.DematerializeRadiusMeters);
        Assert.NotEmpty(plan.ToMaterialize);

        // After the cooldown the near contact forms a new pending pair again.
        while (state.Tick <= cooldownUntil) StrategySim.Tick(state, ctx);
        Assert.Contains("F1:F2", state.PendingPairs);
        Assert.Equal(2, state.Events.Count(e => e.Kind == StrategyEventKind.BattlePendingReal));
    }

    [Fact]
    public void StationPair_OutOfZone_GraceBreak_Cooldown_ThenAbstractSiege()
    {
        StrategyState state = BaseState();
        StationRecord station = Station(5, 0, new WorldVector2(100_000f, 100_000f));
        station.IsMaterialized = true;
        state.Stations.Add(station);
        FleetRecord attacker = Fleet(1, 1, new WorldVector2(102_000f, 100_100f), pinned: true, ships: 4);
        attacker.State = FleetState.Attack;
        attacker.TargetStationId = 5;
        attacker.TargetPosition = station.Position;
        state.Fleets.Add(attacker);
        StrategyTickContext ctx = Ctx(new WorldVector2(101_000f, 100_000f));
        StrategySim.Tick(state, ctx);
        Assert.Contains("F1:S5", state.PendingPairs);
        Assert.Equal(1f, station.Health); // real siege only: no abstract damage while materialized

        // Anchors leave: full grace -> breaking + transition cooldown on the fleet, station pair kept.
        ctx.PlayerAnchors[0] = new WorldVector2(0f, 0f);
        for (int i = 0; i < StrategyConstants.PendingBreakGraceTicks; i++) StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:S5" }, state.PendingBreaks.ToArray());
        Assert.Equal(state.Tick + StrategyConstants.RealBattleCooldownTicks, attacker.NextBattleTick);
        Assert.Contains("F1:S5", state.PendingPairs);
        Assert.Equal(1f, station.Health);

        // Runtime dematerializes station + fleet: Core closes the broken pair, abstract siege takes over.
        station.IsMaterialized = false;
        Assert.All(attacker.Ships, s => s.IsPinned = false);
        state.Tick = attacker.NextBattleTick + 1;
        float before = station.Health;
        StrategySim.Tick(state, ctx);
        Assert.Empty(state.PendingPairs);
        Assert.Empty(state.PendingBreaks);
        Assert.Contains("F1:S5", ctx.BrokenPendingScratch);
        Assert.True(station.Health < before, "abstract siege of the dematerialized station must resume");
    }

    // ---------- planner / station planner / tracker / AutoBattle ----------

    [Fact]
    public void Planner_BreakingRecord_ForceDematerialized_BypassingPendingProtection()
    {
        WorldVector2 far = new WorldVector2(100_000f, 0f);
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        var pendingPinned = new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 1, Position = far, ShipCount = 4, IsPendingPair = true };
        var breakingPinned = new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 2, Position = far, ShipCount = 4, IsPendingPair = true, IsBreaking = true };
        var breakingUnpinned = new PlannerRecord { Kind = StrategyRecordKind.Fleet, Id = 3, Position = new WorldVector2(1000f, 0f), ShipCount = 4, IsPendingPair = true, IsBreaking = true };

        MaterializationPlan protectedPlan = MaterializationPlanner.Plan(new[] { pendingPinned }, new[] { MaterializationPlanner.Key(StrategyRecordKind.Fleet, 1) }, anchors, 200, 30_000f, 35_000f);
        Assert.Empty(protectedPlan.ToDematerialize);
        Assert.Empty(protectedPlan.ToMaterialize);

        MaterializationPlan plan = MaterializationPlanner.Plan(
            new[] { pendingPinned, breakingPinned, breakingUnpinned },
            new[] { MaterializationPlanner.Key(StrategyRecordKind.Fleet, 1), MaterializationPlanner.Key(StrategyRecordKind.Fleet, 2) },
            anchors, 200, 30_000f, 35_000f);
        Assert.Contains(plan.ToDematerialize, r => r.Id == 2);
        Assert.DoesNotContain(plan.ToDematerialize, r => r.Id == 1);
        Assert.DoesNotContain(plan.ToMaterialize, r => r.Id == 3);
        Assert.DoesNotContain(plan.ToMaterialize, r => r.Id == 2);
    }

    [Fact]
    public void StationPlanner_BreakingStation_ForceDematerialized_EvenInRange()
    {
        StationRecord breaking = Station(1, 0, new WorldVector2(1000f, 0f));
        breaking.IsMaterialized = true;
        StationRecord normal = Station(2, 0, new WorldVector2(2000f, 0f));
        normal.IsMaterialized = true;
        StationRecord unpinnedBreaking = Station(3, 0, new WorldVector2(1500f, 0f));
        var anchors = new List<WorldVector2> { new WorldVector2(0f, 0f) };
        var stations = new List<StationRecord> { breaking, normal, unpinnedBreaking };

        StationMaterializationPlan normalPlan = StationMaterializationPlanner.Plan(stations, anchors);
        Assert.Empty(normalPlan.ToDematerialize); // both materialized stations are inside the exit radius
        Assert.Contains(normalPlan.ToMaterialize, s => s.Id == 3); // unpinned inside 30 km materializes normally

        StationMaterializationPlan plan = StationMaterializationPlanner.Plan(stations, anchors, busyIds: new[] { 1 }, breakingIds: new[] { 1, 3 });
        Assert.Contains(plan.ToDematerialize, s => s.Id == 1);
        Assert.DoesNotContain(plan.ToDematerialize, s => s.Id == 2);
        Assert.DoesNotContain(plan.ToMaterialize, s => s.Id == 3);
    }

    [Fact]
    public void RealBattleTracker_SilentClose_DropsBattleEvenWithLosses()
    {
        StrategyState state = BaseState();
        FleetRecord a = Fleet(1, 0, new WorldVector2(1000f, 0f), pinned: true);
        FleetRecord b = Fleet(2, 1, new WorldVector2(2000f, 0f), pinned: true);
        state.Fleets.Add(a);
        state.Fleets.Add(b);
        state.PendingPairs.Add("F1:F2");
        var tracker = new RealBattleTracker();
        Func<string, float> strength = key => key == "F1" ? 10f : key == "F2" ? 7f : 0f;
        Func<string, int> faction = key => key == "F1" ? 0 : 1;
        Assert.Empty(tracker.Sync(state, new[] { "F1", "F2" }, strength, faction));
        Assert.Equal(1, tracker.ActiveCount);
        tracker.RecordLoss("F2", 2);
        state.PendingPairs.Clear(); // Core closed the pair after the zone break

        // Without silentClose the separated damaged battle resolves; with silentClose it is handed to
        // the abstract layer silently (no double RealBattleResolved).
        List<RealBattleResolution> silent = tracker.Sync(state, new[] { "F1", "F2" }, strength, faction, new[] { "F1:F2" });
        Assert.Empty(silent);
        Assert.Equal(0, tracker.ActiveCount);

        state.PendingPairs.Add("F1:F2");
        Assert.Empty(tracker.Sync(state, new[] { "F1", "F2" }, strength, faction));
        Assert.Equal(1, tracker.ActiveCount);
        tracker.RecordLoss("F2", 1);
        state.PendingPairs.Clear();
        List<RealBattleResolution> resolved = tracker.Sync(state, new[] { "F1", "F2" }, strength, faction);
        Assert.Single(resolved);
        Assert.Equal("separated", resolved[0].Reason);
        Assert.Equal(0, resolved[0].WinnerFaction);
    }

    [Fact]
    public void RealBattleTracker_SilentClose_DoesNotOpenBattleForBreakingPair()
    {
        StrategyState state = BaseState();
        FleetRecord a = Fleet(1, 0, new WorldVector2(1000f, 0f), pinned: true);
        FleetRecord b = Fleet(2, 1, new WorldVector2(2000f, 0f), pinned: true);
        state.Fleets.Add(a);
        state.Fleets.Add(b);
        state.PendingPairs.Add("F1:F2");
        state.PendingBreaks.Add("F1:F2");
        Func<string, float> strength = key => 10f;
        Func<string, int> faction = key => key == "F1" ? 0 : 1;
        // Control (iceman-02): the tracker itself does not read PendingBreaks - the caller passes
        // PendingBreaks in silentClosePairs. Without it the same pending pair opens a battle.
        var control = new RealBattleTracker();
        Assert.Empty(control.Sync(state, new[] { "F1", "F2" }, strength, faction));
        Assert.Equal(1, control.ActiveCount);

        var tracker = new RealBattleTracker();
        Assert.Empty(tracker.Sync(state, new[] { "F1", "F2" }, strength, faction, new[] { "F1:F2" }));
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public void AutoBattle_ClearsStaleStateBytes_OnBothSides()
    {
        var a = new List<ShipRecord>();
        var b = new List<ShipRecord>();
        for (int i = 0; i < 5; i++)
        {
            ShipRecord sa = Ship(100 + i, 0);
            sa.StateBytes = "AAAA";
            sa.StateBytesVersion = 2;
            a.Add(sa);
            ShipRecord sb = Ship(200 + i, 1);
            sb.StateBytes = "BBBB";
            sb.StateBytesVersion = 2;
            b.Add(sb);
        }
        AutoBattleResult result = AutoBattle.Resolve(a, 0, b, 1, Seed, 10, 1, 2);
        Assert.True(result.LostA + result.LostB > 0);
        Assert.NotEmpty(a);
        Assert.NotEmpty(b);
        foreach (ShipRecord s in a.Concat(b))
        {
            Assert.Null(s.StateBytes);
            Assert.Equal(0, s.StateBytesVersion);
        }
    }

    // ---------- schema v5: migration, validation, prune, clone ----------

    private static JsonObject ToNode(GlobalWarSaveState state) => (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(state))!;

    [Fact]
    public void SchemaV5_MigratesV4_AddsEmptyPendingLists_AndKeepsState()
    {
        GlobalWarSaveState state = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);
        state.WorldSpawned = true;
        int a = state.Strategy!.Fleets[0].Id;
        int b = state.Strategy.Fleets[1].Id;
        string valid = "F" + a + ":F" + b;
        state.Strategy.PendingPairs.Add(valid);
        state.Strategy.PendingPairs.Sort(StringComparer.Ordinal);

        JsonObject v4 = ToNode(state);
        v4["schemaVersion"] = 4;
        JsonObject strategy = (JsonObject)v4["strategy"]!;
        strategy.Remove("pendingGrace");
        strategy.Remove("pendingBreaks");
        Assert.False(strategy.ContainsKey("pendingGrace"));
        Assert.False(strategy.ContainsKey("pendingBreaks"));

        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v4.ToJsonString(), out int original);
        Assert.Equal(4, original);
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Empty(loaded.Strategy!.PendingGrace);
        Assert.Empty(loaded.Strategy.PendingBreaks);
        Assert.Equal(new[] { valid }, loaded.Strategy.PendingPairs.ToArray());
        Assert.Equal(state.Strategy.Fleets.Count, loaded.Strategy.Fleets.Count);
        Assert.Empty(GlobalWarStateRules.ValidateState(loaded));
        Assert.Contains("\"pendingGrace\": []", GlobalWarStateCodec.Serialize(loaded));
        Assert.Contains("\"pendingBreaks\": []", GlobalWarStateCodec.Serialize(loaded));

        // A v4 payload without a strategy object fails explicitly.
        JsonObject missing = (JsonObject)v4.DeepClone();
        missing["strategy"] = null;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(missing.ToJsonString()));
    }

    [Fact]
    public void SchemaV5_MigratesV4_KeepsExistingPendingMeta()
    {
        GlobalWarSaveState state = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);
        state.WorldSpawned = true;
        StrategyState s = state.Strategy!;
        int a = s.Fleets[0].Id;
        int b = s.Fleets[1].Id;
        int c = s.Fleets[2].Id;
        string gracePair = "F" + a + ":F" + b;
        string breakPair = "F" + b + ":F" + c;
        s.PendingPairs.Add(gracePair);
        s.PendingPairs.Add(breakPair);
        s.PendingPairs.Sort(StringComparer.Ordinal);
        s.PendingGrace.Add(new PendingGraceEntry { Pair = gracePair, Ticks = 4 });
        s.PendingBreaks.Add(breakPair);
        s.PendingBreaks.Sort(StringComparer.Ordinal);

        JsonObject v4 = ToNode(state);
        v4["schemaVersion"] = 4;
        // The v4 payload carries the v5 keys already: the migration must not overwrite them.
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(v4.ToJsonString(), out int original);
        Assert.Equal(4, original);
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        PendingGraceEntry grace = Assert.Single(loaded.Strategy!.PendingGrace);
        Assert.Equal(gracePair, grace.Pair);
        Assert.Equal(4, grace.Ticks);
        Assert.Equal(new[] { breakPair }, loaded.Strategy.PendingBreaks.ToArray());
        Assert.Equal(new[] { gracePair, breakPair }, loaded.Strategy.PendingPairs.ToArray());
    }

    [Fact]
    public void SchemaV5_ValidateRejectsBadPendingMeta()
    {
        GlobalWarSaveState state = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);
        StrategyState s = state.Strategy!;
        int a = s.Fleets[0].Id;
        int b = s.Fleets[1].Id;
        string pair = "F" + a + ":F" + b;
        s.PendingPairs.Add(pair);
        s.PendingPairs.Sort(StringComparer.Ordinal);
        var errors = new List<string>();
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Empty(errors);

        // Null lists.
        var nullGrace = ToNode(state);
        nullGrace["strategy"]!["pendingGrace"] = null;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(nullGrace.ToJsonString()));
        var nullBreaks = ToNode(state);
        nullBreaks["strategy"]!["pendingBreaks"] = null;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(nullBreaks.ToJsonString()));

        // Grace ticks out of range.
        s.PendingGrace.Add(new PendingGraceEntry { Pair = pair, Ticks = 0 });
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("invalid ticks"));
        errors.Clear();
        s.PendingGrace[0].Ticks = StrategyConstants.PendingBreakGraceTicks;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("invalid ticks"));
        errors.Clear();
        s.PendingGrace[0].Ticks = -1;
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("invalid ticks"));

        // Unknown pair reference.
        errors.Clear();
        s.PendingGrace[0] = new PendingGraceEntry { Pair = "F999999:F1", Ticks = 1 };
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("unknown pair"));
        errors.Clear();

        // Ordering and duplicates.
        s.PendingGrace[0] = new PendingGraceEntry { Pair = pair, Ticks = 1 };
        s.PendingGrace.Add(new PendingGraceEntry { Pair = pair, Ticks = 2 });
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("not sorted or duplicate"));
        s.PendingGrace.RemoveAt(1);
        errors.Clear();

        // Breaks: sorted/unique, must exist in pending, disjoint from grace.
        s.PendingBreaks.Add(pair);
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("also in pendingGrace"));
        errors.Clear();
        s.PendingGrace.Clear();
        s.PendingBreaks.Add(pair);
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("not sorted or duplicate"));
        errors.Clear();
        s.PendingBreaks.Clear();
        s.PendingBreaks.Add("F999999:F1");
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("unknown pair"));
    }

    [Fact]
    public void SchemaV5_PruneUnknownPendingPairs_CleansMeta_AndCloneCopies()
    {
        GlobalWarSaveState state = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);
        StrategyState s = state.Strategy!;
        int a = s.Fleets[0].Id;
        int b = s.Fleets[1].Id;
        string valid = "F" + a + ":F" + b;
        string unknown = "F" + a + ":F999999";
        s.PendingPairs.Add(valid);
        s.PendingPairs.Add(unknown);
        s.PendingPairs.Sort(StringComparer.Ordinal);
        s.PendingGrace.Add(new PendingGraceEntry { Pair = valid, Ticks = 3 });
        s.PendingGrace.Add(new PendingGraceEntry { Pair = unknown, Ticks = 2 });
        s.PendingGrace.Sort((x, y) => string.CompareOrdinal(x.Pair, y.Pair));
        s.PendingBreaks.Add(unknown);
        s.PendingBreaks.Sort(StringComparer.Ordinal);

        StrategyState clone = s.CloneForSave();
        Assert.Equal(2, clone.PendingGrace.Count);
        Assert.Equal(new[] { unknown }, clone.PendingBreaks.ToArray());
        clone.PendingGrace[0].Ticks = 9;
        Assert.NotEqual(9, s.PendingGrace[0].Ticks);

        Assert.Equal(1, GlobalWarStateRules.PruneUnknownPendingPairs(s));
        Assert.Equal(new[] { valid }, s.PendingPairs.ToArray());
        PendingGraceEntry grace = Assert.Single(s.PendingGrace);
        Assert.Equal(valid, grace.Pair);
        Assert.Empty(s.PendingBreaks);
    }

    [Fact]
    public void SchemaV5_RoundtripPreservesPendingMeta_AndHashIsStable()
    {
        GlobalWarSaveState state = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);
        StrategyState s = state.Strategy!;
        int a = s.Fleets[0].Id;
        int b = s.Fleets[1].Id;
        s.PendingPairs.Add("F" + a + ":F" + b);
        s.PendingPairs.Sort(StringComparer.Ordinal);
        s.PendingBreaks.Add("F" + a + ":F" + b);
        string hashBefore = StrategyHash.Compute(s);
        string json = GlobalWarStateCodec.Serialize(state);
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(json);
        Assert.Equal(hashBefore, StrategyHash.Compute(loaded.Strategy!));
        Assert.Equal(new[] { "F" + a + ":F" + b }, loaded.Strategy!.PendingBreaks.ToArray());

        // Grace tick is a deterministic hash component and must survive the serialize/deserialize roundtrip.
        s.PendingBreaks.Clear();
        s.PendingGrace.Add(new PendingGraceEntry { Pair = "F" + a + ":F" + b, Ticks = 1 });
        string graceHash = StrategyHash.Compute(s);
        Assert.NotEqual(hashBefore, graceHash);
        string graceJson = GlobalWarStateCodec.Serialize(state);
        GlobalWarSaveState graceLoaded = GlobalWarStateCodec.Deserialize(graceJson);
        PendingGraceEntry grace = Assert.Single(graceLoaded.Strategy!.PendingGrace);
        Assert.Equal("F" + a + ":F" + b, grace.Pair);
        Assert.Equal(1, grace.Ticks);
        Assert.Equal(graceHash, StrategyHash.Compute(graceLoaded.Strategy));
        s.PendingGrace[0].Ticks = 2;
        Assert.NotEqual(graceHash, StrategyHash.Compute(s));
    }
}
