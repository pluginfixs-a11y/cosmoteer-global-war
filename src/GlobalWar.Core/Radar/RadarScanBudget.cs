using System;
using System.Collections.Generic;

namespace GlobalWar.Core.Radar;

/// <summary>
/// H4-M2: pure priority/budget rules for the runtime's per-ship part scan cache.
/// Priority ships (own local ships, the best radar ship, known emitters, new keys,
/// damage-invalidated or part-changed ships) are rescanned immediately (0.5 s TTL on top of
/// invalidation); every other ship is refreshed through a round-robin budget of at most
/// <see cref="MaxFallbackScansPerStep"/> scans per radar step with a <see cref="FallbackTtlSeconds"/>
/// fallback TTL so a ship that starts emitting without a damage event is still picked up.
/// </summary>
public static class RadarScanBudget
{
    public const int MaxFallbackScansPerStep = 4;
    public const float PriorityTtlSeconds = 0.5f;
    public const float FallbackTtlSeconds = 5f;

    public readonly struct Request
    {
        public Request(
            int index,
            bool isOwn,
            bool isBest,
            bool cachedEmitter,
            bool hasCache,
            bool invalidated,
            bool partChanged,
            float ageSeconds)
        {
            Index = index;
            IsOwn = isOwn;
            IsBest = isBest;
            CachedEmitter = cachedEmitter;
            HasCache = hasCache;
            Invalidated = invalidated;
            PartChanged = partChanged;
            AgeSeconds = ageSeconds;
        }

        public int Index { get; }
        public bool IsOwn { get; }
        public bool IsBest { get; }
        public bool CachedEmitter { get; }
        public bool HasCache { get; }
        public bool Invalidated { get; }
        public bool PartChanged { get; }
        public float AgeSeconds { get; }
    }

    /// <summary>Immediate class: no cache yet (new key), invalidated, part changed, own, best or a known emitter.</summary>
    public static bool IsPriority(Request request)
    {
        return !request.HasCache || request.Invalidated || request.PartChanged
            || request.IsOwn || request.IsBest || request.CachedEmitter;
    }

    /// <summary>Priority requests bypass the round-robin budget when their 0.5 s TTL elapsed (or the cache is invalid).</summary>
    public static bool ShouldScanImmediate(Request request)
    {
        if (!IsPriority(request)) return false;
        return !request.HasCache || request.Invalidated || request.PartChanged
            || request.AgeSeconds >= PriorityTtlSeconds;
    }

    /// <summary>Non-priority requests are only refreshed when the 5 s fallback TTL elapsed.</summary>
    public static bool IsFallbackDue(Request request)
    {
        return !IsPriority(request) && request.AgeSeconds >= FallbackTtlSeconds;
    }

    /// <summary>
    /// Selects up to <paramref name="maxScans"/> due fallback requests starting at <paramref name="cursor"/>
    /// and wrapping around (round-robin: every due ship is refreshed within a few steps). Writes positions
    /// into <paramref name="selected"/> and advances <paramref name="cursor"/> past the last checked entry.
    /// </summary>
    public static int SelectFallback(IReadOnlyList<Request> requests, ref int cursor, int maxScans, List<int> selected)
    {
        if (selected == null) throw new ArgumentNullException(nameof(selected));
        selected.Clear();
        if (requests == null) return 0;
        int count = requests.Count;
        if (count <= 0 || maxScans <= 0)
        {
            cursor = 0;
            return 0;
        }
        if (cursor < 0 || cursor >= count) cursor = 0;
        int scanned = 0;
        int visited = 0;
        int pos = cursor;
        while (scanned < maxScans && visited < count)
        {
            if (IsFallbackDue(requests[pos]))
            {
                selected.Add(pos);
                scanned++;
            }
            pos++;
            if (pos >= count) pos = 0;
            visited++;
        }
        cursor = pos;
        return scanned;
    }
}
