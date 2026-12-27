using System;
using System.Globalization;

namespace GlobalWar.Core.Radar;

/// <summary>Pure view helpers shared by the radar panel, tactical overlay and tests.</summary>
public static class RadarView
{
    /// <summary>Panel alpha/opacity for a contact (degradation fades contacts out, answer 18).</summary>
    public static float ContactAlpha(RadarContact contact, RadarTuning tuning)
    {
        if (contact == null) throw new ArgumentNullException(nameof(contact));
        if (contact.State == ContactState.Tracked)
        {
            return 0.55f + 0.45f * Math.Clamp(contact.Quality, 0f, 1f);
        }
        return tuning.BearingLineAlpha * Math.Clamp(contact.Progress / Math.Max(0.01f, tuning.DetectSeconds), 0.15f, 1f);
    }

    public static bool IsVisibleOnPanel(RadarContact contact)
    {
        return contact != null && contact.Detected && contact.Revealed && !contact.IsAlly;
    }

    /// <summary>Project a world bearing/range into panel circle coordinates (+X right, +Y down; nose up = -90).</summary>
    public static (float X, float Y) PanelPositionFromPolar(float bearingDegrees, float rangeMeters, float maxRangeMeters, float centerX, float centerY, float circleRadiusPx, float ownHeadingDegrees)
    {
        float bearing = RadarGeometry.NormalizeDegrees(bearingDegrees - ownHeadingDegrees);
        float radians = bearing * (MathF.PI / 180f);
        float range = maxRangeMeters > 0f ? Math.Clamp(rangeMeters / maxRangeMeters, 0f, 1f) : 1f;
        float x = centerX + MathF.Cos(radians) * range * circleRadiusPx;
        float y = centerY + MathF.Sin(radians) * range * circleRadiusPx;
        return (x, y);
    }

    /// <summary>Project a contact into panel circle coordinates using its snapshot polar values (no per-frame jitter).</summary>
    public static (float X, float Y) PanelPosition(RadarContact contact, float maxRangeMeters, float centerX, float centerY, float circleRadiusPx, RadarTuning tuning, double time, float ownHeadingDegrees = 0f)
    {
        if (contact == null) throw new ArgumentNullException(nameof(contact));
        return PanelPositionFromPolar(contact.BearingDegrees, contact.RangeMeters, maxRangeMeters, centerX, centerY, circleRadiusPx, ownHeadingDegrees);
    }

