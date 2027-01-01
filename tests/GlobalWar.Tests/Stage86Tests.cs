using System;
using System.Collections.Generic;
using System.IO;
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

    // ---------- Config v3 / TunnelsConfig ----------

    [Fact]
    public void ConfigV3_TunnelsDefaults_Validate_RoundTrip()
    {
        var cfg = new GlobalWarConfig { ConfigVersion = 3 };
        Assert.Empty(GlobalWarConfigIO.ValidateAll(cfg));
        Assert.False(cfg.Tunnels.Enabled);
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

            // v2 -> v3 migration keeps explicit AiBoostEnabled=false and defaults Tunnels off.
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Limits\":{},\"Boost\":{\"AiBoostEnabled\":false,\"Hotkey\":\"J\"}}");
            var logs = new List<string>();
            GlobalWarConfig migrated = GlobalWarConfigIO.LoadOrCreate(path, logs.Add);
            Assert.Equal(3, migrated.ConfigVersion);
            Assert.False(migrated.Boost.AiBoostEnabled);
            Assert.Equal("J", migrated.Boost.Hotkey);
            Assert.False(migrated.Tunnels.Enabled);
            Assert.Contains(logs, l => l.Contains("CONFIG migrated", StringComparison.Ordinal));
            GlobalWarConfig reread = GlobalWarConfigIO.Load(path);
            Assert.Equal(3, reread.ConfigVersion);
            Assert.False(reread.Boost.AiBoostEnabled);
            Assert.False(reread.Tunnels.Enabled);

            // v3 with enabled tunnel round-trips.
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"Enabled\":true,\"SpeedMultiplier\":5,\"CorridorRadiusMeters\":1500}}");
            var v3 = GlobalWarConfigIO.Load(path);
            Assert.True(v3.Tunnels.Enabled);
            Assert.Equal(5.0, v3.Tunnels.SpeedMultiplier, 6);
            Assert.Equal(1500f, v3.Tunnels.CorridorRadiusMeters, 3);

            // Non-finite JSON (1e400 -> +Infinity) and out-of-range values are rejected.
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"SpeedMultiplier\":1e400}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"CorridorRadiusMeters\":1e400}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"SpeedMultiplier\":21}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"TelemetryIntervalSeconds\":0}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));

            // Missing Tunnels section in an explicit v3 file falls back to defaults (off).
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{}}");
            var noSection = GlobalWarConfigIO.Load(path);
            Assert.False(noSection.Tunnels.Enabled);
            Assert.Equal(10.0, noSection.Tunnels.SpeedMultiplier, 6);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
