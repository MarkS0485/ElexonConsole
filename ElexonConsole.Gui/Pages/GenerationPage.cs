using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Metrics;
using ElexonConsole.UI;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

/// <summary>Generation: KPI band, then the fuel rows (colour swatch, thin bar track, share and GW) with the interconnector links, the frequency dial and chart, demand and the carbon estimate.</summary>
public sealed class GenerationPage : IPage
{
    readonly AppModel _m; readonly StackPanel _rows = new() { Spacing = 0 }; readonly List<FuelRow> _pool = new();
    readonly Tile _freq = new("Frequency", "Hz"), _dem = new("Demand", "GW"), _gen = new("Generation", "GW"), _low = new("Low-carbon share", ""), _inertia = new("Inertia (estimate)", "GVA·s"), _carbon = new("Carbon (estimate)", "gCO2/kWh");
    readonly Dial _dial = new(); readonly LineChart _hour = new(), _demand = new(), _carbonChart = new(); readonly TextBlock _freqText = Body();
    readonly StackPanel _bal = new() { Spacing = 2 };
    public string Title => "Generation";
    public Control View { get; }
    public bool Fills => true;

    public GenerationPage(AppModel m)
    {
        _m = m;
        var fuel = Kit.ScrollCard("Generation by fuel and interconnectors", _rows, "FUELINST, transmission-metered");
        var freqBody = Kit.Row((Kit.Scroll(_freqText), 1), (_dial, 1));
        var freq = Kit.Card("Grid frequency", Kit.Stack((freqBody, 2), (_hour, 3)), "FREQ, every 15 s");
        var mid = Kit.Rows((freq, 3), (Kit.Card("Demand today", _demand, "INDO, ITSDO"), 2));
        var right = Kit.Rows((Kit.Card("Carbon intensity estimate", _carbonChart, "fixed factors, not validated"), 3), (Kit.ScrollCard("Balancing activity today", _bal, "BOALF, BOAV"), 2));
        View = Kit.Rows((new KpiBand(_freq, _dem, _gen, _low, _inertia, _carbon), 0), (Kit.Row((fuel, 1.1), (mid, 1.5), (right, 1.1)), 1));
    }

