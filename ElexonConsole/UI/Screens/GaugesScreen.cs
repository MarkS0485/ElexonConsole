using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

/// <summary>Screen 7: dials and gauges built only from published Elexon numbers.</summary>
public sealed class GaugesScreen : IScreen
{
    readonly Feeds _f;
    public GaugesScreen(Feeds f) => _f = f;
    public string Title => "Gauges";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public void Key(ConsoleKeyInfo k) { }
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    static IRenderable Tile(string title, string source, IEnumerable<string> lines, bool err = false) =>
        new Panel(new Lines((source.Length > 0 ? $"[grey]source: Elexon {Esc(source)}[/]\n" : "") + string.Join("\n", lines)))
        { Header = new PanelHeader($" {title} "), Expand = true, Border = BoxBorder.Rounded, BorderStyle = new Style(err ? Color.Red : Color.Blue), Padding = new Padding(1, 0) };

    static List<string> Wait() => new() { "[grey]waiting for data...[/]" };

    public IRenderable Render(int w, int h)
    {
        int tw = Math.Max(24, w / 4 - 6), th = Math.Max(8, h / 3 - 5);
        var root = new Layout("g");
        root.SplitRows(
            new Layout("a").SplitColumns(new Layout("a1", FreqTile(tw, th)), new Layout("a2", RocofTile(tw, th)), new Layout("a3", MixTile(tw, th)), new Layout("a4", BandTile(tw, th))),
            new Layout("b").SplitColumns(new Layout("b1", LowCarbonTile(tw, th)), new Layout("b2", IcTile(tw, th)), new Layout("b3", ActivityTile(tw, th)), new Layout("b4", InertiaTile(tw, th))),
            new Layout("c").SplitColumns(new Layout("c1", PriceTile(tw, th)), new Layout("c2", DemandTile(tw, th)), new Layout("c3", LampTile(tw, th)), new Layout("c4", PricePerMwhTile(tw, th))));
        return root;
    }

    IRenderable FreqTile(int cols, int rows)
    {
        var d = _f.Freq.Data; if (d == null) return Tile("Grid frequency", "FREQ", Wait());
        var s = d.Stats; bool dim = _f.Freq.Error != null;
        var l = Gauges.Dial(s.Current, 49.4, 50.6, Derived.FreqZones(dim), new[] { 49.5, 49.8, 50.0, 50.2, 50.5 }, $"{F(s.Current, 3)} Hz", "49.5   49.8   50.0   50.2   50.5", cols, rows - 3);
        l.Add("[green]■[/] 49.8-50.2 normal  [yellow]■[/] 49.5-49.8 and 50.2-50.5  [red]■[/] outside 49.5-50.5");
        l.Add($"[grey]today low {F(s.Min, 3)}, high {F(s.Max, 3)}, average {F(s.Avg, 3)} Hz; latest reading {Hms(s.At)}[/]");
        return Tile("Grid frequency", "FREQ", l, _f.Freq.Error != null);
    }

    IRenderable RocofTile(int cols, int rows)
    {
        var d = _f.Freq.Data; if (d == null) return Tile("Rate of change of frequency", "FREQ", Wait());
        var s = d.Stats; double cur = Derived.CurrentRocof(d) ?? 0;
        double scale = Math.Max(0.02, Math.Ceiling(Math.Max(Math.Abs(s.MaxRocof), Math.Abs(s.MinRocof)) * 1.25 / 0.01) * 0.01);
        var l = new List<string> { "[grey]worked out from 15 second readings, so fast swings are averaged out[/]" };
        l.AddRange(Gauges.CentredBar("Now", cur, scale, cols, v => $"{v:+0.0000;-0.0000;0.0000} Hz/s", "cyan", "orange1", "falling", "rising"));
        l.AddRange(Gauges.CentredBar("Biggest rise today", s.MaxRocof, scale, cols, v => $"{v:+0.0000;-0.0000} Hz/s", "cyan", "orange1", "", $"at {Hms(s.MaxRocofAt)}"));
        l.AddRange(Gauges.CentredBar("Biggest fall today", s.MinRocof, scale, cols, v => $"{v:+0.0000;-0.0000} Hz/s", "cyan", "orange1", $"at {Hms(s.MinRocofAt)}", ""));
        return Tile("Rate of change of frequency (RoCoF)", "FREQ", l);
    }

