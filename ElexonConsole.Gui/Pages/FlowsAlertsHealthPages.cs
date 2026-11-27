using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Metrics;
using ElexonConsole.UI;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

/// <summary>Interconnector flows per link with signed bars, and the carbon intensity ESTIMATE (fixed per-fuel factors, not validated).</summary>
public sealed class FlowsPage : IPage
{
    readonly AppModel _m; readonly StackPanel _links = new() { Spacing = 2 };
    readonly TextBlock _net = Note(), _carbon = Body(), _factors = Note();
    readonly LineChart _netChart = PageUtil.Chart(), _carbonChart = PageUtil.Chart();
    readonly DataTable _contrib = new();
    public string Title => "Flows and carbon";
    public Control View { get; }
    public bool Fills => true;

    public FlowsPage(AppModel m)
    {
        _m = m;
        _factors.Text = $"Estimate, not validated. Factors (gCO2/kWh): {string.Join(", ", Carbon.Factors.Select(f => $"{f.Label} {f.Factor:0}"))}. Source: {Carbon.Source}. Norway and Denmark links use the 'other' factor (assumption). Exports excluded; FUELINST is transmission-metered only, so embedded wind and solar are missing and the estimate reads high.";
        var head = new Grid { ColumnDefinitions = { new ColumnDefinition(new GridLength(1.2, GridUnitType.Star)), new ColumnDefinition(new GridLength(1, GridUnitType.Star)), new ColumnDefinition(new GridLength(2.2, GridUnitType.Star)), new ColumnDefinition(new GridLength(1.3, GridUnitType.Star)) }, ColumnSpacing = 10 };
        string[] hs = { "LINK", "NOW", "EXPORT  ·  IMPORT", "TODAY" };
        for (int i = 0; i < 4; i++) { var t = T(hs[i], Ty.Caption, Pal.Muted, true); if (i == 1 || i == 3) t.HorizontalAlignment = HorizontalAlignment.Right; if (i == 2) t.HorizontalAlignment = HorizontalAlignment.Center; Grid.SetColumn(t, i); head.Children.Add(t); }
        var left = Kit.Rows((Kit.Card("Interconnectors", Kit.Stack((head, 0), (Kit.Scroll(_links), 1), (_net, 0)), "positive = import into GB, negative = export, FUELINST", false), 0), (Kit.Card("Net interconnector flow today", _netChart), 1));
        var right = Kit.Rows((Kit.Card("Carbon intensity estimate", Kit.Stack((_carbon, 0), (_carbonChart, 1)), "not validated"), 2), (Kit.Card("What makes up the estimate now", Kit.Stack((_contrib, 1), (_factors, 0))), 3));
        View = Kit.Row((left, 1), (right, 1));
    }

