using System.Runtime.CompilerServices;
using Cosmoteer.Bullets;
using Cosmoteer.Bullets.Physics;
using GlobalWar.Core.Combat;
using Halfling.Geometry;

namespace GlobalWar;

/// <summary>
/// Stage 7.2 combat runtime: bullet travel distance and distance falloff shared by the Harmony patches.
/// </summary>
internal static class CombatRuntime
{
    private sealed class OriginBox
    {
        public Vector2 Origin;
    }

    private static readonly ConditionalWeakTable<Bullet, OriginBox> Origins = new ConditionalWeakTable<Bullet, OriginBox>();

    internal static void RememberBulletOrigin(Bullet bullet, Vector2 location)
    {
        Origins.Remove(bullet);
        Origins.Add(bullet, new OriginBox { Origin = location });
    }

    private static Vector2 CurrentLocation(Bullet bullet)
    {
        BulletPhysics? physics = bullet.Physics;
        return physics != null ? physics.Location : bullet.Location;
    }

    private static Vector2 OriginOf(Bullet bullet)
    {
        if (Origins.TryGetValue(bullet, out OriginBox? box))
        {
            return box.Origin;
        }
        // Fallback for a bullet created without our constructor patch (normally save-loaded bullets
        // also pass through the patched constructor, so their origin is the saved position).
        Vector2 current = CurrentLocation(bullet);
        Origins.Add(bullet, new OriginBox { Origin = current });
        return current;
    }

    internal static float BulletDistance(Bullet bullet)
    {
        Vector2 origin = OriginOf(bullet);
        Vector2 current = CurrentLocation(bullet);
        return origin.DistanceTo(in current);
    }

    internal static float BulletFalloff(Bullet bullet)
    {
        if (bullet == null || bullet.Rules == null)
        {
            return 1f;
        }
        if (!CombatRules.ShouldFalloffBullet(bullet.Rules.ID.ToString()))
        {
            return 1f;
        }
        float range = bullet.Rules.Range.GetValue(bullet, bullet.EffectScale);
        return CombatRules.WeaponFalloff(BulletDistance(bullet), range);
    }
}
