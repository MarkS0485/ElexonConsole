using System.Text.Json;
using ElexonConsole.Insights;
using ElexonConsole.Metrics;
using Xunit;

namespace ElexonConsole.Core.Tests;

/// <summary>Response shape classification on the whole catalog, and shapes and charts of real recorded responses (Fixtures/, recorded 2026-11-28; no network).</summary>
public class ChartShapeTests
{
    public static IEnumerable<object[]> AllOperations() => ApiCatalog.Operations.Select(o => new object[] { o.Id });

    static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    static readonly FixtureInsightsSource Src = new(Dir);

    static (CatalogOperation Op, InsightsResult R, ResponseShape Shape) Load(string file)
    {
        var f = Src.Fixtures.Single(x => x.File == file); var op = ApiCatalog.Find(f.Operation)!;
        var r = Src.Result(op, f); return (op, r, ResponseShape.Of(op, r.Rows, r.Columns));
    }

    static IReadOnlyList<JsonElement> Rows(string json) { using var d = JsonDocument.Parse(json); return d.RootElement.EnumerateArray().Select(e => e.Clone()).ToList(); }

    [Theory]
    [MemberData(nameof(AllOperations))]
    public void Every_operation_classifies_from_the_catalog(string id)
    {
        var op = ApiCatalog.Find(id)!;
        var s = ResponseShape.Of(op);
        Assert.Equal(op.Columns.Select(c => c.Name), s.Columns.Select(c => c.Name));   // every column gets a role, in schema order
        Assert.All(s.Numeric, n => Assert.Equal(ColumnRole.Numeric, s.RoleOf(n)));
        Assert.All(s.Keys, k => Assert.Equal(ColumnRole.Key, s.RoleOf(k)));
        if (s.Time != null) Assert.Contains(s.Time.Column, op.Columns.Select(c => c.Name));
        if (s.NoChartReason == null) Assert.NotNull(s.DefaultNumeric);
        Assert.DoesNotContain("settlementPeriod", s.Numeric);
        // the chart on no rows is never an exception
        Assert.Equal(AutoChartKind.None, AutoChart.Build(s, Array.Empty<JsonElement>()).Kind);
    }

    [Fact]
    public void Catalog_has_chartable_shapes_across_the_tags()
    {
        var chartable = ApiCatalog.Operations.Where(o => ResponseShape.Of(o) is { NoChartReason: null, Time: not null }).ToList();
        Assert.True(chartable.Count > 150, $"{chartable.Count} operations have a time axis and a numeric column");
        Assert.True(chartable.Select(o => o.Tag).Distinct().Count() >= 15);
    }

    [Theory]
    [InlineData("GET /datasets/FUELINST", TimeKind.Instant, "startTime", "generation", "fuelType")]
    [InlineData("GET /datasets/FREQ", TimeKind.Instant, "measurementTime", "frequency", null)]
    [InlineData("GET /datasets/PN", TimeKind.Instant, "timeFrom", "levelFrom", "bmUnit")]
    [InlineData("GET /datasets/TEMP", TimeKind.Day, "measurementDate", "temperature", null)]
    [InlineData("GET /datasets/MID", TimeKind.Instant, "startTime", "price", "dataProvider")]
    [InlineData("GET /datasets/AGPT", TimeKind.Instant, "startTime", "quantity", "psrType")]
    [InlineData("GET /demand/outturn", TimeKind.Instant, "startTime", "initialDemandOutturn", null)]
    [InlineData("GET /forecast/demand/day-ahead", TimeKind.Instant, "startTime", "transmissionSystemDemand", "boundary")]
    [InlineData("GET /balancing/settlement/system-prices/{settlementDate}", TimeKind.Instant, "startTime", "systemSellPrice", null)]
    [InlineData("GET /generation/outturn/interconnectors", TimeKind.Instant, "startTime", "generation", "interconnectorName")]
    public void Catalog_shapes_of_known_datasets(string id, TimeKind kind, string time, string value, string? firstKey)
    {
        var s = ResponseShape.Of(ApiCatalog.Find(id)!);
        Assert.Equal(kind, s.Time!.Kind); Assert.Equal(time, s.Time.Column); Assert.Equal(value, s.DefaultNumeric);
        if (firstKey != null) Assert.Equal(firstKey, s.Keys[0]);
        Assert.Null(s.NoChartReason);
    }

