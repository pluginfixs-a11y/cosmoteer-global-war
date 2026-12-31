using System;
using System.Collections.Generic;

namespace GlobalWar.Core.Strategy;

/// <summary>
/// 7.7 G2: frame-time statistics shared by the in-game perf probe and the strategy/radar tick
/// windows. p5 FPS = 1000 / p95(frameMs); non-finite or negative samples are ignored.
/// </summary>
public sealed class PerfMetrics
{
    public int Frames { get; init; }
    public double FpsAvg { get; init; }
    public double FpsMin { get; init; }
    public double FpsP5 { get; init; }
    public double FrameMsAvg { get; init; }
    public double FrameMsP95 { get; init; }
    public double FrameMsP99 { get; init; }
    public double FrameMsMax { get; init; }

    public static PerfMetrics Compute(IReadOnlyList<double> frameMs)
    {
        if (frameMs == null || frameMs.Count == 0)
        {
            return new PerfMetrics();
        }
        var sorted = new double[frameMs.Count];
        int count = 0;
        double sum = 0.0;
        double max = 0.0;
        for (int i = 0; i < frameMs.Count; i++)
        {
            double value = frameMs[i];
            if (!double.IsFinite(value) || value < 0.0)
            {
                continue;
            }
            sorted[count++] = value;
            sum += value;
            if (value > max)
            {
                max = value;
            }
        }
        if (count == 0)
        {
            return new PerfMetrics();
        }
        Array.Sort(sorted, 0, count);
        double avg = sum / count;
        double p95 = Percentile(sorted, count, 0.95);
        double p99 = Percentile(sorted, count, 0.99);
        return new PerfMetrics
        {
            Frames = count,
            FrameMsAvg = avg,
            FrameMsP95 = p95,
            FrameMsP99 = p99,
            FrameMsMax = max,
            FpsAvg = avg > 0.0 ? 1000.0 / avg : 0.0,
            FpsMin = max > 0.0 ? 1000.0 / max : 0.0,
            FpsP5 = p95 > 0.0 ? 1000.0 / p95 : 0.0
        };
    }

    private static double Percentile(double[] sorted, int count, double p)
    {
        if (count <= 0)
        {
            return 0.0;
        }
        if (count == 1)
        {
            return sorted[0];
        }
        double index = (count - 1) * p;
        int lo = (int)Math.Floor(index);
        int hi = (int)Math.Ceiling(index);
        if (lo == hi)
        {
            return sorted[lo];
        }
        double fraction = index - lo;
        return sorted[lo] + (sorted[hi] - sorted[lo]) * fraction;
    }
}
