using System.Globalization;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

/// <summary>High price acceptances: a short newest-first table of acceptances whose accepted price (by size) is at or above the
/// threshold with the beep code each triggered, then running totals for the day and the latest half-hour, two dials and a headline
/// sentence. Prices come from Elexon's settlement acceptances data, direction and volume from BOALF and BOAV. Beeps and alerts are
/// raised by the alert engine, so they work from any screen.</summary>
public sealed class HighPriceScreen : IScreen
{
    readonly Feeds _f; readonly AlertEngine _e; int _offset;
    public HighPriceScreen(Feeds f, AlertEngine e) { _f = f; _e = e; }
    public string Title => "High price";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;
    /// <summary>Smoke-test hook (--test-price, --test-volume): adds a simulated offer acceptance. It is included in the totals and
    /// shown with its beep pattern as text; nothing sounds and nothing is saved.</summary>
    public double? TestPrice { get; set; }
    public double TestVolumeMwh { get; set; } = 50;

    void SetFloor() => _f.HighPriceFloor = Math.Min(100, _e.Cfg.HighPriceThresholdGbpPerMwh);

    public void Key(ConsoleKeyInfo k)
    {
        var c = _e.Cfg;
        switch (k.KeyChar)
        {
            case '+': case '=': c.HighPriceThresholdGbpPerMwh += 100; return;
            case '-': c.HighPriceThresholdGbpPerMwh = Math.Max(100, c.HighPriceThresholdGbpPerMwh - 100); SetFloor(); return;
            case ']': c.HighPriceStepGbpPerMwh += 100; return;
            case '[': c.HighPriceStepGbpPerMwh = Math.Max(100, c.HighPriceStepGbpPerMwh - 100); return;
        }
        if (char.ToLowerInvariant(k.KeyChar) == 'm') { _e.Muted = !_e.Muted; return; }
        if (k.Key == ConsoleKey.UpArrow) _offset = Math.Max(0, _offset - 1);
        else if (k.Key == ConsoleKey.DownArrow) _offset++;
        else if (k.Key == ConsoleKey.PageUp) _offset = Math.Max(0, _offset - 10);
        else if (k.Key == ConsoleKey.PageDown) _offset += 10;
        else if (k.Key == ConsoleKey.Home) _offset = 0;
    }

    static string F0(double v) => v.ToString("0", CultureInfo.InvariantCulture);
    static string Mw(double v) => v < 10 ? F(v, 1) : N0(v);
    static string Pct(double v) => v >= 1 ? F(v, 1) : F(v, 2);
    static double Nice(double v) { foreach (var n in new[] { 0.5, 1, 2, 5, 10, 20, 50, 100 }) if (v <= n) return n; return 100; }

