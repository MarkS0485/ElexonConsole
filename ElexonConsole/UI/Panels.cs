using System.Text.RegularExpressions;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;

namespace ElexonConsole.UI;

/// <summary>Dashboard panels. Everything shown is a published value or plain arithmetic on published values.</summary>
public sealed class Panels
{
    readonly Feeds _f;
    public Panels(Feeds feeds) => _f = feeds;

    static DateTime Now => DateTime.UtcNow;
    static string Hms(DateTime utc) => SettlementTime.ToLocal(utc).ToString("HH:mm:ss");
    static string Hm(DateTime utc) => SettlementTime.ToLocal(utc).ToString("HH:mm");
    static string C(bool dim, string colour) => dim ? "grey" : colour;

    // ---- frame -------------------------------------------------------------------------------------------
    internal static string StatusLine(Feed f)
    {
        string s = $"source: Elexon {f.Source}";
        if (f.Newest is { } n) s += $" · latest {Hms(n)} ({FmtAge(Now - n)} ago)";
        if (f.LastNewAt is { } l) s += $" · new data {Hms(l)}";
        return $"[grey]{Esc(s)}[/]";
    }

    internal static string FmtAge(TimeSpan t) => t.TotalSeconds < 0 ? "0s" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h{t.Minutes:00}m" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m{t.Seconds:00}s" : $"{(int)t.TotalSeconds}s";

    static Panel Frame(string title, IEnumerable<string> body, params Feed[] feeds)
    {
        var lines = new List<IRenderable>();
        foreach (var f in feeds) lines.Add(new Lines(StatusLine(f)));
        foreach (var f in feeds)
            if (f.Error != null) lines.Add(new Lines($"[red]! {Esc(f.Name)}: {Esc(f.Error)}{(f.HasData ? " (showing last good data)" : "")}[/]"));
        foreach (var b in body) lines.Add(new Lines(b));
        return Wrap(title, feeds, new Rows(lines));
    }

    /// <summary>Panel whose body is already a renderable; adds status lines on top.</summary>
    static Panel FrameR(string title, IRenderable body, params Feed[] feeds)
    {
        var parts = new List<IRenderable>();
        foreach (var f in feeds) parts.Add(new Lines(StatusLine(f)));
        foreach (var f in feeds)
            if (f.Error != null) parts.Add(new Lines($"[red]! {Esc(f.Name)}: {Esc(f.Error)}{(f.HasData ? " (showing last good data)" : "")}[/]"));
        parts.Add(body);
        return Wrap(title, feeds, new Rows(parts));
    }

    static Panel Wrap(string title, Feed[] feeds, IRenderable body)
    {
        bool err = feeds.Any(f => f.Error != null);
        return new Panel(body) { Header = new PanelHeader($" {title} "), Expand = true,
            Border = BoxBorder.Rounded, BorderStyle = new Style(err ? Color.Red : Color.Blue), Padding = new Padding(1, 0) };
    }

    static string[] Loading(Feed f) => new[] { f.Error == null ? "[grey]loading...[/]" : "[grey]no data yet[/]" };
    static bool Dim(Feed f) => f.Error != null;
    static IRenderable L(IEnumerable<string> lines) => new Lines(string.Join("\n", lines));

