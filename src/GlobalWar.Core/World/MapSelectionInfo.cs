using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GlobalWar.Core.World;

public enum MapSelectionKind
{
    None = 0,
    Sector = 1,
    Point = 2,
    Body = 3,
    Field = 4,
    Tunnel = 5
}

/// <summary>
/// One "label: value" row of the map inspector. Localization keys are relative to GlobalWar/WarMap.
/// Rendering: ValueKey (if set) else ValueText, then ValueSuffix, then UnitKey.
/// </summary>
public sealed class MapInfoField
{
    public string LabelKey { get; set; } = "";
    public string ValueKey { get; set; } = "";
    public string ValueText { get; set; } = "";
    public string ValueSuffix { get; set; } = "";
    public string UnitKey { get; set; } = "";
}

public sealed class MapInfoControlShare
{
    public int FactionId { get; set; }
    public float Fraction { get; set; }
    public int Percent { get; set; }
    public string FactionKey { get; set; } = "";
}

public sealed class MapInfoPointEntry
{
    public int Id { get; set; }
    public StrategicPointKind Kind { get; set; }
    public int FactionId { get; set; }
    public string KindKey { get; set; } = "";
    public string FactionKey { get; set; } = "";
    public bool IsKeyPoint { get; set; }
}

/// <summary>
/// Inspector data for the selected map object. This class is the single place that decides what
/// intelligence is shown for a selection (Q17): Unknown sectors/points/tunnels are never exposed,
/// Explored sectors reveal no control or points, Visible sectors show full sector data.
/// </summary>
public sealed class MapSelectionInfo
{
    public const string KeyPrefix = "GlobalWar/WarMap/";

    public MapSelectionKind Kind { get; set; }
    public int Id { get; set; }
    public int Q { get; set; }
    public int R { get; set; }
    public string TitleKey { get; set; } = "";
    public string TitleArg { get; set; } = "";
    public string StatusKey { get; set; } = "";
    public string NoteKey { get; set; } = "";
    public List<MapInfoField> Fields { get; set; } = new List<MapInfoField>();
    public List<MapInfoControlShare> Control { get; set; } = new List<MapInfoControlShare>();
    public List<MapInfoPointEntry> Points { get; set; } = new List<MapInfoPointEntry>();

    public static string KindKey(StrategicPointKind kind)
    {
        return kind switch
        {
            StrategicPointKind.Station => KeyPrefix + "KindStation",
            StrategicPointKind.Base => KeyPrefix + "KindBase",
            StrategicPointKind.Shipyard => KeyPrefix + "KindShipyard",
            StrategicPointKind.Hub => KeyPrefix + "KindHub",
            StrategicPointKind.Deposit => KeyPrefix + "KindDeposit",
            StrategicPointKind.RadarTower => KeyPrefix + "KindRadarTower",
            _ => KeyPrefix + "KindUnknown"
        };
    }

    public static string RadarKindKey(RadarSourceKind kind)
    {
        return kind switch
        {
            RadarSourceKind.Tower => KeyPrefix + "RadarKindTower",
            RadarSourceKind.Station => KeyPrefix + "RadarKindStation",
            RadarSourceKind.Ship => KeyPrefix + "RadarKindShip",
            _ => KeyPrefix + "KindUnknown"
        };
    }

    public static string BodyKindKey(CelestialKind kind)
    {
        return kind switch
        {
            CelestialKind.Star => KeyPrefix + "BodyKindStar",
            CelestialKind.Planet => KeyPrefix + "BodyKindPlanet",
            CelestialKind.Moon => KeyPrefix + "BodyKindMoon",
            _ => KeyPrefix + "KindUnknown"
        };
    }

    public static string FactionKey(int factionId)
    {
        if (factionId == 0) return KeyPrefix + "Faction0";
        if (factionId == 1) return KeyPrefix + "Faction1";
        return KeyPrefix + "FactionNeutral";
    }