    public IRenderable Render(int w, int h)
    {
        var c = _e.Cfg; double thr = c.HighPriceThresholdGbpPerMwh, step = c.HighPriceStepGbpPerMwh; SetFloor();
        var feed = _f.HighPrice; var data = feed.Data;
        var (date, cur) = SettlementTime.At(DateTime.UtcNow);
        var rows = (data?.Rows ?? Array.Empty<HighAcc>()).Where(r => Math.Abs(r.Price) >= thr).ToList();
        var test = new List<HighAcc>();
        if (TestPrice is { } tp)
            test.Add(new HighAcc(DateTime.UtcNow, "TEST-1", cur, -1, tp >= 0, false, tp, TestVolumeMwh, "test", new Dictionary<int, PeriodVolume> { [cur] = new PeriodVolume(TestVolumeMwh, false) }));
        var all = test.Concat(rows).ToList();
        int beepsToday = rows.Sum(r => _e.BeepsFor(r.Key) ?? 0);
        var L = new List<string>
        {
            $"[bold]Threshold[/] £{F0(thr)}/MWh by size   [bold]step[/] £{F0(step)}   [bold]today[/] {rows.Count} at or above, [bold]{beepsToday}[/] beeps sounded   " +
            $"bell {(!c.Bell ? "[red]off (--no-bell)[/]" : _e.Muted ? "[yellow]muted (m)[/]" : "[green]on[/]")}   queue {_e.Beeps.Played} played, {_e.Beeps.Dropped} dropped   [grey]+ - threshold £100, [[ ]] step[/]",
            $"[grey]Beep code: 2 beeps, a pause, then 1 beep per £{F0(step)} (£1699 = 2, pause, 3). Once per acceptance, kept across restarts; never in replay or when muted.[/]",
        };
        if (TestPrice is { } t)
        {
            bool ok = BeepCode.SelfTest(out _);
            string check = string.Join(", ", new double[] { 499, 500, 999, 1000, 1699, 2500 }.Select(x => $"£{x:0} " + (BeepCode.Count(x, BeepCode.DefaultThreshold, BeepCode.DefaultStep) is { } n ? $"{BeepCode.Prefix}+{n}" : "none")));
            L.Add($"[bold yellow]TEST[/] simulated offer £{F0(t)}/MWh, {F(TestVolumeMwh, 1)} MWh: [bold]{Esc(BeepCode.Text(t, thr, step))}[/] [grey](nothing sounds or is saved; included in the totals)[/]");
            L.Add($"[grey]pattern check at the defaults, 500 and 500:[/] {(ok ? "[green]PASS[/]" : "[red]FAIL[/]")} [grey]{check}[/]");
        }
        if (data == null) L.Add(feed.Error != null ? $"[red]! {Esc(feed.Error)}[/]" : "[grey]loading acceptance prices...[/]");

        // ---- table (top half of the page) ----
        int room = Math.Clamp(h / 2 - L.Count - 5, 3, 10);
        _offset = Math.Clamp(_offset, 0, Math.Max(0, all.Count - room));
        var t2 = NewTable("Local", "UTC", "BM unit", "Station", "Dir", "£/MWh", "MWh", "Beeps", "Alert");
        foreach (var r in all.Skip(_offset).Take(room))
        {
            _f.BmuById.TryGetValue(r.Unit, out var b); string station = Names.Station(b, r.Unit);
            int? beeps = r.Key == "test" ? (BeepCode.Count(r.Price, thr, step) is { } n ? BeepCode.Prefix + n : 0) : _e.BeepsFor(r.Key);
            string bs = beeps == null ? "-" : beeps == 0 ? "0" : $"{beeps} ({BeepCode.Prefix}+{beeps - BeepCode.Prefix})";
            string dir = (r.Offer ? "[green]offer[/]" : "[orange1]bid[/]") + (r.Settled ? "" : "[grey]*[/]");
            string vol = r.VolumeMwh is { } v ? F(v, 1) + (r.Settled ? "" : "*") : "-";
            t2.AddRow(new Lines(Hms(r.Time)), new Lines(r.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)), new Lines(Esc(r.Unit)), new Lines(Esc(Trunc(station, 26))), new Lines(dir),
                new Lines($"[bold]{(r.Price < 0 ? "-" : "")}£{F0(Math.Abs(r.Price))}[/]"), new Lines(vol), new Lines(bs), new Lines($"[bold white on red] HIGH {(r.Offer ? "OFFER" : "BID")} [/]"));
        }
        L.Add($"[bold underline]Newest first[/] [grey]({all.Count} in total{(all.Count > room ? $", showing {_offset + 1}-{Math.Min(all.Count, _offset + room)}, arrows scroll" : "")}; * = estimated: direction from the level change and volume from BOALF until BOAV settles)[/]");
        IRenderable tableBlock = all.Count == 0 ? new Lines($"  [grey]none at or above £{F0(thr)}/MWh so far today[/]") : t2;

        // ---- totals ----
        var rep = HighPriceReport.Build(all, thr, date, cur, _f.FuelToday, _f.Price.Data?.Rows);
        var day = rep.Day; var now = rep.Now;
        var H = new List<string> { $"[bold]{rep.Headline}[/]", $"[grey]{rep.HeadlineWindow}[/]" };
        var T = new List<string>();
        string E(HighPriceTotals x) => x.Estimated ? "*" : "";
        string Line(string label, HighPriceTotals x) => x.Count == 0 ? $"[bold]{label}[/]: none at or above £{F0(thr)}" :
            $"[bold]{label}[/]: {x.Count} acceptances ({x.OfferCount} offers, {x.BidCount} bids), {x.Units} unit{(x.Units == 1 ? "" : "s")}; {F(x.Mwh, 1)}{E(x)} MWh for £{N0(x.CostGbp)}{E(x)}; weighted average £{(x.AvgPrice is { } ap ? N0(ap) : "n/a")}{E(x)}; highest £{(x.MaxPrice is { } mp ? N0(mp) : "n/a")}";
        T.Add(Line($"Today (to end of half-hour {cur})", day));
        T.Add($"   offers {F(day.OfferMwh, 1)}{E(day)} MWh £{N0(day.OfferCostGbp)}   bids {F(day.BidMwh, 1)}{E(day)} MWh £{N0(day.BidCostGbp)}   [grey]settled {F(day.Mwh - day.EstimatedMwh, 1)} MWh, estimated {F(day.EstimatedMwh, 1)}* MWh[/]");
        T.Add($"   top units by cost: {(day.TopByCost.Count == 0 ? "-" : string.Join(", ", day.TopByCost.Select(u => { _f.BmuById.TryGetValue(u.Unit, out var bb); return $"{Esc(Trunc(Names.Station(bb, u.Unit), 24))} £{N0(u.CostGbp)}{E(day)}"; })))}");
        T.Add($"   moved {(day.MovedMw is { } dm ? Mw(dm) : "n/a")}{E(day)} MW on average over {day.Hours:0.#} h = {(day.PercentOfGeneration is { } dp ? Pct(dp) : "n/a")}{E(day)}% of {(day.GenerationMw is { } dg ? N0(dg) : "n/a")} MW generation");
        T.Add(Line($"This half-hour ({cur})", now));
        T.Add($"   moved {(now.MovedMw is { } nm ? Mw(nm) : "n/a")}{E(now)} MW = {(now.PercentOfGeneration is { } np ? Pct(np) : "n/a")}{E(now)}% of {(now.GenerationMw is { } ng ? N0(ng) : "n/a")} MW generation");
        T.Add("[grey]MWh = settled BOAV where published, else estimated from BOALF levels (*). Cost = sum of MWh x price, by size. Average = cost / MWh.[/]");

