using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

/// <summary>Screen 19: battery storage (BESS). Fleet discharging and charging now, the day's scheduled MWh and an estimated state of charge per unit.
/// Built by the shared BessLoader / BessModel in the core library (the desktop app's BESS tab shows the same report). MW are scheduled
/// (PN with accepted BOALF levels), not metered; the state of charge is an estimate with a range.</summary>
public sealed class BessScreen : IScreen
{
    readonly Feeds _f; readonly BessConfig _cfg;
    public Feed<BessReport> Bess { get; }

    public BessScreen(Feeds f)
    {
        _f = f; _cfg = BessConfig.Load(f.Store.Dir); Feed<BessReport> self = null!;
        self = Bess = new Feed<BessReport>(async ct =>
        {
            var r = await BessLoader.LoadAsync(f, _cfg, f.Store.Dir, ct);
            self.Newest = r.NowUtc; return (r, r.NowUtc);
        }) { Name = "Batteries", Source = "PN (battery units) + BOALF", Every = TimeSpan.FromMinutes(5) };
    }

    public string Title => "BESS";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => new Feed[] { Bess };
    public void Key(ConsoleKeyInfo k) { }
    /// <summary>--once runs this screen's feed before the acceptance feed; once BOALF is in, build again so accepted levels are included.</summary>
    public async Task PrepareAsync(CancellationToken ct) { if (_f.Acc.HasData && Bess.Data is { } r && r.Notes.Any(n => n.StartsWith("Acceptances", StringComparison.Ordinal))) await Bess.RunAsync(ct); }

    public IRenderable Render(int w, int h)
    {
        var r = Bess.Data;
        if (r == null) return Box("Battery storage (BESS)", "source: Elexon PN and BOALF", new Lines(Bess.Error != null ? $"[red]! {Esc(Bess.Error)}[/]" : "[grey]loading physical notifications for the battery units...[/]"), Bess.Error != null);
        string N(double v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        var L = new List<string>
        {
            $"[bold]{Esc(r.Headline)}[/]",
            $"discharging [orange1]{N(r.DischargingMw)} MW[/]   charging [green]{N(r.ChargingMw)} MW[/]   net {(r.NetMw >= 0 ? "+" : "-")}{N(Math.Abs(r.NetMw))} MW   active {r.Active} of {r.Units.Count}   capacity {N(r.CapacityMw)} MW (~{N(r.EnergyMwh)} MWh assumed)",
            $"today so far (scheduled): discharged {N(r.MwhOut)} MWh, charged {N(r.MwhIn)} MWh   fleet SoC ESTIMATE ~{r.FleetSocPct:0}% (range {r.FleetSocLoPct:0}-{r.FleetSocHiPct:0}%)   utilisation {r.UtilisationPct:0}%",
        };
        foreach (var n in r.Notes) L.Add($"[yellow]{Esc(n)}[/]");
        L.Add($"[grey]MW are scheduled (PN with accepted BOALF levels), not metered. SoC is an estimate: net energy integrated from midnight with {_cfg.RoundTripEfficiency:0%} round-trip efficiency and {_cfg.DurationHours:0.#} h per MW ({BessConfig.FileName}), from the lowest start that never goes below empty.[/]");
        var t = NewTable("Unit", "Station / party", "Cap MW", "Now MW", "State", "Out MWh", "In MWh", "SoC est.", "Range");
        foreach (var c in new[] { 2, 3, 5, 6, 7 }) t.Columns[c].RightAligned();
        int rows = Math.Max(3, h - 10 - L.Count);
        foreach (var u in r.Units.OrderByDescending(u => Math.Abs(u.NowMw)).ThenByDescending(u => u.MwhOut + u.MwhIn).Take(rows))
        {
            string st = u.State == "DISCHARGING" ? "[black on orange1]DISCHARGING[/]" : u.State == "CHARGING" ? "[black on green]CHARGING[/]" : "[grey]idle[/]";
            t.AddRow(Esc(u.Unit.Id), Esc(Trunc(u.Unit.Name, 34)), N(u.Unit.ExportMw), N(u.NowMw), st, N(u.MwhOut), N(u.MwhIn), $"~{u.SocPct:0}%", u.Consistent ? $"{u.SocLoPct:0}-{u.SocHiPct:0}%" : "[grey]0-100% (does not fit)[/]");
        }
        return Box("Battery storage (BESS)", $"source: Elexon PN (datasets/PN/stream) for {r.Units.Count} battery units and BOALF · data to {Hm(r.NowUtc)} · day CSV in bess/", new Rows(new Lines(string.Join("\n", L)), t));
    }
}