    IRenderable MixTile(int cols, int rows)
    {
        var d = _f.Fuel.Data; if (d == null) return Tile("Generation mix", "FUELINST", Wait());
        var dom = d.Rows.Where(r => !r.FuelType.StartsWith("INT") && r.Generation > 0).OrderByDescending(r => r.Generation).ToList();
        double total = dom.Sum(r => r.Generation);
        int donutCols = Math.Min(cols / 2, 22);
        var donut = Gauges.Donut(dom.Select(r => (r.Generation, Names.FuelColour(r.FuelType))).ToList(), N0(total), "MW", donutCols, rows);
        var legend = dom.Take(rows).Select(r => $"[{Names.FuelColour(r.FuelType)}]■[/] {Esc(Names.Fuel(r.FuelType)),-10}{F(100 * r.Generation / total, 1),5}%");
        var grid = new Grid().AddColumn(new GridColumn().Width(donutCols + 2)).AddColumn();
        grid.AddRow(new Lines(string.Join("\n", donut)), new Lines(string.Join("\n", legend)));
        return new Panel(new Rows(new Lines($"[grey]source: Elexon FUELINST, half-hour {d.Period} from {Hm(d.StartTime)}[/]"), grid))
        { Header = new PanelHeader(" Generation mix "), Expand = true, Border = BoxBorder.Rounded, BorderStyle = new Style(Color.Blue), Padding = new Padding(1, 0) };
    }

    IRenderable LowCarbonTile(int cols, int rows)
    {
        var d = _f.Fuel.Data; if (d == null) return Tile("Low-carbon share", "FUELINST", Wait());
        var (share, low, total) = Derived.LowCarbon(d);
        var l = Gauges.Dial(share * 100, 0, 100, new[] { new Zone(0, 40, "yellow"), new Zone(40, 100, "green") }, new[] { 0.0, 25, 50, 75, 100 }, F(share * 100, 1) + "%", "0%      25%      50%      75%     100%", cols, rows - 4);
        l.Add($"{N0(low)} of {N0(total)} MW");
        l.Add($"[grey]counted as low carbon: {Esc(string.Join(", ", Derived.LowCarbonFuels.Select(Names.Fuel)))}[/]");
        l.Add("[grey]not counted: gas, coal, oil, other, pumped storage, imports. Embedded solar is not in the data.[/]");
        return Tile("Low-carbon share of generation", "FUELINST", l);
    }

    IRenderable IcTile(int cols, int rows)
    {
        var d = _f.Fuel.Data; if (d == null) return Tile("Interconnector balance", "FUELINST", Wait());
        var ic = d.Rows.Where(r => r.FuelType.StartsWith("INT")).OrderBy(r => Names.Interconnector(r.FuelType)).ToList();
        double net = ic.Sum(r => r.Generation);
        double scale = Math.Max(2000, Math.Ceiling(ic.Max(r => Math.Abs(r.Generation)) * 1.2 / 500) * 500);
        var l = Gauges.CentredBar("Net across all interconnectors", net, Math.Max(2000, Math.Ceiling(Math.Abs(net) * 1.3 / 1000) * 1000), cols, v => N0(v) + " MW", "magenta", "cyan", "exporting", "importing");
        int half = Math.Max(6, (cols - 34) / 2);
        l.Add("[grey]each link: left = export, right = import[/]");
        foreach (var r in ic)
        {
            int n = (int)Math.Round(Math.Clamp(Math.Abs(r.Generation) / scale, 0, 1) * half);
            string left = r.Generation < 0 ? new string(' ', half - n) + $"[magenta]{new string('█', n)}[/]" : new string(' ', half);
            string right = r.Generation > 0 ? $"[cyan]{new string('█', n)}[/]" + new string(' ', half - n) : new string(' ', half);
            l.Add($"{Esc(Names.Interconnector(r.FuelType)),-13}{left}[grey]│[/]{right} {N0(r.Generation),6}");
        }
        return Tile("Interconnector balance", "FUELINST", l);
    }

