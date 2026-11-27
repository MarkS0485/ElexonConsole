using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ElexonConsole.Elexon;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Metrics;
using ElexonConsole.UI;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

/// <summary>The landing page, laid out like the GridSim MARKET view: a KPI band across the top, a large area chart of the system price taking about two thirds of the width and most
/// of the height, the interconnector list with IMPORT / EXPORT pills beside it, then the headline sentence with its two dials and the live high-price acceptance feed.</summary>
public sealed class MarketPage : IPage
{
    readonly AppModel _m;
    readonly Tile _price = new("System sell price", "£/MWh"), _mkt = new("Market index", "£/MWh"), _niv = new("Net imbalance", "MWh"), _dem = new("Demand", "GW"), _carbon = new("Carbon (estimate)", "gCO2/kWh"), _margin = new("Margin", "MW"), _freq = new("Frequency", "Hz");
    readonly LineChart _chart = new(); readonly StackPanel _ic = new() { Spacing = 2 }; readonly DataTable _hp = new();
    readonly TextBlock _headline = Lead(), _window = Note(), _stats = Body();
    readonly Dial _dialA = new(), _dialB = new();
    public string Title => "Market";
    public Control View { get; }
    public bool Fills => true;

    public MarketPage(AppModel m)
    {
        _m = m; _hp.RowClicked += tag => { if (tag is string u) m.OpenUnit?.Invoke(u); };
        var chartCard = Kit.Card("System sell price  ·  recent half-hours", _chart, "DISEBSP, today and the end of yesterday");
        var dials = Kit.Row((_dialA, 1), (_dialB, 1));
        var text = Kit.Scroll(V(Sp.Inner, _headline, _window, _stats));
        var headlineCard = Kit.Card("Headline  ·  high-price acceptances against total generation", Kit.Row((text, 1.3), (dials, 1)), "dials: share of generation; average price against the threshold");
        var left = Kit.Rows((chartCard, 3), (headlineCard, 2));
        var hpCard = Kit.Card("Live high-price acceptances", _hp, "click a row to open the unit");
        var right = Kit.Rows((Kit.ScrollCard("Interconnectors", _ic, "FUELINST, + import, - export"), 1.15), (hpCard, 1));
        View = Kit.Rows((new KpiBand(_price, _mkt, _niv, _dem, _carbon, _margin, _freq), 0), (Kit.Row((left, 2), (right, 1)), 1));
    }