    // ---- frequency -------------------------------------------------------------------------------------------
    public Panel Frequency(int w, int h)
    {
        var feed = _f.Freq; var d = feed.Data;
        if (d == null) return Frame("Grid frequency", Loading(feed), feed);
        bool dim = Dim(feed); var s = d.Stats;
        string col(double hz) => C(dim, Math.Abs(hz - 50) <= 0.2 ? "green" : Math.Abs(hz - 50) <= 0.5 ? "yellow" : "red");
        string label = Math.Abs(s.Current - 50) <= 0.2 ? "within the normal band 49.8-50.2 Hz" : Math.Abs(s.Current - 50) <= 0.5 ? "outside 49.8-50.2 Hz" : "outside the statutory limits 49.5-50.5 Hz";
        double pct = s.Covered.TotalSeconds > 0 ? 100 * s.Outside.TotalSeconds / s.Covered.TotalSeconds : 0;
        bool dial = w >= 84 && h >= 12;
        int cw = dial ? w - 42 : w;
        var now = Now; var hourFrom = now.AddMinutes(-60);
        var hourPts = d.Points.Where(p => p.MeasurementTime >= hourFrom).Select(p => new Chart.Pt((p.MeasurementTime - hourFrom).TotalMinutes, p.Frequency)).ToList();
        var midnight = SettlementTime.MidnightUtc(SettlementTime.LocalDate(now));
        var dayPts = d.Points.Select(p => new Chart.Pt((p.MeasurementTime - midnight).TotalMinutes, p.Frequency)).ToList();
        // the 60 minute chart takes whatever height is left (about 10-14 rows at 240x65), eighth-block resolution
        bool dayChart = h >= 26;
        int rows = Math.Clamp(h - 1 - 1 - 1 - 3 - (dayChart ? 6 : 0), 3, 24);
        var right = new List<string> { $"[bold {col(s.Current)}]{F(s.Current, 3)} Hz[/]  [{col(s.Current)}]{label}[/]  [grey]at {Hms(s.At)}[/]" };
        right.AddRange(Chart.Plot("Frequency, last 60 minutes", "Hz", hourPts, 0, 60, cw, rows, x => F(x, 2), Chart.TimeTicks(hourFrom, now, cw), col, 49.7, 50.3, dimBelow: true));
        if (dayChart) right.AddRange(Chart.Plot("Frequency, today since midnight", "Hz", dayPts, 0, Math.Max(60, (now - midnight).TotalMinutes), cw, 3, x => F(x, 2), Chart.TimeTicks(midnight, now, cw), col, 49.7, 50.3, dimBelow: true));
        right.Add($"Rate of change (from 15 s data)  max [cyan]{s.MaxRocof:+0.0000;-0.0000}[/] at {Hms(s.MaxRocofAt)}   min [cyan]{s.MinRocof:+0.0000;-0.0000}[/] at {Hms(s.MinRocofAt)} Hz/s");
        if (!dial) return Frame("Grid frequency", right, feed);
        var left = new List<string>();
        left.AddRange(Gauges.Dial(s.Current, 49.4, 50.6, Derived.FreqZones(dim), new[] { 49.5, 49.8, 50.0, 50.2, 50.5 }, $"{F(s.Current, 3)} Hz", "49.5  49.8  50.0  50.2  50.5", 19, Math.Max(7, h - 5)));
        left.Add($"[grey]today[/]  low [{col(s.Min)}]{F(s.Min, 3)}[/]  avg {F(s.Avg, 3)}  high [{col(s.Max)}]{F(s.Max, 3)}");
        left.Add($"[grey]outside 49.8-50.2:[/] {FmtAge(s.Outside)} ({F(pct, 2)}%)");
        var grid = new Grid().AddColumn(new GridColumn().Width(40)).AddColumn();
        grid.AddRow(L(left), L(right));
        return FrameR("Grid frequency", grid, feed);
    }

