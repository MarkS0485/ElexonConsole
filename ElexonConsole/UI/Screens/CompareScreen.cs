using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record CompareDay(DateOnly Date, SystemPrice[] Price, DemandOutturn[] Demand, WindSolar[] Wind, string? Note);

/// <summary>Compare days: today overlaid on yesterday or the same weekday last week for system price, national demand
/// and wind generation, by settlement period.</summary>
public sealed class CompareScreen : IScreen
{
    readonly Feeds _f; readonly OnDemand _od = new();
    int _back = 1;

    public CompareScreen(Feeds f) => _f = f;
    public string Title => "Compare";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    /// <summary>How many days before today the reference day is (1 = yesterday, 7 = same weekday last week).</summary>
    public int Back { get => _back; set => _back = Math.Clamp(value, 1, 60); }

    static string Key(DateOnly d) => "day:" + d.ToString("yyyy-MM-dd");

    async Task<CompareDay> Load(DateOnly d)
    {
        var now = DateTime.UtcNow; var m0 = SettlementTime.MidnightUtc(d); var m1 = SettlementTime.MidnightUtc(d.AddDays(1)); var notes = new List<string>();
        async Task<T[]> Try<T>(string name, Func<Task<IReadOnlyList<Rec<T>>>> get, string dataset)
        {
            try { var rows = await get(); foreach (var r in rows) _f.Store.IsNew(dataset, r.Raw, now); return rows.Select(r => r.V).ToArray(); }
            catch (Exception e) { notes.Add(name + ": " + e.Message); return Array.Empty<T>(); }
        }
        var price = await Try("prices", () => _f.Api.SystemPricesAsync(d, null, CancellationToken.None), "DISEBSP");
        var demand = await Try("demand", () => _f.Api.DemandAsync(d, null, CancellationToken.None), "INDO_ITSDO");
        var wind = await Try("wind", () => _f.Api.WindSolarActualAsync(m0, m1.AddSeconds(-1), CancellationToken.None), "AGWS");
        _f.Store.Flush();
        if (notes.Count == 3) throw new InvalidOperationException(notes[0]);
        return new CompareDay(d, price, demand, wind.Where(x => x.PsrType != null && x.PsrType.StartsWith("Wind", StringComparison.OrdinalIgnoreCase)).ToArray(), notes.Count == 0 ? null : string.Join("; ", notes));
    }

    DateOnly Today => SettlementTime.LocalDate(DateTime.UtcNow);

    public async Task PrepareAsync(CancellationToken ct)
    {
        await _od.WaitAsync(Key(Today), _ => Load(Today));
        var r = Today.AddDays(-_back); await _od.WaitAsync(Key(r), _ => Load(r));
    }

    public void Key(ConsoleKeyInfo k)
    {
        switch (char.ToLowerInvariant(k.KeyChar))
        {
            case 'd': _back = 1; return;
            case 'w': _back = 7; return;
            case '[': case '-': _back = Math.Min(60, _back + 1); return;
            case ']': case '+': case '=': _back = Math.Max(1, _back - 1); return;
        }
        if (k.Key == ConsoleKey.LeftArrow) _back = Math.Min(60, _back + 1);
        else if (k.Key == ConsoleKey.RightArrow) _back = Math.Max(1, _back - 1);
    }

