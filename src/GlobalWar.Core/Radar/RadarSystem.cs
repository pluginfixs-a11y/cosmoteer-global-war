using System;
using System.Collections.Generic;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Radar;

/// <summary>Deterministic radar/RWR simulation (Core, game-free).</summary>
public sealed class RadarSystem
{
    private const float GridCellSize = 5000f;

    private readonly struct Illumination
    {
        public Illumination(float clarity, RadarEntity source, bool inNebula, float detectionRange)
        {
            Clarity = clarity;
            Source = source;
            InNebula = inNebula;
            DetectionRange = detectionRange;
        }

        public float Clarity { get; }
        public RadarEntity Source { get; }
        public bool InNebula { get; }
        public float DetectionRange { get; }
    }

    /// <summary>Target grid (H4-M1): 5 km cells, reused across steps; query returns entity indices ascending.</summary>
    private sealed class SpatialGrid
    {
        private sealed class Cell
        {
            public Cell(int cx, int cy)
            {
                Cx = cx;
                Cy = cy;
            }

            public readonly int Cx;
            public readonly int Cy;
            public readonly List<int> Indices = new List<int>(4);
            public int Stamp;
        }

        private readonly float _cellSize;
        private readonly Dictionary<long, Cell> _cells = new Dictionary<long, Cell>();
        private readonly List<Cell> _used = new List<Cell>();
        private readonly List<long> _pruneKeys = new List<long>();
        private int _stamp;

        public SpatialGrid(float cellSize)
        {
            _cellSize = cellSize > 0f ? cellSize : 5000f;
        }

        public void Begin()
        {
            _stamp++;
            if (_cells.Count > _used.Count + 256)
            {
                int previous = _stamp - 1;
                _pruneKeys.Clear();
                foreach (KeyValuePair<long, Cell> kv in _cells)
                {
                    if (kv.Value.Stamp < previous) _pruneKeys.Add(kv.Key);
                }
                for (int i = 0; i < _pruneKeys.Count; i++) _cells.Remove(_pruneKeys[i]);
            }
            _used.Clear();
        }

        private int CellCoord(float value)
        {
            return (int)MathF.Floor(value / _cellSize);
        }

        private static long CellKey(int cx, int cy)
        {
            return ((long)cx << 32) ^ (uint)cy;
        }

