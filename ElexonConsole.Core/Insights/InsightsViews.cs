using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ElexonConsole.Insights;

/// <summary>The default request window of a curated operation. <see cref="Hours"/> or <see cref="Days"/> sizes the date or date-time window the page opens
/// on (a date window of one day is today to today); <see cref="Pair"/> names the window's From parameter when the operation has several (otherwise the
/// first pair in the archive harvester's order); <see cref="Periods"/> narrows an optional settlement-period window to the last N periods (to the current
/// period when 1); <see cref="LagDays"/> / <see cref="LagHours"/> move the window back (data published some time after the period). A window is applied even
/// when the spec marks its parameters optional, so the page never opens on the API's own (sometimes very large) default.</summary>
public sealed record ViewWindow(double? Hours = null, int? Days = null, string? Pair = null, int? Periods = null, int? LagDays = null, double? LagHours = null)
{
    /// <summary>The window's length in hours (one day when neither is given).</summary>
    [JsonIgnore] public double SpanHours => Hours ?? (Days is { } d ? d * 24.0 : 24.0);
}

/// <summary>A parameter the live API takes although the spec does not list it (added to the page's parameter bar).</summary>
public sealed record ExtraParameter(string Name, string Type = "string", string? Format = null, bool Required = true, string? Description = null, string In = "query");

/// <summary>How a curated operation's chart is drawn. Only the drawing changes; the rows, the table and the exports stay as published.
/// <see cref="Kind"/>: "auto" (the automatic chart), "line", "step", "stacked" (stacked area: the series' values on top of each other, for a generation
/// mix), "bar" or "none" (no chart, <see cref="Reason"/> says why). <see cref="Value"/> is the numeric column plotted first, <see cref="Key"/> the column with
/// one series per value ("none" for a single series). "dots" draws every row as a dot (rows that share a time are all drawn, nothing is de-duplicated).
/// <see cref="Select"/> names a column whose values are drawn one at a time (a picker on the page; default <see cref="SelectDefault"/> or the first value):
/// used when the rows mix quantities of different units, such as the datasets of /balancing/dynamic. <see cref="Refs"/> are horizontal reference lines.</summary>
public sealed record ChartView(string Kind = "auto", string? Value = null, string? Key = null, string? Select = null, string? SelectDefault = null, string? Reason = null, string? Note = null,
    IReadOnlyList<ChartRef>? Refs = null)
{
    public static readonly IReadOnlyList<string> Kinds = new[] { "auto", "line", "step", "stacked", "dots", "bar", "none" };
}

/// <summary>A horizontal reference line on a curated chart (a nominal value or a limit), drawn dashed with its label.</summary>
public sealed record ChartRef(double Value, string Label);

/// <summary>One entry of InsightsViews.json: the operations it applies to (by id, or a dataset code's own endpoints /datasets/{code} and its /stream) and what it sets.
/// <see cref="Values"/> are starting values for parameters (applied after the window); <see cref="Require"/> names parameters the live API requires although
/// the spec marks them optional; <see cref="Add"/> adds parameters the spec does not list; <see cref="MaxHours"/> is a window limit the live API enforces
/// although the spec does not document it. <see cref="Mismatch"/> is the wording shown on the page for any of these; <see cref="Note"/> is a plain page note.
/// <see cref="Why"/> records the evidence for the entry (row counts, the API's error) and is not shown.</summary>
public sealed record OperationView(
    IReadOnlyList<string>? Ops = null, IReadOnlyList<string>? Datasets = null, ViewWindow? Window = null, IReadOnlyDictionary<string, string?>? Values = null,
    IReadOnlyList<string>? Require = null, IReadOnlyList<ExtraParameter>? Add = null, double? MaxHours = null, string? Mismatch = null, string? Note = null,
    ChartView? Chart = null, string? Why = null);

/// <summary>The checked-in InsightsViews.json.</summary>
public sealed record InsightsViewsDoc(string? About, IReadOnlyList<OperationView> Views);

