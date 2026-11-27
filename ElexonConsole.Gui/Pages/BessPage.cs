using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Metrics;
using ElexonConsole.UI;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

/// <summary>Battery storage (BESS): fleet discharging and charging now, the day's fleet MW, a per-unit table and an estimated state of charge.
/// MW are scheduled (physical notifications with accepted BOALF levels on top), not metered; the state of charge is an estimate with a range (see BessModel).</summary>
public sealed class BessPage : IPage
{
    readonly AppModel _m; readonly BessConfig _cfg;
    readonly Tile _dis = new("Discharging", "MW"), _chg = new("Charging", "MW"), _net = new("Net", "MW"), _active = new("Units active", ""), _cap = new("Fleet capacity", "MW"), _out = new("Discharged today", "MWh"), _in = new("Charged today", "MWh");
    readonly LineChart _chart = new(); readonly DataTable _t = new(); readonly Dial _soc = new(), _util = new();
    readonly TextBlock _head = Lead(), _notes = Note(), _method = Note();
    public string Title => "BESS";
    public Control View { get; }
    public bool Fills => true;

    public BessPage(AppModel m)
    {
        _m = m; _cfg = BessConfig.Load(m.DataDir);
        _t.RowClicked += tag => { if (tag is string u) m.OpenUnit?.Invoke(u); };
        _method.Text = $"MW are scheduled, not metered: each unit's physical notification (PN) with accepted BOALF levels on top. State of charge is an ESTIMATE: the day's net energy is integrated from midnight " +
            $"with {_cfg.RoundTripEfficiency:0%} round-trip efficiency and {_cfg.DurationHours:0.#} h of storage per MW (edit {BessConfig.FileName} in the data folder), starting from the lowest level that never goes below empty; the range is every start that stays within empty and full.";
        ToolTip.SetTip(_soc, _method.Text); ToolTip.SetTip(_method, _method.Text);
        var chartCard = Kit.Card("Fleet net MW today", _chart, "+ discharging, - charging; after now = notified plan where submitted");
        var dials = Kit.Row((_soc, 1), (_util, 1));
        var side = Kit.Rows((Kit.Card("Fleet state of charge  ·  in use", dials, "estimate, not measured"), 1.25), (Kit.ScrollCard("Headline", V(Sp.Inner, _head, _notes, _method)), 1));
        var table = Kit.Card("Battery units", _t, "click a row to open the unit; SoC = estimate with its range");
        View = Kit.Rows((new KpiBand(_dis, _chg, _net, _active, _cap, _out, _in), 0), (Kit.Row((chartCard, 2), (side, 1)), 1), (table, 1.1));
    }

