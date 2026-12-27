using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Simulation;
using Cosmoteer.Simulation.Doodads;
using GlobalWar.Core.World;
using Halfling.Geometry;

namespace GlobalWar;

internal sealed class SpawnReport
{
    public int Star;
    public int Planets;
    public int Moons;
    public int AsteroidFields;
    public int FieldRocks;
    public int StrategicPoints;
    public int TunnelCandidates;
    public int Sectors;
    public int RadarSources;

    public string Summary()
    {
        return "WORLD spawn star=" + Star
            + " planets=" + Planets
            + " moons=" + Moons
            + " fields=" + AsteroidFields
            + " fieldRocks=" + FieldRocks
            + " points=" + StrategicPoints
            + " tunnels=" + TunnelCandidates
            + " sectors=" + Sectors
            + " radarSources=" + RadarSources;
    }
}

internal static class WorldSpawner
{
    // Multiplayer fallback until stage 13: LOD is single-player only, so new MP games keep the
    // vanilla 3 rocks per field instead of leaving fields empty. Single-player relies on LOD.
    public const int MpFallbackRocksPerField = 3;
    public const int MpFallbackMaxRocksTotal = 150;
    public const string AsteroidFieldRuleId = "cosmoteer.poi_asteroid_field";
    public const string AsteroidSmallRuleId = "cosmoteer.asteroid_s";
    public const string AsteroidMediumRuleId = "cosmoteer.asteroid_m";

    public static SpawnReport Spawn(GameRoot game, GlobalWarSaveState state)
    {
        if (game == null) throw new ArgumentNullException(nameof(game));
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (state.World == null)
        {
            throw new InvalidOperationException("World model is null; cannot spawn world");
        }
        if (state.WorldSpawned)
        {
            throw new InvalidOperationException("World is already marked spawned; refusing duplicate spawn");
        }
        SimRoot sim = game.Sim ?? throw new InvalidOperationException("Game.Sim is null; cannot spawn world");
        WorldModel world = state.World;

        // Validate all rule ids before adding anything (all-or-nothing rules check).
        var rules = new Dictionary<string, DoodadRules>(StringComparer.Ordinal);
        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            CelestialBody body = world.CelestialBodies[i];
            if (!rules.ContainsKey(body.RuleId))
            {
                DoodadRules rule = ResolveRule(body.RuleId, typeof(PlanetDoodadRules));
                rules[body.RuleId] = rule;
            }
        }
        DoodadRules fieldRule = ResolveRule(AsteroidFieldRuleId, typeof(RingedPOIDoodadRules));
        rules[AsteroidFieldRuleId] = fieldRule;
        DoodadRules asteroidSmall = ResolveRule(AsteroidSmallRuleId, typeof(GeneratedShipDoodadRules));
        DoodadRules asteroidMedium = ResolveRule(AsteroidMediumRuleId, typeof(GeneratedShipDoodadRules));
        rules[AsteroidSmallRuleId] = asteroidSmall;
        rules[AsteroidMediumRuleId] = asteroidMedium;

        var report = new SpawnReport
        {
            StrategicPoints = world.StrategicPoints.Count,
            TunnelCandidates = world.TunnelCandidates.Count,
            Sectors = world.Sectors.Count,
            RadarSources = GlobalWar.Core.Radar.WorldRadarSources.Build(world, state.Strategy).Count
        };

        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            CelestialBody body = world.CelestialBodies[i];
            var doodadRules = (PlanetDoodadRules)rules[body.RuleId];
            Vector2 loc = new Vector2(body.Position.X, body.Position.Y);
            SimObject? spawned = doodadRules.SpawnAt(
                sim, loc, Direction.Zero, sim.Rand, null, null, null, loadInstantly: true, default, body.ScaleFactor, null);
            if (spawned == null)
            {
                throw new InvalidOperationException("Failed to spawn celestial " + body.Id + " rule=" + body.RuleId);
            }
            if (body.Kind == CelestialKind.Star) report.Star++;
            else if (body.Kind == CelestialKind.Moon) report.Moons++;
            else report.Planets++;
        }

        bool multiplayer = game.NetManager != null && game.NetManager.IsMultiplayer;
        int rocksLeft = MpFallbackMaxRocksTotal;
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[i];
            var poiRules = (RingedPOIDoodadRules)rules[AsteroidFieldRuleId];
            Vector2 loc = new Vector2(field.Position.X, field.Position.Y);
            SimObject? ring = poiRules.SpawnAt(
                sim, loc, Direction.Zero, sim.Rand, null, null, null, loadInstantly: true, default, field.RadiusMeters, null);
            if (ring == null)
            {
                throw new InvalidOperationException("Failed to spawn asteroid field POI " + field.Id);
            }
            report.AsteroidFields++;

            if (!multiplayer)
            {
                // Single-player: rocks are materialized on demand by AsteroidFieldLod.
                continue;
            }
            int rocksHere = Math.Min(MpFallbackRocksPerField, rocksLeft);
            if (rocksHere <= 0)
            {
                continue;
            }
            var fieldRng = new SplitMix64(state.Seed ^ ((ulong)field.Id * 0x9E3779B97F4A7C15UL) ^ 0xD1B54A32D192ED03UL);
            for (int r = 0; r < rocksHere; r++)
            {
                float angle = fieldRng.NextAngle();
                float dist = field.RadiusMeters * fieldRng.NextFloat(0.15f, 0.8f);
                Vector2 rockLoc = new Vector2(
                    field.Position.X + MathF.Cos(angle) * dist,
                    field.Position.Y + MathF.Sin(angle) * dist);
                var rockRules = (GeneratedShipDoodadRules)(r % 2 == 0 ? asteroidSmall : asteroidMedium);
                SimObject? rock = rockRules.SpawnAt(
                    sim, rockLoc, Direction.Zero, sim.Rand, null, null, null, loadInstantly: true, default, 1f, null);
                if (rock == null)
                {
                    throw new InvalidOperationException("Failed to spawn asteroid for field " + field.Id);
                }
                rocksLeft--;
                report.FieldRocks++;
            }
        }
        if (multiplayer)
        {
            ModEntry.Log("WORLD asteroids mp-fallback rocks=" + MpFallbackRocksPerField.ToString(CultureInfo.InvariantCulture)
                + " total=" + report.FieldRocks.ToString(CultureInfo.InvariantCulture));
        }

        ModEntry.Log(report.Summary()
            + " seed=" + state.Seed
            + " radius=" + state.WorldRadiusMeters.ToString("0", CultureInfo.InvariantCulture)
            + " doodads=" + sim.Doodads.Count
            + " ships=" + sim.Ships.Count);
        return report;
    }

    private static DoodadRules ResolveRule(string ruleId, Type expectedType)
    {
        var id = new ID<DoodadRules>(ruleId);
        if (!GameApp.Rules.TryGetDoodadRules(id, out DoodadRules? rules))
        {
            throw new KeyNotFoundException("Missing doodad rule: " + ruleId);
        }
        if (!expectedType.IsInstanceOfType(rules))
        {
            throw new InvalidOperationException("Doodad rule " + ruleId + " has type " + rules.GetType().Name
                + ", expected " + expectedType.Name);
        }
        return rules;
    }
}
