using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ElexonConsole.Elexon;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Metrics;
using ElexonConsole.UI;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

public sealed record FcBundle(DateOnly Date, WindSolar[] Actual, WindSolar[] DayAhead, WindFor[] WindFor, DemandForecast[] First, DemandForecast[] Latest, string? Note);

/// <summary>Wind and solar actual against the day-ahead forecast with live error, and demand outturn against the first and latest forecast.</summary>
public sealed class ForecastsPage : IPage
{
    readonly AppModel _m; readonly TextBlock _err = Body(), _note = Note();
    readonly LineChart _wind = PageUtil.Chart(), _solar = PageUtil.Chart(), _nat = PageUtil.Chart(), _tsd = PageUtil.Chart();
    public string Title => "Forecasts";
    public Control View { get; }
    public bool Fills => true;

    public ForecastsPage(AppModel m)
    {
        _m = m;
        var l = Kit.Rows((Kit.Card("Wind", _wind, "actual B1630, day-ahead B1440, WINDFOR, FUELINST"), 1), (Kit.Card("Solar", _solar, "actual B1630, day-ahead B1440"), 1));
        var r = Kit.Rows((Kit.Card("National demand", _nat, "INDO against NDF"), 1), (Kit.Card("Transmission system demand", _tsd, "ITSDO against TSDF"), 1));
        View = Kit.Rows((Kit.Row((l, 1), (r, 1)), 1), (Kit.Card("Live error", _err, "actual minus forecast; positive = more than forecast", false), 0), (Kit.Footnote(_note), 0));
    }

    async Task<FcBundle> Load()
    {
        var api = _m.Api; var now = DateTime.UtcNow; var d = SettlementTime.LocalDate(now); var mid = SettlementTime.MidnightUtc(d); var end = SettlementTime.MidnightUtc(d.AddDays(1)); var notes = new List<string>();
        async Task<T[]> Try<T>(string name, Func<Task<IReadOnlyList<Rec<T>>>> get, string ds) { try { var rows = await get(); foreach (var r in rows) _m.Store.IsNew(ds, r.Raw, now); return rows.Select(r => r.V).ToArray(); } catch (Exception e) { notes.Add(name + ": " + e.Message); return Array.Empty<T>(); } }
        var a = await Try("AGWS", () => api.WindSolarActualAsync(mid, now.AddHours(1), default), "AGWS"); var da = await Try("DGWS", () => api.WindSolarDayAheadAsync(mid, end, default), "DGWS");
        var wf = (await Try("WINDFOR", () => api.WindForecastAsync(default), "WINDFOR")).Where(x => x.StartTime >= mid && x.StartTime < end).ToArray();
        var f1 = await Try("NDF first", () => api.DemandForecastAsync(true, mid, end, default), "NDF_EARLIEST"); var f2 = await Try("NDF latest", () => api.DemandForecastAsync(false, mid, end, default), "NDF_LATEST");
        _m.Store.Flush();
        if (notes.Count == 5) throw new InvalidOperationException(notes[0]);
        return new FcBundle(d, a, da, wf, f1.Where(x => x.Boundary is null or "N").ToArray(), f2.Where(x => x.Boundary is null or "N").ToArray(), notes.Count == 0 ? null : string.Join("; ", notes));
    }

