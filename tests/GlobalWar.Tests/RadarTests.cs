using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.Radar;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class RadarTests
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
        bool station = false,
        float staticRange = 0f,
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
            IsStation = station,
            StaticRangeMeters = staticRange,
            IsAlive = true,
            IsObserverOwn = own
        };
    }

    private static void Run(RadarSystem system, RadarObserver observer, List<RadarEntity> entities, ref double time, float dt, double duration, Func<WorldVector2, bool>? inNebula = null)
    {
        int steps = (int)Math.Round(duration / dt);
        for (int i = 0; i < steps; i++)
        {
            time += dt;
            system.Step(observer, new RadarStepContext
            {
                Time = time,
                Dt = dt,
                Entities = entities,
                InNebula = inNebula,
                Tuning = system.Tuning
            });
        }
    }

    [Fact]
    public void RangeTable_AndModeFactors_MatchOwnerAnswers()
    {
        var t = new RadarTuning();
        Assert.Equal(30_000f, t.RangeForBlocks(1), 3);
        Assert.Equal(45_000f, t.RangeForBlocks(2), 3);
        Assert.Equal(55_000f, t.RangeForBlocks(3), 3);
        Assert.Equal(60_000f, t.RangeForBlocks(4), 3);
        Assert.Equal(63_000f, t.RangeForBlocks(5), 3);
        Assert.Equal(90_000f, t.RangeForBlocks(100), 3);
        Assert.Equal(5_000f, t.RangeForBlocks(0), 3);

        var cone = new RadarEntity { RadarBlocks = 1, Mode = RadarMode.Cone };
        var hemi = new RadarEntity { RadarBlocks = 1, Mode = RadarMode.Hemisphere };
        var sphere = new RadarEntity { RadarBlocks = 1, Mode = RadarMode.Sphere };
        Assert.Equal(30_000f, RadarGeometry.Profile(cone, t).RangeMeters, 3);
        Assert.Equal(25_500f, RadarGeometry.Profile(hemi, t).RangeMeters, 3);
        Assert.Equal(21_000f, RadarGeometry.Profile(sphere, t).RangeMeters, 3);
        Assert.Equal(1.0f, RadarGeometry.Profile(cone, t).Clarity, 3);
        Assert.Equal(0.65f, RadarGeometry.Profile(hemi, t).Clarity, 3);
        Assert.Equal(0.40f, RadarGeometry.Profile(sphere, t).Clarity, 3);
        Assert.Equal(6.0f, t.TotalSweepSeconds, 3);
    }

    [Fact]
    public void Modes_FixedWidths_FixedSectorGeometry()
    {
        var origin = new WorldVector2(0f, 0f);
        var front = new WorldVector2(10_000f, 0f);
        var side = new WorldVector2(0f, 10_000f);
        var back = new WorldVector2(-10_000f, 0f);
        Assert.True(RadarGeometry.InSector(origin, 0f, RadarMode.Cone, front));
        Assert.False(RadarGeometry.InSector(origin, 0f, RadarMode.Cone, side));
        Assert.False(RadarGeometry.InSector(origin, 0f, RadarMode.Cone, back));
        Assert.True(RadarGeometry.InSector(origin, 0f, RadarMode.Hemisphere, front));
        Assert.True(RadarGeometry.InSector(origin, 0f, RadarMode.Hemisphere, side));
        Assert.False(RadarGeometry.InSector(origin, 0f, RadarMode.Hemisphere, back));
        Assert.True(RadarGeometry.InSector(origin, 0f, RadarMode.Sphere, back));
        // 44 degrees inside cone, 46 outside.
        float a44 = 44f * MathF.PI / 180f;
        float a46 = 46f * MathF.PI / 180f;
        Assert.True(RadarGeometry.InSector(origin, 0f, RadarMode.Cone, new WorldVector2(MathF.Cos(a44) * 1000f, MathF.Sin(a44) * 1000f)));
        Assert.False(RadarGeometry.InSector(origin, 0f, RadarMode.Cone, new WorldVector2(MathF.Cos(a46) * 1000f, MathF.Sin(a46) * 1000f)));
    }

    [Fact]
    public void SignalStrength_SmallShip_AndHugeConvoy_MatchOwnerExamples()
    {
        var t = new RadarTuning();
        var cone45 = new RadarEntity { RadarBlocks = 2, Mode = RadarMode.Cone };
        RadarProfile p = RadarGeometry.Profile(cone45, t);
        var small = new RadarEntity { Signal = t.SignalSmall, Active = true };
        Assert.Equal(45_000f * 0.57f, RadarGeometry.DetectionRange(cone45, small, p, false, t), 1);

        // Big convoy on 50 km: record signal 1.6 seen by 31.5 km effective radius (sphere 2 blocks) => 50.4 km.
        var sphere2 = new RadarEntity { RadarBlocks = 2, Mode = RadarMode.Sphere };
        RadarProfile sp = RadarGeometry.Profile(sphere2, t);
        Assert.Equal(31_500f, sp.RangeMeters, 3);
        var huge = new RadarEntity { Signal = t.RecordSignal(40f), Active = true };
        Assert.Equal(1.6f, huge.Signal, 3);
        Assert.Equal(31_500f * 1.6f, RadarGeometry.DetectionRange(sphere2, huge, sp, false, t), 1);

        // Real record power examples from StrategyInitializer: mining 2.6 -> 0.852, trader 3.8 -> 0.876, trade 6.4 -> 0.928.
        Assert.Equal(0.852f, t.RecordSignal(2.6f), 3);
        Assert.Equal(0.876f, t.RecordSignal(3.8f), 3);
        Assert.Equal(0.928f, t.RecordSignal(6.4f), 3);
        Assert.Equal(1.24f, t.RecordSignal(22f), 3);
    }

    [Fact]
    public void Environment_NebulaCapsRangeAfterSignal_5kmNormal_10kmStrong()
    {
        var t = new RadarTuning();
        var normal = new RadarEntity { RadarBlocks = 2, Mode = RadarMode.Cone };
        var strong = new RadarEntity { RadarBlocks = 3, Mode = RadarMode.Cone };
        var huge = new RadarEntity { Signal = 1.6f, Active = true };
        RadarProfile pn = RadarGeometry.Profile(normal, t);
        RadarProfile ps = RadarGeometry.Profile(strong, t);
        Assert.Equal(45_000f * 1.6f, RadarGeometry.DetectionRange(normal, huge, pn, false, t), 1);
        Assert.Equal(5_000f, RadarGeometry.DetectionRange(normal, huge, pn, true, t), 3);
        Assert.Equal(10_000f, RadarGeometry.DetectionRange(strong, huge, ps, true, t), 3);
        Assert.Equal(0.6f, RadarGeometry.EffectiveClarity(pn, true, t), 3);
    }

    [Fact]
    public void SweepDegreesAt_MapsTimeToDegrees()
    {
        Assert.Equal(0f, RadarSystem.SweepDegreesAt(0.0, new RadarTuning()), 3);
        Assert.Equal(90f, RadarSystem.SweepDegreesAt(1.5, new RadarTuning()), 3);
        Assert.Equal(0f, RadarSystem.SweepDegreesAt(6.0, new RadarTuning()), 3);
    }

    [Fact]
    public void Environment_NebulaCapsAtEitherObserverOrTarget()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0 };
        var own = Ship("own", 0, 0f, 0f, 2, RadarMode.Cone, 0f, 0.57f, own: true);
        obs.BestShipKey = own.Key;
        var near = Ship("e1", 1, 8_000f, 0f, 0);
        var far = Ship("e2", 1, 12_000f, 0f, 0);
        var entities = new List<RadarEntity> { own, near, far };
        double time = 0.0;
        // No nebula: both visible (8 km and 12 km < 45*0.57=25.65 km).
        Run(sys, obs, entities, ref time, 0.5f, 4.0);
        Assert.True(obs.Contacts.ContainsKey("e1"));
        Assert.True(obs.Contacts.ContainsKey("e2"));
        // In nebula (target points): normal 2-block radar caps at 5 km, both disappear after decay.
        obs.Contacts.Clear();
        time = 0.0;
        Run(sys, obs, entities, ref time, 0.5f, 30.0, p => p.X > 7000f);
        Assert.False(obs.Contacts.ContainsKey("e1"));
        Assert.False(obs.Contacts.ContainsKey("e2"));
        // iceman-04: observer in nebula, targets outside: normal 2-block radar still caps at 5 km.
        obs.Contacts.Clear();
        time = 0.0;
        Run(sys, obs, entities, ref time, 0.5f, 30.0, p => p.X < 1000f);
        Assert.False(obs.Contacts.ContainsKey("e1"));
        Assert.False(obs.Contacts.ContainsKey("e2"));
    }

    [Fact]
    public void Cabin_HasFiveKmCircle_ReceivesRwr()
    {
        var t = new RadarTuning();
        var cabin = new RadarEntity { RadarBlocks = 0, Mode = RadarMode.Cone };
        RadarProfile p = RadarGeometry.Profile(cabin, t);
        Assert.Equal(RadarMode.Sphere, p.Mode);
        Assert.Equal(5_000f, p.RangeMeters, 3);
        Assert.Equal(0.5f, p.Clarity, 3);

        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 0, RadarMode.Cone, 0f, 0.57f, own: true);
        var enemy = Ship("enemy", 1, 4_000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f);
        var behind = Ship("behind", 1, -4_500f, 0f, 0);
        var enemyRadar = Ship("er", 1, 1_000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f);
        var entities = new List<RadarEntity> { own, enemy, behind, enemyRadar };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.5f, 3.0);
        Assert.True(obs.Contacts.ContainsKey("behind")); // cabin 360 circle
        Assert.True(obs.Contacts.ContainsKey("enemy")); // 4 km within 5 km cabin range
        // Owner 27.12.2026: a cabin-only ship still receives RWR from enemy radars.
        Run(sys, obs, entities, ref time, 0.5f, 6.0);
        Assert.Contains(obs.Rwr, b => b.State == RwrState.Illuminated || b.State == RwrState.Detected || b.State == RwrState.Locking || b.State == RwrState.Locked);
    }

    [Fact]
    public void Stations_Tower50km_Station35km_360_SingleLock()
    {
        var t = new RadarTuning();
        var tower = new StaticRadarSource { Id = 1, Key = "station:1", FactionId = 0, Position = new WorldVector2(0f, 0f), RangeMeters = t.TowerRangeMeters, Kind = RadarTargetKind.Tower };
        var station = new StaticRadarSource { Id = 2, Key = "station:2", FactionId = 0, Position = new WorldVector2(0f, 0f), RangeMeters = t.StationRangeMeters, Kind = RadarTargetKind.Station };
        RadarEntity te = WorldRadarSources.ToEntity(tower, t);
        RadarEntity se = WorldRadarSources.ToEntity(station, t);
        RadarProfile tp = RadarGeometry.Profile(te, t);
        RadarProfile sp = RadarGeometry.Profile(se, t);
        Assert.Equal(50_000f, tp.RangeMeters, 3);
        Assert.Equal(35_000f, sp.RangeMeters, 3);
        Assert.Equal(RadarMode.Sphere, tp.Mode);
        Assert.Equal(1.0f, tp.Clarity, 3);
        Assert.True(RadarGeometry.InSector(new WorldVector2(0f, 0f), 0f, tp.Mode, new WorldVector2(-30_000f, 0f)));

        WorldModel world = WorldGenerator.Generate(123UL, 425_000f);
        var strategy = new StrategyState();
        strategy.Stations.Add(new StationRecord { Id = 9001, Kind = StrategicPointKind.RadarTower, FactionId = 0, Position = new WorldVector2(1_000f, 1_000f), Health = 1f });
        strategy.Stations.Add(new StationRecord { Id = 9002, Kind = StrategicPointKind.Base, FactionId = 1, Position = new WorldVector2(2_000f, 2_000f), Health = 1f });
        List<StaticRadarSource> sources = WorldRadarSources.Build(world, strategy, t);
        Assert.Contains(sources, s => s.Key == "station:9001" && s.RangeMeters == 50_000f && s.Kind == RadarTargetKind.Tower);
        Assert.Contains(sources, s => s.Key == "station:9002" && s.RangeMeters == 35_000f);
        // Neutral world points (Station/RadarTower, faction -1) are included once as synthetic sources.
        foreach (StrategicPoint p in world.StrategicPoints.Where(p => (p.Kind == StrategicPointKind.Station || p.Kind == StrategicPointKind.RadarTower) && p.FactionId == -1))
        {
            Assert.Equal(1, sources.Count(s => s.Key == "point:" + p.Id));
            Assert.Equal(-1, sources.First(s => s.Key == "point:" + p.Id).FactionId);
        }
        Assert.Equal(sources.Count, sources.Select(s => s.Key).Distinct().Count());
    }

    [Fact]
    public void Contact_BearingToTracked_ScalesWithClarity_RevealsAfterBeam()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f, name: "Falconet");
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 1.0);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c1));
        Assert.Equal(ContactState.BearingOnly, c1!.State);
        Assert.False(c1.Revealed); // the cone bounce crossed bearing 0 at 0.75 s, before DetectSeconds (2 s)
        Run(sys, obs, entities, ref time, 0.1f, 2.0);
        Assert.True(obs.Contacts["t"].Detected);
        Assert.True(obs.Contacts["t"].Revealed); // bounce crossed again at 2.25 s, after DetectSeconds
        // 017 (R04): bearing-only carries a direction only - no range, speed or snapshot.
        RadarContact bearing = obs.Contacts["t"];
        Assert.Equal(0f, bearing.RangeMeters);
        Assert.Equal(0f, bearing.SpeedMetersPerSecond);
        Assert.False(bearing.HasSnapshotPosition);
        Run(sys, obs, entities, ref time, 0.1f, 6.2);
        RadarContact c2 = obs.Contacts["t"];
        Assert.Equal(ContactState.Tracked, c2.State);
        // 017 (R06): tracked at 8 s, still unidentified (white point) until TrackSeconds + ClassifySeconds (12 s).
        Assert.False(c2.Classified);
        Assert.Equal(RadarIdentity.Unknown, c2.Identity);
        Run(sys, obs, entities, ref time, 0.1f, 4.0);
        c2 = obs.Contacts["t"];
        Assert.True(c2.Classified);
        Assert.Equal(RadarIdentity.Enemy, c2.Identity);
        Assert.Equal("Falconet", c2.Name);
        Assert.InRange(c2.RangeMeters, 10_000f * 0.85f, 10_000f * 1.15f);
    }

    [Fact]
    public void Contact_AppearsOnPanelOnlyAfterBeamPassesBearing()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        var behind = Ship("b", 1, -10_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, behind };
        double time = 0.0;
        // Sphere clarity 0.4: contact appears at progress 2 after ~5 s, bearing 180 deg crosses at 3 s and 9 s.
        Run(sys, obs, entities, ref time, 0.1f, 6.0);
        Assert.True(obs.Contacts.TryGetValue("b", out RadarContact? c));
        Assert.False(c!.Revealed);
        Assert.False(RadarView.IsVisibleOnPanel(c));
        Run(sys, obs, entities, ref time, 0.1f, 3.5);
        Assert.True(obs.Contacts["b"].Revealed);
        Assert.True(RadarView.IsVisibleOnPanel(obs.Contacts["b"]));
    }

    [Fact]
    public void Contact_DegradesSlowly_TrackedToBearingThenGone()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 9.0);
        Assert.Equal(ContactState.Tracked, obs.Contacts["t"].State);
        float progressAtTrack = obs.Contacts["t"].Progress;
        // Target leaves the cone (now behind): decay starts. TrackSeconds=8, DecaySeconds=20 => 0.4 progress/s.
        target.Position = new WorldVector2(-10_000f, 0f);
        Run(sys, obs, entities, ref time, 0.5f, 13.0);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        Assert.Equal(ContactState.BearingOnly, c!.State);
        Assert.True(c.Progress < t.TrackSeconds * 0.5f);
        // 017 (R05): degradation forgets classification, identity and the snapshot.
        Assert.False(c.Classified);
        Assert.Equal(RadarIdentity.Unknown, c.Identity);
        Assert.False(c.HasSnapshotPosition);
        Assert.Equal(0f, c.RangeMeters);
        Assert.Equal(0f, c.SpeedMetersPerSecond);
        Assert.Equal("", c.Name);
        Assert.Equal("", c.ClassLabel);
        Run(sys, obs, entities, ref time, 0.5f, 10.5f);
        Assert.False(obs.Contacts.ContainsKey("t"));
        Assert.True(progressAtTrack >= t.TrackSeconds);
    }

    [Fact]
    public void Contact_TrackedStaysUntilBelowHalfTrackProgress()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 9.0);
        Assert.Equal(ContactState.Tracked, obs.Contacts["t"].State);
        float p0 = obs.Contacts["t"].Progress;
        target.Position = new WorldVector2(-10_000f, 0f);
        // 4 s without illumination => progress ~7.4, still above TrackSeconds/2 (4 s): must stay Tracked.
        Run(sys, obs, entities, ref time, 0.5f, 4.0);
        RadarContact c = obs.Contacts["t"];
        Assert.True(c.Progress < t.TrackSeconds && c.Progress >= t.TrackSeconds * 0.5f, "progress=" + c.Progress.ToString("0.00") + " p0=" + p0.ToString("0.00"));
        Assert.Equal(ContactState.Tracked, c.State);
        // 9 more seconds => progress drops below 4 s: now BearingOnly.
        Run(sys, obs, entities, ref time, 0.5f, 9.0);
        Assert.Equal(ContactState.BearingOnly, obs.Contacts["t"].State);
    }

    [Fact]
    public void Contact_FarRecordCarriesOverToMaterializedShipByRecordKey()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var record = Ship("fleet:1", 1, 10_000f, 0f, 0, kind: RadarTargetKind.Fleet, recordKey: "fleet:1", signal: 1.4f);
        var entities = new List<RadarEntity> { own, record };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 12.0);
        Assert.True(obs.Contacts.TryGetValue("fleet:1", out RadarContact? before));
        Assert.Equal(ContactState.Tracked, before!.State);
        Assert.True(before.Classified);
        Assert.Equal(RadarIdentity.Enemy, before.Identity);
        Assert.True(before.Revealed);
        float carriedProgress = before.Progress;

        // The fleet record materializes into a real ship: old marker disappears, ship contact inherits state.
        var ship = Ship("ship:1", 1, 10_200f, 0f, 0, kind: RadarTargetKind.Ship, recordKey: "fleet:1", signal: 1.4f, name: "Falconet");
        ship.PartCount = 24;
        entities.Clear();
        entities.Add(own);
        entities.Add(ship);
        Run(sys, obs, entities, ref time, 0.1f, 0.5f);
        Assert.False(obs.Contacts.ContainsKey("fleet:1"));
        Assert.True(obs.Contacts.TryGetValue("ship:1", out RadarContact? after));
        Assert.Equal(RadarTargetKind.Ship, after!.Kind);
        Assert.Equal(ContactState.Tracked, after.State);
        Assert.Equal(RadarIdentity.Enemy, after.Identity);
        Assert.True(after.Classified);
        Assert.True(after.Revealed);
        Assert.True(after.Progress >= carriedProgress, "progress=" + after.Progress.ToString("0.00") + " carried=" + carriedProgress.ToString("0.00"));
        Assert.Equal("Falconet", after.Name);
        Assert.Equal("Ship", after.ClassLabel);
        Assert.Equal(24, after.PartCountEstimate);
        Assert.Equal(1, after.ShipCount);
    }

    [Fact]
    public void View_OverlayFade_HiddenNearOwnShip_VisibleWhenPannedToEnemy()
    {
        var t = new RadarTuning();
        // Zoomed in and camera centered on the own ship: hidden.
        Assert.Equal(0f, RadarView.OverlayFade(3_000f, 0f, t, out float panNear));
        Assert.Equal(0f, panNear);
        // Zoomed in at an enemy far from the own ship: overlay, labels and card stay.
        Assert.Equal(1f, RadarView.OverlayFade(3_000f, 10_000f, t, out float panFar));
        Assert.Equal(1f, panFar);
        // Zoomed out centered on the own ship: visible.
        Assert.Equal(1f, RadarView.OverlayFade(40_000f, 0f, t, out float panOut));
        Assert.Equal(0f, panOut);
        // Linear zoom fade at 21 km width and pan fade at 0.5 widths.
        Assert.Equal(0.5f, RadarView.OverlayFade(21_000f, 0f, t, out _), 3);
        Assert.Equal(0.5f, RadarView.OverlayFade(3_000f, 1_500f, t, out float panHalf), 3);
        Assert.Equal(0.5f, panHalf, 3);
        // No divide-by-zero on a degenerate viewport.
        Assert.Equal(0f, RadarView.OverlayFade(0f, 10_000f, t, out _));
        Assert.True(RadarView.OverlayLabelsVisible(5_000f, 30_000f, t, 0.6f));
        Assert.False(RadarView.OverlayLabelsVisible(5_000f, 30_000f, t, 0f));
    }

    [Fact]
    public void Snapshot_LowClarity_KeepsRangePositive_AndSpeedNonNegative()
    {
        var t = new RadarTuning { SphereClarity = 0.10f };
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 8_000f, 0f, 0, signal: 0.8f, vx: 100f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        // Sphere clarity 0.1: Tracked at 8/0.1 = 80 s, first snapshot on the next sweep crossing.
        Run(sys, obs, entities, ref time, 0.25f, 90.0);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        Assert.True(c!.Revealed);
        // 017: noise is bounded (range factor clamped to [0.85, 1.15]); no 1/clarity blow-up.
        Assert.True(c.RangeMeters > 0f && c.RangeMeters >= 8_000f * 0.85f - 1f, "range=" + c.RangeMeters.ToString("0"));
        Assert.True(c.SpeedMetersPerSecond >= 0f);
        Assert.True(c.SnapshotRangeErrorMeters <= 8_000f * 0.15f + 1f, "rangeErr=" + c.SnapshotRangeErrorMeters.ToString("0"));
    }

    [Fact]
    public void PlayerLock_RequiresClassifiedEnemy_AndDecaysInPassive()
    {
        var slowClassify = new RadarTuning { ClassifySeconds = 20f };
        var sys0 = new RadarSystem(slowClassify);
        var obs0 = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own0 = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var e0 = Ship("e1", 1, 10_000f, 0f, 0, signal: 0.8f);
        obs0.BestShipKey = own0.Key;
        var entities0 = new List<RadarEntity> { own0, e0 };
        double time0 = 0.0;
        Run(sys0, obs0, entities0, ref time0, 0.1f, 9.0);
        Assert.Equal(ContactState.Tracked, obs0.Contacts["e1"].State);
        Assert.False(obs0.Contacts["e1"].Classified);
        Assert.False(sys0.TryTogglePlayerLock(obs0, "e1", out string unclassifiedReason));
        Assert.Equal("not_tracked_enemy", unclassifiedReason);

        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var e1 = Ship("e1", 1, 10_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, e1 };
        double time = 0.0;
        // 017: classification needs TrackSeconds + ClassifySeconds = 12 s; only then the lock is allowed.
        Run(sys, obs, entities, ref time, 0.1f, 12.5);
        Assert.True(obs.Contacts["e1"].Classified);
        Assert.True(sys.TryTogglePlayerLock(obs, "e1", out string reason));
        Assert.Equal("locking", reason);
        Run(sys, obs, entities, ref time, 0.1f, 3.0);
        Assert.Single(obs.Locks);
        // Passive radar cannot keep or start a lock.
        own.Active = false;
        float progressBefore = obs.Locks[0].Progress;
        Run(sys, obs, entities, ref time, 0.1f, 0.5);
        Assert.Single(obs.Locks);
        Assert.True(obs.Locks[0].Progress < progressBefore);
        Assert.True(sys.TryTogglePlayerLock(obs, "e1", out string released));
        Assert.Equal("released", released);
        Assert.False(sys.TryTogglePlayerLock(obs, "e1", out string passiveReason));
        Assert.Equal("passive", passiveReason);
    }

    [Fact]
    public void DynamicHostility_CapitulatedCoalitions_AreNeutralAndSilentInRwr()
    {
        // Stage 6 O-8: hostileOverride = WarSystem.IsHostile after capitulation (coalitions not at war).
        Assert.Equal(RadarIdentity.Enemy, RadarGeometry.IdentityFor(0, 1));
        Assert.Equal(RadarIdentity.Neutral, RadarGeometry.IdentityFor(0, 1, (a, b) => false));

        var t = new RadarTuning();
        RadarEntity BuildOwn() => Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        RadarEntity BuildEnemy() => Ship("e1", 1, 10_000f, 0f, 1, signal: 0.8f, heading: MathF.PI);

        var sysPeace = new RadarSystem(t);
        var peace = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var peaceEntities = new List<RadarEntity> { BuildOwn(), BuildEnemy() };
        double time = 0.0;
        for (int i = 0; i < 130; i++)
        {
            time += 0.1;
            sysPeace.Step(peace, new RadarStepContext
            {
                Time = time, Dt = 0.1f, Entities = peaceEntities, IsHostile = (a, b) => false, Tuning = t
            });
        }
        Assert.True(peace.Contacts.TryGetValue("e1", out RadarContact? contact));
        Assert.True(contact!.Classified);
        Assert.Equal(RadarIdentity.Neutral, contact.Identity);
        Assert.Empty(peace.EnemyTracks);
        Assert.Empty(peace.Rwr);
        Assert.False(sysPeace.TryTogglePlayerLock(peace, "e1", out _));

        // Control: with the default static matrix the same geometry produces RWR tracks.
        var sysWar = new RadarSystem(t);
        var war = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var warEntities = new List<RadarEntity> { BuildOwn(), BuildEnemy() };
        double warTime = 0.0;
        for (int i = 0; i < 130; i++)
        {
            warTime += 0.1;
            sysWar.Step(war, new RadarStepContext { Time = warTime, Dt = 0.1f, Entities = warEntities, Tuning = t });
        }
        Assert.NotEmpty(war.EnemyTracks);
        Assert.Equal(RadarIdentity.Enemy, war.Contacts["e1"].Identity);
    }

    [Fact]
    public void WorldRadarSources_DestroyedStation_IsNotAlive()
    {
        WorldModel world = WorldGenerator.Generate(1234UL, 425_000f);
        var strategy = StrategyInitializer.Create(1234UL, 425_000f, world);
        StationRecord station = strategy.Stations[0];
        station.Health = 1f;
        station.DestroyedAtTick = 0;
        StaticRadarSource? alive = WorldRadarSources.Build(world, strategy).FirstOrDefault(s => s.Key == "station:" + station.Id);
        Assert.NotNull(alive);
        Assert.True(alive!.IsAlive);

        station.DestroyedAtTick = 77;
        StaticRadarSource? destroyed = WorldRadarSources.Build(world, strategy).FirstOrDefault(s => s.Key == "station:" + station.Id);
        Assert.NotNull(destroyed);
        Assert.False(destroyed!.IsAlive);
    }

    [Fact]
    public void Rwr_EnemyStationEmits_AbstractFarRecordDoesNot()
    {
        var t = new RadarTuning();
        RadarEntity BuildOwn() => Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        RadarEntity BuildStation() => Ship("tower:1", 1, 10_000f, 0f, 0, RadarMode.Sphere, MathF.PI, signal: 0.8f, station: true, staticRange: 35_000f);
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var entities = new List<RadarEntity> { BuildOwn(), BuildStation() };
        double time = 0.0;
        for (int i = 0; i < 90; i++)
        {
            time += 0.1;
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = t });
        }
        Assert.NotEmpty(obs.Rwr);

        var sysAbstract = new RadarSystem(t);
        var obsAbstract = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        RadarEntity far = Ship("fleet:9", 1, 10_000f, 0f, 0, RadarMode.Sphere, MathF.PI, signal: 0.8f, station: false);
        far.IsAbstract = true;
        var entitiesAbstract = new List<RadarEntity> { BuildOwn(), far };
        double time2 = 0.0;
        for (int i = 0; i < 90; i++)
        {
            time2 += 0.1;
            sysAbstract.Step(obsAbstract, new RadarStepContext { Time = time2, Dt = 0.1f, Entities = entitiesAbstract, Tuning = t });
        }
        Assert.Empty(obsAbstract.Rwr);
    }

    [Fact]
    public void OwnStation_DoesNotCreateContactsOrRwr()
    {
        var t = new RadarTuning();
        RadarEntity ownShip = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        RadarEntity ownStation = Ship("station:1", 0, 10_000f, 0f, 0, RadarMode.Sphere, MathF.PI, signal: 0.8f, station: true, staticRange: 35_000f);
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var entities = new List<RadarEntity> { ownShip, ownStation };
        double time = 0.0;
        for (int i = 0; i < 90; i++)
        {
            time += 0.1;
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = t });
        }
        Assert.Empty(obs.Contacts);
        Assert.Empty(obs.Rwr);
    }

    [Fact]
    public void Step_ZeroDt_DoesNotAdvanceOrCreateContacts()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, target };
        for (int i = 0; i < 20; i++)
        {
            sys.Step(obs, new RadarStepContext { Time = 0.0, Dt = 0f, Entities = entities, Tuning = sys.Tuning });
        }
        Assert.Empty(obs.Contacts);
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 3.0);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        float progress = c!.Progress;
        float sweep = obs.SweepDegrees;
        for (int i = 0; i < 20; i++)
        {
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0f, Entities = entities, Tuning = sys.Tuning });
        }
        Assert.Equal(progress, obs.Contacts["t"].Progress, 3);
        Assert.Equal(sweep, obs.SweepDegrees, 3);
    }

    [Fact]
    public void Step_ZeroDt_ExactSweepBearing_DoesNotReveal()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        obs.SweepDegrees = 0f;
        obs.LastStepTime = 0.0;
        obs.Contacts["t"] = new RadarContact
        {
            TargetKey = "t",
            Kind = RadarTargetKind.Ship,
            FactionId = 1,
            Progress = 2.5f,
            State = ContactState.BearingOnly,
            Revealed = false,
            SnapshotIndex = 0
        };
        var entities = new List<RadarEntity> { own, target };
        // dt=0 at time 0: sweep stays 0 and the target bearing is exactly 0; this must not count
        // as a beam crossing (paused toggle / zero-step must not reveal or refresh the snapshot).
        sys.Step(obs, new RadarStepContext { Time = 0.0, Dt = 0f, Entities = entities, Tuning = sys.Tuning });
        RadarContact c = obs.Contacts["t"];
        Assert.False(c.Revealed);
        Assert.Equal(0, c.SnapshotIndex);
    }

    [Fact]
    public void Step_TimeRewind_DoesNotRevealOrAdvance()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        // Sphere: the circular sweep has not reached bearing 0 again within 2.5 s (cone now bounces
        // and would cross it at 0.75 s; rewind semantics are mode independent).
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 2.5);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        Assert.False(c!.Revealed);
        float progress = c.Progress;
        // Jump backwards in time: no fake sweep arc, no progress.
        sys.Step(obs, new RadarStepContext { Time = 0.2, Dt = 0.1f, Entities = entities, Tuning = sys.Tuning });
        Assert.False(obs.Contacts["t"].Revealed);
        Assert.Equal(progress, obs.Contacts["t"].Progress, 3);
        Assert.Equal(RadarSystem.SweepDegreesAt(0.2, sys.Tuning), obs.SweepDegrees, 3);
    }

    [Fact]
    public void Identity_UnknownWhiteThenEnemyRedOrNeutralYellow_AlliesNotInPanel()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var enemy = Ship("enemy", 1, 10_000f, 0f, 0, signal: 0.8f);
        var neutral = Ship("neutral", 3, 12_000f, 1000f, 0, signal: 0.8f);
        var ally = Ship("ally", 0, 8_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, enemy, neutral, ally };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.5f, 3.0);
        Assert.Equal(RadarIdentity.Unknown, obs.Contacts["enemy"].Identity);
        Assert.Equal(RadarIdentity.Unknown, obs.Contacts["neutral"].Identity);
        Assert.False(obs.Contacts.ContainsKey("ally"));
        Run(sys, obs, entities, ref time, 0.5f, 6.0);
        // 017: at 9 s the contact is tracked but still unidentified (white point).
        Assert.False(obs.Contacts["enemy"].Classified);
        Assert.Equal(RadarIdentity.Unknown, obs.Contacts["enemy"].Identity);
        Assert.Equal(RadarIdentity.Unknown, obs.Contacts["neutral"].Identity);
        Run(sys, obs, entities, ref time, 0.5f, 4.0);
        Assert.Equal(RadarIdentity.Enemy, obs.Contacts["enemy"].Identity);
        Assert.Equal(RadarIdentity.Neutral, obs.Contacts["neutral"].Identity);
        Assert.Equal(1f, RadarGeometry.IdentityFor(0, 1) == RadarIdentity.Enemy ? 1f : 0f);
        Assert.Equal(RadarIdentity.Neutral, RadarGeometry.IdentityFor(0, 3));
        Assert.Equal(RadarIdentity.Enemy, RadarGeometry.IdentityFor(2, 3)); // pirates hostile to traders
    }

    [Fact]
    public void PassiveMode_NoEmission_HalfSignal_StillReceivesRwr()
    {
        var t = new RadarTuning();
        var passive = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, active: false, own: true);
        var enemy = Ship("enemy", 1, 10_000f, 0f, 0, signal: 0.8f);
        Assert.Equal(0.57f * t.PassiveSignalFactor, RadarGeometry.EffectiveSignal(passive, t), 4);

        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        obs.BestShipKey = passive.Key;
        var entities = new List<RadarEntity> { passive, enemy };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.5f, 12.0);
        Assert.Empty(obs.Contacts);

        // Enemy radar facing passive observer: RWR white (illuminated) eventually.
        var enemyRadar = Ship("er", 1, 5_000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f);
        entities.Add(enemyRadar);
        Run(sys, obs, entities, ref time, 0.5f, 15.0);
        Assert.NotEmpty(obs.Rwr);
    }

    [Fact]
    public void Rwr_EnemyOnly_WhiteYellowRed_LockingBlinkAndLocked()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var enemy = Ship("er", 1, 9_000f, 0f, 1, RadarMode.Cone, MathF.PI, 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, enemy };
        double time = 0.0;
        // Enemy cone clarity 1.0: white after 2 s, yellow after 8 s, locking after 8 s, locked after 8+6=14 s.
        Run(sys, obs, entities, ref time, 0.1f, 3.0);
        Assert.Contains(obs.Rwr, b => b.State == RwrState.Illuminated);
        Run(sys, obs, entities, ref time, 0.1f, 6.0);
        Assert.Equal(RwrState.Detected, obs.Rwr[0].State);
        Run(sys, obs, entities, ref time, 0.1f, 2.0);
        Assert.Equal(RwrState.Locking, obs.Rwr[0].State);
        Run(sys, obs, entities, ref time, 0.1f, 6.0);
        Assert.Equal(RwrState.Locked, obs.Rwr[0].State);
        // RWR bearing points to enemy (0 degrees from observer).
        Assert.InRange(RadarGeometry.AngleDiffDegrees(obs.Rwr[0].BearingDegrees, 0f), -5f, 5f);

        // Own/neutral/passive/ally ships give no RWR.
        var neutrals = new List<RadarEntity>
        {
            own,
            Ship("n", 3, 8_000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f),
            Ship("passive", 1, 3000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f, active: false),
            Ship("ally", 0, 4000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f)
        };
        var obs2 = new RadarObserver { Key = "p2", FactionId = 0, BestShipKey = "own" };
        double time2 = 0.0;
        Run(sys, obs2, neutrals, ref time2, 0.5f, 30.0);
        Assert.Empty(obs2.Rwr);
        Assert.True(obs2.Contacts.ContainsKey("n"));

        // Enemy cabin radar (0 blocks, 5 km circle) illuminates/detects but never locks.
        var cabinEnemy = new List<RadarEntity>
        {
            own,
            Ship("cabin", 1, 2000f, 0f, 0, RadarMode.Sphere, 0f, 0.8f)
        };
        var obsCabin = new RadarObserver { Key = "pc", FactionId = 0, BestShipKey = "own" };
        double timeCabin = 0.0;
        Run(sys, obsCabin, cabinEnemy, ref timeCabin, 0.5f, 30.0);
        Assert.Contains(obsCabin.Rwr, b => b.State == RwrState.Illuminated || b.State == RwrState.Detected);
        Assert.DoesNotContain(obsCabin.Rwr, b => b.State == RwrState.Locking || b.State == RwrState.Locked);

        // Enemy station gives RWR.
        var station = Ship("station:5", 1, 12_000f, 0f, 1, RadarMode.Sphere, 0f, t.SignalStation, station: true, staticRange: t.StationRangeMeters);
        var own3 = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var obs3 = new RadarObserver { Key = "p3", FactionId = 0, BestShipKey = "own" };
        double time3 = 0.0;
        Run(sys, obs3, new List<RadarEntity> { own3, station }, ref time3, 0.5f, 3.0);
        Assert.Contains(obs3.Rwr, b => b.State == RwrState.Illuminated || b.State == RwrState.Detected);
    }

    [Fact]
    public void Rwr_MergesCloseBearings_AndCapsBursts()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var entities = new List<RadarEntity> { own };
        for (int i = 0; i < 12; i++)
        {
            // Sources around the observer (sphere mode so they illuminate regardless of heading).
            float angle = i * 30f * MathF.PI / 180f;
            float dist = 3_000f;
            entities.Add(Ship("e" + i, 1, MathF.Cos(angle) * dist, MathF.Sin(angle) * dist, 1, RadarMode.Sphere, 0f, 0.8f));
        }
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.5f, 12.0);
        // Sphere clarity 0.4: white after 5 s; all sources visible, capped at MaxRwrBursts.
        Assert.True(obs.Rwr.Count <= t.MaxRwrBursts);
        Assert.True(obs.Rwr.Count > 0);
    }

    [Fact]
    public void PlayerLocks_OneBlockOneLock_TimeAndBreak()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var e1 = Ship("e1", 1, 10_000f, 0f, 0, signal: 0.8f);
        var e2 = Ship("e2", 1, 11_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, e1, e2 };
        double time = 0.0;
        // 017: lock is allowed from classification (TrackSeconds + ClassifySeconds = 12 s); the
        // TrackSeconds + LockStartDelaySeconds (10 s) gate is already satisfied by then.
        Run(sys, obs, entities, ref time, 0.1f, 12.5);
        Assert.Equal(ContactState.Tracked, obs.Contacts["e1"].State);
        Assert.True(obs.Contacts["e1"].Classified);
        Assert.True(sys.TryTogglePlayerLock(obs, "e1", out string reason1));
        Assert.Equal("locking", reason1);
        Assert.False(sys.TryTogglePlayerLock(obs, "e2", out string reason2));
        Assert.Equal("no_slot", reason2);
        float progressAtStart = obs.Locks[0].Progress;
        Run(sys, obs, entities, ref time, 0.1f, 0.5);
        Assert.True(obs.Locks[0].Progress > progressAtStart, "progress=" + obs.Locks[0].Progress);
        Run(sys, obs, entities, ref time, 0.1f, 6.2);
        Assert.True(obs.Locks[0].Locked);
        // Target leaves cone -> lock decays and drops.
        e1.Position = new WorldVector2(-10_000f, 0f);
        Run(sys, obs, entities, ref time, 0.2f, 4.0);
        Assert.Empty(obs.Locks);
        // Release path.
        e1.Position = new WorldVector2(10_000f, 0f);
        Run(sys, obs, entities, ref time, 0.1f, 1.0);
        Assert.True(sys.TryTogglePlayerLock(obs, "e1", out _));
        Assert.True(sys.TryTogglePlayerLock(obs, "e1", out string rel));
        Assert.Equal("released", rel);
    }

    [Fact]
    public void View_Projection_Labels_Card_Alpha_AndThresholds()
    {
        var t = new RadarTuning();
        var c = new RadarContact
        {
            TargetKey = "t",
            State = ContactState.Tracked,
            Identity = RadarIdentity.Enemy,
            BearingDegrees = 0f,
            RangeMeters = 15_000f,
            SpeedMetersPerSecond = 450f,
            Progress = t.TrackSeconds,
            Quality = 1f,
            Revealed = true,
            Classified = false
        };
        (float x, float y) = RadarView.PanelPosition(c, 30_000f, 100f, 100f, 60f, 0f);
        Assert.Equal(130f, x, 1);
        Assert.Equal(100f, y, 1);
        Assert.Equal("25 km", RadarView.FormatDistance(25_000f, "km"));
        Assert.Equal("4.5 km", RadarView.FormatDistance(4_500f, "km"));
        Assert.Equal("450 m/s", RadarView.FormatSpeed(450.4f, "m/s"));
        Assert.Equal("450 м/с", RadarView.FormatSpeed(450.4f, "м/с"));
        Assert.True(RadarView.ContactAlpha(c, t) > 0.8f);
        c.State = ContactState.BearingOnly;
        c.Progress = 1f;
        Assert.True(RadarView.ContactAlpha(c, t) <= t.BearingLineAlpha + 1e-4f);
        Assert.False(RadarView.LabelsVisible(60_000f, 30_000f, t));
        Assert.True(RadarView.LabelsVisible(67_000f, 30_000f, t));
        Assert.True(RadarView.LabelsVisible(t.MaxViewWidthMeters, 90_000f, t));
        Assert.Equal("GlobalWar/Radar/TitleUnknown", RadarView.CardTitleKey(c));
        c.Classified = true;
        c.Kind = RadarTargetKind.Fleet;
        Assert.Equal("GlobalWar/Radar/TitleFleet", RadarView.CardTitleKey(c));
        c.Identity = RadarIdentity.Ally;
        c.IsAllyCheck();
    }

    [Fact]
    public void View_BeamCrossed_HandlesWrap()
    {
        Assert.True(RadarSystem.BeamCrossed(350f, 5f, 0f));
        Assert.True(RadarSystem.BeamCrossed(350f, 5f, 355f));
        Assert.False(RadarSystem.BeamCrossed(10f, 20f, 5f));
        Assert.True(RadarSystem.BeamCrossed(10f, 20f, 15f));
    }

    [Fact]
    public void Step_MissingTarget_RemovesContactImmediately()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        var enemy = Ship("e", 1, 10_000f, 0f, 1, RadarMode.Cone, 0f, 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, enemy };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 9.0);
        Assert.True(obs.Contacts.ContainsKey("e"));
        entities.Remove(enemy);
        Run(sys, obs, entities, ref time, 0.1f, 0.3);
        Assert.False(obs.Contacts.ContainsKey("e"));
    }

    [Fact]
    public void Step_Wreck_UpdatesKindIdentity_NoLockNoRwr()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var enemy = Ship("e", 1, 10_000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, enemy };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 14.0);
        Assert.True(obs.Contacts.TryGetValue("e", out RadarContact? c));
        Assert.True(c!.Classified);
        Assert.Equal(RadarIdentity.Enemy, c.Identity);
        // The ship is destroyed/reduced to junk: same entity key becomes a Wreck.
        enemy.Kind = RadarTargetKind.Wreck;
        enemy.FactionId = -1;
        enemy.RadarBlocks = 0;
        enemy.Active = false;
        enemy.Name = "";
        enemy.ClassName = "Wreck";
        Run(sys, obs, entities, ref time, 0.1f, 0.3);
        Assert.Equal(RadarTargetKind.Wreck, c.Kind);
        Assert.Equal(RadarIdentity.Neutral, c.Identity);
        Assert.Equal("Wreck", c.ClassLabel);
        Assert.False(sys.TryTogglePlayerLock(obs, "e", out string reason));
        Assert.Equal("not_tracked_enemy", reason);
        Assert.DoesNotContain(obs.Rwr, b => b.SourceKey == "e");
        Assert.Equal("GlobalWar/Radar/TitleWreck", RadarView.CardTitleKey(c));
    }

    [Fact]
    public void Step_NewContact_WithLargeDt_SetsDetectedImmediately()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var enemy = Ship("e", 1, 10_000f, 0f, 1, RadarMode.Cone, 0f, 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, enemy };
        sys.Step(obs, new RadarStepContext { Time = 0.1, Dt = 3.0f, Entities = entities, Tuning = sys.Tuning });
        Assert.True(obs.Contacts.TryGetValue("e", out RadarContact? c));
        Assert.True(c!.Detected);
    }

    [Fact]
    public void Step_StaleEnemyTracks_PrunedWhenEnemyLeaves()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var enemy = Ship("er", 1, 9_000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, enemy };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 4.0);
        Assert.True(obs.EnemyTracks.ContainsKey("er|own"));
        entities.Remove(enemy);
        Run(sys, obs, entities, ref time, 0.1f, 0.2);
        Assert.False(obs.EnemyTracks.ContainsKey("er|own"));
        Assert.Empty(obs.EnemyTracks);
    }

    [Fact]
    public void Step_Migration_UpdatesIdentityAndLabelsBeforeClassification()
    {
        // 018 (F35): the 017 model is preserved through migration: an unclassified contact stays
        // Unknown with no name/class/counters; labels appear only after ClassifySeconds.
        var t = new RadarTuning { SphereClarity = 1f };
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        var far = Ship("fleet:1", 1, 10_000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f, kind: RadarTargetKind.Fleet, recordKey: "r1", name: "Old Fleet");
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, far };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.5f, 2.0);
        Assert.True(obs.Contacts.ContainsKey("fleet:1"));
        var ship = Ship("ship:77", 2, 10_000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f, kind: RadarTargetKind.Ship, recordKey: "r1", name: "New Ship");
        entities.Remove(far);
        entities.Add(ship);
        Run(sys, obs, entities, ref time, 0.1f, 0.2);
        Assert.False(obs.Contacts.ContainsKey("fleet:1"));
        Assert.True(obs.Contacts.TryGetValue("ship:77", out RadarContact? moved));
        Assert.Equal(RadarTargetKind.Ship, moved!.Kind);
        Assert.False(moved.Classified);
        Assert.Equal(RadarIdentity.Unknown, moved.Identity);
        Assert.Equal("", moved.Name);
        Assert.Equal("", moved.ClassLabel);
        Run(sys, obs, entities, ref time, 0.5f, 13.0);
        Assert.True(moved.Classified);
        Assert.Equal(RadarGeometry.IdentityFor(0, 2), moved.Identity);
        Assert.Equal("New Ship", moved.Name);
        Assert.True(obs.Contacts.ContainsKey("ship:77"));
    }

    [Fact]
    public void Wreck_WithActiveFalse_KeepsSignalAndPassiveObserverStillReceivesRwr()
    {
        var t = new RadarTuning();
        var wreck = Ship("w", -1, 20_000f, 0f, 0, RadarMode.Sphere, 0f, 0.45f, active: false, kind: RadarTargetKind.Wreck);
        float wreckSig = RadarGeometry.EffectiveSignal(wreck, t);
        Assert.Equal(0.45f, wreckSig, 3);
        var passive = Ship("p", 1, 20_000f, 0f, 0, RadarMode.Sphere, 0f, 0.45f, active: false);
        Assert.Equal(0.225f, RadarGeometry.EffectiveSignal(passive, t), 3);

        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var ownCabinPassive = Ship("own", 0, 0f, 0f, 0, RadarMode.Cone, 0f, 0.57f, active: false, own: true);
        var enemy = Ship("er", 1, 4_000f, 0f, 1, RadarMode.Sphere, 0f, 0.8f);
        obs.BestShipKey = ownCabinPassive.Key;
        var entities = new List<RadarEntity> { ownCabinPassive, enemy };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.5f, 12.0);
        Assert.Contains(obs.Rwr, b => b.State == RwrState.Illuminated || b.State == RwrState.Detected || b.State == RwrState.Locking || b.State == RwrState.Locked);
    }

    [Fact]
    public void Cabin_PassiveDisablesCabinCircle()
    {
        var sys = new RadarSystem(new RadarTuning());
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 0, RadarMode.Cone, 0f, 0.57f, own: true);
        var enemy = Ship("e", 1, 4_000f, 0f, 0, signal: 0.57f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, enemy };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.5f, 3.0);
        Assert.True(obs.Contacts.ContainsKey("e"));
        own.Active = false;
        Run(sys, obs, entities, ref time, 0.5f, 20.0);
        Assert.False(obs.Contacts.ContainsKey("e"));
    }

    [Fact]
    public void View_ContactWorldPosition_DeadReckonBlendAndEdgeCases()
    {
        var t = new RadarTuning();
        var c = new RadarContact
        {
            HasSnapshotPosition = true,
            SnapshotWorldX = 1000f,
            SnapshotWorldY = 2000f,
            SnapshotVelocityX = 100f,
            SnapshotVelocityY = -50f,
            SnapshotTime = 10f,
            PrevSnapshotWorldX = 1000f,
            PrevSnapshotWorldY = 2000f,
            PrevSnapshotVelocityX = 100f,
            PrevSnapshotVelocityY = -50f,
            PrevSnapshotTime = 10f
        };
        Assert.True(RadarView.ContactWorldPosition(c, 10.0, t, out float x, out float y));
        Assert.Equal(1000f, x, 1);
        Assert.Equal(2000f, y, 1);
        Assert.True(RadarView.ContactWorldPosition(c, 12.0, t, out x, out y));
        Assert.Equal(1200f, x, 1);
        Assert.Equal(1900f, y, 1);
        Assert.True(RadarView.ContactWorldPosition(c, 5.0, t, out x, out y));
        Assert.Equal(1000f, x, 1);
        Assert.True(RadarView.ContactWorldPosition(c, double.NaN, t, out x, out y));
        Assert.Equal(1000f, x, 1);
        // Between two snapshots the marker blends smoothly from the old path to the new one.
        c.PrevSnapshotWorldX = 0f;
        c.PrevSnapshotWorldY = 0f;
        c.PrevSnapshotVelocityX = 0f;
        c.PrevSnapshotVelocityY = 0f;
        c.PrevSnapshotTime = 0f;
        c.SnapshotWorldX = 1000f;
        c.SnapshotWorldY = 0f;
        c.SnapshotVelocityX = 0f;
        c.SnapshotVelocityY = 0f;
        c.SnapshotTime = 10f;
        Assert.True(RadarView.ContactWorldPosition(c, 10.0, t, out x, out _));
        Assert.Equal(0f, x, 1);
        Assert.True(RadarView.ContactWorldPosition(c, 10.4, t, out x, out _));
        Assert.Equal(500f, x, 1);
        Assert.True(RadarView.ContactWorldPosition(c, 10.8, t, out x, out _));
        Assert.Equal(1000f, x, 1);
        // No snapshot yet -> false.
        var untracked = new RadarContact();
        Assert.False(RadarView.ContactWorldPosition(untracked, 1.0, t, out _, out _));
    }

    [Fact]
    public void Tuning_DefaultsValid_InvalidRejected()
    {
        var t = new RadarTuning();
        Assert.Empty(t.Validate());
        var bad = new RadarTuning { TrackSeconds = 1f, DetectSeconds = 2f };
        Assert.NotEmpty(bad.Validate());
        var bad2 = new RadarTuning { SweepSecondsPer90 = 0f };
        Assert.NotEmpty(bad2.Validate());
        var bad3 = new RadarTuning { OverlayPanStartWidths = 0.8f, OverlayPanEndWidths = 0.5f };
        Assert.NotEmpty(bad3.Validate());
        var bad4 = new RadarTuning { OverlayPanStartWidths = -0.1f };
        Assert.NotEmpty(bad4.Validate());
        var bad5 = new RadarTuning { OverlayPanStartWidths = 1.0f, OverlayPanEndWidths = 1.5f };
        Assert.NotEmpty(bad5.Validate());
        var bad6 = new RadarTuning { OverlayPanEndWidths = 2.5f };
        Assert.NotEmpty(bad6.Validate());
        var bad7 = new RadarTuning { SnapshotBlendSeconds = -0.1f };
        Assert.NotEmpty(bad7.Validate());
        var bad8 = new RadarTuning { DeadReckonMaxSeconds = 0f };
        Assert.NotEmpty(bad8.Validate());
        var bad9 = new RadarTuning { RwrMinAlpha = 0.1f };
        Assert.NotEmpty(bad9.Validate());
        var bad9b = new RadarTuning { RwrMinAlpha = float.NaN };
        Assert.NotEmpty(bad9b.Validate());
        var bad9c = new RadarTuning { RwrMinAlpha = 1.2f };
        Assert.NotEmpty(bad9c.Validate());
        var ok9 = new RadarTuning { RwrMinAlpha = 0.45f };
        Assert.Empty(ok9.Validate());
        var ok9b = new RadarTuning { RwrMinAlpha = 0.2f };
        Assert.Empty(ok9b.Validate());
        var ok9c = new RadarTuning { RwrMinAlpha = 1.0f };
        Assert.Empty(ok9c.Validate());
        // 007e noise/label fields validate.
        Assert.NotEmpty(new RadarTuning { CloseRangeNoiseFreeMeters = -1f }.Validate());
        Assert.NotEmpty(new RadarTuning { CloseRangeNoiseFreeMeters = 5_000f, FullNoiseRangeMeters = 4_000f }.Validate());
        Assert.NotEmpty(new RadarTuning { StationarySpeedThresholdMps = -0.1f }.Validate());
        Assert.NotEmpty(new RadarTuning { RwrArcFullRangeMeters = 0f }.Validate());
        Assert.NotEmpty(new RadarTuning { RwrMergeRangeMeters = -1f }.Validate());
        Assert.NotEmpty(new RadarTuning { HideContactRangeMeters = -1f }.Validate());
        Assert.NotEmpty(new RadarTuning { SpeedLabelMinMps = -1f }.Validate());
    }

    [Fact]
    public void Snapshot_CloseRange_HasNoPositionOrSpeedNoise()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        // Stationary target at 0.5 km and a moving target at 0.5 km: exact bearing/range/speed.
        var stopped = Ship("stopped", 1, 500f, 0f, 0, signal: 0.8f);
        var moving = Ship("moving", 1, 0f, 500f, 0, signal: 0.8f, vx: 100f, vy: 0f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, stopped, moving };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.25f, 30.0);
        Assert.True(obs.Contacts.TryGetValue("stopped", out RadarContact? s));
        Assert.True(s!.Revealed);
        Assert.Equal(0f, s.SnapshotBearingErrorDeg);
        Assert.Equal(0f, s.SnapshotRangeErrorMeters);
        Assert.Equal(0f, s.SnapshotSpeedError);
        Assert.Equal(500f, s.RangeMeters, 1);
        Assert.Equal(0f, s.SpeedMetersPerSecond, 2);
        Assert.Equal(500f, s.SnapshotWorldX, 1);
        Assert.Equal(0f, s.SnapshotWorldY, 1);
        Assert.True(obs.Contacts.TryGetValue("moving", out RadarContact? m));
        Assert.True(m!.Revealed);
        Assert.Equal(0f, m.SnapshotBearingErrorDeg);
        Assert.Equal(0f, m.SnapshotRangeErrorMeters);
        Assert.Equal(0f, m.SnapshotSpeedError);
        Assert.Equal(500f, m.RangeMeters, 1);
        Assert.Equal(100f, m.SpeedMetersPerSecond, 1);
        Assert.Equal(0f, m.SnapshotWorldX, 1);
        Assert.Equal(500f, m.SnapshotWorldY, 1);
    }

    [Fact]
    public void Snapshot_FullNoiseFromFullRange_AndScaledInBetween()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 2, RadarMode.Cone, 0f, 0.57f, own: true);
        var near = Ship("near", 1, 2_000f, 0f, 0, signal: 0.8f, vx: 200f);
        var far = Ship("far", 1, 30_000f, 0f, 0, signal: 0.8f, vx: 200f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, near, far };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.25f, 30.0);
        Assert.True(obs.Contacts.TryGetValue("near", out RadarContact? n));
        Assert.True(n!.Revealed);
        Assert.Equal(0f, n.SnapshotBearingErrorDeg);
        Assert.Equal(0f, n.SnapshotRangeErrorMeters);
        Assert.Equal(200f, n.SpeedMetersPerSecond, 1);
        Assert.True(obs.Contacts.TryGetValue("far", out RadarContact? f));
        Assert.True(f!.Revealed);
        // At >= FullNoiseRangeMeters the noise is the pre-007e full noise (no flat +5 m/s anymore).
        Assert.True(f.SnapshotRangeErrorMeters > 0f);
        Assert.True(f.SpeedMetersPerSecond > 0f);
        Assert.True(f.SnapshotSpeedError <= 200f * 0.25f + 0.01f, "speedErr=" + f.SnapshotSpeedError);
    }

    [Fact]
    public void Snapshot_StationaryTarget_StaysFixed_AndMovingToStopDoesNotJump()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 4, RadarMode.Cone, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 15_000f, 0f, 0, signal: 0.8f, vx: 150f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 20.0);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        Assert.True(c!.Revealed);
        Assert.True(c.SnapshotRangeErrorMeters > 0f, "far moving target still has noise");
        int idxBefore = c.SnapshotIndex;

        // The target stops: until the next beam crossing the contact is still dead-reckoned by its last
        // snapshot velocity (150 m/s = 15 m per 0.1 s step, no jump), then the snapshot freezes the marker
        // at that point and later snapshots keep it fixed.
        target.Velocity = new WorldVector2(0f, 0f);
        float prevX = 0f, prevY = 0f;
        bool havePrev = false;
        float frozenX = 0f, frozenY = 0f;
        bool snapshottedAfterStop = false;
        int stationarySnapshots = 0;
        for (int i = 0; i < 400; i++)
        {
            time += 0.1;
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = sys.Tuning });
            Assert.True(RadarView.ContactWorldPosition(c, time, t, out float x, out float y));
            if (havePrev)
            {
                // 017: dead reckoning uses the filtered velocity, bounded by MaxSpeedErrorFraction (25%):
                // 150 m/s * 1.25 * 0.1 s = 18.75 m per step until the next snapshot freezes the point.
                float maxStep = 150f * (1f + t.MaxSpeedErrorFraction) * 0.1f + 0.01f;
                Assert.True(MathF.Abs(x - prevX) <= maxStep && MathF.Abs(y - prevY) <= 0.01f, $"marker jumped at t={time:0.0}: ({prevX:0.00},{prevY:0.00}) -> ({x:0.00},{y:0.00})");
            }
            if (snapshottedAfterStop)
            {
                Assert.Equal(frozenX, x, 2);
                Assert.Equal(frozenY, y, 2);
            }
            if (!snapshottedAfterStop && c.SnapshotIndex > idxBefore)
            {
                snapshottedAfterStop = true;
                frozenX = x;
                frozenY = y;
                stationarySnapshots++;
            }
            else if (snapshottedAfterStop && c.SnapshotIndex > idxBefore + stationarySnapshots)
            {
                stationarySnapshots++;
            }
            prevX = x;
            prevY = y;
            havePrev = true;
        }
        Assert.True(snapshottedAfterStop);
        Assert.True(stationarySnapshots >= 2, "expected at least two stationary snapshots, got " + stationarySnapshots);
        Assert.Equal(frozenX, prevX, 2);
        Assert.Equal(frozenY, prevY, 2);
        Assert.Equal(0f, c.SpeedMetersPerSecond, 2);
        Assert.Equal(0f, c.SnapshotBearingErrorDeg);
        Assert.Equal(0f, c.SnapshotRangeErrorMeters);
        Assert.Equal(0f, c.SnapshotSpeedError);
    }

    [Fact]
    public void UpdateRwr_TrackProgressIsCapped_AndRwrDecaysAfterIlluminationEnds()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 0, signal: 0.57f, own: true);
        // Enemy 2 blocks faces the own ship (heading PI from (4000,0) points to (0,0)).
        var enemy = Ship("e", 1, 4_000f, 0f, 2, RadarMode.Cone, MathF.PI, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, enemy };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.25f, 600.0);
        Assert.NotEmpty(obs.Rwr);
        Assert.True(obs.EnemyTracks.Count > 0);
        foreach (EnemyTrackEntry e in obs.EnemyTracks.Values)
        {
            Assert.True(e.TrackProgress <= t.TrackSeconds + t.LockStartDelaySeconds + 0.01f, "track=" + e.TrackProgress);
        }
        RadarRwrBurst burst = obs.Rwr[0];
        Assert.Equal(4_000f, burst.SourceRangeMeters, 1);
        Assert.InRange(burst.Progress, 0f, 1f);

        // Enemy turns away: no illumination. RWR must fade within the capped decay time, not minutes.
        enemy.HeadingRadians = 0f;
        Run(sys, obs, entities, ref time, 0.25f, t.TrackSeconds + t.LockStartDelaySeconds + 2f);
        Assert.Empty(obs.Rwr);
    }

    [Fact]
    public void UpdateRwr_DifferentSourceRanges_SameBearingAndState_DoNotMerge()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        // Large own signal so the 45 km enemy radar detects it at 40 km (range * signal).
        var own = Ship("own", 0, 0f, 0f, 0, signal: 1.4f, own: true);
        var near = Ship("e-near", 1, 3_000f, 0f, 2, RadarMode.Cone, MathF.PI, signal: 0.8f);
        var far = Ship("e-far", 1, 40_000f, 0f, 2, RadarMode.Cone, MathF.PI, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, near, far };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.25f, 4.0);
        Assert.Equal(2, obs.Rwr.Count);
        Assert.NotEqual(obs.Rwr[0].SourceRangeMeters, obs.Rwr[1].SourceRangeMeters, 0);
    }

    [Fact]
    public void Sweep_ConeAndHemisphereBounceBetweenWalls_SphereRotates()
    {
        var t = new RadarTuning();
        // Cone (half 45): sweeps 60 deg/s from the left wall to the right wall and back.
        Assert.Equal(-45f, RadarSystem.SweepOffsetDegrees(0.0, t, 45f), 3);
        Assert.Equal(0f, RadarSystem.SweepOffsetDegrees(0.75, t, 45f), 3);
        Assert.Equal(30f, RadarSystem.SweepOffsetDegrees(1.25, t, 45f), 3);
        Assert.Equal(45f, RadarSystem.SweepOffsetDegrees(1.5, t, 45f), 3);
        Assert.Equal(30f, RadarSystem.SweepOffsetDegrees(1.75, t, 45f), 3);
        Assert.Equal(0f, RadarSystem.SweepOffsetDegrees(2.25, t, 45f), 3);
        Assert.Equal(-45f, RadarSystem.SweepOffsetDegrees(3.0, t, 45f), 3);
        // Hemisphere (half 90): 3 s to the wall, 6 s full cycle.
        Assert.Equal(-90f, RadarSystem.SweepOffsetDegrees(0.0, t, 90f), 3);
        Assert.Equal(0f, RadarSystem.SweepOffsetDegrees(1.5, t, 90f), 3);
        Assert.Equal(90f, RadarSystem.SweepOffsetDegrees(3.0, t, 90f), 3);
        Assert.Equal(-90f, RadarSystem.SweepOffsetDegrees(6.0, t, 90f), 3);
        // World bearing for heading 90 deg: the cone beam stays within [45, 135].
        float heading90 = 90f * MathF.PI / 180f;
        Assert.Equal(45f, RadarSystem.SweepDegreesFor(heading90, RadarMode.Cone, 0.0, t), 3);
        Assert.Equal(90f, RadarSystem.SweepDegreesFor(heading90, RadarMode.Cone, 0.75, t), 3);
        Assert.Equal(135f, RadarSystem.SweepDegreesFor(heading90, RadarMode.Cone, 1.5, t), 3);
        // Sphere keeps the 360 degree circular sweep.
        Assert.Equal(90f, RadarSystem.SweepDegreesFor(0f, RadarMode.Sphere, 1.5, t), 3);

        // Crossing: offset 0 is crossed forward at 0.75 s and backward at 2.25 s.
        Assert.False(RadarSystem.SectorBeamCrossed(0.0, 0.5, 0f, t, 45f));
        Assert.True(RadarSystem.SectorBeamCrossed(0.70, 0.80, 0f, t, 45f));
        Assert.False(RadarSystem.SectorBeamCrossed(1.0, 1.4, 0f, t, 45f));
        Assert.True(RadarSystem.SectorBeamCrossed(2.20, 2.30, 0f, t, 45f));
        // Near the right wall (offset 44): forward at ~1.483 s, back at ~1.517 s; a step spanning the bounce hits it.
        Assert.True(RadarSystem.SectorBeamCrossed(1.49, 1.52, 44f, t, 45f));
        // Outside the sector never crosses.
        Assert.False(RadarSystem.SectorBeamCrossed(0.0, 3.0, 60f, t, 45f));
        Assert.False(RadarSystem.SectorBeamCrossed(1.0, 1.0, 0f, t, 45f));
    }

    [Fact]
    public void Step_ConeBounce_RefreshesSnapshotsTwicePerCycle()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 10_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 4.0);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        Assert.True(c!.Revealed);
        // Crossings at offset 0: forward 0.75 s, back 2.25 s, forward 3.75 s (after DetectSeconds 2 s
        // the first eligible ones are 2.25 s and 3.75 s): at least two snapshots in 4 s.
        Assert.True(c.SnapshotIndex >= 2, "snapshots=" + c.SnapshotIndex);
    }

    [Fact]
    public void Snapshot_StationaryTarget_ApproachedToCloseRange_BecomesExact()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 4, RadarMode.Cone, 0f, 0.57f, own: true);
        var target = Ship("t", 1, 15_000f, 0f, 0, signal: 0.8f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        // 017: Tracked at 8 s and the first snapshot is taken right at promotion: noisy at 15 km.
        Run(sys, obs, entities, ref time, 0.1f, 8.1);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        Assert.True(c!.Revealed);
        Assert.True(c.SnapshotRangeErrorMeters > 0f, "far first snapshot has noise");
        Assert.True(MathF.Abs(c.SnapshotWorldX - 15_000f) > 1f || MathF.Abs(c.SnapshotWorldY) > 1f, "far noisy point differs from the true one");
        // 20 more seconds of stationary snapshots keep the same frozen (noisy) point.
        Run(sys, obs, entities, ref time, 0.1f, 20.0);
        Assert.Equal(0f, c.SnapshotRangeErrorMeters);

        // Own ship approaches to 0.5 km: the frozen far noisy point must be replaced by the exact point.
        own.Position = new WorldVector2(14_500f, 0f);
        Run(sys, obs, entities, ref time, 0.1f, 6.0);
        Assert.Equal(0f, c.SnapshotBearingErrorDeg);
        Assert.Equal(0f, c.SnapshotRangeErrorMeters);
        Assert.Equal(0f, c.SnapshotSpeedError);
        Assert.Equal(500f, c.RangeMeters, 1);
        Assert.Equal(15_000f, c.SnapshotWorldX, 1);
        Assert.Equal(0f, c.SnapshotWorldY, 1);
        Assert.Equal(0f, c.SpeedMetersPerSecond, 2);
    }

    [Fact]
    public void Snapshot_MidRange_NoiseScaledBySmoothstep()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        // At 7 km noiseScale = smoothstep((7000-2000)/(12000-2000)) = smoothstep(0.5) = 0.5.
        var target = Ship("t", 1, 7_000f, 0f, 0, signal: 0.8f, vx: 10f);
        obs.BestShipKey = own.Key;
        var entities = new List<RadarEntity> { own, target };
        double time = 0.0;
        // 017: Tracked at 8 s, the first snapshot lands on the next beam crossing (8.25 s).
        Run(sys, obs, entities, ref time, 0.1f, 9.0);
        Assert.True(obs.Contacts.TryGetValue("t", out RadarContact? c));
        Assert.True(c!.Revealed);
        // Half of the full noise: bearing 2 deg * 0.5 = max 1 deg, range 10% * 0.5 = 350 m, speed 25% * 0.5 = 1.25 m/s.
        Assert.True(c.SnapshotBearingErrorDeg > 0f && c.SnapshotBearingErrorDeg <= 1.01f, "bearingErr=" + c.SnapshotBearingErrorDeg);
        Assert.True(c.SnapshotRangeErrorMeters > 0f && c.SnapshotRangeErrorMeters <= 351f, "rangeErr=" + c.SnapshotRangeErrorMeters);
        Assert.True(c.SnapshotSpeedError <= 1.3f, "speedErr=" + c.SnapshotSpeedError);
        Assert.InRange(c.SpeedMetersPerSecond, 8.5f, 11.5f);
    }

    [Fact]
    public void View_FovFade_RwrArcFactor_HideNearContact_ShowSpeedLabel()
    {
        var t = new RadarTuning();
        Assert.Equal(0f, RadarView.FovFade(3_000f, t));
        Assert.Equal(0.5f, RadarView.FovFade(21_000f, t), 3);
        Assert.Equal(1f, RadarView.FovFade(40_000f, t));
        Assert.Equal(0f, RadarView.FovFade(float.NaN, t));
        Assert.Equal(0f, RadarView.FovFade(float.PositiveInfinity, t));
        Assert.Equal(0f, RadarView.FovFade(0f, t));

        Assert.Equal(0.35f, RadarView.RwrArcFactor(0f, t.RwrArcFullRangeMeters), 3);
        Assert.Equal(0.35f, RadarView.RwrArcFactor(float.NaN, t.RwrArcFullRangeMeters), 3);
        Assert.Equal(1f, RadarView.RwrArcFactor(60_000f, t.RwrArcFullRangeMeters), 3);
        Assert.Equal(1f, RadarView.RwrArcFactor(500_000f, t.RwrArcFullRangeMeters), 3);
        // Invalid full range falls back to 1, so a positive range saturates at the far end (factor 1).
        Assert.Equal(1f, RadarView.RwrArcFactor(1_000f, 0f), 3);
        float f10 = RadarView.RwrArcFactor(10_000f, t.RwrArcFullRangeMeters);
        float f40 = RadarView.RwrArcFactor(40_000f, t.RwrArcFullRangeMeters);
        Assert.True(f10 > 0.35f && f40 > f10 && f40 < 1f, $"f10={f10} f40={f40}");

        Assert.True(RadarView.IsHiddenNearContact(true, 700f, t));
        Assert.False(RadarView.IsHiddenNearContact(true, 750f, t));
        Assert.False(RadarView.IsHiddenNearContact(true, 800f, t));
        Assert.False(RadarView.IsHiddenNearContact(false, 0f, t));
        Assert.True(RadarView.IsHiddenNearContact(true, 0f, t));

        Assert.False(RadarView.ShowSpeedLabel(9.9f, t));
        Assert.True(RadarView.ShowSpeedLabel(10f, t));
        Assert.True(RadarView.ShowSpeedLabel(10.1f, t));
        Assert.False(RadarView.ShowSpeedLabel(float.NaN, t));
        Assert.Equal("450 м/с", RadarView.FormatSpeed(450.4f, "м/с"));
    }

    [Fact]
    public void Step_Migration_RecordsTargetChosenByCore_EvenWithSiblingShips()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var record = Ship("fleet:7", 1, 10_000f, 0f, 0, kind: RadarTargetKind.Fleet, recordKey: "fleet:7", signal: 1.4f);
        var entities = new List<RadarEntity> { own, record };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 12.0);
        Assert.True(obs.Contacts.ContainsKey("fleet:7"));

        // Two real ships share the fleet RecordKey; Core migrates to the first matching entity
        // and records it in obs.Migrations so the runtime remap does not guess by dictionary order.
        var shipB = Ship("ship:b", 1, 10_400f, 0f, 0, kind: RadarTargetKind.Ship, recordKey: "fleet:7", signal: 1.4f);
        var shipA = Ship("ship:a", 1, 10_100f, 0f, 0, kind: RadarTargetKind.Ship, recordKey: "fleet:7", signal: 1.4f);
        entities.Clear();
        entities.Add(own);
        entities.Add(shipB);
        entities.Add(shipA);
        time += 0.1;
        sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = sys.Tuning });
        Assert.False(obs.Contacts.ContainsKey("fleet:7"));
        Assert.Equal("ship:b", obs.Migrations["fleet:7"]);
        Assert.True(obs.Contacts.ContainsKey("ship:b"));
        // Migrations are per-step: the next step starts with an empty map.
        time += 0.1;
        sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = sys.Tuning });
        Assert.Empty(obs.Migrations);
    }

    [Fact]
    public void Step_ShipDeathWithSiblingSameRecordKey_DoesNotMigrateContact()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Cone, 0f, 0.57f, own: true);
        var shipA = Ship("ship:a", 1, 10_000f, 0f, 0, kind: RadarTargetKind.Ship, recordKey: "fleet:7", signal: 1.4f);
        var entities = new List<RadarEntity> { own, shipA };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 12.0);
        Assert.True(obs.Contacts.ContainsKey("ship:a"));
        Assert.True(obs.Contacts["ship:a"].Progress >= 10f);

        // ship:a dies; its fleet sibling ship:b appears at the same place with the same RecordKey.
        // A real-ship contact must never inherit the sibling's contact (no ghost, no migration).
        var shipB = Ship("ship:b", 1, 10_300f, 0f, 0, kind: RadarTargetKind.Ship, recordKey: "fleet:7", signal: 1.4f);
        entities.Remove(shipA);
        entities.Add(shipB);
        time += 0.1;
        sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = sys.Tuning });
        Assert.False(obs.Contacts.ContainsKey("ship:a"));
        Assert.False(obs.Migrations.ContainsKey("ship:a"));
        if (obs.Contacts.TryGetValue("ship:b", out RadarContact? fresh))
        {
            Assert.True(fresh.Progress < 2f, "progress=" + fresh.Progress);
            Assert.Equal(RadarTargetKind.Ship, fresh.Kind);
        }
    }

    [Fact]
    public void Step_MaxSignal4_DetectsLongRange_AndNebulaQueriedOncePerEntity()
    {
        // H4-M1: grid search radius must cover RangeMeters * MaxSignal (configurable 1..4).
        var t = new RadarTuning { MaxSignal = 4f };
        Assert.Empty(t.Validate());
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var own = Ship("own", 0, 0f, 0f, 2, RadarMode.Cone, 0f, 0.57f, own: true);
        var hugeFar = Ship("huge", 1, 170_000f, 0f, 0, signal: 4f);
        var smallFar = Ship("small", 1, 100_000f, 0f, 0, signal: 1f);
        var nearby = Ship("near", 1, 20_000f, 0f, 0, signal: 1f);
        RadarProfile sp = RadarGeometry.Profile(own, t);
        Assert.Equal(45_000f, sp.RangeMeters, 1);
        Assert.Equal(180_000f, RadarGeometry.DetectionRange(own, hugeFar, sp, false, t), 1);
        Assert.Equal(45_000f, RadarGeometry.DetectionRange(own, smallFar, sp, false, t), 1);
        var entities = new List<RadarEntity> { own, hugeFar, smallFar, nearby };
        int nebulaCalls = 0;
        double time = 0.0;
        for (int i = 0; i < 30; i++)
        {
            time += 0.1;
            int before = nebulaCalls;
            sys.Step(obs, new RadarStepContext
            {
                Time = time,
                Dt = 0.1f,
                Entities = entities,
                InNebula = p => { nebulaCalls++; return false; },
                Tuning = t
            });
            Assert.Equal(entities.Count, nebulaCalls - before);
        }
        Assert.True(obs.Contacts.ContainsKey("huge"));
        Assert.True(obs.Contacts.ContainsKey("near"));
        Assert.False(obs.Contacts.ContainsKey("small"));
    }

    [Fact]
    public void Step_SpatialGrid_MultiCell_ContactsRwr_AndDynamicHostilityEquivalence()
    {
        var t = new RadarTuning { MaxSignal = 4f };

        List<RadarEntity> Build(float ox, float oy) => new List<RadarEntity>
        {
            Ship("own", 0, ox, oy, 2, RadarMode.Sphere, 0f, 0.57f, own: true),
            // Enemy emitter (2 blocks, sphere 31.5 km; vs own signal 0.57 = 17.955 km) in a cell to the upper-left.
            Ship("er", 1, ox - 12_000f, oy - 8_000f, 2, RadarMode.Sphere, MathF.PI, 0.8f),
            // Quiet hostile in a negative-coordinate cell, 21.2 km from own (inside 31.5 * 0.8 = 25.2 km).
            Ship("neg", 1, ox - 15_000f, oy - 15_000f, 0, RadarMode.Sphere, 0f, 0.8f),
            // Signal 4 target at 67 km: only detected because MaxSignal = 4 (31.5 * 4 = 126 km).
            Ship("huge", 1, ox + 50_000f, oy + 45_000f, 0, signal: 4f),
            // Signal 0.8 target at 100 km: inside the grid query radius but outside 25.2 km detection.
            Ship("far", 1, ox + 100_000f, oy, 0, signal: 0.8f)
        };

        const float Ox = -250_000f;
        const float Oy = -250_000f;
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own" };
        var entities = Build(Ox, Oy);
        double time = 0.0;
        // 017: Sphere clarity 0.4: Tracked at 20 s, Classified at 12/0.4 = 30 s.
        for (int i = 0; i < 330; i++)
        {
            time += 0.1;
            sys.Step(obs, new RadarStepContext { Time = time, Dt = 0.1f, Entities = entities, Tuning = t });
        }
        Assert.True(obs.Contacts.ContainsKey("er"));
        Assert.True(obs.Contacts.ContainsKey("neg"));
        Assert.True(obs.Contacts.ContainsKey("huge"));
        Assert.False(obs.Contacts.ContainsKey("far"));
        Assert.Equal(RadarIdentity.Enemy, obs.Contacts["er"].Identity);
        Assert.Contains(obs.Rwr, b => b.SourceKey == "er" && (b.State == RwrState.Illuminated || b.State == RwrState.Detected || b.State == RwrState.Locking || b.State == RwrState.Locked));
        Assert.DoesNotContain(obs.Rwr, b => b.SourceKey == "neg");
        Assert.True(obs.EnemyTracks.ContainsKey("er|own"));

        // Dynamic hostility (capitulation): the same grid/geometry stays silent in RWR and classifies as Neutral.
        var sysPeace = new RadarSystem(t);
        var peace = new RadarObserver { Key = "p2", FactionId = 0, BestShipKey = "own" };
        var peaceEntities = Build(Ox, Oy);
        double peaceTime = 0.0;
        for (int i = 0; i < 330; i++)
        {
            peaceTime += 0.1;
            sysPeace.Step(peace, new RadarStepContext
            {
                Time = peaceTime,
                Dt = 0.1f,
                Entities = peaceEntities,
                IsHostile = (a, b) => false,
                Tuning = t
            });
        }
        Assert.True(peace.Contacts.TryGetValue("er", out RadarContact? erPeace));
        Assert.Equal(RadarIdentity.Neutral, erPeace!.Identity);
        Assert.Empty(peace.EnemyTracks);
        Assert.Empty(peace.Rwr);
    }

    [Fact]
    public void Step_RwrTrackKeys_FollowBestShipKeyChange()
    {
        var t = new RadarTuning();
        var sys = new RadarSystem(t);
        var obs = new RadarObserver { Key = "p", FactionId = 0, BestShipKey = "own2" };
        var own = Ship("own", 0, 0f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        var own2 = Ship("own2", 0, 20_000f, 0f, 1, RadarMode.Sphere, 0f, 0.57f, own: true);
        var enemy = Ship("er", 1, 20_000f, 5_000f, 1, RadarMode.Sphere, MathF.PI, 0.8f);
        var entities = new List<RadarEntity> { own, own2, enemy };
        double time = 0.0;
        Run(sys, obs, entities, ref time, 0.1f, 5.0);
        Assert.True(obs.EnemyTracks.ContainsKey("er|own2"));
        // Best ship switches (e.g. the closer ship is destroyed): track keys follow the new best key.
        obs.BestShipKey = "own";
        Run(sys, obs, entities, ref time, 0.1f, 0.2);
        Assert.False(obs.EnemyTracks.ContainsKey("er|own2"));
        Assert.True(obs.EnemyTracks.ContainsKey("er|own"));
    }

    [Fact]
    public void ScanBudget_PriorityImmediate_AndRoundRobinBudget()
    {
        // New key (no cache) scans immediately.
        var fresh = new RadarScanBudget.Request(0, isOwn: false, isBest: false, cachedEmitter: false, hasCache: false, invalidated: false, partChanged: false, ageSeconds: 0f);
        Assert.True(RadarScanBudget.IsPriority(fresh));
        Assert.True(RadarScanBudget.ShouldScanImmediate(fresh));
        Assert.False(RadarScanBudget.IsFallbackDue(fresh));

        // Cached non-emitter of another faction: not due before the 5 s fallback TTL.
        var cachedQuiet = new RadarScanBudget.Request(1, false, false, false, true, false, false, 1f);
        Assert.False(RadarScanBudget.IsPriority(cachedQuiet));
        Assert.False(RadarScanBudget.ShouldScanImmediate(cachedQuiet));
        Assert.False(RadarScanBudget.IsFallbackDue(cachedQuiet));
        var longQuiet = new RadarScanBudget.Request(1, false, false, false, true, false, false, 5.5f);
        Assert.True(RadarScanBudget.IsFallbackDue(longQuiet));
        Assert.False(RadarScanBudget.ShouldScanImmediate(longQuiet));

        // Own, best, emitter, damage-invalidated and part-changed ships bypass the budget once their 2 s TTL elapsed.
        Assert.Equal(2f, RadarScanBudget.PriorityTtlSeconds);
        Assert.True(RadarScanBudget.ShouldScanImmediate(new RadarScanBudget.Request(2, true, false, false, true, false, false, 2.1f)));
        Assert.True(RadarScanBudget.ShouldScanImmediate(new RadarScanBudget.Request(3, false, true, false, true, false, false, 2.1f)));
        Assert.True(RadarScanBudget.ShouldScanImmediate(new RadarScanBudget.Request(4, false, false, true, true, false, false, 2.1f)));
        Assert.True(RadarScanBudget.ShouldScanImmediate(new RadarScanBudget.Request(5, false, false, false, true, true, false, 0.01f)));
        Assert.True(RadarScanBudget.ShouldScanImmediate(new RadarScanBudget.Request(6, false, false, false, true, false, true, 0.01f)));
        Assert.False(RadarScanBudget.ShouldScanImmediate(new RadarScanBudget.Request(2, true, false, false, true, false, false, 0.6f)));
        Assert.False(RadarScanBudget.ShouldScanImmediate(new RadarScanBudget.Request(3, false, true, false, true, false, false, 1.9f)));

        // Round-robin: 10 due ships, at most 4 scans per step, every ship refreshed within 3 steps.
        var seen = new HashSet<int>();
        var selected = new List<int>();
        int cursor = 0;
        var counts = new List<int>();
        for (int step = 0; step < 3; step++)
        {
            var requests = new List<RadarScanBudget.Request>();
            for (int i = 0; i < 10; i++)
            {
                requests.Add(new RadarScanBudget.Request(i, false, false, false, true, false, false, seen.Contains(i) ? 0.1f : 6f));
            }
            int count = RadarScanBudget.SelectFallback(requests, ref cursor, RadarScanBudget.MaxFallbackScansPerStep, selected);
            counts.Add(count);
            Assert.True(count <= RadarScanBudget.MaxFallbackScansPerStep);
            foreach (int index in selected)
            {
                Assert.True(seen.Add(index), "ship scanned twice in 3 steps: " + index);
            }
        }
        Assert.Equal(new[] { 4, 4, 2 }, counts);
        Assert.Equal(10, seen.Count);

        // Priority and not-yet-due requests are never taken by the fallback selector.
        var mixed = new List<RadarScanBudget.Request>
        {
            new RadarScanBudget.Request(0, false, false, false, true, false, false, 1f),
            new RadarScanBudget.Request(1, true, false, false, true, false, false, 9f),
            new RadarScanBudget.Request(2, false, false, false, true, false, false, 9f)
        };
        cursor = 0;
        Assert.Equal(1, RadarScanBudget.SelectFallback(mixed, ref cursor, 4, selected));
        Assert.Single(selected);
        Assert.Equal(2, selected[0]);
    }

    [Fact]
    public void FactionMapping_LocalShipUsesObserverFaction_AndPlayerIndexesMapToFactions()
    {
        // I3-minor: local player ship follows the observer faction (world.PlayerFactionId, 0 or 1).
        Assert.Equal(StrategyFactions.CoalitionA, RadarFactionMapping.FactionForShip(isWreck: false, isLocalPlayerShip: true, playerIndex: 0, observerFactionId: StrategyFactions.CoalitionA));
        Assert.Equal(StrategyFactions.CoalitionB, RadarFactionMapping.FactionForShip(isWreck: false, isLocalPlayerShip: true, playerIndex: 0, observerFactionId: StrategyFactions.CoalitionB));
        Assert.Equal(StrategyFactions.Neutral, RadarFactionMapping.FactionForShip(isWreck: true, isLocalPlayerShip: true, playerIndex: 0, observerFactionId: StrategyFactions.CoalitionB));
        Assert.Equal(StrategyFactions.CoalitionA, RadarFactionMapping.FactionForShip(false, false, StrategyFactions.ImperiumCivilian, StrategyFactions.CoalitionA));
        Assert.Equal(StrategyFactions.CoalitionB, RadarFactionMapping.ForPlayerIndex(StrategyFactions.CabalMilitary));
        Assert.Equal(StrategyFactions.Pirates, RadarFactionMapping.ForPlayerIndex(StrategyFactions.Barbarian));
        Assert.Equal(StrategyFactions.Traders, RadarFactionMapping.ForPlayerIndex(StrategyFactions.MonolithCivilian));
        Assert.Equal(StrategyFactions.Traders, RadarFactionMapping.ForPlayerIndex(GlobalWar.Core.Factions.FactionModel.MonolithMilitary));
        Assert.Equal(StrategyFactions.MiningCompanies, RadarFactionMapping.ForPlayerIndex(StrategyFactions.IoCivilian));
        Assert.Equal(StrategyFactions.Mercenaries, RadarFactionMapping.ForPlayerIndex(StrategyFactions.FringeCivilian));
        Assert.Equal(StrategyFactions.Neutral, RadarFactionMapping.ForPlayerIndex(999));
    }
}

internal static class RadarTestExtensions
{
    public static void IsAllyCheck(this RadarContact c)
    {
        Assert.True(c.IsAlly);
        Assert.False(RadarView.IsVisibleOnPanel(c));
    }
}
