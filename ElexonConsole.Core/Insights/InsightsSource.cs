using System.Text.Json;
using ElexonConsole.Elexon;

namespace ElexonConsole.Insights;

/// <summary>One request for an operation: the entered parameter values and, for the CSV export, a format override.</summary>
public sealed record InsightsRequest(CatalogOperation Operation, IReadOnlyDictionary<string, string?> Values, string? Format = null)
{
    public BuiltRequest Build(string baseUrl = ElexonApi.BaseUrl) => RequestBuilder.Build(Operation, Values, Format, baseUrl);
}

/// <summary>What a source returns for one request: the provenance (operation id, parameters, URL, fetch time, HTTP status, which source answered), the
/// raw body exactly as published, and the rows and columns read from it. This record is what an archive would store; rows can be re-read from
/// <see cref="Raw"/> at any time with <see cref="ResponseRows.Read"/>.</summary>
public sealed record InsightsResult(
    string OperationId, IReadOnlyDictionary<string, string?> Parameters, string Url, DateTime FetchedUtc, int? HttpStatus, string? ContentType, string Raw,
    string Source, string? Error, string? Note, IReadOnlyList<JsonElement> Rows, IReadOnlyList<string> Columns)
{
    public bool Ok => Error == null;
}

/// <summary>Where generic pages get data. The live Elexon API is the first implementation; an archive (database, or the GDA Parquet lake) or a
/// "cache then API" source can be added behind the same interface without touching any page.</summary>
public interface IInsightsSource
{
    /// <summary>Short name shown as provenance ("Elexon Insights", "offline", ...).</summary>
    string Name { get; }
    Task<InsightsResult> FetchAsync(InsightsRequest request, CancellationToken ct);
}

/// <summary>Reads rows and columns out of a response body using the catalog's row location, falling back to the common shapes (bare array, {data:[...]},
/// one object) when the body differs from the spec.</summary>
public static class ResponseRows
{
    public static (IReadOnlyList<JsonElement> Rows, IReadOnlyList<string> Columns, string? Note) Read(CatalogOperation op, string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return (Array.Empty<JsonElement>(), op.Columns.Select(c => c.Name).ToList(), "empty response body");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(body); }
        catch (JsonException) { return (Array.Empty<JsonElement>(), op.Columns.Select(c => c.Name).ToList(), "the response is not JSON; it is shown as published"); }
        using (doc)
        {
            var root = doc.RootElement; JsonElement arr = default; bool single = false; string? note = null;
            if (op.RowsAt == CatalogOperation.RowsData && root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array) arr = d;
            else if (op.RowsAt == CatalogOperation.RowsRoot && root.ValueKind == JsonValueKind.Array) arr = root;
            else if (op.RowsAt == CatalogOperation.RowsObject && root.ValueKind == JsonValueKind.Object) single = true;
            else
            {
                if (root.ValueKind == JsonValueKind.Array) arr = root;
                else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d2) && d2.ValueKind == JsonValueKind.Array) arr = d2;
                else single = true;
                if (op.RowsAt != CatalogOperation.RowsNone) note = $"the response shape differs from the spec (expected rows at '{op.RowsAt}')";
            }
            var rows = single ? new List<JsonElement> { root.Clone() } : arr.EnumerateArray().Select(e => e.Clone()).ToList();
            var cols = op.Columns.Select(c => c.Name).ToList();
            if (rows.Any(r => r.ValueKind != JsonValueKind.Object)) { if (!cols.Contains("(value)")) cols.Add("(value)"); }
            foreach (var r in rows.Where(r => r.ValueKind == JsonValueKind.Object).Take(500))
                foreach (var p in r.EnumerateObject()) if (!cols.Contains(p.Name)) cols.Add(p.Name);   // fields the spec does not list are shown after the spec's, as published
            return (rows, cols, note);
        }
    }

    /// <summary>A cell as published: strings unquoted, numbers as their JSON text (never re-rounded), null and missing as empty, nested values as compact JSON.</summary>
    public static string Cell(JsonElement row, string column)
    {
        JsonElement v;
        if (column == "(value)" && row.ValueKind != JsonValueKind.Object) v = row;
        else if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(column, out v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
            _ => v.GetRawText(),
        };
    }

    /// <summary>The API's error message from an error body ({"title":..,"errors":{..}} or {"message":..}), or a cut-down body.</summary>
    public static string ErrorText(string body)
    {
        try
        {
            using var d = JsonDocument.Parse(body); var r = d.RootElement; var parts = new List<string>();
            if (r.ValueKind == JsonValueKind.Object)
            {
                foreach (var k in new[] { "title", "message", "error", "detail" }) if (r.TryGetProperty(k, out var t) && t.ValueKind == JsonValueKind.String) parts.Add(t.GetString()!);
                if (r.TryGetProperty("errors", out var es) && es.ValueKind == JsonValueKind.Object)
                    foreach (var e in es.EnumerateObject()) parts.Add($"{e.Name}: {(e.Value.ValueKind == JsonValueKind.Array ? string.Join(" ", e.Value.EnumerateArray().Select(x => x.ToString())) : e.Value.ToString())}");
            }
            if (parts.Count > 0) return string.Join("; ", parts);
        }
        catch (JsonException) { }
        body = body.Trim(); return body.Length > 300 ? body[..300] + "..." : body;
    }
}

