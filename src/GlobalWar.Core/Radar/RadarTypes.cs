using System;
using System.Collections.Generic;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Radar;

public enum RadarMode
{
    Cone = 0,
    Hemisphere = 1,
    Sphere = 2
}

public enum RadarTargetKind
{
    Ship = 0,
    Fleet = 1,
    Convoy = 2,
    Station = 3,
    Tower = 4,
    Wreck = 5
}

public enum RadarIdentity
{
    Unknown = 0,
    Enemy = 1,
    Neutral = 2,
    Ally = 3
}

public enum ContactState
{
    BearingOnly = 0,
    Tracked = 1
}

public enum RwrState
{
    None = 0,
    Illuminated = 1,
    Detected = 2,
    Locking = 3,
    Locked = 4
}

/// <summary>Runtime radar entity: a ship, strategic record, station/tower or neutral world point.</summary>
public sealed class RadarEntity
{
    public string Key { get; set; } = "";
    public RadarTargetKind Kind { get; set; } = RadarTargetKind.Ship;
    public int FactionId { get; set; } = -1;
    public WorldVector2 Position { get; set; }
    public float HeadingRadians { get; set; }
    public WorldVector2 Velocity { get; set; }
    public float Signal { get; set; } = 0.57f;
    public string RecordKey { get; set; } = "";
    public string Name { get; set; } = "";
    public string ClassName { get; set; } = "";
    public int PartCount { get; set; }
    public int ShipCount { get; set; } = 1;
    public float Power { get; set; }
    public int RadarBlocks { get; set; }
    public RadarMode Mode { get; set; } = RadarMode.Cone;
    /// <summary>Radar emitting (false for passive ships). Stations always emit.</summary>
    public bool Active { get; set; } = true;
    public bool IsStation { get; set; }
    public float StaticRangeMeters { get; set; }
    public bool IsAlive { get; set; } = true;
    public bool IsObserverOwn { get; set; }
    /// <summary>Abstract strategic record (far Fleet/Convoy without a physical ship): contact only, never an RWR source.</summary>
    public bool IsAbstract { get; set; }
}

public sealed class RadarContact
{
    public string TargetKey { get; set; } = "";
    public string RecordKey { get; set; } = "";
    public RadarTargetKind Kind { get; set; }
    public int FactionId { get; set; } = -1;
    public ContactState State { get; set; }
    public RadarIdentity Identity { get; set; }
    public float CreatedSweep { get; set; }
    public int SnapshotIndex { get; set; }
    public string ClassLabel { get; set; } = "";
    public float Progress { get; set; }
    public bool Detected { get; set; }
    public bool Classified { get; set; }
    /// <summary>Abstract strategic record (far Fleet/Convoy): can be tracked/classified but never locked.</summary>
    public bool IsAbstract { get; set; }
    /// <summary>017: target is lit by the observer right now (false while the track is decaying after leaving the zone; such a contact cannot start a lock). Default true so direct API tests without Step still work.</summary>
    public bool Illuminated { get; set; } = true;
    public bool Revealed { get; set; }
    public bool IsAlly => Identity == RadarIdentity.Ally;
    public float BearingDegrees { get; set; }
    public float RangeMeters { get; set; }
    public float SpeedMetersPerSecond { get; set; }
    public float Quality { get; set; }
    public string Name { get; set; } = "";
    public int PartCountEstimate { get; set; }
    public int ShipCount { get; set; }
    public float SnapshotTime { get; set; } = -1000f;
    public float SnapshotBearingErrorDeg { get; set; }
    public float SnapshotRangeErrorMeters { get; set; }
    public float SnapshotSpeedError { get; set; }
    /// <summary>Noisy snapshot point in world meters (observer position at snapshot time + noisy bearing/range).</summary>
    public bool HasSnapshotPosition { get; set; }
    public float SnapshotWorldX { get; set; }
    public float SnapshotWorldY { get; set; }
    public float SnapshotVelocityX { get; set; }
    public float SnapshotVelocityY { get; set; }
    public float PrevSnapshotWorldX { get; set; }
    public float PrevSnapshotWorldY { get; set; }
    public float PrevSnapshotVelocityX { get; set; }
    public float PrevSnapshotVelocityY { get; set; }
    public float PrevSnapshotTime { get; set; } = -1000f;
}

public sealed class RadarLock
{
    public string SourceKey { get; set; } = "";
    public string TargetKey { get; set; } = "";
    public float Progress { get; set; }
    public bool Locked => Progress >= 1f;
}

public sealed class RadarRwrBurst
{
    public string SourceKey { get; set; } = "";
    public float BearingDegrees { get; set; }
    public RwrState State { get; set; }
    public float Progress { get; set; }
    /// <summary>Range from the own ship to the emitter (meters); only positions the RWR arc, never shown as a number.</summary>
    public float SourceRangeMeters { get; set; }
}

public sealed class EnemyTrackEntry
{
    public float TrackProgress;
    public float LockProgress;
    public bool StillIlluminated;
}

/// <summary>Per-observer radar picture (player or AI; one per player for co-op API).</summary>
public sealed class RadarObserver
{
    public string Key { get; set; } = "";
    public int FactionId { get; set; }
    public string BestShipKey { get; set; } = "";
    public WorldVector2 BestPosition { get; set; }
    public float BestHeadingRadians { get; set; }
    public RadarMode BestMode { get; set; } = RadarMode.Cone;
    public float BestRangeMeters { get; set; }
    public float BestClarity { get; set; } = 1f;
    public int BestRadarBlocks { get; set; }
    /// <summary>False while the best ship's radar is in passive mode (radar off, RWR listening only).</summary>
    public bool BestActive { get; set; } = true;
    public bool HasBestShip { get; set; }
    public Dictionary<string, RadarContact> Contacts { get; } = new Dictionary<string, RadarContact>(StringComparer.Ordinal);
    public List<RadarLock> Locks { get; } = new List<RadarLock>();
    public List<RadarRwrBurst> Rwr { get; } = new List<RadarRwrBurst>();
    public Dictionary<string, EnemyTrackEntry> EnemyTracks { get; } = new Dictionary<string, EnemyTrackEntry>(StringComparer.Ordinal);
    /// <summary>Contacts migrated this step (old target key -> new target key), e.g. a fleet record -> its first real ship.</summary>
    public Dictionary<string, string> Migrations { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    /// <summary>World sweep bearing computed by the Core on LastStepTime (read by the GUI to draw exactly what Core swept).</summary>
    public float SweepDegrees { get; internal set; }
    internal float PreviousSweepDegrees { get; set; }
    public double LastStepTime { get; internal set; } = double.NaN;

    /// <summary>T43: drop sweep/time continuity on a new session, load or logical-time rewind.</summary>
    public void ResetStepState()
    {
        LastStepTime = double.NaN;
        SweepDegrees = 0f;
        PreviousSweepDegrees = 0f;
    }
}

public sealed class RadarStepContext
{
    public double Time { get; set; }
    public float Dt { get; set; }
    public List<RadarEntity> Entities { get; set; } = new List<RadarEntity>();
    /// <summary>Optional environment query: true when the world point is inside a vanilla nebula/storm.</summary>
    public Func<WorldVector2, bool>? InNebula { get; set; }
    /// <summary>
    /// Optional dynamic hostility (stage 6): when set, replaces the static faction matrix for contact
    /// identity, RWR and locks (e.g. coalitions are no longer enemies after capitulation, O-8).
    /// </summary>
    public Func<int, int, bool>? IsHostile { get; set; }
    public RadarTuning Tuning { get; set; } = new RadarTuning();
}
