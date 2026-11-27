namespace ElexonConsole.Metrics;

/// <summary>One day's highest half-hour of transmission system demand.</summary>
public sealed record DayPeak(DateOnly Date, int Period, double Mw);

/// <summary>
/// Triad peak watch. The Triad charge year uses the three highest half-hourly transmission system demand peaks of the
/// winter (November to February), on three different days at least ten clear days apart. This class applies that rule
/// to Elexon's indicative operational peaks (one maximum per day) and asks whether a forecast half-hour would enter the
/// top three. It is an indication only, not the official Triad determination.
/// </summary>
public static class TriadWatch
{
    /// <summary>Whole days that must lie between two Triad days.</summary>
    public const int ClearDays = 10;
    /// <summary>A forecast within this fraction of the third-highest peak is flagged as close.</summary>
    public const double CloseFraction = 0.97;
    /// <summary>Derated margin (MW) at or below which a half-hour is treated as tight.</summary>
    public static double TightMarginMw { get; set; } = 3000;

    public static bool InSeason(DateOnly d) => d.Month is 11 or 12 or 1 or 2;

    public static List<DayPeak> Select(IEnumerable<DayPeak> peaks, int n = 3)
    {
        var chosen = new List<DayPeak>();
        foreach (var p in peaks.GroupBy(x => x.Date).Select(g => g.MaxBy(x => x.Mw)!).OrderByDescending(x => x.Mw))
        {
            if (chosen.All(c => Math.Abs(c.Date.DayNumber - p.Date.DayNumber) - 1 >= ClearDays)) chosen.Add(p);
            if (chosen.Count == n) break;
        }
        return chosen;
    }

    /// <summary>The third-highest Triad peak, or null while fewer than three are set.</summary>
    public static double? Threshold(IReadOnlyList<DayPeak> triads) => triads.Count >= 3 ? triads.Min(t => t.Mw) : null;

    public static bool WouldEnter(IEnumerable<DayPeak> known, DayPeak candidate)
    {
        var all = known.Where(k => k.Date != candidate.Date).ToList();
        var same = known.Where(k => k.Date == candidate.Date).Select(k => k.Mw).DefaultIfEmpty(double.MinValue).Max();
        all.Add(candidate with { Mw = Math.Max(candidate.Mw, same) });
        return Select(all).Any(t => t.Date == candidate.Date && t.Mw >= candidate.Mw);
    }

    public enum Level { None, Close, Likely }

    /// <summary>Likely: the half-hour would enter the top three. Close: within <see cref="CloseFraction"/> of the third. Tight margin raises Close to Likely.</summary>
    public static Level Flag(IEnumerable<DayPeak> known, IReadOnlyList<DayPeak> triads, DayPeak candidate, double? marginMw)
    {
        if (!InSeason(candidate.Date)) return Level.None;
        if (WouldEnter(known, candidate)) return Level.Likely;
        var th = Threshold(triads);
        if (th != null && candidate.Mw >= CloseFraction * th.Value)
            return marginMw is { } m && m <= TightMarginMw ? Level.Likely : Level.Close;
        return Level.None;
    }
}
