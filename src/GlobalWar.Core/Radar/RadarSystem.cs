using System;
using System.Collections.Generic;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Radar;

/// <summary>Deterministic radar/RWR simulation (Core, game-free).</summary>
public sealed class RadarSystem
{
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

    public RadarTuning Tuning { get; }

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

    public static bool BeamCrossed(float previousDeg, float currentDeg, float bearingDeg)
    {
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
        float dt = Math.Max(0f, ctx.Dt);
        float prevSweep = observer.SweepDegrees;
        float sweep = SweepDegreesAt(ctx.Time, t);
        observer.PreviousSweepDegrees = prevSweep;
        observer.SweepDegrees = sweep;

        RadarEntity? best = null;
        List<RadarEntity> entities = ctx.Entities;
        for (int i = 0; i < entities.Count; i++)
        {
            RadarEntity e = entities[i];
            if (e != null && e.Key == observer.BestShipKey)
            {
                best = e;
                break;
            }
        }
        if (best == null || !best.IsAlive)
        {
            observer.HasBestShip = false;
            observer.Contacts.Clear();
            observer.Locks.Clear();
            observer.Rwr.Clear();
            observer.EnemyTracks.Clear();
            return;
        }
        RadarProfile bestProfile = RadarGeometry.Profile(best, t);
        observer.HasBestShip = true;
        observer.BestPosition = best.Position;
        observer.BestHeadingRadians = best.HeadingRadians;
        observer.BestMode = bestProfile.Mode;
        observer.BestRadarBlocks = bestProfile.Blocks;
        observer.BestRangeMeters = bestProfile.RangeMeters;
        observer.BestClarity = bestProfile.Clarity;
        observer.BestActive = best.Active;

        Func<WorldVector2, bool> inNebula = ctx.InNebula != null ? ctx.InNebula : AlwaysFalse;
        var lit = new Dictionary<string, Illumination>(StringComparer.Ordinal);

        // Own sources illuminate targets.
        for (int s = 0; s < entities.Count; s++)
        {
            RadarEntity source = entities[s];
            if (source == null || !source.IsAlive || !source.IsObserverOwn) continue;
            if (!source.IsStation && !source.Active) continue;
            if (!source.IsStation && source.RadarBlocks <= 0 && source.Key != best.Key) continue;
            RadarProfile sp = RadarGeometry.Profile(source, t);
            bool sourceInNebula = inNebula(source.Position);
            for (int i = 0; i < entities.Count; i++)
            {
                RadarEntity target = entities[i];
                if (target == null || !target.IsAlive || target.Key == source.Key) continue;
                if (target.FactionId == observer.FactionId) continue;
                if (!RadarGeometry.InSector(source.Position, source.HeadingRadians, sp.Mode, target.Position)) continue;
                bool neb = sourceInNebula || inNebula(target.Position);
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
        var migrations = new List<(string OldKey, string NewKey, RadarEntity NewTarget)>();
        foreach (KeyValuePair<string, RadarContact> kv in observer.Contacts)
        {
            RadarContact c = kv.Value;
            if (string.IsNullOrEmpty(c.RecordKey)) continue;
            if (FindEntity(entities, c.TargetKey) != null) continue;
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
            observer.Contacts[newKey] = moved;
        }

        // Existing contacts: progress, classification, degradation, snapshots.
        var remove = new List<string>();
        foreach (KeyValuePair<string, RadarContact> kv in observer.Contacts)
        {
            RadarContact c = kv.Value;
            if (lit.TryGetValue(c.TargetKey, out Illumination info))
            {
                c.Progress += dt * info.Clarity;
                c.ClassifyProgress += dt * info.Clarity;
            }
            else
            {
                float decayRate = t.TrackSeconds / Math.Max(0.01f, t.DecaySeconds);
                c.Progress -= dt * decayRate;
                c.ClassifyProgress -= dt * decayRate * (t.ClassifySeconds / Math.Max(0.01f, t.TrackSeconds));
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
                bool newlyClassified = !c.Classified;
                c.Classified = true;
                RadarIdentity identity = RadarGeometry.IdentityFor(observer.FactionId, c.FactionId);
                c.Identity = identity;
                if (newlyClassified)
                {
                    // Identification appears as soon as classification completes; position/range/speed
                    // refresh separately on beam crossings (once per 6 s).
                    RadarEntity? classifiedTarget = FindEntity(entities, c.TargetKey);
                    if (classifiedTarget != null)
                    {
                        c.Name = classifiedTarget.Name;
                        c.ShipCount = classifiedTarget.ShipCount;
                        c.PartCountEstimate = classifiedTarget.PartCount;
                        c.ClassLabel = classifiedTarget.ClassName;
                    }
                }
            }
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
            RadarEntity? target = FindEntity(entities, key);
            if (target == null) continue;
            RadarContact c = CreateContact(observer, target, t);
            c.FactionId = target.FactionId;
            c.Progress = Math.Min(t.TrackSeconds * 0.5f, dt * kv.Value.Clarity);
            c.ClassifyProgress = 0f;
            c.State = c.Progress >= t.TrackSeconds ? ContactState.Tracked : ContactState.BearingOnly;
            observer.Contacts[key] = c;
        }

        // Beam crossing: reveal contacts and refresh snapshots.
        foreach (KeyValuePair<string, RadarContact> kv in observer.Contacts)
        {
            RadarContact c = kv.Value;
            RadarEntity? target = FindEntity(entities, c.TargetKey);
            if (target == null) continue;
            float bearing = RadarGeometry.AngleDegrees(best.Position, target.Position);
            bool crossed = BeamCrossed(prevSweep, sweep, bearing);
            // Contact appears only after DetectSeconds and once the sweep beam has passed its bearing;
            // the snapshot (bearing/range/speed and their errors) refreshes only on beam crossings (once per 6 s).
            if (crossed && c.Progress >= t.DetectSeconds)
            {
                c.Revealed = true;
                Illumination info = lit.TryGetValue(c.TargetKey, out Illumination l) ? l : default;
                float clarity = info.Clarity > 0f ? info.Clarity : Math.Max(0.05f, c.Progress > 0 ? observer.BestClarity : 0.05f);
                Snapshot(c, target, best.Position, clarity, t, ctx.Time);
            }
        }

        // Player locks (Core API; UI lock is stage 007b).
        UpdatePlayerLocks(observer, entities, best, bestProfile, t, dt, inNebula);

        // RWR + enemy tracking/locks.
        UpdateRwr(observer, entities, best, t, dt, inNebula);
    }

    private static RadarEntity? FindEntity(List<RadarEntity> entities, string key)
    {
        for (int i = 0; i < entities.Count; i++)
        {
            RadarEntity e = entities[i];
            if (e != null && e.Key == key) return e;
        }
        return null;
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
            SnapshotIndex = 0,
            NoisePhase = Noise01(target.Key, 7) * 360f
        };
    }

    private static void Snapshot(RadarContact c, RadarEntity target, WorldVector2 observerPos, float clarity, RadarTuning t, double time)
    {
        float q = Math.Max(0.05f, clarity);
        float trueBearing = RadarGeometry.AngleDegrees(observerPos, target.Position);
        float trueRange = observerPos.DistanceTo(target.Position);
        float trueSpeed = MathF.Sqrt(target.Velocity.X * target.Velocity.X + target.Velocity.Y * target.Velocity.Y);
        int idx = c.SnapshotIndex++;
        float n1 = Noise01(c.TargetKey, idx * 3 + 1);
        float n2 = Noise01(c.TargetKey, idx * 3 + 2);
        float n3 = Noise01(c.TargetKey, idx * 3 + 3);
        float bearingErr = (n1 * 2f - 1f) * (t.BearingErrorDegrees / q);
        float rangeErr = (n2 * 2f - 1f) * (t.RangeErrorFraction / q);
        float speedErr = (n3 * 2f - 1f) * (t.SpeedErrorFraction / q);
        c.BearingDegrees = RadarGeometry.NormalizeDegrees(trueBearing + bearingErr);
        c.RangeMeters = MathF.Max(0f, trueRange * (1f + rangeErr));
        c.SpeedMetersPerSecond = MathF.Max(0f, trueSpeed * (1f + speedErr) + (n3 * 2f - 1f) * 5f);
        c.SnapshotBearingErrorDeg = MathF.Abs(bearingErr);
        c.SnapshotRangeErrorMeters = trueRange * MathF.Abs(rangeErr);
        c.SnapshotSpeedError = trueSpeed * MathF.Abs(speedErr) + 5f;
        c.LastSnapshotTime = (float)time;
        if (c.State == ContactState.Tracked && c.Classified)
        {
            c.Name = target.Name;
            c.ShipCount = target.ShipCount;
            c.PartCountEstimate = target.PartCount;
            c.ClassLabel = target.ClassName;
        }
    }

    private static void UpdatePlayerLocks(RadarObserver observer, List<RadarEntity> entities, RadarEntity best, RadarProfile bestProfile, RadarTuning t, float dt, Func<WorldVector2, bool> inNebula)
    {
        if (observer.Locks.Count == 0) return;
        var remove = new List<RadarLock>();
        for (int i = 0; i < observer.Locks.Count; i++)
        {
            RadarLock l = observer.Locks[i];
            bool valid = false;
            RadarEntity? target = null;
            if (observer.BestRadarBlocks > 0 && observer.Contacts.TryGetValue(l.TargetKey, out RadarContact? c) && c.State == ContactState.Tracked && c.Identity == RadarIdentity.Enemy)
            {
                target = FindEntity(entities, l.TargetKey);
                if (target != null && target.IsAlive)
                {
                    bool neb = inNebula(best.Position) || inNebula(target.Position);
                    float rDet = RadarGeometry.DetectionRange(best, target, bestProfile, neb, t);
                    if (target.Position.DistanceTo(best.Position) <= rDet &&
                        RadarGeometry.InSector(best.Position, best.HeadingRadians, bestProfile.Mode, target.Position))
                    {
                        valid = true;
                    }
                }
            }
            if (valid && target != null)
            {
                float nebClarity = RadarGeometry.EffectiveClarity(bestProfile, inNebula(target.Position) || inNebula(best.Position), t);
                l.Progress = MathF.Min(1f, l.Progress + dt * nebClarity / t.LockSeconds);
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
        if (!observer.Contacts.TryGetValue(targetKey, out RadarContact? c) || c.State != ContactState.Tracked || c.Classified && c.Identity != RadarIdentity.Enemy)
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

    private void UpdateRwr(RadarObserver observer, List<RadarEntity> entities, RadarEntity best, RadarTuning t, float dt, Func<WorldVector2, bool> inNebula)
    {
        observer.Rwr.Clear();
        if (best.IsStation || best.RadarBlocks <= 0)
        {
            observer.EnemyTracks.Clear();
            return;
        }
        var activeKeys = new HashSet<string>(StringComparer.Ordinal);
        var bursts = new List<RadarRwrBurst>();
        for (int i = 0; i < entities.Count; i++)
        {
            RadarEntity enemy = entities[i];
            if (enemy == null || !enemy.IsAlive) continue;
            if (!RadarGeometry.IsHostile(observer.FactionId, enemy.FactionId)) continue;
            if (!enemy.IsStation && (!enemy.Active || enemy.RadarBlocks <= 0)) continue;
            if (enemy.Key == best.Key) continue;
            RadarProfile ep = RadarGeometry.Profile(enemy, t);
            bool neb = inNebula(best.Position) || inNebula(enemy.Position);
            float rDet = RadarGeometry.DetectionRange(enemy, best, ep, neb, t);
            float dist = enemy.Position.DistanceTo(best.Position);
            bool illuminates = dist <= rDet && RadarGeometry.InSector(enemy.Position, enemy.HeadingRadians, ep.Mode, best.Position);
            float clarity = RadarGeometry.EffectiveClarity(ep, neb, t);
            string trackKey = enemy.Key + "|" + best.Key;
            activeKeys.Add(trackKey);
            if (!observer.EnemyTracks.TryGetValue(trackKey, out EnemyTrackEntry? entry))
            {
                entry = new EnemyTrackEntry();
                observer.EnemyTracks[trackKey] = entry;
            }
            if (illuminates)
            {
                entry.TrackProgress += dt * clarity;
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
                int slots = ep.IsStation ? 1 : Math.Max(1, ep.Blocks);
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
                    Progress = state == RwrState.Locking || state == RwrState.Locked ? entry.LockProgress : entry.TrackProgress / t.TrackSeconds
                });
            }
        }
        // Prune stale enemy tracks.
        if (observer.EnemyTracks.Count > activeKeys.Count)
        {
            var stale = new List<string>();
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
                if (existing.State == b.State && MathF.Abs(RadarGeometry.AngleDiffDegrees(existing.BearingDegrees, b.BearingDegrees)) <= t.RwrMergeDegrees)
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

    private static bool AlwaysFalse(WorldVector2 _) => false;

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