    public void Update()
    {
        var f = _m.Feeds; var now = DateTime.UtcNow; var (date, _) = SettlementTime.At(now); var mid = SettlementTime.MidnightUtc(date); int periods = SettlementTime.PeriodsInDay(date);
        if (f.Freq.Data is { } fd)
        {
            var s = fd.Stats; var col = Math.Abs(s.Current - 50) <= 0.2 ? Pal.Green : Math.Abs(s.Current - 50) <= 0.5 ? Pal.Amber : Pal.Red;
            _freq.Set(s.Current.ToString("F3"), $"{s.Current - 50:+0.000;-0.000} Hz dev", col);
            _freqText.Text = $"{(Math.Abs(s.Current - 50) <= 0.2 ? "within the normal band 49.8 - 50.2 Hz" : "outside 49.8 - 50.2 Hz")}\ntoday low {s.Min:F3}, high {s.Max:F3}, average {s.Avg:F3} Hz\nlatest reading {Hms(s.At)}";
            _dial.Set(s.Current, 49.4, 50.6, new (double, double, IBrush)[] { (49.4, 49.5, Pal.Red), (49.5, 49.8, Pal.Amber), (49.8, 50.2, Pal.Green), (50.2, 50.5, Pal.Amber), (50.5, 50.6, Pal.Red) }, s.Current.ToString("F3"), "Hz");
            var from = now.AddMinutes(-60);
            _hour.Set("Last 60 minutes", "Hz", new[] { new ChartSeries("frequency", Pal.Accent, fd.Points.Where(p => p.MeasurementTime >= from).Select(p => new ChartPt((p.MeasurementTime - from).TotalMinutes, p.Frequency)).ToList(), SeriesKind.Area) }, 0, 60, Ticks.Time(from, now), 49.7, 50.3, v => v.ToString("F2"));
        }
        if (f.Fuel.Data is { } fu)
        {
            double total = fu.Rows.Where(r => !r.FuelType.StartsWith("INT")).Sum(r => r.Generation), low = fu.Rows.Where(r => new[] { "WIND", "NUCLEAR", "NPSHYD", "BIOMASS" }.Contains(r.FuelType)).Sum(r => r.Generation);
            _gen.Set(F(total / 1000.0, 2), $"at {Hm(fu.StartTime)}", Pal.Amber); _low.Set(total > 0 ? F(100 * low / total, 0) + "%" : "n/a", "wind, nuclear, hydro, biomass · " + F(low / 1000.0, 1) + " GW");
            var c = Carbon.Estimate(fu.Rows.Select(r => (r.FuelType, r.Generation))); if (c != null) _carbon.Set(N0(c.Intensity), "estimate", Pal.Amber);
            var ordered = fu.Rows.OrderBy(r => r.FuelType.StartsWith("INT") ? 1 : 0).ThenByDescending(r => Math.Abs(r.Generation)).ToList(); double mx = Math.Max(1, ordered.Max(r => Math.Abs(r.Generation)));
            while (_pool.Count < ordered.Count) { var fr = new FuelRow(); _pool.Add(fr); }
            _rows.Children.Clear();
            for (int i = 0; i < ordered.Count; i++)
            {
                var r = ordered[i]; bool ic = r.FuelType.StartsWith("INT");
                _pool[i].Set(ic ? Names.Interconnector(r.FuelType) : Names.Fuel(r.FuelType), ic ? (r.Generation >= 0 ? Pal.Green : Pal.Amber) : Ticks.FuelBrush(r.FuelType), Math.Abs(r.Generation) / mx, (r.Generation < 0 ? "-" : "") + N0(Math.Abs(r.Generation)) + " MW",
                    ic ? (r.Generation >= 0 ? "import" : "export") : (total > 0 ? F(100 * r.Generation / total, 1) + "%" : ""));
                _rows.Children.Add(_pool[i]);
            }
        }
        if (f.Demand.Data is { Rows.Length: > 0 } dd)
        {
            var r = dd.Rows[^1]; _dem.Set(F((r.InitialDemandOutturn ?? 0) / 1000.0, 2), $"half-hour {r.SettlementPeriod}");
            _demand.Set("", "MW", new[] { new ChartSeries("national INDO", Pal.Accent, dd.Rows.Where(x => x.InitialDemandOutturn != null).Select(x => new ChartPt(x.SettlementPeriod, x.InitialDemandOutturn!.Value)).ToList(), SeriesKind.Area),
                new ChartSeries("transmission ITSDO", Pal.Magenta, dd.Rows.Where(x => x.InitialTransmissionSystemDemandOutturn != null).Select(x => new ChartPt(x.SettlementPeriod, x.InitialTransmissionSystemDemandOutturn!.Value)).ToList()) }, 1, periods + 1, Ticks.Period(date, periods));
        }
        if (f.InertiaEst.Data is { } ie) _inertia.Set(F(ie.Current, 1), $"today {F(ie.Min, 0)} to {F(ie.Max, 0)}");
        var day = f.FuelToday;
        if (day != null) { var est = day.Snaps.Select(s => (s.T, R: Carbon.Estimate(s.Mw.Select(kv => (kv.Key, kv.Value))))).Where(x => x.R != null).ToList(); _carbonChart.Set("", "gCO2/kWh", new[] { new ChartSeries("estimate", Pal.Amber, est.Select(e => new ChartPt((e.T - day.Midnight).TotalMinutes, e.R!.Intensity)).ToList(), SeriesKind.Area) }, 0, 1440, Ticks.Time(day.Midnight, day.Midnight.AddDays(1)), 0); }
        if (f.Acc.Data is { } a)
        {
            _bal.Children.Clear();
            _bal.Children.Add(new ValueRow("Actions accepted", N0(a.Count))); _bal.Children.Add(new ValueRow("for system reasons", N0(a.SoCount)));
            _bal.Children.Add(new ValueRow("Rate now", F(a.PerMinute, 1) + " /min")); _bal.Children.Add(new ValueRow("Last 60 minutes", N0(a.Last60)));
            _bal.Children.Add(new ValueRow("Settled offers", N0(a.OfferMwh) + " MWh", Pal.Green)); _bal.Children.Add(new ValueRow("Settled bids", N0(a.BidMwh) + " MWh", Pal.Amber));
            _bal.Children.Add(new ValueRow("Wind turned down", N0(a.WindBidMwh) + " MWh"));
        }
    }
}
