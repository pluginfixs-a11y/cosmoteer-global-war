using System.Collections.Generic;

namespace GlobalWar.Core.World;

public enum CelestialKind
{
    Star = 0,
    Planet = 1,
    Moon = 2
}

public enum StrategicPointKind
{
    Station = 0,
    Base = 1,
    Shipyard = 2,
    Hub = 3,
    Deposit = 4,
    RadarTower = 5
}

public enum SectorVisibility
{
    Unknown = 0,
    Explored = 1,
    Visible = 2
}

public enum RadarSourceKind
{
    Tower = 0,
    Station = 1,
    Ship = 2
}

public sealed class CelestialBody
{
    public int Id { get; set; }
    public CelestialKind Kind { get; set; }
    public string RuleId { get; set; } = "";
    public WorldVector2 Position { get; set; }
    public float RadiusMeters { get; set; }
    public float ScaleFactor { get; set; } = 1f;
    public int? ParentBodyId { get; set; }
    public bool IsKeyPoint { get; set; }
    public int FactionId { get; set; } = -1;
}

public sealed class AsteroidFieldRecord
{
    public int Id { get; set; }
    public WorldVector2 Position { get; set; }
    public float RadiusMeters { get; set; }
    public bool IsKeyPoint { get; set; }
    public string DepositsHint { get; set; } = "";
    public int FactionId { get; set; } = -1;
}

public sealed class StrategicPoint
{
    public int Id { get; set; }
    public StrategicPointKind Kind { get; set; }
    public WorldVector2 Position { get; set; }
    public float RadiusMeters { get; set; }
    public int FactionId { get; set; } = -1;
    public bool IsKeyPoint { get; set; }
}

public sealed class TunnelPair
{
    public int Id { get; set; }
    public int AId { get; set; }
    public int BId { get; set; }
    public WorldVector2 A { get; set; }
    public WorldVector2 B { get; set; }
}

public sealed class HexSectorState
{
    public int Q { get; set; }
    public int R { get; set; }
    public float CenterX { get; set; }
    public float CenterY { get; set; }
    public List<int> StrategicPointIds { get; set; } = new List<int>();
    public SortedDictionary<int, float> ControlByFaction { get; set; } = new SortedDictionary<int, float>();
    public SectorVisibility PlayerVisibility { get; set; } = SectorVisibility.Unknown;
}

public sealed class RadarSource
{
    public int Id { get; set; }
    public int FactionId { get; set; } = -1;
    public WorldVector2 Position { get; set; }
    public float RangeMeters { get; set; }
    public float AntiRadarRangeMeters { get; set; }
    public RadarSourceKind Kind { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed partial class RadarModel
{
    public List<RadarSource> Sources { get; set; } = new List<RadarSource>();
    public float ShipRadarRangeMeters { get; set; }
}

public sealed class WorldModel
{
    public int Version { get; set; } = 1;
    public ulong Seed { get; set; }
    public float RadiusMeters { get; set; }
    public float SoftBorderRadiusMeters { get; set; }
    public WorldVector2 HomeSpawn { get; set; }
    public int PlayerFactionId { get; set; } = 0;
    public List<CelestialBody> CelestialBodies { get; set; } = new List<CelestialBody>();
    public List<AsteroidFieldRecord> AsteroidFields { get; set; } = new List<AsteroidFieldRecord>();
    public List<StrategicPoint> StrategicPoints { get; set; } = new List<StrategicPoint>();
    public List<TunnelPair> TunnelCandidates { get; set; } = new List<TunnelPair>();
    public List<HexSectorState> Sectors { get; set; } = new List<HexSectorState>();
    public RadarModel Radar { get; set; } = new RadarModel();
}

public sealed class SectorFullInfo
{
    public int Q { get; set; }
    public int R { get; set; }
    public float CenterX { get; set; }
    public float CenterY { get; set; }
    public List<StrategicPoint> StrategicPoints { get; set; } = new List<StrategicPoint>();
    public SortedDictionary<int, float> ControlByFaction { get; set; } = new SortedDictionary<int, float>();
}
