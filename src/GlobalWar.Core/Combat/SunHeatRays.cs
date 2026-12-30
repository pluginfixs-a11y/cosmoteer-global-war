using System;

namespace GlobalWar.Core.Combat;

/// <summary>
/// 7.2 bugfix: deterministic sun-heat ray directions. Pure splitmix64 from (fixed update index,
/// ship runtime id, ray index) instead of the shared Sim.Rand stream, so rays do not depend on LOD
/// spawn order, camera, FPS or how many game RNG values were consumed earlier.
/// </summary>
public static class SunHeatRays
{
    public static ulong Seed(long fixedUpdateIndex, uint shipId, int rayIndex)
    {
        unchecked
        {
            ulong x = (ulong)fixedUpdateIndex * 0x9E3779B97F4A7C15UL;
            x ^= ((ulong)shipId + 0xBF58476D1CE4E5B9UL) * 0x94D049BB133111EBUL;
            x ^= (ulong)(uint)rayIndex * 0xD6E8FEB86659FD93UL;
            x ^= x >> 30;
            x *= 0xBF58476D1CE4E5B9UL;
            x ^= x >> 27;
            x *= 0x94D049BB133111EBUL;
            x ^= x >> 31;
            return x;
        }
    }

    /// <summary>Uniform angle inside [nearRadians, nearRadians + widthRadians].</summary>
    public static float AngleRadians(long fixedUpdateIndex, uint shipId, int rayIndex, float nearRadians, float widthRadians)
    {
        if (!float.IsFinite(nearRadians)) throw new ArgumentOutOfRangeException(nameof(nearRadians));
        if (!float.IsFinite(widthRadians) || widthRadians < 0f) throw new ArgumentOutOfRangeException(nameof(widthRadians));
        ulong x = Seed(fixedUpdateIndex, shipId, rayIndex);
        double u = (x >> 11) * (1.0 / 9007199254740992.0);
        return nearRadians + (float)(u * widthRadians);
    }
}