    static SortedDictionary<int, double> ByPeriod(IEnumerable<WindSolar> rows, string psr) => new(rows.Where(r => r.PsrType != null && r.PsrType.StartsWith(psr, StringComparison.OrdinalIgnoreCase))
        .GroupBy(r => (r.StartTime, r.PsrType)).Select(g => g.OrderByDescending(r => r.PublishTime).First()).GroupBy(r => r.SettlementPeriod).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity)));

    public void Update()
    {
        var (d, loading, error) = _m.Od.Get("forecasts", _ => Load(), TimeSpan.FromMinutes(5));
        if (d == null) { _err.Text = error != null ? "could not load the forecasts: " + error : "loading the forecasts..."; return; }
        var mid = SettlementTime.MidnightUtc(d.Date); int periods = SettlementTime.PeriodsInDay(d.Date); double span = periods * 30; var ticks = Ticks.Time(mid, mid.AddMinutes(span));
        ChartPt P(int p, double v) => new((SettlementTime.PeriodStartUtc(d.Date, p) - mid).TotalMinutes, v);
        var wa = ByPeriod(d.Actual, "Wind"); var wfc = ByPeriod(d.DayAhead, "Wind"); var sa = ByPeriod(d.Actual, "Solar"); var sf = ByPeriod(d.DayAhead, "Solar");
        var ws = new List<ChartSeries> { new("actual B1630", Pal.Green, wa.Select(kv => P(kv.Key, kv.Value)).ToList(), SeriesKind.Steps, 30), new("day-ahead B1440", Pal.Accent, wfc.Select(kv => P(kv.Key, kv.Value)).ToList(), SeriesKind.Steps, 30) };
        if (d.WindFor.Length > 0) ws.Add(new("WINDFOR", Pal.Magenta, d.WindFor.Select(x => new ChartPt((x.StartTime - mid).TotalMinutes, x.Generation)).ToList(), SeriesKind.Steps, 30));
        var fuel = _m.Feeds.FuelToday; if (fuel != null) ws.Add(new("FUELINST WIND", Pal.Amber, fuel.Snaps.Where(s => s.Mw.ContainsKey("WIND")).Select(s => new ChartPt((s.T - mid).TotalMinutes, s.Mw["WIND"])).ToList()));
        _wind.Set("Wind, onshore + offshore", "MW", ws, 0, span, ticks, 0);
        _solar.Set("Solar", "MW", new[] { new ChartSeries("actual B1630", Pal.Green, sa.Select(kv => P(kv.Key, kv.Value)).ToList(), SeriesKind.Steps, 30), new ChartSeries("day-ahead B1440", Pal.Accent, sf.Select(kv => P(kv.Key, kv.Value)).ToList(), SeriesKind.Steps, 30) }, 0, span, ticks, 0);
        var dem = _m.Feeds.Demand.Data?.Rows ?? Array.Empty<DemandOutturn>();
        var fb = d.First.GroupBy(x => x.SettlementPeriod).ToDictionary(g => g.Key, g => g.OrderBy(x => x.PublishTime).First()); var lb = d.Latest.GroupBy(x => x.SettlementPeriod).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.PublishTime).First());
        _nat.Set("National demand", "MW", new[] {
            new ChartSeries("outturn INDO", Pal.Green, dem.Where(x => x.InitialDemandOutturn != null).Select(x => P(x.SettlementPeriod, x.InitialDemandOutturn!.Value)).ToList(), SeriesKind.Steps, 30),
            new ChartSeries("first forecast", Pal.Accent, fb.Where(kv => kv.Value.NationalDemand != null).Select(kv => P(kv.Key, kv.Value.NationalDemand!.Value)).ToList(), SeriesKind.Steps, 30),
            new ChartSeries("latest forecast", Pal.Magenta, lb.Where(kv => kv.Value.NationalDemand != null).Select(kv => P(kv.Key, kv.Value.NationalDemand!.Value)).ToList(), SeriesKind.Steps, 30) }, 0, span, ticks);
        _tsd.Set("Transmission system demand", "MW", new[] {
            new ChartSeries("outturn ITSDO", Pal.Green, dem.Where(x => x.InitialTransmissionSystemDemandOutturn != null).Select(x => P(x.SettlementPeriod, x.InitialTransmissionSystemDemandOutturn!.Value)).ToList(), SeriesKind.Steps, 30),
            new ChartSeries("first forecast", Pal.Accent, fb.Where(kv => kv.Value.TransmissionSystemDemand != null).Select(kv => P(kv.Key, kv.Value.TransmissionSystemDemand!.Value)).ToList(), SeriesKind.Steps, 30),
            new ChartSeries("latest forecast", Pal.Magenta, lb.Where(kv => kv.Value.TransmissionSystemDemand != null).Select(kv => P(kv.Key, kv.Value.TransmissionSystemDemand!.Value)).ToList(), SeriesKind.Steps, 30) }, 0, span, ticks);
        string e(double v) => (v >= 0 ? "+" : "") + N0(v);
        var lines = new List<string>();
        int lastA = wa.Count == 0 ? 0 : wa.Keys.Max();
        if (lastA > 0 && wfc.TryGetValue(lastA, out var fw)) lines.Add($"Wind, half-hour {lastA} ({Hm(SettlementTime.PeriodStartUtc(d.Date, lastA))}): actual {N0(wa[lastA])} MW, forecast {N0(fw)} MW, error {e(wa[lastA] - fw)} MW ({(fw != 0 ? 100 * (wa[lastA] - fw) / fw : 0):+0.0;-0.0}%)");
        var cur = fuel?.Snaps.LastOrDefault(s => s.Mw.ContainsKey("WIND"));
        var wnow = cur == null ? null : d.WindFor.FirstOrDefault(x => x.StartTime <= cur.Value.T && cur.Value.T < x.StartTime.AddMinutes(30));
        if (cur != null && wnow != null) lines.Add($"Metered wind {N0(cur.Value.Mw["WIND"])} MW at {Hm(cur.Value.T)} against WINDFOR {N0(wnow.Generation)} MW: error {e(cur.Value.Mw["WIND"] - wnow.Generation)} MW (same wind farms)");
        var lastD = dem.Where(x => x.InitialDemandOutturn != null).OrderBy(x => x.SettlementPeriod).LastOrDefault();
        if (lastD != null && fb.TryGetValue(lastD.SettlementPeriod, out var ff) && ff.NationalDemand != null) lines.Add($"National demand, half-hour {lastD.SettlementPeriod}: outturn {N0(lastD.InitialDemandOutturn!.Value)} MW, first forecast {N0(ff.NationalDemand.Value)} MW, error {e(lastD.InitialDemandOutturn.Value - ff.NationalDemand.Value)} MW");
        _err.Text = lines.Count == 0 ? "no half-hour has both an actual and a forecast yet" : string.Join("\n", lines); _note.Text = (d.Note != null ? "PARTIAL: " + d.Note + "\n" : "") + "B1630 is published a few hours late; B1630 and B1440 include estimated embedded wind and solar, FUELINST and WINDFOR cover transmission-visible wind only.";
    }
}

