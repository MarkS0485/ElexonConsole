using System.Text.Json;
using ElexonConsole.Data;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record DayData(DateOnly Date, SystemPrice[] Prices, Disbsad[] Dis, Netbsad[] Net,
    IReadOnlyDictionary<int, (Boav[] Offers, Boav[] Bids)> Vol, Boalf[] Acc, IReadOnlyDictionary<string, string> Sources, DateTime LoadedUtc);

/// <summary>Screen 4: per-period settlement table for a day, drill into a period's acceptances.
/// A past day is read from the local capture when it is complete there, otherwise from Elexon (and captured).</summary>
public sealed class SettlementScreen : IScreen
{
    readonly Feeds _f; readonly OnDemand _od = new();
    DateOnly _date = SettlementTime.LocalDate(DateTime.UtcNow);
    int _cursor, _offset; int? _drill;

    public SettlementScreen(Feeds f) => _f = f;
    public string Title => "Settlement";
    public bool Capturing => false;
    public bool InDetail => _drill != null;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public DateOnly Date { get => _date; set => _date = value; }
    public int? Drill { get => _drill; set => _drill = value; }

    public Task PrepareAsync(CancellationToken ct) => _od.WaitAsync($"day:{_date}", c => LoadDay(_date));

    public void Key(ConsoleKeyInfo k)
    {
        var today = SettlementTime.LocalDate(DateTime.UtcNow);
        if (_drill != null) { if (k.Key is ConsoleKey.Escape or ConsoleKey.Backspace) _drill = null; return; }
        switch (k.KeyChar)
        {
            case '[': _date = _date.AddDays(-1); _cursor = _offset = 0; return;
            case ']': if (_date < today) { _date = _date.AddDays(1); _cursor = _offset = 0; } return;
        }
        if (k.Key == ConsoleKey.Enter) { _drill = _cursor + 1; return; }
        Ui.Nav(k, ref _cursor, SettlementTime.PeriodsInDay(_date), 20);
    }

    // ---- loading (local capture first, Elexon second) ---------------------------------------------------------
    static T[] Parse<T>(IEnumerable<string> raws) => raws.Select(r => JsonSerializer.Deserialize<T>(r, ElexonApi.Opts)!).ToArray();

    async Task<(T[] Rows, string Src)> Dataset<T>(string ds, DateOnly d, bool today, Func<IdxEntry?, bool> complete,
        Func<Task<IReadOnlyList<Rec<T>>>> fetch, Func<T, string?> settlementDate, bool markFull = true)
    {
        var store = _f.Store;
        if (!today && complete(store.Coverage(d, ds)))
        {
            var local = Parse<T>(store.ReadCaptured(ds, d));   // an index entry whose capture file was deleted yields nothing: then ask Elexon
            if (local.Length > 0) return (local, "local capture");
        }
        var recs = await fetch(); var now = DateTime.UtcNow;
        foreach (var r in recs) store.IsNew(ds, r.Raw, now);
        if (!today && markFull) store.MarkFull(ds, d);
        store.Flush();
        string key = d.ToString("yyyy-MM-dd");
        return (recs.Select(r => r.V).Where(v => settlementDate(v) == null || settlementDate(v) == key).ToArray(), "Elexon");
    }

