using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Metrics;
using ElexonConsole.UI;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

/// <summary>High price acceptances: table (click a row to open the unit), headline sentence, running totals, two dials, and the beep settings.</summary>
public sealed class HighPricePage : IPage
{
    readonly AppModel _m;
    readonly DataTable _table = new();
    readonly TextBlock _headline = Lead(), _window = Note(), _stats = Body(), _status = T("", Ty.Caption, Pal.Muted);
    readonly Dial _dialA = new(), _dialB = new();
    readonly Tile _kThr = new("Threshold", "£/MWh"), _kCount = new("Acceptances today", ""), _kMwh = new("Volume today", "MWh"), _kAvg = new("Weighted average", "£/MWh"), _kMax = new("Highest price", "£/MWh"), _kShare = new("Share of generation", "");
    readonly NumericUpDown _thr = new() { Minimum = 100, Maximum = 100000, Increment = 100, FormatString = "0", Width = 120 };
    readonly NumericUpDown _step = new() { Minimum = 100, Maximum = 100000, Increment = 100, FormatString = "0", Width = 120 };
    readonly CheckBox _bell = new() { Content = "Bell on" }, _mute = new() { Content = "Mute" };
    public string Title => "High price";
    public Control View { get; }
    public bool Fills => true;

    public HighPricePage(AppModel m)
    {
        _m = m; var c = m.Cfg;
        _thr.Value = (decimal)c.HighPriceThresholdGbpPerMwh; _step.Value = (decimal)c.HighPriceStepGbpPerMwh; _bell.IsChecked = c.Bell; _mute.IsChecked = m.Alerts.Muted;
        _thr.ValueChanged += (_, e) => { if (e.NewValue is { } v) { c.HighPriceThresholdGbpPerMwh = (double)v; Save(); m.SetFloor(); } };
        _step.ValueChanged += (_, e) => { if (e.NewValue is { } v) { c.HighPriceStepGbpPerMwh = (double)v; Save(); } };
        _bell.IsCheckedChanged += (_, _) => { c.Bell = _bell.IsChecked == true; Save(); };
        _mute.IsCheckedChanged += (_, _) => m.Alerts.Muted = _mute.IsChecked == true;
        _table.RowClicked += tag => { if (tag is string unit) m.OpenUnit?.Invoke(unit); };
        ToolTip.SetTip(_thr, "Acceptances priced at or above this beep and are listed here"); ToolTip.SetTip(_step, "One extra beep for every step above the threshold");

        var settings = Kit.Strip(Label("Threshold, £/MWh"), _thr, Label("£ per beep"), _step, _bell, _mute, _status);
        var dials = Kit.Row((_dialA, 1), (_dialB, 1));
        var totals = Kit.Scroll(V(Sp.Inner, _headline, _window, _stats));
        var right = Kit.Rows((Kit.Card("Beep settings", settings, "saved to alerts.json", false), 0), (Kit.Card("Headline and running totals", totals), 3), (Kit.Card("Share of generation  ·  average price", dials, "white mark = threshold"), 2));
        View = Kit.Rows((new KpiBand(_kThr, _kCount, _kMwh, _kAvg, _kMax, _kShare), 0), (Kit.Row((Kit.Card("Acceptances at or above the threshold", _table, "newest first, click a row to open the unit, * = estimated"), 1.5), (right, 1)), 1));
    }

    void Save() { _status.Text = _m.Cfg.Save(_m.DataDir) ? "saved" : "could not save alerts.json"; }

    static double Nice(double v) { foreach (var n in new[] { 0.5, 1, 2, 5, 10, 20, 50, 100 }) if (v <= n) return n; return 100; }

