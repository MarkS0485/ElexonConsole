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

/// <summary>Markets: today's market index price per provider with the system prices and net imbalance, by half-hour.</summary>
public sealed class MarketsPage : IPage
{
    readonly AppModel _m; readonly LineChart _sell = PageUtil.Chart(), _mid = PageUtil.Chart(), _niv = PageUtil.Chart(); readonly DataTable _t = new(); readonly TextBlock _err = Note();
    public string Title => "Markets";
    public Control View { get; }
    public bool Fills => true;

    public MarketsPage(AppModel m)
    {
        _m = m;
        var left = Kit.Rows((Kit.Card("System sell price", _sell, "DISEBSP"), 1), (Kit.Card("Market index price", _mid, "MID, highest provider with volume"), 1), (Kit.Card("Net imbalance (NIV)", _niv, "below zero = system long"), 1));
        View = Kit.Row((left, 1), (Kit.Card("By half-hour", Kit.Stack((_t, 1), (_err, 0)), "newest first"), 1.4));
    }

    public void Update()
    {
        var now = DateTime.UtcNow; var (date, cur) = SettlementTime.At(now); int periods = SettlementTime.PeriodsInDay(date); var mid = SettlementTime.MidnightUtc(date);
        var (mids, _, err) = _m.Od.Get("mid", async _ => (await _m.Api.MarketIndexAsync(mid, now.AddMinutes(30), default)).Select(r => r.V).OrderBy(x => x.StartTime).ToArray(), TimeSpan.FromMinutes(2));
        var pr = _m.Feeds.Price.Data?.Rows ?? Array.Empty<SystemPrice>();
        _err.Text = err != null ? "Market index could not be loaded: " + err : mids == null ? "loading market index..." : ""; _err.IsVisible = _err.Text.Length > 0;
        mids ??= Array.Empty<Mid>(); var ticks = Ticks.Period(date, periods);
        var midBy = mids.GroupBy(x => x.SettlementPeriod).ToDictionary(g => g.Key, g => g.ToList()); var prBy = pr.ToDictionary(x => x.SettlementPeriod);
        _sell.Set("System sell price", "£/MWh", new[] { new ChartSeries("sell", Pal.Amber, pr.Select(x => new ChartPt(x.SettlementPeriod, x.SystemSellPrice)).ToList(), SeriesKind.Bars, 1) }, 1, periods + 1, ticks, null, null, v => "£" + N0(v));
        _mid.Set("Market index price", "£/MWh", new[] { new ChartSeries("MID", Pal.Accent, midBy.Select(kv => (P: kv.Key, V: kv.Value.Where(x => x.Volume > 0).Select(x => x.Price).DefaultIfEmpty(double.NaN).Max())).Where(x => !double.IsNaN(x.V)).Select(x => new ChartPt(x.P, x.V)).ToList(), SeriesKind.Bars, 1) }, 1, periods + 1, ticks, null, null, v => "£" + N0(v));
        _niv.Set("Net imbalance", "MWh", new[] { new ChartSeries("NIV", Pal.Orange, pr.Select(x => new ChartPt(x.SettlementPeriod, x.NetImbalanceVolume)).ToList(), SeriesKind.Bars, 1) }, 1, periods + 1, ticks);
        var providers = mids.Select(x => x.DataProvider ?? "?").Distinct().OrderBy(x => x).ToList();
        var heads = new[] { "Per", "Starts" }.Concat(providers.SelectMany(p => new[] { p + " £", p + " MWh" })).Concat(new[] { "Sell £", "Buy £", "NIV MWh" }).ToArray();
        var rows = new List<TableRow>();
        for (int p = Math.Max(cur, midBy.Keys.DefaultIfEmpty(0).Max()); p >= Math.Max(1, cur - 30); p--)
        {
            var c = new List<string> { p.ToString(), Hm(SettlementTime.PeriodStartUtc(date, p)) };
            foreach (var pv in providers) { var x = midBy.TryGetValue(p, out var l) ? l.FirstOrDefault(y => y.DataProvider == pv) : null; c.Add(x == null ? "-" : Gbp(x.Price, 2)); c.Add(x == null ? "-" : N0(x.Volume)); }
            if (prBy.TryGetValue(p, out var s)) { c.Add(Gbp(s.SystemSellPrice, 2)); c.Add(Gbp(s.SystemBuyPrice, 2)); c.Add(N0(s.NetImbalanceVolume)); } else { c.Add("-"); c.Add("-"); c.Add("-"); }
            rows.Add(new TableRow(c.ToArray()));
        }
        _t.Set(heads, heads.Select((_, i) => i == 0 ? 44.0 : i == 1 ? 64.0 : 0).ToArray(), rows, mids == null ? "loading..." : "no data yet");
    }
}

