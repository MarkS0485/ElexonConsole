using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace ElexonConsole.UI;

/// <summary>Markup text where every line is truncated with an ellipsis at the width actually available,
/// so panel content never wraps or overflows into its neighbour.</summary>
public sealed class Lines : Renderable
{
    readonly string[] _lines;
    public Lines(string markup)
    {
        // a style opened on one line carries onto the next, so every line is balanced on its own
        var raw = markup.Split('\n'); var open = new List<string>();
        _lines = new string[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            string prefix = string.Concat(open);
            for (int j = 0; j < raw[i].Length; j++)
            {
                char c = raw[i][j];
                if (c == '[' && j + 1 < raw[i].Length && raw[i][j + 1] == '[') { j++; continue; }
                if (c == ']' && j + 1 < raw[i].Length && raw[i][j + 1] == ']') { j++; continue; }
                if (c != '[') continue;
                int e = raw[i].IndexOf(']', j); if (e < 0) break;
                string tag = raw[i].Substring(j, e - j + 1);
                if (tag == "[/]") { if (open.Count > 0) open.RemoveAt(open.Count - 1); } else open.Add(tag);
                j = e;
            }
            _lines[i] = prefix + raw[i] + string.Concat(Enumerable.Repeat("[/]", open.Count));
        }
    }

    /// <summary>Number of visible cells in a markup string (tags removed, [[ and ]] count as one).</summary>
    public static int Visible(string s)
    {
        int n = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '[' && i + 1 < s.Length && s[i + 1] == '[') { n++; i++; }
            else if (c == ']' && i + 1 < s.Length && s[i + 1] == ']') { n++; i++; }
            else if (c == '[') { int j = s.IndexOf(']', i); if (j < 0) { n++; } else i = j; }
            else n++;
        }
        return n;
    }

    public static string Fit(string s, int width)
    {
        if (width <= 0) return "";
        if (Visible(s) <= width) return s;
        var sb = new StringBuilder(); int vis = 0, open = 0, limit = width - 1;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            bool dbl = (c == '[' || c == ']') && i + 1 < s.Length && s[i + 1] == c;
            if (c == '[' && !dbl)
            {
                int j = s.IndexOf(']', i);
                if (j < 0) { if (vis >= limit) break; sb.Append("[["); vis++; continue; }
                string tag = s.Substring(i, j - i + 1);
                sb.Append(tag); if (tag == "[/]") open = Math.Max(0, open - 1); else open++;
                i = j; continue;
            }
            if (vis >= limit) break;
            if (dbl) { sb.Append(c).Append(c); i++; } else sb.Append(c);
            vis++;
        }
        sb.Append('…');
        for (int k = 0; k < open; k++) sb.Append("[/]");
        return sb.ToString();
    }

    protected override Measurement Measure(RenderOptions options, int maxWidth)
    {
        int w = _lines.Max(Visible);
        return new Measurement(Math.Min(1, w), Math.Min(w, maxWidth));
    }

    protected override IEnumerable<Segment> Render(RenderOptions options, int maxWidth)
    {
        for (int i = 0; i < _lines.Length; i++)
        {
            foreach (var seg in ((IRenderable)new Markup(Fit(_lines[i], maxWidth))).Render(options, maxWidth)) yield return seg;
            if (i < _lines.Length - 1) yield return Segment.LineBreak;
        }
    }
}
