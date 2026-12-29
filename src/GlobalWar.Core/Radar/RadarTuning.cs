using System;
using System.Collections.Generic;

namespace GlobalWar.Core.Radar;

/// <summary>
/// All radar/RWR tunables. Defaults marked * in specs/007-radar/plan.md; owner answers fix
/// the range table (1-30, 2-45, 3-55, 4-60), mode widths, sweep 1.5 s per 90 deg and fog cap 5/10 km.
/// </summary>
public sealed class RadarTuning
{
    public float ConeRangeFactor { get; set; } = 1.00f;
    public float HemisphereRangeFactor { get; set; } = 0.85f;
    public float SphereRangeFactor { get; set; } = 0.70f;
    public float ConeClarity { get; set; } = 1.00f;
    public float HemisphereClarity { get; set; } = 0.65f;
    public float SphereClarity { get; set; } = 0.40f;
    public float MinConeRangeMeters { get; set; } = 20_000f;
    public int StrongRadarBlocks { get; set; } = 3;

    public float CabinRangeMeters { get; set; } = 5_000f;
    public float CabinClarity { get; set; } = 0.50f;
    public float StationRangeMeters { get; set; } = 35_000f;
    public float TowerRangeMeters { get; set; } = 50_000f;

    public float NebulaRangeCapMeters { get; set; } = 5_000f;
    public float StrongNebulaRangeCapMeters { get; set; } = 10_000f;
    public float NebulaClarityFactor { get; set; } = 0.60f;

    public float SignalSmall { get; set; } = 0.57f;
    public float SignalMedium { get; set; } = 0.80f;
    public float SignalLarge { get; set; } = 1.00f;
    public float SignalTransport { get; set; } = 0.60f;
    public float SignalEscort { get; set; } = 0.80f;
    public float SignalMiner { get; set; } = 0.55f;
    public float SignalStation { get; set; } = 1.20f;
    public float SignalTower { get; set; } = 1.00f;
    public float RecordSignalBase { get; set; } = 0.80f;
    public float RecordSignalPerPower { get; set; } = 0.80f;
    public float RecordPowerForMaxSignal { get; set; } = 40f;
    public float MaxSignal { get; set; } = 1.60f;

    public float DetectSeconds { get; set; } = 2.0f;
    public float TrackSeconds { get; set; } = 8.0f;
    public float ClassifySeconds { get; set; } = 4.0f;
    public float DecaySeconds { get; set; } = 20.0f;

    public float SweepSecondsPer90 { get; set; } = 1.5f;
    public float BearingErrorDegrees { get; set; } = 2.0f;
    public float RangeErrorFraction { get; set; } = 0.10f;
    public float SpeedErrorFraction { get; set; } = 0.25f;
    /// <summary>017: noise amplitude multiplier grows with lower clarity: 1 + (1-clarity)*NoiseModeSlope, capped.</summary>
    public float NoiseModeSlope { get; set; } = 0.5f;
    public float NoiseModeScaleMax { get; set; } = 1.5f;
    /// <summary>017: per-snapshot exponential convergence factor toward the new noisy measurement.</summary>
    public float SnapshotFilterAlpha { get; set; } = 0.45f;
    /// <summary>017: locked targets get less snapshot noise: amplitude *= 1 - LockNoiseRelief*lockProgress.</summary>
    public float LockNoiseRelief { get; set; } = 0.7f;
    /// <summary>017: upper bound for the speed noise fraction (SpeedErrorFraction kept for older configs).</summary>
    public float MaxSpeedErrorFraction { get; set; } = 0.25f;
    /// <summary>Owner 27.12.2026 14:15: no position noise closer than this range (0.5 km must be exact).</summary>
    public float CloseRangeNoiseFreeMeters { get; set; } = 2_000f;
    /// <summary>Full bearing/range/speed noise from this range outward (smoothstep in between).</summary>
    public float FullNoiseRangeMeters { get; set; } = 12_000f;
    /// <summary>Targets slower than this are stationary: the snapshot keeps their estimated point fixed.</summary>
    public float StationarySpeedThresholdMps { get; set; } = 1.0f;

