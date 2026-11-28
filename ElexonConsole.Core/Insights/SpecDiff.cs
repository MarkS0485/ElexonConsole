using System.Text;

namespace ElexonConsole.Insights;

/// <summary>What kind of change: something present only in the newer spec, only in the older one, or in both with different details.</summary>
public enum ChangeKind { Added, Removed, Changed }

/// <summary>One change inside an operation. <see cref="Area"/> is "operation" (summary, description, tag, deprecated, row shape, content types), "parameter"
/// or "column"; <see cref="Name"/> is the parameter or column name (empty for the operation itself); <see cref="Detail"/> says what differs, in words
/// ("type string -> integer", "now required", "description changed").</summary>
public sealed record SpecChange(string Area, ChangeKind Kind, string Name, string Detail);

/// <summary>One operation present in both specs whose details differ.</summary>
public sealed record OperationDiff(CatalogOperation Old, CatalogOperation New, IReadOnlyList<SpecChange> Changes)
{
    public string Id => New.Id;
    /// <summary>Whether anything other than descriptive text changed (parameters, columns, types, required flags, row shape).</summary>
    public bool Structural => Changes.Any(c => c.Detail != SpecDiff.DescriptionChanged && c.Detail != SpecDiff.SummaryChanged);
}

/// <summary>The difference between two catalogs (typically the embedded one and one generated from a newer download of the spec).</summary>
public sealed record ApiDiff(CatalogSource OldSource, CatalogSource NewSource, IReadOnlyList<CatalogOperation> Added, IReadOnlyList<CatalogOperation> Removed,
    IReadOnlyList<OperationDiff> Changed, int OldCount, int NewCount)
{
    /// <summary>True when the two specs describe the same operations, parameters and columns (descriptions included).</summary>
    public bool Same => Added.Count == 0 && Removed.Count == 0 && Changed.Count == 0;
    /// <summary>True when the spec document is byte-for-byte the one the catalog was made from.</summary>
    public bool SameDocument => string.Equals(OldSource.Sha256, NewSource.Sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>One line: counts of added, removed and changed operations.</summary>
    public string Summary =>
        Same ? (SameDocument ? $"No changes: the spec is the one the catalog was made from ({NewCount} operations)." : $"No changes to operations, parameters or columns ({NewCount} operations); the document differs only in ways the catalog does not record.")
        : $"{Added.Count} operation{(Added.Count == 1 ? "" : "s")} added, {Removed.Count} removed, {Changed.Count} changed ({Changed.Count(c => c.Structural)} in parameters, columns or types; {Changed.Count(c => !c.Structural)} in descriptions only). {OldCount} -> {NewCount} operations.";

    /// <summary>The whole diff as plain text (the "API changes" page's copy text and the generator's --diff output).</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Catalog: {OldSource.Url} retrieved {OldSource.Retrieved}, sha256 {OldSource.Sha256}, {OldCount} operations");
        sb.AppendLine($"Spec:    {NewSource.Url} retrieved {NewSource.Retrieved}, sha256 {NewSource.Sha256}, {NewCount} operations");
        sb.AppendLine(Summary);
        if (Added.Count > 0) { sb.AppendLine().AppendLine($"ADDED ({Added.Count})"); foreach (var o in Added) sb.AppendLine($"  + {o.Id}  [{o.Tag}]  {o.Summary}"); }
        if (Removed.Count > 0) { sb.AppendLine().AppendLine($"REMOVED ({Removed.Count})"); foreach (var o in Removed) sb.AppendLine($"  - {o.Id}  [{o.Tag}]  {o.Summary}"); }
        if (Changed.Count > 0)
        {
            sb.AppendLine().AppendLine($"CHANGED ({Changed.Count})");
            foreach (var d in Changed)
            {
                sb.AppendLine($"  * {d.Id}");
                foreach (var c in d.Changes) sb.AppendLine("      " + SpecDiff.Line(c));
            }
        }
        return sb.ToString().Replace("\r\n", "\n");
    }
}

/// <summary>Compares two catalogs operation by operation (by id, "GET /path"): operations added and removed, and for the operations in both, the
/// parameters and response columns added, removed or changed (type, format, required, allowed values, default, location, description), plus the
/// operation's own summary, description, tag, deprecated flag, row shape and content types. Example values are not compared (the spec moves its example
/// dates forward between releases). Pure: no network, no files.</summary>
public static class SpecDiff
{
    public const string DescriptionChanged = "description changed", SummaryChanged = "summary changed";

