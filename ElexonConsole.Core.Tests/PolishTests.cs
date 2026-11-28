using ElexonConsole.Data;
using ElexonConsole.Insights;
using Xunit;

namespace ElexonConsole.Core.Tests;

/// <summary>The spec diff of the "API changes" page, on two small hand-written specs (SpecFixtures/spec-old.json and spec-new.json).</summary>
public class SpecDiffTests
{
    internal static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "SpecFixtures", name);
    static ApiCatalogDoc Gen(string name) => SpecCatalogGenerator.Generate(File.ReadAllBytes(FixturePath(name)), "https://example.test/" + name, "2026-11-28");
    static ApiDiff Diff() => SpecDiff.Compare(Gen("spec-old.json"), Gen("spec-new.json"));

    [Fact]
    public void Added_and_removed_operations_are_found()
    {
        var d = Diff();
        Assert.Equal(new[] { "GET /d" }, d.Added.Select(o => o.Id));
        Assert.Equal(new[] { "GET /b" }, d.Removed.Select(o => o.Id));
        Assert.Equal(new[] { "GET /a", "GET /e" }, d.Changed.Select(c => c.Id));
        Assert.Equal(4, d.OldCount); Assert.Equal(4, d.NewCount);
        Assert.False(d.Same); Assert.False(d.SameDocument);
        Assert.True(d.Added[0].Deprecated);
    }

    [Fact]
    public void Unchanged_operation_is_not_listed()
    {
        Assert.DoesNotContain(Diff().Changed, c => c.Id == "GET /c");
    }

    [Fact]
    public void Parameter_changes_are_found()
    {
        var a = Diff().Changed.Single(c => c.Id == "GET /a").Changes.Where(c => c.Area == "parameter").ToList();
        Assert.Contains(a, c => c.Kind == ChangeKind.Changed && c.Name == "from" && c.Detail == "type string date-time -> string date");
        Assert.Contains(a, c => c.Kind == ChangeKind.Added && c.Name == "to" && c.Detail == "(string date, query, required)");
        Assert.Contains(a, c => c.Kind == ChangeKind.Removed && c.Name == "bmUnit" && c.Detail == "(list of string, query)");
        Assert.Contains(a, c => c.Kind == ChangeKind.Changed && c.Name == "level" && c.Detail == "values added c");
        Assert.DoesNotContain(a, c => c.Name == "format");
        Assert.Equal(4, a.Count);
    }

    [Fact]
    public void Column_changes_are_found()
    {
        var a = Diff().Changed.Single(c => c.Id == "GET /a");
        var cols = a.Changes.Where(c => c.Area == "column").ToList();
        Assert.Contains(cols, c => c.Kind == ChangeKind.Added && c.Name == "publishTime" && c.Detail == "(string date-time)");
        Assert.Contains(cols, c => c.Kind == ChangeKind.Changed && c.Name == "value" && c.Detail == "type integer int32 -> number double");
        Assert.Contains(cols, c => c.Kind == ChangeKind.Removed && c.Name == "name");
        Assert.DoesNotContain(cols, c => c.Name == "time");
        Assert.Contains(a.Changes, c => c.Area == "operation" && c.Detail == "response schema Row -> AlphaRow");
        Assert.Contains(a.Changes, c => c.Area == "operation" && c.Detail == SpecDiff.DescriptionChanged);
        Assert.True(a.Structural);
    }

    [Fact]
    public void Description_only_change_is_not_structural()
    {
        var e = Diff().Changed.Single(c => c.Id == "GET /e");
        Assert.Equal(new[] { SpecDiff.DescriptionChanged }, e.Changes.Select(c => c.Detail));
        Assert.False(e.Structural);
    }

    [Fact]
    public void Text_report_lists_every_change()
    {
        var t = Diff().ToText();
        Assert.Contains("1 operation added, 1 removed, 2 changed (1 in parameters, columns or types; 1 in descriptions only). 4 -> 4 operations.", t);
        Assert.Contains("  + GET /d  [Delta]  Delta (new)", t);
        Assert.Contains("  - GET /b  [Beta]  Beta (going away)", t);
        Assert.Contains("      + parameter to (string date, query, required)", t);
        Assert.Contains("      - parameter bmUnit (list of string, query)", t);
        Assert.Contains("      * column value: type integer int32 -> number double", t);
        Assert.Contains("      * description changed", t);
        Assert.DoesNotContain("\r", t);
    }

    [Fact]
    public void Same_spec_gives_no_changes()
    {
        var a = Gen("spec-old.json");
        var d = SpecDiff.Compare(a, Gen("spec-old.json"));
        Assert.True(d.Same); Assert.True(d.SameDocument);
        Assert.StartsWith("No changes", d.Summary);
        var self = SpecDiff.Compare(ApiCatalog.Document, ApiCatalog.Document);
        Assert.True(self.Same);
        Assert.Equal(ApiCatalog.Operations.Count, self.NewCount);
    }

    [Fact]
    public void Removed_operation_and_reversed_diff_mirror_each_other()
    {
        var back = SpecDiff.Compare(Gen("spec-new.json"), Gen("spec-old.json"));
        Assert.Equal(new[] { "GET /b" }, back.Added.Select(o => o.Id));
        Assert.Equal(new[] { "GET /d" }, back.Removed.Select(o => o.Id));
        var a = back.Changed.Single(c => c.Id == "GET /a").Changes;
        Assert.Contains(a, c => c.Area == "parameter" && c.Kind == ChangeKind.Added && c.Name == "bmUnit");
        Assert.Contains(a, c => c.Area == "column" && c.Kind == ChangeKind.Removed && c.Name == "publishTime");
    }

    [Fact]
    public void Spec_check_compares_bytes_with_a_catalog()
    {
        var d = SpecCheck.Compare(File.ReadAllBytes(FixturePath("spec-new.json")), "https://example.test/new", new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc), Gen("spec-old.json"));
        Assert.Equal("2026-11-28", d.NewSource.Retrieved);
        Assert.Single(d.Added);
        Assert.Equal("https://data.elexon.co.uk/swagger/v1/swagger.json", SpecCheck.LiveSpecUrl);
    }

    [SkippableFact]
    public void Local_spec_has_no_changes_against_the_catalog()
    {
        var spec = Path.Combine(CatalogCoverageTests.RepoRoot(), "spec", "elexon_spec.json");
        Skip.IfNot(File.Exists(spec), "spec/elexon_spec.json is not present (it is a local download; see spec/README.md)");
        var d = SpecCheck.Compare(File.ReadAllBytes(spec), ApiCatalog.Source.Url, DateTime.UtcNow);
        Assert.True(d.Same, d.ToText());
        Assert.True(d.SameDocument);
    }
}

