using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;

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
/// Descriptions are built here as well, from the same gated data.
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
    public MapDescription Description { get; set; } = new MapDescription();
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
        if (factionId == 2) return KeyPrefix + "Faction2";
        if (factionId == 3) return KeyPrefix + "Faction3";
        if (factionId == 4) return KeyPrefix + "Faction4";
        if (factionId == 5) return KeyPrefix + "Faction5";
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

    /// <summary>
    /// Finds the strategic sector matching a world hex (stage 6: control/owner live in StrategyState).
    /// </summary>
    public static SectorState? FindStrategySector(StrategyState? strategy, int q, int r)
    {
        if (strategy == null)
        {
            return null;
        }
        for (int i = 0; i < strategy.Sectors.Count; i++)
        {
            SectorState sector = strategy.Sectors[i];
            if (sector.Q == q && sector.R == r)
            {
                return sector;
            }
        }
        return null;
    }

    /// <summary>
    /// Current owner of a strategic point: the living station record bound to the point wins,
    /// a destroyed station leaves the point neutral, otherwise the static world faction.
    /// </summary>
    public static int EffectivePointFaction(StrategicPoint point, StrategyState? strategy)
    {
        if (strategy == null)
        {
            return point.FactionId;
        }
        int? found = null;
        for (int i = 0; i < strategy.Stations.Count; i++)
        {
            StationRecord station = strategy.Stations[i];
            if (station.StrategicPointId != point.Id)
            {
                continue;
            }
            if (station.DestroyedAtTick <= 0 && station.Health > 0f)
            {
                return station.FactionId;
            }
            found = -1;
        }
        return found ?? point.FactionId;
    }

    private static SortedDictionary<int, float> StrategyControl(SectorState sector)
    {
        var control = new SortedDictionary<int, float>();
        int owner = sector.OwnerFactionId;
        // Stage 6: non-coalition owners (pirates/traders/mining/mercenaries) hold a sector whole;
        // the A/B influence bars stay meaningful only for the two coalitions.
        if (owner >= FactionModel.Pirates && owner <= FactionModel.Mercenaries && FactionModel.IsKnown(owner))
        {
            control[owner] = 1f;
            return control;
        }
        if (sector.ControlA > 0f)
        {
            control[0] = sector.ControlA / 100f;
        }
        if (sector.ControlB > 0f)
        {
            control[1] = sector.ControlB / 100f;
        }
        return control;
    }

    private static SectorClass ClassifyStrategySector(SectorState sector)
    {
        if (sector.OwnerFactionId >= 0 && FactionModel.IsKnown(sector.OwnerFactionId))
        {
            return SectorClass.Controlled;
        }
        if (sector.ControlA / 100f >= SectorControlRules.ContestedThreshold
            && sector.ControlB / 100f >= SectorControlRules.ContestedThreshold)
        {
            return SectorClass.Contested;
        }
        return SectorClass.Neutral;
    }

    public static MapSelectionInfo? BuildSectorInfo(WorldModel world, HexSectorState sector, StrategyState? strategy = null)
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
            info.Description = MapDescriptions.ForSector(sector.Q, sector.R, sector.PlayerVisibility, SectorClass.Neutral, info.Control, 0);
            return info;
        }

        SectorState? live = FindStrategySector(strategy, sector.Q, sector.R);
        SectorClass sectorClass;
        if (live != null)
        {
            info.Control = BuildControlShares(StrategyControl(live));
            sectorClass = ClassifyStrategySector(live);
        }
        else
        {
            info.Control = BuildControlShares(sector.ControlByFaction);
            sectorClass = HexSectors.Classify(sector);
        }
        for (int i = 0; i < sector.StrategicPointIds.Count; i++)
        {
            StrategicPoint? point = FindPoint(world, sector.StrategicPointIds[i]);
            if (point == null)
            {
                continue;
            }
            int faction = EffectivePointFaction(point, strategy);
            info.Points.Add(new MapInfoPointEntry
            {
                Id = point.Id,
                Kind = point.Kind,
                FactionId = faction,
                KindKey = KindKey(point.Kind),
                FactionKey = FactionKey(faction),
                IsKeyPoint = point.IsKeyPoint
            });
        }
        info.Description = MapDescriptions.ForSector(sector.Q, sector.R, sector.PlayerVisibility, sectorClass, info.Control, info.Points.Count);
        return info;
    }

    public static MapSelectionInfo? BuildPointInfo(WorldModel world, StrategicPoint point, StrategyState? strategy = null)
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
            Description = MapDescriptions.ForPoint(world, point, EffectivePointFaction(point, strategy), strategy)
        };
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
        string kindKey = BodyKindKey(body.Kind);

        int q = sector?.Q ?? coord.Q;
        int r = sector?.R ?? coord.R;
        var info = new MapSelectionInfo
        {
            Kind = MapSelectionKind.Body,
            Id = body.Id,
            Q = q,
            R = r,
            TitleKey = nameKey.Length > 0 ? nameKey : KeyPrefix + "BodyTitle",
            StatusKey = kindKey,
            Description = MapDescriptions.ForBody(world, body, nameKey, kindKey)
        };
        return info;
    }

    public static MapSelectionInfo BuildFieldInfo(WorldModel world, AsteroidFieldRecord field)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));
        if (field == null) throw new ArgumentNullException(nameof(field));
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        HexCoord coord = HexSectors.WorldToHex(field.Position, hexRadius);
        HexSectorState? sector = HexSectors.FindSector(world, coord, includeUnknown: true);
        bool visible = sector != null && sector.PlayerVisibility == SectorVisibility.Visible;

        var info = new MapSelectionInfo
        {
            Kind = MapSelectionKind.Field,
            Id = field.Id,
            Q = sector?.Q ?? coord.Q,
            R = sector?.R ?? coord.R,
            TitleKey = KeyPrefix + "FieldTitle",
            Description = MapDescriptions.ForField(field, visible)
        };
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
            Description = MapDescriptions.ForTunnel(tunnel, pointA, pointB)
        };
        return info;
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
        else if (remaining < 0)
        {
            // T69: the +1e-4 floor guard can overshoot 100; give back from the smallest fractional
            // remainder (most negative first) while keeping every floor >= 0.
            entries.Sort((a, b) =>
            {
                float remA = a.Exact - a.Floor;
                float remB = b.Exact - b.Floor;
                int c = remA.CompareTo(remB);
                return c != 0 ? c : a.FactionId.CompareTo(b.FactionId);
            });
            for (int i = 0; i < entries.Count && remaining < 0; i++)
            {
                var e = entries[i];
                if (e.Floor <= 0)
                {
                    continue;
                }
                entries[i] = (e.FactionId, e.Fraction, e.Exact, e.Floor - 1);
                remaining++;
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
        if (Description.Key.Length > 0) sb.Append(" desc=").Append(Description.Key);
        sb.Append(" control=[");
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

    public static string? OreKey(string? hint)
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