    /// <summary>
    /// World position of a tracked contact in meters: the noisy snapshot point dead-reckoned by the
    /// target velocity at snapshot time, smoothly blended from the previous snapshot path.
    /// Stays fixed in space (does not follow the observer); false when no snapshot exists yet.
    /// </summary>
    public static bool ContactWorldPosition(RadarContact contact, double time, RadarTuning tuning, out float x, out float y)
    {
        if (contact == null) throw new ArgumentNullException(nameof(contact));
        if (tuning == null) throw new ArgumentNullException(nameof(tuning));
        x = 0f;
        y = 0f;
        if (!contact.HasSnapshotPosition) return false;
        double t = double.IsNaN(time) || double.IsInfinity(time)
            ? contact.SnapshotTime
            : Math.Max(time, contact.SnapshotTime);
        double newAge = Math.Clamp(t - contact.SnapshotTime, 0.0, tuning.DeadReckonMaxSeconds);
        double nx = contact.SnapshotWorldX + contact.SnapshotVelocityX * newAge;
        double ny = contact.SnapshotWorldY + contact.SnapshotVelocityY * newAge;
        double prevTime = contact.PrevSnapshotTime;
        double oldAge = double.IsNaN(prevTime) || double.IsInfinity(prevTime)
            ? 0.0
            : Math.Clamp(t - prevTime, 0.0, tuning.DeadReckonMaxSeconds);
        double ox = contact.PrevSnapshotWorldX + contact.PrevSnapshotVelocityX * oldAge;
        double oy = contact.PrevSnapshotWorldY + contact.PrevSnapshotVelocityY * oldAge;
        double blend = tuning.SnapshotBlendSeconds;
        double u = blend <= 1e-4 ? 1.0 : Math.Clamp((t - contact.SnapshotTime) / blend, 0.0, 1.0);
        double s = u * u * (3.0 - 2.0 * u);
        x = (float)(ox + (nx - ox) * s);
        y = (float)(oy + (ny - oy) * s);
        return !(float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y));
    }

    public static string FormatDistance(float meters, string kmUnit = "km")
    {
        float km = meters / 1000f;
        string value = km >= 10f
            ? MathF.Round(km).ToString("0", CultureInfo.InvariantCulture)
            : km.ToString("0.#", CultureInfo.InvariantCulture);
        return value + " " + kmUnit;
    }

    public static string FormatSpeed(float metersPerSecond, string unit = "m/s")
    {
        float value = MathF.Round(MathF.Max(0f, metersPerSecond));
        return value.ToString("0", CultureInfo.InvariantCulture) + " " + unit;
    }

    public static bool LabelsVisible(float viewWidthMeters, float bestRangeMeters, RadarTuning tuning)
    {
        if (tuning == null) throw new ArgumentNullException(nameof(tuning));
        if (viewWidthMeters >= tuning.MaxViewWidthMeters * 0.98f)
        {
            return true;
        }
        return bestRangeMeters > 0f && viewWidthMeters >= tuning.LabelViewFactor * bestRangeMeters;
    }

    /// <summary>
    /// Overlay fade: hidden when the camera is zoomed in AND centered on the own ship; stays visible (panAway)
    /// when the camera is panned away from the own ship, e.g. zoomed at an enemy (owner correction 27.12.2026).
    /// </summary>
    public static float OverlayFade(float viewWidthMeters, float cameraToOwnShipMeters, RadarTuning tuning, out float panAway)
    {
        if (tuning == null) throw new ArgumentNullException(nameof(tuning));
        panAway = 0f;
        if (float.IsNaN(viewWidthMeters) || float.IsInfinity(viewWidthMeters) || viewWidthMeters <= 0f)
        {
            return 0f;
        }
        float viewSpan = MathF.Max(1f, tuning.OverlayFadeEndViewMeters - tuning.OverlayFadeStartViewMeters);
        float viewFade = Math.Clamp((viewWidthMeters - tuning.OverlayFadeStartViewMeters) / viewSpan, 0f, 1f);
        float cameraDistance = float.IsNaN(cameraToOwnShipMeters) || float.IsInfinity(cameraToOwnShipMeters)
            ? 0f
            : MathF.Max(0f, cameraToOwnShipMeters);
        float ratio = cameraDistance / MathF.Max(1f, viewWidthMeters);
        float panSpan = tuning.OverlayPanEndWidths - tuning.OverlayPanStartWidths;
        panAway = panSpan <= 1e-5f
            ? (ratio >= tuning.OverlayPanEndWidths ? 1f : 0f)
            : Math.Clamp((ratio - tuning.OverlayPanStartWidths) / panSpan, 0f, 1f);
        return MathF.Max(viewFade, panAway);
    }

    public static bool OverlayLabelsVisible(float viewWidthMeters, float bestRangeMeters, RadarTuning tuning, float panAway)
    {
        return panAway >= 0.5f || LabelsVisible(viewWidthMeters, bestRangeMeters, tuning);
    }

    public static string? CardTitleKey(RadarContact contact)
    {
        if (contact == null) return null;
        if (contact.Kind == RadarTargetKind.Wreck) return "GlobalWar/Radar/TitleWreck";
        if (!contact.Classified)
        {
            return "GlobalWar/Radar/TitleUnknown";
        }
        return contact.Kind switch
        {
            RadarTargetKind.Fleet => "GlobalWar/Radar/TitleFleet",
            RadarTargetKind.Convoy => "GlobalWar/Radar/TitleConvoy",
            RadarTargetKind.Station => "GlobalWar/Radar/TitleStation",
            RadarTargetKind.Tower => "GlobalWar/Radar/TitleTower",
            _ => string.IsNullOrEmpty(contact.Name) ? "GlobalWar/Radar/TitleUnknown" : contact.Name
        };
    }
}