    async Task<DayData> LoadDay(DateOnly d)
    {
        var now = DateTime.UtcNow; bool today = SettlementTime.LocalDate(now) == d; int n = SettlementTime.PeriodsInDay(d);
        var from = SettlementTime.MidnightUtc(d); var to = SettlementTime.MidnightUtc(d.AddDays(1)); var dayEnd = to.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        bool Full(IdxEntry? e) => e is { Full: true } && string.CompareOrdinal(e.LastFetchedUtc, dayEnd) >= 0;
        var src = new Dictionary<string, string>();

        SystemPrice[] prices;
        if (today) { prices = _f.Price.Data?.Rows ?? Array.Empty<SystemPrice>(); src["DISEBSP"] = "live feed"; }
        else { var r = await Dataset<SystemPrice>("DISEBSP", d, false, e => e != null && e.Periods.Count >= n, () => _f.Api.SystemPricesAsync(d, null, CancellationToken.None), _ => null, markFull: false); prices = r.Rows; src["DISEBSP"] = r.Src; }

        var dis = await Dataset<Disbsad>("DISBSAD", d, today, Full, () => _f.Api.DisbsadAsync(from, today ? now : to.AddMinutes(-1), CancellationToken.None), x => x.SettlementDate);
        var net = await Dataset<Netbsad>("NETBSAD", d, today, Full, () => _f.Api.NetbsadAsync(from, today ? now : to.AddMinutes(-1), CancellationToken.None), x => x.SettlementDate);
        src["DISBSAD"] = today ? "Elexon (live)" : dis.Src; src["NETBSAD"] = today ? "Elexon (live)" : net.Src;

        Dictionary<int, (Boav[], Boav[])> vol = new();
        if (today) { foreach (var (p, (o, b)) in _f.BoavToday) vol[p] = (o.ToArray(), b.ToArray()); src["BOAV"] = "live feed"; }
        else if (Full(_f.Store.Coverage(d, "BOAV")) && LocalBoav(d, vol)) src["BOAV"] = "local capture";
        else
        {
            using var gate = new SemaphoreSlim(4);
            var tasks = Enumerable.Range(1, n).Select(async p =>
            {
                await gate.WaitAsync();
                try { return (p, o: await _f.Api.AcceptanceVolumesAsync(d, p, true, CancellationToken.None), b: await _f.Api.AcceptanceVolumesAsync(d, p, false, CancellationToken.None)); }
                finally { gate.Release(); }
            }).ToList();
            foreach (var (p, o, b) in await Task.WhenAll(tasks))
            {
                foreach (var r in o.Concat(b)) _f.Store.IsNew("BOAV", r.Raw, now);
                vol[p] = (o.Select(r => r.V).ToArray(), b.Select(r => r.V).ToArray());
            }
            _f.Store.MarkFull("BOAV", d); _f.Store.Flush(); src["BOAV"] = "Elexon";
        }

        Boalf[] acc;
        if (today) { acc = _f.AccRows.Where(r => r.SettlementDate == null || r.SettlementDate == d.ToString("yyyy-MM-dd")).ToArray(); src["BOALF"] = "live feed"; }
        else { var r = await Dataset<Boalf>("BOALF", d, false, Full, () => _f.Api.AcceptancesAsync(from, to, CancellationToken.None), x => x.SettlementDate); acc = r.Rows; src["BOALF"] = r.Src; }
        return new DayData(d, prices, dis.Rows, net.Rows, vol, acc, src, now);
    }

    static string Plain(string ds) => ds switch { "DISEBSP" => "prices", "DISBSAD" => "other adjustments", "NETBSAD" => "price adjustments", "BOAV" => "settled volume", "BOALF" => "actions accepted", _ => ds };

    bool LocalBoav(DateOnly d, Dictionary<int, (Boav[], Boav[])> vol)
    {
        foreach (var g in Parse<Boav>(_f.Store.ReadCaptured("BOAV", d)).GroupBy(x => x.SettlementPeriod))
            vol[g.Key] = (g.Where(x => x.TotalVolumeAccepted > 0).ToArray(), g.Where(x => x.TotalVolumeAccepted < 0).ToArray());
        return vol.Count > 0;
    }

    // ---- render -------------------------------------------------------------------------------------------------
    public IRenderable Render(int w, int h)
    {
        bool today = SettlementTime.LocalDate(DateTime.UtcNow) == _date;
        var (day, loading, err) = _od.Get($"day:{_date}", _ => LoadDay(_date), today ? TimeSpan.FromSeconds(60) : null);
        if (day == null) return Box("Settlement", $"settlement day {_date:yyyy-MM-dd}", new Lines(err != null ? $"[red]! {Esc(err)}[/]  [grey]([[ previous day, ]] next day)[/]" : "[grey]loading the day (past days are read from the local capture first; otherwise about 100 Elexon calls)...[/]"), err != null);
        string sub = $"settlement day {_date:yyyy-MM-dd} · loaded {Hms(day.LoadedUtc)} · sources: " + string.Join(", ", day.Sources.Select(kv => $"{Plain(kv.Key)} {kv.Value}")) + " · [ prev day, ] next day, Enter = open a half-hour · Adjustments = other balancing adjustments (count, cost, volume); Buy/Sell adj. = price adjustments; SO = system-operator action" + (err != null ? $" · ERROR {err}" : "");
        return _drill is { } dp ? Box($"Half-hour {dp}: balancing actions accepted", sub, DrillBody(day, dp, h), err != null) : Box("Settlement by half-hour", sub, TableBody(day, w, h), err != null);
    }