    public void Update()
    {
        var day = _m.Feeds.FuelToday; if (day == null || day.Snaps.Count == 0) { _net.Text = "loading generation by fuel..."; _netChart.SetEmpty("loading..."); return; }
        var last = day.Snaps[^1]; var codes = day.Snaps.SelectMany(s => s.Mw.Keys).Where(k => k.StartsWith("INT", StringComparison.Ordinal)).Distinct().OrderBy(k => Names.Interconnector(k)).ToList();
        _links.Children.Clear(); double netNow = 0, netMwh = 0;
        foreach (var c in codes)
        {
            double now = last.Mw.GetValueOrDefault(c), scale = Math.Max(100, day.Snaps.Max(s => Math.Abs(s.Mw.GetValueOrDefault(c)))), mwh = 0;
            for (int i = 0; i < day.Snaps.Count; i++) mwh += day.Snaps[i].Mw.GetValueOrDefault(c) * (i == 0 ? 5 : Math.Min(10, (day.Snaps[i].T - day.Snaps[i - 1].T).TotalMinutes)) / 60.0;
            netNow += now; netMwh += mwh;
            var bar = new SignedBar(); bar.Set(now, scale);
            var row = new Grid { ColumnDefinitions = { new ColumnDefinition(new GridLength(1.2, GridUnitType.Star)), new ColumnDefinition(new GridLength(1, GridUnitType.Star)), new ColumnDefinition(new GridLength(2.2, GridUnitType.Star)), new ColumnDefinition(new GridLength(1.3, GridUnitType.Star)) }, ColumnSpacing = 10, MinHeight = Sp.Row };
            Control[] cells = { T(Names.Interconnector(c), Ty.Body, Pal.Text, true),
                new TextBlock { Text = N0(now) + " MW", FontFamily = Pal.MonoFont, FontSize = Ty.Mono, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Math.Abs(now) < 1 ? Pal.Muted : now > 0 ? Pal.Green : Pal.Amber },
                bar, new TextBlock { Text = (mwh >= 0 ? "+" : "") + N0(mwh) + " MWh", FontFamily = Pal.MonoFont, FontSize = Ty.Mono, Foreground = Pal.Muted, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center } };
            bar.VerticalAlignment = VerticalAlignment.Center;
            for (int k = 0; k < 4; k++) { Grid.SetColumn(cells[k], k); row.Children.Add(cells[k]); }
            _links.Children.Add(row);
        }
        _net.Text = $"Net now {(netNow >= 0 ? "importing" : "exporting")} {N0(Math.Abs(netNow))} MW; net today {(netMwh >= 0 ? "+" : "")}{N0(netMwh)} MWh. Latest FUELINST snapshot {Hm(last.T)} ({Age(DateTime.UtcNow - last.T)} ago).";
        var pts = day.Snaps.Select(s => new ChartPt((s.T - day.Midnight).TotalMinutes, s.Mw.Where(kv => kv.Key.StartsWith("INT", StringComparison.Ordinal)).Sum(kv => kv.Value))).ToList();
        _netChart.Set("Net interconnector flow", "MW", new[] { new ChartSeries("net (+ import)", Pal.Accent, pts, SeriesKind.Area) }, 0, 1440, Ticks.Time(day.Midnight, day.Midnight.AddDays(1)), Math.Min(0, pts.Min(p => p.V)), Math.Max(0, pts.Max(p => p.V)));
        var est = day.Snaps.Select(s => (s.T, R: Carbon.Estimate(s.Mw.Select(kv => (kv.Key, kv.Value))))).Where(x => x.R != null).ToList();
        if (est.Count == 0) return;
        var cur = est[^1]; var mn = est.MinBy(e => e.R!.Intensity)!; var mx = est.MaxBy(e => e.R!.Intensity)!;
        _carbon.Text = $"Now {N0(cur.R!.Intensity)} gCO2/kWh at {Hm(cur.T)}; today lowest {N0(mn.R!.Intensity)} ({Hm(mn.T)}), highest {N0(mx.R!.Intensity)} ({Hm(mx.T)}), average {N0(est.Average(e => e.R!.Intensity))}";
        _carbonChart.Set("Carbon intensity estimate", "gCO2/kWh", new[] { new ChartSeries("estimate", Pal.Amber, est.Select(e => new ChartPt((e.T - day.Midnight).TotalMinutes, e.R!.Intensity)).ToList(), SeriesKind.Area) }, 0, 1440, Ticks.Time(day.Midnight, day.Midnight.AddDays(1)), 0);
        _contrib.Set(new[] { "Source", "MW", "Share", "gCO2/kWh", "Adds g/kWh" }, new double[] { 0, 90, 70, 90, 90 },
            cur.R.Parts.Take(10).Select(p => new TableRow(new[] { Carbon.Factors.FirstOrDefault(f => f.Code == p.Code).Label ?? p.Code, N0(p.Mw), $"{p.SharePct:0}%", N0(p.Factor), p.Contribution.ToString("0.0") })).ToList());
    }
}

/// <summary>Alerts: active alerts, the log of this session, and the thresholds (editable, saved to alerts.json).</summary>
public sealed class AlertsPage : IPage
{
    readonly AppModel _m; readonly DataTable _active = new(), _log = new(); readonly TextBlock _status = T("", Ty.Caption, Pal.Muted);
    public string Title => "Alerts";
    public Control View { get; }
    public bool Fills => true;

