using System.Text;

namespace ElexonConsole.UI;

/// <summary>Braille dot canvas: 2x4 dots per character cell, one colour per cell (highest priority wins).</summary>
public sealed class Braille
{
    static readonly int[,] Bit = { { 0x01, 0x02, 0x04, 0x40 }, { 0x08, 0x10, 0x20, 0x80 } };
    readonly int _cw, _ch; readonly int[,] _bits; readonly string[,] _col; readonly int[,] _pri; readonly char?[,] _over;
    public Braille(int cellsW, int cellsH)
    {
        _cw = cellsW; _ch = cellsH; _bits = new int[cellsH, cellsW]; _col = new string[cellsH, cellsW]; _pri = new int[cellsH, cellsW]; _over = new char?[cellsH, cellsW];
    }
    public int Cols => _cw; public int Rows => _ch;
    public int DotsW => _cw * 2; public int DotsH => _ch * 4;

    public void Set(int x, int y, string colour, int pri = 0)
    {
        if (x < 0 || y < 0 || x >= DotsW || y >= DotsH) return;
        int r = y / 4, c = x / 2;
        _bits[r, c] |= Bit[x % 2, y % 4];
        if (pri >= _pri[r, c]) { _pri[r, c] = pri; _col[r, c] = colour; }
    }

    public void Line(double x0, double y0, double x1, double y1, string colour, int pri)
    {
        int n = (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) * 2 + 1;
        for (int i = 0; i <= n; i++) Set((int)Math.Round(x0 + (x1 - x0) * i / n), (int)Math.Round(y0 + (y1 - y0) * i / n), colour, pri);
    }

    /// <summary>Writes text over the cells (overrides the dots), centred on <paramref name="centreCol"/>.</summary>
    public void Text(int row, int centreCol, string text)
    {
        if (row < 0 || row >= _ch) return;
        int start = centreCol - text.Length / 2;
        for (int i = 0; i < text.Length; i++) { int c = start + i; if (c >= 0 && c < _cw) { _over[row, c] = text[i]; _bits[row, c] = 0; } }
    }

    public List<string> Render(string textColour = "white")
    {
        var lines = new List<string>();
        for (int r = 0; r < _ch; r++)
        {
            var runs = new List<(string? Col, StringBuilder Text)>();
            for (int c = 0; c < _cw; c++)
            {
                string? col; char ch;
                if (_over[r, c] is char o) { ch = o; col = textColour; }
                else if (_bits[r, c] != 0) { ch = (char)(0x2800 + _bits[r, c]); col = _col[r, c]; }
                else { ch = ' '; col = null; }
                string t = ch == '[' ? "[[" : ch == ']' ? "]]" : ch.ToString();
                if (runs.Count > 0 && runs[^1].Col == col) runs[^1].Text.Append(t); else runs.Add((col, new StringBuilder(t)));
            }
            while (runs.Count > 0 && runs[^1].Col == null) runs.RemoveAt(runs.Count - 1);
            lines.Add(string.Concat(runs.Select(x => x.Col == null ? x.Text.ToString() : $"[{x.Col}]{x.Text}[/]")));
        }
        return lines;
    }
}

public readonly record struct Zone(double From, double To, string Colour);

/// <summary>Console gauges built from published numbers only.</summary>
public static class Gauges
{
    static string Markup(string s) => Spectre.Console.Markup.Escape(s);