    public float LockSeconds { get; set; } = 6.0f;
    public float LockDecaySeconds { get; set; } = 3.0f;
    public float LockStartDelaySeconds { get; set; } = 2.0f;
    public float PassiveSignalFactor { get; set; } = 0.50f;

    public int MaxRwrBursts { get; set; } = 8;
    public float RwrMergeDegrees { get; set; } = 4.0f;

    public float OverlayAlpha { get; set; } = 0.20f;
    /// <summary>Owner correction 26.12.2026 23:50: radar overlay fades in only when the camera zooms out.</summary>
    public float OverlayFadeStartViewMeters { get; set; } = 12_000f;
    public float OverlayFadeEndViewMeters { get; set; } = 30_000f;
    /// <summary>Owner correction 27.12.2026: overlay stays visible when the camera is panned away from the own ship
    /// (e.g. zoomed at an enemy). Pan thresholds are fractions of the visible world width.</summary>
    public float OverlayPanStartWidths { get; set; } = 0.30f;
    public float OverlayPanEndWidths { get; set; } = 0.70f;
    public float BearingLineAlpha { get; set; } = 0.30f;
    /// <summary>Owner 27.12.2026 14:15: RWR more transparent (was 0.75).</summary>
    public float RwrMinAlpha { get; set; } = 0.45f;
    /// <summary>Fixed range scale for RWR arc distance from the ship (full arc at this emitter range).</summary>
    public float RwrArcFullRangeMeters { get; set; } = 60_000f;
    /// <summary>Two RWR bursts in the same bearing/state merge only when their source ranges are this close.</summary>
    public float RwrMergeRangeMeters { get; set; } = 2_000f;
    /// <summary>Owner 27.12.2026 14:15: contacts closer than this to the own ship are hidden.</summary>
    public float HideContactRangeMeters { get; set; } = 750f;
    /// <summary>Owner 27.12.2026 14:15: quick-info speed row is hidden below this speed.</summary>
    public float SpeedLabelMinMps { get; set; } = 10f;
    public float FalseContactChance { get; set; } = 0f;

    public float TickIntervalSeconds { get; set; } = 0.10f;
    /// <summary>Smooth blend from the previous snapshot path to the new one (seconds).</summary>
    public float SnapshotBlendSeconds { get; set; } = 0.8f;
    /// <summary>How long the contact marker keeps moving by its last snapshot velocity in space.</summary>
    public float DeadReckonMaxSeconds { get; set; } = 6.0f;
    public float LabelViewFactor { get; set; } = 2.2f;
    public float MaxViewWidthMeters { get; set; } = 96_000f;

    public string ModeHotkey { get; set; } = "O";
    public string PassiveHotkey { get; set; } = "Shift+O";
    /// <summary>017: toggle player lock on the selected contact. Y is free in vanilla SIM/GAME (L is MissionLog).</summary>
    public string LockHotkey { get; set; } = "Y";

    public float TotalSweepSeconds => SweepSecondsPer90 * 4f;

    public float RangeForBlocks(int blocks)
    {
        if (blocks <= 0) return CabinRangeMeters;
        if (blocks == 1) return 30_000f;
        if (blocks == 2) return 45_000f;
        if (blocks == 3) return 55_000f;
        if (blocks == 4) return 60_000f;
        return MathF.Min(90_000f, 60_000f + 3_000f * (blocks - 4));
    }

    public float RecordSignal(float power)
    {
        float t = Math.Clamp(power / RecordPowerForMaxSignal, 0f, 1f);
        return Math.Clamp(RecordSignalBase + RecordSignalPerPower * t, 0.01f, MaxSignal);
    }