    [Fact]
    public void Settlement_day_and_period_without_start_time_is_the_axis()
    {
        var op = ApiCatalog.Operations.First(o => o.Columns.Any(c => c.Name == "settlementDate") && o.Columns.Any(c => c.Name == "settlementPeriod")
            && !o.Columns.Any(c => c.Name is "startTime" or "timeFrom" or "time" or "measurementTime" or "settlementPeriodStartDateTime" or "halfHourEndTime" or "acceptanceTime" or "notificationTime" or "eventStartTime" or "publishingPeriodCommencingTime"));
        var s = ResponseShape.Of(op);
        Assert.Equal(TimeKind.SettlementPeriod, s.Time!.Kind); Assert.Equal("settlementPeriod", s.Time.Second);
    }

    [Theory]
    [InlineData("SYSPRICES_2026-10-25.json", 50)]
    [InlineData("SYSPRICES_2026-03-29.json", 46)]
    [InlineData("SYSPRICES.json", 48)]
    public void Settlement_period_to_utc_matches_the_published_start_time_on_clock_change_days(string file, int periods)
    {
        var (_, r, _) = Load(file);
        Assert.Equal(periods, r.Rows.Count);
        var axis = new TimeAxis(TimeKind.SettlementPeriod, "settlementDate", "settlementPeriod");
        foreach (var row in r.Rows)
        {
            Assert.True(ResponseShape.TryTimeOf(axis, row, out var t));
            Assert.True(ResponseShape.TryTimeOf(new TimeAxis(TimeKind.Instant, "startTime"), row, out var published));
            Assert.Equal(published, t);
            Assert.Equal(DateTimeKind.Utc, t.Kind);
        }
    }

    [Fact]
    public void Period_beyond_the_day_is_rejected()
    {
        var rows = Rows("""[{"settlementDate":"2026-03-29","settlementPeriod":47},{"settlementDate":"2026-10-25","settlementPeriod":50},{"settlementDate":"2026-11-27","settlementPeriod":49}]""");
        var axis = new TimeAxis(TimeKind.SettlementPeriod, "settlementDate", "settlementPeriod");
        Assert.False(ResponseShape.TryTimeOf(axis, rows[0], out _));
        Assert.True(ResponseShape.TryTimeOf(axis, rows[1], out var t)); Assert.Equal(new DateTime(2026, 10, 25, 23, 30, 0, DateTimeKind.Utc), t);
        Assert.False(ResponseShape.TryTimeOf(axis, rows[2], out _));
    }

    [Fact]
    public void Fuelinst_draws_a_line_per_fuel_type_capped_with_a_note()
    {
        var (_, r, s) = Load("FUELINST.json");
        var c = AutoChart.Build(s, r.Rows);
        Assert.Equal(AutoChartKind.Line, c.Kind);   // 5-minute data: a line, not steps
        Assert.Equal("generation", c.Value); Assert.Equal("fuelType", c.Key);
        int fuels = r.Rows.Select(x => ResponseShape.Text(x, "fuelType")).Distinct().Count();
        Assert.Equal(Math.Min(fuels, AutoChart.MaxSeries), c.Series.Count);
        Assert.Equal(fuels - c.Series.Count, c.OtherKeys);
        if (fuels > AutoChart.MaxSeries) Assert.Contains($"{AutoChart.MaxSeries} largest of {fuels} fuelType values drawn", c.Note);
        var sums = c.Series.Select(x => x.Points.Sum(p => Math.Abs(p.V))).ToList();
        Assert.Equal(sums.OrderByDescending(v => v), sums);   // largest first
        Assert.All(c.Series, x => Assert.True(x.Points.Count > 10));
        Assert.True(c.Ticks.Count >= 3);
    }