    /// <summary>The changes as one readable line: "+ parameter bmUnit (string, optional)", "* column quantity: type integer -> number".</summary>
    public static string Line(SpecChange c)
    {
        string sign = c.Kind switch { ChangeKind.Added => "+", ChangeKind.Removed => "-", _ => "*" };
        return c.Area == "operation" ? $"{sign} {c.Detail}" : $"{sign} {c.Area} {c.Name}{(c.Detail.Length > 0 ? (c.Kind == ChangeKind.Changed ? ": " : " ") + c.Detail : "")}";
    }

    public static ApiDiff Compare(ApiCatalogDoc older, ApiCatalogDoc newer)
    {
        var oldById = older.Operations.GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var newById = newer.Operations.GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var added = newer.Operations.Where(o => !oldById.ContainsKey(o.Id)).ToList();
        var removed = older.Operations.Where(o => !newById.ContainsKey(o.Id)).ToList();
        var changed = new List<OperationDiff>();
        foreach (var n in newer.Operations)
        {
            if (!oldById.TryGetValue(n.Id, out var o)) continue;
            var ch = Operation(o, n);
            if (ch.Count > 0) changed.Add(new OperationDiff(o, n, ch));
        }
        return new ApiDiff(older.Source, newer.Source, added, removed, changed, older.Operations.Count, newer.Operations.Count);
    }

