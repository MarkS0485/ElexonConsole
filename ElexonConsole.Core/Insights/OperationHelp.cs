using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace ElexonConsole.Insights;

/// <summary>Turns the spec's descriptive text into plain text for display. The spec's descriptions carry a little HTML (&lt;br&gt;, &lt;p&gt;, &lt;ul&gt;&lt;li&gt;,
/// &lt;a href&gt;, &lt;b&gt;, entities) and markdown (**bold**, `code`, [text](url), "- " lists). Nothing is ever interpreted as markup on screen:
/// line breaks and list items become new lines, links become "text (url)", every other tag is dropped and entities are decoded once.</summary>
public static partial class SpecText
{
    [GeneratedRegex(@"<\s*br\s*/?\s*>", RegexOptions.IgnoreCase)] private static partial Regex Br();
    [GeneratedRegex(@"<\s*/\s*(p|div|ul|ol|h[1-6]|tr|table)\s*>|<\s*(p|div|h[1-6]|tr)(\s[^>]*)?>", RegexOptions.IgnoreCase)] private static partial Regex Block();
    [GeneratedRegex(@"<\s*li(\s[^>]*)?>", RegexOptions.IgnoreCase)] private static partial Regex Li();
    [GeneratedRegex(@"<\s*a\s[^>]*href\s*=\s*[""']([^""']*)[""'][^>]*>(.*?)<\s*/\s*a\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex Anchor();
    [GeneratedRegex(@"</?[a-zA-Z][a-zA-Z0-9]*(\s[^<>]*)?/?>|<!--.*?-->", RegexOptions.Singleline)] private static partial Regex Tag();   // only what looks like a tag: "a <= b" stays
    [GeneratedRegex(@"\[([^\[\]]+)\]\(([^()\s]+)\)")] private static partial Regex MdLink();
    [GeneratedRegex(@"(\*\*|__)(.+?)\1")] private static partial Regex MdBold();
    [GeneratedRegex(@"`([^`]+)`")] private static partial Regex MdCode();
    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+", RegexOptions.Multiline)] private static partial Regex MdHeading();
    [GeneratedRegex(@"[ \t]+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\n{3,}")] private static partial Regex Blank();

    /// <summary>The text with markup removed (see the class summary); null or blank gives "".</summary>
    public static string Plain(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = s.Replace("\r\n", "\n").Replace('\r', '\n');
        s = Anchor().Replace(s, m => LinkText(Tag().Replace(m.Groups[2].Value, ""), m.Groups[1].Value));
        s = Br().Replace(s, "\n"); s = Li().Replace(s, "\n- "); s = Block().Replace(s, "\n");
        s = Tag().Replace(s, "");
        s = WebUtility.HtmlDecode(s);
        s = Tag().Replace(s, "");   // a tag that was written with entities (&lt;b&gt;) is dropped too, never shown as markup
        s = MdLink().Replace(s, m => LinkText(m.Groups[1].Value, m.Groups[2].Value));
        s = MdBold().Replace(s, "$2"); s = MdCode().Replace(s, "$1"); s = MdHeading().Replace(s, "");
        var lines = s.Split('\n').Select(l => Spaces().Replace(l, " ").Trim());
        s = string.Join("\n", lines);
        s = Blank().Replace(s, "\n\n");
        return new string(s.Where(ch => ch == '\n' || !char.IsControl(ch)).ToArray()).Trim();
    }

    static string LinkText(string text, string url)
    {
        text = text.Trim(); url = url.Trim();
        return text.Length == 0 || text == url ? url : $"{text} ({url})";
    }
}

/// <summary>One line of the help's parameter or column list.</summary>
public sealed record HelpItem(string Name, string Type, string Description, string? Flags = null);

/// <summary>The help of one generic page: what the spec says about the operation, each parameter and each response column (as plain text), and the curated
/// notes (the default window, places where the live API differs from its spec, other notes).</summary>
public sealed record OperationHelp(string Description, IReadOnlyList<HelpItem> Parameters, IReadOnlyList<HelpItem> Columns, IReadOnlyList<string> Notes)
{
    public const string NoDescription = "The spec gives no description for this operation.";

    public static OperationHelp For(InsightsPageModel pm)
    {
        var op = pm.Operation;
        string desc = SpecText.Plain(op.Description); if (desc.Length == 0) desc = NoDescription;
        var ps = op.Parameters.Select(p => new HelpItem(p.Name, SpecDiff.ParamType(p), Describe(p), $"{p.In}, {(p.Required ? "required" : "optional")}")).ToList();
        var cs = op.Columns.Select(c => new HelpItem(c.Name, SpecDiff.ColType(c), SpecText.Plain(c.Description), c.Nullable ? "nullable" : null)).ToList();
        var notes = new List<string>();
        if (DescribeWindow(op, pm.View.Window) is { } w) notes.Add(w);
        notes.AddRange(pm.PageNotes);
        if (op.RowsAt == CatalogOperation.RowsNone) notes.Add("The spec does not describe the response, so its columns are read from the response itself.");
        return new OperationHelp(desc, ps, cs, notes);
    }

    static string Describe(CatalogParameter p)
    {
        var parts = new List<string>();
        var d = SpecText.Plain(p.Description); if (d.Length > 0) parts.Add(d);
        if (p.Enum is { Count: > 0 }) parts.Add("One of: " + string.Join(", ", p.Enum) + ".");
        if (p.Default != null) parts.Add("Default: " + p.Default + ".");
        if (p.Example is { Count: > 0 }) parts.Add("Example: " + string.Join(", ", p.Example) + ".");
        if (p.Limits is { Count: > 0 }) parts.Add(string.Join("; ", p.Limits.Select(kv => $"{kv.Key}: {kv.Value}")) + ".");
        return string.Join(" ", parts);
    }

    /// <summary>The curated default window in words ("Opens on the last 2 hours (publishDateTimeFrom / To), 1 day back."), null when the page has none.</summary>
    public static string? DescribeWindow(CatalogOperation op, ViewWindow? w)
    {
        if (w == null) return null;
        string span = w.Hours is { } h ? (h == 1 ? "the last hour" : $"the last {h.ToString("0.##", CultureInfo.InvariantCulture)} hours") : w.Days is { } d ? (d == 1 ? "one day" : $"the last {d} days") : "one day";
        var parts = new List<string> { "Default window: " + span };
        if (w.Pair != null) parts[0] += $" ({w.Pair})";
        if (w.Periods is { } n) parts.Add(n == 1 ? "the current settlement period" : $"the last {n} settlement periods");
        if (w.LagDays is { } ld && ld != 0) parts.Add($"{ld} day{(ld == 1 ? "" : "s")} back");
        if (w.LagHours is { } lh && lh != 0) parts.Add($"{lh.ToString("0.##", CultureInfo.InvariantCulture)} hour{(lh == 1 ? "" : "s")} back");
        return string.Join(", ", parts) + ". DEFAULTS returns to it.";
    }
}
