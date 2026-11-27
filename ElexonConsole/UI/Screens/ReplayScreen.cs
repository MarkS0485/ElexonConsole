using ElexonConsole.Data;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

/// <summary>Replay: scrub back through the snapshots recorded in history/*.csv. Works with no network (--offline).</summary>
public sealed class ReplayScreen : IScreen
{
    readonly History _h; readonly OnDemand _od = new();
    DateOnly? _day; int _idx = -1; bool _follow = true; DateTime? _wantAt;

    public ReplayScreen(History h) => _h = h;
    public string Title => "Replay";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    /// <summary>Start at the snapshot nearest this UTC time (--at).</summary>
    public void GoTo(DateTime utc) { _wantAt = utc; _follow = false; }
    public Task PrepareAsync(CancellationToken ct) => _od.WaitAsync("hist", c => Task.Run(() => _h.Load(), c));

    List<HistoryRow>? Rows() => _od.Get("hist", c => Task.Run(() => _h.Load(), c), TimeSpan.FromSeconds(15)).Data;

    List<HistoryRow> DayRows(List<HistoryRow> all, out List<DateOnly> days)
    {
        days = all.Select(r => SettlementTime.LocalDate(r.T)).Distinct().OrderBy(d => d).ToList();
        if (days.Count == 0) return new();
        if (_wantAt is { } w)
        {
            var near = all.MinBy(r => Math.Abs((r.T - w).TotalSeconds))!; _day = SettlementTime.LocalDate(near.T);
            var dr0 = all.Where(r => SettlementTime.LocalDate(r.T) == _day).ToList(); _idx = dr0.IndexOf(near); _wantAt = null;
        }
        if (_day == null || !days.Contains(_day.Value)) _day = days[^1];
        var dr = all.Where(r => SettlementTime.LocalDate(r.T) == _day).ToList();
        if (_follow || _idx < 0 || _idx >= dr.Count) _idx = dr.Count - 1;
        return dr;
    }

    public void Key(ConsoleKeyInfo k)
    {
        var all = Rows(); if (all == null) return;
        var dr = DayRows(all, out var days); if (dr.Count == 0) return;
        int Hour(int dir)
        {
            var target = dr[_idx].T.AddHours(dir); var j = dr.FindIndex(r => dir > 0 ? r.T >= target : r.T > target);
            return dir > 0 ? (j < 0 ? dr.Count - 1 : j) : (dr.FindLastIndex(r => r.T <= target) is var m && m >= 0 ? m : 0);
        }
        switch (k.Key)
        {
            case ConsoleKey.LeftArrow: _idx--; _follow = false; break;
            case ConsoleKey.RightArrow: _idx++; _follow = false; break;
            case ConsoleKey.PageUp: _idx -= 10; _follow = false; break;
            case ConsoleKey.PageDown: _idx += 10; _follow = false; break;
            case ConsoleKey.UpArrow: _idx = Hour(-1); _follow = false; break;
            case ConsoleKey.DownArrow: _idx = Hour(1); _follow = false; break;
            case ConsoleKey.Home: _idx = 0; _follow = false; break;
            case ConsoleKey.End: _idx = dr.Count - 1; _follow = true; break;
            default:
                switch (char.ToLowerInvariant(k.KeyChar))
                {
                    case '[': { int i = days.IndexOf(_day!.Value); if (i > 0) { _day = days[i - 1]; _idx = 0; _follow = false; } break; }
                    case ']': { int i = days.IndexOf(_day!.Value); if (i < days.Count - 1) { _day = days[i + 1]; _idx = 0; _follow = false; } break; }
                    case 'l': _day = days[^1]; _follow = true; break;
                }
                break;
        }
        _idx = Math.Clamp(_idx, 0, dr.Count - 1);
        if (_idx == dr.Count - 1 && _day == days[^1]) _follow = true;
    }