    IRenderable ActivityTile(int cols, int rows)
    {
        var d = _f.Acc.Data; if (d == null) return Tile("Balancing activity", "BOALF", Wait());
        double rate = d.Last60 / 60.0, avg = d.PerMinute, hi = Math.Max(avg * 2, rate * 1.2);
        var l = Gauges.Dial(rate, 0, hi, new[] { new Zone(0, avg, "deepskyblue1"), new Zone(avg, hi, "orange1") }, new[] { 0.0, avg, hi }, F(rate, 2) + "/min", "0       today's average       " + F(hi, 1), cols, rows - 3, "white", avg);
        l.Add($"[grey]last hour: {N0(d.Last60)} actions accepted; today's average {F(avg, 2)} a minute ({N0(d.Count)} since midnight)[/]");
        l.Add($"[grey]white mark = today's average; blue below it, orange above[/]");
        return Tile("Balancing activity: actions a minute", "BOALF", l);
    }

    IRenderable PriceTile(int cols, int rows)
    {
        var d = _f.Price.Data; if (d == null) return Tile("System sell price", "DISEBSP", Wait());
        var sell = d.Rows.Select(r => r.SystemSellPrice).ToList(); double lo = sell.Min(), hi = Math.Max(sell.Max(), lo + 1), v = d.Rows[^1].SystemSellPrice, third = (hi - lo) / 3;
        var l = Gauges.Dial(v, lo, hi, new[] { new Zone(lo, lo + third, "green"), new Zone(lo + third, lo + 2 * third, "yellow"), new Zone(lo + 2 * third, hi, "red") }, new[] { lo, lo + third, lo + 2 * third, hi },
            Gbp(v, 2), $"{Gbp(lo, 0)}      today's range (£/MWh)      {Gbp(hi, 0)}", cols, rows - 3);
        l.Add($"[grey]half-hour {d.Rows[^1].SettlementPeriod} ({Hm(d.Rows[^1].StartTime)}); buy price {GbpMwh(d.Rows[^1].SystemBuyPrice)}; net imbalance {N0(d.Rows[^1].NetImbalanceVolume)} MWh[/]");
        l.Add("[grey]thirds of today's lowest-to-highest range, not a judgement of fair price[/]");
        return Tile("System sell price against today's range", "DISEBSP", l);
    }

    IRenderable DemandTile(int cols, int rows)
    {
        var d = _f.Demand.Data; if (d == null) return Tile("Demand", "INDO / ITSDO", Wait());
        var vals = d.Rows.Select(r => r.InitialTransmissionSystemDemandOutturn ?? 0).ToList(); double lo = vals.Min(), hi = Math.Max(vals.Max(), lo + 1), v = vals[^1], third = (hi - lo) / 3;
        var l = Gauges.Dial(v, lo, hi, new[] { new Zone(lo, hi, "cyan") }, new[] { lo, (lo + hi) / 2, hi }, N0(v) + " MW", $"{N0(lo)}        today's range (MW)        {N0(hi)}", cols, rows - 3);
        var last = d.Rows[^1];
        l.Add($"[grey]half-hour {last.SettlementPeriod} ({Hm(last.StartTime)}) transmission system demand; national demand {N0(last.InitialDemandOutturn ?? 0)} MW[/]");
        return Tile("Demand against today's range", "ITSDO / INDO", l);
    }

    IRenderable BandTile(int cols, int rows)
    {
        var d = _f.Freq.Data; if (d == null) return Tile("Time in the normal band", "FREQ", Wait());
        var s = d.Stats; double pctIn = s.Covered.TotalSeconds > 0 ? 100 * (1 - s.Outside.TotalSeconds / s.Covered.TotalSeconds) : 100;
        var l = Gauges.Dial(pctIn, 0, 100, new[] { new Zone(0, 99, "yellow"), new Zone(99, 100, "green") }, new[] { 0.0, 50, 99, 100 }, F(pctIn, 2) + "%", "0%            50%           100%", cols, rows - 3);
        l.Add($"[grey]share of today's 15 s readings inside 49.8-50.2 Hz; {Age(s.Outside)} outside of {Age(s.Covered)} sampled[/]");
        return Tile("Time in the normal frequency band today", "FREQ", l);
    }

