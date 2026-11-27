using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record MidData(Mid[] Rows);

/// <summary>Screen 3: today's market index price and system prices by half-hour.</summary>
public sealed class MarketsScreen : IScreen
{
    readonly Feeds _f; int _cursor, _offset;
    public Feed<MidData> Mid { get; }

    public MarketsScreen(Feeds f)
    {
        _f = f; Feed<MidData> self = null!;
        self = Mid = new Feed<MidData>(async ct =>
        {
            var now = DateTime.UtcNow; var d = SettlementTime.LocalDate(now);
            var rows = await f.Api.MarketIndexAsync(SettlementTime.MidnightUtc(d), now.AddMinutes(30), ct);
            int added = 0;
            foreach (var r in rows) if (f.Store.IsNew("MID", r.Raw, now)) added++;
            f.Store.Flush();
            var v = rows.Select(r => r.V).OrderBy(x => x.StartTime).ToArray();
            if (added > 0) self.LastNewAt = now;
            self.Newest = v.Length == 0 ? null : v[^1].StartTime;
            return (new MidData(v), self.Newest);
        }) { Name = "Market index", Source = "MID", Every = TimeSpan.FromSeconds(120) };
    }

    public string Title => "Markets";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => new Feed[] { Mid };
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;
    public void Key(ConsoleKeyInfo k) => Ui.Nav(k, ref _cursor, 48, 20);

    public IRenderable Render(int w, int h)
    {
        var mid = Mid.Data; var pr = _f.Price.Data;
        if (mid == null && pr == null) return Box("Markets", "source: Elexon MID, DISEBSP", new Lines(Mid.Error != null ? $"[red]! {Esc(Mid.Error)}[/]" : "[grey]loading...[/]"));
        var date = SettlementTime.LocalDate(DateTime.UtcNow); int periods = SettlementTime.PeriodsInDay(date);
        var providers = (mid?.Rows ?? Array.Empty<Mid>()).Select(m => m.DataProvider ?? "?").Distinct().OrderBy(x => x).ToList();
        var midBy = (mid?.Rows ?? Array.Empty<Mid>()).GroupBy(m => m.SettlementPeriod).ToDictionary(g => g.Key, g => g.ToList());
        var prBy = (pr?.Rows ?? Array.Empty<SystemPrice>()).ToDictionary(x => x.SettlementPeriod);
        int last = Math.Max(midBy.Keys.DefaultIfEmpty(0).Max(), prBy.Keys.DefaultIfEmpty(0).Max());

        bool side = w >= 170;
        int cw = side ? Math.Min(w / 2 - 4, 110) : w - 6; int ch = side ? Math.Clamp((h - 8) / 3 - 4, 3, 8) : 4;
        var ticks = Chart.PeriodTicks(date, periods, cw);
        var charts = new List<string>();
        var sell = prBy.Values.Select(x => new Chart.Pt(x.SettlementPeriod, x.SystemSellPrice)).ToList();
        var mids = midBy.Select(kv => (P: kv.Key, V: kv.Value.Where(m => m.Volume > 0).Select(m => m.Price).DefaultIfEmpty(double.NaN).Max())).Where(x => !double.IsNaN(x.V)).Select(x => new Chart.Pt(x.P, x.V)).ToList();
        var niv = prBy.Values.Select(x => new Chart.Pt(x.SettlementPeriod, x.NetImbalanceVolume)).ToList();
        charts.AddRange(Chart.Plot("System sell price", "£/MWh", sell, 1, periods + 1, cw, ch, x => Gbp(x, 0), ticks, _ => "yellow", null, null, 1, "by half-hour"));
        charts.AddRange(Chart.Plot("Market index price (highest provider with volume)", "£/MWh", mids, 1, periods + 1, cw, ch, x => Gbp(x, 0), ticks, _ => "deepskyblue1", null, null, 1, "by half-hour"));
        charts.AddRange(Chart.Plot("Net imbalance (NIV)", "MWh, below zero = system long", niv, 1, periods + 1, cw, ch, x => N0(x), ticks, v => v > 0 ? "red" : "green", null, null, 1, "by half-hour"));

        var t = NewTable(new[] { "Half-hour", "Starts" }.Concat(providers.SelectMany(pv => new[] { pv + " price", pv + " traded MWh" })).Concat(new[] { "System sell price", "System buy price", "Net imbalance (NIV) MWh" }).ToArray());
        int rows = Ui.Window(_cursor, last, h - 8, ref _offset);
        var order = Enumerable.Range(1, Math.Max(last, 1)).Reverse().ToList();
        _offset = Math.Clamp(_offset, 0, Math.Max(0, order.Count - rows));
        foreach (var p in order.Skip(_offset).Take(rows))
        {
            var cells = new List<string> { p.ToString(), Hm(SettlementTime.PeriodStartUtc(date, p)) };
            foreach (var pv in providers)
            {
                var m = midBy.TryGetValue(p, out var l) ? l.FirstOrDefault(x => x.DataProvider == pv) : null;
                cells.Add(m == null ? "-" : Gbp(m.Price, 2)); cells.Add(m == null ? "-" : N0(m.Volume));
            }
            if (prBy.TryGetValue(p, out var s)) { cells.Add(Gbp(s.SystemSellPrice, 2)); cells.Add(Gbp(s.SystemBuyPrice, 2)); cells.Add(N0(s.NetImbalanceVolume)); }
            else { cells.Add("-"); cells.Add("-"); cells.Add("-"); }
            t.AddRow(cells.Select(c => (IRenderable)new Lines(Esc(c))).ToArray());
        }
        string sub = $"{(Mid.Newest is { } mn ? $"source: Elexon MID, latest {Hms(mn)} ({Age(DateTime.UtcNow - mn)} ago)" : "source: Elexon MID")} · {(_f.Price.Newest is { } pn ? $"DISEBSP latest half-hour ends {Hms(pn)}" : "DISEBSP")} · settlement day " + date.ToString("yyyy-MM-dd") + (Mid.Error != null ? $" · ERROR {Mid.Error}" : "");
        IRenderable body;
        if (side)
        {
            var g = new Grid().AddColumn(new GridColumn().Width(cw + 4)).AddColumn();
            g.AddRow(new Lines(string.Join("\n", charts)), t);
            body = g;
        }
        else body = new Rows(new Lines(string.Join("\n", charts)), t);
        return Box("Markets: today by half-hour", sub, body, Mid.Error != null);
    }
}