    static string V(double? x, string fmt, string unit = "") => x is { } d ? d.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture) + unit : "-";

    public IRenderable Render(int w, int h)
    {
        var all = Rows();
        if (all == null) return Box("Replay", "source: local history files", new Lines("[grey]reading history...[/]"));
        if (all.Count == 0)
            return Box("Replay", "source: local history files", new Lines($"[bold]No history recorded yet.[/]\nWhile the dashboard runs it writes one snapshot a minute to CSV files in:\n  {Esc(_h.Dir)}\nOpen this screen again later, or run with --offline to browse them with no network."));
        var dr = DayRows(all, out var days);
        if (dr.Count == 0) return Box("Replay", "source: local history files", new Lines("[grey]no snapshots for this day[/]"));
        _idx = Math.Clamp(_idx, 0, dr.Count - 1);
        var cur = dr[_idx]; var day = _day!.Value; var mid = SettlementTime.MidnightUtc(day);
        double? C(HistoryRow r, string c) => r.V[History.Col(c)];
        var L = new List<string>
        {
            $"[bold]{SettlementTime.ToLocal(cur.T):ddd dd MMM yyyy HH:mm:ss} {SettlementTime.ZoneAbbrev(cur.T)}[/]  snapshot {_idx + 1} of {dr.Count}  [grey]({Age(DateTime.UtcNow - cur.T)} ago){(_follow ? ", following the newest" : "")}[/]",
            $"[grey]day {day:yyyy-MM-dd}: {dr.Count} snapshots from {Hm(dr[0].T)} to {Hm(dr[^1].T)}; {days.Count} day(s) recorded[/]",
            "",
            $"Frequency            [bold]{V(C(cur, "frequency_hz"), "0.000", " Hz")}[/]",
            $"National demand      [bold]{V(C(cur, "national_demand_mw"), "N0", " MW")}[/]   [grey]transmission system {V(C(cur, "transmission_demand_mw"), "N0", " MW")} (half-hour {V(C(cur, "demand_period"), "0")})[/]",
            $"System price         [bold]sell {(C(cur, "system_sell_price_gbp_per_mwh") is { } s ? Gbp(s) : "-")}  buy {(C(cur, "system_buy_price_gbp_per_mwh") is { } b ? Gbp(b) : "-")}[/] per MWh   [grey](half-hour {V(C(cur, "price_period"), "0")})[/]",
            $"Net imbalance        [bold]{V(C(cur, "net_imbalance_volume_mwh"), "N0", " MWh")}[/]",
            $"Lowest margin (6 h)  [bold]{V(C(cur, "margin_lowest_next6_mw"), "N0", " MW")}[/]   [grey]highest loss-of-load probability {V(C(cur, "loss_of_load_probability_max_next6"), "0.0000")}[/]",
            $"Carbon estimate      [bold]{V(C(cur, "carbon_estimate_g_per_kwh"), "N0", " gCO2/kWh")}[/]   [grey]estimate, not validated[/]",
            $"Inertia estimate     [bold]{V(C(cur, "inertia_estimate_gva_s"), "0.0", " GVA·s")}[/]   [grey]estimate[/]",
            $"Interconnectors net  [bold]{V(C(cur, "net_interconnector_mw"), "N0", " MW")}[/]   [grey](positive = import)[/]",
            $"Balancing today      [bold]{V(C(cur, "acceptances_today"), "N0")}[/] actions, offers {V(C(cur, "offer_volume_mwh_today"), "N0", " MWh")}, bids {V(C(cur, "bid_volume_mwh_today"), "N0", " MWh")}",
            $"Alerts active        {V(C(cur, "alerts_active"), "0")}",
            "",
            "[bold]Generation at this moment[/]",
        };
        var gens = History.Columns.Where(c => c.StartsWith("gen_")).Select(c => (Code: c[4..^3], Mw: C(cur, c))).Where(x => x.Mw != null).OrderByDescending(x => x.Mw).ToList();
        double mx = Math.Max(1, gens.Select(x => Math.Abs(x.Mw!.Value)).DefaultIfEmpty(1).Max());
        foreach (var (code, mw) in gens)
        {
            string name = code.StartsWith("INT") ? Names.Interconnector(code) : Names.Fuel(code);
            L.Add($"{Esc(name),-16} {N0(mw!.Value),7} MW {Bar(Math.Abs(mw.Value) / mx, 28, mw < 0 ? "orange1" : code.StartsWith("INT") ? "cyan" : Names.FuelColour(code))}");
        }
        bool side = w >= 170; int cw = side ? w / 2 - 12 : w - 8; int ch = Math.Clamp((h - 16) / 5 - 2, 3, 7);
        var ticks = Chart.TimeTicks(mid, mid.AddDays(1), cw);
        var parts = new List<string>();
        void Plot(string title, string unit, string col, Func<double, string> fmt, string colour)
        {
            var pts = dr.Where(r => C(r, col) != null).Select(r => new ChartPt((r.T - mid).TotalMinutes, C(r, col)!.Value)).ToList();
            var series = new List<OverlaySeries>();
            if (C(cur, col) is { } cv) series.Add(new("now at cursor", "yellow", '◆', new[] { new ChartPt((cur.T - mid).TotalMinutes, cv) }));
            series.Add(new(title, colour, '●', pts));
            parts.AddRange(Overlay.Plot(title, unit, series, 0, 1440, cw, ch, fmt, ticks));
        }
        Plot("Frequency", "Hz", "frequency_hz", x => x.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture), "green");
        Plot("National demand", "MW", "national_demand_mw", x => N0(x), "cyan");
        Plot("System sell price", "£/MWh", "system_sell_price_gbp_per_mwh", x => Gbp(x, 0), "yellow");
        Plot("Wind generation (metered)", "MW", "gen_WIND_mw", x => N0(x), "green");
        Plot("Carbon intensity estimate", "gCO2/kWh", "carbon_estimate_g_per_kwh", x => N0(x), "orange1");
        IRenderable left = new Lines(string.Join("\n", L)), right = new Lines(string.Join("\n", parts));
        IRenderable body;
        if (side) { var g = new Grid().AddColumn(new GridColumn().Width(Math.Min(70, w / 3))).AddColumn(); g.AddRow(left, right); body = g; } else body = new Rows(left, right);
        string sub = $"source: local history CSV in {_h.Dir} · left/right = one snapshot, PgUp/PgDn = ten, up/down = one hour, Home/End = first/newest, [ ] = previous/next day, l = newest";
        return Box("Replay: scrub back through recorded history", sub, body);
    }
}