public sealed record CompareDay(DateOnly Date, SystemPrice[] Price, DemandOutturn[] Demand, WindSolar[] Wind);

/// <summary>Today overlaid on yesterday or the same weekday last week, for system price, national demand and wind.</summary>
public sealed class ComparePage : IPage
{
    readonly AppModel _m; int _back = 1;
    readonly LineChart _price = PageUtil.Chart(), _dem = PageUtil.Chart(), _wind = PageUtil.Chart(); readonly TextBlock _sum = Body(), _head = T("", Ty.Body, Pal.Text, true);
    public string Title => "Compare days";
    public Control View { get; }
    public bool Fills => true;

    public ComparePage(AppModel m)
    {
        _m = m;
        var back = new NumericUpDown { Minimum = 1, Maximum = 60, Value = 1, Width = 100, FormatString = "0" }; back.ValueChanged += (_, e) => { if (e.NewValue is { } v) _back = (int)v; };
        var yday = Kit.Btn("YESTERDAY", () => { _back = 1; back.Value = 1; }); var week = Kit.Btn("SAME DAY LAST WEEK", () => { _back = 7; back.Value = 7; });
        View = Kit.Rows((Kit.Card("Reference day", Kit.Strip(yday, week, Label("Days back"), back, _head), null, false), 0),
            (Kit.Row((Kit.Card("System sell price", _price), 1), (Kit.Card("National demand", _dem), 1)), 1),
            (Kit.Row((Kit.Card("Wind generation", _wind, "B1630, published a few hours late"), 1), (Kit.ScrollCard("Summary", _sum), 1)), 1));
    }