    /// <summary>A control-room style dial: coloured zones on an arc, tick marks, a needle and the value in the hub.</summary>
    public static List<string> Dial(double value, double lo, double hi, IReadOnlyList<Zone> zones, IReadOnlyList<double> ticks,
        string valueText, string caption, int maxCols, int maxRows, string needle = "white", double? marker = null)
    {
        // 240 degree arc when there is room (needs about 0.75 of the dial height), else a half circle
        bool wide = maxRows >= 8;
        int R = Math.Min(maxCols * 2 - 3, wide ? (maxRows * 4 - 6) * 2 / 3 : maxRows * 4 - 6);
        R = Math.Clamp(R, 8, 36);
        double a0 = wide ? 210 : 180, a1 = wide ? -30 : 0;
        int dotsW = 2 * R + 3, dotsH = (wide ? (int)(1.5 * R) + 4 : R + 4);
        var cv = new Braille((dotsW + 1) / 2, (dotsH + 3) / 4);
        double cx = R + 1, cy = R + 1;
        string ZoneColour(double v) { foreach (var z in zones) if (v >= z.From && v <= z.To) return z.Colour; return "grey"; }
        double Ang(double v) => (a0 - (a1 == a0 ? 0 : (Math.Clamp((v - lo) / (hi - lo), 0, 1)) * (a0 - a1))) * Math.PI / 180;
        int thick = Math.Max(2, R / 6);
        int steps = (int)(R * 7);
        for (int i = 0; i <= steps; i++)
        {
            double f = i / (double)steps; double v = lo + f * (hi - lo); double th = Ang(v);
            for (int t = 0; t < thick; t++) { double r = R - t; cv.Set((int)Math.Round(cx + r * Math.Cos(th)), (int)Math.Round(cy - r * Math.Sin(th)), ZoneColour(v), 1); }
        }
        foreach (var tk in ticks) { double th = Ang(tk); cv.Line(cx + (R - thick - 1) * Math.Cos(th), cy - (R - thick - 1) * Math.Sin(th), cx + (R - thick - 3) * Math.Cos(th), cy - (R - thick - 3) * Math.Sin(th), "grey", 2); }
        if (marker is double m) { double th = Ang(m); cv.Line(cx + (R + 1) * Math.Cos(th), cy - (R + 1) * Math.Sin(th), cx + (R - thick - 3) * Math.Cos(th), cy - (R - thick - 3) * Math.Sin(th), "white", 3); }
        double nt = Ang(value);
        cv.Line(cx, cy, cx + (R - thick - 4) * Math.Cos(nt), cy - (R - thick - 4) * Math.Sin(nt), needle, 5);
        for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) cv.Set((int)cx + dx, (int)cy + dy, needle, 6);
        int mid = cv.Cols / 2;
        int hubRow = Math.Min(cv.Rows - 1, (int)cy / 4 + 1);
        cv.Text(hubRow, mid, valueText);
        var lines = cv.Render();
        if (caption.Length > 0) lines.Add("[grey]" + Markup(Pad(caption, cv.Cols)) + "[/]");
        return lines;
    }

    static string Pad(string s, int w) => s.Length >= w ? s : new string(' ', (w - s.Length) / 2) + s;

    /// <summary>A ring split into coloured segments (clockwise from the top).</summary>
    public static List<string> Donut(IReadOnlyList<(double Value, string Colour)> parts, string centreTop, string centreBottom, int maxCols, int maxRows)
    {
        int R = Math.Clamp(Math.Min(maxCols * 2 - 3, maxRows * 4 - 4) / 2, 6, 22);
        int d = 2 * R + 3; var cv = new Braille((d + 1) / 2, (d + 3) / 4);
        double cx = R + 1, cy = R + 1, total = parts.Sum(p => Math.Max(0, p.Value));
        if (total <= 0) return new List<string> { "[grey]no data[/]" };
        var cum = new List<(double End, string Colour)>(); double acc = 0;
        foreach (var p in parts) { acc += Math.Max(0, p.Value) / total; cum.Add((acc, p.Colour)); }
        for (int y = 0; y < d; y++)
            for (int x = 0; x < d; x++)
            {
                double dx = x - cx, dy = y - cy, r = Math.Sqrt(dx * dx + dy * dy);
                if (r > R || r < R * 0.58) continue;
                double a = Math.Atan2(dx, -dy); if (a < 0) a += 2 * Math.PI; double f = a / (2 * Math.PI);
                string col = cum.FirstOrDefault(c => f <= c.End).Colour ?? cum[^1].Colour;
                cv.Set(x, y, col, 1);
            }
        int row = cv.Rows / 2;
        cv.Text(row - 1, cv.Cols / 2, centreTop); cv.Text(row, cv.Cols / 2, centreBottom);
        return cv.Render();
    }

    /// <summary>Horizontal bar from <paramref name="lo"/> to <paramref name="hi"/> with the current value filled and ends labelled.</summary>
    public static List<string> RangeBar(string title, double value, double lo, double hi, int width, Func<double, string> fmt, Func<double, string> colour, double? mark = null, string? markLabel = null)
    {
        int w = Math.Max(10, width - fmt(hi).Length - fmt(lo).Length - 4);
        double f = hi > lo ? Math.Clamp((value - lo) / (hi - lo), 0, 1) : 0.5;
        int fill = (int)Math.Round(f * w);
        var bar = new StringBuilder();
        for (int i = 0; i < w; i++) bar.Append(i < fill ? $"[{colour(lo + (hi - lo) * (i + 0.5) / w)}]█[/]" : "[grey23]░[/]");
        if (mark is double m && hi > lo) { int pos = Math.Clamp((int)Math.Round((m - lo) / (hi - lo) * (w - 1)), 0, w - 1); bar.Clear(); for (int i = 0; i < w; i++) bar.Append(i == pos ? "[white]┃[/]" : i < fill ? $"[{colour(lo + (hi - lo) * (i + 0.5) / w)}]█[/]" : "[grey23]░[/]"); }
        return new List<string>
        {
            $"[bold]{Markup(title)}[/]  [bold {colour(value)}]{Markup(fmt(value))}[/]{(markLabel != null ? "  [grey]┃ " + Markup(markLabel) + "[/]" : "")}",
            $"[grey]{Markup(fmt(lo))}[/] {bar} [grey]{Markup(fmt(hi))}[/]",
        };
    }

    /// <summary>Bar centred on zero: left is negative, right is positive.</summary>
    public static List<string> CentredBar(string title, double value, double scale, int width, Func<double, string> fmt, string negColour, string posColour, string negLabel, string posLabel)
    {
        int half = Math.Max(6, (width - 4) / 2);
        int n = (int)Math.Round(Math.Clamp(Math.Abs(value) / scale, 0, 1) * half);
        string left = value < 0 ? new string(' ', half - n) + $"[{negColour}]{new string('█', n)}[/]" : new string(' ', half);
        string right = value > 0 ? $"[{posColour}]{new string('█', n)}[/]" + new string(' ', half - n) : new string(' ', half);
        return new List<string>
        {
            $"[bold]{Markup(title)}[/]  [bold {(value >= 0 ? posColour : negColour)}]{Markup(fmt(value))}[/] [grey]{(value > 0 ? posLabel : value < 0 ? negLabel : "")}[/]",
            $"{left}[grey]│[/]{right}",
            $"[grey]{Markup(fmt(-scale)).PadRight(half)} 0 {Markup(fmt(scale)).PadLeft(half - 1)}[/]",
        };
    }

    /// <summary>One-row stacked bar of coloured segments.</summary>
    public static string Stacked(IReadOnlyList<(double Value, string Colour)> parts, int width)
    {
        double total = parts.Sum(p => Math.Max(0, p.Value)); if (total <= 0) return "";
        var sb = new StringBuilder(); int used = 0; double acc = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            acc += Math.Max(0, parts[i].Value);
            int end = i == parts.Count - 1 ? width : (int)Math.Round(acc / total * width);
            if (end > used) { sb.Append($"[{parts[i].Colour}]{new string('█', end - used)}[/]"); used = end; }
        }
        return sb.ToString();
    }

    /// <summary>Status lamp: a coloured disc with a label.</summary>
    public static List<string> Lamp(string title, string colour, string state, params string[] detail)
    {
        var l = new List<string> { $"[bold]{Markup(title)}[/]", $"[{colour}]  ▄████▄[/]", $"[{colour}] ████████[/]  [bold {colour}]{Markup(state)}[/]", $"[{colour}]  ▀████▀[/]" };
        l.AddRange(detail.Select(d => $"[grey]{Markup(d)}[/]"));
        return l;
    }
}