    // ---- generation mix -----------------------------------------------------------------------------------
    public Panel Generation(int w, int h)
    {
        var feed = _f.Fuel; var d = feed.Data;
        if (d == null) return Frame("Generation mix", Loading(feed), feed);
        bool dim = Dim(feed);
        var dom = d.Rows.Where(r => !r.FuelType.StartsWith("INT")).Where(r => r.Generation != 0).OrderByDescending(r => r.Generation).ToList();
        var ic = d.Rows.Where(r => r.FuelType.StartsWith("INT")).OrderBy(r => Names.Interconnector(r.FuelType)).ToList();
        double total = d.Rows.Where(r => !r.FuelType.StartsWith("INT")).Sum(r => r.Generation);
        double net = ic.Sum(r => r.Generation);
        var (lcShare, lcMw, _) = Derived.LowCarbon(d);
        int bw = Math.Clamp(w / 6 - 8, 5, 16);
        var left = new List<string> { "[bold]Generation by fuel[/] [grey](share of GB total)[/]" };
        foreach (var r in dom)
            left.Add($"{Esc(Names.Fuel(r.FuelType)),-9}{Bar(r.Generation / Math.Max(1, dom[0].Generation), bw, C(dim, Names.FuelColour(r.FuelType)))} {N0(r.Generation),7} MW {F(100 * r.Generation / Math.Max(1, total), 1),5}%");
        left.Add($"[bold]total[/] {N0(total)} MW  [grey]half-hour {d.Period}, from {Hm(d.StartTime)}[/]");
        var mid = new List<string> { "[bold]Interconnectors[/] [grey](import = into GB)[/]" };
        foreach (var r in ic)
        {
            string arrow = r.Generation > 0 ? $"[{C(dim, "cyan")}]<< import[/]" : r.Generation < 0 ? $"[{C(dim, "magenta")}]export >>[/]" : "[grey]   idle   [/]";
            mid.Add($"{Esc(Names.Interconnector(r.FuelType)),-13}{arrow} {N0(Math.Abs(r.Generation)),6} MW");
        }
        mid.Add("[grey]embedded solar and small wind are not in this data[/]");
        int gw = Math.Clamp(w / 3 - 2, 24, 44);
        var right = new List<string>();
        right.AddRange(Gauges.RangeBar("Low-carbon share", lcShare * 100, 0, 100, gw, v => F(v, 0) + "%", v => C(dim, v >= 50 ? "green" : "yellow")));
        right.Add($"[grey]counts: {Esc(string.Join(", ", Derived.LowCarbonFuels.Select(Names.Fuel)))} = {N0(lcMw)} MW[/]");
        double scale = Math.Max(2000, Math.Ceiling(Math.Abs(net) * 1.3 / 1000) * 1000);
        right.AddRange(Gauges.CentredBar("Interconnector balance", net, scale, gw, v => N0(v) + " MW", C(dim, "magenta"), C(dim, "cyan"), "net export", "net import"));
        var parts = new List<IRenderable> { new Lines(Gauges.Stacked(dom.Select(r => (r.Generation, C(dim, Names.FuelColour(r.FuelType)))).ToList(), Math.Max(10, w - 2))) };
        var grid = new Grid().AddColumn().AddColumn().AddColumn();
        grid.AddRow(L(left), L(mid), L(right));
        parts.Add(grid);
        var stack = new List<IRenderable>();
        stack.Add(new Lines(StatusLine(feed)));
        if (feed.Error != null) stack.Add(new Lines($"[red]! {Esc(feed.Error)} (showing last good data)[/]"));
        stack.AddRange(parts);
        return Wrap("Generation mix", new[] { (Feed)feed }, new Rows(stack));
    }

    // ---- balancing actions -----------------------------------------------------------------------------------
    public Panel Balancing(int w, int h)
    {
        var feed = _f.Acc; var d = feed.Data;
        if (d == null) return Frame("Balancing actions accepted today", Loading(feed), feed);
        bool dim = Dim(feed);
        double rate60 = d.Last60 / 60.0;
        var lines = new List<string>
        {
            $"actions accepted since midnight [bold]{N0(d.Count)}[/]  ({F(d.PerMinute, 2)} a minute)   flagged as system-operator actions [magenta]{N0(d.SoCount)}[/]",
            $"settled volume [grey]({d.BoavPeriods} half-hours so far)[/]  [{C(dim, "green")}]offers (more power) {N0(d.OfferMwh)} MWh[/]  [{C(dim, "red")}]bids (less power) {N0(d.BidMwh)} MWh[/]",
        };
        lines.AddRange(Gauges.RangeBar("Activity, last hour", rate60, 0, Math.Max(d.PerMinute * 2, rate60 * 1.2), Math.Max(24, w - 4), v => F(v, 2) + "/min",
            v => C(dim, "deepskyblue1"), d.PerMinute, "today's average " + F(d.PerMinute, 2)));
        var date = SettlementTime.LocalDate(Now);
        var pts = d.PerPeriod.Select((n, i) => new Chart.Pt(i + 1, n)).Where(p => p.X <= Math.Max(d.CurrentPeriod, 1)).ToList();
        int rows = Math.Clamp(h - 9, 3, 12);
        lines.AddRange(Chart.Plot("Actions accepted in each half-hour", "count", pts, 1, d.PerPeriod.Length + 1, Math.Max(40, w - 2), rows, x => N0(x),
            Chart.PeriodTicks(date, d.PerPeriod.Length, w), x => C(dim, "deepskyblue1"), 0, null, 1, "half-hour start time"));
        return Frame("Balancing actions accepted today", lines, _f.Vol.Error != null ? new Feed[] { feed, _f.Vol } : new Feed[] { feed });
    }