    [Fact]
    public void Fuelhh_settlement_periods_draw_as_steps()
    {
        var (_, r, s) = Load("FUELHH.json");
        var c = AutoChart.Build(s, r.Rows);
        Assert.Equal(AutoChartKind.Step, c.Kind); Assert.Equal(30, c.HoldMinutes);
        Assert.Equal("fuelType", c.Key);
        Assert.All(c.Series, x => Assert.Equal(48, x.Points.Count));
        Assert.Equal(48 * 30, c.X1);
    }

    [Fact]
    public void System_prices_step_and_column_choice()
    {
        var (_, r, s) = Load("SYSPRICES.json");
        var c = AutoChart.Build(s, r.Rows);
        Assert.Equal(AutoChartKind.Step, c.Kind); Assert.Equal("systemSellPrice", c.Value); Assert.Null(c.Key);
        Assert.Single(c.Series); Assert.Equal("", c.Series[0].Name);
        Assert.Contains("netImbalanceVolume", c.NumericChoices);
        Assert.DoesNotContain("settlementPeriod", c.NumericChoices);
        var v = AutoChart.Build(s, r.Rows, "netImbalanceVolume");
        Assert.Equal("netImbalanceVolume", v.Value);
        Assert.Equal(ResponseShape.Number(r.Rows[0], "netImbalanceVolume"), v.Series[0].Points.First(p => p.X == (DateTime.Parse(ResponseShape.Text(r.Rows[0], "startTime")!).ToUniversalTime() - c.X0Utc).TotalMinutes).V);
        Assert.Equal("systemSellPrice", AutoChart.Build(s, r.Rows, "noSuchColumn").Value);
    }

    [Fact]
    public void Frequency_is_one_line_with_every_point()
    {
        var (_, r, s) = Load("FREQ.json");
        var c = AutoChart.Build(s, r.Rows);
        Assert.Equal(AutoChartKind.Line, c.Kind); Assert.Single(c.Series); Assert.Equal(r.Rows.Count, c.Series[0].Points.Count);
        Assert.All(c.Series[0].Points, p => Assert.InRange(p.V, 49, 51));
    }

    [Fact]
    public void Physical_notifications_one_series_per_unit_at_most_eight()
    {
        var (_, r, s) = Load("PN.json");
        var c = AutoChart.Build(s, r.Rows);
        Assert.Equal("bmUnit", c.Key); Assert.Equal("levelFrom", c.Value);
        Assert.Equal(AutoChart.MaxSeries, c.Series.Count); Assert.Equal(12 - AutoChart.MaxSeries, c.OtherKeys);
    }

    [Fact]
    public void Day_axis_for_temperature()
    {
        var (_, r, s) = Load("TEMP.json");
        var c = AutoChart.Build(s, r.Rows);
        Assert.Equal(AutoChartKind.Line, c.Kind); Assert.Equal("temperature", c.Value);
        Assert.Equal(SettlementTime.MidnightUtc(r.Rows.Select(x => DateOnly.Parse(ResponseShape.Text(x, "measurementDate")!)).Min()), c.X0Utc);
        Assert.Contains(c.Ticks, t => t.Label.Length == 6);   // dd MMM
    }

    [Fact]
    public void Day_ahead_forecast_splits_by_boundary_when_it_varies()
    {
        var (_, r, s) = Load("DAYAHEAD.json");
        var c = AutoChart.Build(s, r.Rows);
        int boundaries = r.Rows.Select(x => ResponseShape.Text(x, "boundary")).Distinct().Count();
        Assert.Equal(boundaries >= 2 ? "boundary" : null, c.Key);
        Assert.NotEqual(AutoChartKind.None, c.Kind);
    }

    [Fact]
    public void Interconnectors_and_demand_outturn_and_mid_chart()
    {
        foreach (var f in new[] { "INTERCONN.json", "DEMANDOUT.json", "MID.json" })
        {
            var (_, r, s) = Load(f); var c = AutoChart.Build(s, r.Rows);
            Assert.True(c.Kind == AutoChartKind.Step, $"{f}: {c.Kind} {c.Reason}");
            Assert.True(c.PointsDrawn > 20, f);
        }
        var (_, ri, si) = Load("INTERCONN.json");
        Assert.Contains(AutoChart.Build(si, ri.Rows).Series.SelectMany(x => x.Points), p => p.V < 0);   // exports drawn below zero
    }

