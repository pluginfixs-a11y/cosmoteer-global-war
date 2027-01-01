using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Cosmoteer.Game;
using GlobalWar.Core.Strategy;

namespace GlobalWar;

/// <summary>
/// 7.7 G2 frame probe. Legacy Begin (startup/map/field): 1.5 s warmup, up to 12 s / 600 frames.
/// BeginLong: fixed timed window (normal/heavy/stasis100 scenes). BeginBattle: warmup 0, starts when
/// the real battle tracker has both sides materialized, ends on End(label, reason) not earlier than
/// minFrames, or by timeout (stuck battle). One probe at a time: battle/long supersede auto probes,
/// and auto probes are ignored while a battle/long probe is active.
/// </summary>
internal static class WorldPerfProbe
{
    private const double WarmupSeconds = 1.5;
    private const double MaxSampleSeconds = 12.0;
    private const int MaxFrames = 600;
    private const double SuspendDeltaMs = 2000.0;

    private enum ProbeMode
    {
        Auto = 0,
        Timed = 1,
        Battle = 2
    }

    private sealed class Probe
    {
        public string Label = "startup";
        public float Radius;
        public ProbeMode Mode = ProbeMode.Auto;
        public double WarmupSeconds = 1.5;
        public double MaxSampleSeconds = 12.0;
        public int MaxFrames = 600;
        public int MinFrames = 1;
        public double TimeoutSeconds;
        /// <summary>7.7-prep (02-B3): accounted clock for timeout (paused/suspended gaps frozen).</summary>
        public double TimeoutMs;
        public Stopwatch Stopwatch = new Stopwatch();
        public bool Sampling;
        public double SampleStartMs;
        public double LastMs;
        public int Frames;
        public double SampleMs;
        public int PausedFrames;
        public int Suspends;
        public bool EndRequested;
        public string EndReason = "";
        public double ClockScale = 1.0;
        public List<double> FrameDeltas = new List<double>();
        public int SlowFrames;
        public readonly List<double> SlowAt = new List<double>();
        public int LastShips = -1;
        public int LastDoodads = -1;
    }

    private static readonly List<Probe> Probes = new List<Probe>();
    private static readonly Dictionary<string, int> Completed = new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>7.7 G2 scenario hook: drop every active probe silently before a scene reset, so a
    /// probe armed against the pre-reset world can never end a freshly started scene.</summary>
    public static void ResetAll()
    {
        Probes.Clear();
    }

    public static void Cancel(string label)
    {
        for (int i = Probes.Count - 1; i >= 0; i--)
        {
            if (Probes[i].Label == label)
            {
                Probe probe = Probes[i];
                Probes.RemoveAt(i);
                FinishLog(probe, "cancelled");
            }
        }
    }

    public static bool IsActive(string label)
    {
        for (int i = 0; i < Probes.Count; i++)
        {
            if (Probes[i].Label == label)
            {
                return true;
            }
        }
        return false;
    }

    public static int CompletedCount(string label)
    {
        return Completed.TryGetValue(label, out int count) ? count : 0;
    }

    public static void End(string label, string reason)
    {
        for (int i = Probes.Count - 1; i >= 0; i--)
        {
            Probe probe = Probes[i];
            if (probe.Label != label)
            {
                continue;
            }
            if (probe.EndRequested)
            {
                return; // keep the first end reason (resolved/closed/timeout)
            }
            probe.EndRequested = true;
            probe.EndReason = reason ?? "";
            return;
        }
    }

    public static void Begin(string label, float radiusMeters)
    {
        // Auto probes must not overlap a G2 battle/timed measurement.
        if (IsStickyActive())
        {
            return;
        }
        // A probe with the same label is stale (e.g. startup from a previous game, or map reopened
        // during an unfinished measurement): drop it silently and start a fresh measurement.
        RemoveSilently(label);
        Start(label, radiusMeters, ProbeMode.Auto, WarmupSeconds, MaxSampleSeconds, MaxFrames, 1, 0.0);
    }

