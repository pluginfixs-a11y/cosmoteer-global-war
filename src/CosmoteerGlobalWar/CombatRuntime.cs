using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Cosmoteer.Bullets;
using Cosmoteer.Bullets.Physics;
using Cosmoteer.Data;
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
        public float MaxRange;
    }

    private static readonly ConditionalWeakTable<Bullet, OriginBox> Origins = new ConditionalWeakTable<Bullet, OriginBox>();

    // Cached ID<BulletRules> set avoids ID<T>.ToString()/GetName() under the shared global ID lock on
    // every hit, media intensity read and sprite frame. Lazy(ExecutionAndPublication) keeps the
    // one-time ID construction thread-safe for sim + render threads.
    private static readonly Lazy<HashSet<ID<BulletRules>>> FalloffRuleIds =
        new Lazy<HashSet<ID<BulletRules>>>(CreateFalloffRuleIds, LazyThreadSafetyMode.ExecutionAndPublication);

    private static HashSet<ID<BulletRules>> CreateFalloffRuleIds()
    {
        var set = new HashSet<ID<BulletRules>>();
        foreach (string name in CombatRules.BulletFalloffIds)
        {
            set.Add(new ID<BulletRules>(name));
        }
        return set;
    }

    internal static bool IsFalloffBullet(BulletRules? rules)
    {
        return rules != null && FalloffRuleIds.Value.Contains(rules.ID);
    }

    internal static void RememberBulletOrigin(Bullet bullet, Vector2 location, bool isNew = true)
    {
        float maxRange = 0f;
        if (isNew)
        {
            try
            {
                if (bullet.Rules != null)
                {
                    maxRange = bullet.Rules.Range.GetValue(bullet, bullet.EffectScale);
                }
            }
            catch
            {
                maxRange = 0f;
            }
        }
        Origins.Remove(bullet);
        Origins.Add(bullet, new OriginBox { Origin = location, MaxRange = maxRange });
    }

    private static Vector2 CurrentLocation(Bullet bullet)
    {
        BulletPhysics? physics = bullet.Physics;
        return physics != null ? physics.Location : bullet.Location;
    }

    // Fallback for a bullet created without our constructor patch: its origin is its first observed
    // position (normally save-loaded bullets pass through the patched constructor and keep the saved
    // origin, with MaxRange=0 so the live Range.GetValue after buffs restore is used).
    internal static float BulletFalloff(Bullet bullet)
    {
        if (bullet == null || bullet.Rules == null)
        {
            return 1f;
        }
        if (!IsFalloffBullet(bullet.Rules))
        {
            return 1f;
        }
        float maxRange;
        float distance;
        if (Origins.TryGetValue(bullet, out OriginBox? box))
        {
            maxRange = box.MaxRange;
            distance = box.Origin.DistanceTo(CurrentLocation(bullet));
        }
        else
        {
            Vector2 current = CurrentLocation(bullet);
            Origins.Add(bullet, new OriginBox { Origin = current, MaxRange = 0f });
            maxRange = 0f;
            distance = 0f;
        }
        float range = maxRange > 0f ? maxRange : bullet.Rules.Range.GetValue(bullet, bullet.EffectScale);
        return CombatRules.WeaponFalloff(distance, range);
    }
}
