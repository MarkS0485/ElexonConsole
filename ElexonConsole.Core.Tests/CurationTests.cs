using System.Globalization;
using System.Text.Json;
using ElexonConsole.Insights;
using ElexonConsole.Metrics;
using Xunit;

namespace ElexonConsole.Core.Tests;

/// <summary>The per-operation curation (Insights/InsightsViews.json): every entry parses and names real operations, parameters and columns; every default
/// window is inside the operation's documented limit; the spec corrections are applied and shown; curated charts draw as intended (no network).</summary>
public class CurationTests
{
    public static IEnumerable<object[]> AllOperations() => ApiCatalog.Operations.Select(o => new object[] { o.Id });
    public static IEnumerable<object[]> Entries() => InsightsViews.Document.Views.Select((v, i) => new object[] { i });

    static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    static readonly FixtureInsightsSource Src = new(Dir);

    static IEnumerable<CatalogOperation> Matched(OperationView v) =>
        ApiCatalog.Operations.Where(o => (v.Ops != null && v.Ops.Contains(o.Id)) || (v.Ops == null && v.Datasets != null && v.Datasets.Any(d => InsightsViews.IsDatasetEndpoint(o, d))));

    [Fact]
    public void Views_file_parses_strictly()
    {
        var doc = InsightsViews.Document;
        Assert.False(string.IsNullOrWhiteSpace(doc.About));
        Assert.True(doc.Views.Count >= 40, $"{doc.Views.Count} entries");
        // unknown fields are refused, so a misspelt field cannot be silently ignored
        Assert.ThrowsAny<JsonException>(() => InsightsViews.Parse("""{"views":[{"ops":["GET /datasets/FREQ"],"windw":{"hours":1}}]}"""));
        Assert.ThrowsAny<JsonException>(() => InsightsViews.Parse("""{"views":[{"ops":["GET /datasets/FREQ"],"chart":{"kind":"line","colour":"red"}}]}"""));
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public void Every_entry_names_real_operations_parameters_and_columns(int index)
    {
        var v = InsightsViews.Document.Views[index];
        string at = $"entry {index} ({string.Join(", ", (IEnumerable<string>?)v.Ops ?? v.Datasets ?? Array.Empty<string>())})";
        Assert.True((v.Ops != null) ^ (v.Datasets != null), at + ": exactly one of ops and datasets");
        foreach (var id in v.Ops ?? Array.Empty<string>()) Assert.True(ApiCatalog.Find(id) != null, $"{at}: no operation {id}");
        foreach (var d in v.Datasets ?? Array.Empty<string>()) Assert.True(ApiCatalog.Operations.Any(o => InsightsViews.IsDatasetEndpoint(o, d)), $"{at}: no endpoint /datasets/{d}");
        Assert.False(string.IsNullOrWhiteSpace(v.Why), at + ": every entry records its evidence");
        Assert.True(v.Window != null || v.Values != null || v.Require != null || v.Add != null || v.MaxHours != null || v.Note != null || v.Chart != null || v.Mismatch != null, at + ": sets nothing");
        if (v.Window is { } w)
        {
            Assert.True(w.Hours is null or > 0 && w.Days is null or > 0 && !(w.Hours != null && w.Days != null), at + ": hours or days, positive");
            Assert.True(w.Periods is null or (>= 1 and <= 50), at + ": periods 1 to 50");
            Assert.True(w.LagDays is null or >= 0 && w.LagHours is null or >= 0, at + ": lags are not negative");
        }
        if (v.MaxHours is { } mh) Assert.True(mh > 0, at);
        if (v.Chart is { } c)
        {
            Assert.Contains(c.Kind, ChartView.Kinds);
            if (c.Kind == "none") Assert.False(string.IsNullOrWhiteSpace(c.Reason), at + ": a chart turned off says why");
            if (c.Kind == "stacked") Assert.NotNull(c.Key);
        }
        foreach (var op in Matched(v))
        {
            var eff = InsightsViews.Effective(op);
            var names = eff.Parameters.Select(p => p.Name).ToHashSet();
            foreach (var k in v.Values?.Keys ?? Enumerable.Empty<string>()) Assert.True(names.Contains(k), $"{at}: {op.Id} has no parameter {k}");
            foreach (var r in v.Require ?? Array.Empty<string>()) Assert.True(op.Parameters.Any(p => p.Name == r && !p.Required), $"{at}: {op.Id}: {r} must be a parameter the spec marks optional");
            foreach (var a in v.Add ?? Array.Empty<ExtraParameter>()) Assert.True(op.Parameters.All(p => p.Name != a.Name), $"{at}: {op.Id} already has {a.Name} (use require)");
            if (v.Window?.Pair is { } pair) Assert.True(names.Contains(pair), $"{at}: {op.Id} has no {pair}");
            if (v.Chart is { } ch && op.Columns.Count > 0)
            {
                var cols = op.Columns.Select(x => x.Name).ToHashSet();
                var shape = ResponseShape.Of(op);
                if (ch.Value != null) Assert.True(shape.Numeric.Contains(ch.Value), $"{at}: {op.Id}: {ch.Value} is not a numeric column");
                if (ch.Key is { } key && key != "none") Assert.True(cols.Contains(key), $"{at}: {op.Id} has no column {key}");
                if (ch.Select != null) Assert.True(cols.Contains(ch.Select), $"{at}: {op.Id} has no column {ch.Select}");
            }
            // the defaults with the entry applied build a valid request on every test day
            foreach (var now in PageModelTests.Nows)
            {
                var b = new InsightsPageModel(op, now).Request();
                Assert.True(b.Ok, $"{at}: {op.Id} at {now:u}: {string.Join("; ", b.Errors)}");
            }
        }
    }

    /// <summary>The span of each filled window pair of an operation's defaults, in hours (a date window counts its days inclusively).</summary>
    static IEnumerable<(string From, string To, double Hours)> Windows(CatalogOperation eff, IReadOnlyDictionary<string, string?> v)
    {
        var names = eff.Parameters.ToDictionary(p => p.Name);
        foreach (var p in eff.Parameters)
        {
            if (ParameterDefaults.PairOf(p.Name) is not { } pr || pr.From != p.Name || !names.ContainsKey(pr.To)) continue;
            if (v.GetValueOrDefault(pr.From) is not { } f || v.GetValueOrDefault(pr.To) is not { } t) continue;
            var kind = ParamKinds.Of(p);
            if (RequestBuilder.TryDate(f, out var df) && RequestBuilder.TryDate(t, out var dt)) yield return (pr.From, pr.To, (dt.DayNumber - df.DayNumber + 1) * 24.0);
            else if (kind == ParamKind.DateTime && RequestBuilder.TryDateTime(f, out var tf) && RequestBuilder.TryDateTime(t, out var tt)) yield return (pr.From, pr.To, (tt - tf).TotalHours);
        }
    }

    [Theory]
    [MemberData(nameof(AllOperations))]
    public void Every_default_window_is_inside_the_documented_limit(string id)
    {
        var op = ApiCatalog.Find(id)!; var eff = InsightsViews.Effective(op);
        double? max = ApiLimits.MaxHours(op);
        foreach (var now in PageModelTests.Nows)
        {
            var v = ParameterDefaults.For(op, now);
            foreach (var (f, t, hours) in Windows(eff, v))
            {
                Assert.True(hours > 0, $"{id} at {now:u}: {f}={v[f]} is after {t}={v[t]}");
                if (max != null) Assert.True(hours <= max.Value + 1e-9, $"{id} at {now:u}: {f}..{t} is {hours} h, the documented limit is {max} h");
                Assert.True(hours <= 366 * 24 + 1e-9, $"{id}: {hours} h is more than a year");
            }
            // a settlement-period window stays inside 1..50 and in order
            if (v.GetValueOrDefault("settlementPeriodFrom") is { } spf && v.GetValueOrDefault("settlementPeriodTo") is { } spt) Assert.True(int.Parse(spf) <= int.Parse(spt), $"{id}: periods {spf}..{spt}");
        }
    }

    [Theory]
    [InlineData("GET /datasets/FREQ", 24.0)]
    [InlineData("GET /datasets/SOSO", 24.0)]
    [InlineData("GET /datasets/INDOD", 731 * 24.0)]
    [InlineData("GET /datasets/AGPT", 4 * 24.0)]
    [InlineData("GET /balancing/nonbm/netbsad", 31 * 24.0)]
    [InlineData("GET /market-reports/party-imbalanced-position-period", 24.0)]
    [InlineData("GET /market-reports/party-imbalanced-position-period/stream", 7 * 24.0)]
    [InlineData("GET /datasets/YAFM", 7305 * 24.0)]
    public void Documented_limits_are_read_from_the_spec(string id, double hours) => Assert.Equal(hours, ApiLimits.DocumentedHours(ApiCatalog.Find(id)!));

    [Fact]
    public void Undocumented_limits_come_from_the_curation()
    {
        Assert.Null(ApiLimits.DocumentedHours(ApiCatalog.Find("GET /datasets/LOLPDRM")!));
        Assert.Equal(12, ApiLimits.MaxHours(ApiCatalog.Find("GET /datasets/LOLPDRM")!));
        Assert.Equal(168, ApiLimits.MaxHours(ApiCatalog.Find("GET /datasets/MDV")!));
        Assert.Null(ApiLimits.MaxHours(ApiCatalog.Find("GET /datasets/FUELHH")!));
    }

    [Fact]
    public void Spec_mismatches_found_live_are_corrected_and_shown()
    {
        var now = new DateTime(2026, 11, 28, 14, 7, 0, DateTimeKind.Utc);
        // /lolpdrm/forecast/evolution: the spec lists no parameters, the API requires from and to
        var evo = ApiCatalog.Find("GET /lolpdrm/forecast/evolution")!;
        Assert.DoesNotContain(evo.Parameters, p => p.Name is "from" or "to");
        var m = new InsightsPageModel(evo, now);
        Assert.Contains(m.Fields, f => f.Name == "from" && f.Required && f.Hint.Contains(InsightsViews.MismatchText));
        Assert.Equal("lolpdrm/forecast/evolution?from=2026-11-27T14:07:00Z&to=2026-11-28T14:07:00Z&format=json", m.Request().RelativePath);   // format stays last
        Assert.Contains(m.PageNotes, n => n.StartsWith("Spec mismatch: ") && n.Contains("requires from and to"));
        // /reference/bmunits: partyIds is optional in the spec, required by the API
        var bmu = ApiCatalog.Find("GET /reference/bmunits")!;
        Assert.False(bmu.Parameters.Single(p => p.Name == "partyIds").Required);
        var mb = new InsightsPageModel(bmu, now);
        Assert.True(mb.Fields.Single(f => f.Name == "partyIds").Required);
        Assert.Contains(InsightsViews.MismatchText, mb.Fields.Single(f => f.Name == "partyIds").Hint);
        Assert.Equal("reference/bmunits?partyIds=ADELA&partyIds=LENCO", mb.Request().RelativePath);
        Assert.False(RequestBuilder.Build(mb.Operation, new Dictionary<string, string?>()).Ok);   // the page refuses to send it without partyIds
        Assert.Contains(mb.PageNotes, n => n.Contains("requires partyIds"));
        // the catalog itself is unchanged: the corrections live only in the curation
        Assert.Same(bmu, ApiCatalog.Find("GET /reference/bmunits"));
        Assert.Equal(evo, InsightsViews.Effective(InsightsViews.Effective(evo)) with { Parameters = evo.Parameters });
        Assert.Equal(InsightsViews.Effective(evo).Parameters.Count, InsightsViews.Effective(InsightsViews.Effective(evo)).Parameters.Count);   // idempotent
    }

    [Fact]
    public void Curated_windows_size_the_request()
    {
        var now = new DateTime(2026, 11, 28, 14, 7, 0, DateTimeKind.Utc);
        Dictionary<string, string?> D(string id) => ParameterDefaults.For(ApiCatalog.Find(id)!, now);
        var agws = D("GET /datasets/AGWS");   // 3 days of publications
        Assert.Equal("2026-11-25T14:07:00Z", agws["publishDateTimeFrom"]); Assert.Equal("2026-11-28T14:07:00Z", agws["publishDateTimeTo"]);
        var indo = D("GET /datasets/INDO");   // optional window filled
        Assert.Equal("2026-11-27T14:07:00Z", indo["publishDateTimeFrom"]);
        var pipp = D("GET /market-reports/party-imbalanced-position-period");   // 8 days back, one period
        Assert.Equal("2026-11-20", pipp["startDate"]); Assert.Equal("2026-11-20", pipp["endDate"]);
        Assert.Equal("29", pipp["settlementPeriodFrom"]); Assert.Equal("29", pipp["settlementPeriodTo"]);
        var sp = D("GET /balancing/settlement/system-prices/{settlementDate}/{settlementPeriod}");   // two hours back
        Assert.Equal("2026-11-28", sp["settlementDate"]); Assert.Equal("25", sp["settlementPeriod"]);
        Assert.Equal("total", D("GET /forecast/availability/weekly/evolution")["level"]);
        Assert.Equal("52W", D("GET /forecast/margin/weekly/evolution")["range"]);
        var dyn = D("GET /balancing/dynamic");   // relative tokens
        Assert.Equal("2026-11-27T14:07:00Z", dyn["snapshotAt"]); Assert.Equal("2026-11-28T14:07:00Z", dyn["until"]);
        var b1610 = D("GET /datasets/B1610");   // required by the API, filled 25 days back
        Assert.Equal("2026-11-03", b1610["settlementDate"]);
        var syswarn = D("GET /datasets/SYSWARN");
        Assert.Equal("2026-10-29T14:07:00Z", syswarn["publishDateTimeFrom"]);
        var yatl = D("GET /datasets/YATL");
        Assert.Equal("2025-11-27T14:07:00Z", yatl["publishDateTimeFrom"]);
        var lss = D("GET /lss/load-shape-totals");   // a date window, 4 days back
        Assert.Equal("2026-11-24", lss["fromDate"]); Assert.Equal("2026-11-24", lss["toDate"]);
    }

    [Fact]
    public void Tokens_resolve_relative_to_the_anchor()
    {
        var p = new CatalogParameter("from", "query", "string", "date-time", null, true, null, null, null, null, null, null);
        var d = new CatalogParameter("settlementDate", "query", "string", "date", null, true, null, null, null, null, null, null);
        var t = new DateTime(2026, 10, 25, 23, 40, 0, DateTimeKind.Utc);
        Assert.Equal("2026-10-24T23:40:00Z", ParameterDefaults.Token("{now-24h}", p, t, 50));
        Assert.Equal("2026-10-27T23:40:00Z", ParameterDefaults.Token("{now+2d}", p, t, 50));
        Assert.Equal("2026-10-25", ParameterDefaults.Token("{today}", d, t, 50));   // 23:40 GMT is still 25 October in the UK
        Assert.Equal("2026-10-24", ParameterDefaults.Token("{today-1d}", d, t, 50));
        Assert.Equal("50", ParameterDefaults.Token("{period}", p, t, 50));
        Assert.Null(ParameterDefaults.Token("ADELA", p, t, 50));
    }

    static (CatalogOperation Op, InsightsResult R) Load(string file)
    {
        var f = Src.Fixtures.Single(x => x.File == file); var op = ApiCatalog.Find(f.Operation)!;
        return (op, Src.Result(op, f));
    }

    static IReadOnlyList<JsonElement> Rows(string json) { using var d = JsonDocument.Parse(json); return d.RootElement.EnumerateArray().Select(e => e.Clone()).ToList(); }

    [Fact]
    public void Fuelinst_is_a_stacked_generation_mix_whose_top_is_the_total()
    {
        var (op, r) = Load("FUELINST.json");
        var c = CuratedChart.Build(op, r);
        Assert.Equal(AutoChartKind.Stacked, c.Kind); Assert.Equal("fuelType", c.Key); Assert.Equal("generation", c.Value);
        int fuels = r.Rows.Select(x => ResponseShape.Text(x, "fuelType")).Distinct().Count();
        Assert.Equal(Math.Min(fuels, AutoChart.MaxSeries), c.Series.Count);
        if (fuels > AutoChart.MaxSeries) Assert.StartsWith("other (", c.Series[^1].Name);
        Assert.All(c.Series, s => { Assert.NotNull(s.Lower); Assert.Equal(s.Points.Select(p => p.X), s.Lower!.Select(p => p.X)); });
        // the bands are stacked: each band's bottom is the band below's top (positive values), the first starts at zero
        var first = c.Series[0];
        var byTime = r.Rows.GroupBy(x => DateTime.Parse(ResponseShape.Text(x, "startTime")!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal))
            .ToDictionary(g => (g.Key - c.X0Utc).TotalMinutes, g => g.GroupBy(x => ResponseShape.Text(x, "fuelType")).Sum(fg => ResponseShape.Number(fg.OrderBy(x => ResponseShape.Text(x, "publishTime"), StringComparer.Ordinal).Last(), "generation") ?? 0));
        for (int i = 0; i < first.Points.Count; i++)
        {
            // positive values stack up from zero, negative ones (exports, pumping) down from it, in bands that never cross
            double sum = c.Series.Sum(s => (s.Points[i].V - s.Lower![i].V) - (s.NegTop != null ? s.NegTop[i].V - s.NegLower![i].V : 0));
            Assert.Equal(byTime[first.Points[i].X], sum, 6);   // the mix adds up to every row at that time
            Assert.Equal(0, first.Lower![i].V);
            Assert.All(c.Series, s => { Assert.True(s.Lower![i].V >= 0); if (s.NegTop != null) Assert.True(s.NegTop[i].V <= 0); });
            for (int k = 1; k < c.Series.Count; k++) Assert.Equal(c.Series[k - 1].Points[i].V, c.Series[k].Lower![i].V);   // each band sits on the one below
        }
        Assert.Contains("stacked area", c.Note);
    }

    [Fact]
    public void Fuelhh_is_a_stacked_step_mix()
    {
        var (op, r) = Load("FUELHH.json");
        var c = CuratedChart.Build(op, r);
        Assert.Equal(AutoChartKind.Stacked, c.Kind); Assert.Equal(30, c.HoldMinutes); Assert.Equal(48 * 30, c.X1);
        Assert.Equal(0, c.Series[0].Lower![0].V);
        Assert.Contains("stacked steps", c.Note);
    }

    [Fact]
    public void Frequency_has_reference_lines_and_system_prices_one_step_series()
    {
        var (op, r) = Load("FREQ.json");
        var c = CuratedChart.Build(op, r);
        Assert.Equal(AutoChartKind.Line, c.Kind); Assert.Contains(c.Refs, x => x.Value == 50);
        var (sop, sr) = Load("SYSPRICES.json");
        var s = CuratedChart.Build(sop, sr);
        Assert.Equal(AutoChartKind.Step, s.Kind); Assert.Equal("systemSellPrice", s.Value); Assert.Single(s.Series);
    }

    [Fact]
    public void Soso_prices_draw_every_contract_as_a_dot()
    {
        var op = ApiCatalog.Find("GET /soso/prices")!;
        var rows = Rows("""
            [{"contractIdentification":"NG_1200_1","tradeDirection":"Bid","tradeQuantity":25,"tradePrice":120.5,"traderUnit":"GL1_NG","startTime":"2026-11-28T12:00:00Z","settlementDate":"2026-11-28"},
             {"contractIdentification":"NG_1200_2","tradeDirection":"Bid","tradeQuantity":25,"tradePrice":118.1,"traderUnit":"GL1_NG","startTime":"2026-11-28T12:00:00Z","settlementDate":"2026-11-28"},
             {"contractIdentification":"NG_1200_3","tradeDirection":"Offer","tradeQuantity":25,"tradePrice":90.0,"traderUnit":"GL1_NG","startTime":"2026-11-28T12:00:00Z","settlementDate":"2026-11-28"},
             {"contractIdentification":"NG_1300_1","tradeDirection":"Bid","tradeQuantity":25,"tradePrice":130.0,"traderUnit":"GL1_NG","startTime":"2026-11-28T13:00:00Z","settlementDate":"2026-11-28"}]
            """);
        var r = new InsightsResult(op.Id, new Dictionary<string, string?>(), "", DateTime.UtcNow, 200, null, "[]", "test", null, null, rows, op.Columns.Select(c => c.Name).ToList());
        var c = CuratedChart.Build(op, r);
        Assert.Equal(AutoChartKind.Dots, c.Kind); Assert.Equal("tradePrice", c.Value); Assert.Equal("tradeDirection", c.Key);
        Assert.Equal(4, c.PointsDrawn);   // contracts sharing a time are all drawn
        Assert.Equal(new[] { 120.5, 118.1, 130.0 }, c.Series.Single(s => s.Name == "Bid").Points.Select(p => p.V));
    }

    [Fact]
    public void Dynamic_data_draws_one_dataset_at_a_time()
    {
        var op = ApiCatalog.Find("GET /balancing/dynamic")!;
        var rows = Rows("""
            [{"dataset":"SEL","bmUnit":"U","time":"2026-11-27T16:00:00Z","value":20,"settlementDate":"2026-11-27","settlementPeriod":33},
             {"dataset":"SEL","bmUnit":"U","time":"2026-11-28T09:00:00Z","value":25,"settlementDate":"2026-11-28","settlementPeriod":19},
             {"dataset":"MZT","bmUnit":"U","time":"2026-11-27T10:00:00Z","value":29,"settlementDate":"2026-11-27","settlementPeriod":21},
             {"dataset":"MZT","bmUnit":"U","time":"2026-11-28T10:00:00Z","value":60,"settlementDate":"2026-11-28","settlementPeriod":21}]
            """);
        var r = new InsightsResult(op.Id, new Dictionary<string, string?>(), "", DateTime.UtcNow, 200, null, "[]", "test", null, null, rows, op.Columns.Select(c => c.Name).ToList());
        var c = CuratedChart.Build(op, r);
        Assert.Equal("dataset", c.Select); Assert.Equal(new[] { "MZT", "SEL" }, c.SelectChoices); Assert.Equal("SEL", c.Selected);   // the view's default
        Assert.Equal(AutoChartKind.Step, c.Kind); Assert.Equal(AutoChart.HoldToNext, c.HoldMinutes);
        Assert.Equal(new[] { 20.0, 25 }, c.Series.Single().Points.Select(p => p.V));
        var m = CuratedChart.Build(op, r, selected: "MZT");
        Assert.Equal(new[] { 29.0, 60 }, m.Series.Single().Points.Select(p => p.V));
        Assert.StartsWith("dataset MZT", m.Note);
    }

    [Fact]
    public void Charts_turned_off_say_why_and_the_automatic_chart_is_unchanged_elsewhere()
    {
        var (op, r) = Load("SYSWARN.json");
        var c = CuratedChart.Build(op, r);
        Assert.Equal(AutoChartKind.None, c.Kind); Assert.Contains("text notices", c.Reason);
        Assert.Equal(AutoChartKind.None, CuratedChart.Build(ApiCatalog.Find("GET /datasets/BOD")!, r).Kind);
        // an operation without a curated chart draws exactly the automatic chart
        foreach (var f in new[] { "INTERCONN.json", "DEMANDOUT.json", "DAYAHEAD.json", "OUTCURRENT.json" })
        {
            var (o, rr) = Load(f);
            Assert.Null(InsightsViews.For(o).Chart);
            var auto = AutoChart.Build(ResponseShape.Of(o, rr.Rows, rr.Columns), rr.Rows);
            var cur = CuratedChart.Build(o, rr);
            Assert.Equal(auto.Kind, cur.Kind); Assert.Equal(auto.Note, cur.Note); Assert.Equal(auto.PointsDrawn, cur.PointsDrawn);
        }
    }

    [Fact]
    public void Recorded_soso_dynamic_and_loss_of_load_responses_draw_as_curated()
    {
        var (sop, sr) = Load("SOSOPRICES.json");
        var s = CuratedChart.Build(sop, sr);
        Assert.Equal(AutoChartKind.Dots, s.Kind);
        Assert.Equal(sr.Rows.Count(r => ResponseShape.Number(r, "tradePrice") != null), s.PointsDrawn);   // every contract, none dropped
        Assert.True(sr.Rows.Select(r => ResponseShape.Text(r, "startTime")).Distinct().Count() < sr.Rows.Count);   // many contracts share a time
        var (lop, lr) = Load("LOLPDRMEVO.json");
        var l = CuratedChart.Build(lop, lr);
        Assert.Equal("forecastHorizon", l.Key); Assert.Equal("deratedMargin", l.Value);
        Assert.Equal(lr.Rows.Select(r => ResponseShape.Text(r, "forecastHorizon")).Distinct().Count(), l.Series.Count);
        var (dop, dr) = Load("DYNAMIC.json");
        var d = CuratedChart.Build(dop, dr);
        Assert.Equal("dataset", d.Select); Assert.Equal("SEL", d.Selected);
        Assert.Equal(dr.Rows.Select(r => ResponseShape.Text(r, "dataset")).Distinct().Count(), d.SelectChoices.Count);
        Assert.Equal(AutoChartKind.None, d.Kind);   // one SEL value in force over the window: nothing to draw, but the picker stays
    }

    [Fact]
    public void Bars_are_not_drawn_when_several_rows_share_a_key_and_nothing_says_which_is_latest()
    {
        var op = ApiCatalog.Find("GET /generation/outturn/current")!;
        var cols = op.Columns.Select(c => c.Name).ToList();
        var one = Rows("""[{"fuelType":"CCGT","currentUsage":100},{"fuelType":"WIND","currentUsage":200}]""");
        var s1 = ResponseShape.Of(op, one, cols);
        Assert.Equal(AutoChartKind.Bar, AutoChart.Build(s1, one).Kind);
        var dup = Rows("""[{"fuelType":"CCGT","currentUsage":100},{"fuelType":"CCGT","currentUsage":150},{"fuelType":"WIND","currentUsage":200}]""");
        var c = AutoChart.Build(ResponseShape.Of(op, dup, cols), dup);
        Assert.Equal(AutoChartKind.None, c.Kind); Assert.Contains("share a fuelType", c.Reason);
    }

    [Theory]
    [MemberData(nameof(AllOperations))]
    public void Every_curated_chart_builds_on_empty_and_failed_results(string id)
    {
        var op = ApiCatalog.Find(id)!;
        var empty = new InsightsResult(op.Id, new Dictionary<string, string?>(), "", DateTime.UtcNow, 200, null, "", "test", null, null, Array.Empty<JsonElement>(), op.Columns.Select(c => c.Name).ToList());
        Assert.Equal(AutoChartKind.None, CuratedChart.Build(op, empty).Kind);
        Assert.Equal(AutoChartKind.None, CuratedChart.Build(op, empty with { Error = "HTTP 400" }).Kind);
    }
}
