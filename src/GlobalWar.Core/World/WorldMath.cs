using System;

namespace GlobalWar.Core.World;

public struct WorldVector2
{
    public float X { get; set; }
    public float Y { get; set; }

    public WorldVector2(float x, float y)
    {
        X = x;
        Y = y;
    }

    public float LengthSquared => X * X + Y * Y;
    public float Length => MathF.Sqrt(LengthSquared);

    public float DistanceTo(WorldVector2 other)
    {
        float dx = X - other.X;
        float dy = Y - other.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    public float DistanceSquaredTo(WorldVector2 other)
    {
        float dx = X - other.X;
        float dy = Y - other.Y;
        return dx * dx + dy * dy;
    }

    public WorldVector2 Normalized()
    {
        float len = Length;
        if (len <= 1e-6f)
        {
            return new WorldVector2(0f, 0f);
        }
        return new WorldVector2(X / len, Y / len);
    }

    public static WorldVector2 FromPolar(float angleRadians, float radius)
    {
        return new WorldVector2(MathF.Cos(angleRadians) * radius, MathF.Sin(angleRadians) * radius);
    }

    public static WorldVector2 operator +(WorldVector2 a, WorldVector2 b) => new WorldVector2(a.X + b.X, a.Y + b.Y);
    public static WorldVector2 operator -(WorldVector2 a, WorldVector2 b) => new WorldVector2(a.X - b.X, a.Y - b.Y);
    public static WorldVector2 operator *(WorldVector2 a, float scale) => new WorldVector2(a.X * scale, a.Y * scale);
}

/// <summary>
/// Deterministic SplitMix64 generator. Used instead of System.Random so the world
/// is byte-for-byte reproducible for a given seed across runtimes.
/// </summary>
public sealed class SplitMix64
{
    private ulong _state;

    public SplitMix64(ulong seed)
    {
        _state = seed;
    }

    public ulong NextUInt64()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public double NextDouble()
    {
        return (NextUInt64() >> 11) * (1.0 / 9007199254740992.0);
    }

    public float NextFloat(float minInclusive, float maxExclusive)
    {
        return minInclusive + (float)NextDouble() * (maxExclusive - minInclusive);
    }

    public int NextInt(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive)
        {
            throw new ArgumentOutOfRangeException(nameof(maxExclusive));
        }
        uint range = (uint)(maxExclusive - minInclusive);
        return minInclusive + (int)(NextUInt64() % range);
    }

    public float NextAngle()
    {
        return (float)(NextDouble() * Math.PI * 2.0);
    }

    public bool Chance(float probability)
    {
        return NextDouble() < probability;
    }

    public void Shuffle<T>(System.Collections.Generic.IList<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = NextInt(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