    public static void BeginLong(string label, float radiusMeters, double seconds, int minFrames = 1)
    {
        if (seconds <= 0.0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        SupersedeAll();
        Start(label, radiusMeters, ProbeMode.Timed, WarmupSeconds, seconds, 0, Math.Max(1, minFrames), seconds + 30.0);
    }

    public static void BeginBattle(string label, float radiusMeters, int minFrames = 120, double timeoutSeconds = 1200.0)
    {
        // 7.7-prep (02-B1): an incidental battle must not supersede an active timed/long measurement.
        if (IsOtherStickyActive(label))
        {
            return;
        }
        SupersedeAll();
        Start(label, radiusMeters, ProbeMode.Battle, 0.0, 0.0, 0, Math.Max(1, minFrames), timeoutSeconds);
    }

    private static void Start(string label, float radiusMeters, ProbeMode mode, double warmupSeconds, double maxSampleSeconds, int maxFrames, int minFrames, double timeoutSeconds)
    {
        var probe = new Probe
        {
            Label = label,
            Radius = radiusMeters,
            Mode = mode,
            WarmupSeconds = warmupSeconds,
            MaxSampleSeconds = maxSampleSeconds,
            MaxFrames = maxFrames,
            MinFrames = minFrames,
            TimeoutSeconds = timeoutSeconds
        };
        probe.Stopwatch.Start();
        Probes.Add(probe);
    }

    private static bool IsStickyActive()
    {
        for (int i = 0; i < Probes.Count; i++)
        {
            if (Probes[i].Mode != ProbeMode.Auto)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>7.7-prep (02-B1): true when a battle/long probe other than <paramref name="label"/> is active.</summary>
    public static bool IsOtherStickyActive(string label)
    {
        for (int i = 0; i < Probes.Count; i++)
        {
            if (Probes[i].Mode != ProbeMode.Auto && Probes[i].Label != label)
            {
                return true;
            }
        }
        return false;
    }

    private static void RemoveSilently(string label)
    {
        for (int i = Probes.Count - 1; i >= 0; i--)
        {
            if (Probes[i].Label == label)
            {
                Probes.RemoveAt(i);
            }
        }
    }

    private static void SupersedeAll()
    {
        for (int i = Probes.Count - 1; i >= 0; i--)
        {
            Probe probe = Probes[i];
            Probes.RemoveAt(i);
            if (probe.Frames > 0 || probe.Sampling)
            {
                FinishLog(probe, "superseded");
            }
        }
    }

    public static void Tick(GameRoot? game)
    {
        // 036 (iceman-p1 major): the probe is active only a few seconds per scenario; the idle
        // per-frame path must not read Sim.IsPaused/ClockScale/Ships/Doodads at all.
        if (Probes.Count == 0)
        {
            return;
        }
        bool paused = false;
        float clockScale = 1f;
        try
        {
            if (game?.Sim != null)
            {
                paused = game.Sim.IsPaused.Displayed;
                clockScale = game.Sim.ClockScale.Displayed;
            }
        }
        catch
        {
            paused = false;
        }
        int ships = -1;
        int doodads = -1;
        try
        {
            ships = game?.Sim?.Ships.Count ?? -1;
            doodads = game?.Sim?.Doodads.Count ?? -1;
        }
        catch
        {
            ships = -1;
            doodads = -1;
        }
        for (int i = Probes.Count - 1; i >= 0; i--)
        {
            Probe probe = Probes[i];
            probe.ClockScale = clockScale;
            probe.LastShips = ships;
            probe.LastDoodads = doodads;
            double now = probe.Stopwatch.Elapsed.TotalMilliseconds;
            if (!probe.Sampling)
            {
                if (now < probe.WarmupSeconds * 1000.0)
                {
                    continue;
                }
                probe.Sampling = true;
                // Review round 2 major: the timeout budget starts only when sampling starts, so a
                // paused/warmup wait before sampling never eats into the 1200 s battle timeout.
                probe.TimeoutMs = 0.0;
                probe.SampleStartMs = now;
                probe.LastMs = now;
                continue;
            }
            if (paused)
            {
                // Game paused: do not count the frozen interval as frames or timeout budget.
                probe.PausedFrames++;
                probe.LastMs = now;
                continue;
            }
            double delta = now - probe.LastMs;
            probe.LastMs = now;
            if (delta > SuspendDeltaMs)
            {
                // Window suspended/alt-tabbed: drop the gap instead of poisoning fpsMin/p5.
                probe.Suspends++;
            }
            else
            {
                probe.TimeoutMs += delta;
                probe.FrameDeltas.Add(delta);
                probe.SampleMs += delta;
                probe.Frames++;
                // 7.7 G2 diagnostics: frames below 30 FPS (delta > 33.34 ms) with their offset into
                // the sample window, so external hitches (scheduled tasks) can be told from gameplay.
                if (delta > 33.34)
                {
                    probe.SlowFrames++;
                    if (probe.SlowAt.Count < 12)
                    {
                        probe.SlowAt.Add((now - probe.SampleStartMs) / 1000.0);
                    }
                }
            }
            // Accounted sample time only: paused frames and >2 s suspends neither add frames nor
            // stretch the timed window (otherwise a pause would silently shorten fpsAvg's window).
            double elapsedSeconds = probe.SampleMs / 1000.0;
            string reason = "";
            bool finish = false;
            if (probe.Mode == ProbeMode.Battle)
            {
                if (probe.TimeoutSeconds > 0.0 && probe.TimeoutMs >= probe.TimeoutSeconds * 1000.0)
                {
                    reason = "timeout";
                    finish = true;
                }
                else if (probe.EndRequested && probe.Frames >= probe.MinFrames)
                {
                    reason = probe.EndReason.Length > 0 ? probe.EndReason : "ended";
                    finish = true;
                }
            }
            else if (probe.Mode == ProbeMode.Timed)
            {
                if ((elapsedSeconds >= probe.MaxSampleSeconds && probe.Frames >= probe.MinFrames)
                    || (probe.TimeoutSeconds > 0.0 && probe.TimeoutMs >= probe.TimeoutSeconds * 1000.0))
                {
                    reason = probe.TimeoutSeconds > 0.0 && probe.TimeoutMs >= probe.TimeoutSeconds * 1000.0 ? "timeout" : "auto";
                    finish = true;
                }
            }
            else
            {
                if (probe.Frames >= probe.MaxFrames || elapsedSeconds >= probe.MaxSampleSeconds)
                {
                    reason = "auto";
                    finish = true;
                }
            }
            if (!finish)
            {
                continue;
            }
            Probes.RemoveAt(i);
            FinishLog(probe, reason);
        }
    }

    private static void FinishLog(Probe probe, string reason)
    {
        PerfMetrics metrics = PerfMetrics.Compute(probe.FrameDeltas);
        // Accounted sample time only (paused frames and >2 s suspends are excluded; fpsAvg is
        // 1000 / avg(frameMs) over the same accounted frames).
        double elapsedSeconds = metrics.Frames > 0 ? Math.Max(0.001, metrics.FrameMsAvg * metrics.Frames / 1000.0) : 0.0;
        Completed[probe.Label] = CompletedCount(probe.Label) + 1;
        ModEntry.Log("WORLD perf label=" + probe.Label
            + " radius=" + probe.Radius.ToString("0", CultureInfo.InvariantCulture)
            + " fpsAvg=" + metrics.FpsAvg.ToString("0.0", CultureInfo.InvariantCulture)
            + " fpsMin=" + metrics.FpsMin.ToString("0.0", CultureInfo.InvariantCulture)
            + " fpsP5=" + metrics.FpsP5.ToString("0.0", CultureInfo.InvariantCulture)
            + " frameMsAvg=" + metrics.FrameMsAvg.ToString("0.00", CultureInfo.InvariantCulture)
            + " frameMsP95=" + metrics.FrameMsP95.ToString("0.00", CultureInfo.InvariantCulture)
            + " frameMsMax=" + metrics.FrameMsMax.ToString("0.00", CultureInfo.InvariantCulture)
            + " frames=" + metrics.Frames.ToString(CultureInfo.InvariantCulture)
            + " elapsedSec=" + elapsedSeconds.ToString("0.0", CultureInfo.InvariantCulture)
            + " ships=" + probe.LastShips.ToString(CultureInfo.InvariantCulture)
            + " doodads=" + probe.LastDoodads.ToString(CultureInfo.InvariantCulture)
            + " end=" + reason
            + " clockScale=" + probe.ClockScale.ToString("0.##", CultureInfo.InvariantCulture)
            + " suspends=" + probe.Suspends.ToString(CultureInfo.InvariantCulture)
            + " pausedFrames=" + probe.PausedFrames.ToString(CultureInfo.InvariantCulture)
            + " slowFrames=" + probe.SlowFrames.ToString(CultureInfo.InvariantCulture)
            + " slowAt=" + string.Join(",", probe.SlowAt.ConvertAll(t => t.ToString("0.0", CultureInfo.InvariantCulture))));
    }
}
