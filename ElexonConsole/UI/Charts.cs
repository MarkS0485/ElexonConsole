using System.Globalization;
using System.Text;
using Spectre.Console;

namespace ElexonConsole.UI;

/// <summary>Text charts: sparklines, horizontal bars, vertical column charts.</summary>
public static class Charts
{
    const string Blocks = " ▁▂▃▄▅▆▇█";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Downsamples (bucket average) to at most <paramref name="width"/> characters.</summary>
    public static string Spark(IReadOnlyList<double> v, int width, double lo, double hi, Func<double, string> colour)
    {
        if (v.Count == 0 || width < 1) return "";
        int n = Math.Min(width, v.Count);
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            int a = i * v.Count / n, b = Math.Max(a + 1, (i + 1) * v.Count / n);
            double avg = 0; for (int k = a; k < b; k++) avg += v[k]; avg /= b - a;
            double f = hi > lo ? Math.Clamp((avg - lo) / (hi - lo), 0, 1) : 0.5;
            sb.Append('[').Append(colour(avg)).Append(']').Append(Blocks[1 + (int)Math.Round(f * 7)]).Append("[/]");
        }
        return sb.ToString();
    }

    public static string Spark(IReadOnlyList<double> v, int width, string colour)
    {
        if (v.Count == 0) return "";
        return Spark(v, width, v.Min(), v.Max(), _ => colour);
    }

    /// <summary>Horizontal block bar of <paramref name="frac"/> (0..1) in <paramref name="width"/> cells.</summary>
    public static string Bar(double frac, int width, string colour)
    {
        frac = Math.Clamp(double.IsNaN(frac) ? 0 : frac, 0, 1);
        double cells = frac * width; int full = (int)cells; int part = (int)((cells - full) * 8);
        string s = new string('█', full) + (part > 0 && full < width ? " ▏▎▍▌▋▊▉"[part].ToString() : "");
        return $"[{colour}]{s}[/]" + new string(' ', Math.Max(0, width - s.Length));
    }

    /// <summary>Vertical column chart, one column per value, <paramref name="rows"/> text rows tall.</summary>
    public static string[] Columns(IReadOnlyList<double> v, int rows, Func<int, string> colour)
    {
        double max = v.Count == 0 ? 0 : v.Max();
        var lines = new string[rows];
        for (int r = 0; r < rows; r++)
        {
            var sb = new StringBuilder(); int row = rows - 1 - r; // 0 = bottom row
            for (int i = 0; i < v.Count; i++)
            {
                double eighths = max > 0 ? v[i] / max * rows * 8 : 0;
                int e = (int)Math.Clamp(Math.Round(eighths) - row * 8, 0, 8);
                if (e == 0 && row == 0 && v[i] > 0) e = 1;
                sb.Append('[').Append(colour(i)).Append(']').Append(Blocks[e]).Append("[/]");
            }
            lines[r] = sb.ToString();
        }
        return lines;
    }

    public static string N0(double x) => x.ToString("N0", Inv);
    public static string F(double x, int d) => x.ToString("F" + d, Inv);
    /// <summary>Money formats: £84.20, -£12.50, £1,234,567, compact £1.23m / £12.3k.</summary>
    public static string Gbp(double x, int d = 2) => (x < 0 ? "-" : "") + "£" + Math.Abs(x).ToString("N" + d, Inv);
    public static string GbpMwh(double x) => Gbp(x, 2) + "/MWh";
    public static string GbpCompact(double x)
    {
        double a = Math.Abs(x); string sign = x < 0 ? "-" : "";
        return a >= 1e6 ? sign + "£" + (a / 1e6).ToString("0.00", Inv) + "m" : a >= 1e3 ? sign + "£" + (a / 1e3).ToString("0.0", Inv) + "k" : sign + "£" + a.ToString("0", Inv);
    }
    public static string Esc(string? s) => Markup.Escape(s ?? "");
}
