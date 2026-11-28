using System.Globalization;
using System.Text;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;

namespace ElexonConsole.Insights;

/// <summary>How a parameter is entered: the parameter bar picks its control from this, and the request builder its formatting and checks.</summary>
public enum ParamKind { Format, Date, DateTime, SettlementPeriod, Integer, Number, Boolean, Enum, BmUnit, Text }

public static class ParamKinds
{
    public static ParamKind Of(CatalogParameter p)
    {
        if (p.Name == "format" && p.Enum is { Count: > 0 }) return ParamKind.Format;
        if (p.Enum is { Count: > 0 }) return ParamKind.Enum;
        string t = p.ScalarType, f = p.ScalarFormat ?? "";
        if (t == "string" && f == "date") return ParamKind.Date;
        if (t == "string" && f == "date-time") return ParamKind.DateTime;
        if (t == "integer" && p.Name.Contains("settlementPeriod", StringComparison.OrdinalIgnoreCase)) return ParamKind.SettlementPeriod;
        if (t == "integer") return ParamKind.Integer;
        if (t == "number") return ParamKind.Number;
        if (t == "boolean") return ParamKind.Boolean;
        if (p.Name.Equals("bmUnit", StringComparison.OrdinalIgnoreCase) || p.Name.Equals("bmUnits", StringComparison.OrdinalIgnoreCase)) return ParamKind.BmUnit;
        return ParamKind.Text;
    }

    /// <summary>Splits an entered array value: commas, semicolons or white space between the items.</summary>
    public static IReadOnlyList<string> Items(string? text) =>
        (text ?? "").Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>The request URL for an operation and a set of entered values, or the reasons it cannot be built.</summary>
public sealed record BuiltRequest(string RelativePath, string Url, IReadOnlyList<(string Name, string Value)> Query, IReadOnlyList<string> Errors)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>Builds request URLs from an operation and entered values. Values are text as the parameter bar holds them: dates as yyyy-MM-dd,
/// date-times as ISO 8601 (sent as yyyy-MM-ddTHH:mm:ssZ in UTC, the form the API documents and the existing client uses), integers in invariant culture,
/// arrays as a list (sent as the parameter repeated, which is how the API reads arrays). Empty optional values are left out.</summary>
public static class RequestBuilder
{
    public static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string DateTimeUtc(DateTime utc) => ElexonApi.T(utc);

    static readonly string[] DateTimeForms = { "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd" };

    /// <summary>Parses an entered date-time; text without a zone is taken as UTC (the pickers enter UTC).</summary>
    public static bool TryDateTime(string s, out DateTime utc)
    {
        if (DateTime.TryParseExact(s.Trim(), DateTimeForms, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc)) return true;
        if (DateTimeOffset.TryParse(s.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var o)) { utc = o.UtcDateTime; return true; }
        return false;
    }

    public static bool TryDate(string s, out DateOnly d) => DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    /// <summary>Checks and formats one scalar value for the wire; returns null with an error when it is not valid for the parameter.</summary>
    public static string? Format(CatalogParameter p, string raw, out string? error)
    {
        error = null; string v = raw.Trim();
        switch (ParamKinds.Of(p))
        {
            case ParamKind.Date:
                if (TryDate(v, out var d)) return Date(d);
                error = $"{p.Name}: '{v}' is not a date (yyyy-MM-dd)"; return null;
            case ParamKind.DateTime:
                if (TryDateTime(v, out var t)) return DateTimeUtc(t);
                error = $"{p.Name}: '{v}' is not a date and time (yyyy-MM-ddTHH:mm:ssZ)"; return null;
            case ParamKind.SettlementPeriod:
                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sp) && sp >= 1 && sp <= 50) return sp.ToString(CultureInfo.InvariantCulture);
                error = $"{p.Name}: '{v}' is not a settlement period (1 to 50; 46 or 50 on clock-change days)"; return null;
            case ParamKind.Integer:
                if (long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n.ToString(CultureInfo.InvariantCulture);
                error = $"{p.Name}: '{v}' is not a whole number"; return null;
            case ParamKind.Number:
                if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return x.ToString("R", CultureInfo.InvariantCulture);
                error = $"{p.Name}: '{v}' is not a number"; return null;
            case ParamKind.Boolean:
                if (bool.TryParse(v, out var b)) return b ? "true" : "false";
                error = $"{p.Name}: '{v}' is not true or false"; return null;
            case ParamKind.Enum or ParamKind.Format:
                var hit = p.Enum!.FirstOrDefault(e => string.Equals(e, v, StringComparison.OrdinalIgnoreCase));
                if (hit != null) return hit;
                error = $"{p.Name}: '{v}' is not one of {string.Join(", ", p.Enum!)}"; return null;
            default:
                return v;
        }
    }

