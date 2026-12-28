using System;
using System.Collections.Generic;

namespace GlobalWar.Core.World;

public struct HexCoord : IEquatable<HexCoord>
{
    public int Q { get; }
    public int R { get; }

    public HexCoord(int q, int r)
    {
        Q = q;
        R = r;
    }

    public bool Equals(HexCoord other) => Q == other.Q && R == other.R;
    public override bool Equals(object? obj) => obj is HexCoord other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Q, R);
    public override string ToString() => "(" + Q + "," + R + ")";
}

public enum SectorClass
{
    Neutral = 0,
    Contested = 1,
    Controlled = 2
}

public static class SectorControlRules
{
    public const float ControlledThreshold = 0.6f;
    public const float ContestedThreshold = 0.25f;
    public const float CaptureThreshold = 0.6f;
    public const float CaptureRatePerHour = 0.05f;
    public const float CaptureTickSeconds = 3600f;
}

public static class HexSectors
{
    public static float HexRadiusMetersFor(float worldRadiusMeters)
    {
        return RoundToNearest(worldRadiusMeters / 10f, 500f);
    }

    private static float RoundToNearest(float value, float step)
    {
        return MathF.Round(value / step) * step;
    }

    public static HexCoord WorldToHex(WorldVector2 point, float hexRadiusMeters)
    {
        if (!(hexRadiusMeters > 0f) || float.IsNaN(hexRadiusMeters) || float.IsInfinity(hexRadiusMeters))
        {
            throw new ArgumentOutOfRangeException(nameof(hexRadiusMeters));
        }
        float size = hexRadiusMeters;
        float sqrt3 = MathF.Sqrt(3f);
        float q = (sqrt3 / 3f * point.X - 1f / 3f * point.Y) / size;
        float r = (2f / 3f * point.Y) / size;
        return CubeRound(q, r);
    }

    public static WorldVector2 HexToWorldCenter(HexCoord hex, float hexRadiusMeters)
    {
        if (!(hexRadiusMeters > 0f) || float.IsNaN(hexRadiusMeters) || float.IsInfinity(hexRadiusMeters))
        {
            throw new ArgumentOutOfRangeException(nameof(hexRadiusMeters));
        }
        float size = hexRadiusMeters;
        float sqrt3 = MathF.Sqrt(3f);
        float x = size * sqrt3 * (hex.Q + hex.R / 2f);
        float y = size * 1.5f * hex.R;
        return new WorldVector2(x, y);
    }

    public static IEnumerable<HexCoord> Neighbors(HexCoord hex)
    {
        yield return new HexCoord(hex.Q + 1, hex.R);
        yield return new HexCoord(hex.Q + 1, hex.R - 1);
        yield return new HexCoord(hex.Q, hex.R - 1);
        yield return new HexCoord(hex.Q - 1, hex.R);
        yield return new HexCoord(hex.Q - 1, hex.R + 1);
        yield return new HexCoord(hex.Q, hex.R + 1);
    }

    private static HexCoord CubeRound(float q, float r)
    {
        float x = q;
        float z = r;
        float y = -x - z;
        int rx = (int)MathF.Round(x);
        int ry = (int)MathF.Round(y);
        int rz = (int)MathF.Round(z);
        float dx = MathF.Abs(rx - x);
        float dy = MathF.Abs(ry - y);
        float dz = MathF.Abs(rz - z);
        if (dx > dy && dx > dz)
        {
            rx = -ry - rz;
        }
        else if (dy > dz)
        {
            ry = -rx - rz;
        }
        else
        {
            rz = -rx - ry;
        }
        return new HexCoord(rx, rz);
    }

    public static void Populate(WorldModel world)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        float radius = world.RadiusMeters;
        float hexRadius = HexRadiusMetersFor(radius);
        if (!(hexRadius > 0f) || float.IsNaN(hexRadius) || float.IsInfinity(hexRadius))
        {
            throw new ArgumentOutOfRangeException(nameof(world), "world radius is too small for hex sectors");
        }
        world.Sectors.Clear();

        int maxRing = (int)MathF.Ceiling((radius + hexRadius) / (1.5f * hexRadius)) + 1;
        var sectors = new List<HexSectorState>();
        for (int q = -maxRing; q <= maxRing; q++)
        {
            for (int r = -maxRing; r <= maxRing; r++)
            {
                int s = -q - r;
                if (Math.Abs(s) > maxRing)
                {
                    continue;
                }
                WorldVector2 center = HexToWorldCenter(new HexCoord(q, r), hexRadius);
                if (center.Length > radius + hexRadius)
                {
                    continue;
                }
                sectors.Add(new HexSectorState
                {
                    Q = q,
                    R = r,
                    CenterX = center.X,
                    CenterY = center.Y,
                    PlayerVisibility = SectorVisibility.Unknown
                });
            }
        }
        sectors.Sort((a, b) =>
        {
            int c = a.Q.CompareTo(b.Q);
            return c != 0 ? c : a.R.CompareTo(b.R);
        });
        var byCoord = new Dictionary<HexCoord, HexSectorState>(sectors.Count);
        for (int i = 0; i < sectors.Count; i++)
        {
            byCoord[new HexCoord(sectors[i].Q, sectors[i].R)] = sectors[i];
        }

