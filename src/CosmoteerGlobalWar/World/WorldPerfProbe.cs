using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Cosmoteer.Game;

namespace GlobalWar;

internal static class WorldPerfProbe
{
    private const double WarmupSeconds = 1.5;
    private const double MaxSampleSeconds = 12.0;
    private const int MaxFrames = 600;

    private sealed class Probe
    {
        public string Label = "startup";
        public float Radius;
        public Stopwatch Stopwatch = new Stopwatch();
        public bool Sampling;
        public double SampleStartMs;
        public double LastMs;
        public int Frames;
        public double FrameMsSum;
        public double FrameMsMax;
    }

    private static readonly List<Probe> Probes = new List<Probe>();

    public static void Cancel(string label)
    {
        for (int i = Probes.Count - 1; i >= 0; i--)
        {
            if (Probes[i].Label == label)
            {
                Probes.RemoveAt(i);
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

    public static void Begin(string label, float radiusMeters)
    {
        // A probe with the same label is stale (e.g. startup from a previous game, or map reopened
        // during an unfinished measurement): drop it and start a fresh measurement.
        Cancel(label);
        var probe = new Probe
        {
            Label = label,
            Radius = radiusMeters
        };
        probe.Stopwatch.Start();
        Probes.Add(probe);
    }

    public static void Tick(GameRoot? game)
    {
        for (int i = Probes.Count - 1; i >= 0; i--)
        {
            Probe probe = Probes[i];
            double now = probe.Stopwatch.Elapsed.TotalMilliseconds;
            if (!probe.Sampling)
            {
                if (now < WarmupSeconds * 1000.0)
                {
                    continue;
                }
                probe.Sampling = true;
                probe.SampleStartMs = now;
                probe.LastMs = now;
                probe.Frames = 0;
                probe.FrameMsSum = 0.0;
                probe.FrameMsMax = 0.0;
                continue;
            }
            double delta = now - probe.LastMs;
            probe.LastMs = now;
            if (probe.Frames > 0)
            {
                probe.FrameMsSum += delta;
                if (delta > probe.FrameMsMax) probe.FrameMsMax = delta;
            }
            probe.Frames++;
            double elapsedSeconds = (now - probe.SampleStartMs) / 1000.0;
            if (probe.Frames < MaxFrames && elapsedSeconds < MaxSampleSeconds)
            {
                continue;
            }
            int countedFrames = Math.Max(1, probe.Frames - 1);
            elapsedSeconds = Math.Max(0.001, elapsedSeconds);
            double avgFps = countedFrames / elapsedSeconds;
            double avgMs = probe.FrameMsSum / countedFrames;
            double minFps = probe.FrameMsMax > 0.0 ? 1000.0 / probe.FrameMsMax : 0.0;
            int ships = game?.Sim?.Ships.Count ?? -1;
            int doodads = game?.Sim?.Doodads.Count ?? -1;
            ModEntry.Log("WORLD perf label=" + probe.Label
                + " radius=" + probe.Radius.ToString("0", CultureInfo.InvariantCulture)
                + " fpsAvg=" + avgFps.ToString("0.0", CultureInfo.InvariantCulture)
                + " fpsMin=" + minFps.ToString("0.0", CultureInfo.InvariantCulture)
                + " frameMsAvg=" + avgMs.ToString("0.00", CultureInfo.InvariantCulture)
                + " frameMsMax=" + probe.FrameMsMax.ToString("0.00", CultureInfo.InvariantCulture)
                + " frames=" + countedFrames
                + " elapsedSec=" + elapsedSeconds.ToString("0.0", CultureInfo.InvariantCulture)
                + " ships=" + ships
                + " doodads=" + doodads);
            Probes.RemoveAt(i);
        }
    }
}
