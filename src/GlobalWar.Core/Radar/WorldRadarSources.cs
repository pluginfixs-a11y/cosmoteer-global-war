using System;
using System.Collections.Generic;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Radar;

public sealed class StaticRadarSource
{
    public int Id { get; set; }
    public string Key { get; set; } = "";
    public int FactionId { get; set; } = -1;
    public WorldVector2 Position { get; set; }
    public float RangeMeters { get; set; }
    public RadarTargetKind Kind { get; set; } = RadarTargetKind.Station;
    public bool IsTower => Kind == RadarTargetKind.Tower;
    public bool IsAlive { get; set; } = true;
}

/// <summary>
/// Static radar emitters/targets: strategy station records (all kinds) plus neutral world
/// points (Station/RadarTower, faction -1) that have no station record. Single source of
/// truth, no duplicates by strategic point id. No anti-radar in the new radar system.
/// </summary>
public static class WorldRadarSources
{
    public static List<StaticRadarSource> Build(WorldModel? world, StrategyState? strategy, RadarTuning? tuning = null)
    {
        RadarTuning t = tuning ?? new RadarTuning();
        var result = new List<StaticRadarSource>();
        if (world == null) return result;
        var pointById = new Dictionary<int, StrategicPoint>();
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint p = world.StrategicPoints[i];
            if (p != null) pointById[p.Id] = p;
        }
        var usedPointIds = new HashSet<int>();
        if (strategy != null && strategy.Stations != null)
        {
            for (int i = 0; i < strategy.Stations.Count; i++)
            {
                StationRecord record = strategy.Stations[i];
                if (record == null) continue;
                StrategicPointKind pointKind = record.Kind;
                int? pointId = record.StrategicPointId;
                if (pointId.HasValue && pointById.TryGetValue(pointId.Value, out StrategicPoint? point))
                {
                    pointKind = point.Kind;
                    usedPointIds.Add(point.Id);
                }
                bool tower = pointKind == StrategicPointKind.RadarTower;
                result.Add(new StaticRadarSource
                {
                    Id = record.Id,
                    Key = "station:" + record.Id,
                    FactionId = record.FactionId,
                    Position = record.Position,
                    RangeMeters = tower ? t.TowerRangeMeters : t.StationRangeMeters,
                    Kind = tower ? RadarTargetKind.Tower : RadarTargetKind.Station,
                    IsAlive = record.DestroyedAtTick <= 0 && record.Health > 0f
                });
            }
        }
        // Neutral world points (and world-only fallback when strategy is null).
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint p = world.StrategicPoints[i];
            if (p == null) continue;
            if (p.Kind != StrategicPointKind.Station && p.Kind != StrategicPointKind.RadarTower) continue;
            if (usedPointIds.Contains(p.Id)) continue;
            if (strategy != null && p.FactionId != StrategyFactions.Neutral) continue;
            bool tower = p.Kind == StrategicPointKind.RadarTower;
            result.Add(new StaticRadarSource
            {
                Id = 1_000_000 + p.Id,
                Key = "point:" + p.Id,
                FactionId = p.FactionId,
                Position = p.Position,
                RangeMeters = tower ? t.TowerRangeMeters : t.StationRangeMeters,
                Kind = tower ? RadarTargetKind.Tower : RadarTargetKind.Station,
                IsAlive = true
            });
        }
        result.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        return result;
    }

    public static RadarEntity ToEntity(StaticRadarSource source, RadarTuning? tuning = null)
    {
        RadarTuning t = tuning ?? new RadarTuning();
        return new RadarEntity
        {
            Key = source.Key,
            Kind = source.Kind,
            FactionId = source.FactionId,
            Position = source.Position,
            Signal = source.IsTower ? t.SignalTower : t.SignalStation,
            RecordKey = source.Key,
            Name = "",
            ShipCount = 1,
            RadarBlocks = 1,
            Mode = RadarMode.Sphere,
            Active = true,
            IsStation = true,
            StaticRangeMeters = source.RangeMeters,
            IsAlive = source.IsAlive,
            IsObserverOwn = false
        };
    }
}

public static class RadarScouting
{
    /// <summary>True when point is covered by friendly static radars or extra friendly coverage circles.</summary>
    public static bool IsCovered(WorldModel world, StrategyState? strategy, WorldVector2 point, int factionId, IReadOnlyList<RadarCoverageCircle>? extra = null, RadarTuning? tuning = null)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        List<StaticRadarSource> sources = WorldRadarSources.Build(world, strategy, tuning);
        return IsCovered(sources, point, factionId, extra);
    }

    /// <summary>
    /// H3-m4: overload for callers that already built the static source list once per pass
    /// (avoids rebuilding station/tower sources for every sector).
    /// </summary>
    public static bool IsCovered(IReadOnlyList<StaticRadarSource> sources, WorldVector2 point, int factionId, IReadOnlyList<RadarCoverageCircle>? extra = null)
    {
        if (sources == null) throw new ArgumentNullException(nameof(sources));
        for (int i = 0; i < sources.Count; i++)
        {
            StaticRadarSource s = sources[i];
            if (!s.IsAlive || s.FactionId != factionId || s.RangeMeters <= 0f) continue;
            if (point.DistanceSquaredTo(s.Position) <= s.RangeMeters * s.RangeMeters)
            {
                return true;
            }
        }
        if (extra != null)
        {
            for (int i = 0; i < extra.Count; i++)
            {
                RadarCoverageCircle c = extra[i];
                if (c.RangeMeters > 0f && point.DistanceSquaredTo(c.Center) <= c.RangeMeters * c.RangeMeters)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static List<HexSectorState> GetCoveredSectors(WorldModel world, StrategyState? strategy, int factionId, IReadOnlyList<RadarCoverageCircle>? extra = null, RadarTuning? tuning = null)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        List<StaticRadarSource> sources = WorldRadarSources.Build(world, strategy, tuning);
        var result = new List<HexSectorState>();
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            HexSectorState sector = world.Sectors[i];
            var center = new WorldVector2(sector.CenterX, sector.CenterY);
            if (IsCovered(sources, center, factionId, extra))
            {
                result.Add(sector);
            }
        }
        return result;
    }
}
