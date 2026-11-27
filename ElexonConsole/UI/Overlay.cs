using System.Text;

namespace ElexonConsole.UI;

/// <summary>A series for <see cref="Overlay.Plot"/>: points drawn as a coloured mark in the row their value falls in.</summary>
public sealed record OverlaySeries(string Name, string Colour, char Mark, IReadOnlyList<ChartPt> Pts);

/// <summary>Line-style chart that draws several series on one set of axes (for forecast against outturn, today against
/// yesterday). Same gutter, ticks and markup conventions as <see cref="Chart"/>. The first series is drawn on top.</summary>
public static class Overlay
{
    public static List<string> Plot(string title, string unit, IReadOnlyList<OverlaySeries> series, double x0, double x1, int width, int rows,
        Func<double, string> yFmt, IReadOnlyList<Chart.Tick> ticks, double hold = 0, double? lo = null, double? hi = null, string? note = null)
    {
        var res = new List<string>();
        string legend = string.Join("  ", series.Select(s => $"[{s.Colour}]{s.Mark}[/] {Spectre.Console.Markup.Escape(s.Name)}"));
        res.Add($"[bold]{Spectre.Console.Markup.Escape(title)}[/] [grey]{Spectre.Console.Markup.Escape(unit)}{(note != null ? " · " + Spectre.Console.Markup.Escape(note) : "")}[/]  {legend}");
        var all = series.SelectMany(s => s.Pts).ToList();
        if (all.Count == 0 || width < 12 || x1 <= x0) { res.Add("[grey]no data yet[/]"); return res; }
        double dlo = lo ?? all.Min(p => p.V), dhi = hi ?? all.Max(p => p.V);
        if (dhi - dlo < 1e-9) { dlo -= 1; dhi += 1; }
        rows = Math.Max(3, rows);
        string hiL = yFmt(dhi), loL = yFmt(dlo), midL = yFmt((dlo + dhi) / 2);
        int g = Math.Max(hiL.Length, Math.Max(loL.Length, rows >= 4 ? midL.Length : 0)) + 1;
        int w = Math.Max(8, width - g - 1); double span = x1 - x0;
        var grid = new string?[rows, w];
        for (int si = series.Count - 1; si >= 0; si--)
        {
            var s = series[si]; var sum = new double[w]; var cnt = new int[w];
            foreach (var p in s.Pts)
            {
                int c0 = (int)Math.Floor((p.X - x0) / span * w);
                int c1 = hold > 0 ? (int)Math.Ceiling((p.X + hold - x0) / span * w) - 1 : c0;
                for (int c = Math.Max(0, c0); c <= Math.Min(w - 1, Math.Max(c0, c1)); c++) { sum[c] += p.V; cnt[c]++; }
            }
            for (int c = 0; c < w; c++)
            {
                if (cnt[c] == 0) continue;
                double frac = Math.Clamp((sum[c] / cnt[c] - dlo) / (dhi - dlo), 0, 1);
                int row = (int)Math.Round(frac * (rows - 1));
                grid[row, c] = $"[{s.Colour}]{s.Mark}[/]";
            }
        }
        for (int r = 0; r < rows; r++)
        {
            int row = rows - 1 - r;
            string label = r == 0 ? hiL : r == rows - 1 ? loL : (rows >= 4 && r == rows / 2 ? midL : "");
            var sb = new StringBuilder("[grey]").Append(label.PadLeft(g - 1)).Append(" │[/]");
            for (int c = 0; c < w; c++) sb.Append(grid[row, c] ?? " ");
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
}
