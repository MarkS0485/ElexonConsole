using System.Text.Json;
using ElexonConsole.CatalogGen;
using ElexonConsole.Insights;
using Xunit;

namespace ElexonConsole.Core.Tests;

/// <summary>The parity guarantee: the catalog has exactly one entry per operation of the spec, and is exactly what the generator makes from it.
/// spec/elexon_spec.json is a local, git-ignored download (spec/README.md); where it is absent (CI) the two spec tests report Skipped, never Passed.</summary>
public class CatalogCoverageTests
{
    static readonly string[] Methods = { "get", "put", "post", "delete", "patch", "head", "options" };

    internal static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "ElexonConsole.slnx"))) return d.FullName;
        throw new InvalidOperationException("repo root not found");
    }

    static string SpecPath => Path.Combine(RepoRoot(), "spec", "elexon_spec.json");
    static string CatalogPath => Path.Combine(RepoRoot(), "ElexonConsole.Core", "Insights", "ApiCatalog.json");

    [SkippableFact]
    public void Catalog_has_exactly_one_entry_per_spec_operation()
    {
        Skip.IfNot(File.Exists(SpecPath), "spec/elexon_spec.json is not present (it is a local download; see spec/README.md)");
        using var spec = JsonDocument.Parse(File.ReadAllBytes(SpecPath));
        var specOps = new List<(string, string)>();
        foreach (var p in spec.RootElement.GetProperty("paths").EnumerateObject())
            foreach (var m in p.Value.EnumerateObject())
                if (Methods.Contains(m.Name)) specOps.Add((m.Name.ToUpperInvariant(), p.Name));
        var cat = ApiCatalog.Operations.Select(o => (o.Method, o.Path)).ToList();
        Assert.Equal(specOps.Count, cat.Count);
        Assert.Equal(specOps.Count, ApiCatalog.Document.OperationCount);
        Assert.Empty(specOps.Except(cat));
        Assert.Empty(cat.Except(specOps));
        Assert.Equal(cat.Count, cat.Distinct().Count());
    }

    [SkippableFact]
    public void Checked_in_catalog_is_what_the_generator_makes_from_the_spec()
    {
        Skip.IfNot(File.Exists(SpecPath), "spec/elexon_spec.json is not present (it is a local download; see spec/README.md)");
        var src = ApiCatalog.Source;
        var doc = SpecCatalogGenerator.Generate(File.ReadAllBytes(SpecPath), src.Url, src.Retrieved);
        string expected = ApiCatalog.Serialize(doc), actual = File.ReadAllText(CatalogPath).Replace("\r\n", "\n");
        Assert.True(expected == actual, "ApiCatalog.json is out of date: run  dotnet run --project ElexonConsole.CatalogGen");
    }

    [Fact]
    public void Embedded_catalog_is_the_checked_in_file_and_is_consistent()
    {
        var file = ApiCatalog.Parse(File.ReadAllText(CatalogPath));
        Assert.Equal(file.Operations.Count, ApiCatalog.Operations.Count);
        Assert.Equal(ApiCatalog.Document.OperationCount, ApiCatalog.Operations.Count);
        Assert.True(ApiCatalog.Operations.Count >= 326, $"catalog has {ApiCatalog.Operations.Count} operations");
        Assert.Matches("^[0-9A-F]{64}$", ApiCatalog.Source.Sha256);
        Assert.StartsWith("https://", ApiCatalog.Source.Url);
        Assert.Equal(ApiCatalog.Operations.Count, ApiCatalog.Operations.Select(o => o.Id).Distinct().Count());
        foreach (var o in ApiCatalog.Operations)
        {
            Assert.Equal($"{o.Method} {o.Path}", o.Id);
            Assert.False(string.IsNullOrWhiteSpace(o.Tag), o.Id);
            Assert.False(string.IsNullOrWhiteSpace(o.Summary), o.Id);
            Assert.Contains(o.RowsAt, new[] { CatalogOperation.RowsData, CatalogOperation.RowsRoot, CatalogOperation.RowsObject, CatalogOperation.RowsNone });
            if (o.RowsAt != CatalogOperation.RowsNone) Assert.NotEmpty(o.Columns);
            Assert.Equal(o.Columns.Count, o.Columns.Select(c => c.Name).Distinct().Count());
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(o.Path, @"\{(\w+)\}"))
                Assert.Contains(o.Parameters, p => p.In == "path" && p.Name == m.Groups[1].Value);
        }
    }

    [Fact]
    public void Catalog_groups_every_operation_under_its_first_tag()
    {
        var groups = ApiCatalog.ByTag();
        Assert.Equal(ApiCatalog.Operations.Count, groups.Sum(g => g.Ops.Count));
        Assert.Contains(groups, g => g.Tag == "BMRS Datasets");
        Assert.Contains(groups, g => g.Tag == "Legacy");
        Assert.Contains(groups, g => g.Tag == "Health Check");
        Assert.Contains(groups, g => g.Tag == "Data Status");
    }

    [Fact]
    public void Columns_are_in_schema_order_with_the_APIs_names()
    {
        var fuel = ApiCatalog.Find("GET /datasets/FUELINST/stream")!;
        Assert.Equal(CatalogOperation.RowsRoot, fuel.RowsAt);
        Assert.Equal(new[] { "dataset", "publishTime", "startTime", "settlementDate", "settlementPeriod", "fuelType", "generation" }, fuel.Columns.Select(c => c.Name));
        var plain = ApiCatalog.Find("GET /datasets/FUELINST")!;
        Assert.Equal(CatalogOperation.RowsData, plain.RowsAt);
        Assert.Contains("FUELINST", plain.DatasetCodes);
        Assert.True(plain.OffersCsv);
        var summary = ApiCatalog.Find("GET /balancing/settlement/summary/{settlementDate}/{settlementPeriod}")!;
        Assert.Equal(CatalogOperation.RowsObject, summary.RowsAt);
    }
}
