using System.Text;
using ElexonConsole.Metrics;

namespace ElexonConsole.UI;

/// <summary>One reusable chart helper: title, Y scale in a left gutter (max, mid, min with units), X ticks in a bottom row.
/// Returns markup lines; wrap them in <see cref="Lines"/> so they truncate rather than wrap.</summary>
public static class Chart
{
    const string Blocks = " ▁▂▃▄▅▆▇█";

    public readonly record struct Pt(double X, double V);
    public readonly record struct Tick(double X, string Label);

    /// <param name="hold">How far a point's value extends along X (1 for a half-hour value drawn over its period, 0 for samples).</param>
    public static List<string> Plot(string title, string unit, IReadOnlyList<Pt> pts, double x0, double x1, int width, int rows,
        Func<double, string> yFmt, IReadOnlyList<Tick> ticks, Func<double, string> colour, double? lo = null, double? hi = null,
        double hold = 0, string? note = null, bool dimBelow = false)
    {
        var res = new List<string>();
        string head = $"[bold]{Markup(title)}[/] [grey]{Markup(unit)}{(note != null ? " · " + Markup(note) : "")}[/]";
        res.Add(head);
        if (pts.Count == 0 || width < 12 || x1 <= x0) { res.Add("[grey]no data yet[/]"); return res; }
        double dlo = lo ?? pts.Min(p => p.V), dhi = hi ?? pts.Max(p => p.V);
        if (dhi - dlo < 1e-9) { dlo -= 1; dhi += 1; }
        rows = Math.Max(2, rows);
        string hiL = yFmt(dhi), loL = yFmt(dlo), midL = yFmt((dlo + dhi) / 2);
        int g = Math.Max(hiL.Length, Math.Max(loL.Length, rows >= 4 ? midL.Length : 0)) + 1;
        int w = Math.Max(8, width - g - 1);

        // bucket the points into columns (average); a point with hold covers [X, X+hold)
        var vals = new double?[w];
        var sum = new double[w]; var cnt = new int[w];
        double span = x1 - x0;
        foreach (var p in pts)
        {
            double a = p.X, b = p.X + hold;
            int c0 = (int)Math.Floor((a - x0) / span * w), c1 = hold > 0 ? (int)Math.Ceiling((b - x0) / span * w) - 1 : c0;
            for (int c = Math.Max(0, c0); c <= Math.Min(w - 1, Math.Max(c0, c1)); c++) { sum[c] += p.V; cnt[c]++; }
        }
        for (int c = 0; c < w; c++) if (cnt[c] > 0) vals[c] = sum[c] / cnt[c];

        for (int r = 0; r < rows; r++)
        {
            int row = rows - 1 - r; // 0 = bottom
            string label = r == 0 ? hiL : r == rows - 1 ? loL : (rows >= 4 && r == rows / 2 ? midL : "");
            var sb = new StringBuilder();
            sb.Append("[grey]").Append(label.PadLeft(g - 1)).Append(" │[/]");
            for (int c = 0; c < w; c++)
            {
                if (vals[c] is not double v) { sb.Append(' '); continue; }
                double frac = Math.Clamp((v - dlo) / (dhi - dlo), 0, 1);
                int e = (int)Math.Clamp(Math.Round(frac * rows * 8) - row * 8, 0, 8);
                if (e == 0 && row == 0) e = 1;
                int topRow = (int)Math.Max(0, (Math.Round(frac * rows * 8) - 1) / 8);
                string cc = dimBelow && row < topRow ? "grey23" : colour(v);
                sb.Append('[').Append(cc).Append(']').Append(Blocks[e]).Append("[/]");
            }
            res.Add(sb.ToString());
        }
        res.Add("[grey]" + new string(' ', g - 1) + " └" + new string('─', w) + "[/]");
        var tr = new char[w + 8]; Array.Fill(tr, ' '); int lastEnd = -1;
        foreach (var t in ticks)
        {
            int pos = (int)Math.Round((t.X - x0) / span * w); string lab = t.Label;
            int start = Math.Clamp(pos - lab.Length / 2, 0, w + 8 - lab.Length);
            if (start <= lastEnd || start + lab.Length > w + 4) continue;
            for (int k = 0; k < lab.Length; k++) tr[start + k] = lab[k];
            lastEnd = start + lab.Length;
        }
        res.Add("[grey]" + new string(' ', g + 1) + new string(tr).TrimEnd() + "[/]");
        return res;
    }

    static string Markup(string s) => Spectre.Console.Markup.Escape(s);

    // ---- X tick builders -----------------------------------------------------------------------------------
    /// <summary>Time ticks (UK local HH:mm) for a UTC range; X values are minutes since <paramref name="from"/>.</summary>
    public static List<Tick> TimeTicks(DateTime from, DateTime to, int width)
    {
        double mins = (to - from).TotalMinutes;
        int[] steps = { 5, 10, 15, 30, 60, 120, 180, 360, 720 };
        int want = Math.Max(2, width / 9);
        int step = steps.FirstOrDefault(s => mins / s <= want, steps[^1]);
        var res = new List<Tick>();
        var first = new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc);
        for (var t = first; t <= to; t = t.AddMinutes(step))
            if (t >= from) res.Add(new Tick((t - from).TotalMinutes, SettlementTime.ToLocal(t).ToString("HH:mm")));
        return res;
    }

    /// <summary>Ticks for a half-hour series: X is the settlement period (1..n); labels are the period's start time.</summary>
    public static List<Tick> PeriodTicks(DateOnly date, int n, int width)
    {
        int every = width >= 90 ? 4 : width >= 55 ? 8 : 12;
        var res = new List<Tick>();
        for (int p = 1; p <= n; p += every)
            res.Add(new Tick(p + 0.5, SettlementTime.ToLocal(SettlementTime.PeriodStartUtc(date, p)).ToString("HH:mm")));
        return res;
    }

    public static string F(double x, int d) => x.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture);
    public static string N0(double x) => x.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}
