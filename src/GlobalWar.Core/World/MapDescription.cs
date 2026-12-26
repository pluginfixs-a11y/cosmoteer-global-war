using System;
using System.Collections.Generic;
using System.Globalization;

namespace GlobalWar.Core.World;

/// <summary>
/// Short human-readable description of a selected map object (one or two sentences).
/// Localization keys live under GlobalWar/WarMap. Arguments starting with '@' are localization
/// keys themselves (the renderer resolves them); other arguments are literal text.
/// Built only from the gated data of MapSelectionInfo builders, so hidden information (Q17)
/// can never leak into a description.
/// </summary>
public sealed class MapDescription
{
    public const char KeyPrefixChar = '@';

    public string Key { get; set; } = "";
    public string[] Args { get; set; } = Array.Empty<string>();
    public string SecondKey { get; set; } = "";
    public string[] SecondArgs { get; set; } = Array.Empty<string>();

    public static string AsKey(string key) => key.Length > 0 && key[0] != KeyPrefixChar ? KeyPrefixChar + key : key;
}

public enum FactionRelation
{
    Neutral = 0,
    Own = 1,
    Other = 2
}

/// <summary>
/// Pure description builders for the war map inspector. No game types are referenced.
/// </summary>
public static class MapDescriptions
{
    private const string P = MapSelectionInfo.KeyPrefix;

    public static FactionRelation Relation(int playerFactionId, int ownerFactionId)
    {
        if (ownerFactionId >= 0 && ownerFactionId == playerFactionId)
        {
            return FactionRelation.Own;
        }
        return ownerFactionId >= 0 ? FactionRelation.Other : FactionRelation.Neutral;
    }

    /// <summary>
    /// Formats a distance in meters as kilometers with at most one decimal ("1.5", "60").
    /// </summary>
    public static string Km(float meters)
    {
        float km = meters / 1000f;
        return km.ToString("0.#", CultureInfo.InvariantCulture);
    }

    public static MapDescription ForSector(int q, int r, SectorVisibility visibility, SectorClass sectorClass,
        IReadOnlyList<MapInfoControlShare> control, int pointCount)
    {
        if (visibility != SectorVisibility.Visible || control == null || control.Count == 0)
        {
            return new MapDescription
            {
                Key = visibility == SectorVisibility.Visible ? P + "DescSectorNeutral" : P + "DescSectorExplored",
                Args = visibility == SectorVisibility.Visible
                    ? new[] { I(q), I(r), I(pointCount) }
                    : new[] { I(q), I(r) }
            };
        }
        MapInfoControlShare top = control[0];
        for (int i = 1; i < control.Count; i++)
        {
            if (control[i].Percent > top.Percent || (control[i].Percent == top.Percent && control[i].FactionId < top.FactionId))
            {
                top = control[i];
            }
        }
        string key = sectorClass == SectorClass.Contested ? P + "DescSectorContested" : P + "DescSectorControlled";
        return new MapDescription
        {
            Key = key,
            Args = new[] { I(q), I(r), MapDescription.AsKey(FactionKey(top.FactionId)), I(top.Percent), I(pointCount) }
        };
    }

    public static MapDescription ForPoint(WorldModel world, StrategicPoint point, RadarSource? radar)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (point == null) throw new ArgumentNullException(nameof(point));
        FactionRelation relation = Relation(world.PlayerFactionId, point.FactionId);
        string keyPointSuffix = point.IsKeyPoint ? MapDescription.AsKey(P + "DescKeyPointSuffix") : "";
        string kind = MapDescription.AsKey(MapSelectionInfo.KindKey(point.Kind));
        var description = new MapDescription();
        switch (relation)
        {
            case FactionRelation.Own:
                description.Key = P + "DescPointOwn";
                description.Args = new[] { kind, keyPointSuffix };
                break;
            case FactionRelation.Other:
                description.Key = P + "DescPointEnemy";
                description.Args = new[] { kind, MapDescription.AsKey(MapSelectionInfo.FactionKey(point.FactionId)), keyPointSuffix };
                break;
            default:
                description.Key = P + "DescPointNeutral";
                description.Args = new[] { kind, keyPointSuffix };
                break;
        }
        if (radar != null)
        {
            string active = MapDescription.AsKey(P + (radar.IsActive ? "RadarActive" : "RadarInactive"));
            if (radar.AntiRadarRangeMeters > 0f)
            {
                description.SecondKey = P + "DescPointRadarAnti";
                description.SecondArgs = new[] { Km(radar.RangeMeters), Km(radar.AntiRadarRangeMeters), active };
            }
            else
            {
                description.SecondKey = P + "DescPointRadar";
                description.SecondArgs = new[] { Km(radar.RangeMeters), active };
            }
        }
        return description;
    }

    public static MapDescription ForBody(WorldModel world, CelestialBody body, string nameKey, string kindKey)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (body == null) throw new ArgumentNullException(nameof(body));
        if (body.Kind == CelestialKind.Moon && body.ParentBodyId.HasValue)
        {
            CelestialBody? parent = FindBody(world, body.ParentBodyId.Value);
            string parentKey = parent != null ? MapSelectionInfo.PlanetKeyForRuleId(parent.RuleId) : "";
            if (parentKey.Length == 0)
            {
                parentKey = P + "BodyTitle";
            }
            return new MapDescription
            {
                Key = P + "DescBodyMoon",
                Args = new[] { MapDescription.AsKey(parentKey) }
            };
        }
        string nameArg = MapDescription.AsKey(nameKey.Length > 0 ? nameKey : P + "BodyTitle");
        return new MapDescription
        {
            Key = P + "DescBody",
            Args = new[] { nameArg, MapDescription.AsKey(kindKey) }
        };
    }

    public static MapDescription ForField(AsteroidFieldRecord field, bool sectorVisible)
    {
        if (field == null) throw new ArgumentNullException(nameof(field));
        if (sectorVisible)
        {
            string ore = MapSelectionInfo.OreKey(field.DepositsHint) ?? (P + "DescUnknownOre");
            return new MapDescription
            {
                Key = P + "DescFieldVisible",
                Args = new[] { MapDescription.AsKey(ore) }
            };
        }
        return new MapDescription
        {
            Key = P + "DescFieldHidden",
            Args = Array.Empty<string>()
        };
    }

    public static MapDescription ForTunnel(TunnelPair tunnel, StrategicPoint? pointA, StrategicPoint? pointB)
    {
        if (tunnel == null) throw new ArgumentNullException(nameof(tunnel));
        string a = MapDescription.AsKey(pointA != null ? MapSelectionInfo.KindKey(pointA.Kind) : P + "KindUnknown");
        string b = MapDescription.AsKey(pointB != null ? MapSelectionInfo.KindKey(pointB.Kind) : P + "KindUnknown");
        return new MapDescription
        {
            Key = P + "DescTunnel",
            Args = new[] { a, b }
        };
    }

    private static string FactionKey(int factionId) => MapSelectionInfo.FactionKey(factionId);

    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static CelestialBody? FindBody(WorldModel world, int id)
    {
        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            if (world.CelestialBodies[i].Id == id)
            {
                return world.CelestialBodies[i];
            }
        }
        return null;
    }
}