public sealed record SettleDay(DateOnly Date, SystemPrice[] Prices, Disbsad[] Dis, Netbsad[] Net);

/// <summary>Settlement: per half-hour table for a day (prices, NIV, settled volumes, balancing service adjustments, acceptances). Today uses the live feeds; another day is fetched from Elexon.</summary>
public sealed class SettlementPage : IPage
{
    readonly AppModel _m; DateOnly _date = SettlementTime.LocalDate(DateTime.UtcNow);
    readonly TextBlock _label = T("", Ty.Header, Pal.Text, true), _note = Note(); readonly DataTable _t = new();
    public string Title => "Settlement";
    public Control View { get; }
    public bool Fills => true;

    public SettlementPage(AppModel m)
    {
        _m = m;
        var prev = Kit.Btn("◀ DAY", () => _date = _date.AddDays(-1), "Previous settlement day");
        var next = Kit.Btn("DAY ▶", () => { if (_date < SettlementTime.LocalDate(DateTime.UtcNow)) _date = _date.AddDays(1); }, "Next settlement day (up to today)");
        View = Kit.Rows((Kit.Card("Settlement day", Kit.Strip(prev, _label, next), "DISEBSP, BOAV, DISBSAD, NETBSAD, BOALF", false), 0), (Kit.Card("Half-hours", _t, "newest first"), 1), (Kit.Footnote(_note), 0));
    }

    async Task<SettleDay> Load(DateOnly d)
    {
        var now = DateTime.UtcNow; var m0 = SettlementTime.MidnightUtc(d); var m1 = SettlementTime.MidnightUtc(d.AddDays(1));
        var p = await _m.Api.SystemPricesAsync(d, null, default); var di = await _m.Api.DisbsadAsync(m0, m1, default); var ne = await _m.Api.NetbsadAsync(m0, m1, default);
        foreach (var r in p) _m.Store.IsNew("DISEBSP", r.Raw, now); foreach (var r in di) _m.Store.IsNew("DISBSAD", r.Raw, now); foreach (var r in ne) _m.Store.IsNew("NETBSAD", r.Raw, now); _m.Store.Flush();
        return new SettleDay(d, p.Select(r => r.V).ToArray(), di.Select(r => r.V).ToArray(), ne.Select(r => r.V).ToArray());
    }

    public void Update()
    {
        var d = _date; var today = SettlementTime.LocalDate(DateTime.UtcNow); _label.Text = d.ToString("ddd dd MMM yyyy") + (d == today ? "  (today)" : "");
        var (sd, _, err) = _m.Od.Get($"settle:{d}", _ => Load(d), d == today ? TimeSpan.FromMinutes(2) : TimeSpan.FromHours(6));
        if (sd == null) { _note.Text = ""; _t.Set(new[] { "Per" }, new double[] { 0 }, Array.Empty<TableRow>(), err != null ? "could not load this day: " + err : "loading the settlement day..."); return; }
        int periods = SettlementTime.PeriodsInDay(d); var pr = sd.Prices.ToDictionary(x => x.SettlementPeriod);
        var dis = sd.Dis.GroupBy(x => x.SettlementPeriod).ToDictionary(g => g.Key, g => g.ToList()); var net = sd.Net.GroupBy(x => x.SettlementPeriod).ToDictionary(g => g.Key, g => g.ToList());
        var accN = d == today ? _m.Feeds.AccRows.Where(r => SettlementTime.At(r.TimeFrom).Item1 == d).GroupBy(r => SettlementTime.At(r.TimeFrom).Period).ToDictionary(g => g.Key, g => g.Select(r => (r.Unit, r.AcceptanceNumber)).Distinct().Count()) : new Dictionary<int, int>();
        var boav = d == today ? _m.Feeds.BoavToday : null;
        var rows = new List<TableRow>();
        for (int p = periods; p >= 1; p--)
        {
            if (!pr.TryGetValue(p, out var s) && !dis.ContainsKey(p)) continue;
            double? off = boav != null && boav.TryGetValue(p, out var bv) ? bv.Offers.Sum(x => Math.Max(0, x.TotalVolumeAccepted)) : null, bid = boav != null && boav.TryGetValue(p, out var bv2) ? bv2.Bids.Sum(x => Math.Max(0, -x.TotalVolumeAccepted)) : null;
            var dl = dis.GetValueOrDefault(p); var nl = net.GetValueOrDefault(p);
            rows.Add(new TableRow(new[] { p.ToString(), Hm(SettlementTime.PeriodStartUtc(d, p)), s == null ? "-" : Gbp(s.SystemSellPrice, 2), s == null ? "-" : Gbp(s.SystemBuyPrice, 2), s == null ? "-" : N0(s.NetImbalanceVolume), off is { } o ? N0(o) : "-", bid is { } b ? N0(b) : "-",
                dl == null ? "-" : dl.Count.ToString(), dl == null ? "-" : Gbp(dl.Sum(x => x.Cost)), dl == null ? "-" : N0(dl.Sum(x => x.Volume)), nl == null ? "-" : N0(nl.Sum(x => x.NetBuyPriceVolumeAdjustmentEnergy + x.NetSellPriceVolumeAdjustmentEnergy)), accN.TryGetValue(p, out var an) ? an.ToString() : "-" }));
        }
        _t.Set(new[] { "Per", "Starts", "SSP £", "SBP £", "NIV MWh", "Offers MWh", "Bids MWh", "DISBSAD n", "DISBSAD £", "DISBSAD MWh", "NETBSAD MWh", "Acceptances" }, new double[] { 50, 70, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, rows, "no data");
        _note.Text = d == today ? "Offers and bids are settled BOAV volumes from the live feed; acceptances are distinct (BM unit, acceptance number) from BOALF." : "Another day: prices, balancing service adjustments (DISBSAD) and NETBSAD from Elexon; settled BOAV volumes and acceptance counts are shown for today only in the desktop app (the console reads them from its capture).";
    }
}

/// <summary>Per meter: published money values for the day divided by an assumed number of household meters (--meters, default 27,000,000).</summary>
public sealed class PerMeterPage : IPage
{
    readonly AppModel _m; readonly double _meters; readonly DataTable _t = new(); readonly LineChart _net = PageUtil.Chart(), _cum = PageUtil.Chart(); readonly TextBlock _note = Note();
    public string Title => "Per meter";
    public Control View { get; }
    public bool Fills => true;

