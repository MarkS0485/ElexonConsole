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

/// <summary>Overview: grid frequency (dial, hour and day charts), generation mix, demand and price today, balancing activity and notices.</summary>
public sealed class OverviewPage : IPage
{
    readonly AppModel _m;
    readonly Dial _dial = new() { Width = 260, Height = 200 };
    readonly TextBlock _freqText = T("", 34, Pal.Text, true), _freqSub = T("", 12, Pal.Muted, false, true), _mix = T("", 12.5, Pal.Text, false, true), _bal = T("", 12.5, Pal.Text, false, true), _notes = T("", 12.5, Pal.Text, false, true);
    readonly LineChart _hour = PageUtil.Chart(), _day = PageUtil.Chart(), _dem = PageUtil.Chart(), _price = PageUtil.Chart();
    readonly StackPanel _mixRows = new() { Spacing = 3 };
    public string Title => "Overview";
    public Control View { get; }

    public OverviewPage(AppModel m)
    {
        _m = m;
        var freq = V(10, H(16, _dial, V(4, _freqText, _freqSub)), _hour, _day);
        var gen = V(8, _mixRows, _mix);
        var right = V(12, Kit.Card("Generation by fuel", gen, "FUELINST, transmission-metered"), Kit.Card("Demand today", _dem, "INDO / ITSDO"), Kit.Card("System price today", _price, "DISEBSP"));
        var left = V(12, Kit.Card("Grid frequency", freq, "FREQ, 15 s"), Kit.Card("Balancing and notices", V(6, _bal, _notes)));
        var g = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(14)), new ColumnDefinition(GridLength.Star) } };
        g.Children.Add(left); Grid.SetColumn(right, 2); g.Children.Add(right);
        View = g;
    }

    public void Update()
    {
        var f = _m.Feeds; var now = DateTime.UtcNow; var (date, cur) = SettlementTime.At(now); var mid = SettlementTime.MidnightUtc(date); int periods = SettlementTime.PeriodsInDay(date);
        if (f.Freq.Data is { } fd)
        {
            var s = fd.Stats; var col = Math.Abs(s.Current - 50) <= 0.2 ? Pal.Green : Math.Abs(s.Current - 50) <= 0.5 ? Pal.Amber : Pal.Red;
            _freqText.Text = $"{s.Current:F3} Hz"; _freqText.Foreground = col;
            double pct = s.Covered.TotalSeconds > 0 ? 100 * s.Outside.TotalSeconds / s.Covered.TotalSeconds : 0;
            _freqSub.Text = $"{(Math.Abs(s.Current - 50) <= 0.2 ? "within the normal band 49.8-50.2 Hz" : Math.Abs(s.Current - 50) <= 0.5 ? "outside 49.8-50.2 Hz" : "outside the statutory limits 49.5-50.5 Hz")}\ntoday low {s.Min:F3}, high {s.Max:F3}, average {s.Avg:F3} Hz; outside the band {pct:F1}% of the time\nlatest reading {Hms(s.At)} ({Age(now - s.At)} ago)";
            _dial.Set(s.Current, 49.4, 50.6, new (double, double, IBrush)[] { (49.4, 49.5, Pal.Red), (49.5, 49.8, Pal.Amber), (49.8, 50.2, Pal.Green), (50.2, 50.5, Pal.Amber), (50.5, 50.6, Pal.Red) }, $"{s.Current:F3}", "frequency, Hz");
            var from = now.AddMinutes(-60);
            _hour.Set("Last 60 minutes", "Hz", new[] { new ChartSeries("frequency", Pal.Green, fd.Points.Where(p => p.MeasurementTime >= from).Select(p => new ChartPt((p.MeasurementTime - from).TotalMinutes, p.Frequency)).ToList()) }, 0, 60, Ticks.Time(from, now), 49.7, 50.3, v => v.ToString("F2"));
            _day.Set("Today", "Hz", new[] { new ChartSeries("frequency", Pal.Accent, fd.Points.Select(p => new ChartPt((p.MeasurementTime - mid).TotalMinutes, p.Frequency)).ToList()) }, 0, periods * 30, Ticks.Time(mid, mid.AddMinutes(periods * 30)), 49.7, 50.3, v => v.ToString("F2"));
        }
        else _freqText.Text = f.Freq.Error ?? "loading...";

        _mixRows.Children.Clear();
        if (f.Fuel.Data is { } fu)
        {
            var rows = fu.Rows.OrderByDescending(r => Math.Abs(r.Generation)).ToList(); double mx = Math.Max(1, rows.Max(r => Math.Abs(r.Generation)));
            foreach (var r in rows)
            {
                string name = r.FuelType.StartsWith("INT") ? Names.Interconnector(r.FuelType) : Names.Fuel(r.FuelType);
                var bar = new SignedBar { Width = 260 }; bar.Neg = Pal.Orange; bar.Pos = Ticks.FuelBrush(r.FuelType);
                bar.Set(r.Generation, mx * 2);   // centre line = zero, so the scale is doubled
                _mixRows.Children.Add(H(10, new TextBlock { Text = name, Width = 130, Foreground = Pal.Text, FontSize = 12.5 }, new TextBlock { Text = N0(r.Generation) + " MW", Width = 90, TextAlignment = TextAlignment.Right, Foreground = Pal.Muted, FontSize = 12.5 }, bar));
            }
            double total = fu.Rows.Where(r => !r.FuelType.StartsWith("INT")).Sum(r => r.Generation), low = fu.Rows.Where(r => new[] { "WIND", "NUCLEAR", "NPSHYD", "BIOMASS" }.Contains(r.FuelType)).Sum(r => r.Generation);
            var carbon = Carbon.Estimate(fu.Rows.Select(r => (r.FuelType, r.Generation)));
            _mix.Text = $"Total generation {N0(total)} MW at {Hm(fu.StartTime)}; low-carbon share (wind, nuclear, hydro, biomass) {(total > 0 ? 100 * low / total : 0):F0}%" + (carbon != null ? $"; carbon intensity ESTIMATE, not validated: {N0(carbon.Intensity)} gCO2/kWh" : "");
        }
        if (f.Demand.Data is { } dd) _dem.Set("National and transmission demand", "MW", new[] {
            new ChartSeries("INDO", Pal.Green, dd.Rows.Where(r => r.InitialDemandOutturn != null).Select(r => new ChartPt(r.SettlementPeriod, r.InitialDemandOutturn!.Value)).ToList(), SeriesKind.Bars, 1),
            new ChartSeries("ITSDO", Pal.Accent, dd.Rows.Where(r => r.InitialTransmissionSystemDemandOutturn != null).Select(r => new ChartPt(r.SettlementPeriod, r.InitialTransmissionSystemDemandOutturn!.Value)).ToList(), SeriesKind.Steps, 1) }, 1, periods + 1, Ticks.Period(date, periods), 0);
        if (f.Price.Data is { } pr) _price.Set("System sell price", "£/MWh", new[] { new ChartSeries("sell", Pal.Amber, pr.Rows.Select(r => new ChartPt(r.SettlementPeriod, r.SystemSellPrice)).ToList(), SeriesKind.Bars, 1) }, 1, periods + 1, Ticks.Period(date, periods), null, null, v => "£" + N0(v));

        if (f.Acc.Data is { } a)
            _bal.Text = $"Balancing actions accepted today: {a.Count} ({a.SoCount} for system reasons), {a.PerMinute:F1} a minute now, {a.Last60} in the last 60 minutes\nsettled offers {N0(a.OfferMwh)} MWh, bids {N0(a.BidMwh)} MWh; wind turned down (settled bids) {N0(a.WindBidMwh)} MWh";
        var lines = new List<string>();
        if (f.Margin.Data is { } mg)
        {
            var next = mg.Lolp.Where(l => l.StartTime >= now.AddMinutes(-30)).Take(12).ToList();
            if (next.Count > 0) lines.Add($"Margin: lowest spare capacity in the next {next.Count} half-hours {N0(next.Min(l => l.DeratedMargin))} MW; highest loss-of-load probability {next.Max(l => l.LossOfLoadProbability):F4}");
        }
        var warns = (f.Warn.Data?.Rows ?? Array.Empty<SysWarn>()).Where(w => SettlementTime.LocalDate(w.PublishTime) == date).ToList();
        lines.Add(warns.Count == 0 ? "System warnings today: none" : $"System warnings today: {warns.Count}; latest {Hms(warns[0].PublishTime)} {warns[0].WarningType}");
        _notes.Text = string.Join("\n", lines);
    }
}
