using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using GlobalWar;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Tunnels;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 8.6a (iteration 032): tunnel spike pure rules - capsule geometry, gate ownership/activity,
/// combined drag cap (boost + tunnel), auto-cancel suppression, config v3 and migration v2->v3.
/// </summary>
public class Stage86Tests
{
    private static WorldModel World(ulong seed = 123456789UL, float radius = 425_000f) => WorldGenerator.Generate(seed, radius);

    private static StationRecord Gate(int stationId, int? pointId, int faction, float health = 1f, long destroyedTick = 0)
    {
        return new StationRecord
        {
            Id = stationId,
            StrategicPointId = pointId,
            Kind = StrategicPointKind.Hub,
            FactionId = faction,
            Position = new WorldVector2(stationId * 1000f, 0f),
            Health = health,
            DestroyedAtTick = destroyedTick
        };
    }

    private static StrategyState StateWith(params StationRecord[] stations)
    {
        var state = new StrategyState { Seed = 123456789UL, Tick = 10 };
        state.Stations.AddRange(stations);
        return state;
    }

    // ---------- Geometry ----------

    [Fact]
    public void Contains_InsideAxisAndBoundary_BothDirections()
    {
        var a = new WorldVector2(0f, 0f);
        var b = new WorldVector2(10_000f, 0f);
        const float radius = 2000f;

        Assert.True(TunnelRules.Contains(new WorldVector2(5000f, 0f), radius, a, b));
        Assert.True(TunnelRules.Contains(new WorldVector2(5000f, 1999f), radius, a, b));
        Assert.True(TunnelRules.Contains(new WorldVector2(0f, 0f), radius, a, b));
        Assert.True(TunnelRules.Contains(new WorldVector2(10_000f, 0f), radius, a, b));
        Assert.True(TunnelRules.Contains(new WorldVector2(5000f, -2000f), radius, a, b));

        // Outside the capsule ends (projection beyond A or B) and beyond the radius.
        Assert.False(TunnelRules.Contains(new WorldVector2(-1f, 0f), radius, a, b));
        Assert.False(TunnelRules.Contains(new WorldVector2(10_001f, 0f), radius, a, b));
        Assert.False(TunnelRules.Contains(new WorldVector2(5000f, 2000.5f), radius, a, b));

        // Reverse direction B->A gives the same capsule.
        Assert.True(TunnelRules.Contains(new WorldVector2(5000f, 100f), radius, b, a));
        Assert.False(TunnelRules.Contains(new WorldVector2(-1f, 0f), radius, b, a));
    }

    [Fact]
    public void Contains_DegenerateAndNonFinite_ReturnsFalse()
    {
        var a = new WorldVector2(0f, 0f);
        var b = new WorldVector2(10_000f, 0f);
        Assert.False(TunnelRules.Contains(new WorldVector2(100f, 0f), 2000f, a, a));
        Assert.False(TunnelRules.Contains(new WorldVector2(float.NaN, 0f), 2000f, a, b));
        Assert.False(TunnelRules.Contains(new WorldVector2(100f, 0f), float.NaN, a, b));
        Assert.False(TunnelRules.Contains(new WorldVector2(100f, 0f), 50f, a, b)); // radius below MinRadiusMeters
        Assert.False(TunnelRules.Contains(new WorldVector2(100f, 0f), 60000f, a, b)); // radius above MaxRadiusMeters
        Assert.False(TunnelRules.Contains(new WorldVector2(100f, 0f), 2000f, new WorldVector2(float.PositiveInfinity, 0f), b));
        Assert.False(TunnelRules.Contains((TunnelPair?)null, new WorldVector2(100f, 0f), 2000f));
    }

