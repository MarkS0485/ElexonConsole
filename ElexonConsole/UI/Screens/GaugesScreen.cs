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

    public static readonly (string Term, string Code, string Meaning)[] Terms =
    {
        ("Grid frequency", "FREQ", "How fast the GB grid is running. The target is 50 Hz; 49.8-50.2 Hz is the normal band and 49.5-50.5 Hz the statutory limits. Published every 15 seconds."),
        ("Rate of change of frequency (RoCoF)", "worked out from FREQ", "How quickly frequency is moving, in Hz per second, from the change between two 15 second readings, so fast swings are averaged out."),
        ("Balancing actions accepted", "BOALF", "Bid-offer acceptances: each time the system operator accepts a unit's offer or bid to keep supply and demand level."),
        ("Settled volume", "BOAV", "The energy (MWh) each accepted action turned out to be once settled. Offers are positive, bids are negative. Published after the half-hour ends."),
        ("Offer (more power)", "offer side of BOAV", "The unit is asked to generate more, or a user to use less."),
        ("Bid (less power)", "bid side of BOAV", "The unit is asked to generate less, or a user to use more."),
        ("System-operator action", "soFlag in BOALF", "An action taken for system reasons (for example a transmission constraint) rather than energy balance alone."),
        ("Physical notification (planned output)", "PN", "The output level a unit has told the system operator it plans to run at."),
        ("Max export limit", "MELS (MEL)", "The most a unit says it can export, as notified."),
        ("Max import limit", "MILS (MIL)", "The most a unit says it can import (for storage or demand), as notified."),
        ("Bid and offer prices", "BOD", "The prices a unit has submitted to be turned down (bid) or up (offer) in each half-hour."),
        ("System sell / buy price", "DISEBSP (SSP, SBP)", "The prices used to settle the imbalance of parties who sold or bought too much or too little energy."),
        ("Net imbalance (NIV)", "DISEBSP", "The net energy (MWh) the system operator had to add or remove in the half-hour. Positive means the system was short."),
        ("Market index price", "MID", "Price and volume of short-term wholesale power trades, per data provider."),
        ("Initial national demand", "INDO", "First published outturn of GB demand, including embedded generation estimates."),
        ("Transmission system demand", "ITSDO", "First published outturn of demand on the transmission system."),
        ("Generation by fuel", "FUELINST", "Instantaneous transmission-metered generation by fuel type and interconnector flow, every 5 minutes. Embedded solar and small wind are not included."),
        ("Interconnector import / export", "FUELINST (INT...)", "Positive is power flowing into GB, negative is out of GB."),
        ("Low-carbon share", "worked out from FUELINST", "Wind + nuclear + hydro + biomass as a share of GB generation. A simple sum; the fuel list is shown beside every gauge."),
        ("Wind turned down (curtailment)", "BOAV bids + unit list", "Settled bid volume for units whose fuel type in Elexon's own unit list is wind. Volume only; no cost is shown."),
        ("System warnings", "SYSWARN", "Notices from the system operator, such as margin notices and high-risk-of-demand-control warnings."),
        ("Spare capacity margin", "LOLPDRM (derated margin)", "Forecast generation available above forecast demand, in MW, after allowing for expected unavailability."),
        ("Loss-of-load probability", "LOLPDRM", "The published probability that demand could not be met in a half-hour."),
        ("Daily margin forecast", "OCNMFD2", "Forecast margin for each day ahead."),
        ("Unavailability messages", "REMIT", "Notices of planned or unplanned outages and limits on generation or transmission."),
        ("Other balancing adjustments", "DISBSAD", "Balancing service adjustments that are not bid-offer acceptances: count, cost and volume per half-hour."),
        ("Net price adjustments", "NETBSAD", "Net adjustments applied to the buy and sell prices."),
        ("Transmission inertia (estimate)", "worked out from FUELINST", "Estimate (GridGlass method): for each spinning fuel, H x MW / 0.9 / 1000, added up, in GVA·s. H in seconds: nuclear 4.5, coal 4.0, gas CCGT 5.0, gas OCGT 3.0, biomass 4.0, hydro 3.0, pumped storage 3.0. Wind, oil, other and interconnectors count as 0. Negative output (pumping) is counted as 0."),
        ("Indicative cashflow", "indicative cashflows (BOAV-style per unit)", "Elexon's indicative money for each unit's accepted offers or bids in a half-hour. The sign is as published."),
        ("Per meter figures", "worked out", "A published total in pounds divided by the assumed number of household meters (set with --meters, default 27.0m). Projections are today's average x the number of days, not forecasts."),
        ("Half-hour / settlement period", "settlementPeriod", "The day is split into 48 half-hours numbered from 1 at UK midnight (46 or 50 on clock-change days)."),
        ("BM unit", "reference/bmunits", "A power station, battery, interconnector or demand site registered in the balancing mechanism. Fuel type comes from Elexon's own list."),
        ("GSP group", "reference/bmunits", "One of the 14 grid supply point groups Elexon uses to divide Great Britain for settlement."),
    };

    public IRenderable Render(int w, int h)
    {
        int rows = Math.Max(5, h - 8);
        _offset = Math.Clamp(_offset, 0, Math.Max(0, Terms.Length - rows));
        var t = Ui.NewTable("Term", "Elexon code", "What it means");
        foreach (var x in Terms.Skip(_offset).Take(rows)) t.AddRow(new Lines($"[bold]{Esc(x.Term)}[/]"), new Lines($"[grey]{Esc(x.Code)}[/]"), new Lines(Esc(x.Meaning)));
        return Ui.Box("Glossary: plain English to Elexon dataset names", $"{Terms.Length} terms, {_offset + 1}-{Math.Min(Terms.Length, _offset + rows)} shown · arrows / PgUp / PgDn scroll · every panel shows its Elexon source in grey", t);
    }
}
