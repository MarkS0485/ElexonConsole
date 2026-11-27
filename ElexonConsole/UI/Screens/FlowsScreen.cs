using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

/// <summary>Screen 9: net import/export per interconnector with flow bars (FUELINST INT* rows), and a carbon intensity
/// ESTIMATE computed from FUELINST with fixed per-fuel factors. Both are drawn from the FUELINST snapshots the inertia
/// feed already keeps, so this screen adds no requests.</summary>
public sealed class FlowsScreen : IScreen
{
    readonly Feeds _f;
    public FlowsScreen(Feeds f) => _f = f;
    public string Title => "Flows";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public void Key(ConsoleKeyInfo k) { }
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Signed bar: exports grow left of the centre line, imports grow right.</summary>
    public static string FlowBar(double mw, double scale, int half)
    {
        scale = Math.Max(1, scale);
        int n = (int)Math.Round(Math.Min(1, Math.Abs(mw) / scale) * half);
        string left = mw < 0 ? new string(' ', half - n) + $"[orange1]{new string('█', n)}[/]" : new string(' ', half);
        string right = mw > 0 ? $"[green]{new string('█', n)}[/]" + new string(' ', half - n) : new string(' ', half);
        return left + "[grey]│[/]" + right;
    }

    public IRenderable Render(int w, int h)
    {
        var day = _f.FuelToday; var fi = _f.InertiaEst;
        if (day == null || day.Snaps.Count == 0)
            return Box("Flows and carbon", "source: Elexon FUELINST", new Lines(fi.Error != null ? $"[red]! {Esc(fi.Error)}[/]" : "[grey]loading...[/]"));
        bool side = w >= 170;
        int cw = side ? w / 2 - 8 : w - 8;
        var left = Interconnectors(day, cw, h);
        var right = CarbonPanel(day, cw, side ? h - 8 : Math.Max(14, h / 2 - 6));
        IRenderable body;
        if (side) { var g = new Grid().AddColumn().AddColumn(); g.AddRow(left, right); body = g; }
        else body = new Rows(left, right);
        string sub = $"source: Elexon FUELINST (5-minute snapshots, latest {Hms(day.Snaps[^1].T)}, {Age(DateTime.UtcNow - day.Snaps[^1].T)} ago){(fi.Error != null ? " · ERROR " + fi.Error : "")}";
        return Box("Interconnector flows and carbon intensity estimate", sub, body, fi.Error != null);
    }

    // ---- interconnectors ------------------------------------------------------------------------------------
    IRenderable Interconnectors(FuelDay day, int cw, int h)
    {
        var last = day.Snaps[^1];
        var codes = day.Snaps.SelectMany(s => s.Mw.Keys).Where(k => k.StartsWith("INT", StringComparison.Ordinal)).Distinct().OrderBy(k => Names.Interconnector(k)).ToList();
        int half = Math.Clamp((cw - 62) / 2, 8, 24);
        var L = new List<string> { "[bold underline]Interconnectors[/] [grey]positive = import into GB, negative = export from GB; bar scale is each link's largest flow today[/]" };
        double netNow = 0, netMwh = 0, imp = 0, exp = 0;
        int spark = Math.Clamp(cw - 62 - 2 * half, 0, 40);
        foreach (var c in codes)
        {
            double now = last.Mw.GetValueOrDefault(c);
            double scale = Math.Max(100, day.Snaps.Max(s => Math.Abs(s.Mw.GetValueOrDefault(c))));
            double mwh = 0;
            for (int i = 0; i < day.Snaps.Count; i++)
            {
                double dt = i == 0 ? 5 : Math.Min(10, (day.Snaps[i].T - day.Snaps[i - 1].T).TotalMinutes);
                mwh += day.Snaps[i].Mw.GetValueOrDefault(c) * dt / 60.0;
            }
            netNow += now; netMwh += mwh; if (mwh > 0) imp += mwh; else exp += -mwh;
            var series = day.Snaps.Select(s => s.Mw.GetValueOrDefault(c)).ToList();
            string sp = spark > 4 ? Spark(series, spark, series.Min(), series.Max(), v => v >= 0 ? "green" : "orange1") : "";
            string dir = Math.Abs(now) < 1 ? "[grey]idle[/]" : now > 0 ? "[green]import[/]" : "[orange1]export[/]";
            L.Add($"{Esc(Names.Interconnector(c)),-14} [bold]{N0(now),6}[/] MW {FlowBar(now, scale, half)} {dir,-16} {(mwh >= 0 ? "+" : "")}{N0(mwh),8} MWh {sp}");
        }
        L.Add("");
        L.Add($"[bold]Net now[/] {(netNow >= 0 ? "[green]importing" : "[orange1]exporting")} {N0(Math.Abs(netNow))} MW[/]    [bold]Net today[/] {(netMwh >= 0 ? "+" : "")}{N0(netMwh)} MWh  [grey](links importing {N0(imp)}, exporting {N0(exp)})[/]");
        // net flow chart across the day
        var pts = day.Snaps.Select(s => new ChartPt((s.T - day.Midnight).TotalMinutes, s.Mw.Where(kv => kv.Key.StartsWith("INT", StringComparison.Ordinal)).Sum(kv => kv.Value))).ToList();
        int ch = Math.Clamp(h - codes.Count - 22, 4, 10);
        L.AddRange(Chart.Plot("Net interconnector flow today", "MW, below zero = net export", pts, 0, 1440, cw, ch, x => N0(x),
            Chart.TimeTicks(day.Midnight, day.Midnight.AddDays(1), cw), v => v >= 0 ? "green" : "orange1", Math.Min(0, pts.Min(p => p.V)), Math.Max(0, pts.Max(p => p.V))));
        return new Lines(string.Join("\n", L));
    }