    [Fact]
    public void Single_period_breakdown_is_a_bar_chart()
    {
        var (_, r, s) = Load("WINDSOLAR.json");
        var c = AutoChart.Build(s, r.Rows);
        Assert.Equal(AutoChartKind.Bar, c.Kind); Assert.Equal("psrType", c.Key); Assert.Equal("quantity", c.Value);
        Assert.Equal(r.Rows.Select(x => ResponseShape.Text(x, "psrType")).Distinct().Count(), c.BarLabels.Count);
        Assert.Equal(c.Series[0].Points.Select(p => p.V).OrderByDescending(v => v), c.Series[0].Points.Select(p => p.V));   // largest first
        Assert.Equal(c.BarLabels, c.Ticks.Select(t => t.Label));
    }

    [Fact]
    public void Current_outturn_without_time_is_a_bar_per_fuel_type()
    {
        var (_, r, s) = Load("OUTCURRENT.json");
        Assert.Null(s.Time);
        var c = AutoChart.Build(s, r.Rows);
        Assert.Equal(AutoChartKind.Bar, c.Kind); Assert.Equal("fuelType", c.Key); Assert.Equal("currentUsage", c.Value);
    }

    [Fact]
    public void Undescribed_response_is_typed_from_its_values()
    {
        var (op, r, s) = Load("FUELINSTHHCUR.json");
        Assert.Equal(CatalogOperation.RowsNone, op.RowsAt); Assert.Empty(op.Columns);
        Assert.Equal(ColumnRole.Key, s.RoleOf("fuelType")); Assert.Equal(ColumnRole.Numeric, s.RoleOf("currentUsage"));
        Assert.Equal(AutoChartKind.Bar, AutoChart.Build(s, r.Rows).Kind);
    }

    [Fact]
    public void Text_only_responses_say_why_there_is_no_chart()
    {
        var (_, r, s) = Load("SYSWARN.json");
        var c = AutoChart.Build(s, r.Rows);
        Assert.Equal(AutoChartKind.None, c.Kind); Assert.Equal("the response has no numeric column to chart", c.Reason);
        var (_, rh, sh) = Load("HEALTH.json");
        Assert.Equal(AutoChartKind.None, AutoChart.Build(sh, rh.Rows).Kind);
    }

    [Fact]
    public void Repeated_times_keep_the_latest_publish()
    {
        var op = ApiCatalog.Find("GET /datasets/NDF")!;
        var rows = Rows("""
            [{"publishTime":"2026-11-27T10:00:00Z","startTime":"2026-11-28T00:00:00Z","settlementDate":"2026-11-28","settlementPeriod":1,"boundary":"N","demand":100},
             {"publishTime":"2026-11-27T12:00:00Z","startTime":"2026-11-28T00:00:00Z","settlementDate":"2026-11-28","settlementPeriod":1,"boundary":"N","demand":200},
             {"publishTime":"2026-11-27T11:00:00Z","startTime":"2026-11-28T00:00:00Z","settlementDate":"2026-11-28","settlementPeriod":1,"boundary":"N","demand":150},
             {"publishTime":"2026-11-27T12:00:00Z","startTime":"2026-11-28T00:30:00Z","settlementDate":"2026-11-28","settlementPeriod":2,"boundary":"N","demand":300}]
            """);
        var s = ResponseShape.Of(op, rows, op.Columns.Select(c => c.Name).ToList());
        var c = AutoChart.Build(s, rows);
        Assert.Equal(AutoChartKind.Step, c.Kind);
        Assert.Equal(new[] { 200.0, 300.0 }, c.Series[0].Points.Select(p => p.V));
        Assert.Contains("latest publishTime per time (2 earlier rows not drawn)", c.Note);
    }