    public PerMeterPage(AppModel m)
    {
        _m = m; _meters = m.Meters;
        View = Kit.Rows((Kit.Card("Costs per household meter", _t, $"published £ divided by {N0(_meters)} meters (--meters)", false), 0),
            (Kit.Row((Kit.Card("Net balancing cashflow per half-hour", _net, "per meter, £"), 1), (Kit.Card("Running total today", _cum, "per meter, £"), 1)), 1), (Kit.Footnote(_note), 0));
    }

    public void Update()
    {
        var (c, _, err) = PageUtil.CashDay(_m);
        if (c == null) { _note.Text = err != null ? "could not load the day's cashflows: " + err : "loading the day's indicative cashflows (a large download)..."; return; }
        var cur = SettlementTime.At(DateTime.UtcNow).Period; double periods = Math.Max(1, cur);
        var pr = _m.Feeds.Price.Data?.Rows ?? Array.Empty<SystemPrice>(); var dem = _m.Feeds.Demand.Data?.Rows ?? Array.Empty<DemandOutturn>();
        var items = DayMoney.Items(c, pr, dem);
        _t.Set(new[] { "Item", "Source", "Total today", "Per meter today", "Per half-hour per meter", "Per day (today's average)", "x 30 days", "x 365 days" }, new double[] { 0, 130, 130, 130, 150, 160, 120, 120 },
            items.Select(i => new TableRow(new[] { i.Label, i.Source, Gbp(i.Total), Gbp(i.Total / _meters, 4), Gbp(i.Total / _meters / periods, 5), Gbp(i.Total / periods * 48 / _meters, 3), Gbp(i.Total / periods * 48 * 30 / _meters, 2), Gbp(i.Total / periods * 48 * 365 / _meters, 2) })).ToList());
        var byP = c.Offers.Concat(c.Bids).GroupBy(x => x.SettlementPeriod).OrderBy(g => g.Key).Select(g => (P: g.Key, V: g.Sum(x => x.TotalCashflow) / _meters)).ToList();
        _net.Set("Net cashflow per meter", "£", new[] { new ChartSeries("net", Pal.Accent, byP.Select(x => new ChartPt(x.P, x.V)).ToList(), SeriesKind.Bars, 1) }, 1, 49, Ticks.Period(c.Date, 48), null, null, v => "£" + v.ToString("0.000"));
        double run = 0; _cum.Set("Running total per meter", "£", new[] { new ChartSeries("total", Pal.Green, byP.Select(x => { run += x.V; return new ChartPt(x.P, run); }).ToList()) }, 1, 49, Ticks.Period(c.Date, 48), 0, null, v => "£" + v.ToString("0.00"));
        _note.Text = "Published money values only; signs as Elexon publishes them. Projections are today's average x the number of days, not forecasts. An imbalance cashflow and a constraint cost are not published, so they are not shown. The meter count is an assumption.";
    }
}
