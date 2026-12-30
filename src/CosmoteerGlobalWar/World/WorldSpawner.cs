using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using Cosmoteer.Simulation.Doodads;
using GlobalWar.Core.World;
using Halfling.Geometry;
using Halfling.Random;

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
    // Multiplayer fallback until stage 13: LOD is single-player only, so new MP games spawn the
    // first 3 regular rocks of each AsteroidFieldLayout (same ore/rule/rotation/scale and tags as
    // the SP LOD). Giants are single-player LOD / stage 13 in multiplayer.
    public const int MpFallbackRocksPerField = 3;
    public const int MpFallbackMaxRocksTotal = 150;
    public const string AsteroidFieldRuleId = "cosmoteer.poi_asteroid_field";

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
        bool multiplayer = game.NetManager != null && game.NetManager.IsMultiplayer;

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

        Dictionary<int, List<AsteroidRockSpec>>? mpRocksByField = null;
        if (multiplayer)
        {
            // Preflight every rock rule referenced by the MP fallback plan before spawning anything.
            mpRocksByField = new Dictionary<int, List<AsteroidRockSpec>>();
            List<(int FieldId, AsteroidRockSpec Spec)> plan = AsteroidLodRules.PlanFallbackRocks(
                state.Seed, world.AsteroidFields, MpFallbackRocksPerField, MpFallbackMaxRocksTotal);
            for (int i = 0; i < plan.Count; i++)
            {
                int fieldId = plan[i].FieldId;
                AsteroidRockSpec spec = plan[i].Spec;
                if (!mpRocksByField.TryGetValue(fieldId, out List<AsteroidRockSpec>? list))
                {
                    list = new List<AsteroidRockSpec>();
                    mpRocksByField[fieldId] = list;
                }
                list.Add(spec);
                if (!rules.ContainsKey(spec.RuleId))
                {
                    rules[spec.RuleId] = ResolveRule(spec.RuleId, typeof(GeneratedShipDoodadRules));
                }
            }
        }

        var report = new SpawnReport
        {
            StrategicPoints = world.StrategicPoints.Count,
            TunnelCandidates = world.TunnelCandidates.Count,
            Sectors = world.Sectors.Count,
            RadarSources = GlobalWar.Core.Radar.WorldRadarSources.Build(world, state.Strategy).Count
        };
        var spawnedDoodads = new List<Doodad>();
        var spawnedShips = new List<Ship>();
        try
        {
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
                TrackSpawned(spawned, spawnedDoodads, spawnedShips);
                if (body.Kind == CelestialKind.Star) report.Star++;
                else if (body.Kind == CelestialKind.Moon) report.Moons++;
                else report.Planets++;
            }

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
                TrackSpawned(ring, spawnedDoodads, spawnedShips);
                report.AsteroidFields++;

                if (!multiplayer)
                {
                    // Single-player: rocks are materialized on demand by AsteroidFieldLod.
                    continue;
                }
                if (mpRocksByField == null || !mpRocksByField.TryGetValue(field.Id, out List<AsteroidRockSpec>? fieldRocks))
                {
                    continue;
                }
                for (int r = 0; r < fieldRocks.Count; r++)
                {
                    AsteroidRockSpec spec = fieldRocks[r];
                    var rockRules = (GeneratedShipDoodadRules)rules[spec.RuleId];
                    Vector2 rockLoc = new Vector2(field.Position.X + spec.OffsetX, field.Position.Y + spec.OffsetY);
                    var tags = new HashSet<ID<SimObjectSpawner>>();
                    if (rockRules.Tags != null)
                    {
                        foreach (ID<SimObjectSpawner> tag in rockRules.Tags)
                        {
                            tags.Add(tag);
                        }
                    }
                    var ourTag = new ID<SimObjectSpawner>(AsteroidFieldLayout.TagFor(field.Id, spec.Index));
                    tags.Add(ourTag);
                    var versionTag = new ID<SimObjectSpawner>(AsteroidFieldLayout.LayoutVersionTag);
                    tags.Add(versionTag);
                    ulong rockSeed = AsteroidLodRules.RockSeed(state.Seed, field.Id, spec.Index);
                    SimObject? rock = rockRules.SpawnAt(
                        sim, rockLoc, new Direction(spec.RotationRadians), new FastRand(rockSeed),
                        null, null, null, loadInstantly: true, default, 1f, tags);
                    if (rock == null)
                    {
                        throw new InvalidOperationException("Failed to spawn asteroid for field " + field.Id + " rock=" + spec.Index);
                    }
                    TrackSpawned(rock, spawnedDoodads, spawnedShips);
                    if (!(rock is Ship rockShip) || rockShip.Rules == null || !rockShip.Rules.IsAsteroid
                        || rockShip.Tags == null || !rockShip.Tags.Contains(ourTag) || !rockShip.Tags.Contains(versionTag))
                    {
                        throw new InvalidOperationException("Failed to spawn asteroid for field " + field.Id + " rock=" + spec.Index);
                    }
                    // MP fallback must verify the spawned rule matches the layout spec (giant vs rock), fail-closed with rollback.
                    string expectedRuleId = AsteroidFieldLayout.ShipRulesIdFor(spec);
                    if (!string.Equals(rockShip.Rules.ID.ToString(), expectedRuleId, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("MP fallback asteroid rule mismatch field=" + field.Id + " rock=" + spec.Index
                            + " expected=" + expectedRuleId + " actual=" + rockShip.Rules.ID);
                    }
                    // Snap to the exact layout position, same as the SP LOD.
                    rockShip.WorldCenter = rockLoc;
                    sim.Ships.RefreshShipPosition(rockShip);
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
        catch
        {
            RollbackSpawned(sim, spawnedDoodads, spawnedShips);
            throw;
        }
    }

    private static void TrackSpawned(SimObject spawned, List<Doodad> doodads, List<Ship> ships)
    {
        if (spawned is Doodad doodad)
        {
            doodads.Add(doodad);
        }
        else if (spawned is Ship ship)
        {
            ships.Add(ship);
        }
    }

    private static void RollbackSpawned(SimRoot sim, List<Doodad> doodads, List<Ship> ships)
    {
        int removedDoodads = 0;
        int removedShips = 0;
        int errors = 0;
        for (int i = ships.Count - 1; i >= 0; i--)
        {
            Ship ship = ships[i];
            try
            {
                if (ship != null && ship.ExistsInSim(sim))
                {
                    sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                    removedShips++;
                }
            }
            catch (Exception ex)
            {
                errors++;
                ModEntry.LogOnce("WORLD spawn rollback ship error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        for (int i = doodads.Count - 1; i >= 0; i--)
        {
            Doodad doodad = doodads[i];
            try
            {
                if (doodad != null && ReferenceEquals(doodad.Sim, sim))
                {
                    sim.Doodads.Remove(doodad, dispose: true);
                    removedDoodads++;
                }
            }
            catch (Exception ex)
            {
                errors++;
                ModEntry.LogOnce("WORLD spawn rollback doodad error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        ModEntry.Log("WORLD spawn rollback doodads=" + removedDoodads.ToString(CultureInfo.InvariantCulture)
            + " ships=" + removedShips.ToString(CultureInfo.InvariantCulture)
            + " errors=" + errors.ToString(CultureInfo.InvariantCulture));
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