/// <summary>What the curation sets for one operation, merged from every entry that applies (dataset entries first, then entries naming the operation;
/// a later entry's fields replace an earlier one's).</summary>
public sealed record ResolvedView(
    ViewWindow? Window, IReadOnlyDictionary<string, string?> Values, IReadOnlyList<string> Require, IReadOnlyList<ExtraParameter> Add, double? MaxHours,
    IReadOnlyList<string> Mismatches, IReadOnlyList<string> Notes, ChartView? Chart)
{
    public static readonly ResolvedView Empty = new(null, new Dictionary<string, string?>(), Array.Empty<string>(), Array.Empty<ExtraParameter>(), null, Array.Empty<string>(), Array.Empty<string>(), null);
    public bool HasSpecMismatch => Mismatches.Count > 0;
}

/// <summary>Per-operation curation of the generic pages (Insights/InsightsViews.json, embedded): default windows sized to each operation's volume, parameters the
/// live API requires although the spec does not say so, and how the chart is drawn. Operations without an entry use <see cref="ParameterDefaults"/>' general
/// rules and the automatic chart.</summary>
public static class InsightsViews
{
    /// <summary>Wording added to a parameter's hint and shown on the page when the live API requires something its spec does not say.</summary>
    public const string MismatchText = "the live API requires this although its spec does not say so";

    static readonly JsonSerializerOptions Opts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    static readonly Lazy<InsightsViewsDoc> Doc = new(LoadEmbedded);
    static readonly Dictionary<string, ResolvedView> Cache = new(StringComparer.Ordinal);
    static readonly object Gate = new();

    public static InsightsViewsDoc Document => Doc.Value;

    public static InsightsViewsDoc Parse(string json) => JsonSerializer.Deserialize<InsightsViewsDoc>(json, Opts) ?? throw new InvalidDataException("empty InsightsViews.json");

    static InsightsViewsDoc LoadEmbedded()
    {
        using var s = typeof(InsightsViews).Assembly.GetManifestResourceStream("ElexonConsole.Insights.InsightsViews.json") ?? throw new InvalidDataException("InsightsViews.json is not embedded");
        using var r = new StreamReader(s);
        return Parse(r.ReadToEnd());
    }

    /// <summary>Whether a dataset entry applies to an operation: the dataset's own endpoints, /datasets/{code} and /datasets/{code}/stream. Other endpoints
    /// that carry the code (summaries, settlement reports) have other columns and are named in an entry of their own.</summary>
    public static bool IsDatasetEndpoint(CatalogOperation op, string code) => op.Path == "/datasets/" + code || op.Path == "/datasets/" + code + "/stream";

    /// <summary>The entries that apply to an operation, dataset entries first.</summary>
    public static IEnumerable<OperationView> EntriesFor(CatalogOperation op, InsightsViewsDoc? doc = null)
    {
        var views = (doc ?? Document).Views;
        foreach (var v in views) if (v.Ops == null && v.Datasets != null && v.Datasets.Any(d => IsDatasetEndpoint(op, d))) yield return v;
        foreach (var v in views) if (v.Ops != null && v.Ops.Contains(op.Id)) yield return v;
    }

    /// <summary>The curation of an operation (empty when nothing applies).</summary>
    public static ResolvedView For(CatalogOperation op)
    {
        lock (Gate) { if (Cache.TryGetValue(op.Id, out var hit)) return hit; }
        var r = Resolve(op, Document);
        lock (Gate) Cache[op.Id] = r;
        return r;
    }