        var weights = new Dictionary<long, Dictionary<int, float>>();
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint point = world.StrategicPoints[i];
            HexCoord hex = WorldToHex(point.Position, hexRadius);
            if (!byCoord.TryGetValue(hex, out HexSectorState? sector))
            {
                throw new InvalidOperationException("No hex sector for strategic point " + point.Id + " at " + hex);
            }
            sector.StrategicPointIds.Add(point.Id);
            long key = SectorKey(sector.Q, sector.R);
            if (!weights.TryGetValue(key, out Dictionary<int, float>? counts))
            {
                counts = new Dictionary<int, float>();
                weights[key] = counts;
            }
            counts.TryGetValue(point.FactionId, out float current);
            counts[point.FactionId] = current + 1f;
        }

        for (int i = 0; i < sectors.Count; i++)
        {
            HexSectorState sector = sectors[i];
            sector.StrategicPointIds.Sort();
            sector.ControlByFaction.Clear();
            if (sector.StrategicPointIds.Count > 0 && weights.TryGetValue(SectorKey(sector.Q, sector.R), out Dictionary<int, float>? counts))
            {
                float total = 0f;
                foreach (float value in counts.Values)
                {
                    total += value;
                }
                foreach (KeyValuePair<int, float> pair in counts)
                {
                    sector.ControlByFaction[pair.Key] = pair.Value / total;
                }
            }
        }
        world.Sectors = sectors;

        UpdatePlayerVisibility(world, world.HomeSpawn, 0.12f * radius);
    }

    public static SectorClass Classify(HexSectorState sector)
    {
        if (sector == null) throw new ArgumentNullException(nameof(sector));
        int bestFaction = -1;
        float best = 0f;
        int contestedCount = 0;
        foreach (KeyValuePair<int, float> pair in sector.ControlByFaction)
        {
            if (pair.Key < 0)
            {
                continue;
            }
            if (pair.Value >= SectorControlRules.ContestedThreshold)
            {
                contestedCount++;
            }
            if (pair.Value > best || (pair.Value == best && pair.Key < bestFaction))
            {
                best = pair.Value;
                bestFaction = pair.Key;
            }
        }
        if (bestFaction >= 0 && best >= SectorControlRules.ControlledThreshold)
        {
            return SectorClass.Controlled;
        }
        if (contestedCount >= 2)
        {
            return SectorClass.Contested;
        }
        return SectorClass.Neutral;
    }

    public static int ControllingFaction(HexSectorState sector)
    {
        if (sector == null) throw new ArgumentNullException(nameof(sector));
        int bestFaction = -1;
        float best = 0f;
        foreach (KeyValuePair<int, float> pair in sector.ControlByFaction)
        {
            if (pair.Key < 0) continue;
            if (pair.Value > best || (pair.Value == best && pair.Key < bestFaction))
            {
                best = pair.Value;
                bestFaction = pair.Key;
            }
        }
        return best >= SectorControlRules.ControlledThreshold ? bestFaction : -1;
    }

    public static float FactionControl(HexSectorState sector, int factionId)
    {
        if (sector == null) throw new ArgumentNullException(nameof(sector));
        sector.ControlByFaction.TryGetValue(factionId, out float value);
        return value;
    }

    public static bool CanFlipControl(HexSectorState sector, int attackerFaction)
    {
        return FactionControl(sector, attackerFaction) >= SectorControlRules.CaptureThreshold;
    }

    public static float CaptureProgressPerHour(HexSectorState sector, int attackerFaction)
    {
        float current = FactionControl(sector, attackerFaction);
        float delta = SectorControlRules.CaptureRatePerHour;
        return MathF.Min(1f, current + delta);
    }

    /// <summary>
    /// Finds the hex sector with the given axial coordinates. Unknown sectors are not returned
    /// unless includeUnknown is true (player-facing lookups must not reveal unexplored sectors).
    /// </summary>
    public static HexSectorState? FindSector(WorldModel world, HexCoord coord, bool includeUnknown = false)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            HexSectorState sector = world.Sectors[i];
            if (sector.Q == coord.Q && sector.R == coord.R)
            {
                if (!includeUnknown && sector.PlayerVisibility == SectorVisibility.Unknown)
                {
                    return null;
                }
                return sector;
            }
        }
        return null;
    }

    public static SectorFullInfo GetFullSectorInfo(WorldModel world, HexSectorState sector)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (sector == null) throw new ArgumentNullException(nameof(sector));
        var info = new SectorFullInfo
        {
            Q = sector.Q,
            R = sector.R,
            CenterX = sector.CenterX,
            CenterY = sector.CenterY
        };
        foreach (KeyValuePair<int, float> pair in sector.ControlByFaction)
        {
            info.ControlByFaction[pair.Key] = pair.Value;
        }
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint point = world.StrategicPoints[i];
            if (sector.StrategicPointIds.Contains(point.Id))
            {
                info.StrategicPoints.Add(point);
            }
        }
        return info;
    }

    private static long SectorKey(int q, int r)
    {
        return ((long)q << 32) ^ (uint)r;
    }

    public static void UpdatePlayerVisibility(
        WorldModel world,
        WorldVector2 observerPos,
        float sightRadiusMeters,
        IReadOnlyList<GlobalWar.Core.Radar.RadarCoverageCircle>? friendlyRadarCoverage = null,
        GlobalWar.Core.Strategy.StrategyState? strategy = null)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        UpdatePlayerVisibilityCore(world, observerPos, null, sightRadiusMeters, friendlyRadarCoverage, strategy);
    }

    /// <summary>
    /// Multi-anchor visibility: a sector stays Visible when it is within sight of ANY anchor.
    /// Evaluating all anchors before mutating sectors prevents the last anchor from demoting the
    /// sectors revealed by the previous ones.
    /// </summary>
    public static void UpdatePlayerVisibility(
        WorldModel world,
        IReadOnlyList<WorldVector2> observerPositions,
        float sightRadiusMeters,
        IReadOnlyList<GlobalWar.Core.Radar.RadarCoverageCircle>? friendlyRadarCoverage = null,
        GlobalWar.Core.Strategy.StrategyState? strategy = null)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        // An empty anchor list means "no observer": nothing is in sight (do not fall back to (0,0)).
        UpdatePlayerVisibilityCore(world, default, observerPositions ?? Array.Empty<WorldVector2>(), sightRadiusMeters, friendlyRadarCoverage, strategy);
    }

    private static void UpdatePlayerVisibilityCore(
        WorldModel world,
        WorldVector2 singleAnchor,
        IReadOnlyList<WorldVector2>? manyAnchors,
        float sightRadiusMeters,
        IReadOnlyList<GlobalWar.Core.Radar.RadarCoverageCircle>? friendlyRadarCoverage,
        GlobalWar.Core.Strategy.StrategyState? strategy)
    {
        // T22: a NaN/negative sight radius would make every distance check false and hide every sector.
        if (!float.IsFinite(sightRadiusMeters) || sightRadiusMeters < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(sightRadiusMeters), sightRadiusMeters, "sightRadiusMeters must be finite and >= 0");
        }
        float sightSq = sightRadiusMeters * sightRadiusMeters;
        // H3-m4: static radar sources do not change while one visibility pass runs over all sectors.
        IReadOnlyList<GlobalWar.Core.Radar.StaticRadarSource> radarSources = GlobalWar.Core.Radar.WorldRadarSources.Build(world, strategy);
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            HexSectorState sector = world.Sectors[i];
            var center = new WorldVector2(sector.CenterX, sector.CenterY);
            bool inSight = false;
            if (manyAnchors != null)
            {
                for (int a = 0; a < manyAnchors.Count; a++)
                {
                    float dx = center.X - manyAnchors[a].X;
                    float dy = center.Y - manyAnchors[a].Y;
                    if (dx * dx + dy * dy <= sightSq)
                    {
                        inSight = true;
                        break;
                    }
                }
            }
            else
            {
                float dx = center.X - singleAnchor.X;
                float dy = center.Y - singleAnchor.Y;
                inSight = dx * dx + dy * dy <= sightSq;
            }
            if (inSight)
            {
                if (sector.PlayerVisibility != SectorVisibility.Visible)
                {
                    sector.PlayerVisibility = SectorVisibility.Visible;
                }
                continue;
            }
            if (sector.PlayerVisibility == SectorVisibility.Visible)
            {
                sector.PlayerVisibility = SectorVisibility.Explored;
            }
            if (sector.PlayerVisibility == SectorVisibility.Unknown &&
                GlobalWar.Core.Radar.RadarScouting.IsCovered(radarSources, center, world.PlayerFactionId, friendlyRadarCoverage))
            {
                sector.PlayerVisibility = SectorVisibility.Explored;
            }
        }
    }
}