    public void Update()
    {
        var c = _m.Cfg; double thr = c.HighPriceThresholdGbpPerMwh, step = c.HighPriceStepGbpPerMwh;
        var (date, cur) = SettlementTime.At(DateTime.UtcNow);
        var data = _m.Feeds.HighPrice.Data; var rows = (data?.Rows ?? Array.Empty<HighAcc>()).Where(r => Math.Abs(r.Price) >= thr).ToList();

        var trs = new List<TableRow>();
        foreach (var r in rows.Take(40))
        {
            _m.Feeds.BmuById.TryGetValue(r.Unit, out var b); string station = Names.Station(b, r.Unit);
            int? beeps = _m.Alerts.BeepsFor(r.Key);
            string bs = beeps == null ? "-" : beeps == 0 ? "0" : $"{beeps} ({BeepCode.Prefix}+{beeps - BeepCode.Prefix})";
            var badge = Kit.Pill(r.Offer ? "HIGH OFFER" : "HIGH BID", Pal.Red); badge.HorizontalAlignment = HorizontalAlignment.Left;
            trs.Add(new TableRow(new[] { Hms(r.Time), r.Time.ToString("HH:mm:ss"), r.Unit, station, (r.Offer ? "offer" : "bid") + (r.Settled ? "" : "*"), (r.Price < 0 ? "-" : "") + "£" + F(Math.Abs(r.Price), 0),
                r.VolumeMwh is { } v ? F(v, 1) + (r.Settled ? "" : "*") : "-", bs, "" }, r.Unit, new IBrush?[] { null, null, null, null, r.Offer ? Pal.Green : Pal.Amber, Pal.Amber }, new Control?[] { null, null, null, null, null, null, null, null, badge }));
        }
        _table.Set(new[] { "Local", "UTC", "BM unit", "Station", "Dir", "£/MWh", "MWh", "Beeps", "Alert" }, new double[] { 74, 74, 96, 0, 54, 64, 66, 66, 92 }, trs,
            data == null ? "loading acceptance prices..." : $"none at or above £{thr:0}/MWh so far today");

        var rep = HighPriceReport.Build(rows, thr, date, cur, _m.Feeds.FuelToday, _m.Feeds.Price.Data?.Rows);
        _headline.Text = rep.Headline; _window.Text = rep.HeadlineWindow;
        _kThr.Set(N0(thr), $"step £{step:0} per beep"); _kCount.Set(rep.Day.Count.ToString(), $"{rep.Day.OfferCount} offers, {rep.Day.BidCount} bids · {rep.Day.Units} units", Pal.Amber);
        _kMwh.Set(F(rep.Day.Mwh, 0) + (rep.Day.Estimated ? "*" : ""), $"offers {F(rep.Day.OfferMwh, 0)}, bids {F(rep.Day.BidMwh, 0)}"); _kAvg.Set(rep.Day.AvgPrice is { } ap0 ? N0(ap0) : "n/a", "volume-weighted", Pal.Amber);
        _kMax.Set(rep.Day.MaxPrice is { } mp0 ? N0(mp0) : "n/a", "by size"); _kShare.Set(rep.Day.PercentOfGeneration is { } sp0 ? F(sp0, sp0 >= 1 ? 1 : 2) + "%" : "n/a", $"of {(rep.Day.GenerationMw is { } gg0 ? N0(gg0) : "n/a")} MW generation");
        string E(HighPriceTotals x) => x.Estimated ? "*" : "";
        string Line(string label, HighPriceTotals x) => x.Count == 0 ? $"{label}: none at or above £{thr:0}" :
            $"{label}: {x.Count} acceptances ({x.OfferCount} offers, {x.BidCount} bids), {x.Units} unit{(x.Units == 1 ? "" : "s")}; {F(x.Mwh, 1)}{E(x)} MWh for £{N0(x.CostGbp)}{E(x)}; weighted average £{(x.AvgPrice is { } a ? N0(a) : "n/a")}{E(x)}; highest £{(x.MaxPrice is { } mp ? N0(mp) : "n/a")}";
        var d = rep.Day; var n = rep.Now;
        var top = d.TopByCost.Count == 0 ? "-" : string.Join(", ", d.TopByCost.Select(u => { _m.Feeds.BmuById.TryGetValue(u.Unit, out var bb); return $"{Names.Station(bb, u.Unit)} £{N0(u.CostGbp)}{E(d)}"; }));
        _stats.Text = string.Join("\n", new[]
        {
            Line($"Today (to end of half-hour {cur})", d),
            $"   offers {F(d.OfferMwh, 1)}{E(d)} MWh £{N0(d.OfferCostGbp)}; bids {F(d.BidMwh, 1)}{E(d)} MWh £{N0(d.BidCostGbp)}; settled {F(d.Mwh - d.EstimatedMwh, 1)} MWh, estimated {F(d.EstimatedMwh, 1)}* MWh",
            $"   top units by cost: {top}",
            $"   moved {(d.MovedMw is { } dm ? N0(dm) : "n/a")}{E(d)} MW on average over {d.Hours:0.#} h = {(d.PercentOfGeneration is { } dp ? F(dp, dp >= 1 ? 1 : 2) : "n/a")}{E(d)}% of {(d.GenerationMw is { } dg ? N0(dg) : "n/a")} MW generation",
            Line($"This half-hour ({cur})", n),
            $"   moved {(n.MovedMw is { } nm ? N0(nm) : "n/a")}{E(n)} MW = {(n.PercentOfGeneration is { } np ? F(np, np >= 1 ? 1 : 2) : "n/a")}{E(n)}% of {(n.GenerationMw is { } ng ? N0(ng) : "n/a")} MW generation",
            "MWh = settled BOAV where published, else estimated from BOALF levels (*). Cost = sum of MWh x price, by size. Average = cost / MWh. Price = highest offer (or largest bid) price among the acceptance's pairs.",
        });

        // dial A: the day's high-price MWh as a share of total generation
        double pct = d.PercentOfGeneration ?? 0, hiP = Nice(Math.Max(0.4, pct * 1.5));
        _dialA.Set(Math.Min(pct, hiP), 0, hiP, new (double, double, IBrush)[] { (0, hiP / 3, Pal.Green), (hiP / 3, hiP * 2 / 3, Pal.Amber), (hiP * 2 / 3, hiP, Pal.Red) },
            d.PercentOfGeneration is { } v2 ? F(v2, v2 >= 1 ? 1 : 2) + "%" : "n/a", $"High-price MWh as % of total generation, day so far (full scale {hiP}%)");
        // dial B: the day's volume-weighted average accepted price against the threshold and the day's mean system price
        double sys = rep.SystemMeanPrice ?? double.NaN, avg = d.AvgPrice ?? 0, hiA = Math.Ceiling(Math.Max(Math.Max(avg, thr), double.IsNaN(sys) ? 0 : sys) * 1.4 / 500) * 500;
        double low = double.IsNaN(sys) ? 0 : Math.Clamp(sys, 0, thr);
        var zones = new List<(double, double, IBrush)>(); if (low > 0) zones.Add((0, low, Pal.Green)); zones.Add((low, thr, Pal.Amber)); zones.Add((thr, hiA, Pal.Red));
        _dialB.Set(Math.Min(avg, hiA), 0, hiA, zones, d.AvgPrice is { } ap ? "£" + N0(ap) : "n/a",
            $"Weighted average accepted £/MWh, day so far. White mark = threshold £{thr:0}" + (double.IsNaN(sys) ? "" : $"; green to the day's mean system price £{N0(sys)}"), thr);
    }
}
