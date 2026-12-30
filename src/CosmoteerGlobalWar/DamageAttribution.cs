using System.Runtime.CompilerServices;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Simulation;

namespace GlobalWar;

/// <summary>
/// T51: remembers which human player last dealt damage to a ship (recorded from the Part.OnHealthChanged
/// prefix) so StrategyRuntime only records a reputation-changing AttackedFaction action when the local
/// player was actually the source of the damage, not merely nearby when a ship died.
/// </summary>
internal static class DamageAttribution
{
    private sealed class State
    {
        public int SourcePlayerIndex = -1;
    }

    private static readonly ConditionalWeakTable<Ship, State> States = new ConditionalWeakTable<Ship, State>();

    public static void Record(Part? part, int oldHealth, int newHealth)
    {
        if (part == null || newHealth >= oldHealth)
        {
            return;
        }
        try
        {
            Ship? ship = part.Ship;
            if (ship == null)
            {
                return;
            }
            SimRoot? sim = ship.Sim;
            // T51-fix: damage whose source is not a player (collision, chain explosion, a projectile without
            // a source ship) clears the previous attribution instead of leaving the old player as the "last"
            // attacker and causing a false AttackedFaction reputation hit.
            int source = sim?.CurrentActionSourcePlayer?.PlayerId ?? -1;
            State state = States.GetOrCreateValue(ship);
            state.SourcePlayerIndex = source < 0 ? -1 : source;
        }
        catch
        {
            // Attribution is best-effort and must never break damage handling.
        }
    }

    /// <summary>7.5: vanilla player index of the last damage source on this ship, -1 when unknown/none.</summary>
    public static int LastSourcePlayer(Ship? ship)
    {
        if (ship == null)
        {
            return -1;
        }
        return States.TryGetValue(ship, out State? state) && state != null ? state.SourcePlayerIndex : -1;
    }

    public static bool WasLastDamagedBy(Ship? ship, int playerIndex)
    {
        if (ship == null || playerIndex < 0)
        {
            return false;
        }
        return States.TryGetValue(ship, out State? state) && state != null && state.SourcePlayerIndex == playerIndex;
    }

    public static void Clear(Ship? ship)
    {
        if (ship != null)
        {
            States.Remove(ship);
        }
    }
}
