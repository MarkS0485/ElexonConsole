using System.Text.Json;
using ElexonConsole.Elexon;
using ElexonConsole.Insights;
using ElexonConsole.Metrics;
using Xunit;

namespace ElexonConsole.Core.Tests;

/// <summary>Every catalog operation builds a page model and a valid request URL from its defaults (no network), on an ordinary day and on both
/// clock-change days.</summary>
public class PageModelTests
{
    public static IEnumerable<object[]> AllOperations() => ApiCatalog.Operations.Select(o => new object[] { o.Id });

    public static readonly DateTime[] Nows =
    {
        new(2026, 11, 28, 14, 7, 0, DateTimeKind.Utc),
        new(2026, 3, 29, 22, 45, 0, DateTimeKind.Utc),   // spring-forward day (46 periods), last period
        new(2026, 10, 25, 23, 40, 0, DateTimeKind.Utc),  // autumn-back day (50 periods), period 50
        new(2026, 10, 25, 0, 50, 0, DateTimeKind.Utc),   // inside the repeated hour
    };

    [Theory]
    [MemberData(nameof(AllOperations))]
    public void Every_operation_builds_a_page_and_a_valid_url_from_its_defaults(string id)
    {
        var op = ApiCatalog.Find(id)!;
        foreach (var now in Nows)
        {
            var m = new InsightsPageModel(op, now);
            var b = m.Request();
            Assert.True(b.Ok, $"{id} at {now:u}: {string.Join("; ", b.Errors)}");
            Assert.True(Uri.TryCreate(b.Url, UriKind.Absolute, out var u), b.Url);
            Assert.StartsWith(ElexonApi.BaseUrl + "/", b.Url);
            Assert.DoesNotContain("{", b.Url);
            Assert.DoesNotContain("}", b.Url);
            Assert.Equal(op.Parameters.Count(p => p.In == "path"), op.Parameters.Count(p => p.In == "path" && !string.IsNullOrEmpty(m.Values[p.Name])));
            foreach (var p in op.Parameters.Where(p => p.Required && p.In == "query")) Assert.Contains(b.Query, q => q.Name == p.Name);
            if (op.Formats.Contains("json")) Assert.Contains(("format", "json"), b.Query);
            Assert.DoesNotContain(m.Fields, f => f.Kind == ParamKind.Format);
            Assert.Equal(m.Operation.Parameters.Count(p => ParamKinds.Of(p) != ParamKind.Format), m.Fields.Count);   // the spec's parameters plus any the curation adds
            foreach (var p in m.Operation.Parameters.Where(p => p.Required && p.In == "query")) Assert.Contains(b.Query, q => q.Name == p.Name);
            foreach (var (n, v) in b.Query.Where(q => op.Parameters.Any(p => p.Name == q.Name && ParamKinds.Of(p) == ParamKind.SettlementPeriod)))
            {
                int sp = int.Parse(v);
                Assert.InRange(sp, 1, 50);
            }
            if (op.OffersCsv)
            {
                var csv = m.CsvRequest()!;
                Assert.True(csv.Ok, string.Join("; ", csv.Errors));
                Assert.Contains(("format", "csv"), csv.Query);
            }
            else Assert.Null(m.CsvRequest());
        }
    }

    [Fact]
    public void Search_matches_codes_paths_and_summaries()
    {
        var all = ApiCatalog.Operations;
        Assert.Equal(all.Count, InsightsPageModel.Search(all, "").Count());
        Assert.Contains(InsightsPageModel.Search(all, "fuelinst"), o => o.Path == "/datasets/FUELINST");
        Assert.Contains(InsightsPageModel.Search(all, "B0620"), o => o.Path == "/datasets/DATL");
        Assert.Contains(InsightsPageModel.Search(all, "system prices"), o => o.Path.StartsWith("/balancing/settlement/system-prices"));
        Assert.All(InsightsPageModel.Search(all, "stream FUELINST"), o => Assert.EndsWith("/stream", o.Path));
    }
}

/// <summary>URL building, one test per parameter kind.</summary>
public class RequestBuilderTests
{
    static CatalogParameter P(string name, string type = "string", string? format = null, bool required = false, string[]? en = null, string @in = "query", string? itemsType = null, string? itemsFormat = null) =>
        new(name, @in, type, format, en, required, null, null, null, itemsType, itemsFormat, null);

    static CatalogOperation Op(string path, params CatalogParameter[] ps) =>
        new("GET " + path, "GET", path, "Test", new[] { "Test" }, "test", null, false, Array.Empty<string>(), ps, CatalogOperation.RowsData, null, Array.Empty<CatalogColumn>(), Array.Empty<string>());

