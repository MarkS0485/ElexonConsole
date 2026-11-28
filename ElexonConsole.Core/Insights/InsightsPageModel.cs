namespace ElexonConsole.Insights;

/// <summary>One field of the parameter bar: the spec's parameter, how it is entered, and a hint (the spec's description, its limits, required or not).</summary>
public sealed record ParamField(CatalogParameter Parameter, ParamKind Kind, string Hint)
{
    public string Name => Parameter.Name;
    public bool Required => Parameter.Required;
}

/// <summary>The toolkit-free model of a generic Insights page: the operation, its parameter fields (the format parameter is kept for export, not shown) and
/// the entered values, starting from <see cref="ParameterDefaults"/>. The desktop page binds to this; tests build one for every operation.</summary>
public sealed class InsightsPageModel
{
    /// <summary>The operation as the page uses it: the spec's, with the curation's parameter corrections (<see cref="InsightsViews.Effective(CatalogOperation)"/>).</summary>
    public CatalogOperation Operation { get; }
    /// <summary>The operation exactly as the catalog (the spec) has it.</summary>
    public CatalogOperation Spec { get; }
    /// <summary>The curation that applies (window, corrections, notes, chart); empty for an operation without an entry.</summary>
    public ResolvedView View { get; }
    public IReadOnlyList<ParamField> Fields { get; }
    public Dictionary<string, string?> Values { get; private set; }

    public InsightsPageModel(CatalogOperation op, DateTime nowUtc)
    {
        Spec = op; View = InsightsViews.For(op); Operation = InsightsViews.Effective(op, View);
        Fields = Operation.Parameters.Where(p => ParamKinds.Of(p) != ParamKind.Format).Select(p => new ParamField(p, ParamKinds.Of(p), Hint(p))).ToList();
        Values = ParameterDefaults.For(op, nowUtc);
    }

    /// <summary>Lines shown on the page for the curation: each place where the live API requires something its spec does not say, then plain notes.</summary>
    public IReadOnlyList<string> PageNotes => View.Mismatches.Select(m => "Spec mismatch: " + m).Concat(View.Notes).ToList();

    public void Reset(DateTime nowUtc) => Values = ParameterDefaults.For(Spec, nowUtc);

    /// <summary>The JSON request shown on the page and fetched.</summary>
    public BuiltRequest Request() => RequestBuilder.Build(Operation, Values, Operation.Formats.Contains("json") ? "json" : null);
    /// <summary>The API's own CSV for the same parameters (only when the operation offers format=csv).</summary>
    public BuiltRequest? CsvRequest() => Operation.OffersCsv ? RequestBuilder.Build(Operation, Values, "csv") : null;
    public InsightsRequest ToRequest(string? format = null) => new(Operation, new Dictionary<string, string?>(Values), format ?? (Operation.Formats.Contains("json") ? "json" : null));

    static string Hint(CatalogParameter p)
    {
        var parts = new List<string> { $"{p.Name} ({p.In}, {(p.IsArray ? $"list of {p.ScalarType}" : p.Type)}{(p.ScalarFormat != null ? " " + p.ScalarFormat : "")}){(p.Required ? ", required" : ", optional")}" };
        if (!string.IsNullOrWhiteSpace(p.Description)) parts.Add(p.Description.Trim());
        if (p.Enum is { Count: > 0 }) parts.Add("one of: " + string.Join(", ", p.Enum));
        if (p.Example is { Count: > 0 }) parts.Add("example: " + string.Join(", ", p.Example));
        if (p.Limits != null) parts.AddRange(p.Limits.Select(kv => $"{kv.Key}: {kv.Value}"));
        if (ParamKinds.Of(p) == ParamKind.SettlementPeriod) parts.Add("settlement periods run 1 to 48, 46 or 50 on clock-change days");
        if (p.IsArray) parts.Add("several values: separate with commas");
        return string.Join("\n", parts);
    }

    /// <summary>What the rows table says when a request worked but returned no rows: the values that were asked for, and why it may be empty (metered data is
    /// published weeks after the day; event data such as notices may simply have none in the window).</summary>
    public static string EmptyText(CatalogOperation op, IReadOnlyDictionary<string, string?> values)
    {
        var asked = values.Where(kv => kv.Value != null && kv.Key != "format").Select(kv => $"{kv.Key} {kv.Value}").ToList();
        string head = "Elexon returned no rows" + (asked.Count > 0 ? " for " + string.Join(", ", asked.Take(6)) + (asked.Count > 6 ? ", ..." : "") : "") + ".";
        if (ParameterDefaults.IsSettled(op)) return head + $" Metered data such as {string.Join(", ", op.DatasetCodes)} is published about {ParameterDefaults.SettleLagDays} days after the settlement day, so recent days are empty.";
        if (op.Parameters.Count == 0) return head + " This endpoint takes no parameters, so there is nothing to change; try again later.";
        return head + " Some data (notices, messages, rare events) has no rows in many windows: try a wider window or an earlier day.";
    }

    /// <summary>A plain-English line for an HTTP failure, added under the API's own message: what the status usually means here.</summary>
    public static string? ErrorHint(int? status) => status switch
    {
        null => "No response: check the network connection, then REFRESH.",
        400 => "The API refused these parameters: its message above says which. Some endpoints need parameters, or narrower windows, that the spec does not mention.",
        404 => "Not found: for a path with a value in it (a date, a period, a code), check that value.",
        429 => "Rate limited: wait a minute, then REFRESH.",
        >= 500 => "An error on Elexon's side, not in the request: try again later.",
        _ => null,
    };

    /// <summary>Operations matching every word of the query in their dataset codes, path, summary or tag (case-insensitive). An empty query matches all.</summary>
    public static IEnumerable<CatalogOperation> Search(IEnumerable<CatalogOperation> ops, string? query)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return ops.Where(o => words.All(w => o.DatasetCodes.Any(c => c.Contains(w, StringComparison.OrdinalIgnoreCase)) || o.Path.Contains(w, StringComparison.OrdinalIgnoreCase)
            || o.Summary.Contains(w, StringComparison.OrdinalIgnoreCase) || o.Tag.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }
}