        // ---- dials ----
        int dialRows = h >= 38 ? 8 : 6, dialW = 27, rightW = dialW * 2 + 4, leftW = Math.Max(60, w - rightW - 14);
        double pctDay = day.PercentOfGeneration ?? 0; double hiP = Nice(Math.Max(0.4, pctDay * 1.5));
        var dialA = Gauges.Dial(Math.Min(pctDay, hiP), 0, hiP, new[] { new Zone(0, hiP / 3, "green"), new Zone(hiP / 3, hiP * 2 / 3, "yellow"), new Zone(hiP * 2 / 3, hiP, "red") },
            new[] { 0, hiP / 3, hiP * 2 / 3, hiP }, day.PercentOfGeneration is { } dv ? Pct(dv) + "%" : "n/a", "", dialW, dialRows);
        foreach (var l in Wrap($"A: high-price MWh as % of total generation, day so far (full scale {hiP}%)", dialW - 1)) dialA.Add("[grey]" + Esc(l) + "[/]");
        double sysMean = _f.Price.Data is { Rows.Length: > 0 } pr ? pr.Rows.Average(x => x.SystemSellPrice) : double.NaN;
        double avgDay = day.AvgPrice ?? 0; double hiA = Math.Ceiling(Math.Max(Math.Max(avgDay, thr), double.IsNaN(sysMean) ? 0 : sysMean) * 1.4 / 500) * 500;
        var zones = new List<Zone>(); double lowEdge = double.IsNaN(sysMean) ? 0 : Math.Clamp(sysMean, 0, thr);
        if (lowEdge > 0) zones.Add(new Zone(0, lowEdge, "green")); zones.Add(new Zone(lowEdge, thr, "yellow")); zones.Add(new Zone(thr, hiA, "red"));
        var dialB = Gauges.Dial(Math.Min(avgDay, hiA), 0, hiA, zones, new[] { 0, thr, hiA }, day.AvgPrice is { } dap ? "£" + N0(dap) : "n/a", "", dialW, dialRows, marker: thr);
        foreach (var l in Wrap($"B: volume-weighted average accepted £/MWh, day so far. White mark = threshold £{F0(thr)}" + (double.IsNaN(sysMean) ? "" : $"; green up to the day's mean system sell price £{N0(sysMean)}"), dialW - 1)) dialB.Add("[grey]" + Esc(l) + "[/]");
        IRenderable dials = new Grid().AddColumn(new GridColumn().Width(dialW + 1)).AddColumn(new GridColumn().Width(dialW + 1)).AddRow(new Lines(string.Join("\n", dialA)), new Lines(string.Join("\n", dialB)));
        // the headline always shows in full (wrapped); the figures wrap to the width left beside the dials
        var statLines = T.SelectMany(l => Wrap(l, leftW).Select((x, i) => (i == 0 ? "" : "   ") + x)).ToList();
        IRenderable headline = new Lines(string.Join("\n", H.SelectMany(l => Wrap(l, w - 12))));
        IRenderable totals = w >= 170 ? new Grid().AddColumn().AddColumn(new GridColumn().Width(rightW)).AddRow(new Lines(string.Join("\n", statLines)), dials)
                                      : new Rows(new Lines(string.Join("\n", statLines)), dials);

        string sub = (feed.Newest is { } nw ? $"source: Elexon settlement acceptances (prices), BOALF, BOAV, FUELINST, reference/bmunits · newest acceptance {Hms(nw)}" : "source: Elexon settlement acceptances (prices), BOALF, BOAV, FUELINST, reference/bmunits") +
                     " · price = highest offer (or largest bid) price on the acceptance's pairs" + (feed.Error != null ? $" · ERROR {feed.Error}" : "");
        return Box("High price acceptances", sub, new Rows(new Lines(string.Join("\n", L)), tableBlock, new Lines("[bold underline]Running totals[/] [grey](acceptances at or above the threshold)[/]"), headline, totals), feed.Error != null);
    }
}