    [Fact]
    public void DistanceAlong_And_DirectionSign()
    {
        var a = new WorldVector2(0f, 0f);
        var b = new WorldVector2(1000f, 0f);
        float distSq = TunnelRules.DistanceToSegmentSq(new WorldVector2(250f, 30f), a, b, out float along);
        Assert.Equal(250f, along, 3);
        Assert.Equal(900f, distSq, 1);

        float beyond = TunnelRules.DistanceToSegmentSq(new WorldVector2(-100f, 0f), a, b, out float alongNeg);
        Assert.Equal(-100f, alongNeg, 3);
        Assert.Equal(10_000f, beyond, 0);

        Assert.Equal(1000f, TunnelRules.Length(a, b), 3);
        Assert.Equal(0f, TunnelRules.Length(a, a), 3);

        Assert.Equal(1, TunnelRules.DirectionSign(new WorldVector2(10f, 0f), a, b));
        Assert.Equal(-1, TunnelRules.DirectionSign(new WorldVector2(-10f, 0f), a, b));
        Assert.Equal(0, TunnelRules.DirectionSign(new WorldVector2(0f, 10f), a, b));
        Assert.Equal(0, TunnelRules.DirectionSign(new WorldVector2(float.NaN, 0f), a, b));
    }

    // ---------- Activity / ownership / destruction ----------

    [Fact]
    public void IsTunnelActive_BothGatesAliveSameFaction_True()
    {
        WorldModel world = World();
        var tunnel = new TunnelPair { Id = 0, AId = 11, BId = 22 };
        foreach (int faction in new[] { 0, 1, 3, 4, 5 })
        {
            StrategyState state = StateWith(Gate(1, 11, faction), Gate(2, 22, faction));
            Assert.True(TunnelRules.IsTunnelActive(state, world, tunnel));
        }
        // Extra stations of other factions do not matter.
        StrategyState mixed = StateWith(Gate(1, 11, 1), Gate(2, 22, 1), Gate(3, 33, 0), Gate(4, null, 0));
        Assert.True(TunnelRules.IsTunnelActive(mixed, world, tunnel));
    }