    async Task<CompareDay> Load(DateOnly d)
    {
        var now = DateTime.UtcNow; var m0 = SettlementTime.MidnightUtc(d); var m1 = SettlementTime.MidnightUtc(d.AddDays(1));
        var p = await _m.Api.SystemPricesAsync(d, null, default); var q = await _m.Api.DemandAsync(d, null, default); var w = await _m.Api.WindSolarActualAsync(m0, m1.AddSeconds(-1), default);
        foreach (var r in p) _m.Store.IsNew("DISEBSP", r.Raw, now); foreach (var r in q) _m.Store.IsNew("INDO_ITSDO", r.Raw, now); foreach (var r in w) _m.Store.IsNew("AGWS", r.Raw, now); _m.Store.Flush();
        return new CompareDay(d, p.Select(r => r.V).ToArray(), q.Select(r => r.V).ToArray(), w.Select(r => r.V).Where(x => x.PsrType != null && x.PsrType.StartsWith("Wind", StringComparison.OrdinalIgnoreCase)).ToArray());
    }

    static List<ChartPt> Wind(CompareDay c) => c.Wind.GroupBy(r => (r.StartTime, r.PsrType)).Select(g => g.OrderByDescending(r => r.PublishTime).First()).GroupBy(r => r.SettlementPeriod).Select(g => new ChartPt(g.Key, g.Sum(r => r.Quantity))).ToList();

    public void Update()
    {
        var t = SettlementTime.LocalDate(DateTime.UtcNow); var r = t.AddDays(-_back);
        var (td, _, te) = _m.Od.Get($"day:{t}", _ => Load(t), TimeSpan.FromMinutes(5)); var (rd, _, re) = _m.Od.Get($"day:{r}", _ => Load(r), TimeSpan.FromHours(6));
        _head.Text = $"today {t:ddd dd MMM} against {r:ddd dd MMM}";
        if (td == null || rd == null) { _sum.Text = te ?? re ?? "loading..."; return; }
        int periods = Math.Max(SettlementTime.PeriodsInDay(t), SettlementTime.PeriodsInDay(r)); var ticks = Ticks.Period(t, periods);
        var sum = new List<string>();
        void Block(LineChart c, string title, string unit, List<ChartPt> a, List<ChartPt> b, Func<double, string> fmt)
        {
            c.Set(title, unit, new[] { new ChartSeries($"today {t:dd MMM}", Pal.Green, a, SeriesKind.Steps, 1), new ChartSeries($"{r:ddd dd MMM}", Pal.Accent, b, SeriesKind.Steps, 1) }, 1, periods + 1, ticks, null, null, fmt);
            var bd = b.ToDictionary(p => (int)p.X, p => p.V); var common = a.Where(p => bd.ContainsKey((int)p.X)).ToList();
            if (common.Count == 0) { sum.Add($"{title}: no half-hours in common yet"); return; }
            double ta = common.Average(p => p.V), tb = common.Select(p => bd[(int)p.X]).Average();
            sum.Add($"{title}: over the {common.Count} half-hours published today the average is {fmt(ta)} against {fmt(tb)} ({(ta - tb >= 0 ? "+" : "")}{fmt(ta - tb)}{(tb != 0 ? $", {100 * (ta - tb) / Math.Abs(tb):+0.0;-0.0}%" : "")})");
        }
        Block(_price, "System sell price", "£/MWh", td.Price.Select(x => new ChartPt(x.SettlementPeriod, x.SystemSellPrice)).ToList(), rd.Price.Select(x => new ChartPt(x.SettlementPeriod, x.SystemSellPrice)).ToList(), v => "£" + N0(v));
        Block(_dem, "National demand", "MW", td.Demand.Where(x => x.InitialDemandOutturn != null).Select(x => new ChartPt(x.SettlementPeriod, x.InitialDemandOutturn!.Value)).ToList(), rd.Demand.Where(x => x.InitialDemandOutturn != null).Select(x => new ChartPt(x.SettlementPeriod, x.InitialDemandOutturn!.Value)).ToList(), N0);
        Block(_wind, "Wind generation", "MW", Wind(td), Wind(rd), N0);
        sum.Add("Half-hours are matched by settlement period number, so on a clock-change day the two lines are offset by an hour.");
        _sum.Text = string.Join("\n", sum);
    }
}