    // ---- carbon ------------------------------------------------------------------------------------------------
    IRenderable CarbonPanel(FuelDay day, int cw, int h)
    {
        var est = day.Snaps.Select(s => (s.T, R: Carbon.Estimate(s.Mw.Select(kv => (kv.Key, kv.Value))))).Where(x => x.R != null).ToList();
        var L = new List<string> { "[bold underline]Carbon intensity[/] [yellow]ESTIMATE, not validated[/] [grey]fixed factors per fuel, transmission-metered data only[/]" };
        if (est.Count == 0) { L.Add("[grey]no data[/]"); return new Lines(string.Join("\n", L)); }
        var cur = est[^1]; var mn = est.MinBy(e => e.R!.Intensity)!; var mx = est.MaxBy(e => e.R!.Intensity)!;
        double avg = est.Average(e => e.R!.Intensity);
        L.Add($"[bold]Now[/] [bold yellow]{N0(cur.R!.Intensity)}[/] gCO2/kWh at {Hm(cur.T)}   [grey]today lowest[/] {N0(mn.R!.Intensity)} ({Hm(mn.T)})  [grey]highest[/] {N0(mx.R!.Intensity)} ({Hm(mx.T)})  [grey]average[/] {N0(avg)}");
        int ch = Math.Clamp(h - 14, 4, 10);
        var pts = est.Select(e => new ChartPt((e.T - day.Midnight).TotalMinutes, e.R!.Intensity)).ToList();
        L.AddRange(Chart.Plot("Carbon intensity estimate today", "gCO2/kWh", pts, 0, 1440, cw, ch, x => N0(x), Chart.TimeTicks(day.Midnight, day.Midnight.AddDays(1), cw), _ => "yellow", 0));
        L.Add("[bold]Contributions now[/] [grey](generation and imports above zero, ranked by emissions)[/]");
        L.Add($"[grey]{"source",-22} {"MW",7} {"share",6} {"gCO2/kWh",9} {"adds g/kWh",11}[/]");
        foreach (var p in cur.R.Parts.Take(Math.Clamp(h - ch - 8, 4, 12)))
        {
            string name = Carbon.Factors.FirstOrDefault(f => f.Code == p.Code).Label ?? p.Code;
            L.Add($"{Esc(name),-22} {N0(p.Mw),7} {p.SharePct,5:0}% {N0(p.Factor),9} {p.Contribution,11:0.0}");
        }
        L.Add($"[grey]Factors: {Esc(Carbon.Source)}. Norway and Denmark links use the 'other' factor 300 (assumption). Exports excluded. Embedded wind and solar are not in FUELINST, so the estimate reads high.[/]");
        return new Lines(string.Join("\n", L));
    }
}