    NumericUpDown Num(double value, double min, double max, double inc, string fmt, Action<double> set)
    {
        var n = new NumericUpDown { Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)inc, Value = (decimal)value, FormatString = fmt, Width = 116 };
        n.ValueChanged += (_, e) => { if (e.NewValue is { } v) { set((double)v); _status.Text = _m.Cfg.Save(_m.DataDir) ? "saved to alerts.json" : "could not save alerts.json"; _m.SetFloor(); } };
        return n;
    }

    public AlertsPage(AppModel m)
    {
        _m = m; var c = m.Cfg;
        var bell = new CheckBox { Content = "Bell", IsChecked = c.Bell }; bell.IsCheckedChanged += (_, _) => { c.Bell = bell.IsChecked == true; _status.Text = c.Save(m.DataDir) ? "saved to alerts.json" : "could not save"; };
        var mute = new CheckBox { Content = "Mute", IsChecked = m.Alerts.Muted }; mute.IsCheckedChanged += (_, _) => m.Alerts.Muted = mute.IsChecked == true;
        var set = Kit.Strip(Label("Frequency below, Hz"), Num(c.FreqLowHz, 49, 50, 0.05, "0.00", v => c.FreqLowHz = v), Label("above, Hz"), Num(c.FreqHighHz, 50, 51, 0.05, "0.00", v => c.FreqHighHz = v),
            Label("Price spike, £/MWh"), Num(c.PriceSpikeGbpPerMwh, 0, 100000, 50, "0", v => c.PriceSpikeGbpPerMwh = v), Label("NIV at or below, MWh"), Num(c.NivAtOrBelowMwh, -10000, 10000, 50, "0", v => c.NivAtOrBelowMwh = v),
            Label("Margin at or below, MW"), Num(c.LowMarginMw, 0, 100000, 250, "0", v => c.LowMarginMw = v), bell, mute, _status);
        View = Kit.Rows((Kit.Card("Thresholds", set, "also --alert-* options and alerts.json", false), 0), (Kit.Card("Active now", _active), 1), (Kit.Card("Log this session", _log, "newest first, also in alerts.log"), 2));
    }

    public void Update()
    {
        var act = _m.Alerts.Active;
        _active.Set(new[] { "Since", "Kind", "Message" }, new double[] { 90, 110, 0 }, act.Select(a => new TableRow(new[] { Hms(a.Utc), a.Kind, a.Message.Replace("\\n", " ") }, null, new IBrush?[] { null, Pal.Red, null })).ToList(), "no alert active");
        _log.Set(new[] { "Time", "Kind", "Message" }, new double[] { 90, 110, 0 }, _m.Alerts.Events.Take(60).Select(a => new TableRow(new[] { Hms(a.Utc), a.Kind, a.Message.Replace("\\n", " ") })).ToList(), "nothing raised yet");
    }
}

/// <summary>Health: Elexon API status, request counts and rate-limit hits, and the age of the last fetch per feed.</summary>
public sealed class HealthPage : IPage
{
    readonly AppModel _m; readonly TextBlock _api = Body(); readonly DataTable _feeds = new();
    public string Title => "Health";
    public Control View { get; }
    public bool Fills => true;
    public HealthPage(AppModel m) { _m = m; View = Kit.Rows((Kit.Card("Elexon API", _api, "health endpoint, once a minute, never retried", false), 0), (Kit.Card("Data feeds", _feeds, "last success, last attempt and newest data per feed"), 1)); }

    public void Update()
    {
        var s = _m.Api.Stats; var h = _m.Feeds.Health.Data; var now = DateTime.UtcNow;
        _api.Text = (h == null ? "health endpoint: not checked yet" : $"health endpoint: {h.Text} (HTTP {h.Status?.ToString() ?? "none"}, {h.Milliseconds} ms), checked {Age(now - h.CheckedUtc)} ago") +
            $"\nthis session: {s.Total} requests, {s.InLast(TimeSpan.FromMinutes(1))} in the last minute, {s.InLast(TimeSpan.FromMinutes(10))} in the last 10 minutes\nrate-limit responses (429): {s.TooManyRequests}{(s.LastTooManyAt is { } t ? $", last {Age(now - t)} ago" : "")}; server errors (5xx): {s.ServerErrors}; connection failures: {s.Failures}";
        var rows = new List<TableRow>();
        foreach (var f in _m.Feeds.All.OrderBy(x => x.Name))
        {
            bool stale = f.LastOkAt is { } ok && now - ok > f.Every * 3 + TimeSpan.FromSeconds(30);
            string status = f.Busy ? "fetching" : f.Error != null ? f.Error : f.LastOkAt == null ? "waiting" : stale ? "stale" : "ok";
            rows.Add(new TableRow(new[] { f.Name, f.Source, Age(f.Every), f.LastOkAt is { } o ? Age(now - o) + " ago" : "-", f.LastAttemptAt is { } a ? Age(now - a) + " ago" : "-", f.Newest is { } n ? Hms(n) + $" ({Age(now - n)} ago)" : "-", $"{f.Failures}/{f.Runs}", status },
                null, new IBrush?[] { null, null, null, null, null, null, null, status == "ok" ? Pal.Green : status is "fetching" or "waiting" ? Pal.Muted : Pal.Red }));
        }
        _feeds.Set(new[] { "Data", "Endpoint", "Polls every", "Last success", "Last attempt", "Newest data", "Failures", "Status" }, new double[] { 150, 0, 90, 110, 110, 190, 80, 220 }, rows);
    }
}

static class LayoutExt
{
    public static T WithMargin<T>(this T c, double l, double t, double r, double b) where T : Control { c.Margin = new Thickness(l, t, r, b); return c; }
}