/// <summary>The live Elexon Insights API, through the app's one HTTP client (<see cref="ElexonApi.FetchRawAsync"/>: shared rate-limit counting, retries, backoff).</summary>
public sealed class LiveInsightsSource : IInsightsSource
{
    readonly ElexonApi _api;
    public LiveInsightsSource(ElexonApi api) => _api = api;
    public string Name => "Elexon Insights";

    public async Task<InsightsResult> FetchAsync(InsightsRequest request, CancellationToken ct)
    {
        var op = request.Operation; var b = request.Build();
        if (!b.Ok) return Failed(request, b.Url, string.Join("; ", b.Errors), Name);
        var r = await _api.FetchRawAsync(b.RelativePath, ct);
        if (r.Status == null) return new InsightsResult(op.Id, request.Values, r.Url, r.FetchedUtc, null, null, "", Name, "no response: " + r.Error, null, Array.Empty<JsonElement>(), op.Columns.Select(c => c.Name).ToList());
        if (r.Status is < 200 or >= 300)
            return new InsightsResult(op.Id, request.Values, r.Url, r.FetchedUtc, r.Status, r.ContentType, r.Body, Name, $"HTTP {r.Status} {r.Reason}: {ResponseRows.ErrorText(r.Body)}", null, Array.Empty<JsonElement>(), op.Columns.Select(c => c.Name).ToList());
        string fmt = request.Format ?? request.Values.GetValueOrDefault("format") ?? "json";
        var (rows, cols, note) = fmt == "json" ? ResponseRows.Read(op, r.Body) : (Array.Empty<JsonElement>(), op.Columns.Select(c => c.Name).ToList(), $"{fmt} response kept as published");
        return new InsightsResult(op.Id, request.Values, r.Url, r.FetchedUtc, r.Status, r.ContentType, r.Body, Name, null, note, rows, cols);
    }

    internal static InsightsResult Failed(InsightsRequest request, string url, string error, string source) =>
        new(request.Operation.Id, request.Values, url, DateTime.UtcNow, null, null, "", source, error, null, Array.Empty<JsonElement>(), request.Operation.Columns.Select(c => c.Name).ToList());
}

/// <summary>A source that makes no request (--offline, the smoke test): it returns the request URL and an "offline" message.</summary>
public sealed class OfflineInsightsSource : IInsightsSource
{
    public string Name => "offline";
    public Task<InsightsResult> FetchAsync(InsightsRequest request, CancellationToken ct)
    {
        var b = request.Build();
        return Task.FromResult(LiveInsightsSource.Failed(request, b.Url, b.Ok ? "offline: no request made" : string.Join("; ", b.Errors), Name));
    }
}
