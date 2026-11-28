using System.Text.Json;

namespace ElexonConsole.Insights;

/// <summary>One recorded response: the file holding the body exactly as published (or trimmed, as <see cref="Trimmed"/> says), the operation it answers and the
/// request URL it came from.</summary>
public sealed record RecordedFixture(string File, string Operation, string Url, string FetchedUtc, string? Trimmed);

/// <summary>Recorded real responses (a folder with a fixtures.json index), served as if the API had answered: used by the tests and by the GUI smoke to draw
/// generated pages with data without the network. An operation with no recording gets the offline state. The parameters entered are ignored: the
/// recording's URL is reported as the request.</summary>
public sealed class FixtureInsightsSource : IInsightsSource
{
    readonly string _dir; readonly Dictionary<string, RecordedFixture> _byOp = new(StringComparer.Ordinal);
    public string Name => "recorded fixture";
    public IReadOnlyList<RecordedFixture> Fixtures { get; }

    public FixtureInsightsSource(string dir)
    {
        _dir = dir;
        using var d = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "fixtures.json")));
        var list = new List<RecordedFixture>();
        foreach (var f in d.RootElement.GetProperty("fixtures").EnumerateArray())
        {
            string? S(string n) => f.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
            var fx = new RecordedFixture(S("file")!, S("operation")!, S("url") ?? "", S("fetchedUtc") ?? "", S("trimmed"));
            list.Add(fx); _byOp.TryAdd(fx.Operation, fx);   // the first recording of an operation answers it
        }
        Fixtures = list;
    }

    /// <summary>The fixtures folder next to the test project, found by walking up from <paramref name="start"/> (the smoke runs from the GUI's bin folder).</summary>
    public static string? FindDir(string start)
    {
        for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "ElexonConsole.Core.Tests", "Fixtures");
            if (File.Exists(Path.Combine(p, "fixtures.json"))) return p;
        }
        return null;
    }

    public string Body(RecordedFixture f) => File.ReadAllText(Path.Combine(_dir, f.File));

    public bool Has(string operationId) => _byOp.ContainsKey(operationId);

    /// <summary>The result for a recording, read as the live source reads a response.</summary>
    public InsightsResult Result(CatalogOperation op, RecordedFixture f, IReadOnlyDictionary<string, string?>? values = null)
    {
        var body = Body(f); var (rows, cols, note) = ResponseRows.Read(op, body);
        var fetched = DateTime.TryParse(f.FetchedUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : DateTime.UtcNow;
        return new InsightsResult(op.Id, values ?? new Dictionary<string, string?>(), f.Url, fetched, 200, "application/json", body, Name, null, note, rows, cols);
    }

    public Task<InsightsResult> FetchAsync(InsightsRequest request, CancellationToken ct)
    {
        if (!_byOp.TryGetValue(request.Operation.Id, out var f))
        {
            var b = request.Build();
            return Task.FromResult(LiveInsightsSource.Failed(request, b.Url, "offline: no recorded response for this operation", Name));
        }
        return Task.FromResult(Result(request.Operation, f, request.Values));
    }
}
