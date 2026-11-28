using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ElexonConsole.Insights;

/// <summary>Where the catalog came from: the OpenAPI document's URL, the date it was downloaded, its SHA-256 and its own title and version.</summary>
public sealed record CatalogSource(string Url, string Retrieved, string Sha256, string OpenApi, string Title, string Version);

/// <summary>One request parameter exactly as the spec declares it. For an array parameter, <see cref="Type"/> is "array" and the element type is in
/// <see cref="ItemsType"/> / <see cref="ItemsFormat"/>; <see cref="Enum"/> holds the allowed values of the parameter or of its elements.
/// <see cref="Limits"/> carries the spec's x- extensions on the schema (for example x-max-day-range-including-zeroes).</summary>
public sealed record CatalogParameter(
    string Name, string In, string Type, string? Format, IReadOnlyList<string>? Enum, bool Required, string? Default,
    IReadOnlyList<string>? Example, string? Description, string? ItemsType, string? ItemsFormat, IReadOnlyDictionary<string, string>? Limits)
{
    [JsonIgnore] public bool IsArray => Type == "array";
    /// <summary>The scalar type: the element type of an array, otherwise the type.</summary>
    [JsonIgnore] public string ScalarType => IsArray ? ItemsType ?? "string" : Type;
    [JsonIgnore] public string? ScalarFormat => IsArray ? ItemsFormat : Format;
}

/// <summary>One column of the response rows, in the schema's order. <see cref="Ref"/> names the referenced schema of an object column, or the element type
/// (or schema) of an array column.</summary>
public sealed record CatalogColumn(string Name, string Type, string? Format, string? Description, bool Nullable, string? Ref);

/// <summary>One API operation. <see cref="RowsAt"/> says where the rows sit in the JSON response: "data" (an object whose data property is the row array),
/// "root" (a bare array), "object" (the response is one object, shown as one row) or "none" (the spec gives no response schema).</summary>
public sealed record CatalogOperation(
    string Id, string Method, string Path, string Tag, IReadOnlyList<string> Tags, string Summary, string? Description, bool Deprecated,
    IReadOnlyList<string> DatasetCodes, IReadOnlyList<CatalogParameter> Parameters, string RowsAt, string? ResponseSchema,
    IReadOnlyList<CatalogColumn> Columns, IReadOnlyList<string> ContentTypes)
{
    public const string RowsData = "data", RowsRoot = "root", RowsObject = "object", RowsNone = "none";
    /// <summary>The values the spec allows for the format parameter (json, csv, xml), empty when the operation has none.</summary>
    [JsonIgnore] public IReadOnlyList<string> Formats => Parameters.FirstOrDefault(p => p.Name == "format" && p.In == "query")?.Enum ?? Array.Empty<string>();
    [JsonIgnore] public bool OffersCsv => Formats.Contains("csv");
    /// <summary>Dataset code shown with the entry: the first code in the summary's brackets, or the path.</summary>
    [JsonIgnore] public string Code => DatasetCodes.Count > 0 ? DatasetCodes[0] : Path;
}

/// <summary>The checked-in catalog document (ApiCatalog.json).</summary>
public sealed record ApiCatalogDoc(CatalogSource Source, int OperationCount, IReadOnlyList<CatalogOperation> Operations);

/// <summary>Every operation of the Elexon Insights API, from the checked-in <c>Insights/ApiCatalog.json</c> (generated from the OpenAPI document by
/// ElexonConsole.CatalogGen; see spec/README.md). The pages never parse the spec; only the "API changes" page does, on request, to compare a newer one.</summary>
public static class ApiCatalog
{
    /// <summary>The one serializer setting used to write and read the catalog, so a regenerated file compares byte for byte.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    static readonly Lazy<ApiCatalogDoc> Doc = new(LoadEmbedded);

    public static ApiCatalogDoc Document => Doc.Value;
    public static IReadOnlyList<CatalogOperation> Operations => Doc.Value.Operations;
    public static CatalogSource Source => Doc.Value.Source;

    public static CatalogOperation? Find(string id) => Operations.FirstOrDefault(o => o.Id == id);

    /// <summary>Operations grouped by their first spec tag, tags in alphabetical order, operations in spec order.</summary>
    public static IReadOnlyList<(string Tag, IReadOnlyList<CatalogOperation> Ops)> ByTag() =>
        Operations.GroupBy(o => o.Tag).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, (IReadOnlyList<CatalogOperation>)g.ToList())).ToList();

    public static ApiCatalogDoc Parse(string json) => JsonSerializer.Deserialize<ApiCatalogDoc>(json, JsonOptions) ?? throw new InvalidDataException("empty catalog");

    public static string Serialize(ApiCatalogDoc doc) => JsonSerializer.Serialize(doc, JsonOptions).Replace("\r\n", "\n") + "\n";

    static ApiCatalogDoc LoadEmbedded()
    {
        var asm = typeof(ApiCatalog).Assembly;
        using var s = asm.GetManifestResourceStream("ElexonConsole.Insights.ApiCatalog.json") ?? throw new InvalidDataException("ApiCatalog.json is not embedded");
        using var r = new StreamReader(s);
        return Parse(r.ReadToEnd());
    }
}
