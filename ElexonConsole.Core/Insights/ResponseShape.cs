using System.Globalization;
using System.Text.Json;
using ElexonConsole.Metrics;

namespace ElexonConsole.Insights;

/// <summary>What a response column is for when the rows are charted: a time, a numeric series, a categorical key (one series per value), an identifier or
/// counter that is a number but not a measurement (settlementPeriod, revision numbers, ids), or text.</summary>
public enum ColumnRole { Time, Numeric, Key, Id, Text }

/// <summary>How the time of a row is read: an instant (an ISO date-time, UTC), a settlement day and period (the UK settlement calendar: the day is a
/// Europe/London local day, period 1 starts at local midnight, 46 or 50 periods on clock-change days), a day (local midnight of a UK date) or an ISO week.</summary>
public enum TimeKind { Instant, SettlementPeriod, Day, IsoWeek }

/// <summary>One column and its role. <see cref="Type"/> is the spec's type, or the JSON value kind seen in the rows for a column the spec does not list.</summary>
public sealed record ShapeColumn(string Name, ColumnRole Role, string Type);

/// <summary>The time axis: <see cref="Column"/> is the time column (the date for a settlement-period or ISO-week axis), <see cref="Second"/> the period or week column.</summary>
public sealed record TimeAxis(TimeKind Kind, string Column, string? Second = null)
{
    public string Label => Kind switch
    {
        TimeKind.SettlementPeriod => $"{Column} + {Second}",
        TimeKind.IsoWeek => $"{Column} + {Second} (ISO week)",
        _ => Column,
    };
}

/// <summary>The chartable shape of an operation's response: each column's role, the time axis (if any), the numeric columns and the categorical key
/// columns in priority order. Built from the catalog's response columns (<see cref="Of(CatalogOperation)"/>) and refined with the rows of a response
/// (<see cref="Of(CatalogOperation, IReadOnlyList{JsonElement}, IReadOnlyList{string})"/>: columns the spec does not list are typed from their values,
/// numeric columns with no number in any row are dropped). Pure: no I/O, BCL only.</summary>
public sealed record ResponseShape(IReadOnlyList<ShapeColumn> Columns, TimeAxis? Time, IReadOnlyList<string> Numeric, IReadOnlyList<string> Keys)
{
    /// <summary>Instant columns that make a time axis, best first. startTime is the API's own UTC start of the period, so it beats the settlement-day pair.</summary>
    static readonly string[] InstantAxis = { "startTime", "measurementTime", "time", "timeFrom", "settlementPeriodStartDateTime", "halfHourEndTime", "eventStartTime", "publishingPeriodCommencingTime", "acceptanceTime", "notificationTime" };
    /// <summary>Day columns that make a time axis, best first (after the settlement day and period pair).</summary>
    static readonly string[] DayAxis = { "forecastDate", "measurementDate", "settlementDate", "weekStartDate", "forecastWeekCommencingDate", "effectiveFrom" };
    static readonly (string Year, string Week)[] WeekAxis = { ("year", "week"), ("forecastYear", "forecastWeek"), ("year", "calendarWeekNumber") };

    /// <summary>Categorical keys, best first: a chart draws one series per value of the first of these that varies in the rows.</summary>
    public static readonly IReadOnlyList<string> KeyPriority = new[]
    {
        "fuelType", "psrType", "interconnectorName", "interconnectorId", "boundary", "bmUnit", "nationalGridBmUnit", "elexonBmUnit", "ngcBmUnit", "dataProvider",
        "flowDirection", "bidOffer", "priceDirection", "tradeDirection", "businessType", "gspGroupId", "biddingZone", "region", "systemZone", "recordType",
        "settlementRunType", "runType", "warningType", "assetType", "eventType", "unavailabilityType", "bmUnitType", "service", "dataset",
    };