    static BuiltRequest B(CatalogOperation op, params (string, string?)[] v) => RequestBuilder.Build(op, v.ToDictionary(x => x.Item1, x => x.Item2));

    [Fact]
    public void Date_is_sent_as_yyyy_MM_dd_and_bad_dates_are_refused()
    {
        var op = Op("/x", P("settlementDate", format: "date", required: true));
        Assert.Equal(ElexonApi.BaseUrl + "/x?settlementDate=2026-03-29", B(op, ("settlementDate", "2026-03-29")).Url);
        Assert.False(B(op, ("settlementDate", "29/03/2026")).Ok);
        Assert.False(B(op, ("settlementDate", null)).Ok);
    }

    [Theory]
    [InlineData("2026-11-28T09:30:00Z")]
    [InlineData("2026-11-28T09:30Z")]
    [InlineData("2026-11-28T09:30")]
    [InlineData("2026-11-28 09:30")]
    [InlineData("2026-11-28T10:30:00+01:00")]
    public void Date_time_is_sent_in_utc_as_iso_with_Z(string entered)
    {
        var op = Op("/x", P("from", format: "date-time", required: true));
        var b = B(op, ("from", entered));
        Assert.True(b.Ok, string.Join(";", b.Errors));
        Assert.Equal("from=2026-11-28T09:30:00Z", b.RelativePath.Split('?')[1]);
        Assert.Equal(("from", "2026-11-28T09:30:00Z"), b.Query[0]);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("46", true)]
    [InlineData("50", true)]
    [InlineData("0", false)]
    [InlineData("51", false)]
    [InlineData("x", false)]
    public void Settlement_period_accepts_1_to_50(string v, bool ok)
    {
        var op = Op("/x", P("settlementPeriod", "integer", "int32", true));
        Assert.Equal(ok, B(op, ("settlementPeriod", v)).Ok);
    }

    [Fact]
    public void Enum_values_are_matched_case_insensitively_and_sent_as_the_spec_spells_them()
    {
        var op = Op("/x/{bidOffer}", P("bidOffer", required: true, en: new[] { "bid", "offer" }, @in: "path"));
        Assert.Equal("x/offer", B(op, ("bidOffer", "OFFER")).RelativePath);
        Assert.False(B(op, ("bidOffer", "both")).Ok);
    }

    [Fact]
    public void Arrays_repeat_the_parameter()
    {
        var op = Op("/x", P("bmUnit", "array", itemsType: "string"), P("settlementPeriod", "array", itemsType: "integer", itemsFormat: "int32"));
        var b = B(op, ("bmUnit", "T_DRAXX-1, T_FOYE-1"), ("settlementPeriod", "3 4"));
        Assert.Equal("x?bmUnit=T_DRAXX-1&bmUnit=T_FOYE-1&settlementPeriod=3&settlementPeriod=4", b.RelativePath);
        Assert.False(B(op, ("settlementPeriod", "3, 60")).Ok);
    }

    [Fact]
    public void Path_parameters_are_substituted_and_escaped()
    {
        var op = Op("/balancing/settlement/system-prices/{settlementDate}/{settlementPeriod}", P("settlementDate", format: "date", required: true, @in: "path"), P("settlementPeriod", "integer", "int32", true, @in: "path"));
        Assert.Equal("balancing/settlement/system-prices/2026-10-25/50", B(op, ("settlementDate", "2026-10-25"), ("settlementPeriod", "50")).RelativePath);
        var t = Op("/reference/{name}", P("name", required: true, @in: "path"));
        Assert.Equal("reference/a%20b%2Fc", B(t, ("name", "a b/c")).RelativePath);
        Assert.False(B(op, ("settlementDate", "2026-10-25")).Ok);
    }

    [Fact]
    public void Text_integer_and_boolean_values()
    {
        var op = Op("/x", P("processType", required: true), P("count", "integer", "int32"), P("latestRevisionOnly", "boolean"));
        Assert.Equal("x?processType=day%20ahead&count=12&latestRevisionOnly=true", B(op, ("processType", "day ahead"), ("count", "12"), ("latestRevisionOnly", "True")).RelativePath);
        Assert.False(B(op, ("processType", "a"), ("count", "1.5")).Ok);
        Assert.False(B(op, ("processType", "a"), ("latestRevisionOnly", "yes")).Ok);
    }

    [Fact]
    public void Empty_optional_values_are_left_out_and_format_can_be_overridden()
    {
        var op = Op("/x", P("from", format: "date-time"), P("format", en: new[] { "json", "xml", "csv" }));
        Assert.Equal("x?format=json", B(op, ("from", ""), ("format", "json")).RelativePath);
        Assert.Equal("x?format=csv", RequestBuilder.Build(op, new Dictionary<string, string?> { ["format"] = "json" }, "csv").RelativePath);
        Assert.Equal("x", B(op).RelativePath);
    }

