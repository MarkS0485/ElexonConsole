using System.Globalization;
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

/// <summary>Financials, laid out like a trading terminal: a session strip, a ticker band of KPI tiles with sparklines and up/down changes, cumulative spend today
/// against yesterday, last week and the 7-day spread with the end-of-day ESTIMATE as a dashed fan, hourly system-price candles with accepted volume, spend per
/// half-hour, a watchlist of units, fuel aggregates and the day totals (the Per meter page's totals, same code). Money is indicative (EBOCF, DISBSAD).</summary>
public sealed class FinancialsPage : IPage
{
    readonly AppModel _m; readonly FinancialsService _svc;
    readonly Tile _today = new("Spend today so far", ""), _yday = new("Yesterday", ""), _dod = new("vs yesterday same time", ""), _avg = new("7-day average", ""), _mtd = new("Month to date", ""),
        _est = new("Est. today (estimate)", ""), _per = new("Per MWh balanced", "£/MWh"), _ssp = new("Avg system price", "£/MWh"), _niv = new("NIV latest", "MWh");
    readonly LineChart _cum = new(), _bars = new(); readonly CandleChart _candles = new(); readonly Dial _vsAvg = new(), _vsY = new();
    readonly DataTable _movers = new(), _fuels = new(), _totals = new(); readonly TextBlock _head = Lead(), _notes = Note(), _session = T("", Ty.Body, Pal.Text, true), _sessionSub = T("", Ty.Caption, Pal.Muted);
    readonly Border _open = Kit.Pill("OPEN", Pal.Green); string _sort = "gbp";
    public string Title => "Financials";
    public Control View { get; }
    public bool Fills => true;

    public FinancialsPage(AppModel m)
    {
        _m = m; _svc = new FinancialsService(m.Feeds, m.DataDir);
        _movers.RowClicked += tag => { if (tag is string u) m.OpenUnit?.Invoke(u); };
        var method = "Spend = accepted offers + accepted bids (indicative BM unit cashflows, EBOCF, signs as Elexon publishes: offers paid to units are +, bids mostly -) + non-BM balancing actions (DISBSAD cost). " +
            "Pending half-hours are not counted. The end-of-day figure is an ESTIMATE: the rest of the day follows a profile (half same weekday last week, half the 7-day mean) scaled by how today has run against it so far; the range is how far that method was out on each of the last 7 days. Not a forecast of record.";
        ToolTip.SetTip(_est, method); ToolTip.SetTip(_head, method); ToolTip.SetTip(_cum, method);
        var strip = Kit.Frame(Kit.Strip(_open, _session, _sessionSub)); strip.Padding = new Thickness(12, 6);
        var sortStrip = Kit.Strip(Label("Sort"), Kit.Btn("£ TODAY", () => { _sort = "gbp"; Update(); }), Kit.Btn("CHANGE", () => { _sort = "chg"; Update(); }), Kit.Btn("MWH", () => { _sort = "mwh"; Update(); }));
        var dials = Kit.Row((_vsAvg, 1), (_vsY, 1));
        var r2 = Kit.Row((Kit.Card("Cumulative spend today", _cum, "against yesterday, last week and the 7-day spread; dashed = ESTIMATE"), 1.7), (Kit.Card("System price, hourly candles", _candles, "open/close = the two half-hours; bars = accepted MWh"), 1.25),
            (Kit.Rows((Kit.Card("Pace", dials, "today vs 7-day average; estimate vs yesterday"), 1.2), (Kit.ScrollCard("Headline", V(Sp.Inner, _head, _notes)), 1)), 1.15));
        var r3 = Kit.Row((Kit.Card("Movers", Kit.Stack((sortStrip, 0), (_movers, 1)), "top units by spend today; click a row to open the unit"), 1.8), (Kit.Card("Spend per half-hour", _bars, "red = over twice the 7-day mean"), 1.05),
            (Kit.Rows((Kit.Card("By fuel type", _fuels, "net cashflow today"), 1), (Kit.Card("Day totals", _totals, "the Per meter totals, without the per-meter maths"), 1.25)), 1.3));
        View = Kit.Rows((strip, 0), (new KpiBand(_today, _yday, _dod, _avg, _mtd, _est, _per, _ssp, _niv), 0), (r2, 1), (r3, 1.1));
    }