    public static string VisibilityKey(SectorVisibility visibility)
    {
        return visibility switch
        {
            SectorVisibility.Visible => KeyPrefix + "StatusVisible",
            SectorVisibility.Explored => KeyPrefix + "StatusExplored",
            _ => KeyPrefix + "StatusUnknown"
        };
    }

    public static string ClassKey(SectorClass sectorClass)
    {
        return sectorClass switch
        {
            SectorClass.Controlled => KeyPrefix + "ClassControlled",
            SectorClass.Contested => KeyPrefix + "ClassContested",
            _ => KeyPrefix + "ClassNeutral"
        };
    }

    /// <summary>
    /// Maps a celestial rule id ("cosmoteer.planet_terra") to the localization key of its display
    /// name, or an empty string when the suffix is unknown.
    /// </summary>
    public static string PlanetKeyForRuleId(string? ruleId)
    {
        string suffix = RuleSuffix(ruleId);
        return suffix switch
        {
            "sun" => KeyPrefix + "PlanetSun",
            "terra" => KeyPrefix + "PlanetTerra",
            "water" => KeyPrefix + "PlanetWater",
            "alien" => KeyPrefix + "PlanetAlien",
            "rocky" => KeyPrefix + "PlanetRocky",
            "sand" => KeyPrefix + "PlanetSand",
            "lava" => KeyPrefix + "PlanetLava",
            "gas" => KeyPrefix + "PlanetGas",
            "gas_ringed" => KeyPrefix + "PlanetGasRinged",
            "mini_sun" => KeyPrefix + "PlanetMiniSun",
            _ => ""
        };
    }

    /// <summary>
    /// Maps a celestial rule id to the vanilla sprite file name under Data/doodads/planets/.
    /// </summary>
    public static string PlanetSpriteFileForRuleId(string? ruleId)
    {
        string suffix = RuleSuffix(ruleId);
        if (suffix.Length == 0)
        {
            return "";
        }
        for (int i = 0; i < suffix.Length; i++)
        {
            char c = suffix[i];
            if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_'))
            {
                return "";
            }
        }
        return "planet_" + suffix + ".png";
    }

    private static string RuleSuffix(string? ruleId)
    {
        const string prefix = "cosmoteer.planet_";
        if (string.IsNullOrEmpty(ruleId) || !ruleId!.StartsWith(prefix, StringComparison.Ordinal))
        {
            return "";
        }
        return ruleId.Substring(prefix.Length);
    }

    public static MapSelectionInfo? BuildSectorInfo(WorldModel world, HexSectorState sector)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (sector == null) throw new ArgumentNullException(nameof(sector));
        if (sector.PlayerVisibility == SectorVisibility.Unknown)
        {
            return null;
        }
        var info = new MapSelectionInfo
        {
            Kind = MapSelectionKind.Sector,
            Id = 0,
            Q = sector.Q,
            R = sector.R,
            TitleKey = KeyPrefix + "SectorTitle",
            TitleArg = sector.Q.ToString(CultureInfo.InvariantCulture) + ", " + sector.R.ToString(CultureInfo.InvariantCulture),
            StatusKey = VisibilityKey(sector.PlayerVisibility)
        };
        if (sector.PlayerVisibility == SectorVisibility.Explored)
        {
            info.NoteKey = KeyPrefix + "NoteNoExactData";
            return info;
        }

        AddField(info, "FieldCenter", CoordinatesKm(new WorldVector2(sector.CenterX, sector.CenterY)));
        AddField(info, "FieldClass", valueKey: ClassKey(HexSectors.Classify(sector)));

        info.Control = BuildControlShares(sector.ControlByFaction);
        if (info.Control.Count == 0)
        {
            info.NoteKey = KeyPrefix + "NoteNoControl";
        }

