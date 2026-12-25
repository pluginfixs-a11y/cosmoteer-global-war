using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer;
using Cosmoteer.Nebulas;
using Cosmoteer.Simulation;
using GlobalWar.Core.World;
using Halfling.Geometry;

namespace GlobalWar;

internal static class WorldPatches
{
    public const int VanillaMaxPathfindIterations = 500;
    public const int GlobalWarMaxPathfindIterations = 4000;

    public static void ApplyRuntimeRules(bool globalWarActive)
    {
        NebulaRules rules = GameApp.Rules.Nebulas;
        if (rules == null)
        {
            throw new InvalidOperationException("GameApp.Rules.Nebulas is null");
        }
        int target = globalWarActive ? GlobalWarMaxPathfindIterations : VanillaMaxPathfindIterations;
        if (rules.MaxPathfindIterations == target)
        {
            return;
        }
        int was = rules.MaxPathfindIterations;
        rules.MaxPathfindIterations = target;
        ModEntry.Log("WORLD rule pathfinder maxPathfindIterations=" + target
            + " was=" + was
            + " reason=" + (globalWarActive ? "globalwar" : "non-globalwar"));
    }

    public static void PathfinderSelfCheck(SimRoot sim, float worldRadiusMeters)
    {
        if (sim == null) throw new ArgumentNullException(nameof(sim));
        if (sim.Nebulas == null)
        {
            throw new InvalidOperationException("Sim.Nebulas is null");
        }
        float span = 0.8f * worldRadiusMeters;
        var path = new List<TriCoord>();
        float distance = sim.Nebulas.FindShortestPath(
            new Vector2(-span, 0f),
            new Vector2(span, 0f),
            path,
            out bool avoidedNebulas);
        bool ok = !float.IsPositiveInfinity(distance) && !float.IsNaN(distance) && path.Count > 0;
        ModEntry.Log("WORLD pathfinder check distance=" + distance.ToString("0.#", CultureInfo.InvariantCulture)
            + " nodes=" + path.Count
            + " maxIterations=" + GameApp.Rules.Nebulas.MaxPathfindIterations
            + " avoidedNebulas=" + avoidedNebulas
            + " ok=" + ok);
        if (!ok)
        {
            throw new InvalidOperationException("World pathfinder self-check failed: distance=" + distance + " nodes=" + path.Count);
        }
    }
}
