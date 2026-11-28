using System.Globalization;
using System.Text.Json;
using ElexonConsole.Metrics;
using ElexonConsole.UI;

namespace ElexonConsole.Insights;

/// <summary>The chart a generic page draws: nothing, a line or a step line over time (step for settlement-period data), or bars for a single time (or no
/// time) broken down by a categorical key.</summary>
public enum AutoChartKind { None, Line, Step, Bar, Stacked, Dots }

/// <summary>One drawn series. For a time chart X is minutes after <see cref="AutoChart.X0Utc"/>; for bars X is the bar's index. A stacked series is a band:
/// <see cref="Points"/> is its top edge and <see cref="Lower"/> its bottom edge (the series below it), at the same X values, on the positive stack; a series
/// with negative values also has a band on the negative stack below zero (<see cref="NegTop"/> / <see cref="NegLower"/>; zero height where the value is
/// positive), so a series that changes sign never cuts across the other bands.</summary>
public sealed record AutoSeries(string Name, IReadOnlyList<ChartPt> Points, IReadOnlyList<ChartPt>? Lower = null, IReadOnlyList<ChartPt>? NegTop = null, IReadOnlyList<ChartPt>? NegLower = null);

/// <summary>Chart data built from a response, toolkit-free so it is tested without a screen and built off the UI thread. <see cref="Reason"/> says why
/// there is no chart; <see cref="Note"/> says what was left out of the drawing (series beyond the cap, downsampling, duplicate times); the table always
/// has every row.</summary>
public sealed record AutoChart(
    AutoChartKind Kind, string? Reason, string? Value, string? Key, IReadOnlyList<string> NumericChoices, DateTime X0Utc, double X1, double HoldMinutes,
    IReadOnlyList<AutoSeries> Series, IReadOnlyList<string> BarLabels, IReadOnlyList<(double X, string Label)> Ticks, string Note, int RowsUsed, int PointsDrawn, int OtherKeys)
{
    /// <summary>Series drawn at most; the rest of a key's values are named in the note (one series per colour of the app's palette).</summary>
    public const int MaxSeries = 8;
    /// <summary>Bars drawn at most.</summary>
    public const int MaxBars = 24;
    /// <summary>Points drawn at most over all series; beyond it each series keeps the minimum and maximum of each bucket (peaks survive).</summary>
    public const int PointBudget = 4000;

    public static AutoChart None(string reason, IReadOnlyList<string>? numeric = null, string? value = null) =>
        new(AutoChartKind.None, reason, value, null, numeric ?? Array.Empty<string>(), default, 1, 0, Array.Empty<AutoSeries>(), Array.Empty<string>(), Array.Empty<(double, string)>(), "", 0, 0, 0);

    /// <summary>The column whose values are drawn one at a time (<see cref="ChartView.Select"/>), its values in the rows, and the one drawn; null when the
    /// chart draws every row.</summary>
    public string? Select { get; init; }
    public IReadOnlyList<string> SelectChoices { get; init; } = Array.Empty<string>();
    public string? Selected { get; init; }
    /// <summary>Reference lines of a curated chart (<see cref="ChartView.Refs"/>).</summary>
    public IReadOnlyList<ChartRef> Refs { get; init; } = Array.Empty<ChartRef>();

    /// <summary>Builds the chart for rows of a shape, plotting <paramref name="value"/> (or the shape's preferred numeric column).</summary>
    public static AutoChart Build(ResponseShape shape, IReadOnlyList<JsonElement> rows, string? value = null) => Build(shape, rows, value, null, null);

    /// <summary>Builds the chart as an operation's curation says (<see cref="ChartView"/>): the chart kind, the value and key columns, and for rows mixing
    /// quantities of different units the one value of the <see cref="ChartView.Select"/> column to draw (<paramref name="selected"/>, else the view's default,
    /// else the first). Only the drawing changes: the rows are never altered. A null or "auto" view with nothing set is the automatic chart.</summary>
    public static AutoChart Build(ResponseShape shape, IReadOnlyList<JsonElement> rows, string? value, ChartView? view, string? selected = null)
    {
        if (view is { Kind: "none" }) return None(view.Reason ?? "this endpoint's rows are not charted", shape.Numeric);
        if (rows.Count == 0) return None("no rows to chart", shape.Numeric);
        string? sel = null; IReadOnlyList<string> selChoices = Array.Empty<string>();
        if (view?.Select is { } selCol)
        {
            var vals = rows.Select(r => ResponseShape.Text(r, selCol)).Where(s => s != null).Select(s => s!).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();
            if (vals.Count > 0)
            {
                sel = selected != null && vals.Contains(selected) ? selected : view.SelectDefault != null && vals.Contains(view.SelectDefault) ? view.SelectDefault : vals[0];
                selChoices = vals; var keep = sel;
                rows = rows.Where(r => ResponseShape.Text(r, selCol) == keep).ToList();
            }
        }
        var c = Core(shape, rows, value ?? view?.Value, view);
        if (sel != null) c = c with { Note = $"{view!.Select} {sel} ({selChoices.Count} in the rows; pick one above)" + (c.Note.Length > 0 ? "  ·  " + c.Note : ""), Select = view.Select, SelectChoices = selChoices, Selected = sel };
        if (view?.Note is { } vn && c.Kind != AutoChartKind.None) c = c with { Note = c.Note + "  ·  " + vn };
        if (view?.Refs is { Count: > 0 } refs && c.Kind is AutoChartKind.Line or AutoChartKind.Step or AutoChartKind.Dots) c = c with { Refs = refs };
        return c;
    }

    static AutoChart Core(ResponseShape shape, IReadOnlyList<JsonElement> rows, string? value, ChartView? view)
    {
        if (rows.Count == 0) return None("no rows to chart", shape.Numeric);
        if (shape.NoChartReason is { } why) return None(why, shape.Numeric);
        var choices = shape.Numeric;
        value = value != null && choices.Contains(value) ? value : view?.Value != null && choices.Contains(view.Value) ? view.Value : shape.DefaultNumeric!;
        string kind = view?.Kind ?? "auto";
        // the key: the curation's (when some row has it; "none" for no key), else the first key column (in priority order) with at least two values in the rows
        string? key = null;
        if (view?.Key is { } vk)
        {
            if (vk != "none" && rows.Any(r => ResponseShape.Text(r, vk) != null)) key = vk;
        }
        else
            foreach (var k in shape.Keys)
            {
                var counts = new HashSet<string>(StringComparer.Ordinal);
                foreach (var r in rows) { var s = ResponseShape.Text(r, k); if (s != null) counts.Add(s); if (counts.Count >= 2) break; }
                if (counts.Count >= 2) { key = k; break; }
            }
        // rows with a value (and a time, on a time axis)
        bool latest = shape.Time?.Column != "publishTime" && shape.Columns.Any(c => c.Name == "publishTime");
        List<(DateTime T, string K, double V, string? Pub)> Collect(TimeAxis? axis)
        {
            var list = new List<(DateTime T, string K, double V, string? Pub)>(rows.Count);
            foreach (var r in rows)
            {
                if (ResponseShape.Number(r, value!) is not { } v) continue;
                DateTime t = default;
                if (axis != null && !ResponseShape.TryTimeOf(axis, r, out t)) continue;
                list.Add((t, key != null ? ResponseShape.Text(r, key) ?? "(none)" : value!, v, latest && axis?.Column != "publishTime" ? ResponseShape.Text(r, "publishTime") : null));
            }
            return list;
        }
        static int Distinct(List<(DateTime T, string K, double V, string? Pub)> l) => l.Select(p => p.T).Distinct().Take(2).Count();
        var pts = Collect(shape.Time);
        if (pts.Count == 0) return None(shape.Time != null ? $"no row has both a time and a {value}" : $"no row has a {value}", choices, value);
        if (kind == "bar" && key != null) return BarChart(shape, pts, value, key, choices, latest);
        if (shape.Time != null && Distinct(pts) >= 2) return TimeChart(shape, pts, value, key, choices, latest, kind);
        if (key != null) return BarChart(shape, pts, value, key, choices, latest);
        // one time on the first axis and nothing to break it down by (an evolution of one target time): the next axis whose times vary, usually publishTime
        foreach (var alt in shape.TimeCandidates.Skip(1))
        {
            var ap = Collect(alt);
            if (ap.Count > 0 && Distinct(ap) >= 2) { var s2 = shape with { Time = alt }; return TimeChart(s2, ap, value, key, choices, latest && alt.Column != "publishTime", kind); }
        }
        return None(shape.Time != null ? $"every row is at one time ({Local(pts[0].T)}) and there is no category to break it down by" : "the response has no time or category column to chart against", choices, value);
    }

    /// <summary>One value per series and time: the latest published (when the rows carry publishTime and it is not the axis), otherwise the last row.</summary>
    static (List<(DateTime T, string K, double V, string? Pub)> Kept, int Dropped) Dedupe(List<(DateTime T, string K, double V, string? Pub)> pts, Func<(DateTime T, string K, double V, string? Pub), (DateTime, string)> by)
    {
        var best = new Dictionary<(DateTime, string), int>();
        for (int i = 0; i < pts.Count; i++)
        {
            var k = by(pts[i]);
            if (!best.TryGetValue(k, out var j) || string.CompareOrdinal(pts[i].Pub ?? "", pts[j].Pub ?? "") >= 0) best[k] = i;
        }
        var kept = best.Values.OrderBy(i => i).Select(i => pts[i]).ToList();
        return (kept, pts.Count - kept.Count);
    }

    static AutoChart TimeChart(ResponseShape shape, List<(DateTime T, string K, double V, string? Pub)> pts, string value, string? key, IReadOnlyList<string> choices, bool latest, string kind = "auto")
    {
        bool dots = kind == "dots";
        var (kept, dropped) = dots ? (pts, 0) : Dedupe(pts, p => (p.T, p.K));   // dots draw every row, rows sharing a time included
        var times = kept.Select(p => p.T).Distinct().OrderBy(t => t).ToList();
        // a settlement-period axis, or half-hourly instants on a dataset with settlement periods, is drawn as steps holding each period's value for 30 minutes
        double gap = MedianGapMinutes(times);
        bool halfHourly = shape.Time!.Kind == TimeKind.SettlementPeriod || (shape.Columns.Any(c => c.Name == "settlementPeriod") && Math.Abs(gap - 30) < 0.01);
        if (kind == "stacked" && key != null) return StackedChart(shape, kept, dropped, times, value, key, choices, latest, halfHourly);
        // a curated step on data that is not half-hourly holds each value until the next one (a parameter in force from its time on)
        bool step = !dots && (kind == "step" || (kind != "line" && halfHourly));
        double hold = step ? (halfHourly ? 30 : HoldToNext) : 0;
        var x0 = times[0];
        var groups = kept.GroupBy(p => p.K).Select(g => (Name: g.Key, Pts: g.OrderBy(p => p.T).ToList(), Size: g.Sum(p => Math.Abs(p.V)))).ToList();
        int total = groups.Count;
        var shown = groups.OrderByDescending(g => g.Size).ThenBy(g => g.Name, StringComparer.Ordinal).Take(MaxSeries).ToList();
        int budget = Math.Max(300, PointBudget / Math.Max(1, shown.Count));
        bool down = false; var series = new List<AutoSeries>(); int drawn = 0;
        foreach (var g in shown)
        {
            var xs = g.Pts.Select(p => new ChartPt((p.T - x0).TotalMinutes, p.V)).ToList();
            if (xs.Count > budget) { xs = MinMax(xs, budget / 2); down = true; }
            drawn += xs.Count; series.Add(new AutoSeries(key != null ? g.Name : "", xs));
        }
        if (down) step = false;   // a downsampled step line no longer holds one value per period: draw it as a line through the kept points
        double x1 = (times[^1] - x0).TotalMinutes + Math.Max(0, hold); if (x1 <= 0) x1 = 1;
        var notes = new List<string> { $"{(dots ? "one dot per row" : step ? hold == HoldToNext ? "step (each value held until the next)" : "step" : "line")} over {shape.Time.Label}" + (key != null ? $", one series per {key}" : "") };
        if (total > shown.Count) notes.Add($"{shown.Count} largest of {total} {key} values drawn");
        if (dropped > 0) notes.Add(latest ? $"latest publishTime per time ({dropped:N0} earlier rows not drawn)" : $"{dropped:N0} rows repeat a time; the last is drawn");
        if (down) notes.Add($"{drawn:N0} of {kept.Count(p => shown.Any(s => s.Name == p.K)):N0} points drawn (min and max kept per bucket)");
        return new AutoChart(dots ? AutoChartKind.Dots : step ? AutoChartKind.Step : AutoChartKind.Line, null, value, key, choices, x0, x1, hold, series, Array.Empty<string>(), TimeTicks(x0, x0.AddMinutes(x1)), string.Join("  ·  ", notes), kept.Count, drawn, total - shown.Count);
    }

    /// <summary><see cref="HoldMinutes"/> of a step chart whose values each hold until the next point (the last until the end of the axis).</summary>
    public const double HoldToNext = -1;

    /// <summary>A stacked area (a generation mix): one band per key value, largest at the bottom, each band's bottom edge the top of the one below. Positive
    /// values stack up from zero and negative ones down from it. A time where a series has no row adds nothing to the stack (said in the note). Beyond
    /// <see cref="MaxSeries"/> the smallest values are drawn as one "other" band so the stack's height stays the total of every row; beyond the point budget
    /// every k-th time is drawn (the same times for every band, so the bands stay stacked).</summary>
    static AutoChart StackedChart(ResponseShape shape, List<(DateTime T, string K, double V, string? Pub)> kept, int dropped, List<DateTime> times, string value, string key,
        IReadOnlyList<string> choices, bool latest, bool halfHourly)
    {
        var groups = kept.GroupBy(p => p.K).Select(g => (Name: g.Key, ByT: g.GroupBy(p => p.T).ToDictionary(x => x.Key, x => x.Last().V), Size: g.Sum(p => Math.Abs(p.V)))).OrderByDescending(g => g.Size).ThenBy(g => g.Name, StringComparer.Ordinal).ToList();
        int total = groups.Count;
        var bands = groups.Take(total > MaxSeries ? MaxSeries - 1 : MaxSeries).Select(g => (g.Name, g.ByT)).ToList();
        int others = total - bands.Count;
        if (others > 0)
        {
            var rest = groups.Skip(bands.Count).ToList(); var sum = new Dictionary<DateTime, double>();
            foreach (var g in rest) foreach (var (t, v) in g.ByT) sum[t] = sum.GetValueOrDefault(t) + v;
            bands.Add(($"other ({others} {key} values)", sum));
        }
        int stride = Math.Max(1, (int)Math.Ceiling(times.Count * (double)bands.Count / PointBudget));
        var drawnTimes = times.Where((_, i) => i % stride == 0 || i == times.Count - 1).ToList();
        var x0 = times[0]; int missing = 0;
        var up = new double[drawnTimes.Count]; var down = new double[drawnTimes.Count];
        var series = new List<AutoSeries>();
        foreach (var (name, byT) in bands)
        {
            var top = new List<ChartPt>(drawnTimes.Count); var bottom = new List<ChartPt>(drawnTimes.Count);
            var ntop = new List<ChartPt>(drawnTimes.Count); var nbottom = new List<ChartPt>(drawnTimes.Count); bool anyNeg = false;
            for (int i = 0; i < drawnTimes.Count; i++)
            {
                double x = (drawnTimes[i] - x0).TotalMinutes;
                if (!byT.TryGetValue(drawnTimes[i], out var v)) { v = 0; missing++; }
                double pos = Math.Max(0, v), neg = Math.Min(0, v); anyNeg |= neg < 0;
                bottom.Add(new ChartPt(x, up[i])); up[i] += pos; top.Add(new ChartPt(x, up[i]));
                ntop.Add(new ChartPt(x, down[i])); down[i] += neg; nbottom.Add(new ChartPt(x, down[i]));
            }
            series.Add(anyNeg ? new AutoSeries(name, top, bottom, ntop, nbottom) : new AutoSeries(name, top, bottom));
        }
        double hold = halfHourly ? 30 : 0;
        double x1 = (times[^1] - x0).TotalMinutes + hold; if (x1 <= 0) x1 = 1;
        var notes = new List<string> { $"stacked {(halfHourly ? "steps" : "area")} over {shape.Time!.Label}, one band per {key}, largest at the bottom" };
        if (others > 0) notes.Add($"the {others} smallest {key} values are drawn as one 'other' band");
        if (missing > 0) notes.Add($"{missing:N0} band times with no row add nothing");
        if (dropped > 0) notes.Add(latest ? $"latest publishTime per time ({dropped:N0} earlier rows not drawn)" : $"{dropped:N0} rows repeat a time; the last is drawn");
        if (stride > 1) notes.Add($"every {stride}th of {times.Count:N0} times drawn");
        int drawn = series.Sum(s => s.Points.Count + (s.NegTop?.Count ?? 0));
        return new AutoChart(AutoChartKind.Stacked, null, value, key, choices, x0, x1, hold, series, Array.Empty<string>(), TimeTicks(x0, x0.AddMinutes(x1)), string.Join("  ·  ", notes), kept.Count, drawn, 0);
    }

    static AutoChart BarChart(ResponseShape shape, List<(DateTime T, string K, double V, string? Pub)> pts, string value, string key, IReadOnlyList<string> choices, bool latest)
    {
        var (kept, dropped) = Dedupe(pts, p => (default, p.K));
        // several rows for one bar and no publishTime to pick the latest: one bar would show an arbitrary one of them, so there is no bar chart
        if (dropped > 0 && !latest)
            return None($"{dropped:N0} rows share a {key} with another row at the same time, so a bar per {key} would show only one of them; the table has every row", choices, value);
        var bars =kept.OrderByDescending(p => p.V).ThenBy(p => p.K, StringComparer.Ordinal).ToList();
        int total = bars.Count; var shown = bars.Take(MaxBars).ToList();
        var notes = new List<string> { $"bars per {key}" + (shape.Time != null ? $" at {Local(pts[0].T)} UK" : "") };
        if (total > shown.Count) notes.Add($"{shown.Count} largest of {total} drawn");
        if (dropped > 0) notes.Add(latest ? "latest publishTime per value" : $"{dropped:N0} rows repeat a {key}; the last is drawn");
        var s = new AutoSeries("", shown.Select((p, i) => new ChartPt(i, p.V)).ToList());
        var ticks = shown.Select((p, i) => ((double)i + 0.5, p.K)).ToList();
        return new AutoChart(AutoChartKind.Bar, null, value, key, choices, pts[0].T, Math.Max(1, shown.Count), 1, new[] { s }, shown.Select(p => p.K).ToList(), ticks, string.Join("  ·  ", notes), kept.Count, shown.Count, total - shown.Count);
    }

    static double MedianGapMinutes(List<DateTime> sorted)
    {
        if (sorted.Count < 2) return 0;
        var gaps = new List<double>(sorted.Count - 1);
        for (int i = 1; i < sorted.Count; i++) gaps.Add((sorted[i] - sorted[i - 1]).TotalMinutes);
        gaps.Sort(); return gaps[gaps.Count / 2];
    }

    /// <summary>Downsamples points (sorted by X) to at most 2 x <paramref name="buckets"/>: each equal-width X bucket keeps its minimum and maximum, in X order.</summary>
    public static List<ChartPt> MinMax(IReadOnlyList<ChartPt> pts, int buckets)
    {
        if (pts.Count <= 2 * buckets || buckets < 1) return pts.ToList();
        double lo = pts[0].X, hi = pts[^1].X, w = (hi - lo) / buckets; if (w <= 0) return new List<ChartPt> { pts[0], pts[^1] };
        var res = new List<ChartPt>(2 * buckets + 2); int i = 0;
        for (int b = 0; b < buckets && i < pts.Count; b++)
        {
            double end = b == buckets - 1 ? double.PositiveInfinity : lo + (b + 1) * w;
            int mn = -1, mx = -1;
            for (; i < pts.Count && pts[i].X < end; i++)
            {
                if (mn < 0 || pts[i].V < pts[mn].V) mn = i;
                if (mx < 0 || pts[i].V > pts[mx].V) mx = i;
            }
            if (mn < 0) continue;
            if (mn == mx) res.Add(pts[mn]);
            else if (mn < mx) { res.Add(pts[mn]); res.Add(pts[mx]); }
            else { res.Add(pts[mx]); res.Add(pts[mn]); }
        }
        return res;
    }

    static string Local(DateTime utc) => SettlementTime.ToLocal(utc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    static readonly int[] MinuteSteps = { 1, 2, 5, 10, 15, 30, 60, 120, 180, 360, 720 };
    static readonly int[] DaySteps = { 1, 2, 7, 14 };
    static readonly int[] MonthSteps = { 1, 2, 3, 6, 12, 24, 60 };

    /// <summary>Axis ticks for a UTC window, X in minutes after <paramref name="fromUtc"/>, labelled in UK local time: HH:mm under two days (with the date
    /// where the day changes), dd MMM for days and weeks, MMM yyyy for months, yyyy for years. At most about eight ticks.</summary>
    public static List<(double X, string Label)> TimeTicks(DateTime fromUtc, DateTime toUtc)
    {
        var res = new List<(double, string)>(); double span = (toUtc - fromUtc).TotalMinutes; if (span <= 0) return res;
        double X(DateTime t) => (t - fromUtc).TotalMinutes;
        int ms = MinuteSteps.FirstOrDefault(s => span / s <= 8);
        if (ms > 0)
        {
            var t = new DateTime(fromUtc.Ticks - fromUtc.Ticks % TimeSpan.FromMinutes(ms).Ticks, DateTimeKind.Utc); if (t < fromUtc) t = t.AddMinutes(ms);
            DateOnly? last = null;
            for (; t <= toUtc; t = t.AddMinutes(ms))
            {
                var l = SettlementTime.ToLocal(t); var d = DateOnly.FromDateTime(l);
                res.Add((X(t), span > 1440 && d != last ? l.ToString("dd MMM HH:mm", CultureInfo.InvariantCulture) : l.ToString("HH:mm", CultureInfo.InvariantCulture))); last = d;
            }
            return res;
        }
        int ds = DaySteps.FirstOrDefault(s => span / (1440.0 * s) <= 8);
        if (ds > 0)
        {
            var d = SettlementTime.LocalDate(fromUtc); if (SettlementTime.MidnightUtc(d) < fromUtc) d = d.AddDays(1);
            if (ds == 7) while (d.DayOfWeek != DayOfWeek.Monday) d = d.AddDays(1);
            for (; SettlementTime.MidnightUtc(d) <= toUtc; d = d.AddDays(ds)) res.Add((X(SettlementTime.MidnightUtc(d)), d.ToString("dd MMM", CultureInfo.InvariantCulture)));
            return res;
        }
        int mstep = MonthSteps.FirstOrDefault(s => span / (43830.0 * s) <= 8, MonthSteps[^1]);
        var f = SettlementTime.LocalDate(fromUtc); var m = new DateOnly(f.Year, f.Month, 1); if (SettlementTime.MidnightUtc(m) < fromUtc) m = m.AddMonths(1);
        while ((m.Month - 1) % Math.Min(mstep, 12) != 0) m = m.AddMonths(1);
        for (; SettlementTime.MidnightUtc(m) <= toUtc; m = m.AddMonths(mstep)) res.Add((X(SettlementTime.MidnightUtc(m)), m.ToString(mstep >= 12 ? "yyyy" : "MMM yyyy", CultureInfo.InvariantCulture)));
        return res;
    }
}

/// <summary>The chart of a generic page: the operation's curated chart (<see cref="InsightsViews"/>) when it has one, otherwise the automatic chart. Used by
/// the page, the smoke test and the live checks so all draw the same thing.</summary>
public static class CuratedChart
{
    public static AutoChart Build(CatalogOperation op, InsightsResult r, string? value = null, string? selected = null)
    {
        var view = InsightsViews.For(op).Chart;
        if (view is { Kind: "none" }) return AutoChart.None(view.Reason ?? "this endpoint's rows are not charted");
        if (!r.Ok) return AutoChart.None("no data");
        if (r.Rows.Count == 0) return AutoChart.None("no rows to chart");
        var shape = ResponseShape.Of(op, r.Rows, r.Columns);
        return AutoChart.Build(shape, r.Rows, value, view, selected);
    }
}