    [Fact]
    public void Tens_of_thousands_of_rows_are_downsampled_keeping_peaks()
    {
        var op = ApiCatalog.Find("GET /datasets/FREQ")!;
        var t0 = new DateTime(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc); int n = 60_000;
        var json = "[" + string.Join(",", Enumerable.Range(0, n).Select(i => $$"""{"dataset":"FREQ","measurementTime":"{{t0.AddSeconds(15 * i):yyyy-MM-ddTHH:mm:ssZ}}","frequency":{{(i == 31_337 ? 49.2 : i == 7 ? 50.4 : 50 + 0.05 * Math.Sin(i / 50.0)).ToString(System.Globalization.CultureInfo.InvariantCulture)}}}""")) + "]";
        var rows = Rows(json);
        var s = ResponseShape.Of(op, rows, op.Columns.Select(c => c.Name).ToList());
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var c = AutoChart.Build(s, rows);
        sw.Stop();
        Assert.Equal(AutoChartKind.Line, c.Kind);
        Assert.True(c.PointsDrawn <= AutoChart.PointBudget, $"{c.PointsDrawn} points");
        Assert.Contains(c.Series[0].Points, p => p.V == 49.2);
        Assert.Contains(c.Series[0].Points, p => p.V == 50.4);
        Assert.Contains("points drawn (min and max kept per bucket)", c.Note);
        Assert.Equal(n, c.RowsUsed);
        Assert.True(sw.ElapsedMilliseconds < 5000, $"{sw.ElapsedMilliseconds} ms");
        var xs = c.Series[0].Points.Select(p => p.X).ToList(); Assert.Equal(xs.OrderBy(x => x), xs);
    }

    [Fact]
    public void Min_max_downsampling_keeps_order_and_extremes()
    {
        var pts = Enumerable.Range(0, 1000).Select(i => new ElexonConsole.UI.ChartPt(i, i % 97)).ToList();
        var d = AutoChart.MinMax(pts, 50);
        Assert.True(d.Count <= 100);
        Assert.Equal(96, d.Max(p => p.V)); Assert.Equal(0, d.Min(p => p.V));
        Assert.Equal(d.Select(p => p.X).OrderBy(x => x), d.Select(p => p.X));
        Assert.Equal(pts.Take(10), AutoChart.MinMax(pts.Take(10).ToList(), 50));   // short series are kept whole
    }

    [Theory]
    [InlineData(2, "HH:mm")]
    [InlineData(48, "HH:mm")]
    [InlineData(24 * 6, "dd MMM")]
    [InlineData(24 * 60, "dd MMM")]
    [InlineData(24 * 400, "MMM yyyy")]
    public void Time_ticks_fit_the_window(int hours, string form)
    {
        var from = new DateTime(2026, 10, 20, 0, 0, 0, DateTimeKind.Utc); var to = from.AddHours(hours);
        var t = AutoChart.TimeTicks(from, to);
        Assert.InRange(t.Count, 2, 12);
        Assert.All(t, x => Assert.InRange(x.X, 0, (to - from).TotalMinutes));
        Assert.Equal(t.Select(x => x.X).OrderBy(x => x), t.Select(x => x.X));
        if (form == "HH:mm") Assert.Matches(@"\d\d:\d\d$", t[^1].Label);
        if (form == "dd MMM") Assert.Matches(@"^\d\d [A-Z][a-z]{2}$", t[^1].Label);
        if (form == "MMM yyyy") Assert.Matches(@"^[A-Z][a-z]{2} \d{4}$", t[^1].Label);
    }

    [Fact]
    public void Fixtures_index_is_complete_and_every_fixture_parses()
    {
        Assert.True(Src.Fixtures.Count >= 15);
        foreach (var f in Src.Fixtures)
        {
            var op = ApiCatalog.Find(f.Operation); Assert.NotNull(op);
            var r = Src.Result(op!, f);
            Assert.True(r.Ok); Assert.True(r.Raw.Length > 0, f.File);
            Assert.StartsWith("https://data.elexon.co.uk/bmrs/api/v1/", f.Url);
            if (f.Operation != "GET /health") Assert.True(r.Rows.Count > 0, f.File);
        }
    }