        for (int i = 0; i < sector.StrategicPointIds.Count; i++)
        {
            StrategicPoint? point = FindPoint(world, sector.StrategicPointIds[i]);
            if (point == null)
            {
                continue;
            }
            info.Points.Add(new MapInfoPointEntry
            {
                Id = point.Id,
                Kind = point.Kind,
                FactionId = point.FactionId,
                KindKey = KindKey(point.Kind),
                FactionKey = FactionKey(point.FactionId),
                IsKeyPoint = point.IsKeyPoint
            });
        }
        return info;
    }

    public static MapSelectionInfo? BuildPointInfo(WorldModel world, StrategicPoint point)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (point == null) throw new ArgumentNullException(nameof(point));
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        HexCoord coord = HexSectors.WorldToHex(point.Position, hexRadius);
        HexSectorState? sector = HexSectors.FindSector(world, coord, includeUnknown: true);
        if (sector == null || sector.PlayerVisibility != SectorVisibility.Visible)
        {
            return null;
        }

        var info = new MapSelectionInfo
        {
            Kind = MapSelectionKind.Point,
            Id = point.Id,
            Q = sector.Q,
            R = sector.R,
            TitleKey = KindKey(point.Kind),
            TitleArg = point.Id.ToString(CultureInfo.InvariantCulture)
        };
        AddField(info, "FieldKind", valueKey: KindKey(point.Kind));
        AddField(info, "FieldFaction", valueKey: FactionKey(point.FactionId));
        AddField(info, "FieldId", valueText: point.Id.ToString(CultureInfo.InvariantCulture));
        AddField(info, "FieldSector", valueText: SectorText(sector.Q, sector.R));
        AddField(info, "FieldCoords", CoordinatesKm(point.Position));
        AddField(info, "FieldRadius", Distance(point.RadiusMeters));
        AddField(info, "FieldKeyPoint", valueKey: point.IsKeyPoint ? KeyPrefix + "Yes" : KeyPrefix + "No");

        RadarSource? source = FindRadarSource(world, point.Id);
        if (source != null)
        {
            AddField(info, "FieldRadarKind", valueKey: RadarKindKey(source.Kind));
            AddField(info, "FieldRadarRange", Distance(source.RangeMeters));
            if (source.AntiRadarRangeMeters > 0f)
            {
                AddField(info, "FieldAntiRadarRange", Distance(source.AntiRadarRangeMeters));
            }
            AddField(info, "FieldRadarActive", valueKey: source.IsActive ? KeyPrefix + "RadarActive" : KeyPrefix + "RadarInactive");
        }
        return info;
    }

    public static MapSelectionInfo BuildBodyInfo(WorldModel world, CelestialBody body)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (body == null) throw new ArgumentNullException(nameof(body));
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        HexCoord coord = HexSectors.WorldToHex(body.Position, hexRadius);
        HexSectorState? sector = HexSectors.FindSector(world, coord, includeUnknown: true);
        string nameKey = PlanetKeyForRuleId(body.RuleId);

        var info = new MapSelectionInfo
        {
            Kind = MapSelectionKind.Body,
            Id = body.Id,
            Q = sector?.Q ?? coord.Q,
            R = sector?.R ?? coord.R,
            TitleKey = nameKey.Length > 0 ? nameKey : KeyPrefix + "BodyTitle",
            StatusKey = BodyKindKey(body.Kind)
        };
        AddField(info, "FieldId", valueText: body.Id.ToString(CultureInfo.InvariantCulture));
        AddField(info, "FieldSector", valueText: SectorText(info.Q, info.R));
        AddField(info, "FieldCoords", CoordinatesKm(body.Position));
        AddField(info, "FieldRadius", Distance(body.RadiusMeters));
        AddField(info, "FieldScale", valueText: body.ScaleFactor.ToString("0.00", CultureInfo.InvariantCulture));
        if (body.ParentBodyId.HasValue)
        {
            AddField(info, "FieldParent", valueText: "#" + body.ParentBodyId.Value.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            AddField(info, "FieldParent", valueKey: KeyPrefix + "ParentNone");
        }
        AddField(info, "FieldKeyPoint", valueKey: body.IsKeyPoint ? KeyPrefix + "Yes" : KeyPrefix + "No");
        return info;
    }

    public static MapSelectionInfo BuildFieldInfo(WorldModel world, AsteroidFieldRecord field)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (field == null) throw new ArgumentNullException(nameof(field));
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        HexCoord coord = HexSectors.WorldToHex(field.Position, hexRadius);
        HexSectorState? sector = HexSectors.FindSector(world, coord, includeUnknown: true);

        var info = new MapSelectionInfo
        {
            Kind = MapSelectionKind.Field,
            Id = field.Id,
            Q = sector?.Q ?? coord.Q,
            R = sector?.R ?? coord.R,
            TitleKey = KeyPrefix + "FieldTitle",
            TitleArg = field.Id.ToString(CultureInfo.InvariantCulture)
        };
        AddField(info, "FieldId", valueText: field.Id.ToString(CultureInfo.InvariantCulture));
        AddField(info, "FieldSector", valueText: SectorText(info.Q, info.R));
        AddField(info, "FieldCoords", CoordinatesKm(field.Position));
        AddField(info, "FieldRadius", Distance(field.RadiusMeters));
        AddField(info, "FieldFaction", valueKey: FactionKey(field.FactionId));
        AddField(info, "FieldKeyPoint", valueKey: field.IsKeyPoint ? KeyPrefix + "Yes" : KeyPrefix + "No");
        if (sector != null && sector.PlayerVisibility == SectorVisibility.Visible)
        {
            string? oreKey = OreKey(field.DepositsHint);
            if (oreKey != null)
            {
                AddField(info, "FieldDeposits", valueKey: oreKey);
            }
            else
            {
                AddField(info, "FieldDeposits", valueText: field.DepositsHint);
            }
        }
        return info;
    }

    public static MapSelectionInfo? BuildTunnelInfo(WorldModel world, TunnelPair tunnel)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (tunnel == null) throw new ArgumentNullException(nameof(tunnel));
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        HexSectorState? sectorA = HexSectors.FindSector(world, HexSectors.WorldToHex(tunnel.A, hexRadius), includeUnknown: true);
        HexSectorState? sectorB = HexSectors.FindSector(world, HexSectors.WorldToHex(tunnel.B, hexRadius), includeUnknown: true);
        if (sectorA == null || sectorB == null ||
            sectorA.PlayerVisibility != SectorVisibility.Visible ||
            sectorB.PlayerVisibility != SectorVisibility.Visible)
        {
            return null;
        }

        StrategicPoint? pointA = FindPoint(world, tunnel.AId);
        StrategicPoint? pointB = FindPoint(world, tunnel.BId);
        var info = new MapSelectionInfo
        {
            Kind = MapSelectionKind.Tunnel,
            Id = tunnel.Id,
            Q = sectorA.Q,
            R = sectorA.R,
            TitleKey = KeyPrefix + "TunnelTitle",
            TitleArg = tunnel.Id.ToString(CultureInfo.InvariantCulture)
        };
        AddField(info, "FieldId", valueText: tunnel.Id.ToString(CultureInfo.InvariantCulture));
        AddEndpointField(info, "FieldTunnelA", tunnel.AId, tunnel.A, pointA);
        AddEndpointField(info, "FieldTunnelB", tunnel.BId, tunnel.B, pointB);
        return info;
    }

    private static void AddEndpointField(MapSelectionInfo info, string label, int pointId, WorldVector2 position, StrategicPoint? point)
    {
        info.Fields.Add(new MapInfoField
        {
            LabelKey = KeyPrefix + label,
            ValueKey = point != null ? KindKey(point.Kind) : KeyPrefix + "KindUnknown",
            ValueSuffix = " #" + pointId.ToString(CultureInfo.InvariantCulture) + " (" +
                (position.X / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + ", " +
                (position.Y / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + ")",
            UnitKey = KeyPrefix + "UnitKm"
        });
    }

    /// <summary>
    /// Converts sector control fractions to integer percentages that always sum to 100 using the
    /// largest-remainder method (ties go to the lower faction id). Returns an empty list for empty or
    /// non-positive control data.
    /// </summary>
    public static List<MapInfoControlShare> BuildControlShares(SortedDictionary<int, float>? control)
    {
        var shares = new List<MapInfoControlShare>();
        if (control == null || control.Count == 0)
        {
            return shares;
        }
        float total = 0f;
        foreach (KeyValuePair<int, float> pair in control)
        {
            if (pair.Value > 0f && !float.IsNaN(pair.Value) && !float.IsInfinity(pair.Value))
            {
                total += pair.Value;
            }
        }
        if (!(total > 0f))
        {
            return shares;
        }
        var entries = new List<(int FactionId, float Fraction, float Exact, int Floor)>(control.Count);
        int floorSum = 0;
        foreach (KeyValuePair<int, float> pair in control)
        {
            float fraction = pair.Value > 0f && !float.IsNaN(pair.Value) && !float.IsInfinity(pair.Value) ? pair.Value : 0f;
            float exact = fraction / total * 100f;
            int floor = (int)MathF.Floor(exact + 1e-4f);
            floorSum += floor;
            entries.Add((pair.Key, fraction, exact, floor));
        }
        int remaining = 100 - floorSum;
        if (remaining > 0)
        {
            entries.Sort((a, b) =>
            {
                float remA = a.Exact - a.Floor;
                float remB = b.Exact - b.Floor;
                int c = remB.CompareTo(remA);
                return c != 0 ? c : a.FactionId.CompareTo(b.FactionId);
            });
            for (int i = 0; i < entries.Count && remaining > 0; i++, remaining--)
            {
                var e = entries[i];
                entries[i] = (e.FactionId, e.Fraction, e.Exact, e.Floor + 1);
            }
            entries.Sort((a, b) => a.FactionId.CompareTo(b.FactionId));
        }
        for (int i = 0; i < entries.Count; i++)
        {
            shares.Add(new MapInfoControlShare
            {
                FactionId = entries[i].FactionId,
                Fraction = entries[i].Fraction,
                Percent = entries[i].Floor,
                FactionKey = FactionKey(entries[i].FactionId)
            });
        }
        return shares;
    }

    public static string FactionSummary(IEnumerable<MapInfoControlShare> shares)
    {
        var sb = new StringBuilder();
        sb.Append('[');
        bool first = true;
        foreach (MapInfoControlShare share in shares)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append(share.FactionId.ToString(CultureInfo.InvariantCulture)).Append(':').Append(share.Percent.ToString(CultureInfo.InvariantCulture)).Append('%');
        }
        sb.Append(']');
        return sb.ToString();
    }

    /// <summary>
    /// Deterministic single-line summary used in the selection log and tests.
    /// </summary>
    public string DebugSummary()
    {
        var sb = new StringBuilder();
        sb.Append("kind=").Append(Kind);
        sb.Append(" id=").Append(Id.ToString(CultureInfo.InvariantCulture));
        sb.Append(" q=").Append(Q.ToString(CultureInfo.InvariantCulture));
        sb.Append(" r=").Append(R.ToString(CultureInfo.InvariantCulture));
        sb.Append(" title=").Append(TitleKey);
        if (TitleArg.Length > 0) sb.Append('/').Append(TitleArg);
        if (StatusKey.Length > 0) sb.Append(" status=").Append(StatusKey);
        if (NoteKey.Length > 0) sb.Append(" note=").Append(NoteKey);
        sb.Append(" fields=[");
        for (int i = 0; i < Fields.Count; i++)
        {
            if (i > 0) sb.Append(';');
            MapInfoField f = Fields[i];
            sb.Append(f.LabelKey).Append('=');
            if (f.ValueKey.Length > 0) sb.Append(f.ValueKey); else sb.Append(f.ValueText);
            if (f.ValueSuffix.Length > 0) sb.Append(f.ValueSuffix);
            if (f.UnitKey.Length > 0) sb.Append(' ').Append(f.UnitKey);
        }
        sb.Append("] control=[");
        for (int i = 0; i < Control.Count; i++)
        {
            if (i > 0) sb.Append(';');
            sb.Append(Control[i].FactionId.ToString(CultureInfo.InvariantCulture)).Append(':').Append(Control[i].Percent.ToString(CultureInfo.InvariantCulture)).Append('%');
        }
        sb.Append("] points=[");
        for (int i = 0; i < Points.Count; i++)
        {
            if (i > 0) sb.Append(';');
            sb.Append(Points[i].Id.ToString(CultureInfo.InvariantCulture)).Append(':').Append(Points[i].Kind).Append(':').Append(Points[i].FactionId.ToString(CultureInfo.InvariantCulture));
        }
        sb.Append(']');
        return sb.ToString();
    }

    public static StrategicPoint? FindPoint(WorldModel world, int id)
    {
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            if (world.StrategicPoints[i].Id == id)
            {
                return world.StrategicPoints[i];
            }
        }
        return null;
    }

    public static RadarSource? FindRadarSource(WorldModel world, int id)
    {
        if (world.Radar == null)
        {
            return null;
        }
        for (int i = 0; i < world.Radar.Sources.Count; i++)
        {
            if (world.Radar.Sources[i].Id == id)
            {
                return world.Radar.Sources[i];
            }
        }
        return null;
    }

    private static void AddField(MapSelectionInfo info, string label, string? valueKey = null, string? valueText = null,
        string? valueSuffix = null, string? unitKey = null)
    {
        info.Fields.Add(new MapInfoField
        {
            LabelKey = KeyPrefix + label,
            ValueKey = valueKey ?? "",
            ValueText = valueText ?? "",
            ValueSuffix = valueSuffix ?? "",
            UnitKey = unitKey ?? ""
        });
    }

    private static void AddField(MapSelectionInfo info, string label, (string Text, string UnitKey) value)
    {
        AddField(info, label, valueText: value.Text, unitKey: value.UnitKey);
    }

    private static string SectorText(int q, int r)
    {
        return q.ToString(CultureInfo.InvariantCulture) + ", " + r.ToString(CultureInfo.InvariantCulture);
    }

    private static (string Text, string UnitKey) CoordinatesKm(WorldVector2 position)
    {
        return (
            (position.X / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + ", " +
            (position.Y / 1000f).ToString("0.0", CultureInfo.InvariantCulture),
            KeyPrefix + "UnitKm");
    }

    private static (string Text, string UnitKey) Distance(float meters)
    {
        if (MathF.Abs(meters) >= 1000f)
        {
            return ((meters / 1000f).ToString("0.0", CultureInfo.InvariantCulture), KeyPrefix + "UnitKm");
        }
        return (MathF.Round(meters).ToString("0", CultureInfo.InvariantCulture), KeyPrefix + "UnitMeters");
    }

    private static string? OreKey(string? hint)
    {
        if (string.IsNullOrEmpty(hint))
        {
            return null;
        }
        switch (hint)
        {
            case "iron": return KeyPrefix + "OreIron";
            case "copper": return KeyPrefix + "OreCopper";
            case "carbon": return KeyPrefix + "OreCarbon";
            case "gold": return KeyPrefix + "OreGold";
            case "tritanium": return KeyPrefix + "OreTritanium";
            case "sulfur": return KeyPrefix + "OreSulfur";
            case "uranium": return KeyPrefix + "OreUranium";
            case "hyperium": return KeyPrefix + "OreHyperium";
            default: return null;
        }
    }
}