public sealed record PeakBundle(DayPeak[] Indicative, DemandForecast[] DayAhead, DailyDemandForecast[] Daily, string? Note);

/// <summary>Triad and peak watch: the season's top three days so far and forecast half-hours that would enter them.</summary>
public sealed class PeakPage : IPage
{
    readonly AppModel _m; readonly TextBlock _top = Body(), _note = Note(); readonly DataTable _hh = new(), _days = new(); readonly LineChart _chart = PageUtil.Chart();
    public string Title => "Triad and peak";
    public Control View { get; }
    public bool Fills => true;

    public PeakPage(AppModel m)
    {
        _m = m;
        var l = Kit.Rows((Kit.Card("Season so far", _top, null, false), 0), (Kit.Card("Forecast half-hours most likely to peak", _hh, "each day's highest, plus any that would enter the top three"), 1));
        var r = Kit.Rows((Kit.Card("Forecast transmission system demand", _chart, "TSDF, next two days"), 1), (Kit.Card("Next days", _days, "daily forecast TSDFD and OCNMFD2 margin"), 1));
        View = Kit.Rows((Kit.Row((l, 1), (r, 1)), 1), (Kit.Footnote(_note), 0));
    }

    async Task<PeakBundle> Load()
    {
        var api = _m.Api; var notes = new List<string>(); var now = DateTime.UtcNow;
        async Task<T[]> Try<T>(string n, Func<Task<IReadOnlyList<Rec<T>>>> get, string ds) { try { var rows = await get(); foreach (var r in rows) _m.Store.IsNew(ds, r.Raw, now); return rows.Select(r => r.V).ToArray(); } catch (Exception e) { notes.Add(n + ": " + e.Message); return Array.Empty<T>(); } }
        var ind = await Try("indicative peaks", () => api.IndicativePeaksAsync(default), "PEAK_INDICATIVE"); var da = await Try("day-ahead", () => api.DemandDayAheadAsync(default), "NDF_TSDF"); var daily = await Try("14-day", () => api.DemandDailyAsync(default), "NDFD_TSDFD");
        _m.Store.Flush(); if (notes.Count == 3) throw new InvalidOperationException(notes[0]);
        return new PeakBundle(ind.Select(p => new DayPeak(DateOnly.Parse(p.SettlementDate), p.SettlementPeriod, p.Demand)).ToArray(), da.Where(x => x.Boundary is null or "N").ToArray(), daily, notes.Count == 0 ? null : string.Join("; ", notes));
    }

    static string Flag(TriadWatch.Level l) => l switch { TriadWatch.Level.Likely => "LIKELY", TriadWatch.Level.Close => "close", _ => "" };
    static IBrush? FlagBrush(TriadWatch.Level l) => l switch { TriadWatch.Level.Likely => Pal.Red, TriadWatch.Level.Close => Pal.Amber, _ => null };

