using System.Collections.Generic;
using Cosmoteer.Game;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using GlobalWar.Core.World;
using Halfling.Geometry;

namespace GlobalWar;

/// <summary>
/// One anchor rule for every world system (hex visibility, asteroid LOD, strategy materialization):
/// Observer mode follows the camera only; otherwise every live local player ship, falling back to
/// the camera when there is no local ship. DevShow spawns a starter ship and therefore follows it
/// consistently everywhere (2026-12-27 fix: visibility/LOD followed the ship while strategy used
/// the camera in DevShow).
/// </summary>
internal static class WorldAnchors
{
    public static void Collect(GameRoot? game, GlobalWarPlayMode mode, List<WorldVector2> result)
    {
        result.Clear();
        if (game == null || game.Sim == null)
        {
            return;
        }
        if (mode != GlobalWarPlayMode.Observer)
        {
            foreach (Ship ship in game.Sim.Ships)
            {
                if (ship == null || !ship.IsLocalPlayerShip) continue;
                bool alive;
                try
                {
                    alive = !ship.IsDisposed && ship.ExistsInSim(game.Sim);
                }
                catch
                {
                    alive = false;
                }
                if (!alive) continue;
                Vector2 c = ship.WorldCenter;
                result.Add(new WorldVector2(c.X, c.Y));
            }
        }
        if (result.Count == 0)
        {
            Vector2 cam = game.Sim.Camera != null ? game.Sim.Camera.WorldLocation : Vector2.Zero;
            result.Add(new WorldVector2(cam.X, cam.Y));
        }
    }

    /// <summary>Same rule for systems that work in raw Cosmo Vector2 (asteroid LOD); also returns local ship centers.</summary>
    public static void Collect(GameRoot? game, GlobalWarPlayMode mode, List<Vector2> anchors, List<Vector2> localShips)
    {
        anchors.Clear();
        localShips.Clear();
        if (game == null || game.Sim == null)
        {
            return;
        }
        if (mode != GlobalWarPlayMode.Observer)
        {
            foreach (Ship ship in game.Sim.Ships)
            {
                if (ship == null || !ship.IsLocalPlayerShip) continue;
                bool alive;
                try
                {
                    alive = !ship.IsDisposed && ship.ExistsInSim(game.Sim);
                }
                catch
                {
                    alive = false;
                }
                if (!alive) continue;
                Vector2 c = ship.WorldCenter;
                anchors.Add(c);
                localShips.Add(c);
            }
        }
        if (anchors.Count == 0)
        {
            anchors.Add(game.Sim.Camera != null ? game.Sim.Camera.WorldLocation : Vector2.Zero);
        }
    }
}
