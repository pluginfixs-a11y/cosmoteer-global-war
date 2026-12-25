using System;
using System.Collections.Generic;

namespace GlobalWar.Core.World;

/// <summary>
/// Stage 4 radar/anti-radar coverage defaults. Fractions of the world radius.
/// These numbers are Stage 4 defaults (*), not owner answers, and may be tuned in Stage 6/12.
/// </summary>
public static class RadarRules
{
    public const float TowerRangeFraction = 0.12f;
    public const float StationRangeFraction = 0.08f;
    public const float ShipRangeFraction = 0.03f;
    public const float TowerAntiRadarFraction = 0.06f;
    public const int MinAntiRadarTowers = 2;
    public const int MaxAntiRadarTowers = 4;
}

public sealed partial class RadarModel
{
    public void AddSource(RadarSource source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        for (int i = 0; i < Sources.Count; i++)
        {
            if (Sources[i].Id == source.Id)
            {
                throw new InvalidOperationException("Duplicate radar source id: " + source.Id);
            }
        }
        Sources.Add(source);
    }

    public bool RemoveSource(int sourceId)
    {
        for (int i = 0; i < Sources.Count; i++)
        {
            if (Sources[i].Id == sourceId)
            {
                Sources.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    public bool SetActive(int sourceId, bool active)
    {
        for (int i = 0; i < Sources.Count; i++)
        {
            if (Sources[i].Id == sourceId)
            {
                Sources[i].IsActive = active;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// True when point is within range of at least one active source of observerFaction
    /// and not inside the anti-radar radius of any active source of a different faction.
    /// </summary>
    public bool CoverageAt(WorldModel world, WorldVector2 point, int observerFaction)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (!IsCoveredIgnoringAntiRadar(point, observerFaction))
        {
            return false;
        }
        for (int i = 0; i < Sources.Count; i++)
        {
            RadarSource s = Sources[i];
            if (!s.IsActive || s.FactionId == observerFaction)
            {
                continue;
            }
            if (s.AntiRadarRangeMeters > 0f && point.DistanceTo(s.Position) <= s.AntiRadarRangeMeters)
            {
                return false;
            }
        }
        return true;
    }

    public bool IsCoveredIgnoringAntiRadar(WorldVector2 point, int observerFaction)
    {
        for (int i = 0; i < Sources.Count; i++)
        {
            RadarSource s = Sources[i];
            if (!s.IsActive || s.FactionId != observerFaction)
            {
                continue;
            }
            if (s.RangeMeters > 0f && point.DistanceTo(s.Position) <= s.RangeMeters)
            {
                return true;
            }
        }
        return false;
    }

    public bool GetContactVisible(WorldModel world, WorldVector2 point, int observerFaction)
    {
        return CoverageAt(world, point, observerFaction);
    }

    public List<HexSectorState> GetCoveredSectors(WorldModel world, int factionId)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        var result = new List<HexSectorState>();
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            HexSectorState sector = world.Sectors[i];
            var center = new WorldVector2(sector.CenterX, sector.CenterY);
            if (CoverageAt(world, center, factionId))
            {
                result.Add(sector);
            }
        }
        return result;
    }

    /// <summary>
    /// Fills world.Radar from strategic points. Deterministic and depends only on points/radius.
    /// </summary>
    public static void Populate(WorldModel world)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (world.Radar == null)
        {
            world.Radar = new RadarModel();
        }
        RadarModel radar = world.Radar;
        radar.Sources.Clear();
        float radius = world.RadiusMeters;
        radar.ShipRadarRangeMeters = RadarRules.ShipRangeFraction * radius;
        var towers = new List<StrategicPoint>();
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            if (world.StrategicPoints[i].Kind == StrategicPointKind.RadarTower)
            {
                towers.Add(world.StrategicPoints[i]);
            }
        }
        var antiIds = new HashSet<int>();
        foreach (int faction in new[] { 0, 1 })
        {
            int need = 2;
            for (int i = 0; i < towers.Count && need > 0 && antiIds.Count < RadarRules.MaxAntiRadarTowers; i++)
            {
                if (towers[i].FactionId == faction && antiIds.Add(towers[i].Id))
                {
                    need--;
                }
            }
        }
        for (int i = 0; i < towers.Count && antiIds.Count < RadarRules.MaxAntiRadarTowers; i++)
        {
            if (towers[i].FactionId >= 0)
            {
                antiIds.Add(towers[i].Id);
            }
        }
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint point = world.StrategicPoints[i];
            if (point.Kind == StrategicPointKind.RadarTower)
            {
                bool anti = antiIds.Contains(point.Id);
                radar.AddSource(new RadarSource
                {
                    Id = point.Id,
                    FactionId = point.FactionId,
                    Position = point.Position,
                    RangeMeters = RadarRules.TowerRangeFraction * radius,
                    AntiRadarRangeMeters = anti ? RadarRules.TowerAntiRadarFraction * radius : 0f,
                    Kind = RadarSourceKind.Tower,
                    IsActive = true
                });
            }
            else if (point.Kind == StrategicPointKind.Station)
            {
                radar.AddSource(new RadarSource
                {
                    Id = point.Id,
                    FactionId = point.FactionId,
                    Position = point.Position,
                    RangeMeters = RadarRules.StationRangeFraction * radius,
                    AntiRadarRangeMeters = 0f,
                    Kind = RadarSourceKind.Station,
                    IsActive = true
                });
            }
        }
    }
}