    [Fact]
    public async Task Fixture_source_answers_recorded_operations_and_is_offline_for_others()
    {
        var op = ApiCatalog.Find("GET /datasets/FREQ")!;
        var r = await Src.FetchAsync(new InsightsRequest(op, new Dictionary<string, string?>()), CancellationToken.None);
        Assert.True(r.Ok); Assert.Equal(200, r.HttpStatus); Assert.Equal("recorded fixture", r.Source);
        var other = ApiCatalog.Find("GET /datasets/BOD")!;
        var o = await Src.FetchAsync(new InsightsRequest(other, ParameterDefaults.For(other, DateTime.UtcNow)), CancellationToken.None);
        Assert.False(o.Ok); Assert.StartsWith("offline", o.Error);
        var found = FixtureInsightsSource.FindDir(AppContext.BaseDirectory);   // the source folder, as the GUI smoke finds it from its bin folder
        Assert.NotNull(found); Assert.True(File.Exists(Path.Combine(found!, "FREQ.json")));
    }

    [Fact]
    public void Evolution_of_one_target_time_falls_back_to_publish_time()
    {
        var op = ApiCatalog.Find("GET /forecast/margin/weekly/evolution")!;
        var rows = Rows("""
            [{"publishTime":"2026-11-20T10:00:00Z","margin":5000,"week":48,"year":2026,"weekStartDate":"2026-11-23"},
             {"publishTime":"2026-11-21T10:00:00Z","margin":5200,"week":48,"year":2026,"weekStartDate":"2026-11-23"},
             {"publishTime":"2026-11-22T10:00:00Z","margin":4900,"week":48,"year":2026,"weekStartDate":"2026-11-23"}]
            """);
        var s = ResponseShape.Of(op, rows, op.Columns.Select(c => c.Name).ToList());
        Assert.Equal("weekStartDate", s.Time!.Column);
        Assert.Contains(s.TimeCandidates, a => a.Column == "publishTime");
        var c = AutoChart.Build(s, rows);
        Assert.Equal(AutoChartKind.Line, c.Kind); Assert.Equal("margin", c.Value);
        Assert.Equal(new[] { 5000.0, 5200, 4900 }, c.Series[0].Points.Select(p => p.V));
        Assert.StartsWith("line over publishTime", c.Note);
    }

    [Fact]
    public void Year_and_calendar_week_make_a_week_axis()
    {
        var op = ApiCatalog.Find("GET /datasets/FOU2T3YW")!;
        var rows = Rows("""
            [{"dataset":"FOU2T3YW","fuelType":"CCGT","publishTime":"2026-11-28T14:00:00Z","calendarWeekNumber":49,"year":2026,"outputUsable":20000},
             {"dataset":"FOU2T3YW","fuelType":"WIND","publishTime":"2026-11-28T14:00:00Z","calendarWeekNumber":49,"year":2026,"outputUsable":15000},
             {"dataset":"FOU2T3YW","fuelType":"CCGT","publishTime":"2026-11-28T14:00:00Z","calendarWeekNumber":50,"year":2026,"outputUsable":21000},
             {"dataset":"FOU2T3YW","fuelType":"WIND","publishTime":"2026-11-28T14:00:00Z","calendarWeekNumber":50,"year":2026,"outputUsable":16000}]
            """);
        var s = ResponseShape.Of(op, rows, op.Columns.Select(c => c.Name).ToList());
        Assert.Equal(TimeKind.IsoWeek, s.Time!.Kind);
        var c = AutoChart.Build(s, rows);
        Assert.Equal(AutoChartKind.Line, c.Kind); Assert.Equal("fuelType", c.Key); Assert.Equal(2, c.Series.Count);
        Assert.Equal(SettlementTime.MidnightUtc(new DateOnly(2026, 11, 30)), c.X0Utc);   // ISO week 49 of 2026 starts Monday 30 November
        Assert.Equal(7 * 1440, c.Series[0].Points[1].X);
    }

    [Fact]
    public void Default_column_prefers_an_average_or_total_to_an_extreme()
    {
        Assert.Equal("buyPriceAverage", ResponseShape.Of(ApiCatalog.Find("GET /balancing/nonbm/disbsad/summary")!).DefaultNumeric);
    }
}