    /// <summary>Builds the URL. <paramref name="format"/> overrides the format parameter (for the CSV export); it is ignored when the operation has none.</summary>
    public static BuiltRequest Build(CatalogOperation op, IReadOnlyDictionary<string, string?> values, string? format = null, string baseUrl = ElexonApi.BaseUrl)
    {
        var errors = new List<string>(); var query = new List<(string, string)>(); var path = new StringBuilder(op.Path);
        foreach (var p in op.Parameters)
        {
            string? raw = p.Name == "format" && p.In == "query" && format != null ? format : values.GetValueOrDefault(p.Name);
            var items = p.IsArray ? ParamKinds.Items(raw) : string.IsNullOrWhiteSpace(raw) ? Array.Empty<string>() : new[] { raw! };
            if (items.Count == 0) { if (p.Required) errors.Add($"{p.Name} is required"); continue; }
            var wire = new List<string>();
            foreach (var it in items) { var w = Format(p, it, out var err); if (err != null) errors.Add(err); else wire.Add(w!); }
            if (wire.Count == 0) continue;
            if (p.In == "path")
            {
                string token = "{" + p.Name + "}";
                if (!path.ToString().Contains(token)) { errors.Add($"path has no {token}"); continue; }
                path.Replace(token, Uri.EscapeDataString(string.Join(",", wire)));
            }
            else if (p.In == "query") foreach (var w in wire) query.Add((p.Name, w));
            else errors.Add($"{p.Name}: parameters in '{p.In}' are not supported");
        }
        string rel = path.ToString().TrimStart('/');
        if (rel.Contains('{')) errors.Add("path parameter missing: " + rel);
        // ':' is legal in a query (RFC 3986) and keeps date-times readable in the URL shown on the page
        string qs = string.Join("&", query.Select(q => Uri.EscapeDataString(q.Item1) + "=" + Uri.EscapeDataString(q.Item2).Replace("%3A", ":")));
        if (qs.Length > 0) rel += "?" + qs;
        return new BuiltRequest(rel, baseUrl.TrimEnd('/') + "/" + rel, query, errors);
    }
}

/// <summary>Starting values for an operation's parameter bar, so every page opens on a request the API accepts: today (UK settlement day) and the current
/// settlement period, the last 24 hours for date-time windows, json, and the spec's example for other required values. Optional parameters are left empty
/// (the API then applies its own default, usually the latest data) except the format. Heavy per-unit, per-period datasets get a one-hour or one-period window,
/// and metered datasets whose values arrive about 25 days after the day (B1610) start 25 days back (the archive harvester's rules).</summary>
public static class ParameterDefaults
{
    /// <summary>Per-unit, per-period datasets that are hundreds of thousands of rows a day.</summary>
    public static readonly IReadOnlySet<string> Heavy = new HashSet<string> { "B1610", "PN", "QPN", "MDB", "MDO", "TUDM", "UOU2T14D", "UOU2T3YW", "BOD", "MELS", "MILS", "BEB" };
    /// <summary>Metered datasets published after settlement (about 25 days behind).</summary>
    public static readonly IReadOnlySet<string> Settled = new HashSet<string> { "B1610" };
    public const int SettleLagDays = 25;

    public static bool IsHeavy(CatalogOperation op) => op.DatasetCodes.Any(Heavy.Contains);
    public static bool IsSettled(CatalogOperation op) => op.DatasetCodes.Any(Settled.Contains);

    /// <summary>Date-window pairs in the order the GDA archive harvester picks them (data date before publish or submission time).</summary>
    static readonly (string From, string To)[] WindowPriority = { ("from", "to"), ("settlementDateFrom", "settlementDateTo"), ("measurementDateTimeFrom", "measurementDateTimeTo"), ("publishDateTimeFrom", "publishDateTimeTo"), ("submissionDateTimeFrom", "submissionDateTimeTo") };

    static readonly (string From, string To)[] Pairs ={ ("from", "to"), ("fromDate", "toDate"), ("startDate", "endDate"), ("startTime", "endTime"), ("eventStart", "eventEnd") };

    /// <summary>The window partner of a parameter (X-From and X-To, from and to, ...), or null.</summary>
    public static (string From, string To)? PairOf(string name)
    {
        foreach (var (f, t) in Pairs) if (name == f || name == t) return (f, t);
        if (name.EndsWith("From", StringComparison.Ordinal)) return (name, name[..^4] + "To");
        if (name.EndsWith("To", StringComparison.Ordinal)) return (name[..^2] + "From", name);
        return null;
    }

