using System;
using System.Collections.Generic;

namespace GlobalWar.Core.World;

/// <summary>
/// Axis-aligned label rectangle in UI pixels. Higher Priority is placed first (selected label,
/// order target label, bodies, key points, points, fields).
/// </summary>
public readonly struct MapLabelCandidate
{
    public float X { get; }
    public float Y { get; }
    public float Width { get; }
    public float Height { get; }
    public int Priority { get; }

    public MapLabelCandidate(float x, float y, float width, float height, int priority)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Priority = priority;
    }

    public float Right => X + Width;
    public float Bottom => Y + Height;
}

/// <summary>
/// Greedy label anti-overlap: candidates are processed by priority (descending, ties by input order)
/// and a candidate is rejected when its rectangle intersects any already accepted rectangle
/// inflated by the gap. Pure logic, no game or font types.
/// </summary>
public static class MapLabelLayout
{
    public const float DefaultGap = 2f;

    public static bool[] Choose(IReadOnlyList<MapLabelCandidate> candidates, float gap = DefaultGap)
    {
        if (candidates == null) throw new ArgumentNullException(nameof(candidates));
        MapCamera.RequireFinite(gap, nameof(gap));
        if (gap < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(gap), "Gap must be non-negative.");
        }
        int count = candidates.Count;
        bool[] keep = new bool[count];
        if (count == 0)
        {
            return keep;
        }
        int[] order = new int[count];
        for (int i = 0; i < count; i++)
        {
            order[i] = i;
        }
        Array.Sort(order, (a, b) =>
        {
            int c = candidates[b].Priority.CompareTo(candidates[a].Priority);
            return c != 0 ? c : a.CompareTo(b);
        });
        var accepted = new List<int>(count);
        for (int k = 0; k < count; k++)
        {
            int index = order[k];
            MapLabelCandidate candidate = candidates[index];
            if (!IsFinite(candidate))
            {
                continue;
            }
            bool collides = false;
            for (int j = 0; j < accepted.Count; j++)
            {
                if (Intersects(candidate, candidates[accepted[j]], gap))
                {
                    collides = true;
                    break;
                }
            }
            if (!collides)
            {
                keep[index] = true;
                accepted.Add(index);
            }
        }
        return keep;
    }

    internal static bool Intersects(MapLabelCandidate a, MapLabelCandidate b, float gap)
    {
        return a.X < b.Right + gap && b.X < a.Right + gap
            && a.Y < b.Bottom + gap && b.Y < a.Bottom + gap;
    }

    private static bool IsFinite(MapLabelCandidate c)
    {
        return IsFinite(c.X) && IsFinite(c.Y) && IsFinite(c.Width) && IsFinite(c.Height);
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