    // ---- curtailment -------------------------------------------------------------------------------------------
    public Panel Curtailment(int w, int h)
    {
        var feed = _f.Acc; var d = feed.Data;
        if (d == null) return Frame("Wind turned down today (curtailment)", Loading(feed), feed);
        bool dim = Dim(feed) || Dim(_f.Vol);
        double share = d.BidMwh > 0 ? 100 * d.WindBidMwh / d.BidMwh : 0;
        var lines = new List<string>
        {
            $"wind farms paid to turn down [bold {C(dim, "green")}]{N0(d.WindBidMwh)} MWh[/]  ({F(share, 1)}% of all turn-downs)",
            "[grey]volume only, no cost. Settled volumes; wind = fuel type in Elexon's unit list[/]",
        };
        double top = d.TopWind.Count == 0 ? 1 : d.TopWind[0].Mwh;
        int bw = Math.Clamp(w - 46, 4, 22);
        foreach (var u in d.TopWind.Take(Math.Max(3, h - 6)))
            lines.Add($"{Esc(u.Unit),-12}{Bar(u.Mwh / top, bw, C(dim, "green"))} {N0(u.Mwh),6} MWh [grey]{Esc(Trunc(u.Name, 18))}[/]");
        if (d.TopWind.Count == 0) lines.Add("[grey]no wind turn-down published yet[/]");
        return Frame("Wind turned down today (curtailment)", lines, _f.Vol);
    }

    static string Trunc(string s, int n) => s.Length <= n ? s : s[..n];

    // ---- demand and price ---------------------------------------------------------------------------------------
    public Panel DemandPrice(int w, int h)
    {
        var lines = new List<string>(); var date = SettlementTime.LocalDate(Now);
        var dem = _f.Demand.Data; var pr = _f.Price.Data; bool plots = h >= 17; int pw = Math.Max(30, w - 2);
        if (dem == null) lines.AddRange(Loading(_f.Demand));
        else
        {
            bool dim = Dim(_f.Demand); var last = dem.Rows[^1];
            var vals = dem.Rows.Select(r => r.InitialTransmissionSystemDemandOutturn ?? 0).ToList();
            lines.AddRange(Gauges.RangeBar($"Transmission demand, half-hour {last.SettlementPeriod} ({Hm(last.StartTime)})", vals[^1], vals.Min(), vals.Max(), pw, v => N0(v) + " MW", v => C(dim, "cyan"),
                null, null));
            lines.Add($"[grey]national demand (INDO) {N0(last.InitialDemandOutturn ?? 0)} MW; bar runs from today's lowest to highest[/]");
            if (plots) lines.AddRange(Chart.Plot("Transmission demand today", "MW", dem.Rows.Select(r => new Chart.Pt(r.SettlementPeriod, r.InitialTransmissionSystemDemandOutturn ?? 0)).ToList(), 1, 49, pw, 3, x => N0(x),
                Chart.PeriodTicks(date, 48, pw), _ => C(dim, "cyan"), null, null, 1));
        }
        if (pr == null) lines.AddRange(Loading(_f.Price));
        else
        {
            bool dim = Dim(_f.Price); var last = pr.Rows[^1]; var sell = pr.Rows.Select(r => r.SystemSellPrice).ToList();
            lines.AddRange(Gauges.RangeBar($"System sell price, half-hour {last.SettlementPeriod} ({Hm(last.StartTime)})", last.SystemSellPrice, sell.Min(), sell.Max(), pw, v => GbpMwh(v), v => C(dim, "yellow")));
            lines.Add($"[grey]system buy price {GbpMwh(last.SystemBuyPrice)} · net imbalance (NIV)[/] [bold {C(dim, last.NetImbalanceVolume > 0 ? "red" : "green")}]{N0(last.NetImbalanceVolume)} MWh[/]");
            if (plots) lines.AddRange(Chart.Plot("System sell price today", "£/MWh", pr.Rows.Select(r => new Chart.Pt(r.SettlementPeriod, r.SystemSellPrice)).ToList(), 1, 49, pw, 3, x => Gbp(x, 0),
                Chart.PeriodTicks(date, 48, pw), _ => C(dim, "yellow"), null, null, 1));
        }
        return Frame("Demand and price", lines, _f.Demand, _f.Price);
    }

