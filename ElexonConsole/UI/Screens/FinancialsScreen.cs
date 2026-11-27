using System.Globalization;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

/// <summary>Screen 20: balancing financials, from the shared FinancialsService (the desktop Financials tab shows the same report): spend today so far against
/// yesterday and the 7-day average, the end-of-day ESTIMATE with its range, the latest half-hours, the top units, and the day totals the Per meter page shows
/// (same DayMoney code, total column only). Indicative (EBOCF, DISBSAD).</summary>
public sealed class FinancialsScreen : IScreen
{
    readonly Feeds _f; readonly FinancialsService _svc;
    public Feed<FinReport> Fin { get; }
    public Feed<CashDay> Totals { get; }

    public FinancialsScreen(Feeds f)
    {
        _f = f; _svc = new FinancialsService(f, f.Store.Dir);
        Fin = new Feed<FinReport>(async ct => { var r = await _svc.RefreshAsync(ct); return (r, (DateTime?)r.NowUtc); }) { Name = "Financials", Source = "EBOCF per half-hour, DISBSAD", Every = TimeSpan.FromMinutes(2) };
        Totals = new Feed<CashDay>(async ct => (await DayMoney.LoadTodayAsync(f.Api, f.Store, ct), (DateTime?)DateTime.UtcNow)) { Name = "Day totals", Source = "EBOCF day, DISBSAD, NETBSAD, MID", Every = TimeSpan.FromMinutes(3) };
    }

    public string Title => "Financials";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => new Feed[] { Fin, Totals };
    public void Key(ConsoleKeyInfo k) { }
    /// <summary>--once runs this screen's feeds before the unit list and settled volumes are in; refresh once more so names and MWh are included (only the newest half-hours are re-read).</summary>
    public async Task PrepareAsync(CancellationToken ct) { if (Fin.Data != null && _f.Acc.HasData) await Fin.RunAsync(ct); }

    static string M(double v) => (v < 0 ? "-£" : "£") + (Math.Abs(v) >= 1e6 ? (Math.Abs(v) / 1e6).ToString("0.00", CultureInfo.InvariantCulture) + "m" : Math.Abs(v) >= 1e3 ? (Math.Abs(v) / 1e3).ToString("0", CultureInfo.InvariantCulture) + "k" : Math.Abs(v).ToString("0", CultureInfo.InvariantCulture));

    public IRenderable Render(int w, int h)
    {
        var r = Fin.Data;
        if (r == null) return Box("Balancing financials", "source: Elexon EBOCF, DISBSAD", new Lines(Fin.Error != null ? $"[red]! {Esc(Fin.Error)}[/]" : "[grey]loading today's balancing cashflows...[/]"), Fin.Error != null);
        var L = new List<string> { $"[bold]{Esc(r.Headline)}[/]" };
        string chg = r.YesterdaySameTime is { } ys ? $"{(r.TodaySoFar >= ys ? "[red]▲" : "[green]▼")} {M(Math.Abs(r.TodaySoFar - ys))}[/] vs yesterday at this time" : "";
        L.Add($"today so far [orange1]{M(r.TodaySoFar)}[/] (to half-hour {r.LastPublished}{(r.Pending > 0 ? $", {r.Pending} pending" : "")})   {chg}   yesterday {(r.YesterdayTotal is { } yt ? M(yt) : "…")}   7-day average {(r.Avg7 is { } a ? M(a) : "…")}   month to date {(r.Mtd is { } mt ? M(mt) : "…")}");
        L.Add($"end of day ESTIMATE {(r.Estimate is { } e ? $"[cyan]~{M(e)}[/] (range {M(r.EstimateLow!.Value)}-{M(r.EstimateHigh!.Value)})" : Esc(r.EstimateNote))}   per MWh balanced {(r.CostPerMwh is { } c ? "£" + c.ToString("N0", CultureInfo.InvariantCulture) : "n/a")}   avg system price {(r.AvgSsp is { } s ? "£" + s.ToString("0", CultureInfo.InvariantCulture) : "n/a")}   NIV latest {(r.NivNow is { } nv ? nv.ToString("N0", CultureInfo.InvariantCulture) + " MWh" : "n/a")}");
        foreach (var n in r.Notes) L.Add($"[yellow]{Esc(n)}[/]");
        L.Add("[grey]Spend = accepted offers + bids (EBOCF, offers paid to units +, bids mostly -) + DISBSAD cost; indicative. The estimate scales a profile (half same weekday last week, half the 7-day mean) by today's ratio to it so far; range = that method's error on the last 7 days.[/]");

        var t = NewTable("Unit", "Station / party", "£ today", "MWh", "£/MWh", "Share", "vs yesterday");
        foreach (var ci in new[] { 2, 3, 4, 5, 6 }) t.Columns[ci].RightAligned();
        int rows = Math.Max(3, (h - 14 - L.Count) / 2);
        foreach (var m in r.Movers.Take(rows))
            t.AddRow(Esc(m.Unit), Esc(Trunc(m.Name, 30)), m.Gbp >= 0 ? $"[orange1]{M(m.Gbp)}[/]" : $"[green]{M(m.Gbp)}[/]", m.Mwh.ToString("N0", CultureInfo.InvariantCulture), m.GbpPerMwh is { } g ? g.ToString("N0", CultureInfo.InvariantCulture) : "-", $"{m.SharePct:0.0}%",
                m.VsYesterday is { } v ? (v > 0 ? $"[red]▲ {M(v)}[/]" : $"[green]▼ {M(Math.Abs(v))}[/]") : "-");
        var tot = NewTable("Day totals (as on the Per meter screen)", "Source", "Total today"); tot.Columns[2].RightAligned();
        if (Totals.Data is { } cd) foreach (var i in DayMoney.Items(cd, _f.Price.Data?.Rows ?? Array.Empty<SystemPrice>(), _f.Demand.Data?.Rows ?? Array.Empty<DemandOutturn>()))
                tot.AddRow(Esc(i.Label), Esc(i.Source), (i.Total < 0 ? "-£" : "£") + Math.Abs(i.Total).ToString("N0", CultureInfo.InvariantCulture));
        else tot.AddRow(Totals.Error != null ? $"[red]{Esc(Totals.Error)}[/]" : "[grey]loading the day's cashflows (a large download)...[/]", "", "");
        IRenderable body = w >= 170 ? new Grid().AddColumn().AddColumn().AddRow(t, tot) : new Rows(t, tot);
        return Box("Balancing financials", $"source: Elexon indicative cashflows (EBOCF, per half-hour), DISBSAD, system prices · data to {Hm(r.NowUtc)} · day files in fin/", new Rows(new Lines(string.Join("\n", L)), body));
    }
}