    [Fact]
    public void IsTunnelActive_InvalidOwnershipOrState_False()
    {
        WorldModel world = World();
        var tunnel = new TunnelPair { Id = 0, AId = 11, BId = 22 };

        Assert.False(TunnelRules.IsTunnelActive(null, world, tunnel));
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 0), Gate(2, 22, 0)), null, tunnel));
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 0), Gate(2, 22, 0)), world, null));
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 0)), world, tunnel)); // one gate missing
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 0), Gate(2, 22, 1)), world, tunnel)); // captured by other faction
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 2), Gate(2, 22, 2)), world, tunnel)); // pirates
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, -1), Gate(2, 22, -1)), world, tunnel)); // neutral
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 0, health: 0f), Gate(2, 22, 0)), world, tunnel));
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 0, health: float.NaN), Gate(2, 22, 0)), world, tunnel));
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 0, destroyedTick: 5), Gate(2, 22, 0)), world, tunnel));
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 0), Gate(2, 11, 0)), world, tunnel)); // duplicate gate A
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, 11, 0), Gate(2, 22, 0)), world, new TunnelPair { Id = 1, AId = 11, BId = 11 }));
        Assert.False(TunnelRules.IsTunnelActive(StateWith(Gate(1, null, 0), Gate(2, null, 0)), world, tunnel));
    }

    [Fact]
    public void IsTunnelActive_GeneratedWorldCandidates_WorkWhenBothGatesOwned()
    {
        WorldModel world = World();
        Assert.InRange(world.TunnelCandidates.Count, 2, 4);
        var state = new StrategyState { Seed = 123456789UL, Tick = 1 };
        var tunnel = world.TunnelCandidates[0];
        state.Stations.Add(Gate(1, tunnel.AId, 0));
        state.Stations.Add(Gate(2, tunnel.BId, 0));
        Assert.True(TunnelRules.IsTunnelActive(state, world, tunnel));
        // Two candidate pairs can be active at the same time; each is independent.
        var other = world.TunnelCandidates[1];
        state.Stations.Add(Gate(3, other.AId, 1));
        Assert.True(TunnelRules.IsTunnelActive(state, world, tunnel));
        Assert.False(TunnelRules.IsTunnelActive(state, world, other));
        state.Stations.Add(Gate(4, other.BId, 1));
        Assert.True(TunnelRules.IsTunnelActive(state, world, other));
    }

    // ---------- Effective drag loss ----------

    [Fact]
    public void EffectiveDragLoss_Cases()
    {
        // Outside a tunnel: pure boost factor (1/target^3).
        Assert.Equal(1.0, TunnelRules.EffectiveDragLoss(1.0, 10.0, false), 9);
        Assert.Equal(8.0, TunnelRules.EffectiveDragLoss(0.5, 10.0, false), 9); // Charging slowdown untouched outside corridor
        Assert.Equal(0.001, TunnelRules.EffectiveDragLoss(10.0, 5.0, false), 9); // Active x10 outside corridor

        // Inside a tunnel: max(boostTarget, tunnelScale), separate cap, never multiplied.
        Assert.Equal(1.0 / 8000.0, TunnelRules.EffectiveDragLoss(1.0, 20.0, true), 12);
        Assert.Equal(1.0 / 1000.0, TunnelRules.EffectiveDragLoss(1.0, 10.0, true), 12);
        Assert.Equal(1.0 / 125.0, TunnelRules.EffectiveDragLoss(1.0, 5.0, true), 12);
        Assert.Equal(1.0 / 8000.0, TunnelRules.EffectiveDragLoss(10.0, 20.0, true), 12); // boost x10 inside x20 -> cap x20
        Assert.Equal(1.0 / 1000.0, TunnelRules.EffectiveDragLoss(10.0, 5.0, true), 12); // boost x10 inside x5 -> x10
        Assert.Equal(1.0 / 1000.0, TunnelRules.EffectiveDragLoss(0.5, 10.0, true), 12); // Charging inside x10 -> tunnel wins

        // Clamps: tunnelScale < 1 -> 1, > 20 -> 20; boostTarget < 0.01 -> 0.01.
        Assert.Equal(1.0, TunnelRules.EffectiveDragLoss(1.0, 0.1, true), 9);
        Assert.Equal(1.0 / 8000.0, TunnelRules.EffectiveDragLoss(1.0, 99.0, true), 12);
        Assert.Equal(1_000_000.0, TunnelRules.EffectiveDragLoss(0.0, 1.0, false), 3); // target clamped to 0.01 like BoostTimers

        // Non-finite -> 1.
        Assert.Equal(1.0, TunnelRules.EffectiveDragLoss(double.NaN, 10.0, true), 9);
        Assert.Equal(1.0, TunnelRules.EffectiveDragLoss(1.0, double.PositiveInfinity, true), 9);
    }

    [Fact]
    public void SuppressAutoCancel_OnlyWhenEnabledAndInside()
    {
        Assert.False(TunnelRules.SuppressAutoCancel(false, true));
        Assert.False(TunnelRules.SuppressAutoCancel(true, false));
        Assert.False(TunnelRules.SuppressAutoCancel(false, false));
        Assert.True(TunnelRules.SuppressAutoCancel(true, true));
    }

    [Fact]
    public void SuperEngineSpeedFactor_FoldsThrustIntoEffectiveTunnelLoss()
    {
        // 8.6a decision B: cbrt((normal + super) / normal), no super engines or no normal thrust -> 1.
        Assert.Equal(1.0, TunnelRules.SuperEngineSpeedFactor(0.0, 100.0), 9);
        Assert.Equal(1.0, TunnelRules.SuperEngineSpeedFactor(7500.0, 0.0), 9);
        Assert.Equal(1.0, TunnelRules.SuperEngineSpeedFactor(double.NaN, 100.0), 9);
        Assert.Equal(2.0, TunnelRules.SuperEngineSpeedFactor(700.0, 100.0), 9); // cbrt(8)
        double probeFactor = TunnelRules.SuperEngineSpeedFactor(7500.0, 685.0);
        Assert.InRange(probeFactor, 2.2, 2.3);
        Assert.Equal(TunnelRules.MaxSuperEngineFactor, TunnelRules.SuperEngineSpeedFactor(1e9, 1.0), 9);

        // x10 tunnel with super factor ~2.22 -> effective target ~22.2, far below boost target 7 alone.
        double loss = TunnelRules.EffectiveDragLoss(1.0, 10.0, probeFactor, true);
        Assert.Equal(1.0 / Math.Pow(10.0 * probeFactor, 3.0), loss, 12);
        Assert.True(loss < TunnelRules.EffectiveDragLoss(7.0, 10.0, 1.0, false));
        // Boost x7 inside x10 tunnel uses max(7, 10 * factor) -> tunnel wins.
        Assert.Equal(loss, TunnelRules.EffectiveDragLoss(7.0, 10.0, probeFactor, true), 12);
        // Outside the tunnel the super factor is ignored.
        Assert.Equal(1.0 / 343.0, TunnelRules.EffectiveDragLoss(7.0, 10.0, probeFactor, false), 12);
        // Non-finite super factor falls back to 1; factor clamped to MaxSuperEngineFactor.
        Assert.Equal(1.0 / 1000.0, TunnelRules.EffectiveDragLoss(1.0, 10.0, double.NaN, true), 12);
        Assert.Equal(1.0 / Math.Pow(10.0 * TunnelRules.MaxSuperEngineFactor, 3.0), TunnelRules.EffectiveDragLoss(1.0, 10.0, 99.0, true), 12);
    }

    [Fact]
    public void Rules_AreDeterministic_AndOrderIndependent()
    {
        var a = new WorldVector2(0f, 0f);
        var b = new WorldVector2(50_000f, 25_000f);
        var points = new[]
        {
            new WorldVector2(1000f, 500f),
            new WorldVector2(49_000f, 24_500f),
            new WorldVector2(70_000f, 0f),
            new WorldVector2(-500f, 100f),
            new WorldVector2(25_000f, 12_500f)
        };
        var forward = new bool[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            forward[i] = TunnelRules.Contains(points[i], 2000f, a, b);
        }
        for (int i = points.Length - 1; i >= 0; i--)
        {
            Assert.Equal(forward[i], TunnelRules.Contains(points[i], 2000f, a, b));
        }
        Assert.Equal(TunnelRules.EffectiveDragLoss(10.0, 20.0, true), TunnelRules.EffectiveDragLoss(10.0, 20.0, true));
    }

    // ---------- Config v4 / TunnelsConfig ----------

    [Fact]
    public void ConfigV3_TunnelsDefaults_Validate_RoundTrip()
    {
        var cfg = new GlobalWarConfig { ConfigVersion = 5 };
        Assert.Empty(GlobalWarConfigIO.ValidateAll(cfg));
        Assert.True(cfg.Tunnels.Enabled);
        Assert.Equal(10.0, cfg.Tunnels.SpeedMultiplier, 6);
        Assert.Equal(2000f, cfg.Tunnels.CorridorRadiusMeters, 3);
        Assert.Equal(1.0f, cfg.Tunnels.TelemetryIntervalSeconds, 3);

        cfg.Tunnels.Enabled = true;
        cfg.Tunnels.SpeedMultiplier = 20.0;
        cfg.Tunnels.CorridorRadiusMeters = 5000f;
        cfg.Tunnels.TelemetryIntervalSeconds = 0.5f;
        Assert.Empty(GlobalWarConfigIO.ValidateAll(cfg));
        var clone = GlobalWarConfigIO.Clone(cfg);
        Assert.True(clone.Tunnels.Enabled);
        Assert.Equal(20.0, clone.Tunnels.SpeedMultiplier, 6);
        Assert.Equal(5000f, clone.Tunnels.CorridorRadiusMeters, 3);
        Assert.Equal(0.5f, clone.Tunnels.TelemetryIntervalSeconds, 3);
    }

    [Fact]
    public void ConfigV3_TunnelsValidate_RejectsOutOfRangeAndNonFinite()
    {
        var bad = new TunnelsConfig { SpeedMultiplier = 0.5 };
        Assert.NotEmpty(bad.Validate());
        bad = new TunnelsConfig { SpeedMultiplier = 20.5 };
        Assert.NotEmpty(bad.Validate());
        bad = new TunnelsConfig { SpeedMultiplier = double.NaN };
        Assert.NotEmpty(bad.Validate());
        bad = new TunnelsConfig { CorridorRadiusMeters = 99f };
        Assert.NotEmpty(bad.Validate());
        bad = new TunnelsConfig { CorridorRadiusMeters = 50001f };
        Assert.NotEmpty(bad.Validate());
        bad = new TunnelsConfig { CorridorRadiusMeters = float.PositiveInfinity };
        Assert.NotEmpty(bad.Validate());
        bad = new TunnelsConfig { TelemetryIntervalSeconds = 0f };
        Assert.NotEmpty(bad.Validate());
        bad = new TunnelsConfig { TelemetryIntervalSeconds = float.NaN };
        Assert.NotEmpty(bad.Validate());

        var cfg = new GlobalWarConfig { ConfigVersion = 3 };
        cfg.Tunnels.SpeedMultiplier = 50.0;
        Assert.NotEmpty(GlobalWarConfigIO.ValidateAll(cfg));
    }

    [Fact]
    public void ConfigV3_Load_V2KeepsExplicitFalse_PersistsMigration_RejectsNonFiniteJson()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw86-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "globalwar.json");

            // v2 -> v5 migration keeps explicit AiBoostEnabled=false and defaults Tunnels on (8.6b).
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Limits\":{},\"Boost\":{\"AiBoostEnabled\":false,\"Hotkey\":\"J\"}}");
            var logs = new List<string>();
            GlobalWarConfig migrated = GlobalWarConfigIO.LoadOrCreate(path, logs.Add);
            Assert.Equal(5, migrated.ConfigVersion);
            Assert.False(migrated.Boost.AiBoostEnabled);
            Assert.Equal("J", migrated.Boost.Hotkey);
            Assert.True(migrated.Tunnels.Enabled);
            Assert.Contains(logs, l => l.Contains("CONFIG migrated", StringComparison.Ordinal));
            GlobalWarConfig reread = GlobalWarConfigIO.Load(path);
            Assert.Equal(5, reread.ConfigVersion);
            Assert.False(reread.Boost.AiBoostEnabled);
            Assert.True(reread.Tunnels.Enabled);

            // v3 with enabled tunnel round-trips into v5; old default boost pair x10/1.0 is rebalanced to x7/0.4.
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{\"MaxMultiplier\":10,\"BonusPerSuperEngine\":1.0},\"Tunnels\":{\"Enabled\":true,\"SpeedMultiplier\":5,\"CorridorRadiusMeters\":1500}}");
            var v3 = GlobalWarConfigIO.Load(path);
            Assert.Equal(5, v3.ConfigVersion);
            Assert.True(v3.Tunnels.Enabled);
            Assert.Equal(5.0, v3.Tunnels.SpeedMultiplier, 6);
            Assert.Equal(1500f, v3.Tunnels.CorridorRadiusMeters, 3);
            Assert.Equal(7.0, v3.Boost.MaxMultiplier, 6);
            Assert.Equal(0.4, v3.Boost.BonusPerSuperEngine, 6);

            // Non-finite JSON (1e400 -> +Infinity) and out-of-range values are rejected.
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"SpeedMultiplier\":1e400}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"CorridorRadiusMeters\":1e400}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"SpeedMultiplier\":21}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"TelemetryIntervalSeconds\":0}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));

            // Missing Tunnels section in an explicit v3 file falls back to defaults (on, 8.6b).
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{}}");
            var noSection = GlobalWarConfigIO.Load(path);
            Assert.True(noSection.Tunnels.Enabled);
            Assert.Equal(10.0, noSection.Tunnels.SpeedMultiplier, 6);
            // 8.6b gate economy config validation.
            Assert.NotEmpty(new TunnelsConfig { GateUpkeepSuppliesPerHour = -1f }.Validate());
            Assert.NotEmpty(new TunnelsConfig { ActivationCooldownSeconds = -1f }.Validate());
            Assert.NotEmpty(new TunnelsConfig { MaxActiveTunnels = 5 }.Validate());
            Assert.Empty(new TunnelsConfig { GateUpkeepSuppliesPerHour = 0f, ActivationCooldownSeconds = 0f, MaxActiveTunnels = 0 }.Validate());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

        // ---------- 8.6b economy / ownership / routing ----------

        private static StrategyState TunnelState(WorldModel world, TunnelPair pair, int factionA, int factionB, float supplies = 100f)
        {
            var invA = new SortedDictionary<string, float>(StringComparer.Ordinal) { ["supplies"] = supplies };
            var invB = new SortedDictionary<string, float>(StringComparer.Ordinal) { ["supplies"] = supplies };
            var state = new StrategyState { Seed = 123456789UL, Tick = 0 };
            state.Stations.Add(new StationRecord { Id = 1, StrategicPointId = pair.AId, Kind = StrategicPointKind.Hub, FactionId = factionA, Position = pair.A, RadiusMeters = 800f, Health = 1f, Inventory = invA });
            state.Stations.Add(new StationRecord { Id = 2, StrategicPointId = pair.BId, Kind = StrategicPointKind.Hub, FactionId = factionB, Position = pair.B, RadiusMeters = 800f, Health = 1f, Inventory = invB });
            state.Tunnels = TunnelSim.InitialRecords(world);
            return state;
        }

        [Fact]
        public void TunnelSim_ActivatesPaysUpkeepDeactivatesCooldown()
        {
            WorldModel world = World();
            TunnelPair pair = world.TunnelCandidates[0];
            StrategyState state = TunnelState(world, pair, 1, 1);
            var tuning = new StrategyTuning { TunnelUpkeepSuppliesPerHour = 2f, TunnelActivationCooldownTicks = 10, TunnelMaxActiveTunnels = 3 };
            TunnelSim.Tick(state, world, tuning, 1);
            TunnelRecord rec = TunnelRules.FindRecord(state, pair.Id)!;
            Assert.True(rec.Active);
            Assert.Equal(1, rec.OwnerFactionId);
            Assert.True(TunnelRules.IsTunnelActive(state, world, pair));
            Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.TunnelActivated);
            // Half of the hourly upkeep is taken from each gate once per hour.
            state.Stations[0].Inventory["supplies"] = 10f;
            state.Stations[1].Inventory["supplies"] = 10f;
            TunnelSim.Tick(state, world, tuning, TunnelSim.TicksPerHour + 1);
            Assert.Equal(9f, state.Stations[0].Inventory["supplies"], 3);
            Assert.Equal(9f, state.Stations[1].Inventory["supplies"], 3);
            Assert.Equal(1, rec.UpkeepPaidCount);
            Assert.Equal(TunnelSim.TicksPerHour + 1, rec.LastUpkeepTick);
            // Unpaid hour deactivates and starts the cooldown.
            state.Stations[0].Inventory["supplies"] = 0f;
            long now = TunnelSim.TicksPerHour + 1 + TunnelSim.TicksPerHour;
            TunnelSim.Tick(state, world, tuning, now);
            Assert.False(rec.Active);
            Assert.Equal(now, rec.InactiveSinceTick);
            Assert.False(TunnelRules.IsTunnelActive(state, world, pair));
            Assert.Contains(state.Events, e => e.Kind == StrategyEventKind.TunnelDeactivated && e.Summary.Contains("reason=unpaid"));
            // Inside the cooldown the gate is not reactivated even with supplies.
            state.Stations[0].Inventory["supplies"] = 10f;
            TunnelSim.Tick(state, world, tuning, now + 5);
            Assert.False(rec.Active);
            // After the cooldown it activates again.
            TunnelSim.Tick(state, world, tuning, now + 10);
            Assert.True(rec.Active);
        }

        [Fact]
        public void TunnelSim_DestructionCaptureAndLimitDeactivateTunnel()
        {
            WorldModel world = World();
            TunnelPair pair = world.TunnelCandidates[0];
            StrategyState state = TunnelState(world, pair, 1, 1);
            var tuning = new StrategyTuning { TunnelUpkeepSuppliesPerHour = 0f, TunnelActivationCooldownTicks = 5, TunnelMaxActiveTunnels = 1 };
            TunnelSim.Tick(state, world, tuning, 1);
            TunnelRecord rec = TunnelRules.FindRecord(state, pair.Id)!;
            Assert.True(rec.Active);
            // Owner mismatch (gate captured by the other coalition) deactivates and blocks Tunnels-list fallback.
            state.Stations[1].FactionId = 0;
            TunnelSim.Tick(state, world, tuning, 2);
            Assert.False(rec.Active);
            Assert.False(TunnelRules.IsTunnelActive(state, world, pair));
            // A legacy state without the Tunnels list still derives activity from station ownership.
            state.Tunnels = null;
            state.Stations[1].FactionId = 1;
            Assert.True(TunnelRules.IsTunnelActive(state, world, pair));
            // Destroyed gate (Health=0 + DestroyedAtTick) deactivates the tunnel with reason=gate.
            StrategyState destroyed = TunnelState(world, pair, 1, 1);
            TunnelSim.Tick(destroyed, world, tuning, 1);
            TunnelRecord recDestroyed = TunnelRules.FindRecord(destroyed, pair.Id)!;
            Assert.True(recDestroyed.Active);
            destroyed.Stations[0].Health = 0f;
            destroyed.Stations[0].DestroyedAtTick = 3;
            TunnelSim.Tick(destroyed, world, tuning, 3);
            Assert.False(recDestroyed.Active);
            Assert.False(TunnelRules.IsTunnelActive(destroyed, world, pair));
            Assert.Contains(destroyed.Events, e => e.Kind == StrategyEventKind.TunnelDeactivated && e.Summary.Contains("reason=gate"));
            // Limit=0 disables activation and deactivates an active pair.
            StrategyState limited = TunnelState(world, pair, 1, 1);
            var zero = new StrategyTuning { TunnelUpkeepSuppliesPerHour = 0f, TunnelActivationCooldownTicks = 0, TunnelMaxActiveTunnels = 1 };
            TunnelSim.Tick(limited, world, zero, 1);
            Assert.True(TunnelRules.FindRecord(limited, pair.Id)!.Active);
            zero.TunnelMaxActiveTunnels = 0;
            TunnelSim.Tick(limited, world, zero, 2);
            Assert.False(TunnelRules.FindRecord(limited, pair.Id)!.Active);
            // Config mapping: disabled tunnels force MaxActive=0 and clamp cooldown/upkeep.
            var t = new StrategyTuning();
            TunnelSim.ApplyConfig(t, enabled: false, upkeepPerHour: 10f, cooldownTicks: 300, maxActive: 2);
            Assert.Equal(0, t.TunnelMaxActiveTunnels);
            Assert.Equal(10f, t.TunnelUpkeepSuppliesPerHour, 3);
            Assert.Equal(300, t.TunnelActivationCooldownTicks);
            TunnelSim.ApplyConfig(t, enabled: true, upkeepPerHour: -5f, cooldownTicks: -1, maxActive: 99);
            Assert.Equal(4, t.TunnelMaxActiveTunnels);
            Assert.Equal(0, t.TunnelActivationCooldownTicks);
            Assert.Equal(2f, t.TunnelUpkeepSuppliesPerHour, 3);
        }

        [Fact]
        public void TunnelRouting_PicksActiveShortcutAndWaypoints()
        {
            var world = new WorldModel
            {
                RadiusMeters = 425_000f,
                HomeSpawn = new WorldVector2(0f, 0f),
                TunnelCandidates = new List<TunnelPair>
                {
                    new TunnelPair { Id = 1, AId = 11, BId = 22, A = new WorldVector2(0f, 0f), B = new WorldVector2(100_000f, 0f) }
                }
            };
            var state = new StrategyState { Seed = 1, Tick = 1 };
            state.Stations.Add(new StationRecord { Id = 1, StrategicPointId = 11, Kind = StrategicPointKind.Hub, FactionId = 1, Position = new WorldVector2(0f, 0f), RadiusMeters = 800f, Health = 1f });
            state.Stations.Add(new StationRecord { Id = 2, StrategicPointId = 22, Kind = StrategicPointKind.Hub, FactionId = 1, Position = new WorldVector2(100_000f, 0f), RadiusMeters = 800f, Health = 1f });
            state.Tunnels = TunnelSim.InitialRecords(world);
            TunnelRecord rec = state.Tunnels[0];
            var from = new WorldVector2(-10_000f, 0f);
            var to = new WorldVector2(110_000f, 0f);
            // Inactive record (Tunnels list present) -> no route.
            Assert.Null(TunnelRules.FindRoute(world, state, from, to, 10.0));
            rec.Active = true;
            rec.OwnerFactionId = 1;
            TunnelRules.TunnelRoute? route = TunnelRules.FindRoute(world, state, from, to, 10.0);
            Assert.NotNull(route);
            Assert.Equal(1, route!.TunnelId);
            Assert.True(route.FromA);
            // Outside -> entry mouth waypoint; inside -> far beyond exit; past exit -> false.
            Assert.True(TunnelRules.TryNextWaypoint(world, route, from, 2000f, false, out WorldVector2 mouth));
            Assert.InRange(mouth.X, 1000f, 1600f);
            Assert.True(TunnelRules.TryNextWaypoint(world, route, new WorldVector2(50_000f, 0f), 2000f, true, out WorldVector2 exitLead));
            Assert.True(exitLead.X > 120_000f);
            Assert.False(TunnelRules.TryNextWaypoint(world, route, new WorldVector2(150_000f, 0f), 2000f, false, out _));
            // Reviewer 8.6b: knocked sideways out of the corridor past the entry mouth -> aimed ahead
            // on the axis (re-enters), not turned back to the entry gate.
            Assert.True(TunnelRules.TryNextWaypoint(world, route, new WorldVector2(50_000f, 5_000f), 2000f, false, out WorldVector2 ahead));
            Assert.InRange(ahead.X, 50_000f, 100_000f);
            Assert.True(ahead.X > 50_000f);
            Assert.Equal(0f, ahead.Y, 3);
            // Direction: a zero-velocity sample keeps the previous sign and never flips to A->B.
            var a = new WorldVector2(0f, 0f);
            var b = new WorldVector2(100_000f, 0f);
            Assert.Equal(-1, TunnelRules.ResolveDirectionSign(-1, new WorldVector2(0f, 0f), new WorldVector2(20_000f, 0f), a, b));
            Assert.Equal(-1, TunnelRules.ResolveDirectionSign(1, new WorldVector2(-50f, 0f), new WorldVector2(20_000f, 0f), a, b));
            Assert.Equal(1, TunnelRules.ResolveDirectionSign(0, new WorldVector2(0f, 0f), new WorldVector2(10_000f, 0f), a, b));
            Assert.Equal(-1, TunnelRules.ResolveDirectionSign(0, new WorldVector2(0f, 0f), new WorldVector2(90_000f, 0f), a, b));
            // Route only when it actually saves time.
            Assert.Null(TunnelRules.FindRoute(world, state, new WorldVector2(0f, 200_000f), new WorldVector2(100_000f, 200_000f), 10.0));
        }

        [Fact]
        public void Tunnels_ValidateStrategyRejectsCorruptList_AndLegacyV6BackfillsOnLoad()
        {
            GlobalWarSaveState save = GlobalWarStateRules.CreateNew(123456789UL, GlobalWarDifficulty.NormalPlus, 425_000f, GlobalWarPlayMode.Main);
            StrategyState s = save.Strategy!;
            Assert.NotNull(s.Tunnels);
            Assert.Empty(GlobalWarStateRules.ValidateState(save));
            // A v6 save written before 8.6b has no strategy.tunnels list; Deserialize backfills it from gates.
            JsonObject node = (JsonObject)JsonNode.Parse(GlobalWarStateCodec.Serialize(save))!;
            ((JsonObject)node["strategy"]!).Remove("tunnels");
            GlobalWarSaveState loaded = GlobalWarStateCodec.Deserialize(node.ToJsonString(), out int original);
            Assert.Equal(6, original);
            Assert.NotNull(loaded.Strategy!.Tunnels);
            Assert.Equal(loaded.World!.TunnelCandidates.Count, loaded.Strategy.Tunnels!.Count);
            Assert.Empty(GlobalWarStateRules.ValidateState(loaded));
            // Corrupt Tunnels list: duplicate id, unsorted, unknown id, active without owner, negative ticks.
            StrategyState bad = loaded.Strategy;
            Assert.NotEmpty(bad.Tunnels);
            TunnelRecord first = bad.Tunnels[0];
            first.OwnerFactionId = -1;
            first.Active = true;
            first.LastUpkeepTick = -5;
            first.InactiveSinceTick = -1;
            first.UpkeepPaidCount = -2;
            bad.Tunnels.Add(new TunnelRecord { Id = first.Id });
            bad.Tunnels.Add(new TunnelRecord { Id = 999_999 });
            bad.Tunnels.Add(null!);
            var errors = new List<string>();
            GlobalWarStateRules.ValidateStrategy(bad, loaded.Seed, loaded.World, errors);
            Assert.Contains(errors, e => e.Contains("active without owner"));
            Assert.Contains(errors, e => e.Contains("negative lastUpkeepTick"));
            Assert.Contains(errors, e => e.Contains("negative inactiveSinceTick"));
            Assert.Contains(errors, e => e.Contains("negative upkeepPaidCount"));
            Assert.Contains(errors, e => e.Contains("duplicate id"));
            Assert.Contains(errors, e => e.Contains("unknown tunnel id"));
            Assert.Contains(errors, e => e.Contains("is null"));
        }
}
