using System;
using System.Collections.Generic;
using GlobalWar.Core.Radar;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>Iteration 017: player-facing radar model (edge bearing-only, identification stage, bounded noise, lock).</summary>
public class Radar017Tests
{
    private static RadarEntity Ship(
        string key,
        int faction,
        float x,
        float y,
        int blocks,
        RadarMode mode = RadarMode.Cone,
        float heading = 0f,
        float signal = 0.57f,
        bool active = true,
        bool own = false,
        float vx = 0f,
        float vy = 0f,
        RadarTargetKind kind = RadarTargetKind.Ship,
        string recordKey = "",
        string name = "")
    {
        return new RadarEntity
        {
            Key = key,
            Kind = kind,
            FactionId = faction,
            Position = new WorldVector2(x, y),
            HeadingRadians = heading,
            Velocity = new WorldVector2(vx, vy),
            Signal = signal,
            RecordKey = recordKey,
            Name = name,
            ClassName = kind.ToString(),
            PartCount = 100,
            ShipCount = 1,
            RadarBlocks = blocks,
            Mode = mode,
            Active = active,
            IsAlive = true,
            IsObserverOwn = own
        };
    }

    private static void Run(RadarSystem system, RadarObserver observer, List<RadarEntity> entities, ref double time, float dt, double duration)
    {
        int steps = (int)Math.Round(duration / dt);
        for (int i = 0; i < steps; i++)
        {
            time += dt;
            system.Step(observer, new RadarStepContext { Time = time, Dt = dt, Entities = entities, Tuning = system.Tuning });
        }
    }

    [Fact]
    public void View_DisplayRange_IsMaxSignalEnvelope_ExceptCabin()
    {
        var t = new RadarTuning();
        var obs = new RadarObserver { BestRadarBlocks = 1, BestRangeMeters = 30_000f };
        Assert.Equal(48_000f, RadarView.DisplayRangeMeters(obs, t), 2);
        obs.BestRadarBlocks = 4;
        obs.BestRangeMeters = 60_000f;
        Assert.Equal(96_000f, RadarView.DisplayRangeMeters(obs, t), 2);
        // Cabin (0 blocks) is a fixed 5 km circle, not scaled by MaxSignal.
        obs.BestRadarBlocks = 0;
        obs.BestRangeMeters = 5_000f;
        Assert.Equal(5_000f, RadarView.DisplayRangeMeters(obs, t), 2);
        obs.BestRangeMeters = float.NaN;
        Assert.Equal(1_000f, RadarView.DisplayRangeMeters(obs, t), 2);
        var t2 = new RadarTuning { MaxSignal = 1f };
        obs.BestRadarBlocks = 1;
        obs.BestRangeMeters = 30_000f;
        Assert.Equal(30_000f, RadarView.DisplayRangeMeters(obs, t2), 2);
    }

    [Fact]
    public void View_EdgeOnlyClickableCanLock_AndTryGetLock()
    {
        var bearing = new RadarContact { State = ContactState.BearingOnly };
        Assert.True(RadarView.IsEdgeOnly(bearing));
        Assert.False(RadarView.IsClickable(bearing));
        Assert.False(RadarView.CanLock(bearing));

        var trackedUnknown = new RadarContact { State = ContactState.Tracked, Identity = RadarIdentity.Unknown };
        Assert.False(RadarView.IsEdgeOnly(trackedUnknown));
        Assert.True(RadarView.IsClickable(trackedUnknown));
        Assert.False(RadarView.CanLock(trackedUnknown));

        var enemy = new RadarContact { State = ContactState.Tracked, Classified = true, Identity = RadarIdentity.Enemy, Kind = RadarTargetKind.Ship };
        Assert.True(RadarView.CanLock(enemy));
        enemy.IsAbstract = true;
        Assert.False(RadarView.CanLock(enemy));
        enemy.IsAbstract = false;
        enemy.Kind = RadarTargetKind.Wreck;
        Assert.False(RadarView.CanLock(enemy));

        var obs = new RadarObserver();
        Assert.False(RadarView.TryGetLock(obs, "x", out _));
        obs.Locks.Add(new RadarLock { TargetKey = "x", Progress = 0.5f });
        Assert.True(RadarView.TryGetLock(obs, "x", out RadarLock? entry));
        Assert.NotNull(entry);
        Assert.Equal(0.5f, entry!.Progress, 3);
        Assert.False(entry.Locked);
        Assert.False(RadarView.TryGetLock(obs, "", out _));
        Assert.False(RadarView.TryGetLock(null!, "x", out _));
    }