    // ---- live acceptance ticker ---------------------------------------------------------------------------------
    public Panel Ticker(int maxRows)
    {
        var feed = _f.Acc; var d = feed.Data;
        if (d == null) return Frame("Live balancing actions accepted", Loading(feed), feed);
        bool dim = Dim(feed);
        var t = new Table().Border(TableBorder.Simple).Expand();
        foreach (var h in new[] { "", "Time", "Unit", "Fuel", "Direction", "Level MW (from > to)", "Change", "SO" }) t.AddColumn(new TableColumn($"[grey]{h}[/]").NoWrap());
        foreach (var r in d.Recent.Take(Math.Max(1, maxRows)))
        {
            bool fresh = r.FirstSeen is { } fs && (Now - fs).TotalSeconds < 30;
            string st(string s) => fresh ? $"[bold black on yellow]{s}[/]" : s;
            double delta = r.LevelTo - r.LevelFrom;
            string dir = r.Dir switch
            {
                Dir.Up => $"[{C(dim, "green")}]▲ offer (more power)[/]",
                Dir.Down => $"[{C(dim, "red")}]▼ bid (less power)[/]",
                _ => "[grey]· awaiting settled volume[/]",
            };
            t.AddRow(new Lines(fresh ? "[bold yellow]*[/]" : " "), new Lines(st(Hms(r.AcceptedAt))), new Lines(st(Esc(r.Unit))), new Lines(Esc(r.Fuel)),
                new Lines(dir), new Lines($"{N0(r.LevelFrom)} > {N0(r.LevelTo)}"), new Lines($"{delta:+#,0;-#,0;0}"),
                new Lines(r.So ? $"[bold {C(dim, "magenta")}]yes[/]" : "[grey]-[/]"));
        }
        var parts = new List<IRenderable> { new Lines(StatusLine(feed)) };
        if (feed.Error != null) parts.Add(new Lines($"[red]! {Esc(feed.Error)} (showing last good data)[/]"));
        parts.Add(t);
        parts.Add(new Lines("[grey]newest first; yellow = arrived in the last 30 s. Offer or bid is shown once Elexon publishes the settled volume for the action. SO = taken by the system operator; fuel from Elexon's unit list[/]"));
        return Wrap("Live balancing actions accepted", new[] { (Feed)feed }, new Rows(parts));
    }