    public static ResolvedView Resolve(CatalogOperation op, InsightsViewsDoc doc)
    {
        ViewWindow? window = null; double? maxHours = null; ChartView? chart = null;
        var values = new Dictionary<string, string?>(); var require = new List<string>(); var add = new List<ExtraParameter>(); var mismatches = new List<string>(); var notes = new List<string>();
        bool any = false;
        foreach (var v in EntriesFor(op, doc))
        {
            any = true;
            if (v.Window != null) window = v.Window;
            if (v.Values != null) foreach (var (k, val) in v.Values) values[k] = val;
            if (v.Require != null) foreach (var n in v.Require) if (!require.Contains(n)) require.Add(n);
            if (v.Add != null) foreach (var p in v.Add) { add.RemoveAll(x => x.Name == p.Name); add.Add(p); }
            if (v.MaxHours != null) maxHours = v.MaxHours;
            if (v.Mismatch != null && !mismatches.Contains(v.Mismatch)) mismatches.Add(v.Mismatch);
            if (v.Note != null && !notes.Contains(v.Note)) notes.Add(v.Note);
            if (v.Chart != null) chart = v.Chart;
        }
        return any ? new ResolvedView(window, values, require, add, maxHours, mismatches, notes, chart) : ResolvedView.Empty;
    }

    /// <summary>The operation as the page uses it: the spec's parameters with the curation's corrections (parameters the live API requires marked required,
    /// parameters it takes but the spec does not list added), each correction named in the parameter's description. Idempotent.</summary>
    public static CatalogOperation Effective(CatalogOperation op) => Effective(op, For(op));

    public static CatalogOperation Effective(CatalogOperation op, ResolvedView v)
    {
        if (v.Require.Count == 0 && v.Add.Count == 0) return op;
        var ps = op.Parameters.Select(p => v.Require.Contains(p.Name) && !p.Required ? p with { Required = true, Description = Append(p.Description, "Required: " + MismatchText + ".") } : p).ToList();
        foreach (var a in v.Add)
        {
            if (ps.Any(p => p.Name == a.Name)) continue;
            ps.Add(new CatalogParameter(a.Name, a.In, a.Type, a.Format, null, a.Required, null, null, Append(a.Description, "Not in the spec: " + MismatchText + "."), null, null, null));
        }
        // the format parameter stays last, as the spec puts it
        var fmt = ps.FindIndex(p => p.Name == "format" && p.In == "query");
        if (fmt >= 0 && fmt != ps.Count - 1) { var f = ps[fmt]; ps.RemoveAt(fmt); ps.Add(f); }
        return op with { Parameters = ps };
    }

    static string Append(string? a, string b) => string.IsNullOrWhiteSpace(a) ? b : a.TrimEnd() + " " + b;
}

/// <summary>Window limits an operation documents: the spec's x-max-day-range extensions and the description's prose ("a maximum data output range of 7 days",
/// "a maximum range of 2 years (731 days)", "a maximum limit of 24 hours", "limited to 1 day"), plus limits the live API enforces although the spec does not
/// say so (InsightsViews.json maxHours). The smallest applies; null when nothing is documented.</summary>
public static class ApiLimits
{
    static readonly Regex Prose = new(@"(?:maximum|limited to)[^.]*?(\d+)\s*(hour|day|week|month|year)s?(?:\s*\((\d+)\s*days\))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The largest window the operation accepts, in hours, from the spec alone.</summary>
    public static double? DocumentedHours(CatalogOperation op)
    {
        double? best = null;
        void Take(double h) { if (h > 0 && (best == null || h < best)) best = h; }
        foreach (var p in op.Parameters)
            if (p.Limits != null && p.Limits.TryGetValue("x-max-day-range-including-zeroes", out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) Take(d * 24);
        foreach (var text in new[] { op.Description }.Concat(op.Parameters.Select(p => p.Description)))
        {
            if (string.IsNullOrEmpty(text)) continue;
            foreach (Match m in Prose.Matches(text))
            {
                double n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                if (m.Groups[3].Success) { Take(double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) * 24); continue; }
                Take(m.Groups[2].Value.ToLowerInvariant() switch { "hour" => n, "day" => n * 24, "week" => n * 7 * 24, "month" => n * 31 * 24, _ => n * 366 * 24 });
            }
        }
        return best;
    }

    /// <summary>The largest window the operation accepts, in hours: the documented limit and the curation's, whichever is smaller.</summary>
    public static double? MaxHours(CatalogOperation op)
    {
        var d = DocumentedHours(op); var c = InsightsViews.For(op).MaxHours;
        return d == null ? c : c == null ? d : Math.Min(d.Value, c.Value);
    }
}