    public void Update()
    {
        var (d, _, err) = _m.Od.Get("peak", _ => Load(), TimeSpan.FromMinutes(5));
        if (d == null) { _top.Text = err != null ? "could not load the peaks: " + err : "loading the indicative peaks and forecasts..."; return; }
        var now = DateTime.UtcNow; var today = SettlementTime.LocalDate(now); var triads = TriadWatch.Select(d.Indicative); var th = TriadWatch.Threshold(triads);
        var lolp = (_m.Feeds.Margin.Data?.Lolp ?? Array.Empty<Lolp>()).ToDictionary(l => l.StartTime, l => l.DeratedMargin);
        var dailyM = (_m.Feeds.Margin.Data?.Daily ?? Array.Empty<DailyMargin>()).ToDictionary(x => DateOnly.FromDateTime(x.ForecastDate), x => x.Margin);
        var lines = new List<string> { TriadWatch.InSeason(today) ? "Triad season (November to February) is in progress." : "Outside the Triad season: flags are off." , "Highest three days so far (indicative operational peaks, days at least 10 clear days apart):" };
        for (int i = 0; i < triads.Count; i++) lines.Add($"  {i + 1}. {triads[i].Date:ddd dd MMM} half-hour {triads[i].Period}: {N0(triads[i].Mw)} MW");
        lines.Add(th is { } t ? $"Third highest (threshold) {N0(t)} MW. LIKELY = would enter the top three; close = within {(int)(TriadWatch.CloseFraction * 100)}% of the threshold, raised to likely when the derated margin is at or below {N0(TriadWatch.TightMarginMw)} MW." : "Fewer than three Triad days so far.");
        _top.Text = string.Join("\n", lines);
        var fc = d.DayAhead.Where(x => x.TransmissionSystemDemand != null && x.StartTime >= now.AddMinutes(-30)).OrderBy(x => x.StartTime).ToList();
        var dayMax = fc.GroupBy(x => SettlementTime.LocalDate(x.StartTime)).ToDictionary(g => g.Key, g => g.Max(x => x.TransmissionSystemDemand!.Value));
        var rows = fc.Select(x => { var pk = new DayPeak(SettlementTime.LocalDate(x.StartTime), x.SettlementPeriod, x.TransmissionSystemDemand!.Value); double? mg = lolp.TryGetValue(x.StartTime, out var mm) ? mm : null; return (X: x, Pk: pk, Mg: mg, Lvl: TriadWatch.Flag(d.Indicative, triads, pk, mg)); })
            .Where(r => r.Pk.Mw >= dayMax[r.Pk.Date] || r.Lvl != TriadWatch.Level.None).OrderByDescending(r => r.Pk.Mw).Take(14).ToList();
        _hh.Set(new[] { "Half-hour starts", "Per", "Forecast MW", "% of 3rd", "Margin MW", "Flag" }, new double[] { 0, 50, 100, 80, 100, 80 },
            rows.Select(r => new TableRow(new[] { SettlementTime.ToLocal(r.X.StartTime).ToString("ddd dd MMM HH:mm"), r.X.SettlementPeriod.ToString(), N0(r.Pk.Mw), th is { } t3 ? $"{100 * r.Pk.Mw / t3:0}%" : "-", r.Mg is { } mg ? N0(mg) : "n/a", Flag(r.Lvl) }, null, new IBrush?[] { null, null, null, null, null, FlagBrush(r.Lvl) })).ToList());
        var mid = SettlementTime.MidnightUtc(today);
        var series = new List<ChartSeries> { new("forecast TSD", Pal.Accent, fc.Select(x => new ChartPt((x.StartTime - mid).TotalMinutes, x.TransmissionSystemDemand!.Value)).ToList(), SeriesKind.Steps, 30) };
        var rl = th is { } t4 ? new[] { (t4, "third highest " + N0(t4), (IBrush)Pal.Red) } : Array.Empty<(double, string, IBrush)>();
        _chart.RefLines = rl; _chart.Set("Forecast transmission system demand", "MW", series, Math.Max(0, (now - mid).TotalMinutes - 30), 2880, Ticks.Time(mid, mid.AddDays(2)));
        _days.Set(new[] { "Date", "Forecast MW", "% of 3rd", "Margin MW", "Flag" }, new double[] { 0, 100, 80, 100, 80 }, d.Daily.Where(x => x.TransmissionSystemDemand != null).OrderBy(x => x.ForecastDate).Select(x =>
        {
            var dd = DateOnly.FromDateTime(x.ForecastDate); var pk = new DayPeak(dd, 0, x.TransmissionSystemDemand!.Value); double? mg = dailyM.TryGetValue(dd, out var m2) ? m2 : null; var lv = TriadWatch.Flag(d.Indicative, triads, pk, mg);
            return new TableRow(new[] { dd.ToString("ddd dd MMM"), N0(pk.Mw), th is { } t5 ? $"{100 * pk.Mw / t5:0}%" : "-", mg is { } m3 ? N0(m3) : "-", Flag(lv) }, null, new IBrush?[] { null, null, null, null, FlagBrush(lv) });
        }).ToList());
        _note.Text = (d.Note != null ? "PARTIAL: " + d.Note + "\n" : "") + "An indication from published forecasts and Elexon's indicative operational peaks, not the official Triad determination.";
    }
}