    IRenderable InertiaTile(int cols, int rows)
    {
        var d = _f.InertiaEst.Data; if (d == null) return Tile("Transmission inertia", "FUELINST", Wait());
        double lo = d.Min, hi = Math.Max(d.Max, lo + 1);
        var l = Gauges.Dial(d.Current, lo, hi, new[] { new Zone(lo, hi, "green") }, new[] { lo, (lo + hi) / 2, hi }, F(d.Current, 1) + " GVA·s", $"{F(lo, 0)}      today's range      {F(hi, 0)}", cols, rows - 4, "white", d.Avg);
        l.Add($"[yellow]Estimate (GridGlass method)[/] [grey]at {Hm(d.At)}; white mark = today's average {F(d.Avg, 1)}[/]");
        l.Add($"[grey]low {F(d.Min, 1)} at {Hm(d.MinAt)}, high {F(d.Max, 1)} at {Hm(d.MaxAt)}[/]");
        return Tile("Transmission inertia (estimate)", "FUELINST", l);
    }

    IRenderable PricePerMwhTile(int cols, int rows)
    {
        var d = _f.Price.Data; if (d == null) return Tile("Price spread", "DISEBSP", Wait());
        var last = d.Rows[^1]; double spread = last.SystemSellPrice - last.SystemBuyPrice;
        var l = new List<string>();
        l.AddRange(Gauges.RangeBar("System sell price", last.SystemSellPrice, d.Rows.Min(r => r.SystemSellPrice), Math.Max(d.Rows.Max(r => r.SystemSellPrice), d.Rows.Min(r => r.SystemSellPrice) + 1), cols, v => Gbp(v, 2), v => "yellow"));
        l.AddRange(Gauges.RangeBar("System buy price", last.SystemBuyPrice, d.Rows.Min(r => r.SystemBuyPrice), Math.Max(d.Rows.Max(r => r.SystemBuyPrice), d.Rows.Min(r => r.SystemBuyPrice) + 1), cols, v => Gbp(v, 2), v => "orange1"));
        l.AddRange(Gauges.CentredBar("Net imbalance (NIV)", last.NetImbalanceVolume, Math.Max(500, d.Rows.Max(r => Math.Abs(r.NetImbalanceVolume))), cols, v => N0(v) + " MWh", "green", "red", "long", "short"));
        l.Add($"[grey]half-hour {last.SettlementPeriod} ({Hm(last.StartTime)}); sell minus buy {Gbp(spread, 2)}/MWh[/]");
        return Tile("Prices and imbalance, latest half-hour", "DISEBSP", l);
    }

    IRenderable LampTile(int cols, int rows)
    {
        var (col, text, detail) = Derived.MarginLamp(_f);
        var l = Gauges.Lamp("Margin status", col, text, detail);
        l.Add("");
        l.Add("[grey]rule: red = the newest margin notice today has not been cancelled, or any published loss-of-load probability is 1% or more;[/]");
        l.Add("[grey]amber = any probability above zero, or another system warning today; green = otherwise.[/]");
        return Tile("Margin and loss-of-load status", "LOLPDRM, SYSWARN", l);
    }
}

/// <summary>Plain-English words mapped to Elexon dataset names.</summary>
public sealed class GlossaryScreen : IScreen
{
    int _offset;
    public string Title => "Glossary";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;
    public void Key(ConsoleKeyInfo k)
    {
        if (k.Key == ConsoleKey.UpArrow) _offset = Math.Max(0, _offset - 1);
        else if (k.Key == ConsoleKey.DownArrow) _offset++;
        else if (k.Key == ConsoleKey.PageUp) _offset = Math.Max(0, _offset - 15);
        else if (k.Key == ConsoleKey.PageDown) _offset += 15;
        else if (k.Key == ConsoleKey.Home) _offset = 0;
    }

    public static readonly (string Term, string Code, string Meaning)[] Terms = Glossary.Terms;

    public IRenderable Render(int w, int h)
    {
        int rows = Math.Max(5, h - 8);
        _offset = Math.Clamp(_offset, 0, Math.Max(0, Terms.Length - rows));
        var t = Ui.NewTable("Term", "Elexon code", "What it means");
        foreach (var x in Terms.Skip(_offset).Take(rows)) t.AddRow(new Lines($"[bold]{Esc(x.Term)}[/]"), new Lines($"[grey]{Esc(x.Code)}[/]"), new Lines(Esc(x.Meaning)));
        return Ui.Box("Glossary: plain English to Elexon dataset names", $"{Terms.Length} terms, {_offset + 1}-{Math.Min(Terms.Length, _offset + rows)} shown · arrows / PgUp / PgDn scroll · every panel shows its Elexon source in grey", t);
    }
}
