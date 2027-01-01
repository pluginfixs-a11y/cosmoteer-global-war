using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using GlobalWar;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Stations;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 8.7 (iteration 034): anchor rules (activation/energy/hold/drop), GlobalWar solar gravity, wrecks
/// (deferred salvage/expiry/cap/overflow), station destroy/rebuild with wreck cargo and schema v6
/// additive backfill/validation.
/// </summary>
public class Stage87Tests
{
    private const ulong Seed = 123456789UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static StrategyState NewState() => StrategyInitializer.Create(Seed, Radius, World.Value);
    private static StrategyTickContext Ctx() => new StrategyTickContext { World = World.Value };
    private static GlobalWarSaveState NewMain() => GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);

    private static void FillAll(StationRecord station, float amount)
    {
        foreach (string key in ResourceCatalog.Ids) station.Inventory[key] = amount;
    }

    private static WorldVector2 V(float x, float y) => new WorldVector2(x, y);

    // ---------- AnchorRules ----------

    [Fact]
    public void Anchor_NeedsFullBattery_ActivatingPullsThenAnchors_AnchoredPins()
    {
        var state = new AnchorState();
        WorldVector2 pos = V(1000f, 0f);
        // Off + no part: velocity untouched, stays Off.
        WorldVector2 v0 = AnchorRules.Step(state, activePart: false, 1f, pos, V(5f, 0f), 1f / 30f, 0.0);
        Assert.Equal(AnchorPhase.Off, state.Phase);
        Assert.Equal(5f, v0.X);
        // Off + low battery: cannot activate.
        WorldVector2 v1 = AnchorRules.Step(state, activePart: true, 0.5f, pos, V(0f, 0f), 1f / 30f, 0.1);
        Assert.Equal(AnchorPhase.Off, state.Phase);
        Assert.Equal(0f, v1.X);
        // Full battery: activation starts at the current position.
        WorldVector2 v2 = AnchorRules.Step(state, activePart: true, 0.9f, pos, V(0f, 0f), 1f / 30f, 0.2);
        Assert.Equal(AnchorPhase.Activating, state.Phase);
        Assert.Equal(0f, v2.X);
        // Away from the anchor point takes 80 m/s toward it (clamped).
        WorldVector2 v3 = AnchorRules.Step(state, activePart: true, 0.9f, V(1300f, 0f), V(0f, 0f), 1f / 30f, 0.3);
        Assert.Equal(AnchorPhase.Activating, state.Phase);
        Assert.Equal(-80f, v3.X, 3);
        // Near the anchor and slow for 3 s -> Anchored.
        for (int i = 0; i < 95; i++)
        {
            AnchorRules.Step(state, activePart: true, 0.9f, pos, V(0f, 0f), 1f / 30f, 1.0 + i / 30.0);
        }
        Assert.Equal(AnchorPhase.Anchored, state.Phase);
        // Anchored: 100 m offset -> strong pull, clamped to 200 m/s.
        WorldVector2 v4 = AnchorRules.Step(state, activePart: true, 0.9f, V(1100f, 0f), V(0f, 0f), 1f / 30f, 5.0);
        Assert.Equal(-200f, v4.X, 3);
        Assert.Equal(AnchorPhase.Anchored, state.Phase);
        Assert.Equal(AnchorRules.AnchoredDrainPerSecond, AnchorRules.DrainRate(state.Phase));
        Assert.Equal(AnchorRules.ActivateDrainPerSecond, AnchorRules.DrainRate(AnchorPhase.Activating));
        Assert.Equal(0f, AnchorRules.DrainRate(AnchorPhase.Off));
    }

    [Fact]
    public void Anchor_DropsHoldOnDeactivate_AndRestartsFromNewPoint_RewindResets()
    {
        var state = new AnchorState();
        for (int i = 0; i < 100; i++)
        {
            AnchorRules.Step(state, true, 1f, V(0f, 0f), V(0f, 0f), 1f / 30f, i / 30.0);
        }
        Assert.Equal(AnchorPhase.Anchored, state.Phase);
        // Toggle off / no battery / destroyed part: Off, no hold, velocity untouched.
        WorldVector2 free = AnchorRules.Step(state, activePart: false, 0f, V(500f, 0f), V(7f, 0f), 1f / 30f, 10.0);
        Assert.Equal(AnchorPhase.Off, state.Phase);
        Assert.Equal(7f, free.X);
        // Re-enable at a new position -> new anchor point there (old point forgotten).
        AnchorRules.Step(state, true, 1f, V(5000f, 0f), V(0f, 0f), 1f / 30f, 11.0);
        Assert.Equal(AnchorPhase.Activating, state.Phase);
        Assert.Equal(5000f, state.AnchorPosition.X);
        // Logical time rewind (QuickLoad/rollback): Off for this tick, and the next tick may re-activate
        // from the new position (review minor: LastNow must follow the rewound clock).
        AnchorRules.Step(state, true, 1f, V(5000f, 0f), V(0f, 0f), 1f / 30f, 1.0);
        Assert.Equal(AnchorPhase.Off, state.Phase);
        AnchorRules.Step(state, true, 1f, V(5000f, 0f), V(0f, 0f), 1f / 30f, 1.5);
        Assert.Equal(AnchorPhase.Activating, state.Phase);
        Assert.Equal(5000f, state.AnchorPosition.X);
    }

    [Fact]
    public void Anchor_NonFiniteInputsFailClosed()
    {
        var state = new AnchorState();
        AnchorRules.Step(state, true, 1f, V(0f, 0f), V(0f, 0f), 1f / 30f, 0.0);
        Assert.Equal(AnchorPhase.Activating, state.Phase);
        WorldVector2 bad = AnchorRules.Step(state, true, 1f, V(float.NaN, 0f), V(0f, 0f), 1f / 30f, 1.0);
        Assert.Equal(AnchorPhase.Off, state.Phase);
        Assert.True(float.IsFinite(bad.X) && float.IsFinite(bad.Y));
        bad = AnchorRules.Step(state, true, 1f, V(0f, 0f), V(float.PositiveInfinity, 0f), 1f / 30f, 2.0);
        Assert.Equal(AnchorPhase.Off, state.Phase);
        bad = AnchorRules.Step(state, true, 1f, V(0f, 0f), V(0f, 0f), float.NaN, 3.0);
        Assert.Equal(AnchorPhase.Off, state.Phase);
        Assert.True(float.IsFinite(bad.X));
        Assert.False(AnchorRules.CanActivate(float.NaN));
        Assert.False(AnchorRules.CanActivate(0.74f));
        Assert.True(AnchorRules.CanActivate(0.75f));
        // Non-finite battery fraction must also break an active hold (review minor).
        var hold = new AnchorState();
        AnchorRules.Step(hold, true, 1f, V(0f, 0f), V(0f, 0f), 1f / 30f, 0.0);
        Assert.Equal(AnchorPhase.Activating, hold.Phase);
        AnchorRules.Step(hold, true, float.NaN, V(0f, 0f), V(0f, 0f), 1f / 30f, 0.5);
        Assert.Equal(AnchorPhase.Off, hold.Phase);
    }

    // ---------- SolarGravityRules ----------

    [Fact]
    public void SolarGravity_LinearFalloff_ZeroBeyondRange_DirectionToSun()
    {
        Assert.Equal(0f, SolarGravityRules.AccelerationAt(60_000f));
        Assert.Equal(0f, SolarGravityRules.AccelerationAt(100_000f));
        Assert.Equal(3f, SolarGravityRules.AccelerationAt(30_000f), 4);
        Assert.Equal(3f, SolarGravityRules.AccelerationAt(5_000f), 4);
        Assert.Equal(1.5f, SolarGravityRules.AccelerationAt(45_000f), 4);
        Assert.Equal(0f, SolarGravityRules.AccelerationAt(float.NaN));
        // Position (45000, 0): pull toward origin (-X), magnitude 1.5.
        WorldVector2 a = SolarGravityRules.AccelerationAt(V(45_000f, 0f));
        Assert.Equal(-1.5f, a.X, 3);
        Assert.Equal(0f, a.Y, 3);
        // Position (0, -45000): pull toward +Y.
        WorldVector2 b = SolarGravityRules.AccelerationAt(V(0f, -45_000f));
        Assert.Equal(0f, b.X, 3);
        Assert.Equal(1.5f, b.Y, 3);
        Assert.Equal(0f, SolarGravityRules.AccelerationAt(V(0f, 0f)).X);
        Assert.Equal(0f, SolarGravityRules.AccelerationAt(V(float.NaN, 1f)).X);
    }

    // ---------- Wrecks ----------

    [Fact]
    public void Wreck_ShipLoss_DeferredSalvageToNearestStation_NoDoubleCredit()
    {
        StrategyState state = NewState();
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        FillAll(station, 100f);
        var ship = new ShipRecord { Id = 51, BlueprintId = "Falconet", Role = ShipRole.Combat, Class = ShipClass.Small, FactionId = 0, Position = station.Position, HealthFraction = 1f };
        ShipCost cost = EconomyRules.GetShipCost(ship.Class, ship.Role, state.Tuning);
        float beforeIron = station.Inventory[ResourceKind.Iron];
        EconomyCycle.RecordShipLosses(state, new[] { ship }, state.Tuning);
        Assert.Single(state.Wrecks!);
        WreckRecord wreck = state.Wrecks![0];
        Assert.Equal(WreckKind.Ship, wreck.Kind);
        Assert.Equal(51, wreck.SourceId);
        float expectedCargo = EconomyRules.Round3(cost.Resources[ResourceKind.Iron] * state.Tuning.SalvageFraction);
        Assert.Equal(expectedCargo, wreck.Cargo[ResourceKind.Iron]);
        Assert.Equal(EconomyRules.Round3(cost.Resources[ResourceKind.Iron] - expectedCargo), state.Economy.Stats[ResourceKind.Iron].Lost);
        Assert.Equal(0f, state.Economy.Stats[ResourceKind.Iron].Recycled);
        Assert.Equal(beforeIron, station.Inventory[ResourceKind.Iron]);
        // Before the delay the wreck is not salvaged yet.
        WreckRules.Tick(state, state.Tuning.WreckSalvageDelayTicks - 1, state.Tuning);
        Assert.Single(state.Wrecks!);
        // At the delay tick it is salvaged by the nearest living station; a second pass changes nothing.
        WreckRules.Tick(state, state.Tuning.WreckSalvageDelayTicks, state.Tuning);
        Assert.Empty(state.Wrecks!);
        Assert.Equal(1, state.Economy.WrecksCreated);
        Assert.Equal(1, state.Economy.WrecksSalvaged);
        Assert.Equal(expectedCargo, state.Economy.Stats[ResourceKind.Iron].Recycled);
        Assert.Equal(EconomyRules.Round3(beforeIron + expectedCargo), station.Inventory[ResourceKind.Iron]);
        WreckRules.Tick(state, state.Tuning.WreckSalvageDelayTicks + 10, state.Tuning);
        Assert.Equal(1, state.Economy.WrecksSalvaged);
        Assert.Equal(expectedCargo, state.Economy.Stats[ResourceKind.Iron].Recycled);
    }

    [Fact]
    public void Wreck_NoLivingStation_ExpiresIntoLost()
    {
        StrategyState state = NewState();
        foreach (StationRecord st in state.Stations) st.DestroyedAtTick = 10;
        state.Tick = 100;
        var ship = new ShipRecord { Id = 52, BlueprintId = "Falconet", Role = ShipRole.Combat, Class = ShipClass.Small, FactionId = 0, Position = V(1000f, 0f), HealthFraction = 1f };
        ShipCost cost = EconomyRules.GetShipCost(ship.Class, ship.Role, state.Tuning);
        EconomyCycle.RecordShipLosses(state, new[] { ship }, state.Tuning);
        Assert.Single(state.Wrecks!);
        WreckRules.Tick(state, 100 + state.Tuning.WreckSalvageDelayTicks, state.Tuning);
        Assert.Single(state.Wrecks!);
        float lostBefore = state.Economy.Stats[ResourceKind.Iron].Lost;
        WreckRules.Tick(state, 100 + state.Tuning.WreckLifetimeTicks, state.Tuning);
        Assert.Empty(state.Wrecks!);
        Assert.Equal(1, state.Economy.WrecksExpired);
        Assert.Equal(cost.Resources[ResourceKind.Iron], state.Economy.Stats[ResourceKind.Iron].Lost, 3);
        Assert.True(lostBefore < state.Economy.Stats[ResourceKind.Iron].Lost);
        Assert.Equal(0f, state.Economy.Stats[ResourceKind.Iron].Recycled);
    }

    [Fact]
    public void Wreck_CapEvictsOldestToLost_AndOverflowCargoIsLostNotRecycled()
    {
        StrategyState state = NewState();
        state.Tuning.MaxWrecks = 3;
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        foreach (StationRecord st in state.Stations) if (st != station) st.DestroyedAtTick = 10;
        FillAll(station, 0f);
        station.Inventory[ResourceKind.Iron] = EconomyRules.OverflowCap;
        for (int i = 0; i < 5; i++)
        {
            WreckRecord? w = WreckRules.AddWreck(state, WreckKind.Ship, i + 1, 0, station.Position, new Dictionary<string, float> { [ResourceKind.Iron] = 10f + i }, i + 1, state.Tuning);
            Assert.NotNull(w);
        }
        Assert.Equal(5, state.Economy.WrecksCreated);
        Assert.Equal(3, state.Wrecks!.Count);
        Assert.Equal(new[] { 3, 4, 5 }, state.Wrecks.Select(w => w.Id).ToArray());
        Assert.Equal(2, state.Economy.WrecksDiscarded);
        Assert.Equal(10f + 11f, state.Economy.Stats[ResourceKind.Iron].Lost, 3); // evicted ids 1 and 2
        // Station stock is at OverflowCap: salvage of wreck 3 adds nothing -> all of it becomes Lost.
        WreckRules.Tick(state, state.Tuning.WreckSalvageDelayTicks + 10, state.Tuning);
        Assert.Empty(state.Wrecks!);
        Assert.Equal(3, state.Economy.WrecksSalvaged);
        Assert.Equal(0f, state.Economy.Stats[ResourceKind.Iron].Recycled);
        Assert.Equal((10f + 11f) + (12f + 13f + 14f), state.Economy.Stats[ResourceKind.Iron].Lost, 3);
    }

    [Fact]
    public void Wreck_CorruptCargoSkipped_ShuffledListSortsAndHashStable()
    {
        var raw = new Dictionary<string, float> { ["iron"] = 2.3456f, ["bogus"] = 5f, ["gold"] = -1f, ["copper"] = float.NaN, ["carbon"] = 0f };
        SortedDictionary<string, float> norm = WreckRules.NormalizeCargo(raw);
        Assert.Single(norm);
        Assert.Equal(2.346f, norm["iron"]);
        Assert.Null(WreckRules.AddWreck(NewState(), WreckKind.Ship, 1, 0, V(0f, 0f), new Dictionary<string, float> { ["bogus"] = 1f }, 1, null));
        Assert.True(WreckRules.TryParseTag(WreckRules.TagFor(42), out int parsed));
        Assert.Equal(42, parsed);
        Assert.False(WreckRules.TryParseTag("globalwar.strat.S42", out _));

        StrategyState a = NewState();
        StrategyState b = NewState();
        foreach (StrategyState s in new[] { a, b })
        {
            WreckRules.AddWreck(s, WreckKind.Station, 1, 0, V(10f, 0f), new Dictionary<string, float> { ["iron"] = 3f }, 5, s.Tuning);
            WreckRules.AddWreck(s, WreckKind.Ship, 2, 1, V(20f, 0f), new Dictionary<string, float> { ["gold"] = 1f }, 6, s.Tuning);
        }
        b.Wrecks!.Reverse();
        b.Tick = 7;
        a.Tick = 7;
        // Tick sorts the shuffled list in place (EnsureSortedLists) and both hashes match.
        StrategyTickContext ctx = Ctx();
        StrategySim.Tick(a, ctx);
        StrategySim.Tick(b, ctx);
        int[] ids = a.Wrecks!.Select(w => w.Id).ToArray();
        Assert.True(ids.SequenceEqual(ids.OrderBy(x => x)));
        Assert.Contains(1, ids);
        Assert.Contains(2, ids);
        Assert.Equal(ids, b.Wrecks!.Select(w => w.Id).ToArray());
        Assert.Equal(StrategyHash.Compute(a), StrategyHash.Compute(b));
    }

    [Fact]
    public void StationDestroy_WreckShareInsuranceRebuild_ThenWreckExpiresBeforeLateSalvage()
    {
        StrategyState state = NewState();
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        FillAll(station, 100f);
        state.Tick = 50;
        StrategySim.MarkStationDestroyedByShip(state, World.Value, station, StrategyFactions.CoalitionB, 50);
        Assert.False(station.IsMaterialized);
        Assert.Equal(37.5f, state.Economy.Stats[ResourceKind.Iron].Lost);
        Assert.Single(state.Wrecks!);
        Assert.Equal(WreckKind.Station, state.Wrecks![0].Kind);
        Assert.Equal(12.5f, state.Wrecks[0].Cargo[ResourceKind.Iron]);
        Assert.Equal(50f, station.InsuranceInventory![ResourceKind.Iron]);
        // Second destroy is idempotent.
        StrategySim.MarkStationDestroyedByShip(state, World.Value, station, StrategyFactions.CoalitionB, 55);
        Assert.Single(state.Wrecks!);
        Assert.Equal(37.5f, state.Economy.Stats[ResourceKind.Iron].Lost);
        // Rebuild after StationRebuildTicks: station back, insurance 30% returned, old wreck expires first.
        station.DestroyedAtTick = 1;
        state.Tick = 10800;
        float recycledBefore = state.Economy.Stats[ResourceKind.Iron].Recycled;
        StrategySim.Tick(state, Ctx());
        Assert.Equal(0, station.DestroyedAtTick);
        Assert.Equal(1f, station.Health);
        Assert.Equal(1, state.War!.Stats!.StationsBuilt);
        Assert.True(state.Economy.Stats[ResourceKind.Iron].Recycled >= recycledBefore + 15f - 0.001f);
        Assert.Equal(1015f, station.Inventory[ResourceKind.Iron]);
        Assert.Equal(1, state.Economy.WrecksExpired);
        // Other tick systems (contacts/battles) may add their own losses in the same tick; the wreck's
        // own 12.5 is already included, so the station's lost share must be at least 50.
        Assert.True(state.Economy.Stats[ResourceKind.Iron].Lost >= 50f - 0.001f);
    }

    [Fact]
    public void Wreck_ExpiryBeatsLateSalvage_WhenStationRebuildsAfterLifetime()
    {
        StrategyState state = NewState();
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        FillAll(station, 100f);
        state.Tick = 50;
        StrategySim.MarkStationDestroyedByShip(state, World.Value, station, StrategyFactions.CoalitionB, 50);
        Assert.Equal(37.5f, state.Economy.Stats[ResourceKind.Iron].Lost);
        // Lifetime 100 ticks: a wreck older than that is lost even if a station becomes live again at tick 200.
        state.Tuning.WreckLifetimeTicks = 100;
        state.Wrecks![0].ExpireTick = state.Wrecks[0].CreatedTick + 100;
        StationRecord other = state.Stations.First(s => s != station && s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        FillAll(other, 0f);
        WreckRules.Tick(state, 200, state.Tuning);
        Assert.Empty(state.Wrecks!);
        Assert.Equal(1, state.Economy.WrecksExpired);
        Assert.Equal(0f, other.Inventory[ResourceKind.Iron]);
        Assert.Equal(50f, state.Economy.Stats[ResourceKind.Iron].Lost, 3);
    }

    // ---------- Schema / validation / clone ----------

    [Fact]
    public void SchemaV6_BackfillsWrecksOnNormalLoad_RoundtripPreservesWrecks()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        Assert.NotNull(s.Wrecks);
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
        // Simulate an 8.6b v6 save: no wrecks/nextWreckId fields at all.
        JsonObject node = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(save))!;
        JsonObject strategy = (JsonObject)node["strategy"]!;
        strategy.Remove("wrecks");
        strategy.Remove("nextWreckId");
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(node.ToJsonString(), out int original);
        Assert.Equal(6, original);
        Assert.NotNull(loaded.Strategy!.Wrecks);
        Assert.Empty(loaded.Strategy.Wrecks!);
        Assert.Equal(1, loaded.Strategy.NextWreckId);
        Assert.Empty(GlobalWarStateRules.ValidateState(loaded));
        // Roundtrip with an actual wreck and counters.
        WreckRules.AddWreck(loaded.Strategy, WreckKind.Station, 7, 1, V(50_000f, 0f), new Dictionary<string, float> { ["iron"] = 4.5f, ["gold"] = 1f }, 3, loaded.Strategy.Tuning);
        loaded.Strategy.Economy.WrecksCreated = 1;
        loaded.Strategy.Tick = 10;
        StrategyState clone = loaded.Strategy.CloneForSave();
        clone.Wrecks![0].Cargo["iron"] = 999f; // deep copy, original untouched
        Assert.Equal(4.5f, loaded.Strategy.Wrecks![0].Cargo["iron"]);
        GlobalWarSaveState again = GlobalWarStateCodec.Deserialize(GlobalWarStateCodec.Serialize(loaded));
        Assert.Single(again.Strategy!.Wrecks!);
        Assert.Equal(7, again.Strategy.Wrecks![0].SourceId);
        Assert.Equal(4.5f, again.Strategy.Wrecks[0].Cargo["iron"]);
        Assert.Equal(1, again.Strategy.Economy.WrecksCreated);
        Assert.Equal(loaded.Strategy.NextWreckId, again.Strategy.NextWreckId);
        Assert.Equal(StrategyHash.Compute(loaded.Strategy), StrategyHash.Compute(again.Strategy));
        Assert.Empty(GlobalWarStateRules.ValidateState(again));
    }

    [Fact]
    public void Validate_RejectsCorruptWrecksAndTuning()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        s.Tick = 10;
        s.Wrecks!.Add(new WreckRecord { Id = 1, Kind = WreckKind.Ship, SourceId = 5, FactionId = 0, Position = V(1000f, 0f), Cargo = new SortedDictionary<string, float> { ["iron"] = 2f }, CreatedTick = 1, ExpireTick = 2 });
        s.NextWreckId = 2;
        // Goldfish major 3: 8.7 conservation (created == salvaged+expired+discarded+active).
        s.Economy!.WrecksCreated = 1;
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
        // ExpireTick >= CreatedTick+1 is enough (tuning change on an old save stays valid).
        s.Wrecks![0].ExpireTick = 2;
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
        s.Wrecks[0].ExpireTick = 1;
        Assert.Contains(GlobalWarStateRules.ValidateState(save), e => e.Contains("expireTick"));
        // Unsorted / duplicate ids.
        s.Wrecks.Add(new WreckRecord { Id = 1, Kind = WreckKind.Ship, SourceId = 6, FactionId = 0, Position = V(1000f, 0f), Cargo = new SortedDictionary<string, float> { ["iron"] = 2f }, CreatedTick = 1, ExpireTick = 5 });
        s.Economy.WrecksCreated = 2;
        Assert.Contains(GlobalWarStateRules.ValidateState(save), e => e.Contains("not strictly sorted"));
        // Unknown resource / bad cargo / faction / ticks / NextWreckId.
        s.Wrecks[0] = new WreckRecord { Id = 5, Kind = (WreckKind)9, SourceId = -1, FactionId = 99, Position = V(1000f, 0f), Cargo = new SortedDictionary<string, float> { ["bogus"] = 1f }, CreatedTick = 20, ExpireTick = 10 };
        s.Wrecks.RemoveAt(1);
        s.Economy.WrecksCreated = 1;
        s.Wrecks![0].Cargo["bogus"] = 1f;
        s.NextWreckId = 1;
        List<string> errors = GlobalWarStateRules.ValidateState(save);
        Assert.Contains(errors, e => e.Contains("unknown resource"));
        Assert.Contains(errors, e => e.Contains("invalid kind"));
        Assert.Contains(errors, e => e.Contains("negative sourceId"));
        Assert.Contains(errors, e => e.Contains("unknown factionId"));
        Assert.Contains(errors, e => e.Contains("createdTick"));
        Assert.Contains(errors, e => e.Contains("nextWreckId"));
        // Null entry / empty cargo.
        s.Wrecks.Add(null!);
        s.Wrecks[0].Cargo.Clear();
        s.Wrecks[0].Cargo["iron"] = 1f;
        errors = GlobalWarStateRules.ValidateState(save);
        Assert.Contains(errors, e => e.Contains("is null"));
        // Tuning ranges.
        GlobalWarSaveState t = NewMain();
        t.Strategy!.Tuning.WreckLifetimeTicks = 0;
        t.Strategy.Tuning.WreckSalvageDelayTicks = -1;
        t.Strategy.Tuning.WreckSalvageRadiusMeters = float.NaN;
        t.Strategy.Tuning.MaxWrecks = 0;
        t.Strategy.Tuning.StationWreckSalvageFraction = 2f;
        List<string> tuningErrors = GlobalWarStateRules.ValidateState(t);
        Assert.Contains(tuningErrors, e => e.Contains("wreckLifetimeTicks"));
        Assert.Contains(tuningErrors, e => e.Contains("wreckSalvageDelayTicks"));
        Assert.Contains(tuningErrors, e => e.Contains("wreckSalvageRadiusMeters"));
        Assert.Contains(tuningErrors, e => e.Contains("maxWrecks"));
        Assert.Contains(tuningErrors, e => e.Contains("stationWreckSalvageFraction"));
    }

    // ---------- Old seam fixes (iceman-03): dropped convoys account ships, mining convoys never freeze ----------

    [Fact]
    public void MiningConvoy_DeadHomeRetargetsOrDrops_AndDroppedShipsCreateWrecks()
    {
        StrategyState state = NewState();
        ConvoyRecord mining = state.Convoys.First(c => c.Kind == ConvoyKind.Mining && !c.IsPlayerCompany);
        int faction = mining.FactionId;
        StationRecord home = state.Stations.First(s => s.Id == mining.FromStationId);
        // Case 1: home dies, another living station of the faction exists -> retargeted, not frozen.
        home.DestroyedAtTick = 10;
        var ctx = Ctx();
        state.Tick = 20;
        StrategySim.Tick(state, ctx);
        if (state.Convoys.Contains(mining))
        {
            Assert.NotEqual(home.Id, mining.FromStationId);
            StationRecord newHome = state.Stations.First(s => s.Id == mining.FromStationId);
            Assert.Equal(0, newHome.DestroyedAtTick);
            Assert.Equal(faction, newHome.FactionId);
        }
        // Case 2: no living station of the faction -> convoy is dropped and its ships are accounted.
        foreach (StationRecord st in state.Stations)
        {
            if (st.FactionId == faction) st.DestroyedAtTick = 10;
        }
        ConvoyRecord victim = state.Convoys.First(c => c.Kind == ConvoyKind.Mining && !c.IsPlayerCompany && c.FactionId == faction && c.Ships.Count > 0);
        int ships = victim.Ships.Count;
        int wreckBefore = state.Wrecks!.Count;
        state.Tick = 30;
        StrategySim.Tick(state, ctx);
        Assert.DoesNotContain(state.Convoys, c => c.Id == victim.Id);
        Assert.True(state.Wrecks!.Count >= wreckBefore + (ships > 0 ? 1 : 0));
        Assert.True(state.Economy.WrecksCreated > 0);
    }

    [Fact]
    public void TradeConvoy_NoEndpointsDrop_RecordsShipLossesInEconomy()
    {
        StrategyState state = NewState();
        ConvoyRecord trade = state.Convoys.First(c => c.Kind == ConvoyKind.Trade && !c.IsPlayerCompany);
        int faction = trade.FactionId;
        foreach (StationRecord st in state.Stations)
        {
            if (st.FactionId == faction || (faction == StrategyFactions.Traders && (st.FactionId == StrategyFactions.CoalitionA || st.FactionId == StrategyFactions.CoalitionB)))
            {
                st.DestroyedAtTick = 10;
            }
        }
        int wrecksBefore = state.Wrecks!.Count;
        state.Tick = 40;
        StrategySim.Tick(state, Ctx());
        Assert.DoesNotContain(state.Convoys, c => c.Id == trade.Id);
        Assert.True(state.Wrecks!.Count > wrecksBefore);
        Assert.True(state.Economy.WrecksCreated > 0);
        Assert.True(state.Economy.Stats.Values.Sum(f => f.Lost) > 0f);
    }

    [Fact]
    public void Wreck_OverflowId_DiscardsCargoToLost_StateStaysValid()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        s.Tick = 10;
        s.NextWreckId = int.MaxValue - 1;
        WreckRecord? first = WreckRules.AddWreck(s, WreckKind.Ship, 1, 0, V(1000f, 0f), new Dictionary<string, float> { ["iron"] = 2f }, 1, s.Tuning);
        Assert.NotNull(first);
        Assert.Equal(int.MaxValue - 1, first!.Id);
        Assert.Equal(int.MaxValue, s.NextWreckId);
        Assert.Equal(1, s.Economy!.WrecksCreated);
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
        float lostBefore = s.Economy.Stats[ResourceKind.Iron].Lost;
        // Id space exhausted: no record, cargo goes to Lost, no phantom WrecksDiscarded, state stays valid.
        WreckRecord? second = WreckRules.AddWreck(s, WreckKind.Ship, 2, 0, V(2000f, 0f), new Dictionary<string, float> { ["iron"] = 3f }, 2, s.Tuning);
        Assert.Null(second);
        Assert.Single(s.Wrecks!);
        Assert.Equal(1, s.Economy.WrecksCreated);
        Assert.Equal(0, s.Economy.WrecksDiscarded);
        Assert.Equal(lostBefore + 3f, s.Economy.Stats[ResourceKind.Iron].Lost, 3);
        Assert.Equal(int.MaxValue, s.NextWreckId);
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
        // maxId == int.MaxValue: fail closed, cargo lost, nothing created.
        StrategyState full = NewState();
        full.Tick = 10;
        full.Wrecks!.Add(new WreckRecord { Id = int.MaxValue, Kind = WreckKind.Ship, SourceId = 1, FactionId = 0, Position = V(1000f, 0f), Cargo = new SortedDictionary<string, float> { ["iron"] = 1f }, CreatedTick = 1, ExpireTick = 7201 });
        full.NextWreckId = int.MaxValue;
        float fullLost = full.Economy!.Stats[ResourceKind.Iron].Lost;
        Assert.Null(WreckRules.AddWreck(full, WreckKind.Ship, 2, 0, V(2000f, 0f), new Dictionary<string, float> { ["iron"] = 4f }, 2, full.Tuning));
        Assert.Single(full.Wrecks!);
        Assert.Equal(0, full.Economy.WrecksCreated);
        Assert.Equal(0, full.Economy.WrecksDiscarded);
        Assert.Equal(fullLost + 4f, full.Economy.Stats[ResourceKind.Iron].Lost, 3);
    }

    [Fact]
    public void Wreck_ConservationMismatch_RejectedByValidate()
    {
        GlobalWarSaveState save = NewMain();
        StrategyState s = save.Strategy!;
        s.Tick = 10;
        WreckRules.AddWreck(s, WreckKind.Ship, 1, 0, V(1000f, 0f), new Dictionary<string, float> { ["iron"] = 2f }, 1, s.Tuning);
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
        s.Economy!.WrecksCreated = 2;
        Assert.Contains(GlobalWarStateRules.ValidateState(save), e => e.Contains("wrecksCreated"));
        s.Economy.WrecksCreated = 1;
        s.Wrecks!.Clear(); // active wreck removed without a matching counter
        Assert.Contains(GlobalWarStateRules.ValidateState(save), e => e.Contains("wrecksCreated"));
        s.Wrecks.Add(new WreckRecord { Id = 1, Kind = WreckKind.Ship, SourceId = 1, FactionId = 0, Position = V(1000f, 0f), Cargo = new SortedDictionary<string, float> { ["iron"] = 2f }, CreatedTick = 1, ExpireTick = 7201 });
        Assert.Empty(GlobalWarStateRules.ValidateState(save));
        s.Economy.WrecksSalvaged = 1;
        Assert.Contains(GlobalWarStateRules.ValidateState(save), e => e.Contains("wrecksCreated"));
    }

    [Fact]
    public void DroppedConvoy_EmitsShipLostPerShip_BeforeConvoyLost()
    {
        StrategyState state = NewState();
        ConvoyRecord trade = state.Convoys.First(c => c.Kind == ConvoyKind.Trade && !c.IsPlayerCompany && c.Ships.Count >= 2);
        int faction = trade.FactionId;
        int id = trade.Id;
        int[] shipIds = trade.Ships.Select(s => s.Id).OrderBy(x => x).ToArray();
        foreach (StationRecord st in state.Stations)
        {
            if (st.FactionId == faction || (faction == StrategyFactions.Traders && (st.FactionId == StrategyFactions.CoalitionA || st.FactionId == StrategyFactions.CoalitionB)))
            {
                st.DestroyedAtTick = 10;
            }
        }
        state.Tick = 40;
        state.Events.Clear();
        StrategySim.Tick(state, Ctx());
        Assert.DoesNotContain(state.Convoys, c => c.Id == id);
        long expectedTick = state.Tick;
        List<StrategyEvent> lost = state.Events.Where(e => e.Kind == StrategyEventKind.ShipLost && e.Summary.Contains("convoy=" + id + " ")).ToList();
        Assert.Equal(shipIds.Length, lost.Count);
        Assert.All(lost, e =>
        {
            Assert.Equal(faction, e.FactionA);
            Assert.Equal(-1, e.FactionB);
            Assert.Equal(expectedTick, e.Tick);
            Assert.StartsWith("ship-lost convoy=" + id + " ship=", e.Summary);
            Assert.EndsWith(" tick=" + expectedTick, e.Summary);
        });
        int[] parsedIds = lost.Select(e => int.Parse(e.Summary.Split("ship=")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture)).OrderBy(x => x).ToArray();
        Assert.Equal(shipIds, parsedIds);
        int convoyLostIndex = state.Events.FindIndex(e => e.Kind == StrategyEventKind.ConvoyRaided && e.Summary.Contains("convoy-lost") && e.Summary.Contains("id=" + id + " "));
        Assert.True(convoyLostIndex >= 0);
        Assert.All(lost, e => Assert.True(state.Events.IndexOf(e) < convoyLostIndex));
    }

    [Fact]
    public void Wreck_CapEnforced_MassDeathOneTick_EvictsOldestToLost()
    {
        StrategyState state = NewState();
        for (int i = 0; i < 70; i++)
        {
            WreckRules.AddWreck(state, WreckKind.Ship, i + 1, 0, V(i, 0f), new Dictionary<string, float> { ["iron"] = 1f }, 100, state.Tuning);
        }
        Assert.Equal(64, state.Wrecks!.Count);
        Assert.Equal(6, state.Economy.WrecksDiscarded);
        Assert.Equal(6f, state.Economy.Stats[ResourceKind.Iron].Lost, 3);
        Assert.Equal(7, state.Wrecks![0].Id);
        Assert.Equal(70, state.Wrecks[^1].Id);
        Assert.Equal(71, state.NextWreckId);
    }

    [Fact]
    public void Wreck_OutsideSalvageRadius_NotSalvaged_ThenExpiresToLost()
    {
        StrategyState state = NewState();
        StationRecord station = state.Stations.First(s => s.FactionId == StrategyFactions.CoalitionA && s.DestroyedAtTick == 0);
        FillAll(station, 100f);
        state.Tick = 50;
        StrategySim.MarkStationDestroyedByShip(state, World.Value, station, StrategyFactions.CoalitionB, 50);
        WreckRecord wreck = state.Wrecks!.First(w => w.Kind == WreckKind.Station);
        foreach (StationRecord st in state.Stations)
        {
            if (st.DestroyedAtTick <= 0 && st.Health > 0f)
            {
                st.Position = V(wreck.Position.X + 400_000f, wreck.Position.Y);
            }
        }
        long salvagedBefore = state.Economy.WrecksSalvaged;
        float recycledBefore = state.Economy.Stats[ResourceKind.Iron].Recycled;
        WreckRules.Tick(state, 1000, state.Tuning);
        Assert.Contains(state.Wrecks!, w => w.Id == wreck.Id);
        Assert.Equal(salvagedBefore, state.Economy.WrecksSalvaged);
        Assert.Equal(recycledBefore, state.Economy.Stats[ResourceKind.Iron].Recycled, 3);
        WreckRules.Tick(state, wreck.ExpireTick, state.Tuning);
        Assert.DoesNotContain(state.Wrecks!, w => w.Id == wreck.Id);
        Assert.Equal(1, state.Economy.WrecksExpired);
    }
}