    public void Update()
    {
        var (r, _, err) = _m.Od.Get("bess", ct => BessLoader.LoadAsync(_m.Feeds, _cfg, _m.DataDir, ct), TimeSpan.FromMinutes(5));
        if (r == null)
        {
            string msg = err != null ? "could not load the battery data: " + err : "loading physical notifications for the battery units...";
            _head.Text = msg; _chart.SetEmpty(err != null ? "no data" : "loading..."); _t.Set(new[] { "Unit" }, new double[] { 0 }, Array.Empty<TableRow>(), msg); return;
        }
        _dis.Set(N0(r.DischargingMw), "exporting now", Pal.Amber); _chg.Set(N0(r.ChargingMw), "importing now", Pal.Green);
        _net.Set((r.NetMw >= 0 ? "+" : "-") + N0(Math.Abs(r.NetMw)), r.NetMw >= 0 ? "net discharge" : "net charge");
        _active.Set($"{r.Active}", $"of {r.Units.Count} units, at least {BessModel.ActiveMw:0} MW");
        _cap.Set(N0(r.CapacityMw), $"~{N0(r.EnergyMwh)} MWh assumed");
        _out.Set(N0(r.MwhOut), "scheduled, so far", Pal.Amber); _in.Set(N0(r.MwhIn), "scheduled, so far", Pal.Green);

        // chart: 5-minute means; up to now as two shaded areas, after now the notified plan as a muted line
        int n = r.FleetMw.Length, step = 5; var dis = new List<ChartPt>(); var chg = new List<ChartPt>(); var plan = new List<ChartPt>();
        for (int a = 0; a < n; a += step)
        {
            int b = Math.Min(n, a + step); double v = 0; for (int i = a; i < b; i++) v += r.FleetMw[i]; v /= b - a; double x = a + (b - a) / 2.0;
            if (a < r.NowMinute) { dis.Add(new ChartPt(x, Math.Max(0, v))); chg.Add(new ChartPt(x, Math.Min(0, v))); }
            if (b >= r.NowMinute && r.FleetKnown[a] > 0) plan.Add(new ChartPt(x, v));
        }
        double lo = Math.Min(0, r.FleetMw.DefaultIfEmpty(0).Min()), hi = Math.Max(0, r.FleetMw.DefaultIfEmpty(0).Max()), pad = Math.Max(50, (hi - lo) * 0.08);
        _chart.RefLines = new[] { (0.0, "", (IBrush)Pal.Muted) }; _chart.XMarker = (r.NowMinute, "now " + Hm(r.NowUtc));
        _chart.Set("", "MW", new[] { new ChartSeries("discharging", Pal.Amber, dis, SeriesKind.Area), new ChartSeries("charging", Pal.Green, chg, SeriesKind.Area), new ChartSeries("plan (PN)", Pal.Muted, plan) },
            0, n, Ticks.Time(r.MidnightUtc, r.MidnightUtc.AddMinutes(n)), lo - pad, hi + pad, v => N0(v));

        _soc.Set(r.FleetSocPct, 0, 100, new (double, double, IBrush)[] { (r.FleetSocLoPct, Math.Max(r.FleetSocHiPct, r.FleetSocLoPct + 0.5), Pal.Accent) }, $"~{r.FleetSocPct:0}%", $"SoC estimate, range {r.FleetSocLoPct:0}-{r.FleetSocHiPct:0}%");
        _util.Set(r.UtilisationPct, 0, 100, new (double, double, IBrush)[] { (0, 100, Pal.Green) }, $"{r.UtilisationPct:0}%", "of fleet MW in use now");
        _head.Text = r.Headline;
        _notes.Text = r.Notes.Count == 0 ? $"{r.Units.Count} units identified from Elexon's reference list; data to {Hm(r.NowUtc)}." : string.Join("\n", r.Notes);

        var rows = r.Units.OrderByDescending(u => Math.Abs(u.NowMw)).ThenByDescending(u => u.MwhOut + u.MwhIn).Select(u =>
        {
            var st = u.State; var pill = Kit.Pill(st, st == "DISCHARGING" ? Pal.Amber : st == "CHARGING" ? Pal.Green : Pal.Border); pill.HorizontalAlignment = HorizontalAlignment.Left;
            if (st == "IDLE") ((TextBlock)pill.Child!).Foreground = Pal.Muted;
            var bar = new RangeBar(); bar.Set(u.SocPct / 100, u.SocLoPct / 100, u.SocHiPct / 100, u.Consistent);
            ToolTip.SetTip(bar, $"estimate {u.SocPct:0}%, feasible {u.SocLoPct:0}-{u.SocHiPct:0}% of an assumed {N0(u.Unit.EnergyMwh)} MWh ({u.Unit.DurationH:0.#} h){(u.Consistent ? "" : "; the day's swing does not fit this capacity")}; identified by {u.Unit.Why}");
            return new TableRow(new[] { u.Unit.Id, u.Unit.Name, F(u.Unit.ExportMw, 0), (u.NowMw >= 0 ? "" : "-") + F(Math.Abs(u.NowMw), 0), "", F(u.MwhOut, 0), F(u.MwhIn, 0), $"~{u.SocPct:0}%", $"{u.SocLoPct:0}-{u.SocHiPct:0}%", "" }, u.Unit.Id,
                new IBrush?[] { null, null, null, u.NowMw >= BessModel.ActiveMw ? Pal.Amber : u.NowMw <= -BessModel.ActiveMw ? Pal.Green : Pal.Muted, null, null, null, u.Consistent ? null : Pal.Muted, Pal.Muted },
                new Control?[] { null, null, null, null, pill, null, null, null, null, bar });
        }).ToList();
        _t.Set(new[] { "Unit", "Station / party", "Cap MW", "Now MW", "State", "Out MWh", "In MWh", "SoC est.", "Range", "SoC (estimate)" }, new double[] { 100, 0, 64, 68, 104, 70, 70, 66, 74, 0 }, rows, "no battery units identified");
    }
}