    [Fact]
    public void View_LabelsUseDisplayRange()
    {
        var t = new RadarTuning();
        var obs = new RadarObserver { BestRadarBlocks = 1, BestRangeMeters = 30_000f };
        float display = RadarView.DisplayRangeMeters(obs, t);
        Assert.Equal(48_000f, display, 2);
        // 2.2 * display = 105.6 km > MaxViewWidthMeters*0.98 = 94.08 km: no labels just below the max-view override.
        Assert.True(RadarView.LabelsVisible(94_000f, obs.BestRangeMeters, t));
        Assert.False(RadarView.LabelsVisible(94_000f, display, t));
        Assert.True(RadarView.LabelsVisible(t.MaxViewWidthMeters, display, t));
        Assert.True(RadarView.LabelsVisible(70_000f, obs.BestRangeMeters, t));
        Assert.False(RadarView.LabelsVisible(70_000f, display, t));
        // panAway still reveals overlay labels regardless of the range.
        Assert.True(RadarView.OverlayLabelsVisible(20_000f, display, t, 0.5f));
        Assert.False(RadarView.OverlayLabelsVisible(20_000f, display, t, 0f));
        // Cabin: fixed 5 km circle, envelope scaling does not apply.
        obs.BestRadarBlocks = 0;
        obs.BestRangeMeters = 5_000f;
        Assert.Equal(5_000f, RadarView.DisplayRangeMeters(obs, t), 2);
        Assert.True(RadarView.LabelsVisible(12_000f, RadarView.DisplayRangeMeters(obs, t), t));
    }

    [Fact]
    public void Tuning_017Fields_Validate()
    {
        var t = new RadarTuning();
        Assert.Empty(t.Validate());
        Assert.Equal("Y", t.LockHotkey);
        Assert.NotEmpty(new RadarTuning { NoiseModeSlope = -1f }.Validate());
        Assert.NotEmpty(new RadarTuning { NoiseModeScaleMax = 0.5f }.Validate());
        Assert.NotEmpty(new RadarTuning { NoiseModeScaleMax = 4f }.Validate());
        Assert.NotEmpty(new RadarTuning { SnapshotFilterAlpha = 1.5f }.Validate());
        Assert.NotEmpty(new RadarTuning { LockNoiseRelief = -0.1f }.Validate());
        Assert.NotEmpty(new RadarTuning { MaxSpeedErrorFraction = -1f }.Validate());
        Assert.NotEmpty(new RadarTuning { LockHotkey = "" }.Validate());
    }

