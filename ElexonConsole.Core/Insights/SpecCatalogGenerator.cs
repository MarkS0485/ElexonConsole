using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace ElexonConsole.Insights;

/// <summary>Turns the Elexon Insights OpenAPI document into the catalog: every operation in document order with its parameters (as declared) and the
/// columns of its response rows (in schema order, with where the row array sits). Deterministic: the same spec bytes and source give the same catalog.
/// Used by ElexonConsole.CatalogGen to write ApiCatalog.json, and by the app's "API changes" page to read a newer spec it was asked to download.</summary>
public static class SpecCatalogGenerator
{
    static readonly string[] Methods = { "get", "put", "post", "delete", "patch", "head", "options" };

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public static ApiCatalogDoc Generate(byte[] specBytes, string sourceUrl, string retrieved)
    {
        using var doc = JsonDocument.Parse(specBytes, new JsonDocumentOptions { AllowTrailingCommas = false });
        var root = doc.RootElement;
        var schemas = root.TryGetProperty("components", out var comp) && comp.TryGetProperty("schemas", out var sc) ? sc : default;
        JsonElement Resolve(JsonElement s)
        {
            for (int i = 0; i < 20 && s.ValueKind == JsonValueKind.Object && s.TryGetProperty("$ref", out var r); i++) s = schemas.GetProperty(RefName(r.GetString()!));
            return s;
        }

        var ops = new List<CatalogOperation>();
        foreach (var path in root.GetProperty("paths").EnumerateObject())
            foreach (var m in path.Value.EnumerateObject())
            {
                if (!Methods.Contains(m.Name)) continue;
                var o = m.Value; string method = m.Name.ToUpperInvariant();
                var tags = o.TryGetProperty("tags", out var tg) ? tg.EnumerateArray().Select(t => t.GetString()!).ToList() : new List<string>();
                string summary = Str(o, "summary") ?? "";
                var prms = new List<CatalogParameter>();
                if (o.TryGetProperty("parameters", out var ps))
                    foreach (var p in ps.EnumerateArray()) prms.Add(Param(Resolve(p), Resolve));
                var (rowsAt, respSchema, cols, cts) = Response(o, Resolve);
                ops.Add(new CatalogOperation($"{method} {path.Name}", method, path.Name, tags.FirstOrDefault() ?? "(untagged)", tags, summary.Trim(), Str(o, "description"),
                    o.TryGetProperty("deprecated", out var dp) && dp.ValueKind == JsonValueKind.True, Codes(summary, path.Name), prms, rowsAt, respSchema, cols, cts));
            }
        var info = root.GetProperty("info");
        return new ApiCatalogDoc(new CatalogSource(sourceUrl, retrieved, Sha256(specBytes), Str(root, "openapi") ?? "", Str(info, "title") ?? "", Str(info, "version") ?? ""), ops.Count, ops);
    }

    static string RefName(string r) => r[(r.LastIndexOf('/') + 1)..];
    static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static string Scalar(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString()!,
        JsonValueKind.True => "true", JsonValueKind.False => "false",
        _ => v.GetRawText(),
    };