        public void Add(int index, WorldVector2 position)
        {
            if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)) return;
            int cx = CellCoord(position.X);
            int cy = CellCoord(position.Y);
            long key = CellKey(cx, cy);
            if (!_cells.TryGetValue(key, out Cell? cell))
            {
                cell = new Cell(cx, cy);
                _cells[key] = cell;
            }
            if (cell.Stamp != _stamp)
            {
                cell.Stamp = _stamp;
                cell.Indices.Clear();
                _used.Add(cell);
            }
            cell.Indices.Add(index);
        }

        /// <summary>
        /// Collects indices of entities in cells overlapping [center - radius, center + radius],
        /// sorted ascending so per-source target order matches the entity list order.
        /// Iterates whichever is smaller: the bounding-box cells or the occupied cells.
        /// </summary>
        public void Query(WorldVector2 center, float radius, List<int> results)
        {
            results.Clear();
            if (!(radius >= 0f) || !float.IsFinite(radius) || !float.IsFinite(center.X) || !float.IsFinite(center.Y)) return;
            float minX = center.X - radius;
            float maxX = center.X + radius;
            float minY = center.Y - radius;
            float maxY = center.Y + radius;
            int minCx = CellCoord(minX);
            int maxCx = CellCoord(maxX);
            int minCy = CellCoord(minY);
            int maxCy = CellCoord(maxY);
            long boxCells = (long)(maxCx - minCx + 1) * (maxCy - minCy + 1);
            if (boxCells <= _used.Count)
            {
                for (int cy = minCy; cy <= maxCy; cy++)
                {
                    for (int cx = minCx; cx <= maxCx; cx++)
                    {
                        if (_cells.TryGetValue(CellKey(cx, cy), out Cell? cell) && cell.Stamp == _stamp)
                        {
                            List<int> list = cell.Indices;
                            for (int i = 0; i < list.Count; i++) results.Add(list[i]);
                        }
                    }
                }
            }
            else
            {
                for (int c = 0; c < _used.Count; c++)
                {
                    Cell cell = _used[c];
                    if (cell.Cx < minCx || cell.Cx > maxCx || cell.Cy < minCy || cell.Cy > maxCy) continue;
                    List<int> list = cell.Indices;
                    for (int i = 0; i < list.Count; i++) results.Add(list[i]);
                }
            }
            if (results.Count > 1) results.Sort();
        }
    }

    public RadarTuning Tuning { get; }

    // Reused per-step buffers (Core step runs 10 Hz; avoid allocations on the hot path).
    private readonly Dictionary<string, Illumination> _lit = new Dictionary<string, Illumination>(StringComparer.Ordinal);
    private readonly List<(string OldKey, string NewKey, RadarEntity NewTarget)> _migrations = new List<(string, string, RadarEntity)>();
    private readonly List<string> _remove = new List<string>();
    private readonly HashSet<string> _activeRwrKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<RadarRwrBurst> _bursts = new List<RadarRwrBurst>();
    private readonly List<string> _staleTracks = new List<string>();
    private readonly List<RadarLock> _lockRemove = new List<RadarLock>();

    // H4-M1: O(1) entity lookup, one InNebula call per entity per step and a 5 km target grid.
    private readonly Dictionary<string, RadarEntity> _entityByKey = new Dictionary<string, RadarEntity>(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _indexByKey = new Dictionary<string, int>(StringComparer.Ordinal);
    private bool[] _nebula = Array.Empty<bool>();
    private readonly SpatialGrid _grid = new SpatialGrid(GridCellSize);
    private readonly List<int> _candidates = new List<int>();

    // H4-M1: RWR track keys ("enemy|best") are cached for the current best key instead of concatenated per step.
    private readonly Dictionary<string, string> _trackKeys = new Dictionary<string, string>(StringComparer.Ordinal);
    private string _trackKeyBest = "";
    private readonly List<string> _pruneTrackKeys = new List<string>();

    public RadarSystem(RadarTuning? tuning = null)
    {
        Tuning = tuning ?? new RadarTuning();
    }

    public static float SweepDegreesAt(double time, RadarTuning tuning)
    {
        double total = tuning.TotalSweepSeconds;
        if (total <= 0) return 0f;
        double turns = time / total;
        double frac = turns - Math.Floor(turns);
        return (float)(frac * 360.0);
    }

    /// <summary>
    /// Unfolded sector sweep phase q = (time * degPerSec) mod (4 * halfWidth): [0, 2*half) is the
    /// forward pass from the left wall to the right wall, [2*half, 4*half) is the return pass.
    /// </summary>
    public static float SweepPhaseDegrees(double time, RadarTuning tuning, float halfWidthDeg)
    {
        if (tuning == null) throw new ArgumentNullException(nameof(tuning));
        if (halfWidthDeg <= 1e-4f || tuning.SweepSecondsPer90 <= 1e-6f) return 0f;
        double period = 4.0 * halfWidthDeg;
        double q = time * (90.0 / tuning.SweepSecondsPer90);
        if (double.IsNaN(q) || double.IsInfinity(q)) return 0f;
        q -= Math.Floor(q / period) * period;
        return (float)q;
    }

    /// <summary>
    /// Owner 27.12.2026 15:04: in Cone/Hemisphere the beam bounces between the sector walls
    /// (left-right-left like a fighter radar). Offset in degrees relative to the nose heading,
    /// in [-halfWidth, +halfWidth]; speed stays 90 deg per SweepSecondsPer90.
    /// </summary>
    public static float SweepOffsetDegrees(double time, RadarTuning tuning, float halfWidthDeg)
    {
        float q = SweepPhaseDegrees(time, tuning, halfWidthDeg);
        float twice = 2f * halfWidthDeg;
        return q < twice ? -halfWidthDeg + q : 3f * halfWidthDeg - q;
    }

    /// <summary>World bearing of the sweep beam for the given mode: bouncing inside a sector, circular for Sphere.</summary>
    public static float SweepDegreesFor(float headingRadians, RadarMode mode, double time, RadarTuning tuning)
    {
        if (tuning == null) throw new ArgumentNullException(nameof(tuning));
        if (mode == RadarMode.Sphere)
        {
            return SweepDegreesAt(time, tuning);
        }
        float headingDeg = RadarGeometry.NormalizeDegrees(headingRadians * (180f / MathF.PI));
        float half = RadarGeometry.HalfWidthDegrees(mode);
        return RadarGeometry.NormalizeDegrees(headingDeg + SweepOffsetDegrees(time, tuning, half));
    }

    /// <summary>
    /// True when a bouncing sector beam crosses the bearing (offset relative to the nose, in
    /// [-halfWidth, +halfWidth]) during (prevTime, time]. Handles the wall bounce inside a step.
    /// </summary>
    public static bool SectorBeamCrossed(double prevTime, double time, float bearingOffsetDeg, RadarTuning tuning, float halfWidthDeg)
    {
        if (tuning == null) throw new ArgumentNullException(nameof(tuning));
        if (halfWidthDeg <= 1e-4f || tuning.SweepSecondsPer90 <= 1e-6f) return false;
        if (double.IsNaN(prevTime) || double.IsNaN(time) || time <= prevTime) return false;
        if (float.IsNaN(bearingOffsetDeg) || MathF.Abs(bearingOffsetDeg) > halfWidthDeg + 1e-3f) return false;
        float period = 4f * halfWidthDeg;
        double span = (time - prevTime) * (90.0 / tuning.SweepSecondsPer90);
        if (span >= period) return true;
        float q0 = SweepPhaseDegrees(prevTime, tuning, halfWidthDeg);
        double end = q0 + span;
        float x = Math.Clamp(bearingOffsetDeg, -halfWidthDeg, halfWidthDeg);
        // Forward pass reaches offset x at unfolded position x + half; the return pass at 3*half - x.
        double forward = x + halfWidthDeg;
        double backward = 3.0 * halfWidthDeg - x;
        for (int copy = 0; copy < 2; copy++)
        {
            double basePos = copy * (double)period;
            double f = basePos + forward;
            if (f > q0 && f <= end) return true;
            double b = basePos + backward;
            if (b > q0 && b <= end) return true;
        }
        return false;
    }

    public static bool BeamCrossed(float previousDeg, float currentDeg, float bearingDeg)
    {
        // T39: a sweep step of a full turn or more crosses every bearing.
        if (MathF.Abs(currentDeg - previousDeg) >= 360f)
        {
            return true;
        }
        float p = RadarGeometry.NormalizeDegrees(previousDeg);
        float c = RadarGeometry.NormalizeDegrees(currentDeg);
        float b = RadarGeometry.NormalizeDegrees(bearingDeg);
        if (c >= p)
        {
            return b >= p && b <= c;
        }
        return b >= p || b <= c;
    }

    public void Step(RadarObserver observer, RadarStepContext ctx)
    {
        if (observer == null) throw new ArgumentNullException(nameof(observer));
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        RadarTuning t = Tuning;
        Func<int, int, bool>? hostile = ctx.IsHostile;
        observer.Migrations.Clear();
        float dt = Math.Max(0f, ctx.Dt);
        // A backward time jump (load/rewind) must not sweep a huge fake arc and reveal contacts.
        bool timeRewind = !double.IsNaN(observer.LastStepTime) && ctx.Time < observer.LastStepTime - 1e-9;

        List<RadarEntity> entities = ctx.Entities;
        Dictionary<string, RadarEntity> byKey = _entityByKey;
        Dictionary<string, int> indexByKey = _indexByKey;
        byKey.Clear();
        indexByKey.Clear();
        if (_nebula.Length < entities.Count)
        {
            _nebula = new bool[entities.Count];
        }
        bool[] nebula = _nebula;
        Func<WorldVector2, bool>? inNebula = ctx.InNebula;
        _grid.Begin();
        for (int i = 0; i < entities.Count; i++)
        {
            RadarEntity? e = entities[i];
            if (e == null) continue;
            string key = e.Key;
            if (!byKey.ContainsKey(key))
            {
                byKey[key] = e;
                indexByKey[key] = i;
            }
            if (e.IsAlive)
            {
                nebula[i] = inNebula != null && inNebula(e.Position);
                _grid.Add(i, e.Position);
            }
            else
            {
                nebula[i] = false;
            }
        }

        RadarEntity? best = null;
        if (observer.BestShipKey != null) byKey.TryGetValue(observer.BestShipKey, out best);
        if (best == null || !best.IsAlive || best.Kind == RadarTargetKind.Wreck)
        {
            float idleSweep = SweepDegreesAt(ctx.Time, t);
            observer.PreviousSweepDegrees = idleSweep;
            observer.SweepDegrees = idleSweep;
            observer.HasBestShip = false;
            observer.Contacts.Clear();
            observer.Locks.Clear();
            observer.Rwr.Clear();
            observer.EnemyTracks.Clear();
            observer.LastStepTime = ctx.Time;
            return;
        }
        RadarProfile bestProfile = RadarGeometry.Profile(best, t);
        // Owner 27.12.2026 15:04: in Cone/Hemisphere the sweep beam bounces between the sector walls
        // (left-right-left, like a fighter radar); Sphere keeps the circular 360 degree sweep.
        bool bouncing = bestProfile.Mode != RadarMode.Sphere;
        float halfSweep = bouncing ? RadarGeometry.HalfWidthDegrees(bestProfile.Mode) : 0f;
        float sweep = SweepDegreesFor(best.HeadingRadians, bestProfile.Mode, ctx.Time, t);
        // T43-fix: after ResetStepState (LastStepTime = NaN) there is no stored previous sweep; using
        // SweepDegrees = 0 would let Sphere's BeamCrossed(0, sweep, bearing) treat 0..sweep as swept.
        // Derive the previous sweep from (ctx.Time - dt) instead, matching the bouncing SectorBeamCrossed
        // interval (and dt = 0 on a paused zero-dt step gives prevSweep == sweep, no fake crossing).
        float prevSweep = timeRewind
            ? sweep
            : double.IsNaN(observer.LastStepTime)
                ? SweepDegreesFor(best.HeadingRadians, bestProfile.Mode, ctx.Time - dt, t)
                : observer.SweepDegrees;
        double prevSweepTime = double.IsNaN(observer.LastStepTime) ? ctx.Time - dt : observer.LastStepTime;
        observer.PreviousSweepDegrees = prevSweep;
        observer.SweepDegrees = sweep;
        if (timeRewind)
        {
            dt = 0f;
        }
        observer.HasBestShip = true;
        observer.BestPosition = best.Position;
        observer.BestHeadingRadians = best.HeadingRadians;
        observer.BestMode = bestProfile.Mode;
        observer.BestRadarBlocks = bestProfile.Blocks;
        observer.BestRangeMeters = bestProfile.RangeMeters;
        observer.BestClarity = bestProfile.Clarity;
        observer.BestActive = best.Active;

        bool bestInNebula = false;
        if (indexByKey.TryGetValue(best.Key, out int bestIndex)) bestInNebula = nebula[bestIndex];

        float radiusFactor = MathF.Max(1f, t.MaxSignal);
        float maxEmitterRange = 0f;
        for (int i = 0; i < entities.Count; i++)
        {
            RadarEntity? emitter = entities[i];
            if (emitter == null || !emitter.IsAlive || emitter.Kind == RadarTargetKind.Wreck || emitter.IsAbstract) continue;
            if (!emitter.IsStation && !emitter.Active) continue;
            RadarProfile ep = RadarGeometry.Profile(emitter, t);
            if (ep.RangeMeters > maxEmitterRange) maxEmitterRange = ep.RangeMeters;
        }

        Dictionary<string, Illumination> lit = _lit;
        lit.Clear();
        List<int> candidates = _candidates;

        // Own sources illuminate targets. H4-M1: the target grid limits candidates to the maximum
        // possible detection radius (RangeMeters * max(1, MaxSignal)); exact checks below are unchanged.
        for (int s = 0; s < entities.Count; s++)
        {
            RadarEntity? source = entities[s];
            if (source == null || !source.IsAlive || !source.IsObserverOwn) continue;
            if (source.Kind == RadarTargetKind.Wreck) continue;
            if (!source.IsStation && !source.Active) continue;
            if (!source.IsStation && source.RadarBlocks <= 0 && source.Key != best.Key) continue;
            RadarProfile sp = RadarGeometry.Profile(source, t);
            bool sourceInNebula = nebula[s];
            _grid.Query(source.Position, sp.RangeMeters * radiusFactor, candidates);
            for (int ci = 0; ci < candidates.Count; ci++)
            {
                int i = candidates[ci];
                RadarEntity? target = entities[i];
                if (target == null || !target.IsAlive || target.Key == source.Key) continue;
                if (target.FactionId == observer.FactionId) continue;
                if (!RadarGeometry.InSector(source.Position, source.HeadingRadians, sp.Mode, target.Position)) continue;
                bool neb = sourceInNebula || nebula[i];
                float rDet = RadarGeometry.DetectionRange(source, target, sp, neb, t);
                float dist = source.Position.DistanceTo(target.Position);
                if (dist > rDet) continue;
                float clarity = RadarGeometry.EffectiveClarity(sp, neb, t);
                if (!lit.TryGetValue(target.Key, out Illumination prev) || clarity > prev.Clarity)
                {
                    lit[target.Key] = new Illumination(clarity, source, neb, rDet);
                }
            }
        }

        // Carry contacts over when a far strategic record materializes into real ships (same RecordKey):
        // the old record marker disappears and the ship contact inherits progress/identity/classification.
        List<(string OldKey, string NewKey, RadarEntity NewTarget)> migrations = _migrations;
        migrations.Clear();
        foreach (KeyValuePair<string, RadarContact> kv in observer.Contacts)
        {
            RadarContact c = kv.Value;
            if (string.IsNullOrEmpty(c.RecordKey)) continue;
            // Only far strategic-record contacts (fleet/convoy markers) turn into real ships. A contact
            // that was already a real ship (Kind=Ship) must not inherit a sibling's contact when it dies.
            if (c.Kind != RadarTargetKind.Fleet && c.Kind != RadarTargetKind.Convoy) continue;
            if (byKey.ContainsKey(c.TargetKey)) continue;
            for (int i = 0; i < entities.Count; i++)
            {
                RadarEntity e = entities[i];
                if (e == null || !e.IsAlive || e.Key == c.TargetKey) continue;
                if (e.RecordKey == c.RecordKey)
                {
                    migrations.Add((c.TargetKey, e.Key, e));
                    break;
                }
            }
        }
        for (int i = 0; i < migrations.Count; i++)
        {
            (string oldKey, string newKey, RadarEntity newTarget) = migrations[i];
            if (!observer.Contacts.TryGetValue(oldKey, out RadarContact? moved)) continue;
            if (observer.Contacts.ContainsKey(newKey)) continue;
            observer.Contacts.Remove(oldKey);
            moved.TargetKey = newKey;
            moved.Kind = newTarget.Kind;
            moved.FactionId = newTarget.FactionId;
            if (newTarget.Kind == RadarTargetKind.Wreck)
            {
                moved.Identity = RadarIdentity.Neutral;
                moved.Name = "";
                moved.ClassLabel = "Wreck";
            }
            else
            {
                moved.Identity = RadarGeometry.IdentityFor(observer.FactionId, moved.FactionId, hostile);
                moved.Name = newTarget.Name;
                moved.ClassLabel = newTarget.ClassName;
            }
            moved.ShipCount = newTarget.ShipCount;
            moved.PartCountEstimate = newTarget.PartCount;
            observer.Contacts[newKey] = moved;
            observer.Migrations[oldKey] = newKey;
            // A player lock taken on the record marker follows the migrated contact to the real ship.
            for (int l = 0; l < observer.Locks.Count; l++)
            {
                if (observer.Locks[l].TargetKey == oldKey)
                {
                    observer.Locks[l].TargetKey = newKey;
                }
            }
        }

        // Existing contacts: progress, classification, degradation, snapshots.
        List<string> remove = _remove;
        remove.Clear();
        foreach (KeyValuePair<string, RadarContact> kv in observer.Contacts)
        {
            RadarContact c = kv.Value;
            byKey.TryGetValue(c.TargetKey, out RadarEntity? target);
            // Destroyed/removed targets disappear from radar immediately instead of lingering as
            // threats for DecaySeconds. (Record->ship migration above already moved such contacts.)
            if (target == null || !target.IsAlive)
            {
                remove.Add(c.TargetKey);
                continue;
            }
            SyncContactTarget(c, target, observer.FactionId, hostile);
            if (lit.TryGetValue(c.TargetKey, out Illumination info))
            {
                c.Progress += dt * info.Clarity;
                c.ClassifyProgress = Math.Max(0f, c.ClassifyProgress + dt * info.Clarity);
            }
            else
            {
                float decayRate = t.TrackSeconds / Math.Max(0.01f, t.DecaySeconds);
                c.Progress -= dt * decayRate;
                c.ClassifyProgress = Math.Max(0f, c.ClassifyProgress - dt * decayRate * (t.ClassifySeconds / Math.Max(0.01f, t.TrackSeconds)));
            }
            if (c.Progress <= 0f)
            {
                remove.Add(c.TargetKey);
                continue;
            }
            c.Detected = c.Progress >= t.DetectSeconds;
            // Hysteresis: Tracked only drops back to BearingOnly below TrackSeconds/2 (plan 007).
            if (c.State == ContactState.Tracked)
            {
                if (c.Progress < t.TrackSeconds * 0.5f) c.State = ContactState.BearingOnly;
            }
            else if (c.Progress >= t.TrackSeconds)
            {
                c.State = ContactState.Tracked;
            }
            if (c.State == ContactState.Tracked && c.ClassifyProgress >= t.ClassifySeconds)
            {
                c.Classified = true;
            }
            SyncContactTarget(c, target, observer.FactionId, hostile);
            c.Quality = Math.Clamp(c.Progress / t.TrackSeconds, 0f, 1f);
        }
        for (int i = 0; i < remove.Count; i++)
        {
            observer.Contacts.Remove(remove[i]);
        }

        // New contacts from illumination (no contact is born without elapsed time).
        foreach (KeyValuePair<string, Illumination> kv in lit)
        {
            if (dt <= 0f) continue;
            string key = kv.Key;
            if (observer.Contacts.ContainsKey(key)) continue;
            if (!byKey.TryGetValue(key, out RadarEntity? target)) continue;
            RadarContact c = CreateContact(observer, target, t);
            c.FactionId = target.FactionId;
            c.Progress = Math.Min(t.TrackSeconds * 0.5f, dt * kv.Value.Clarity);
            c.ClassifyProgress = 0f;
            c.State = c.Progress >= t.TrackSeconds ? ContactState.Tracked : ContactState.BearingOnly;
            c.Detected = c.Progress >= t.DetectSeconds;
            SyncContactTarget(c, target, observer.FactionId, hostile);
            observer.Contacts[key] = c;
        }

        // Beam crossing: reveal contacts and refresh snapshots.
        foreach (KeyValuePair<string, RadarContact> kv in observer.Contacts)
        {
            RadarContact c = kv.Value;
            byKey.TryGetValue(c.TargetKey, out RadarEntity? target);
            if (target == null || !target.IsAlive) continue;
            float bearing = RadarGeometry.AngleDegrees(best.Position, target.Position);
            // A zero-dt step (pause or a paused mode/passive toggle) must not count as a beam crossing:
            // prevSweep == sweep there, and an exact bearing == sweep would fake a reveal/snapshot.
            bool crossed;
            if (bouncing)
            {
                float headingDeg = RadarGeometry.NormalizeDegrees(best.HeadingRadians * (180f / MathF.PI));
                float bearingOffset = RadarGeometry.AngleDiffDegrees(bearing, headingDeg);
                crossed = !timeRewind && dt > 0f
                    && SectorBeamCrossed(prevSweepTime, ctx.Time, bearingOffset, t, halfSweep);
            }
            else
            {
                crossed = !timeRewind && dt > 0f && BeamCrossed(prevSweep, sweep, bearing);
            }
            // Contact appears only after DetectSeconds and once the sweep beam has passed its bearing;
            // the snapshot (bearing/range/speed and their errors) refreshes only on beam crossings (once per 6 s).
            if (crossed && c.Progress >= t.DetectSeconds)
            {
                // Refresh the snapshot only while illuminated (or on the very first reveal); a decaying
                // contact keeps its stale position instead of "rejuvenating" from the live target.
                bool illuminated = lit.TryGetValue(c.TargetKey, out Illumination l);
                if (illuminated || !c.Revealed)
                {
                    c.Revealed = true;
                    float clarity = illuminated && l.Clarity > 0f ? l.Clarity : Math.Max(0.05f, c.Progress > 0 ? observer.BestClarity : 0.05f);
                    Snapshot(c, target, best.Position, clarity, t, ctx.Time);
                }
            }
        }
        observer.LastStepTime = ctx.Time;

        // Player locks (Core API; UI lock is stage 007b).
        UpdatePlayerLocks(observer, byKey, indexByKey, best, bestProfile, t, dt, nebula, bestInNebula);

        // RWR + enemy tracking/locks.
        UpdateRwr(observer, entities, best, t, dt, nebula, bestInNebula, hostile, maxEmitterRange, byKey);
    }

    /// <summary>Keep an existing contact in sync with the live entity (kind/faction/identity/labels).</summary>
    private static void SyncContactTarget(RadarContact c, RadarEntity target, int observerFaction, Func<int, int, bool>? hostile)
    {
        c.Kind = target.Kind;
        c.FactionId = target.FactionId;
        if (target.Kind == RadarTargetKind.Wreck)
        {
            c.Identity = RadarIdentity.Neutral;
            c.Name = "";
            c.ClassLabel = "Wreck";
            c.ShipCount = 1;
            c.PartCountEstimate = target.PartCount;
            return;
        }
        if (c.Classified)
        {
            c.Identity = RadarGeometry.IdentityFor(observerFaction, c.FactionId, hostile);
            c.Name = target.Name;
            c.ShipCount = target.ShipCount;
            c.PartCountEstimate = target.PartCount;
            c.ClassLabel = target.ClassName;
        }
    }

    private static RadarContact CreateContact(RadarObserver observer, RadarEntity target, RadarTuning t)
    {
        return new RadarContact
        {
            TargetKey = target.Key,
            RecordKey = string.IsNullOrEmpty(target.RecordKey) ? target.Key : target.RecordKey,
            Kind = target.Kind,
            FactionId = target.FactionId,
            Identity = RadarIdentity.Unknown,
            State = ContactState.BearingOnly,
            Revealed = false,
            CreatedSweep = observer.SweepDegrees,
            SnapshotIndex = 0
        };
    }

    private static void Snapshot(RadarContact c, RadarEntity target, WorldVector2 observerPos, float clarity, RadarTuning t, double time)
    {
        // T37: never write a non-finite timestamp/velocity/position into a snapshot (NaN breaks ContactWorldPosition).
        if (!double.IsFinite(time))
        {
            time = double.IsFinite(c.SnapshotTime) ? c.SnapshotTime : 0.0;
        }
        float q = Math.Max(0.05f, clarity);
        float trueBearing = RadarGeometry.AngleDegrees(observerPos, target.Position);
        float trueRange = observerPos.DistanceTo(target.Position);
        float trueSpeed = MathF.Sqrt(target.Velocity.X * target.Velocity.X + target.Velocity.Y * target.Velocity.Y);
        bool stationary = trueSpeed < t.StationarySpeedThresholdMps;
        // Owner 27.12.2026 14:15: no position noise close to the own ship (0.5 km must be exact);
        // noise scales in smoothly from CloseRangeNoiseFreeMeters to FullNoiseRangeMeters.
        float noiseSpan = MathF.Max(1f, t.FullNoiseRangeMeters - t.CloseRangeNoiseFreeMeters);
        float noiseScale = Math.Clamp((trueRange - t.CloseRangeNoiseFreeMeters) / noiseSpan, 0f, 1f);
        noiseScale = noiseScale * noiseScale * (3f - 2f * noiseScale);
        if (stationary && c.HasSnapshotPosition && noiseScale > 0f)
        {
            // Owner 27.12.2026 14:15: a stationary target stays where it is. Freeze the current
            // estimated marker position instead of rolling a new noisy point; the previous path
            // starts at the same frozen point so RadarView.ContactWorldPosition does not jump.
            // Close range (noiseScale == 0) falls through to the exact branch below: a contact first
            // seen far away and then approached must become exact at 0.5 km, not keep its old noise.
            double age = Math.Clamp(time - c.SnapshotTime, 0.0, t.DeadReckonMaxSeconds);
            float frozenX = c.SnapshotWorldX + c.SnapshotVelocityX * (float)age;
            float frozenY = c.SnapshotWorldY + c.SnapshotVelocityY * (float)age;
            c.PrevSnapshotWorldX = frozenX;
            c.PrevSnapshotWorldY = frozenY;
            c.PrevSnapshotVelocityX = 0f;
            c.PrevSnapshotVelocityY = 0f;
            c.PrevSnapshotTime = (float)time;
            c.SnapshotWorldX = frozenX;
            c.SnapshotWorldY = frozenY;
            c.SnapshotVelocityX = target.Velocity.X;
            c.SnapshotVelocityY = target.Velocity.Y;
            c.SnapshotTime = (float)time;
            c.SnapshotIndex++;
            c.SpeedMetersPerSecond = trueSpeed;
            c.SnapshotBearingErrorDeg = 0f;
            c.SnapshotRangeErrorMeters = 0f;
            c.SnapshotSpeedError = 0f;
            WorldVector2 frozen = new WorldVector2(frozenX, frozenY);
            c.BearingDegrees = RadarGeometry.AngleDegrees(observerPos, frozen);
            c.RangeMeters = observerPos.DistanceTo(frozen);
            SyncSnapshotLabels(c, target);
            return;
        }
        int idx = c.SnapshotIndex++;
        float n1 = Noise01(c.TargetKey, idx * 3 + 1);
        float n2 = Noise01(c.TargetKey, idx * 3 + 2);
        float n3 = Noise01(c.TargetKey, idx * 3 + 3);
        float bearingErr = (n1 * 2f - 1f) * (t.BearingErrorDegrees / q) * noiseScale;
        // Bound noisy multipliers so a live target can never collapse to 0 range or negative speed.
        float rangeFactor = Math.Clamp(1f + (n2 * 2f - 1f) * (t.RangeErrorFraction / q) * noiseScale, 0.35f, 2.5f);
        float speedFactor = Math.Clamp(1f + (n3 * 2f - 1f) * (t.SpeedErrorFraction / q) * noiseScale, 0.35f, 2.5f);
        c.BearingDegrees = RadarGeometry.NormalizeDegrees(trueBearing + bearingErr);
        c.RangeMeters = trueRange * rangeFactor;
        // No flat +/-5 m/s on top of the speed: a stationary target shows trueSpeed (rounded 0), a moving
        // one gets only the range-scaled multiplicative noise.
        c.SpeedMetersPerSecond = stationary ? trueSpeed : MathF.Max(0f, trueSpeed * speedFactor);
        c.SnapshotBearingErrorDeg = MathF.Abs(bearingErr);
        c.SnapshotRangeErrorMeters = trueRange * MathF.Abs(rangeFactor - 1f);
        c.SnapshotSpeedError = stationary ? 0f : trueSpeed * MathF.Abs(speedFactor - 1f);
        // Noisy snapshot point in world meters: fixed in space until the next snapshot, dead-reckoned
        // by the target velocity and smoothly blended from the previous snapshot path in RadarView.
        float rad = c.BearingDegrees * (MathF.PI / 180f);
        float newWorldX = observerPos.X + MathF.Cos(rad) * c.RangeMeters;
        float newWorldY = observerPos.Y + MathF.Sin(rad) * c.RangeMeters;
        if (c.HasSnapshotPosition)
        {
            c.PrevSnapshotWorldX = c.SnapshotWorldX;
            c.PrevSnapshotWorldY = c.SnapshotWorldY;
            c.PrevSnapshotVelocityX = c.SnapshotVelocityX;
            c.PrevSnapshotVelocityY = c.SnapshotVelocityY;
            c.PrevSnapshotTime = c.SnapshotTime;
        }
        else
        {
            c.PrevSnapshotWorldX = newWorldX;
            c.PrevSnapshotWorldY = newWorldY;
            c.PrevSnapshotVelocityX = target.Velocity.X;
            c.PrevSnapshotVelocityY = target.Velocity.Y;
            c.PrevSnapshotTime = (float)time;
        }
        c.SnapshotWorldX = newWorldX;
        c.SnapshotWorldY = newWorldY;
        c.SnapshotVelocityX = target.Velocity.X;
        c.SnapshotVelocityY = target.Velocity.Y;
        c.SnapshotTime = (float)time;
        c.HasSnapshotPosition = true;
        SyncSnapshotLabels(c, target);
    }

    private static void SyncSnapshotLabels(RadarContact c, RadarEntity target)
    {
        if (c.State == ContactState.Tracked && c.Classified)
        {
            c.Name = target.Name;
            c.ShipCount = target.ShipCount;
            c.PartCountEstimate = target.PartCount;
            c.ClassLabel = target.ClassName;
        }
    }

    private void UpdatePlayerLocks(
        RadarObserver observer,
        Dictionary<string, RadarEntity> byKey,
        Dictionary<string, int> indexByKey,
        RadarEntity best,
        RadarProfile bestProfile,
        RadarTuning t,
        float dt,
        bool[] nebula,
        bool bestInNebula)
    {
        if (observer.Locks.Count == 0) return;
        List<RadarLock> remove = _lockRemove;
        remove.Clear();
        for (int i = 0; i < observer.Locks.Count; i++)
        {
            RadarLock l = observer.Locks[i];
            bool valid = false;
            RadarEntity? target = null;
            RadarContact? c = null;
            bool neb = bestInNebula;
            if (observer.BestActive && observer.BestRadarBlocks > 0 && observer.Contacts.TryGetValue(l.TargetKey, out c) && c.Kind != RadarTargetKind.Wreck && c.State == ContactState.Tracked && c.Classified && c.Identity == RadarIdentity.Enemy)
            {
                byKey.TryGetValue(l.TargetKey, out target);
                if (target != null && target.IsAlive)
                {
                    neb = bestInNebula || (indexByKey.TryGetValue(l.TargetKey, out int targetIndex) && nebula[targetIndex]);
                    float rDet = RadarGeometry.DetectionRange(best, target, bestProfile, neb, t);
                    if (target.Position.DistanceTo(best.Position) <= rDet &&
                        RadarGeometry.InSector(best.Position, best.HeadingRadians, bestProfile.Mode, target.Position))
                    {
                        valid = true;
                    }
                }
            }
            if (valid && target != null && c != null)
            {
                // Same start delay as the enemy RWR lock: a fresh track must persist TrackSeconds
                // plus LockStartDelaySeconds before lock progress begins to build. While the target
                // stays valid but has not matured yet the lock is held (not decayed, not grown), so a
                // lock engaged right at TrackSeconds is not lost during the start delay.
                if (c.Progress >= t.TrackSeconds + t.LockStartDelaySeconds)
                {
                    float nebClarity = RadarGeometry.EffectiveClarity(bestProfile, neb, t);
                    l.Progress = MathF.Min(1f, l.Progress + dt * nebClarity / t.LockSeconds);
                }
            }
            else
            {
                l.Progress -= dt / Math.Max(0.01f, t.LockDecaySeconds);
                if (l.Progress <= 0f) remove.Add(l);
            }
        }
        for (int i = 0; i < remove.Count; i++)
        {
            observer.Locks.Remove(remove[i]);
        }
    }

    /// <summary>Player lock toggle (Core API). 1 radar block = 1 lock. UI is stage 007b.</summary>
    public bool TryTogglePlayerLock(RadarObserver observer, string targetKey, out string reason)
    {
        reason = "";
        for (int i = 0; i < observer.Locks.Count; i++)
        {
            if (observer.Locks[i].TargetKey == targetKey)
            {
                observer.Locks.RemoveAt(i);
                reason = "released";
                return true;
            }
        }
        if (observer.BestRadarBlocks <= 0)
        {
            reason = "no_radar";
            return false;
        }
        if (!observer.BestActive)
        {
            reason = "passive";
            return false;
        }
        if (!observer.Contacts.TryGetValue(targetKey, out RadarContact? c) || c.Kind == RadarTargetKind.Wreck || c.State != ContactState.Tracked || !c.Classified || c.Identity != RadarIdentity.Enemy)
        {
            reason = "not_tracked_enemy";
            return false;
        }
        if (observer.Locks.Count >= observer.BestRadarBlocks)
        {
            reason = "no_slot";
            return false;
        }
        observer.Locks.Add(new RadarLock { SourceKey = observer.BestShipKey, TargetKey = targetKey, Progress = 0.001f });
        reason = "locking";
        return true;
    }

    private void UpdateRwr(
        RadarObserver observer,
        List<RadarEntity> entities,
        RadarEntity best,
        RadarTuning t,
        float dt,
        bool[] nebula,
        bool bestInNebula,
        Func<int, int, bool>? hostile,
        float maxEmitterRange,
        Dictionary<string, RadarEntity> byKey)
    {
        observer.Rwr.Clear();
        if (best.IsStation)
        {
            observer.EnemyTracks.Clear();
            return;
        }
        // Owner 27.12.2026: RWR seemed completely dead on a cabin-only starter ship (Model-S, 0 radar
        // blocks). A passive RWR receiver does not need an emitting radar block, so cabin ships also
        // receive bursts. Emitting enemy cabin radars (5 km circle) are handled below without locks.
        HashSet<string> activeKeys = _activeRwrKeys;
        activeKeys.Clear();
        List<RadarRwrBurst> bursts = _bursts;
        bursts.Clear();
        Dictionary<string, string> trackKeys = _trackKeys;
        if (!string.Equals(_trackKeyBest, best.Key, StringComparison.Ordinal))
        {
            trackKeys.Clear();
            _trackKeyBest = best.Key;
        }
        float radiusFactor = MathF.Max(1f, t.MaxSignal);
        List<int> candidates = _candidates;
        _grid.Query(best.Position, maxEmitterRange * radiusFactor, candidates);
        for (int ci = 0; ci < candidates.Count; ci++)
        {
            int i = candidates[ci];
            RadarEntity? enemy = entities[i];
            if (enemy == null || !enemy.IsAlive) continue;
            if (enemy.Kind == RadarTargetKind.Wreck) continue;
            if (enemy.IsAbstract) continue;
            if (!RadarGeometry.IsHostile(observer.FactionId, enemy.FactionId, hostile)) continue;
            // Any active enemy radar emits, including the default 5 km cabin radar (0 blocks): it can
            // illuminate/detect but cannot lock (no radar slots below).
            if (!enemy.IsStation && !enemy.Active) continue;
            if (enemy.Key == best.Key) continue;
            RadarProfile ep = RadarGeometry.Profile(enemy, t);
            bool neb = bestInNebula || nebula[i];
            float rDet = RadarGeometry.DetectionRange(enemy, best, ep, neb, t);
            float dist = enemy.Position.DistanceTo(best.Position);
            bool illuminates = dist <= rDet && RadarGeometry.InSector(enemy.Position, enemy.HeadingRadians, ep.Mode, best.Position);
            float clarity = RadarGeometry.EffectiveClarity(ep, neb, t);
            if (!trackKeys.TryGetValue(enemy.Key, out string? trackKey))
            {
                trackKey = enemy.Key + "|" + best.Key;
                trackKeys[enemy.Key] = trackKey;
            }
            activeKeys.Add(trackKey);
            if (!observer.EnemyTracks.TryGetValue(trackKey, out EnemyTrackEntry? entry))
            {
                entry = new EnemyTrackEntry();
                observer.EnemyTracks[trackKey] = entry;
            }
            if (illuminates)
            {
                // Cap TrackProgress: an uncapped tracker kept RWR alive for minutes after a long illumination ended.
                entry.TrackProgress = MathF.Min(t.TrackSeconds + t.LockStartDelaySeconds, entry.TrackProgress + dt * clarity);
                entry.StillIlluminated = true;
            }
            else
            {
                entry.TrackProgress -= dt * clarity;
                entry.StillIlluminated = false;
                if (entry.TrackProgress < 0f) entry.TrackProgress = 0f;
            }
            if (entry.TrackProgress >= t.TrackSeconds + t.LockStartDelaySeconds && illuminates)
            {
                // 1 radar block = 1 lock; cabin (0 blocks) and passive units cannot lock.
                int slots = ep.IsStation ? 1 : Math.Max(0, ep.Blocks);
                if (slots >= 1)
                {
                    entry.LockProgress = MathF.Min(1f, entry.LockProgress + dt * clarity / t.LockSeconds);
                }
            }
            else
            {
                entry.LockProgress -= dt / Math.Max(0.01f, t.LockDecaySeconds);
                if (entry.LockProgress < 0f) entry.LockProgress = 0f;
            }
            RwrState state = RwrState.None;
            if (entry.LockProgress >= 1f) state = RwrState.Locked;
            else if (entry.LockProgress > 0f) state = RwrState.Locking;
            else if (entry.TrackProgress >= t.TrackSeconds) state = RwrState.Detected;
            else if (entry.TrackProgress >= t.DetectSeconds) state = RwrState.Illuminated;
            if (state != RwrState.None)
            {
                bursts.Add(new RadarRwrBurst
                {
                    SourceKey = enemy.Key,
                    BearingDegrees = RadarGeometry.AngleDegrees(best.Position, enemy.Position),
                    State = state,
                    Progress = Math.Clamp(state == RwrState.Locking || state == RwrState.Locked ? entry.LockProgress : entry.TrackProgress / t.TrackSeconds, 0f, 1f),
                    SourceRangeMeters = dist
                });
            }
        }
        if (trackKeys.Count > byKey.Count + 64)
        {
            _pruneTrackKeys.Clear();
            foreach (string enemyKey in trackKeys.Keys)
            {
                if (!byKey.ContainsKey(enemyKey)) _pruneTrackKeys.Add(enemyKey);
            }
            for (int i = 0; i < _pruneTrackKeys.Count; i++) trackKeys.Remove(_pruneTrackKeys[i]);
        }
        // Prune stale enemy tracks unconditionally (equal key counts used to keep dead-enemy tracks).
        {
            List<string> stale = _staleTracks;
            stale.Clear();
            foreach (KeyValuePair<string, EnemyTrackEntry> kv in observer.EnemyTracks)
            {
                if (!activeKeys.Contains(kv.Key)) stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++) observer.EnemyTracks.Remove(stale[i]);
        }
        bursts.Sort((a, b) =>
        {
            int c = ((int)b.State).CompareTo((int)a.State);
            return c != 0 ? c : a.BearingDegrees.CompareTo(b.BearingDegrees);
        });
        for (int i = 0; i < bursts.Count; i++)
        {
            RadarRwrBurst b = bursts[i];
            bool merged = false;
            for (int j = 0; j < observer.Rwr.Count; j++)
            {
                RadarRwrBurst existing = observer.Rwr[j];
                if (existing.State == b.State
                    && MathF.Abs(RadarGeometry.AngleDiffDegrees(existing.BearingDegrees, b.BearingDegrees)) <= t.RwrMergeDegrees
                    && MathF.Abs(existing.SourceRangeMeters - b.SourceRangeMeters) <= t.RwrMergeRangeMeters)
                {
                    merged = true;
                    break;
                }
            }
            if (!merged)
            {
                observer.Rwr.Add(b);
                if (observer.Rwr.Count >= t.MaxRwrBursts) break;
            }
        }
    }

    internal static float Noise01(string key, int salt)
    {
        uint h = 2166136261u;
        unchecked
        {
            for (int i = 0; i < key.Length; i++)
            {
                h ^= key[i];
                h *= 16777619u;
            }
            h ^= (uint)salt * 374761393u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }
    }
}