    // ---- inertia estimate ----------------------------------------------------------------------------------
    public Panel Inertia(int w, int h)
    {
        var feed = _f.InertiaEst; var d = feed.Data;
        if (d == null) return Frame("Transmission inertia (estimate)", Loading(feed), feed);
        bool dim = Dim(feed); var now = Now;
        var lines = new List<string>
        {
            $"[bold {C(dim, "yellow")}]Estimate (GridGlass method)[/] [grey]worked out from published generation, not itself published[/]",
            $"[bold]{F(d.Current, 1)} GVA·s[/] [grey]at {Hms(d.At)}[/]",
        };
        lines.AddRange(Gauges.RangeBar("Inertia against today's range", d.Current, d.Min, Math.Max(d.Max, d.Min + 1), Math.Max(24, w - 2), v => F(v, 0) + " GVA·s", v => C(dim, "green")));
        int rows = Math.Clamp(h - 15, 3, 14);
        lines.AddRange(Chart.Plot("Inertia estimate today", "GVA·s", d.Pts, 0, Math.Max(60, (now - d.Start).TotalMinutes), Math.Max(30, w - 2), rows, x => F(x, 0),
            Chart.TimeTicks(d.Start, now, w), _ => C(dim, "green")));
        lines.Add($"[grey]today  low {F(d.Min, 1)} at {Hm(d.MinAt)}   high {F(d.Max, 1)} at {Hm(d.MaxAt)}   average {F(d.Avg, 1)}[/]");
        lines.Add("[grey]spinning plant only: sum of H x MW / 0.9 / 1000; constants in the glossary (?)[/]");
        return Frame("Transmission inertia (estimate)", lines, feed);
    }

    // ---- margin and warnings ---------------------------------------------------------------------------------------
    static readonly Regex Ws = new(@"(\\r|\\n|\s)+", RegexOptions.Compiled);

    public Panel Margin(int w, int maxWarn)
    {
        var wf = _f.Warn; var mf = _f.Margin; var lines = new List<string>();
        var (lampColour, lampText, _) = Derived.MarginLamp(_f);
        lines.Add($"[{lampColour}]●[/] [bold]Margin status:[/] [{lampColour}]{Esc(lampText)}[/]");
        if (wf.Data == null) lines.AddRange(Loading(wf));
        else
        {
            bool dim = Dim(wf);
            if (wf.Data.Rows.Length == 0) lines.Add("[green]no system warnings in the last 48 hours[/]");
            foreach (var x in wf.Data.Rows.Take(maxWarn))
            {
                string text = (x.WarningType ?? "") + " " + Ws.Replace(x.WarningText ?? "", " ");
                bool cancelled = text.Contains("CANCELL", StringComparison.OrdinalIgnoreCase);
                bool red = !cancelled && Derived.AlertWords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
                string col = C(dim, red ? "red" : "yellow");
                lines.Add($"[{col}]{SettlementTime.ToLocal(x.PublishTime):dd HH:mm} {(red ? "ALERT" : cancelled ? "cancelled" : "notice")}[/] [{col}]{Esc(x.WarningType)}[/]");
                lines.Add($"  [grey]{Esc(Trunc(Ws.Replace(x.WarningText ?? "", " ").Trim(), Math.Max(20, w * 2 - 6)))}[/]");
            }
        }
        if (mf.Data == null) lines.AddRange(Loading(mf));
        else
        {
            bool dim = Dim(mf); var m = mf.Data;
            lines.Add("[bold]Spare capacity and loss-of-load probability[/] [grey](as published)[/]");
            foreach (var l in m.Lolp.Where(l => l.StartTime >= Now.AddMinutes(-30)).Take(6))
            {
                string c = C(dim, l.LossOfLoadProbability >= 0.01 ? "red" : l.LossOfLoadProbability > 0 ? "yellow" : "green");
                lines.Add($"  half-hour {l.SettlementPeriod,-3}{Hm(l.StartTime)}  spare {N0(l.DeratedMargin),7} MW  probability [{c}]{F(l.LossOfLoadProbability, 4)}[/] [grey]forecast {l.ForecastHorizon} h ahead[/]");
            }
            if (m.Daily.Length > 0)
            {
                lines.Add("[bold]Daily margin forecast[/] [grey](MW)[/]");
                double mx = m.Daily.Max(x => x.Margin);
                foreach (var x in m.Daily.Take(7))
                    lines.Add($"  {x.ForecastDate:ddd dd MMM} {Bar(x.Margin / Math.Max(1, mx), Math.Clamp(w - 28, 4, 30), C(dim, "deepskyblue1"))} {N0(x.Margin),7}");
            }
            if (m.Note != null) lines.Add($"[red]! {Esc(m.Note)}[/]");
        }
        return Frame("Margin and system warnings", lines, wf, mf);
    }
}