    static IReadOnlyList<string>? Values(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(Scalar).ToList() : new List<string> { Scalar(v) } : null;

    static CatalogParameter Param(JsonElement p, Func<JsonElement, JsonElement> resolve)
    {
        var s = p.TryGetProperty("schema", out var sch) ? resolve(sch) : default;
        string type = Str(s, "type") ?? "string";
        var items = type == "array" && s.TryGetProperty("items", out var it) ? resolve(it) : default;
        var en = Values(type == "array" ? items : s, "enum");
        var ex = Values(p, "example") ?? Values(s, "example");
        Dictionary<string, string>? limits = null;
        if (s.ValueKind == JsonValueKind.Object)
            foreach (var x in s.EnumerateObject().Where(x => x.Name.StartsWith("x-", StringComparison.Ordinal)))
                (limits ??= new())[x.Name] = Scalar(x.Value);
        return new CatalogParameter(Str(p, "name")!, Str(p, "in")!, type, Str(s, "format"), en,
            p.TryGetProperty("required", out var rq) && rq.ValueKind == JsonValueKind.True, s.ValueKind == JsonValueKind.Object && s.TryGetProperty("default", out var df) ? Scalar(df) : null,
            ex, Str(p, "description"), type == "array" ? Str(items, "type") ?? (items.ValueKind == JsonValueKind.Object && items.TryGetProperty("enum", out _) ? "string" : null) : null,
            type == "array" ? Str(items, "format") : null, limits);
    }

    static (string RowsAt, string? Schema, IReadOnlyList<CatalogColumn> Cols, IReadOnlyList<string> ContentTypes) Response(JsonElement o, Func<JsonElement, JsonElement> resolve)
    {
        if (!o.TryGetProperty("responses", out var rs) || !rs.TryGetProperty("200", out var ok) || !ok.TryGetProperty("content", out var content))
            return (CatalogOperation.RowsNone, null, Array.Empty<CatalogColumn>(), Array.Empty<string>());
        var cts = content.EnumerateObject().Select(c => c.Name).ToList();
        JsonElement schema = default;
        foreach (var ct in new[] { "application/json", "text/json", "text/plain" })
            if (content.TryGetProperty(ct, out var c) && c.TryGetProperty("schema", out schema)) break;
        if (schema.ValueKind != JsonValueKind.Object)   // XML-only operations (the legacy interop endpoints) still document their shape
            foreach (var c in content.EnumerateObject())
                if (c.Value.TryGetProperty("schema", out schema)) break;
        if (schema.ValueKind != JsonValueKind.Object || !schema.EnumerateObject().Any()) return (CatalogOperation.RowsNone, null, Array.Empty<CatalogColumn>(), cts);
        string? name = schema.TryGetProperty("$ref", out var rf) ? RefName(rf.GetString()!) : null;
        var r = resolve(schema);
        JsonElement item; string at;
        if (Str(r, "type") == "array") { at = CatalogOperation.RowsRoot; item = r.TryGetProperty("items", out var it) ? Named(it, ref name, resolve) : default; }
        else if (r.TryGetProperty("properties", out var props) && props.TryGetProperty("data", out var data) && Str(resolve(data), "type") == "array")
        { at = CatalogOperation.RowsData; item = resolve(data).TryGetProperty("items", out var it) ? Named(it, ref name, resolve) : default; }
        else { at = CatalogOperation.RowsObject; item = r; }
        return (at, name, Columns(item, resolve), cts);
    }

    static JsonElement Named(JsonElement items, ref string? name, Func<JsonElement, JsonElement> resolve)
    {
        if (items.TryGetProperty("$ref", out var rf)) name = RefName(rf.GetString()!);
        return resolve(items);
    }

    static IReadOnlyList<CatalogColumn> Columns(JsonElement item, Func<JsonElement, JsonElement> resolve)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("properties", out var props))
            return Str(item, "type") is { } t ? new[] { new CatalogColumn("(value)", t, Str(item, "format"), Str(item, "description"), false, null) } : Array.Empty<CatalogColumn>();
        var res = new List<CatalogColumn>();
        foreach (var p in props.EnumerateObject())
        {
            var v = p.Value; string? rf = null; var rv = v;
            if (v.TryGetProperty("$ref", out var r)) { rf = RefName(r.GetString()!); rv = resolve(v); }
            else if (v.TryGetProperty("allOf", out var all) && all.GetArrayLength() == 1 && all[0].TryGetProperty("$ref", out var r2)) { rf = RefName(r2.GetString()!); rv = resolve(all[0]); }
            string type = Str(v, "type") ?? Str(rv, "type") ?? "object";
            if (type == "array" && v.TryGetProperty("items", out var it)) rf = it.TryGetProperty("$ref", out var ir) ? RefName(ir.GetString()!) : Str(it, "type");
            bool nullable = (v.TryGetProperty("nullable", out var n) && n.ValueKind == JsonValueKind.True) || (rv.TryGetProperty("nullable", out var n2) && n2.ValueKind == JsonValueKind.True);
            res.Add(new CatalogColumn(p.Name, type, Str(v, "format") ?? Str(rv, "format"), Str(v, "description") ?? Str(rv, "description"), nullable, rf));
        }
        return res;
    }

    static readonly Regex Bracket = new(@"\(([^()]*)\)", RegexOptions.Compiled);
    static readonly Regex CodeTok = new(@"^[A-Z0-9][A-Z0-9_]{1,}$", RegexOptions.Compiled);

    /// <summary>Dataset codes for search: the /datasets/{CODE} segment, then upper-case codes in the summary's brackets ("(DATL / B0620)", "(NDF, TSDF)").</summary>
    static IReadOnlyList<string> Codes(string summary, string path)
    {
        var res = new List<string>();
        var seg = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int i = Array.IndexOf(seg, "datasets");
        if (i >= 0 && i + 1 < seg.Length && !seg[i + 1].StartsWith('{')) res.Add(seg[i + 1]);
        foreach (Match m in Bracket.Matches(summary))
            foreach (var tok in m.Groups[1].Value.Split(new[] { ',', '/', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (CodeTok.IsMatch(tok) && !res.Contains(tok)) res.Add(tok);
        return res;
    }
}