    public static Dictionary<string, string?> For(CatalogOperation op, DateTime nowUtc)
    {
        var v = new Dictionary<string, string?>();
        nowUtc = new DateTime(nowUtc.Ticks - nowUtc.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);   // whole minutes
        bool heavy = IsHeavy(op), settled = IsSettled(op);
        var anchorUtc = settled ? nowUtc.AddDays(-SettleLagDays) : nowUtc;
        var (today, period) = SettlementTime.At(anchorUtc);
        var names = op.Parameters.Select(p => p.Name).ToHashSet();
        // a heavy dataset whose window is all optional still gets one (the API's own default can be very large): the first pair in the harvester's priority order
        var forced = new HashSet<string>();
        if (heavy && !op.Parameters.Any(q => q.Required && ParamKinds.Of(q) is ParamKind.Date or ParamKind.DateTime))
            foreach (var (f, t) in WindowPriority) if (names.Contains(f) && names.Contains(t)) { forced.Add(f); forced.Add(t); break; }
        var floorHalf = new DateTime(anchorUtc.Year, anchorUtc.Month, anchorUtc.Day, anchorUtc.Hour, anchorUtc.Minute >= 30 ? 30 : 0, 0, DateTimeKind.Utc);
        foreach (var p in op.Parameters)
        {
            var kind = ParamKinds.Of(p);
            if (kind == ParamKind.Format) { v[p.Name] = p.Enum!.Contains("json") ? "json" : p.Required ? p.Enum![0] : null; continue; }
            var pair = PairOf(p.Name); bool isPair = pair is { } pr && names.Contains(pr.From) && names.Contains(pr.To); bool isFrom = isPair && pair!.Value.From == p.Name;
            // a heavy dataset's optional period window is narrowed to the current period when its date window is set
            bool heavyPeriods = heavy && kind == ParamKind.SettlementPeriod && isPair && (forced.Count > 0 || op.Parameters.Any(q => q.Required && ParamKinds.Of(q) is ParamKind.Date or ParamKind.DateTime));
            if (!p.Required && !heavyPeriods && !forced.Contains(p.Name)) { v[p.Name] = null; continue; }
            string? val = kind switch
            {
                ParamKind.Date => RequestBuilder.Date(today),
                ParamKind.DateTime when p.Name.StartsWith("settlementDate", StringComparison.Ordinal) => RequestBuilder.Date(today),   // a settlement day, typed date-time by the spec
                ParamKind.DateTime when isPair => RequestBuilder.DateTimeUtc(isFrom ? (heavy ? anchorUtc.AddHours(-1) : anchorUtc.AddHours(-24)) : anchorUtc),
                ParamKind.DateTime => RequestBuilder.DateTimeUtc(floorHalf),
                ParamKind.SettlementPeriod when heavyPeriods || !isPair => Math.Min(period, SettlementTime.PeriodsInDay(today)).ToString(CultureInfo.InvariantCulture),
                ParamKind.SettlementPeriod => isFrom ? "1" : SettlementTime.PeriodsInDay(today).ToString(CultureInfo.InvariantCulture),
                ParamKind.Integer => IntegerDefault(p, today),
                ParamKind.Enum => p.Example?.FirstOrDefault(e => p.Enum!.Contains(e)) ?? p.Enum![0],
                ParamKind.Boolean => p.Example?.FirstOrDefault() is { } b && bool.TryParse(b, out var bb) ? (bb ? "true" : "false") : "false",
                _ => p.Example is { Count: > 0 } ex ? string.Join(",", ex) : p.Default,
            };
            if (p.IsArray && kind is ParamKind.Enum && p.Example is { Count: > 0 } ae) val = string.Join(",", ae.Where(e => p.Enum!.Contains(e)).DefaultIfEmpty(p.Enum![0]));
            v[p.Name] = val;
        }
        return v;
    }

    static string IntegerDefault(CatalogParameter p, DateOnly today)
    {
        string n = p.Name.ToLowerInvariant();
        if (n.Contains("triad")) return (today.Month >= 11 ? today.Year : today.Year - 1).ToString(CultureInfo.InvariantCulture);
        if (n.EndsWith("year")) return ISOWeek.GetYear(today.ToDateTime(TimeOnly.MinValue)).ToString(CultureInfo.InvariantCulture);
        if (n.EndsWith("week")) return ISOWeek.GetWeekOfYear(today.ToDateTime(TimeOnly.MinValue)).ToString(CultureInfo.InvariantCulture);
        return p.Example?.FirstOrDefault() ?? p.Default ?? "1";
    }
}