    public List<string> Validate()
    {
        var errors = new List<string>();
        // 018 (F22): System.Text.Json parses 1e400 as +Infinity and in-memory NaN is possible too;
        // every float field must be finite or the radar gets infinite range / NaN bearings / Clone crashes.
        static bool Bad(float v) => !float.IsFinite(v);
        if (Bad(ConeRangeFactor) || Bad(HemisphereRangeFactor) || Bad(SphereRangeFactor) || ConeRangeFactor <= 0 || HemisphereRangeFactor <= 0 || SphereRangeFactor <= 0) errors.Add("Radar mode range factors must be finite and > 0");
        if (Bad(ConeClarity) || Bad(HemisphereClarity) || Bad(SphereClarity) || ConeClarity <= 0 || HemisphereClarity <= 0 || SphereClarity <= 0) errors.Add("Radar mode clarity factors must be finite and > 0");
        if (Bad(MinConeRangeMeters) || MinConeRangeMeters < 0) errors.Add("Radar.MinConeRangeMeters must be finite and >= 0");
        if (StrongRadarBlocks < 1) errors.Add("Radar.StrongRadarBlocks must be >= 1");
        if (Bad(CabinRangeMeters) || Bad(CabinClarity) || Bad(StationRangeMeters) || Bad(TowerRangeMeters) || CabinRangeMeters <= 0 || CabinClarity <= 0 || StationRangeMeters <= 0 || TowerRangeMeters <= 0) errors.Add("Radar platform ranges/clarity must be finite and > 0");
        if (Bad(NebulaRangeCapMeters) || Bad(StrongNebulaRangeCapMeters) || NebulaRangeCapMeters <= 0 || StrongNebulaRangeCapMeters < NebulaRangeCapMeters) errors.Add("Radar nebula range caps invalid");
        if (Bad(NebulaClarityFactor) || NebulaClarityFactor <= 0 || NebulaClarityFactor > 1) errors.Add("Radar.NebulaClarityFactor must be in (0, 1]");
        if (Bad(SignalSmall) || Bad(SignalMedium) || Bad(SignalLarge) || Bad(SignalTransport) || Bad(SignalEscort) || Bad(SignalMiner) || Bad(SignalStation) || Bad(SignalTower)
            || SignalSmall <= 0 || SignalMedium <= 0 || SignalLarge <= 0 || SignalTransport <= 0 || SignalEscort <= 0 || SignalMiner <= 0 || SignalStation <= 0 || SignalTower <= 0) errors.Add("Radar signal strengths must be finite and > 0");
        if (Bad(RecordSignalBase) || Bad(RecordSignalPerPower) || Bad(RecordPowerForMaxSignal) || RecordSignalBase <= 0 || RecordSignalPerPower < 0 || RecordPowerForMaxSignal <= 0) errors.Add("Radar record signal formula invalid");
        if (Bad(MaxSignal) || MaxSignal < 1 || MaxSignal > 4) errors.Add("Radar.MaxSignal must be in [1, 4]");
        if (Bad(DetectSeconds) || Bad(TrackSeconds) || Bad(ClassifySeconds) || Bad(DecaySeconds) || DetectSeconds <= 0 || TrackSeconds <= DetectSeconds || ClassifySeconds <= 0 || DecaySeconds <= 0) errors.Add("Radar contact timings invalid");
        if (Bad(SweepSecondsPer90) || SweepSecondsPer90 <= 0) errors.Add("Radar.SweepSecondsPer90 must be finite and > 0");
        if (Bad(BearingErrorDegrees) || Bad(RangeErrorFraction) || Bad(SpeedErrorFraction) || BearingErrorDegrees < 0 || RangeErrorFraction < 0 || SpeedErrorFraction < 0) errors.Add("Radar error values must be finite and >= 0");
        if (Bad(MaxSpeedErrorFraction) || MaxSpeedErrorFraction < 0) errors.Add("Radar.MaxSpeedErrorFraction must be >= 0");
        if (Bad(NoiseModeSlope) || NoiseModeSlope < 0) errors.Add("Radar.NoiseModeSlope must be >= 0");
        if (Bad(NoiseModeScaleMax) || NoiseModeScaleMax < 1f || NoiseModeScaleMax > 3f) errors.Add("Radar.NoiseModeScaleMax must be in [1, 3]");
        if (Bad(SnapshotFilterAlpha) || SnapshotFilterAlpha < 0f || SnapshotFilterAlpha > 1f) errors.Add("Radar.SnapshotFilterAlpha must be in [0, 1]");
        if (Bad(LockNoiseRelief) || LockNoiseRelief < 0f || LockNoiseRelief > 1f) errors.Add("Radar.LockNoiseRelief must be in [0, 1]");
        if (Bad(CloseRangeNoiseFreeMeters) || CloseRangeNoiseFreeMeters < 0) errors.Add("Radar.CloseRangeNoiseFreeMeters must be >= 0");
        if (Bad(FullNoiseRangeMeters) || FullNoiseRangeMeters <= CloseRangeNoiseFreeMeters) errors.Add("Radar.FullNoiseRangeMeters must be > CloseRangeNoiseFreeMeters");
        if (Bad(StationarySpeedThresholdMps) || StationarySpeedThresholdMps < 0) errors.Add("Radar.StationarySpeedThresholdMps must be >= 0");
        if (Bad(SnapshotBlendSeconds) || SnapshotBlendSeconds < 0) errors.Add("Radar.SnapshotBlendSeconds must be finite and >= 0");
        if (Bad(DeadReckonMaxSeconds) || DeadReckonMaxSeconds <= 0) errors.Add("Radar.DeadReckonMaxSeconds must be finite and > 0");
        if (Bad(LockSeconds) || Bad(LockDecaySeconds) || Bad(LockStartDelaySeconds) || LockSeconds <= 0 || LockDecaySeconds <= 0 || LockStartDelaySeconds < 0) errors.Add("Radar lock timings must be finite and > 0");
        if (Bad(PassiveSignalFactor) || PassiveSignalFactor <= 0 || PassiveSignalFactor > 1) errors.Add("Radar.PassiveSignalFactor must be in (0, 1]");
        if (MaxRwrBursts < 1) errors.Add("Radar.MaxRwrBursts must be >= 1");
        if (Bad(RwrMergeDegrees) || RwrMergeDegrees < 0) errors.Add("Radar.RwrMergeDegrees must be finite and >= 0");
        if (Bad(OverlayAlpha) || Bad(BearingLineAlpha) || OverlayAlpha < 0 || OverlayAlpha > 1 || BearingLineAlpha < 0 || BearingLineAlpha > 1) errors.Add("Radar line alphas must be finite and in [0, 1]");
        if (Bad(OverlayFadeStartViewMeters) || Bad(OverlayFadeEndViewMeters) || OverlayFadeStartViewMeters <= 0 || OverlayFadeEndViewMeters <= OverlayFadeStartViewMeters) errors.Add("Radar overlay fade view thresholds invalid");
        if (Bad(OverlayPanStartWidths) || Bad(OverlayPanEndWidths) || OverlayPanStartWidths < 0 || OverlayPanStartWidths >= 1f || OverlayPanEndWidths <= OverlayPanStartWidths || OverlayPanEndWidths > 2f) errors.Add("Radar overlay pan thresholds invalid");
        if (Bad(RwrMinAlpha) || RwrMinAlpha < 0.2f || RwrMinAlpha > 1f) errors.Add("Radar.RwrMinAlpha must be in [0.2, 1]");
        if (Bad(RwrArcFullRangeMeters) || RwrArcFullRangeMeters <= 0f) errors.Add("Radar.RwrArcFullRangeMeters must be > 0");
        if (Bad(RwrMergeRangeMeters) || RwrMergeRangeMeters < 0f) errors.Add("Radar.RwrMergeRangeMeters must be >= 0");
        if (Bad(HideContactRangeMeters) || HideContactRangeMeters < 0f) errors.Add("Radar.HideContactRangeMeters must be >= 0");
        if (Bad(SpeedLabelMinMps) || SpeedLabelMinMps < 0f) errors.Add("Radar.SpeedLabelMinMps must be >= 0");
        if (Bad(FalseContactChance) || FalseContactChance < 0f || FalseContactChance > 1f) errors.Add("Radar.FalseContactChance must be finite and in [0, 1]");
        if (Bad(TickIntervalSeconds) || TickIntervalSeconds <= 0) errors.Add("Radar.TickIntervalSeconds must be finite and > 0");
        if (Bad(LabelViewFactor) || LabelViewFactor <= 0) errors.Add("Radar.LabelViewFactor must be finite and > 0");
        if (Bad(MaxViewWidthMeters) || MaxViewWidthMeters <= 0) errors.Add("Radar.MaxViewWidthMeters must be finite and > 0");
        // 018 review: huge finite values (e.g. 1e35) pass IsFinite but overflow downstream range/geometry
        // math into Infinity (SpatialGrid.Query then returns empty and contacts silently disappear).
        const float MaxFactor = 100f;
        const float MaxRange = 1e7f;
        const float MaxSeconds = 1e5f;
        if (ConeRangeFactor > MaxFactor || HemisphereRangeFactor > MaxFactor || SphereRangeFactor > MaxFactor
            || ConeClarity > MaxFactor || HemisphereClarity > MaxFactor || SphereClarity > MaxFactor) errors.Add("Radar mode factors must be <= 100");
        if (MinConeRangeMeters > MaxRange || CabinRangeMeters > MaxRange || StationRangeMeters > MaxRange || TowerRangeMeters > MaxRange
            || NebulaRangeCapMeters > MaxRange || StrongNebulaRangeCapMeters > MaxRange || CabinClarity > MaxFactor) errors.Add("Radar ranges/clarity must be <= limits");
        if (SignalSmall > MaxFactor || SignalMedium > MaxFactor || SignalLarge > MaxFactor || SignalTransport > MaxFactor
            || SignalEscort > MaxFactor || SignalMiner > MaxFactor || SignalStation > MaxFactor || SignalTower > MaxFactor
            || RecordSignalBase > MaxFactor || RecordSignalPerPower > MaxFactor || RecordPowerForMaxSignal > MaxRange) errors.Add("Radar signals must be <= 100");
        if (DetectSeconds > MaxSeconds || TrackSeconds > MaxSeconds || ClassifySeconds > MaxSeconds || DecaySeconds > MaxSeconds
            || SweepSecondsPer90 > MaxSeconds || LockSeconds > MaxSeconds || LockDecaySeconds > MaxSeconds || LockStartDelaySeconds > MaxSeconds
            || SnapshotBlendSeconds > MaxSeconds || DeadReckonMaxSeconds > MaxSeconds || TickIntervalSeconds > MaxSeconds) errors.Add("Radar timings must be <= 1e5 s");
        if (BearingErrorDegrees > 360f || RangeErrorFraction > MaxFactor || SpeedErrorFraction > MaxFactor || MaxSpeedErrorFraction > MaxFactor
            || NoiseModeSlope > MaxFactor || CloseRangeNoiseFreeMeters > MaxRange || FullNoiseRangeMeters > MaxRange
            || StationarySpeedThresholdMps > MaxRange || RwrMergeDegrees > 360f) errors.Add("Radar error/spread values out of bounds");
        if (OverlayFadeStartViewMeters > MaxRange || OverlayFadeEndViewMeters > MaxRange || RwrArcFullRangeMeters > MaxRange
            || RwrMergeRangeMeters > MaxRange || HideContactRangeMeters > MaxRange || SpeedLabelMinMps > MaxRange
            || LabelViewFactor > MaxFactor || MaxViewWidthMeters > MaxRange) errors.Add("Radar distance/view values out of bounds");
        if (string.IsNullOrWhiteSpace(ModeHotkey)) errors.Add("Radar.ModeHotkey must not be empty");
        if (string.IsNullOrWhiteSpace(PassiveHotkey)) errors.Add("Radar.PassiveHotkey must not be empty");
        if (string.IsNullOrWhiteSpace(LockHotkey)) errors.Add("Radar.LockHotkey must not be empty");
        return errors;
    }
}