    static string M(double v) => (v < 0 ? "-£" : "£") + (Math.Abs(v) >= 1e6 ? (Math.Abs(v) / 1e6).ToString("0.00", CultureInfo.InvariantCulture) + "m" : Math.Abs(v) >= 1e3 ? (Math.Abs(v) / 1e3).ToString("0", CultureInfo.InvariantCulture) + "k" : Math.Abs(v).ToString("0", CultureInfo.InvariantCulture));
    static string Arrow(double d) => d > 0 ? "▲" : d < 0 ? "▼" : "■";
    static IBrush Up(double d) => d > 0 ? Pal.Red : d < 0 ? Pal.Green : Pal.Muted;   // spend up is bad for the system: red; down: green

    public void Update()
    {
        var now = DateTime.UtcNow; var (dd, cur) = SettlementTime.At(now); var end = SettlementTime.MidnightUtc(dd.AddDays(1)); var left = end - now;
        _session.Text = $"SETTLEMENT DAY {dd:ddd dd MMM yyyy}   ·   HALF-HOUR {cur}/{SettlementTime.PeriodsInDay(dd)}   ·   CLOSES {Hm(end)} IN {(int)left.TotalHours}h{left.Minutes:00}m";
        UpdateTotals();
        var (r, _, err) = _m.Od.Get("fin", ct => _svc.RefreshAsync(ct), TimeSpan.FromMinutes(2));
        if (r == null)
        {
            string msg = err != null ? "could not load the balancing cashflows: " + err : "loading today's balancing cashflows...";
            _head.Text = msg; _sessionSub.Text = "INDICATIVE (EBOCF, DISBSAD)"; _cum.SetEmpty(err == null ? "loading..." : "no data"); _bars.SetEmpty(err == null ? "loading..." : "no data"); _candles.SetEmpty(err == null ? "loading..." : "no data");
            _movers.Set(new[] { "Unit" }, new double[] { 0 }, Array.Empty<TableRow>(), msg); return;
        }
        var t = r.Today; int n = t.Periods, last = r.LastPublished;
        _sessionSub.Text = $"last published half-hour {last}{(r.Pending > 0 ? $" · {r.Pending} pending" : "")} · INDICATIVE (EBOCF, DISBSAD)";

        // ---- ticker band ----
        var cumToday = new List<double>(); double acc = 0; for (int i = 0; i < last; i++) { if (t.Published[i]) acc += t.Spend(i); cumToday.Add(acc); }
        _today.Set(M(r.TodaySoFar), $"to half-hour {last}", Pal.Amber); _today.SetSpark(cumToday, Pal.Amber);
        if (r.Yesterday is { } y) { _yday.Set(M(y.Total), $"{y.PublishedCount}/{y.Periods} half-hours"); var cy = new List<double>(); double a = 0; for (int i = 0; i < y.Periods; i++) { a += y.Published[i] ? y.Spend(i) : 0; cy.Add(a); } _yday.SetSpark(cy, Pal.Muted); }
        else _yday.Set("…", "loading history");
        if (r.YesterdaySameTime is { } ys) { double dlt = r.TodaySoFar - ys; _dod.Set($"{Arrow(dlt)} {M(Math.Abs(dlt))}", ys != 0 ? $"{100 * dlt / Math.Abs(ys):+0.0;-0.0}% at half-hour {last}" : "", Up(dlt)); _dod.SubBrush(Up(dlt)); }
        else _dod.Set("…", "needs yesterday");
        if (r.Avg7 is { } a7) { _avg.Set(M(a7), $"full day, {r.History.Count} days"); _avg.SetSpark(r.History.OrderBy(x => x.Date).Select(x => x.Total).ToList(), Pal.Accent); } else _avg.Set("…", "loading history");
        _mtd.Set(r.Mtd is { } mt ? M(mt) : "…", r.Mtd != null ? $"{r.MtdDays} days" : $"{r.MtdDays - 1} of {r.MtdDaysWanted - 1} earlier days cached");
        if (r.Estimate is { } e) { _est.Set("~" + M(e), $"range {M(r.EstimateLow!.Value)}-{M(r.EstimateHigh!.Value)}", Pal.Accent); }
        else _est.Set("n/a", r.EstimateNote);
        _per.Set(r.CostPerMwh is { } cpm ? "£" + N0(cpm) : "n/a", $"{N0(r.AcceptedMwh)} MWh accepted");
        _ssp.Set(r.AvgSsp is { } s ? "£" + F(s, 0) : "n/a", "mean of published half-hours"); _ssp.SetSpark(Enumerable.Range(0, last).Select(i => t.Ssp[i]).ToList(), Pal.Accent);
        _niv.Set(r.NivNow is { } nv ? N0(nv) : "n/a", r.NivNow is { } nv2 ? (nv2 > 0 ? "system short" : "system long") : "");

        // ---- cumulative chart ----
        List<ChartPt> Cum(FinDay d, int upto) { var l = new List<ChartPt> { new(0, 0) }; double c = 0; for (int i = 0; i < Math.Min(upto, d.Periods); i++) { c += d.Published[i] ? d.Spend(i) : 0; l.Add(new ChartPt(i + 1, c)); } return l; }
        var ser = new List<ChartSeries>();
        if (r.History.Count >= 2)
        {
            var lo = new List<ChartPt> { new(0, 0) }; var hi = new List<ChartPt> { new(0, 0) };
            for (int i = 0; i < n; i++) { var vals = r.History.Where(h => i < h.Periods).Select(h => h.SpendTo(i + 1)).ToList(); if (vals.Count == 0) continue; lo.Add(new ChartPt(i + 1, vals.Min())); hi.Add(new ChartPt(i + 1, vals.Max())); }
            ser.Add(new ChartSeries("7-day range", Pal.Border, lo)); ser.Add(new ChartSeries("", Pal.Border, hi));
        }
        if (r.LastWeek is { } lw) ser.Add(new ChartSeries("last week", Pal.Magenta, Cum(lw, n)));
        if (r.Yesterday is { } yy) ser.Add(new ChartSeries("yesterday", Pal.Muted, Cum(yy, n)));
        ser.Add(new ChartSeries("today", Pal.Amber, Cum(t, last), SeriesKind.Area));
        if (r.ProjectedCum is { } pc)
        {
            ChartPt Start() => new(last, r.TodaySoFar);
            ser.Add(new ChartSeries("estimate", Pal.Accent, new[] { Start() }.Concat(Enumerable.Range(last, n - last).Select(i => new ChartPt(i + 1, pc[i]))).ToList(), SeriesKind.Dash));
            ser.Add(new ChartSeries("", Pal.Muted, new[] { Start() }.Concat(Enumerable.Range(last, n - last).Select(i => new ChartPt(i + 1, r.ProjectedLow![i]))).ToList(), SeriesKind.Dash));
            ser.Add(new ChartSeries("", Pal.Muted, new[] { Start() }.Concat(Enumerable.Range(last, n - last).Select(i => new ChartPt(i + 1, r.ProjectedHigh![i]))).ToList(), SeriesKind.Dash));
        }
        _cum.XMarker = (last, $"half-hour {last}");
        _cum.Set("", "£", ser, 0, n, Ticks.Period(dd, n).Select(x => (x.Item1 - 1, x.Item2)).ToList(), null, null, v => M(v));

        // ---- spend per half-hour ----
        var mean = Enumerable.Range(0, n).Select(i => r.History.Where(h => i < h.Periods).Select(h => h.Spend(i)).DefaultIfEmpty(double.NaN).Average()).ToArray();
        var cost = new List<ChartPt>(); var recv = new List<ChartPt>(); var hot = new List<ChartPt>();
        for (int i = 0; i < last; i++) { if (!t.Published[i]) continue; double v = t.Spend(i); var pt = new ChartPt(i + 1, v); if (v > 0 && !double.IsNaN(mean[i]) && mean[i] > 0 && v > 2 * mean[i]) hot.Add(pt); else if (v >= 0) cost.Add(pt); else recv.Add(pt); }
        _bars.Set("", "£ per half-hour", new[] { new ChartSeries("cost", Pal.Amber, cost, SeriesKind.Bars, 1), new ChartSeries("receipt", Pal.Green, recv, SeriesKind.Bars, 1), new ChartSeries("over 2x mean", Pal.Red, hot, SeriesKind.Bars, 1) },
            1, n + 1, Ticks.Period(dd, n), Math.Min(0, cost.Concat(recv).Concat(hot).Select(p => p.V).DefaultIfEmpty(0).Min()), null, v => M(v));

        // ---- hourly candles from the half-hourly system sell price, accepted MWh as volume ----
        var candles = new List<CandleChart.Candle>();
        for (int h = 0; h * 2 < n; h++)
        {
            var px = new[] { h * 2, h * 2 + 1 }.Where(i => i < n && !double.IsNaN(t.Ssp[i])).Select(i => t.Ssp[i]).ToList(); if (px.Count == 0) continue;
            double vol = (h * 2 < n ? r.PeriodMwh[h * 2] : 0) + (h * 2 + 1 < n ? r.PeriodMwh[h * 2 + 1] : 0);
            candles.Add(new CandleChart.Candle(h + 0.5, px[0], px.Max(), px.Min(), px[^1], vol, h % 3 == 0 ? Hm(SettlementTime.PeriodStartUtc(dd, h * 2 + 1)) : ""));
        }
        if (candles.Count == 0) _candles.SetEmpty("no system prices published yet"); else _candles.Set(candles, 0, n / 2.0, "£/MWh system sell price", "MWh");

        // ---- dials ----
        if (r.Avg7SameTime is { } at && at > 0) { double pct = 100 * r.TodaySoFar / at; _vsAvg.Set(Math.Min(pct, 200), 0, 200, Zones(), $"{pct:0}%", "spend vs 7-day average at this time", 100); }
        else _vsAvg.Set(0, 0, 200, Zones(), "n/a", "waiting for history", 100);
        if (r.Estimate is { } est && r.YesterdayTotal is { } yt && yt > 0) { double pct = 100 * est / yt; _vsY.Set(Math.Min(pct, 200), 0, 200, Zones(), $"~{pct:0}%", "estimate vs yesterday (ESTIMATE)", 100); }
        else _vsY.Set(0, 0, 200, Zones(), "n/a", r.Estimate == null ? "no estimate yet" : "waiting for yesterday", 100);

        _head.Text = r.Headline; _notes.Text = string.Join("\n", r.Notes.Append(r.EstimateNote));

        // ---- watchlist ----
        var mv = _sort switch { "chg" => r.Movers.OrderByDescending(x => Math.Abs(x.VsYesterday ?? 0)), "mwh" => r.Movers.OrderByDescending(x => Math.Abs(x.Mwh)), _ => r.Movers.OrderByDescending(x => Math.Abs(x.Gbp)) };
        _movers.Set(new[] { "Unit", "Station / party", "£ today", "MWh", "£/MWh", "Share", "vs yesterday", "Today" }, new double[] { 88, 0, 74, 72, 54, 54, 84, 76 }, mv.Take(25).Select(x =>
        {
            var sp = new Spark(); sp.Set(x.ByPeriod.Select((v, i) => x.ByPeriod.Take(i + 1).Sum()).ToList(), x.Gbp >= 0 ? Pal.Amber : Pal.Green);
            string chg = x.VsYesterday is { } c ? $"{Arrow(c)} {M(Math.Abs(c))}" : "-";
            return new TableRow(new[] { x.Unit, x.Name, M(x.Gbp), N0(x.Mwh), x.GbpPerMwh is { } g ? N0(g) : "-", $"{x.SharePct:0.0}%", chg, "" }, x.Unit,
                new IBrush?[] { null, null, x.Gbp >= 0 ? Pal.Amber : Pal.Green, null, null, null, x.VsYesterday is { } c2 ? Up(c2) : Pal.Muted }, new Control?[] { null, null, null, null, null, null, null, sp });
        }).ToList(), "no cashflows published yet today");
        _fuels.Set(new[] { "Fuel type", "£ today", "Share" }, new double[] { 0, 90, 60 }, r.Fuels.Take(12).Select(f =>
            new TableRow(new[] { f.Fuel, M(f.Gbp), r.Fuels.Sum(x => Math.Abs(x.Gbp)) is var tot && tot > 0 ? $"{100 * Math.Abs(f.Gbp) / tot:0}%" : "-" }, null, new IBrush?[] { null, f.Gbp >= 0 ? Pal.Amber : Pal.Green })).ToList(), "none yet");
    }

    static IReadOnlyList<(double, double, IBrush)> Zones() => new (double, double, IBrush)[] { (0, 100, Pal.Green), (100, 150, Pal.Amber), (150, 200, Pal.Red) };

    /// <summary>The Per meter page's day totals (same cache entry, same DayMoney.Items code), total column only.</summary>
    void UpdateTotals()
    {
        var (c, _, err) = PageUtil.CashDay(_m);
        if (c == null) { _totals.Set(new[] { "Item" }, new double[] { 0 }, Array.Empty<TableRow>(), err != null ? "could not load the day's cashflows: " + err : "loading the day's indicative cashflows (a large download)..."); return; }
        var items = DayMoney.Items(c, _m.Feeds.Price.Data?.Rows ?? Array.Empty<SystemPrice>(), _m.Feeds.Demand.Data?.Rows ?? Array.Empty<DemandOutturn>());
        _totals.Set(new[] { "Item", "Source", "Total today" }, new double[] { 0, 92, 96 }, items.Select(i => new TableRow(new[] { i.Label, i.Source, Gbp(i.Total) })).ToList());
    }
}