    public void Update()
    {
        var f = _m.Feeds; var now = DateTime.UtcNow; var (date, cur) = SettlementTime.At(now);
        // KPI band
        if (f.Price.Data is { Rows.Length: > 0 } pr) { var r = pr.Rows[^1]; _price.Set("£" + N0(r.SystemSellPrice), $"buy £{N0(r.SystemBuyPrice)} · half-hour {r.SettlementPeriod}", r.SystemSellPrice >= _m.Cfg.PriceSpikeGbpPerMwh ? Pal.Red : Pal.Amber);
            _niv.Set(N0(r.NetImbalanceVolume), r.NetImbalanceVolume > 0 ? "system short" : "system long", r.NetImbalanceVolume <= _m.Cfg.NivAtOrBelowMwh ? Pal.Amber : null); }
        var (mids, _, _) = _m.Od.Get("mid", async _ => (await _m.Api.MarketIndexAsync(SettlementTime.MidnightUtc(SettlementTime.LocalDate(DateTime.UtcNow)), DateTime.UtcNow.AddMinutes(30), default)).Select(r => r.V).OrderBy(x => x.StartTime).ToArray(), TimeSpan.FromMinutes(2));
        if (mids is { Length: > 0 }) { var last = mids.Where(x => x.Volume > 0).OrderByDescending(x => x.StartTime).FirstOrDefault() ?? mids[^1]; _mkt.Set("£" + F(last.Price, 2), $"{last.DataProvider} · half-hour {last.SettlementPeriod}"); }
        if (f.Demand.Data is { Rows.Length: > 0 } dd) { var r = dd.Rows[^1]; _dem.Set(F((r.InitialDemandOutturn ?? 0) / 1000.0, 2), $"half-hour {r.SettlementPeriod} · transmission {F((r.InitialTransmissionSystemDemandOutturn ?? 0) / 1000.0, 1)} GW"); }
        if (f.Fuel.Data is { } fu)
        {
            var c = Carbon.Estimate(fu.Rows.Select(r => (r.FuelType, r.Generation)));
            double total = fu.Rows.Where(r => !r.FuelType.StartsWith("INT")).Sum(r => r.Generation), low = fu.Rows.Where(r => new[] { "WIND", "NUCLEAR", "NPSHYD", "BIOMASS" }.Contains(r.FuelType)).Sum(r => r.Generation);
            if (c != null) _carbon.Set(N0(c.Intensity), $"low-carbon {(total > 0 ? 100 * low / total : 0):F0}% · estimate", Pal.Amber);
            _ic.Children.Clear();
            foreach (var r in fu.Rows.Where(x => x.FuelType.StartsWith("INT")).OrderBy(x => Names.Interconnector(x.FuelType)))
            {
                bool imp = r.Generation >= 0;
                _ic.Children.Add(new ValueRow(Names.Interconnector(r.FuelType), (imp ? "+" : "-") + F(Math.Abs(r.Generation) / 1000.0, 2) + " GW", imp ? Pal.Green : Pal.Amber, Kit.Pill(imp ? "IMPORT" : "EXPORT", imp ? Pal.Green : Pal.Amber)));
            }
            double net = fu.Rows.Where(x => x.FuelType.StartsWith("INT")).Sum(x => x.Generation);
            var tot = Note($"net {(net >= 0 ? "import" : "export")} {F(Math.Abs(net) / 1000.0, 2)} GW at {Hm(fu.StartTime)}"); tot.Margin = new Thickness(0, 6, 0, 0); _ic.Children.Add(tot);
        }
        if (f.Margin.Data is { } mg) { var next = mg.Lolp.Where(l => l.StartTime >= now.AddMinutes(-30)).Take(6).ToList(); if (next.Count > 0) { var lo = next.MinBy(l => l.DeratedMargin)!; _margin.Set(N0(lo.DeratedMargin), $"next 6 half-hours · LOLP {next.Max(l => l.LossOfLoadProbability):F4}", lo.DeratedMargin <= _m.Cfg.LowMarginMw ? Pal.Red : null); } }
        if (f.Freq.Data is { } fd) _freq.Set(fd.Stats.Current.ToString("F3"), $"{fd.Stats.Current - 50:+0.000;-0.000} Hz dev · {Hms(fd.Stats.At)}", Math.Abs(fd.Stats.Current - 50) <= 0.2 ? Pal.Green : Pal.Red);

        // chart: the last 48 settlement periods, yesterday's tail first
        var yd = date.AddDays(-1);
        var (yp, _, _) = _m.Od.Get("prices-yesterday", async _ => (await _m.Api.SystemPricesAsync(yd, null, default)).Select(r => r.V).ToArray(), TimeSpan.FromHours(6));
        var pts = (yp ?? Array.Empty<SystemPrice>()).Concat(f.Price.Data?.Rows ?? Array.Empty<SystemPrice>()).GroupBy(x => x.StartTime).Select(g => g.First()).OrderBy(x => x.StartTime).TakeLast(48).ToList();
        _chart.Set("", "£/MWh", new[] { new ChartSeries("system sell price", Pal.Accent, pts.Select((x, i) => new ChartPt(i, x.SystemSellPrice)).ToList(), SeriesKind.Area) }, 0, Math.Max(1, pts.Count - 1),
            pts.Select((x, i) => (i, Hm(x.StartTime))).Where(t => t.i % 6 == 0).Select(t => ((double)t.i, t.Item2)).ToList(), null, null, v => "£" + N0(v));

        // headline sentence, dials, feed
        double thr = _m.Cfg.HighPriceThresholdGbpPerMwh; var rows = (f.HighPrice.Data?.Rows ?? Array.Empty<HighAcc>()).Where(r => Math.Abs(r.Price) >= thr).ToList();
        var rep = HighPriceReport.Build(rows, thr, date, cur, f.FuelToday, f.Price.Data?.Rows);
        _headline.Text = rep.Headline; _window.Text = rep.HeadlineWindow; var d = rep.Day;
        _stats.Text = $"Today: {d.Count} acceptances at or above £{thr:0} ({d.OfferCount} offers, {d.BidCount} bids), {F(d.Mwh, 0)}{(d.Estimated ? "*" : "")} MWh, volume-weighted £{(d.AvgPrice is { } a ? N0(a) : "n/a")}, highest £{(d.MaxPrice is { } mx ? N0(mx) : "n/a")}";
        double pct = d.PercentOfGeneration ?? 0, hi = new[] { 0.5, 1, 2, 5, 10, 20, 50, 100 }.FirstOrDefault(n => Math.Max(0.4, pct * 1.5) <= n, 100);
        _dialA.Set(Math.Min(pct, hi), 0, hi, new (double, double, IBrush)[] { (0, hi / 3, Pal.Green), (hi / 3, hi * 2 / 3, Pal.Amber), (hi * 2 / 3, hi, Pal.Red) }, d.PercentOfGeneration is { } v ? F(v, v >= 1 ? 1 : 2) + "%" : "n/a", "share of total generation, day so far");
        double sys = rep.SystemMeanPrice ?? double.NaN, avg = d.AvgPrice ?? 0, top = Math.Ceiling(Math.Max(Math.Max(avg, thr), double.IsNaN(sys) ? 0 : sys) * 1.4 / 500) * 500, lowEdge = double.IsNaN(sys) ? 0 : Math.Clamp(sys, 0, thr);
        var zones = new List<(double, double, IBrush)>(); if (lowEdge > 0) zones.Add((0, lowEdge, Pal.Green)); zones.Add((lowEdge, thr, Pal.Amber)); zones.Add((thr, top, Pal.Red));
        _dialB.Set(Math.Min(avg, top), 0, top, zones, d.AvgPrice is { } ap ? "£" + N0(ap) : "n/a", $"average accepted price; mark = threshold £{thr:0}", thr);
        _hp.Set(new[] { "Time", "Station", "Dir", "£/MWh", "MWh", "Beeps" }, new double[] { 70, 0, 56, 76, 64, 60 }, rows.Take(30).Select(r =>
        {
            f.BmuById.TryGetValue(r.Unit, out var b); int? bp = _m.Alerts.BeepsFor(r.Key);
            return new TableRow(new[] { Hms(r.Time), Names.Station(b, r.Unit), r.Offer ? "offer" : "bid", Gbp(Math.Abs(r.Price)), r.VolumeMwh is { } vv ? F(vv, 1) : "-", bp == null ? "-" : bp.ToString()! }, r.Unit, new IBrush?[] { null, null, r.Offer ? Pal.Green : Pal.Amber, Pal.Amber, null, null });
        }).ToList(), $"none at or above £{thr:0}/MWh yet today");
    }
}