    [Fact]
    public void Parameter_kinds_are_classified_from_the_spec()
    {
        Assert.Equal(ParamKind.Format, ParamKinds.Of(P("format", en: new[] { "json" })));
        Assert.Equal(ParamKind.Date, ParamKinds.Of(P("settlementDate", format: "date")));
        Assert.Equal(ParamKind.DateTime, ParamKinds.Of(P("from", format: "date-time")));
        Assert.Equal(ParamKind.SettlementPeriod, ParamKinds.Of(P("settlementPeriodFrom", "integer", "int32")));
        Assert.Equal(ParamKind.SettlementPeriod, ParamKinds.Of(P("settlementPeriod", "array", itemsType: "integer")));
        Assert.Equal(ParamKind.Integer, ParamKinds.Of(P("year", "integer", "int32")));
        Assert.Equal(ParamKind.Boolean, ParamKinds.Of(P("includeZero", "boolean")));
        Assert.Equal(ParamKind.Enum, ParamKinds.Of(P("bidOffer", en: new[] { "bid", "offer" })));
        Assert.Equal(ParamKind.BmUnit, ParamKinds.Of(P("bmUnit", "array", itemsType: "string")));
        Assert.Equal(ParamKind.Text, ParamKinds.Of(P("boundary")));
    }
}

/// <summary>Defaults: today and the current period on the UK settlement calendar (46 / 50 periods on clock-change days), short windows for heavy datasets.</summary>
public class DefaultsTests
{
    [Fact]
    public void Period_window_uses_the_days_real_period_count()
    {
        CatalogParameter P(string n, string t, string? f) => new(n, "query", t, f, null, true, null, null, null, null, null, null);
        var op = new CatalogOperation("GET /x", "GET", "/x", "T", new[] { "T" }, "s", null, false, Array.Empty<string>(),
            new[] { P("settlementDate", "string", "date"), P("settlementPeriodFrom", "integer", "int32"), P("settlementPeriodTo", "integer", "int32") }, "data", null, Array.Empty<CatalogColumn>(), Array.Empty<string>());
        Assert.Equal("1", ParameterDefaults.For(op, DateTime.UtcNow)["settlementPeriodFrom"]);
        var autumn = ParameterDefaults.For(op, new DateTime(2026, 10, 25, 12, 0, 0, DateTimeKind.Utc));
        Assert.Equal("50", autumn["settlementPeriodTo"]);
        var spring = ParameterDefaults.For(op, new DateTime(2026, 3, 29, 12, 0, 0, DateTimeKind.Utc));
        Assert.Equal("46", spring["settlementPeriodTo"]);
    }