/// <summary>Plain-text rendering of the spec's descriptions and the per-page help built from them.</summary>
public class HelpTests
{
    [Theory]
    [InlineData("Line one<br>Line two<br/>Three<br />Four", "Line one\nLine two\nThree\nFour")]
    [InlineData("<p>Para</p><ul><li>one</li><li>two</li></ul>", "Para\n\n- one\n- two")]
    [InlineData("See <a href=\"https://x.test/doc\">the docs</a> now", "See the docs (https://x.test/doc) now")]
    [InlineData("**Bold** and `code` and [link](https://x.test)", "Bold and code and link (https://x.test)")]
    [InlineData("Price &amp; volume &lt;b&gt;not bold&lt;/b&gt;", "Price & volume not bold")]
    [InlineData("<script>alert(1)</script>Text", "alert(1)Text")]
    [InlineData("values a <= b and c > d", "values a <= b and c > d")]
    [InlineData("  spaced\t\tout  \r\n\r\n\r\n\r\nend ", "spaced out\n\nend")]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    public void Spec_text_is_shown_as_plain_text(string? input, string expected) => Assert.Equal(expected, SpecText.Plain(input));

    [Fact]
    public void Every_page_has_help_with_every_parameter_and_column()
    {
        var now = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
        foreach (var op in ApiCatalog.Operations)
        {
            var pm = new InsightsPageModel(op, now);
            var h = OperationHelp.For(pm);
            Assert.False(string.IsNullOrWhiteSpace(h.Description), op.Id);
            Assert.Equal(pm.Operation.Parameters.Select(p => p.Name), h.Parameters.Select(p => p.Name));
            Assert.Equal(op.Columns.Select(c => c.Name), h.Columns.Select(c => c.Name));
            foreach (var t in new[] { h.Description }.Concat(h.Parameters.Select(p => p.Description)).Concat(h.Columns.Select(c => c.Description)))
                Assert.DoesNotMatch(@"</?[a-zA-Z][a-zA-Z0-9]*(\s[^<>]*)?/?>", t);
            foreach (var n in pm.PageNotes) Assert.Contains(n, h.Notes);
        }
    }

    [Fact]
    public void Help_names_the_curated_window_and_mismatches()
    {
        var now = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
        var op = ApiCatalog.Operations.First(o => InsightsViews.For(o).Window != null && InsightsViews.For(o).HasSpecMismatch);
        var h = OperationHelp.For(new InsightsPageModel(op, now));
        Assert.Contains(h.Notes, n => n.StartsWith("Default window: ", StringComparison.Ordinal));
        Assert.Contains(h.Notes, n => n.StartsWith("Spec mismatch: ", StringComparison.Ordinal));
        var plain = ApiCatalog.Find("GET /health")!;
        Assert.DoesNotContain(OperationHelp.For(new InsightsPageModel(plain, now)).Notes, n => n.StartsWith("Default window", StringComparison.Ordinal));
    }