    /// <summary>Numbers that are counters or identifiers, not measurements.</summary>
    static readonly HashSet<string> IdNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "settlementPeriod", "settlementPeriodFrom", "settlementPeriodTo", "year", "week", "month", "forecastYear", "forecastWeek", "forecastMonth", "calendarWeekNumber",
        "revisionNumber", "documentRevisionNumber", "id", "pairId", "bidOfferPairId", "acceptanceNumber", "acceptanceId", "runNumber", "notificationSequence",
        "instructionSequence", "sequenceNumber", "settlementPeriodDuration", "periodMin", "periodMax", "settlementPeriodOfMostRecentData", "status",
        "clearedDefaultSettlementPeriod", "enteredDefaultSettlementPeriod", "creditDefaultLevel", "level",
    };

    /// <summary>The value column a chart starts on: the exact names first, then names containing these words, then the first numeric column.</summary>
    static readonly string[] PreferExact = { "quantity", "generation", "demand", "price", "volume", "frequency", "temperature", "levelFrom", "outputUsable", "margin", "surplus", "imbalance", "value" };
    static readonly string[] PreferContains = { "demand", "generation", "usage", "price", "volume", "margin", "surplus", "capacity" };

    /// <summary>Every column (or pair) that can place a row in time, best first; <see cref="Time"/> is the first. An evolution response repeats one target time and varies its publishTime: the chart then falls back to the next axis whose times vary.</summary>
    public IReadOnlyList<TimeAxis> TimeCandidates { get; init; } = Array.Empty<TimeAxis>();

    public bool HasTime => Time != null;
    public ColumnRole RoleOf(string column) => Columns.FirstOrDefault(c => c.Name == column)?.Role ?? ColumnRole.Text;

    /// <summary>Why this shape cannot be charted, or null when it can (a time axis or a categorical key, and a numeric column).</summary>
    public string? NoChartReason =>
        Numeric.Count == 0 ? "the response has no numeric column to chart"
        : Time == null && Keys.Count == 0 ? "the response has no time or category column to chart against"
        : null;

    /// <summary>The numeric column to plot first.</summary>
    public string? DefaultNumeric => PreferredNumeric(Numeric);

    public static string? PreferredNumeric(IReadOnlyList<string> numeric)
    {
        foreach (var p in PreferExact) { var hit = numeric.FirstOrDefault(n => n.Equals(p, StringComparison.OrdinalIgnoreCase)); if (hit != null) return hit; }
        // among names containing a word, a total or average before a minimum or maximum (buyPriceAverage before buyPriceMinimum)
        static bool Extreme(string n) => n.Contains("Minimum", StringComparison.OrdinalIgnoreCase) || n.Contains("Maximum", StringComparison.OrdinalIgnoreCase) || n.EndsWith("Min", StringComparison.Ordinal) || n.EndsWith("Max", StringComparison.Ordinal);
        foreach (var p in PreferContains) { var hit = numeric.Where(n => n.Contains(p, StringComparison.OrdinalIgnoreCase)).OrderBy(Extreme).FirstOrDefault(); if (hit != null) return hit; }
        return numeric.Count > 0 ? numeric[0] : null;
    }

    /// <summary>The shape from the catalog's response columns alone (before any data).</summary>
    public static ResponseShape Of(CatalogOperation op) => Build(op.Columns.Select(c => new ShapeColumn(c.Name, Classify(c.Name, c.Type, c.Format), c.Type)).ToList(), op.Columns);

    /// <summary>The shape of a response: the catalog's columns, plus the columns found in the rows (typed from their values), keeping only numeric
    /// columns that have a number in some row.</summary>
    public static ResponseShape Of(CatalogOperation op, IReadOnlyList<JsonElement> rows, IReadOnlyList<string> columns)
    {
        var spec = op.Columns.ToDictionary(c => c.Name);
        var cols = new List<ShapeColumn>();
        foreach (var name in columns)
        {
            if (spec.TryGetValue(name, out var c)) { cols.Add(new ShapeColumn(name, Classify(name, c.Type, c.Format), c.Type)); continue; }
            var (type, format) = Infer(rows, name);
            cols.Add(new ShapeColumn(name, Classify(name, type, format), type));
        }
        // a numeric column that is empty in every row is not a series; a spec date-time that is text in the rows is not a time
        var numericWithData = new HashSet<string>(cols.Where(c => c.Role == ColumnRole.Numeric && rows.Any(r => Number(r, c.Name) != null)).Select(c => c.Name));
        cols = cols.Select(c => c.Role == ColumnRole.Numeric && !numericWithData.Contains(c.Name) ? c with { Role = ColumnRole.Text } : c).ToList();
        return Build(cols, op.Columns, rows);
    }

    static ResponseShape Build(List<ShapeColumn> cols, IReadOnlyList<CatalogColumn> spec, IReadOnlyList<JsonElement>? rows = null)
    {
        var byName = cols.ToDictionary(c => c.Name);
        bool Is(string n, ColumnRole r) => byName.TryGetValue(n, out var c) && c.Role == r;
        // every candidate axis, best first; the first is the axis, the others are tried by the chart when the first holds one time only
        var cands = new List<TimeAxis>();
        foreach (var n in InstantAxis) if (Is(n, ColumnRole.Time) && IsInstantCol(byName[n], spec)) cands.Add(new TimeAxis(TimeKind.Instant, n));
        if (Is("settlementDate", ColumnRole.Time) && byName.ContainsKey("settlementPeriod")) cands.Add(new TimeAxis(TimeKind.SettlementPeriod, "settlementDate", "settlementPeriod"));
        foreach (var n in DayAxis) if (Is(n, ColumnRole.Time)) cands.Add(new TimeAxis(TimeKind.Day, n));
        foreach (var (y, w) in WeekAxis) if (byName.ContainsKey(y) && byName.ContainsKey(w)) cands.Add(new TimeAxis(TimeKind.IsoWeek, y, w));
        if (Is("publishTime", ColumnRole.Time)) cands.Add(new TimeAxis(TimeKind.Instant, "publishTime"));
        foreach (var c in cols.Where(c => c.Role == ColumnRole.Time && IsInstantCol(c, spec))) cands.Add(new TimeAxis(TimeKind.Instant, c.Name));
        foreach (var c in cols.Where(c => c.Role == ColumnRole.Time && !IsInstantCol(c, spec))) cands.Add(new TimeAxis(TimeKind.Day, c.Name));
        cands = cands.DistinctBy(a => (a.Kind, a.Column, a.Second)).ToList();
        if (rows is { Count: > 0 }) cands = cands.Where(a => rows.Any(r => TryTimeOf(a, r, out _))).ToList();   // only axes some row can be placed on
        TimeAxis? axis = cands.FirstOrDefault();
        var numeric = cols.Where(c => c.Role == ColumnRole.Numeric).Select(c => c.Name).ToList();
        var keys = cols.Where(c => c.Role == ColumnRole.Key).Select(c => c.Name).OrderBy(KeyRank).ToList();
        return new ResponseShape(cols, axis, numeric, keys) { TimeCandidates = cands };
    }

    static int KeyRank(string name) { int i = KeyPriority.ToList().FindIndex(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)); return i < 0 ? KeyPriority.Count : i; }

    static bool IsInstantCol(ShapeColumn c, IReadOnlyList<CatalogColumn> spec)
    {
        var s = spec.FirstOrDefault(x => x.Name == c.Name);
        return s == null ? c.Type == "date-time" : s.Format == "date-time";
    }

    /// <summary>The role of a column from its name and its spec type and format.</summary>
    public static ColumnRole Classify(string name, string type, string? format)
    {
        if (type == "string" && format is "date-time" or "date") return ColumnRole.Time;
        if (type is "date-time" or "date") return ColumnRole.Time;   // inferred from the values of a column the spec does not list
        if (type is "integer" or "number")
        {
            if (IdNames.Contains(name) || name.EndsWith("Id", StringComparison.Ordinal) || name.EndsWith("ID", StringComparison.Ordinal) || name.EndsWith("Number", StringComparison.Ordinal) || name.EndsWith("Sequence", StringComparison.Ordinal))
                return name.Equals("level", StringComparison.OrdinalIgnoreCase) ? ColumnRole.Key : ColumnRole.Id;
            return ColumnRole.Numeric;
        }
        if (type == "string" && (KeyPriority.Contains(name, StringComparer.OrdinalIgnoreCase) || (name.EndsWith("Type", StringComparison.Ordinal) && name.Length > 4))) return ColumnRole.Key;
        return ColumnRole.Text;
    }

    /// <summary>The type of a column the spec does not list, from the first non-null values in the rows: "number", "date-time", "date", "string", or "object".</summary>
    static (string Type, string? Format) Infer(IReadOnlyList<JsonElement> rows, string name)
    {
        foreach (var r in rows.Take(200))
        {
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty(name, out var v)) continue;
            switch (v.ValueKind)
            {
                case JsonValueKind.Number: return ("number", null);
                case JsonValueKind.True or JsonValueKind.False: return ("boolean", null);
                case JsonValueKind.Object or JsonValueKind.Array: return ("object", null);
                case JsonValueKind.String:
                    var s = v.GetString() ?? "";
                    if (s.Length >= 16 && s[10] == 'T' && ParseInstant(s, out _)) return ("date-time", null);
                    if (s.Length == 10 && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return ("date", null);
                    return ("string", null);
            }
        }
        return ("string", null);
    }

    /// <summary>A cell as a number: a JSON number, or a string holding one; null when missing or not a number.</summary>
    public static double? Number(JsonElement row, string column)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(column, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.IsFinite(x)) return x;
        return null;
    }

    /// <summary>A cell as a category label: text as published, numbers and booleans as their JSON text; null when missing or empty.</summary>
    public static string? Text(JsonElement row, string column)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(column, out var v)) return null;
        var s = v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Null or JsonValueKind.Undefined => null, _ => v.GetRawText() };
        return string.IsNullOrEmpty(s) ? null : s;
    }

    static bool ParseInstant(string s, out DateTime utc) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);

    static bool ParseDay(string s, out DateOnly d) => DateOnly.TryParseExact(s.Length >= 10 ? s[..10] : s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    /// <summary>The UTC time of a row on this shape's axis.</summary>
    public bool TryTime(JsonElement row, out DateTime utc) { utc = default; return Time != null && TryTimeOf(Time, row, out utc); }

    /// <summary>The UTC time of a row on an axis: instants as published (UTC), settlement day + period via the UK settlement calendar (46/50 periods on
    /// clock-change days), days at UK local midnight, ISO weeks at the Monday's UK local midnight.</summary>
    public static bool TryTimeOf(TimeAxis axis, JsonElement row, out DateTime utc)
    {
        utc = default;
        var s = Text(row, axis.Column); if (s == null) return false;
        switch (axis.Kind)
        {
            case TimeKind.Instant:
                return ParseInstant(s, out utc);
            case TimeKind.SettlementPeriod:
            {
                if (!ParseDay(s, out var d) || Number(row, axis.Second!) is not { } p || p < 1 || p > 50 || p != Math.Floor(p)) return false;
                if (p > SettlementTime.PeriodsInDay(d)) return false;
                utc = SettlementTime.PeriodStartUtc(d, (int)p); return true;
            }
            case TimeKind.Day:
            {
                if (!ParseDay(s, out var d)) return false;
                utc = SettlementTime.MidnightUtc(d); return true;
            }
            case TimeKind.IsoWeek:
            {
                if (Number(row, axis.Column) is not { } y || Number(row, axis.Second!) is not { } w || y < 1900 || y > 2200 || w < 1 || w > 53) return false;
                try { utc = SettlementTime.MidnightUtc(DateOnly.FromDateTime(ISOWeek.ToDateTime((int)y, (int)w, DayOfWeek.Monday))); return true; }
                catch (ArgumentOutOfRangeException) { return false; }
            }
        }
        return false;
    }
}