    IRenderable TableBody(DayData d, int w, int h)
    {
        int n = SettlementTime.PeriodsInDay(d.Date);
        var accBy = d.Acc.Where(r => r.SettlementPeriodFrom > 0).GroupBy(r => r.SettlementPeriodFrom).ToDictionary(g => g.Key, g => (all: g.Select(r => (r.Unit, r.AcceptanceNumber)).Distinct().Count(), so: g.Where(r => r.SoFlag).Select(r => (r.Unit, r.AcceptanceNumber)).Distinct().Count()));
        var t = NewTable("Half-hour", "Starts", "System sell price", "System buy price", "Net imbalance MWh", "Offers settled MWh", "Bids settled MWh", "Adjustments", "Adjustments £", "Adjustments MWh", "Buy adj. MWh", "Sell adj. MWh", "Actions accepted", "of which SO");
        int rows = Ui.Window(_cursor, n, h - 8, ref _offset);
        for (int p = _offset + 1; p <= Math.Min(n, _offset + rows); p++)
        {
            bool cur = p - 1 == _cursor;
            string c(string s) => cur ? $"[black on yellow]{Esc(s)}[/]" : Esc(s);
            var pr = d.Prices.FirstOrDefault(x => x.SettlementPeriod == p);
            d.Vol.TryGetValue(p, out var v);
            var ds = d.Dis.Where(x => x.SettlementPeriod == p).ToList(); var nb = d.Net.FirstOrDefault(x => x.SettlementPeriod == p);
            accBy.TryGetValue(p, out var ac);
            string o = v.Offers == null ? "-" : N0(v.Offers.Sum(x => Math.Max(0, x.TotalVolumeAccepted))), b = v.Bids == null ? "-" : N0(v.Bids.Sum(x => Math.Max(0, -x.TotalVolumeAccepted)));
            t.AddRow(new Lines(c(p.ToString())), new Lines(c(Hm(SettlementTime.PeriodStartUtc(d.Date, p)))),
                new Lines(c(pr == null ? "-" : Gbp(pr.SystemSellPrice, 2))), new Lines(c(pr == null ? "-" : Gbp(pr.SystemBuyPrice, 2))), new Lines(c(pr == null ? "-" : N0(pr.NetImbalanceVolume))),
                new Lines(c(o)), new Lines(c(b)),
                new Lines(c(ds.Count == 0 ? "-" : ds.Count.ToString())), new Lines(c(ds.Count == 0 ? "-" : GbpCompact(ds.Sum(x => x.Cost)))), new Lines(c(ds.Count == 0 ? "-" : N0(ds.Sum(x => x.Volume)))),
                new Lines(c(nb == null ? "-" : N0(nb.NetBuyPriceVolumeAdjustmentEnergy + nb.NetBuyPriceVolumeAdjustmentSystem))), new Lines(c(nb == null ? "-" : N0(nb.NetSellPriceVolumeAdjustmentEnergy + nb.NetSellPriceVolumeAdjustmentSystem))),
                new Lines(c(ac.all == 0 ? "-" : ac.all.ToString())), new Lines(c(ac.so == 0 ? "-" : ac.so.ToString())));
        }
        return t;
    }

    IRenderable DrillBody(DayData d, int p, int h)
    {
        var rows = d.Acc.Where(r => r.SettlementPeriodFrom == p).GroupBy(r => (r.Unit, r.AcceptanceNumber)).Select(g => g.OrderBy(r => r.TimeFrom).ToList()).OrderByDescending(g => g[0].AcceptanceTime).ToList();
        var net = new Dictionary<(string, long), double>();
        if (d.Vol.TryGetValue(p, out var v))
            foreach (var x in v.Offers.Concat(v.Bids)) net[(x.BmUnit ?? "", x.AcceptanceId)] = net.GetValueOrDefault((x.BmUnit ?? "", x.AcceptanceId)) + x.TotalVolumeAccepted;
        var t = NewTable("Accepted at", "Unit", "Fuel (Elexon list)", "Output level MW (from > to)", "Level change", "Direction", "Settled MWh this half-hour", "System operator");
        foreach (var g in rows.Take(Math.Max(5, h - 8)))
        {
            double f0 = g[0].LevelFrom, t0 = g[^1].LevelTo; bool has = net.TryGetValue((g[0].Unit, g[0].AcceptanceNumber), out var nv);
            string dir = has && Math.Abs(nv) > 1e-6 ? (nv > 0 ? "[green]▲ offer (more power)[/]" : "[red]▼ bid (less power)[/]") : "[grey]· no settled volume[/]";
            string fuel = _f.BmuById.TryGetValue(g[0].Unit, out var bm) ? bm.FuelType ?? "-" : "-";
            t.AddRow(SettlementTime.ToLocal(g[0].AcceptanceTime).ToString("dd HH:mm:ss"), Esc(g[0].NationalGridBmUnit ?? g[0].Unit), Esc(fuel), $"{N0(f0)} > {N0(t0)}", $"{t0 - f0:+#,0;-#,0;0}", dir, has ? F(nv, 1) : "-", g.Any(r => r.SoFlag) ? "[magenta]yes[/]" : "-");
        }
        return new Rows(new Lines($"[bold]{rows.Count}[/] actions accepted that start in half-hour {p} (newest first). [grey]Esc = back[/]"), t);
    }
}