    static SortedDictionary<int, double> ByPeriod(IEnumerable<WindSolar> rows) =>
        new(rows.GroupBy(r => (r.StartTime, r.PsrType)).Select(g => g.OrderByDescending(r => r.PublishTime).First()).GroupBy(r => r.SettlementPeriod).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity)));

    public IRenderable Render(int w, int h)
    {
        var t = Today; var r = t.AddDays(-_back);
        var (td, tl, te) = _od.Get(Key(t), _ => Load(t), TimeSpan.FromMinutes(5));
        var (rd, rl, re) = _od.Get(Key(r), _ => Load(r), TimeSpan.FromHours(6));
        string label = _back == 1 ? "yesterday" : _back == 7 ? "same weekday last week" : $"{_back} days earlier";
        string head = $"today {t:ddd dd MMM} against {label} ({r:ddd dd MMM})";
        if (td == null || rd == null)
            return Box("Compare days", "source: Elexon DISEBSP, INDO, AGWS", new Lines(head + "\n" + (te ?? re) switch { { } e => $"[red]! {Esc(e)}[/]", _ => "[grey]loading...[/]" }));
        int periods = Math.Max(SettlementTime.PeriodsInDay(t), SettlementTime.PeriodsInDay(r));
        bool side = w >= 170; int cw = side ? w / 2 - 10 : w - 8; int ch = Math.Clamp((h - 16) / (side ? 2 : 3) - 3, 4, 10);
        var ticks = Chart.PeriodTicks(t, periods, cw);
        List<ChartPt> Pts<T>(IEnumerable<T> rows, Func<T, int> p, Func<T, double?> v) => rows.Select(x => (P: p(x), V: v(x))).Where(x => x.V != null).Select(x => new ChartPt(x.P, x.V!.Value)).ToList();
        var parts = new List<IRenderable>(); var sum = new List<string>();

        void Block(string title, string unit, Func<double, string> fmt, List<ChartPt> a, List<ChartPt> b, bool wholeDay)
        {
            var series = new List<OverlaySeries> { new($"today {t:dd MMM}", "green", '●', a), new($"{r:ddd dd MMM}", "cyan", '○', b) };
            parts.Add(new Lines(string.Join("\n", Overlay.Plot(title, unit, series, 1, periods + 1, cw, ch, fmt, ticks, 1, null, null, null))));
            var bd = b.ToDictionary(p => (int)p.X, p => p.V); var common = a.Where(p => bd.ContainsKey((int)p.X)).ToList();
            if (common.Count == 0) { sum.Add($"{title}: no half-hours in common yet"); return; }
            double ta = common.Average(p => p.V), tb = common.Select(p => bd[(int)p.X]).Average(); double diff = ta - tb;
            sum.Add($"[bold]{Esc(title)}[/]");
            sum.Add($"  over the {common.Count} half-hours published today: average {fmt(ta)} against {fmt(tb)} ({(diff >= 0 ? "+" : "")}{fmt(diff)}{(tb != 0 ? $", {100 * diff / Math.Abs(tb):+0.0;-0.0}%" : "")})");
            sum.Add($"  peak today {fmt(a.Max(p => p.V))} at half-hour {(int)a.MaxBy(p => p.V).X}; {Esc(label)} peak {fmt(b.Count == 0 ? 0 : b.Max(p => p.V))}");
        }
        Block("System sell price", "£/MWh", x => Gbp(x, 2), Pts(td.Price, x => x.SettlementPeriod, x => x.SystemSellPrice), Pts(rd.Price, x => x.SettlementPeriod, x => x.SystemSellPrice), false);
        Block("National demand (INDO)", "MW", x => N0(x), Pts(td.Demand, x => x.SettlementPeriod, x => x.InitialDemandOutturn), Pts(rd.Demand, x => x.SettlementPeriod, x => x.InitialDemandOutturn), false);
        Block("Wind generation (B1630, onshore + offshore)", "MW", x => N0(x), ByPeriod(td.Wind).Select(kv => new ChartPt(kv.Key, kv.Value)).ToList(), ByPeriod(rd.Wind).Select(kv => new ChartPt(kv.Key, kv.Value)).ToList(), false);
        IRenderable body;
        var summary = new Lines(string.Join("\n", sum) + "\n[grey]Half-hours are matched by settlement period number, so on a clock-change day the two lines are offset by an hour. Wind actuals (B1630) are published a few hours late.[/]");
        if (side)
        {
            var g = new Grid().AddColumn().AddColumn();
            g.AddRow(parts[0], parts[1]); g.AddRow(parts[2], summary); body = g;
        }
        else body = new Rows(parts[0], parts[1], parts[2], summary);
        string sub = $"{head} · source: Elexon DISEBSP, INDO and AGWS · d = yesterday, w = last week, left/right or [ ] = a day further back or closer" + (te != null ? $" · ERROR {te}" : "") + (re != null ? $" · ERROR {re}" : "") + (td.Note != null || rd.Note != null ? " · PARTIAL: " + td.Note + rd.Note : "");
        return Box("Compare days", sub, body, te != null || re != null);
    }
}