    [Fact]
    public void Window_is_described_in_words()
    {
        var op = ApiCatalog.Find("GET /datasets/FUELINST")!;
        Assert.Null(OperationHelp.DescribeWindow(op, null));
        Assert.Equal("Default window: the last 2 hours. DEFAULTS returns to it.", OperationHelp.DescribeWindow(op, new ViewWindow(Hours: 2)));
        Assert.Equal("Default window: the last 7 days (publishDateTimeFrom), 1 day back. DEFAULTS returns to it.", OperationHelp.DescribeWindow(op, new ViewWindow(Days: 7, Pair: "publishDateTimeFrom", LagDays: 1)));
        Assert.Equal("Default window: one day, the current settlement period. DEFAULTS returns to it.", OperationHelp.DescribeWindow(op, new ViewWindow(Periods: 1)));
    }

    [Fact]
    public void Empty_and_error_wording()
    {
        var fuel = ApiCatalog.Find("GET /datasets/FUELINST")!;
        var t = InsightsPageModel.EmptyText(fuel, new Dictionary<string, string?> { ["publishDateTimeFrom"] = "2026-11-28T00:00:00Z", ["format"] = "json", ["x"] = null });
        Assert.StartsWith("Elexon returned no rows for publishDateTimeFrom 2026-11-28T00:00:00Z.", t);
        Assert.Contains("wider window", t);
        var b1610 = ApiCatalog.Find("GET /datasets/B1610")!;
        Assert.Contains("days after the settlement day", InsightsPageModel.EmptyText(b1610, new Dictionary<string, string?>()));
        Assert.Contains("on Elexon's side", InsightsPageModel.ErrorHint(500));
        Assert.Contains("refused", InsightsPageModel.ErrorHint(400));
        Assert.NotNull(InsightsPageModel.ErrorHint(null));
        Assert.Null(InsightsPageModel.ErrorHint(200));
    }
}

/// <summary>favourites.json: load, save, a missing file and a corrupt one.</summary>
public class FavouritesTests : IDisposable
{
    readonly string _dir = Path.Combine(AppContext.BaseDirectory, "fav-test-" + Guid.NewGuid().ToString("N"));   // under the build output, removed afterwards
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { } }
    string FilePath => Path.Combine(_dir, Favourites.FileName);

    [Fact]
    public void Missing_file_is_an_empty_list_and_writes_nothing()
    {
        var f = Favourites.Load(_dir);
        Assert.Empty(f.Keys); Assert.Null(f.LoadProblem);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Toggle_saves_and_survives_a_restart_in_order()
    {
        var f = Favourites.Load(_dir); int changed = 0; f.Changed += () => changed++;
        Assert.True(f.Toggle("GET /datasets/FUELINST"));
        Assert.True(f.Toggle(Favourites.MarksKey("Generation", "Flows and carbon")));
        Assert.True(f.Toggle("GET /datasets/FREQ"));
        Assert.False(f.Toggle("GET /datasets/FUELINST"));
        Assert.Equal(4, changed);
        Assert.True(File.Exists(FilePath)); Assert.False(File.Exists(FilePath + ".tmp"));
        var g = Favourites.Load(_dir);
        Assert.Null(g.LoadProblem);
        Assert.Equal(new[] { "marks:Generation/Flows and carbon", "GET /datasets/FREQ" }, g.Keys);
        Assert.True(g.Contains("GET /datasets/FREQ")); Assert.False(g.Contains("GET /datasets/FUELINST"));
        g.Set("GET /datasets/FREQ", true); Assert.Equal(2, g.Keys.Count);
        g.Set("GET /datasets/FREQ", false); Assert.Single(Favourites.Load(_dir).Keys);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{\"version\": 1, \"pages\": [1, 2]}")]
    [InlineData("null")]
    public void Corrupt_file_is_read_as_empty_kept_aside_and_replaced_on_save(string content)
    {
        Directory.CreateDirectory(_dir); File.WriteAllText(FilePath, content);
        var f = Favourites.Load(_dir);
        Assert.Empty(f.Keys);
        Assert.NotNull(f.LoadProblem);
        Assert.Equal(content, File.ReadAllText(FilePath + ".bad"));
        f.Toggle("GET /datasets/FREQ");
        var g = Favourites.Load(_dir);
        Assert.Null(g.LoadProblem); Assert.Equal(new[] { "GET /datasets/FREQ" }, g.Keys);
    }

    [Fact]
    public void Duplicates_and_blank_entries_in_the_file_are_dropped_unknown_pages_kept()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{\"version\": 1, \"pages\": [\"GET /x\", \"\", \"GET /x\", \"marks:Gone\", null]}");
        var f = Favourites.Load(_dir);
        Assert.Null(f.LoadProblem);
        Assert.Equal(new[] { "GET /x", "marks:Gone" }, f.Keys);
    }

    [Fact]
    public void Marks_keys()
    {
        Assert.Equal("marks:Market", Favourites.MarksKey("Market", "Market"));
        Assert.Equal("marks:Outlook/Replay", Favourites.MarksKey("Outlook", "Replay"));
        Assert.True(Favourites.IsMarks("marks:Market")); Assert.False(Favourites.IsMarks("GET /health"));
    }

    [Fact]
    public void In_memory_list_writes_nothing()
    {
        var f = new Favourites(); f.Toggle("GET /x");
        Assert.True(f.Contains("GET /x")); Assert.True(f.Save());
    }
}
