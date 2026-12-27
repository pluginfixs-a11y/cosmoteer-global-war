using Cosmoteer.Nebulas;
using Cosmoteer.Simulation;
using Halfling.Geometry;

namespace GlobalWar;

internal static class RadarEnvironment
{
    /// <summary>True when the world point is inside any vanilla nebula/storm (cloudy, electron, ion_storm).</summary>
    public static bool InNebula(SimRoot? sim, Vector2 worldPoint)
    {
        if (sim == null || sim.Nebulas == null)
        {
            return false;
        }
        try
        {
            return sim.Nebulas.GetDominantInsideType(worldPoint, NebulaFeatherType.LogicalFeather, 0f, onlyIfExplored: false).HasValue;
        }
        catch
        {
            return false;
        }
    }
}
