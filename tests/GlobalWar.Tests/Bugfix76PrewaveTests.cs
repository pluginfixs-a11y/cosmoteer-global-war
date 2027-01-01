using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using GlobalWar.Core.Combat;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>Bugfix batch for bughunt 7.6-prewave (major/cheap minor findings).</summary>
public class Bugfix76PrewaveTests
{
    private const ulong Seed = 20261231UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    private static ShipRecord Ship(int id, int faction)
    {
        return new ShipRecord
        {
            Id = id,
            BlueprintId = "bp",
            Role = ShipRole.Combat,
            Class = ShipClass.Small,
            FactionId = faction,
            HealthFraction = 1f,
            Supplies = 100f,
            Crew = 10
        };
    }

    private static FleetRecord Fleet(int id, int faction, WorldVector2 pos, bool pinned = false, int ships = 2)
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

    private static GlobalWarSaveState NewMain() => GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);

    private static JsonObject ToNode(GlobalWarSaveState state) => (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(state))!;

    // ---------- iceman-04: v3 migration must not erase nulls of non-stage-6 fields ----------

    [Fact]
    public void MigrateV3_PositionNull_IsRejected_ButStage6NullsStillMigrate()
    {
        var state = NewMain();
        state.WorldSpawned = true;
        JsonObject v3 = ToNode(state);
        v3["schemaVersion"] = 3;
        JsonObject strategy = (JsonObject)v3["strategy"]!;
        strategy["war"] = null;
        strategy["tuning"] = null;
        ((JsonObject)((JsonArray)strategy["fleets"]!)[0]!)["position"] = null;
        Assert.Throws<InvalidDataException>(() => GlobalWarStateCodec.Deserialize(v3.ToJsonString()));

        // Same payload without the corrupt position still migrates v3 -> v5.
        JsonObject ok = ToNode(state);
        ok["schemaVersion"] = 3;
        JsonObject okStrategy = (JsonObject)ok["strategy"]!;
        okStrategy["war"] = null;
        okStrategy["tuning"] = null;
        GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(ok.ToJsonString(), out int original);
        Assert.Equal(3, original);
        Assert.Equal(GlobalWarStateCodec.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.NotNull(loaded.Strategy!.War);
        Assert.NotNull(loaded.Strategy.Tuning);
    }

    [Fact]
    public void ValidateStrategy_RejectsNegativeLastEventId_EvenWithNoEvents()
    {
        GlobalWarSaveState state = NewMain();
        StrategyState s = state.Strategy!;
        s.Events.Clear();
        s.LastEventId = -1;
        var errors = new List<string>();
        GlobalWarStateRules.ValidateStrategy(s, state.Seed, state.World!, errors);
        Assert.Contains(errors, e => e.Contains("lastEventId is negative"));
        // iceman-03: the load/validate path (ValidateState) rejects it too.
        Assert.Contains(GlobalWarStateRules.ValidateState(state), e => e.Contains("lastEventId is negative"));
    }

    [Fact]
    public void ValidateDelta_WhitespacePayload_IsInvalidPayload()
    {
        var delta = new StrategyDelta
        {
            Seq = 1,
            BaseSeq = 0,
            Tick = 1,
            Ops = new List<StrategyDeltaOp> { new StrategyDeltaOp { Op = StrategyDeltaOpKind.Upsert, EntityKind = StrategyEntityKind.Fleet, Id = 1, Json = "   " } }
        };
        StrategyReject? reject = StrategyAuthority.ValidateDelta(delta, 0);
        Assert.NotNull(reject);
        Assert.Equal(StrategyRejectReason.InvalidPayload, reject!.Reason);
    }

    // ---------- iceman-12: CloneForSave with null reputation ----------

    [Fact]
    public void CloneForSave_NullReputation_DoesNotThrow()
    {
        StrategyState state = BaseState();
        state.Factions = new FactionState { Reputation = null! };
        StrategyState clone = state.CloneForSave();
        Assert.NotNull(clone.Factions);
        Assert.NotNull(clone.Factions.Reputation);
        Assert.Empty(clone.Factions.Reputation);
    }

    // ---------- iceman-13: tunnel endpoint reuse + neutral sector description ----------

    [Fact]
    public void WorldValidate_DetectsEndpointReuseAfterEarlierDuplicate()
    {
        WorldModel model = WorldGenerator.Generate(Seed, Radius);
        Assert.True(model.TunnelCandidates.Count >= 3);
        TunnelPair t0 = model.TunnelCandidates[0];
        TunnelPair t1 = model.TunnelCandidates[1];
        TunnelPair t2 = model.TunnelCandidates[2];
        // (A0,B0) marks A0,B0; (A0,B1) reuses A0 (B1 must still be marked); (B1,B2) reuses B1.
        model.TunnelCandidates = new List<TunnelPair>
        {
            new TunnelPair { Id = 901, AId = t0.AId, BId = t0.BId, A = t0.A, B = t0.B },
            new TunnelPair { Id = 902, AId = t0.AId, BId = t1.BId, A = t0.A, B = t1.B },
            new TunnelPair { Id = 903, AId = t1.BId, BId = t2.BId, A = t1.B, B = t2.B }
        };
        List<string> errors = WorldGenerator.Validate(model);
        Assert.Contains(errors, e => e.Contains("tunnel pair 903") && e.Contains("reuses an endpoint"));
    }

    [Fact]
    public void MapDescription_NeutralControl_IsNeutralNotControlledByNeutral()
    {
        var control = new[] { new MapInfoControlShare { FactionId = FactionNeutralForTest, Percent = 100, Fraction = 1f } };
        MapDescription description = MapDescriptions.ForSector(1, 2, SectorVisibility.Visible, SectorClass.Neutral, control, 3);
        Assert.Contains("DescSectorNeutral", description.Key);
        Assert.DoesNotContain("DescSectorControlled", description.Key);
        Assert.Equal(3, description.Args.Length);
    }

    private const int FactionNeutralForTest = -1;

    // ---------- iceman-06: combat rules non-finite ----------

    [Fact]
    public void CombatRules_NonFiniteInputs_FailSafe()
    {
        Assert.Equal(0f, CombatRules.SunHeatScale(float.NegativeInfinity));
        Assert.Equal(0f, CombatRules.SunHeatScale(float.PositiveInfinity));
        Assert.Equal(0f, CombatRules.SunHeatScale(float.NaN));
        Assert.Equal(1f, CombatRules.BeamRangeT(float.NegativeInfinity));
        Assert.Equal(1f, CombatRules.BeamRangeT(float.NaN));
        Assert.Equal(CombatRules.MinRangeDamageFraction, CombatRules.LerpFullToOnePercent(float.NegativeInfinity));
    }

    // ---------- iceman-11: station pending pair lock and cooldown ----------

    [Fact]
    public void TickContacts_FleetInStationPendingPair_SkipsAbstractAutoBattleOfOtherContact()
    {
        StrategyState state = BaseState();
        state.Tick = 10;
        StationRecord station = Station(5, 1, new WorldVector2(0f, 1000f));
        station.IsMaterialized = true;
        state.Stations.Add(station);
        FleetRecord attacker = Fleet(1, 0, new WorldVector2(0f, 0f));
        attacker.State = FleetState.Attack;
        attacker.TargetStationId = 5;
        state.Fleets.Add(attacker);
        FleetRecord other = Fleet(2, 1, new WorldVector2(1000f, 0f));
        state.Fleets.Add(other);
        state.PendingPairs.Add("F1:S5");
        var ctx = new StrategyTickContext { World = World.Value };
        ctx.PlayerAnchors.Add(new WorldVector2(0f, 0f)); // in zone: no grace accumulation (iceman-02)
        for (int i = 0; i < 3; i++) StrategySim.Tick(state, ctx);
        Assert.Equal(new[] { "F1:S5" }, state.PendingPairs.ToArray()); // iceman-02: F1:F2 is not opened
        Assert.Empty(state.PendingGrace);
        Assert.Empty(state.PendingBreaks);
        Assert.DoesNotContain(state.Events, e => e.Kind == StrategyEventKind.BattleResolved);
        Assert.Equal(2, attacker.Ships.Count);
        Assert.Equal(2, other.Ships.Count);
    }

    [Fact]
    public void TickContacts_StationPendingPair_KeepBlockRespectsFleetCooldown()
    {
        StrategyState state = BaseState();
        state.Tick = 10;
        StationRecord station = Station(5, 1, new WorldVector2(0f, 0f));
        station.IsMaterialized = true;
        state.Stations.Add(station);
        FleetRecord attacker = Fleet(1, 0, new WorldVector2(0f, 500f), pinned: true);
        attacker.State = FleetState.Attack;
        attacker.TargetStationId = 5;
        attacker.NextBattleTick = 1000;
        state.Fleets.Add(attacker);
        state.PendingPairs.Add("F1:S5");
        var ctx = new StrategyTickContext { World = World.Value };
        ctx.PlayerAnchors.Add(new WorldVector2(0f, 0f));
        StrategySim.Tick(state, ctx);
        Assert.DoesNotContain("F1:S5", state.PendingPairs);

        // A 7.6 breaking station pair stays pending despite the fleet cooldown: the station contact
        // branch keeps it in nearPairs while it is in PendingBreaks (never dropped by the keep-block).
        state.PendingPairs.Add("F1:S5");
        state.PendingBreaks.Add("F1:S5");
        StrategySim.Tick(state, ctx);
        Assert.Contains("F1:S5", state.PendingPairs);
        Assert.Contains("F1:S5", state.PendingBreaks);
    }

    // ---------- iceman-14: capitulation convoy retarget only for pirates; pending guards ----------

    private static StrategyState CapitulationState()
    {
        StrategyState state = BaseState();
        state.Tuning.CapitulationHoldTicks = 1;
        state.Tuning.MinCapitulationTick = 0;
        state.Tuning.CapitulationControlShare = 0.4f;
        state.Stations.Add(Station(1, 1, new WorldVector2(1000f, 0f)));
        state.Stations.Add(Station(2, 1, new WorldVector2(2000f, 0f)));
        state.Stations.Add(Station(3, 1, new WorldVector2(3000f, 0f)));
        return state;
    }

    [Fact]
    public void Capitulation_WinnerConvoy_KeepsEndpoints_ConvertedConvoyRetargetsToPirate()
    {
        StrategyState state = CapitulationState();
        // A loser station far from the convoy becomes a pirate station after capitulation.
        state.Stations.Add(Station(10, 0, new WorldVector2(80_000f, 0f)));
        var winnerConvoy = new ConvoyRecord
        {
            Id = 1,
            FactionId = 1,
            Kind = ConvoyKind.Trade,
            Position = new WorldVector2(0f, 0f),
            FromStationId = 1,
            ToStationId = 999, // missing endpoint: must NOT be redirected to a pirate station
            State = ConvoyState.EnRoute,
            Ships = new List<ShipRecord> { Ship(501, 1) }
        };
        var loserConvoy = new ConvoyRecord
        {
            Id = 2,
            FactionId = 0,
            Kind = ConvoyKind.Trade,
            Position = new WorldVector2(0f, 0f),
            FromStationId = 1, // winner station: invalid for the converted pirate convoy
            ToStationId = 2,
            State = ConvoyState.EnRoute,
            Ships = new List<ShipRecord> { Ship(502, 0) }
        };
        state.Convoys.Add(winnerConvoy);
        state.Convoys.Add(loserConvoy);
        WarSystem.Tick(state, World.Value, 1);
        Assert.True(state.War.CoalitionACapitulated);
        Assert.Equal(1, winnerConvoy.FactionId);
        Assert.Equal(1, winnerConvoy.FromStationId);
        Assert.Equal(999, winnerConvoy.ToStationId);
        Assert.Equal(FactionModel.Pirates, loserConvoy.FactionId);
        Assert.Equal(10, loserConvoy.FromStationId);
        // Only one pirate station exists and it is excluded for the other endpoint, so To stays 2
        // (a non-pirate endpoint of the converted convoy, same as before the fix).
        Assert.Equal(2, loserConvoy.ToStationId);
    }

    [Fact]
    public void Capitulation_PinnedFleetInPendingPair_DropsHuntKeepsBattleState()
    {
        StrategyState state = CapitulationState();
        FleetRecord pinnedLoser = Fleet(1, 0, new WorldVector2(1000f, 0f), pinned: true);
        pinnedLoser.State = FleetState.Attack;
        pinnedLoser.TargetStationId = 2;
        pinnedLoser.HuntPlayer = true;
        pinnedLoser.ConvoyResponseUntilTick = 999;
        FleetRecord enemy = Fleet(2, 1, new WorldVector2(1500f, 0f));
        state.Fleets.Add(pinnedLoser);
        state.Fleets.Add(enemy);
        state.PendingPairs.Add("F1:F2");
        WarSystem.Tick(state, World.Value, 1);
        Assert.True(state.War.CoalitionACapitulated);
        // 036 (iceman-b7 major): the active real-battle State stays, but the O-10 hunt/target fields
        // are dropped even while the pair is pending (StrategicAI never cleans them for a loser).
        Assert.Equal(FleetState.Attack, pinnedLoser.State);
        Assert.Equal(0, pinnedLoser.TargetStationId);
        Assert.False(pinnedLoser.HuntPlayer);
        Assert.Null(pinnedLoser.TargetPosition);
        Assert.Equal(0, pinnedLoser.LastOrderTick);
        Assert.Equal(0, pinnedLoser.ConvoyResponseUntilTick);
    }
}