    /// <summary>The changes between two versions of one operation, operation-level first, then parameters (in the newer spec's order, removed ones last),
    /// then columns (likewise).</summary>
    public static IReadOnlyList<SpecChange> Operation(CatalogOperation o, CatalogOperation n)
    {
        var res = new List<SpecChange>();
        void Op(string detail) => res.Add(new SpecChange("operation", ChangeKind.Changed, "", detail));
        if (o.Summary != n.Summary) Op(SummaryChanged);
        if (Norm(o.Description) != Norm(n.Description)) Op(DescriptionChanged);
        if (o.Tag != n.Tag) Op($"tag {o.Tag} -> {n.Tag}");
        if (o.Deprecated != n.Deprecated) Op(n.Deprecated ? "now deprecated" : "no longer deprecated");
        if (o.RowsAt != n.RowsAt) Op($"rows {o.RowsAt} -> {n.RowsAt}");
        if (o.ResponseSchema != n.ResponseSchema) Op($"response schema {o.ResponseSchema ?? "(none)"} -> {n.ResponseSchema ?? "(none)"}");
        if (!o.ContentTypes.SequenceEqual(n.ContentTypes)) Op($"content types {List(o.ContentTypes)} -> {List(n.ContentTypes)}");

        string PKey(CatalogParameter p) => p.In + ":" + p.Name;
        var op = o.Parameters.GroupBy(PKey).ToDictionary(g => g.Key, g => g.First());
        var np = n.Parameters.GroupBy(PKey).ToDictionary(g => g.Key, g => g.First());
        foreach (var p in n.Parameters)
        {
            if (!op.TryGetValue(PKey(p), out var q)) { res.Add(new SpecChange("parameter", ChangeKind.Added, p.Name, $"({ParamType(p)}, {p.In}, {(p.Required ? "required" : "optional")})")); continue; }
            var d = new List<string>();
            if (ParamType(q) != ParamType(p)) d.Add($"type {ParamType(q)} -> {ParamType(p)}");
            if (q.Required != p.Required) d.Add(p.Required ? "now required" : "now optional");
            if (!Same(q.Enum, p.Enum)) d.Add(EnumChange(q.Enum, p.Enum));
            if (q.Default != p.Default) d.Add($"default {q.Default ?? "(none)"} -> {p.Default ?? "(none)"}");
            if (!SameLimits(q.Limits, p.Limits)) d.Add($"limits {Limits(q.Limits)} -> {Limits(p.Limits)}");
            if (Norm(q.Description) != Norm(p.Description)) d.Add(DescriptionChanged);
            if (d.Count > 0) res.Add(new SpecChange("parameter", ChangeKind.Changed, p.Name, string.Join("; ", d)));
        }
        foreach (var q in o.Parameters) if (!np.ContainsKey(PKey(q))) res.Add(new SpecChange("parameter", ChangeKind.Removed, q.Name, $"({ParamType(q)}, {q.In})"));

        var oc = o.Columns.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First());
        var nc = n.Columns.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First());
        foreach (var c in n.Columns)
        {
            if (!oc.TryGetValue(c.Name, out var q)) { res.Add(new SpecChange("column", ChangeKind.Added, c.Name, $"({ColType(c)})")); continue; }
            var d = new List<string>();
            if (ColType(q) != ColType(c)) d.Add($"type {ColType(q)} -> {ColType(c)}");
            if (q.Nullable != c.Nullable) d.Add(c.Nullable ? "now nullable" : "no longer nullable");
            if (Norm(q.Description) != Norm(c.Description)) d.Add(DescriptionChanged);
            if (d.Count > 0) res.Add(new SpecChange("column", ChangeKind.Changed, c.Name, string.Join("; ", d)));
        }
        foreach (var q in o.Columns) if (!nc.ContainsKey(q.Name)) res.Add(new SpecChange("column", ChangeKind.Removed, q.Name, $"({ColType(q)})"));
        // the same columns in a new order matter too: the table shows them in schema order
        if (res.All(c => c.Area != "column") && !o.Columns.Select(c => c.Name).SequenceEqual(n.Columns.Select(c => c.Name))) Op("column order changed");
        return res;
    }

    /// <summary>A parameter's type in words: "string date", "list of string", "integer int32".</summary>
    public static string ParamType(CatalogParameter p) => (p.IsArray ? "list of " : "") + p.ScalarType + (p.ScalarFormat != null ? " " + p.ScalarFormat : "");

    /// <summary>A column's type in words: "number double", "array of Foo", "object Bar".</summary>
    public static string ColType(CatalogColumn c) => c.Type + (c.Format != null ? " " + c.Format : "") + (c.Ref != null ? (c.Type == "array" ? " of " : " ") + c.Ref : "");

    static string Norm(string? s) => string.Join(" ", (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    static string List(IReadOnlyList<string> l) => l.Count == 0 ? "(none)" : string.Join(", ", l);
    static bool Same(IReadOnlyList<string>? a, IReadOnlyList<string>? b) => (a ?? Array.Empty<string>()).SequenceEqual(b ?? Array.Empty<string>());
    static bool SameLimits(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string>? b) => Limits(a) == Limits(b);
    static string Limits(IReadOnlyDictionary<string, string>? l) => l is not { Count: > 0 } ? "(none)" : string.Join(", ", l.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));

    static string EnumChange(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
    {
        var x = a ?? Array.Empty<string>(); var y = b ?? Array.Empty<string>();
        if (x.Count == 0) return "now limited to " + List(y);
        if (y.Count == 0) return "no longer limited to a list of values";
        var plus = y.Except(x).ToList(); var minus = x.Except(y).ToList();
        var parts = new List<string>();
        if (plus.Count > 0) parts.Add("values added " + string.Join(", ", plus));
        if (minus.Count > 0) parts.Add("values removed " + string.Join(", ", minus));
        return parts.Count > 0 ? string.Join("; ", parts) : "values reordered";
    }
}

/// <summary>The "Check for API changes" action: downloads the live OpenAPI document (only when asked; nothing calls it on its own), turns it into a
/// catalog with <see cref="SpecCatalogGenerator"/> and compares it with the embedded catalog.</summary>
public static class SpecCheck
{
    /// <summary>The live OpenAPI document of the Elexon Insights API.</summary>
    public const string LiveSpecUrl = "https://data.elexon.co.uk/swagger/v1/swagger.json";

    static readonly Lazy<HttpClient> Http = new(() =>
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(90) };
        h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ElexonConsole/1.0");
        return h;
    });

    /// <summary>Downloads the spec. Throws on a network error or a non-2xx status (the page shows the message).</summary>
    public static async Task<byte[]> DownloadAsync(string url, CancellationToken ct)
    {
        using var resp = await Http.Value.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase} from {url}");
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Compares spec bytes (downloaded or from a file) with a catalog (the embedded one by default).</summary>
    public static ApiDiff Compare(byte[] specBytes, string sourceUrl, DateTime retrievedUtc, ApiCatalogDoc? catalog = null) =>
        SpecDiff.Compare(catalog ?? ApiCatalog.Document, SpecCatalogGenerator.Generate(specBytes, sourceUrl, retrievedUtc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
}
