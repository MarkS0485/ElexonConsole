using ElexonConsole.Elexon;

namespace ElexonConsole.Metrics;

public sealed record FreqStats(double Current, DateTime At, double Min, double Max, double Avg,
    double MaxRocof, DateTime MaxRocofAt, double MinRocof, DateTime MinRocofAt, TimeSpan Outside, TimeSpan Covered);

public static class FrequencyStats
{
    public const double BandLo = 49.8, BandHi = 50.2;

    public static FreqStats? Compute(IReadOnlyList<FreqPoint> pts)
    {
        if (pts.Count == 0) return null;
        double min = double.MaxValue, max = double.MinValue, sum = 0;
        double maxR = double.NegativeInfinity, minR = double.PositiveInfinity;
        DateTime maxRt = default, minRt = default;
        double outside = 0, covered = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            double f = pts[i].Frequency;
            min = Math.Min(min, f); max = Math.Max(max, f); sum += f;
            if (i == 0) continue;
            double dt = (pts[i].MeasurementTime - pts[i - 1].MeasurementTime).TotalSeconds;
            if (dt < 1 || dt > 60) continue; // RoCoF only across contiguous samples
            double r = (f - pts[i - 1].Frequency) / dt;
            if (r > maxR) { maxR = r; maxRt = pts[i].MeasurementTime; }
            if (r < minR) { minR = r; minRt = pts[i].MeasurementTime; }
            covered += dt;
            if (f < BandLo || f > BandHi) outside += dt;
        }
        var last = pts[^1];
        return new FreqStats(last.Frequency, last.MeasurementTime, min, max, sum / pts.Count,
            double.IsInfinity(maxR) ? 0 : maxR, maxRt, double.IsInfinity(minR) ? 0 : minR, minRt,
            TimeSpan.FromSeconds(outside), TimeSpan.FromSeconds(covered));
    }
}