    [Fact]
    public void Current_period_and_local_day_follow_the_uk_clock()
    {
        var op = ApiCatalog.Find("GET /balancing/settlement/market-depth/{settlementDate}/{settlementPeriod}")!;   // not curated: today and the current period
        var v = ParameterDefaults.For(op, new DateTime(2026, 10, 25, 23, 40, 0, DateTimeKind.Utc));   // 23:40 GMT on the 50-period day
        Assert.Equal("2026-10-25", v["settlementDate"]);
        Assert.Equal("50", v["settlementPeriod"]);
        var bst = ParameterDefaults.For(op, new DateTime(2026, 6, 30, 23, 10, 0, DateTimeKind.Utc));   // 00:10 BST on 1 July
        Assert.Equal("2026-07-01", bst["settlementDate"]);
        Assert.Equal("1", bst["settlementPeriod"]);
        Assert.Equal((DateOnly.FromDateTime(new DateTime(2026, 7, 1)), 1), SettlementTime.At(new DateTime(2026, 6, 30, 23, 10, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Date_time_windows_are_the_last_24_hours_and_heavy_datasets_one_hour()
    {
        var now = new DateTime(2026, 11, 28, 14, 7, 0, DateTimeKind.Utc);
        var mid = ParameterDefaults.For(ApiCatalog.Find("GET /datasets/MID/stream")!, now);   // no curated window: the general 24 hours
        Assert.Equal("2026-11-27T14:07:00Z", mid["from"]); Assert.Equal("2026-11-28T14:07:00Z", mid["to"]);
        var boalf = ParameterDefaults.For(ApiCatalog.Find("GET /datasets/BOALF/stream")!, now);   // curated: 24 hours was 22,000 rows, so 2 hours
        Assert.Equal("2026-11-28T12:07:00Z", boalf["from"]); Assert.Equal("2026-11-28T14:07:00Z", boalf["to"]);
        var pn = ParameterDefaults.For(ApiCatalog.Find("GET /datasets/PN/stream")!, now);
        Assert.Equal("2026-11-28T13:07:00Z", pn["from"]); Assert.Equal("2026-11-28T14:07:00Z", pn["to"]);
        Assert.Equal("29", pn["settlementPeriodFrom"]); Assert.Equal("29", pn["settlementPeriodTo"]);
    }

    [Fact]
    public void Settled_metered_data_starts_25_days_back()
    {
        var now = new DateTime(2026, 11, 28, 14, 7, 0, DateTimeKind.Utc);
        var op = ApiCatalog.Find("GET /datasets/B1610/stream")!;   // every window parameter optional: a heavy dataset still gets one, by the harvester's pair order
        var b = ParameterDefaults.For(op, now);
        Assert.Equal("2026-11-03", b["settlementDateFrom"]); Assert.Equal("2026-11-03", b["settlementDateTo"]);
        Assert.Null(b["publishDateTimeFrom"]);
        Assert.Equal("29", b["settlementPeriodFrom"]); Assert.Equal("29", b["settlementPeriodTo"]);
        Assert.Contains(("settlementDateFrom", "2026-11-03T00:00:00Z"), new InsightsPageModel(op, now).Request().Query);
    }

    [Fact]
    public void Optional_parameters_start_empty_except_format()
    {
        var v = ParameterDefaults.For(ApiCatalog.Find("GET /datasets/FUELINST/stream")!, DateTime.UtcNow);
        Assert.All(v.Where(kv => kv.Key != "format"), kv => Assert.Null(kv.Value));
    }
}

public class ResponseRowsTests
{
    static CatalogOperation Op(string rowsAt, params string[] cols) =>
        new("GET /x", "GET", "/x", "T", new[] { "T" }, "s", null, false, Array.Empty<string>(), Array.Empty<CatalogParameter>(), rowsAt, null, cols.Select(c => new CatalogColumn(c, "string", null, null, true, null)).ToList(), Array.Empty<string>());

    [Fact]
    public void Rows_in_a_data_wrapper_keep_schema_order_then_extra_fields()
    {
        var (rows, cols, note) = ResponseRows.Read(Op("data", "b", "a"), """{"data":[{"a":1,"b":"x","c":2.50}],"metadata":{}}""");
        Assert.Single(rows); Assert.Null(note);
        Assert.Equal(new[] { "b", "a", "c" }, cols);
        Assert.Equal("2.50", ResponseRows.Cell(rows[0], "c"));   // numbers as published, never re-rounded
        Assert.Equal("x", ResponseRows.Cell(rows[0], "b"));
        Assert.Equal("", ResponseRows.Cell(rows[0], "missing"));
    }

    [Fact]
    public void Bare_arrays_single_objects_and_value_lists()
    {
        Assert.Equal(2, ResponseRows.Read(Op("root", "a"), """[{"a":1},{"a":null}]""").Rows.Count);
        var one = ResponseRows.Read(Op("object", "a"), """{"a":{"k":1}}""");
        Assert.Single(one.Rows); Assert.Equal("""{"k":1}""", ResponseRows.Cell(one.Rows[0], "a"));
        var vals = ResponseRows.Read(Op("root"), """["X","Y"]""");
        Assert.Equal(new[] { "(value)" }, vals.Columns); Assert.Equal("Y", ResponseRows.Cell(vals.Rows[1], "(value)"));
    }

    [Fact]
    public void Unexpected_shapes_and_non_json_are_reported_not_thrown()
    {
        var r = ResponseRows.Read(Op("data", "a"), """[{"a":1}]""");
        Assert.Single(r.Rows); Assert.NotNull(r.Note);
        var x = ResponseRows.Read(Op("none"), "<xml/>");
        Assert.Empty(x.Rows); Assert.Contains("not JSON", x.Note);
        Assert.Equal("settlementDate: The value is not valid.", ResponseRows.ErrorText("""{"errors":{"settlementDate":["The value is not valid."]}}"""));
    }

    [Fact]
    public async Task Offline_source_returns_the_url_and_makes_no_request()
    {
        var op = ApiCatalog.Find("GET /datasets/FUELINST/stream")!;
        var m = new InsightsPageModel(op, DateTime.UtcNow);
        var r = await new OfflineInsightsSource().FetchAsync(m.ToRequest(), default);
        Assert.False(r.Ok); Assert.Null(r.HttpStatus); Assert.Equal(m.Request().Url, r.Url); Assert.Equal(op.Id, r.OperationId);
        Assert.Equal(op.Columns.Select(c => c.Name), r.Columns);
        _ = JsonSerializer.Serialize(r.Parameters);
    }
}