    [Fact]
    public void Step_BearingOnly_NoSnapshot_ThenTracked_GetsSnapshot()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f, name: "Falconet");
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 3.0);
        RadarContact c = obs.Contacts["t"];
        Assert.True(c.Revealed);
        Assert.Equal(ContactState.BearingOnly, c.State);
        Assert.Equal(0f, c.RangeMeters);
        Assert.Equal(0f, c.SpeedMetersPerSecond);
        Assert.False(c.HasSnapshotPosition);
        Assert.False(c.Classified);
        Run(sys, obs, entities, ref time, 0.1f, 6.2);
        Assert.Equal(ContactState.Tracked, c.State);
        Assert.False(c.Classified);
        Assert.True(c.HasSnapshotPosition);
        Assert.True(c.RangeMeters > 8_000f);
        Run(sys, obs, entities, ref time, 0.1f, 4.0);
        Assert.True(c.Classified);
        Assert.Equal(RadarIdentity.Enemy, c.Identity);
        Assert.Equal("Falconet", c.Name);
    }

    [Fact]
    public void Step_TrackPromotion_HasSnapshotOnSameStep()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        RadarContact? c = null;
        for (int i = 0; i < 120; i++)
        {
            time += 0.1;
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = t });
            if (obs.Contacts.TryGetValue("t", out c) && c.State == ContactState.Tracked) break;
        }
        Assert.NotNull(c);
        Assert.Equal(ContactState.Tracked, c!.State);
        Assert.True(c.Revealed);
        Assert.True(c.HasSnapshotPosition);
        Assert.InRange(c.RangeMeters, 8_500f, 11_500f);
        Assert.InRange(c.SnapshotWorldX, 8_500f, 11_500f);
        Assert.False(c.Classified);
    }

    [Fact]
    public void Step_NonFiniteDt_TreatedAsZero()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 3.0);
        RadarContact c = obs.Contacts["t"];
        float progress = c.Progress;
        time += 0.1;
        sys.Step(obs, new RadarStepContext { Time = time, Dt = float.NaN, Entities = entities, Tuning = t });
        Assert.Equal(progress, c.Progress, 3);
        time += 0.1;
        sys.Step(obs, new RadarStepContext { Time = time, Dt = float.PositiveInfinity, Entities = entities, Tuning = t });
        Assert.Equal(progress, c.Progress, 3);
        Assert.True(float.IsFinite(c.Quality) && float.IsFinite(c.Progress));
        time += 0.1;
        sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = t });
        Assert.True(c.Progress > progress);
    }

    [Fact]
    public void Step_PassiveBest_BeamDoesNotRevealOrRefresh()
    {
        // Review 018: TrackSeconds is raised above the total run (12.7 s) so the reveal after own.Active=true
        // can only come from the sweep beam crossing, not from the Tracked promotion branch (BearingOnly
        // reveals bearing only; the snapshot belongs to Tracked and is covered by other tests).
        var t = new RadarTuning { TrackSeconds = 20f };
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        // Best ship is passive; another own active ship lights the target so the contact progresses.
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, active: false, own: true);
        var ally = Ship("ally", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, active: true, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, ally, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 6.2);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        Assert.True(c!.Progress >= t.DetectSeconds);
        Assert.False(c.Revealed);
        Assert.False(c.HasSnapshotPosition);
        Assert.Equal(0f, c.RangeMeters);
        Assert.True(c.Progress < t.TrackSeconds, "progress=" + c.Progress);

        own.Active = true;
        Run(sys, obs, entities, ref time, 0.1f, 6.5);
        Assert.True(c.Progress < t.TrackSeconds, "progress=" + c.Progress);
        Assert.True(c.Revealed);
        // Still BearingOnly (< TrackSeconds): the beam reveals the bearing only, no snapshot/range yet.
        Assert.Equal(ContactState.BearingOnly, c.State);
        Assert.False(c.HasSnapshotPosition);
    }

    [Fact]
    public void Step_LockEligibility_UsesBestGeometryNotOtherSource()
    {
        var t = new RadarTuning { SphereClarity = 1f };
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var ally = Ship("ally", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        // Best cone points along +X (heading 0); the target starts behind it, lit only by the ally sphere.
        var target = Ship("t", 1, -12_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, ally, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 13.0);
        RadarContact c = obs.Contacts["t"];
        Assert.True(c.Classified);
        Assert.False(c.Illuminated);
        Assert.False(RadarView.CanLock(c));
        Assert.False(sys.TryTogglePlayerLock(obs, "t", out string reason));
        Assert.Equal("not_lit", reason);
        Assert.Empty(obs.Locks);

        target.Position = new WorldVector2(12_000f, 0f);
        Run(sys, obs, entities, ref time, 0.1f, 0.2);
        Assert.True(c.Illuminated);
        Assert.True(RadarView.CanLock(c));
        Assert.True(sys.TryTogglePlayerLock(obs, "t", out reason));
        Assert.Equal("locking", reason);
        Assert.Single(obs.Locks);
    }

    [Fact]
    public void Step_MicroRewind_Sphere_NoFakeCrossing()
    {
        var t = new RadarTuning { DetectSeconds = 6.05f, TrackSeconds = 12f, ClassifySeconds = 1f, SphereClarity = 1f };
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        for (int i = 0; i < 12; i++)
        {
            time += 0.5;
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.5f, Entities = entities, Tuning = t });
        }
        Assert.Equal(6.0, time, 6);
        RadarContact c = obs.Contacts["t"];
        Assert.False(c.Revealed);
        float progress = c.Progress;
        // Micro-rewind (< 1e-9): must count as rewind (dt=0), not as a 355-degree Sphere sweep.
        time -= 1e-10;
        sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.5f, Entities = entities, Tuning = t });
        Assert.False(c.Revealed);
        Assert.Equal(progress, c.Progress, 3);
    }

    [Fact]
    public void Step_NonFiniteTime_DoesNotPoisonLastStepOrSnapshot()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 13.0);
        RadarContact c = obs.Contacts["t"];
        Assert.True(double.IsFinite(obs.LastStepTime));
        Assert.True(float.IsFinite(c.SnapshotTime));
        float progress = c.Progress;
        double lastTime = obs.LastStepTime;
        sys.Step(obs, new RadarStepContext { Time = double.NaN, Dt = 0f, Entities = entities, Tuning = t });
        Assert.True(double.IsFinite(obs.LastStepTime));
        Assert.Equal(lastTime, obs.LastStepTime, 6);
        Assert.Equal(progress, c.Progress, 3);
        sys.Step(obs, new RadarStepContext { Time = double.PositiveInfinity, Dt = 0f, Entities = entities, Tuning = t });
        Assert.True(double.IsFinite(obs.LastStepTime));
        // A finite dt with non-finite time still progresses and promotes, but timestamps stay finite.
        sys.Step(obs, new RadarStepContext { Time = double.NaN, Dt = 0.1f, Entities = entities, Tuning = t });
        Assert.True(double.IsFinite(obs.LastStepTime));
        Assert.True(float.IsFinite(c.SnapshotTime));
        Assert.True(c.Progress > progress);
        Assert.True(RadarView.ContactWorldPosition(c, obs.LastStepTime + 0.1, t, out _, out _));
    }

    [Fact]
    public void SweepDegreesAt_NonFinite_ReturnsZero()
    {
        var t = new RadarTuning();
        Assert.Equal(0f, RadarSystem.SweepDegreesAt(double.NaN, t));
        Assert.Equal(0f, RadarSystem.SweepDegreesAt(double.PositiveInfinity, t));
        Assert.Equal(0f, RadarSystem.SweepDegreesAt(double.NegativeInfinity, t));
    }

    [Fact]
    public void SectorBeamCrossed_RejectsNonFiniteTimes()
    {
        var t = new RadarTuning();
        Assert.False(RadarSystem.SectorBeamCrossed(0.0, double.PositiveInfinity, 0f, t, 45f));
        Assert.False(RadarSystem.SectorBeamCrossed(double.NegativeInfinity, 1.0, 0f, t, 45f));
        Assert.False(RadarSystem.SectorBeamCrossed(double.NaN, 1.0, 0f, t, 45f));
        Assert.False(RadarSystem.SectorBeamCrossed(0.0, double.NaN, 0f, t, 45f));
    }

    [Fact]
    public void Step_DecayingContact_NotLockable()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 13.0);
        RadarContact c = obs.Contacts["t"];
        Assert.True(RadarView.CanLock(c));
        // Target leaves the cone: the contact stays Tracked+Classified for ~20 s of decay, but it is
        // no longer lit, so a new lock must be rejected (it would vanish on the very next step).
        target.Position = new WorldVector2(-10_000f, 0f);
        Run(sys, obs, entities, ref time, 0.1f, 1.5);
        Assert.Equal(ContactState.Tracked, c.State);
        Assert.True(c.Classified);
        Assert.False(c.Illuminated);
        Assert.False(RadarView.CanLock(c));
        Assert.False(sys.TryTogglePlayerLock(obs, "t", out string reason));
        Assert.Equal("not_lit", reason);
        Assert.Empty(obs.Locks);
    }

    [Fact]
    public void Step_Migration_NonFiniteTarget_SanitizesSnapshot()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var record = Ship("fleet:9", 1, 10_000f, 0f, 0, kind: RadarTargetKind.Fleet, recordKey: "fleet:9", signal: 1.4f);
        var entities = new List<RadarEntity> { own, record };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 13.0);
        Assert.True(obs.Contacts["fleet:9"].HasSnapshotPosition);

        var broken = Ship("ship:9", 1, 0f, 0f, 0, kind: RadarTargetKind.Ship, recordKey: "fleet:9", signal: 1.4f);
        broken.Position = new WorldVector2(float.NaN, float.PositiveInfinity);
        broken.Velocity = new WorldVector2(float.NaN, 50f);
        entities.Clear();
        entities.Add(own);
        entities.Add(broken);
        time += 0.1;
        sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = t });
        Assert.True(obs.Contacts.TryGetValue("ship:9", out RadarContact? moved));
        Assert.Equal(ContactState.Tracked, moved!.State);
        Assert.True(moved.HasSnapshotPosition);
        Assert.True(float.IsFinite(moved.SnapshotWorldX) && float.IsFinite(moved.SnapshotWorldY));
        Assert.True(float.IsFinite(moved.PrevSnapshotWorldX) && float.IsFinite(moved.PrevSnapshotWorldY));
        Assert.True(float.IsFinite(moved.SnapshotVelocityX) && float.IsFinite(moved.SnapshotVelocityY));
        Assert.True(float.IsFinite(moved.BearingDegrees) && float.IsFinite(moved.RangeMeters));
        Assert.True(float.IsFinite(moved.SpeedMetersPerSecond));
        Assert.True(RadarView.ContactWorldPosition(moved, time, t, out float x, out float y));
        Assert.True(float.IsFinite(x) && float.IsFinite(y));
    }

    [Fact]
    public void Snapshot_LegacySpeedErrorFraction_IsHonored()
    {
        var t = new RadarTuning { SpeedErrorFraction = 0f }; // MaxSpeedErrorFraction stays at the default 0.25
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, own: true);
        var target = Ship("t", 1, 15_000f, 0f, 0, signal: 0.8f, vx: 100f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 12.5);
        RadarContact c = obs.Contacts["t"];
        Assert.True(c.HasSnapshotPosition);
        Assert.True(c.SnapshotRangeErrorMeters > 0f);
        Assert.Equal(0f, c.SnapshotSpeedError, 3);
    }

    [Fact]
    public void Step_TrackPromotionSameStepAsCrossing_SingleSnapshot()
    {
        // Sphere beam (60 deg/s, 6 s turn) crosses bearing 0 exactly at t=6.0 s, the same step where
        // Progress reaches TrackSeconds=6: the promotion snapshot must not be repeated by the crossing.
        var t = new RadarTuning { SphereClarity = 1f, TrackSeconds = 6f };
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        RadarContact? c = null;
        for (int i = 0; i < 24; i++)
        {
            time += 0.25;
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.25f, Entities = entities, Tuning = t });
            if (obs.Contacts.TryGetValue("t", out c) && c.State == ContactState.Tracked) break;
        }
        Assert.NotNull(c);
        Assert.Equal(6.0, time, 6);
        Assert.Equal(ContactState.Tracked, c!.State);
        Assert.True(c.HasSnapshotPosition);
        Assert.Equal(1, c.SnapshotIndex);
    }

    [Fact]
    public void Snapshot_NonFiniteVelocity_DoesNotPoisonLaterSnapshots()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f, vy: 50f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 13.0);
        RadarContact c = obs.Contacts["t"];
        Assert.True(c.HasSnapshotPosition);
        int idx = c.SnapshotIndex;

        // Corrupted velocity with a finite moving component: the snapshot must sanitize it and keep the
        // filter state finite across several later snapshots (previously one NaN velocity poisoned every future step).
        target.Position = new WorldVector2(10_000f, 50f * (float)time);
        target.Velocity = new WorldVector2(float.NaN, 50f);
        Run(sys, obs, entities, ref time, 0.1f, 14.0);
        Assert.True(c.SnapshotIndex > idx + 1, "snapshots=" + (c.SnapshotIndex - idx));
        Assert.True(float.IsFinite(c.SnapshotWorldX) && float.IsFinite(c.SnapshotWorldY));
        Assert.True(float.IsFinite(c.SnapshotVelocityX) && float.IsFinite(c.SnapshotVelocityY));
        Assert.True(float.IsFinite(c.BearingDegrees) && float.IsFinite(c.RangeMeters));
        Assert.True(float.IsFinite(c.SpeedMetersPerSecond) && float.IsFinite(c.SnapshotTime));
        Assert.True(RadarView.ContactWorldPosition(c, time, t, out float x, out float y));
        Assert.True(float.IsFinite(x) && float.IsFinite(y));
    }

    [Fact]
    public void Step_PromotionWithNaNDoesNotWriteNonFiniteSnapshot()
    {
        // T37 guard: promotion to Tracked calls Snapshot with ctx.Time = NaN (no beam crossing, the
        // timestamp is non-finite); the snapshot must stay finite and usable.
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 7.9);
        RadarContact c = obs.Contacts["t"];
        Assert.False(c.HasSnapshotPosition);
        for (int i = 0; i < 3; i++)
        {
            sys.Step(obs, new RadarStepContext { Time = double.NaN, Dt = 0.1f, Entities = entities, Tuning = t });
        }
        Assert.Equal(ContactState.Tracked, c.State);
        Assert.True(c.HasSnapshotPosition);
        Assert.True(float.IsFinite(c.SnapshotTime));
        Assert.True(float.IsFinite(c.SnapshotWorldX) && float.IsFinite(c.SnapshotWorldY));
        Assert.True(float.IsFinite(c.SnapshotVelocityX) && float.IsFinite(c.SnapshotVelocityY));
        Assert.True(float.IsFinite(c.RangeMeters) && c.RangeMeters > 8_000f);
        Assert.True(float.IsFinite(c.SpeedMetersPerSecond));
        Assert.True(RadarView.ContactWorldPosition(c, double.NaN, t, out float x, out float y));
        Assert.True(float.IsFinite(x) && float.IsFinite(y));
    }

    [Fact]
    public void Step_Migration_BearingOnly_KeepsNoSnapshot()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var record = Ship("fleet:8", 1, 10_000f, 0f, 0, kind: RadarTargetKind.Fleet, recordKey: "fleet:8", signal: 1.4f);
        var entities = new List<RadarEntity> { own, record };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 3.0);
        Assert.True(obs.Contacts.ContainsKey("fleet:8"));
        Assert.Equal(ContactState.BearingOnly, obs.Contacts["fleet:8"].State);

        // Materializes before TrackSeconds (8 s): the migrated contact must stay bearing-only (R04).
        entities.Clear();
        entities.Add(own);
        entities.Add(Ship("ship:8", 1, 10_400f, 0f, 0, kind: RadarTargetKind.Ship, recordKey: "fleet:8", signal: 1.4f));
        Run(sys, obs, entities, ref time, 0.1f, 0.2);
        Assert.True(obs.Contacts.TryGetValue("ship:8", out RadarContact? moved));
        Assert.Equal(ContactState.BearingOnly, moved!.State);
        Assert.False(moved.HasSnapshotPosition);
        Assert.Equal(0f, moved.RangeMeters);
        Assert.Equal(0f, moved.SpeedMetersPerSecond);
        Assert.Equal(0f, moved.SnapshotWorldX);
        Assert.Equal(0f, moved.SnapshotWorldY);
        Assert.Equal(0f, moved.PrevSnapshotWorldX);
        Assert.Equal(0f, moved.SnapshotVelocityX);
        Assert.False(RadarView.ContactWorldPosition(moved, time, t, out _, out _));
        // 018 (F35): an unclassified migration keeps the 017 "Unknown until ClassifySeconds" model.
        Assert.Equal(RadarIdentity.Unknown, moved.Identity);
        Assert.Equal("", moved.Name);
        Assert.Equal("", moved.ClassLabel);
        Assert.Equal(0, moved.PartCountEstimate);
        Assert.Equal(0, moved.ShipCount);
    }

    [Fact]
    public void Step_Degrade_ResetsClassifiedAndSnapshot_RetrackDoesNotBlendOldSnapshot()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f, name: "Falconet");
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 13.5);
        RadarContact c = obs.Contacts["t"];
        Assert.True(c.Classified);
        Assert.True(c.HasSnapshotPosition);
        Assert.InRange(c.RangeMeters, 8_500f, 11_500f);

        // Target leaves the cone: progress decays (0.4/s) below TrackSeconds/2 -> BearingOnly.
        target.Position = new WorldVector2(-10_000f, 0f);
        Run(sys, obs, entities, ref time, 0.5f, 25.0);
        Assert.True(obs.Contacts.TryGetValue("t", out c));
        Assert.Equal(ContactState.BearingOnly, c!.State);
        Assert.False(c.Classified);
        Assert.Equal(RadarIdentity.Unknown, c.Identity);
        Assert.False(c.HasSnapshotPosition);
        Assert.Equal(0f, c.RangeMeters);
        Assert.Equal(0f, c.SpeedMetersPerSecond);
        Assert.Equal(0f, c.SnapshotWorldX);
        Assert.Equal(0f, c.SnapshotWorldY);
        Assert.Equal(0f, c.PrevSnapshotWorldX);
        Assert.Equal(0f, c.PrevSnapshotWorldY);
        Assert.Equal(0f, c.SnapshotVelocityX);
        Assert.Equal(0f, c.SnapshotVelocityY);
        Assert.Equal(0f, c.SnapshotBearingErrorDeg);
        Assert.Equal(0f, c.SnapshotRangeErrorMeters);
        Assert.Equal(0f, c.SnapshotSpeedError);
        Assert.Equal("", c.Name);
        Assert.Equal("", c.ClassLabel);

        // Re-tracked at a new distance (20 km): the first snapshot must be fresh, not blended with the
        // old 10 km point (alpha 0.45 would give ~14.5 km, outside the 17..23 km noisy envelope).
        target.Position = new WorldVector2(20_000f, 0f);
        Run(sys, obs, entities, ref time, 0.1f, 7.0);
        Assert.Equal(ContactState.Tracked, c.State);
        Assert.True(c.HasSnapshotPosition);
        Assert.InRange(c.RangeMeters, 16_000f, 24_000f);
    }

    [Fact]
    public void Snapshot_NoiseBounded_ByModeScale()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f, vx: 50f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        for (int i = 0; i < 450 && !(obs.Contacts.TryGetValue("t", out RadarContact? found) && found.HasSnapshotPosition); i++)
        {
            time += 0.1;
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = t });
        }
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        Assert.True(c!.HasSnapshotPosition);
        float m = 1f + (1f - t.SphereClarity) * t.NoiseModeSlope; // 1.3 at defaults
        Assert.InRange(c.SnapshotBearingErrorDeg, 0f, t.BearingErrorDegrees * m + 0.01f);
        Assert.InRange(c.SnapshotRangeErrorMeters, 0f, 10_000f * t.RangeErrorFraction * m + 1f);
        Assert.InRange(c.SnapshotSpeedError, 0f, 50f * t.MaxSpeedErrorFraction * m + 0.1f);
        Assert.InRange(c.RangeMeters, 8_500f, 11_500f);
        Assert.InRange(c.SpeedMetersPerSecond, 50f * 0.5f - 0.1f, 50f * 1.5f + 0.1f);
    }

    [Fact]
    public void Snapshot_ConvergesAcrossSnapshots()
    {
        var t = new RadarTuning
        {
            BearingErrorDegrees = 0f,
            RangeErrorFraction = 0.10f,
            MaxSpeedErrorFraction = 0f,
            SpeedErrorFraction = 0f
        };
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f, vy: 100f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        int lastIndex = -1;
        var errors = new List<float>();
        for (int i = 0; i < 1250; i++)
        {
            time += 0.1;
            target.Position = new WorldVector2(10_000f, (float)(100.0 * time));
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = t });
            if (obs.Contacts.TryGetValue("t", out RadarContact? c) && c.HasSnapshotPosition && c.SnapshotIndex != lastIndex)
            {
                lastIndex = c.SnapshotIndex;
                float trueRange = MathF.Sqrt(10_000f * 10_000f + (float)(100.0 * time) * (float)(100.0 * time));
                errors.Add(MathF.Abs(c.RangeMeters - trueRange));
            }
        }
        Assert.True(errors.Count >= 12, "snapshots=" + errors.Count);
        // Filtered error (mean of the last snapshots) is well below the raw uniform measurement error ~A/2.
        float sum = 0f;
        int n = 0;
        for (int i = errors.Count - 8; i < errors.Count; i++)
        {
            sum += errors[i];
            n++;
        }
        float avg = sum / Math.Max(1, n);
        float rawMeanBound = 0.5f * 0.10f * 1.3f * 16_000f; // ~1040 m at the far end
        Assert.True(avg < rawMeanBound, "avgErr=" + avg.ToString("0") + " bound=" + rawMeanBound.ToString("0"));
        Assert.True(avg < 1_500f, "avgErr=" + avg.ToString("0"));
    }

    [Fact]
    public void Snapshot_LockRelief_ReducesNoise()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var target = Ship("t", 1, 15_000f, 0f, 0, signal: 0.8f, vx: 100f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 12.5);
        RadarContact c = obs.Contacts["t"];
        Assert.True(c.Classified);
        Assert.True(RadarView.CanLock(c));
        Assert.True(sys.TryTogglePlayerLock(obs, "t", out string reason));
        Assert.Equal("locking", reason);
        obs.Locks[0].Progress = 1f;
        int idx = c.SnapshotIndex;
        for (int i = 0; i < 30 && c.SnapshotIndex == idx; i++)
        {
            Run(sys, obs, entities, ref time, 0.1f, 0.1);
        }
        Assert.True(c.SnapshotIndex > idx, "expected a new snapshot after lock");
        Assert.True(obs.Locks.Count == 1 && obs.Locks[0].Locked);
        float relief = 1f - t.LockNoiseRelief; // 0.3 at defaults
        Assert.InRange(c.SnapshotBearingErrorDeg, 0f, t.BearingErrorDegrees * relief + 0.01f);
        Assert.InRange(c.SnapshotRangeErrorMeters, 0f, 15_000f * t.RangeErrorFraction * relief + 1f);
        Assert.InRange(c.SnapshotSpeedError, 0f, 100f * t.MaxSpeedErrorFraction * relief + 0.1f);
    }

    [Fact]
    public void Step_AbstractContact_NotLockable()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var record = Ship("fleet:1", 1, 10_000f, 0f, 0, kind: RadarTargetKind.Fleet, recordKey: "fleet:1", signal: 1.4f);
        record.IsAbstract = true;
        var entities = new List<RadarEntity> { own, record };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 13.0);
        RadarContact c = obs.Contacts["fleet:1"];
        Assert.Equal(ContactState.Tracked, c.State);
        Assert.True(c.Classified);
        Assert.True(c.IsAbstract);
        Assert.False(RadarView.CanLock(c));
        Assert.False(sys.TryTogglePlayerLock(obs, "fleet:1", out string reason));
        Assert.Equal("not_tracked_enemy", reason);
        Assert.Empty(obs.Locks);
    }

    [Fact]
    public void Step_LockListClamped_WhenBestRadarBlocksDrop()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 2, own: true);
        var e1 = Ship("e1", 1, 10_000f, 0f, 0, signal: 0.8f);
        var e2 = Ship("e2", 1, 11_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, e1, e2 };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 13.0);
        Assert.True(sys.TryTogglePlayerLock(obs, "e1", out _));
        Assert.True(sys.TryTogglePlayerLock(obs, "e2", out _));
        Assert.Equal(2, obs.Locks.Count);
        own.RadarBlocks = 1;
        Run(sys, obs, entities, ref time, 0.1f, 0.2);
        Assert.Single(obs.Locks);
    }

    [Fact]
    public void Step_Migration_SnapshotFollowsNewTarget()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, own: true);
        var record = Ship("fleet:7", 1, 10_000f, 0f, 0, kind: RadarTargetKind.Fleet, recordKey: "fleet:7", signal: 1.4f);
        var entities = new List<RadarEntity> { own, record };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 13.0);
        Assert.True(obs.Contacts.ContainsKey("fleet:7"));
        Assert.True(obs.Contacts["fleet:7"].HasSnapshotPosition);

        // Materialization: the real ship stands 400 m away from the record centre; Prev must equal New
        // at the same time, so the 0.8 s blend never pulls the marker back to the old fleet centre.
        entities.Clear();
        entities.Add(own);
        entities.Add(Ship("ship:1", 1, 10_400f, 0f, 0, kind: RadarTargetKind.Ship, recordKey: "fleet:7", signal: 1.4f, name: "Falconet"));
        Run(sys, obs, entities, ref time, 0.1f, 0.1);
        Assert.True(obs.Migrations.ContainsKey("fleet:7"));
        Assert.True(obs.Contacts.TryGetValue("ship:1", out RadarContact? moved));
        Assert.Equal(10_400f, moved!.SnapshotWorldX, 1);
        Assert.Equal(0f, moved.SnapshotWorldY, 1);
        Assert.Equal(10_400f, moved.PrevSnapshotWorldX, 1);
        Assert.Equal(0f, moved.PrevSnapshotWorldY, 1);
        Assert.Equal((float)time, moved.SnapshotTime, 2);
        Assert.Equal((float)time, moved.PrevSnapshotTime, 2);
        Assert.Equal(10_400f, moved.RangeMeters, 1);
        Assert.True(RadarView.ContactWorldPosition(moved, time, t, out float x, out float y));
        Assert.Equal(10_400f, x, 1);
        Assert.Equal(0f, y, 1);
    }
}
