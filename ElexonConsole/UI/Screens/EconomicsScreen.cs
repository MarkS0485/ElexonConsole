using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record CashData(DateOnly Date, IReadOnlyDictionary<int, (Cashflow[] Offers, Cashflow[] Bids)> Periods, Disbsad[] Dis, Netbsad[] Net, Mid[] Mid);

/// <summary>Screen 8: Elexon's published money values turned into £ per household meter. Published £ figures plus plain
/// arithmetic only; the meter count is an assumption set with --meters.</summary>
public sealed class EconomicsScreen : IScreen
{
    readonly Feeds _f; readonly double _meters;
    public Feed<CashData> Cash { get; }
    CashData? _modelFor; Model? _model; int _modelKey;

    sealed record Item(string Label, string Source, double Total, int Periods);
    sealed record Model(List<Item> Items, List<Chart.Pt> NetBm, List<Chart.Pt> CumPerMeter, List<Chart.Pt> PerMwh,
        List<(string Unit, string Name, string Fuel, double Cash)> Units, List<(string Unit, int Period, double Cash)> Singles, int Cur, double DemandMwh);

    public EconomicsScreen(Feeds f, double meters)
    {
        _f = f; _meters = meters;
        var fetchedAt = new Dictionary<int, DateTime>(); var snap = new Dictionary<int, (Cashflow[], Cashflow[])>(); DateOnly day = default; Feed<CashData> self = null!;
        self = Cash = new Feed<CashData>(async ct =>
        {
            var now = DateTime.UtcNow; var (d, cur) = SettlementTime.At(now); var midnight = SettlementTime.MidnightUtc(d);
            if (d != day) { fetchedAt.Clear(); snap.Clear(); day = d; }
            var todo = new List<int>();
            for (int p = 1; p <= cur; p++)
            {
                var end = SettlementTime.PeriodStartUtc(d, p).AddMinutes(30);
                bool fin = fetchedAt.TryGetValue(p, out var at) && at >= end.AddMinutes(30);
                if (!fin && (!fetchedAt.ContainsKey(p) || end > now.AddHours(-3))) todo.Add(p);
            }
            using var gate = new SemaphoreSlim(4); int added = 0;
            var tasks = todo.Select(async p =>
            {
                await gate.WaitAsync(ct);
                try { return (p, o: await f.Api.CashflowsAsync(d, p, true, ct), b: await f.Api.CashflowsAsync(d, p, false, ct)); }
                finally { gate.Release(); }
            }).ToList();
            foreach (var (p, o, b) in await Task.WhenAll(tasks))
            {
                // rows with a zero cashflow are not written to the capture (keeps it small); they add nothing to any sum
                foreach (var r in o.Concat(b)) if (r.V.TotalCashflow != 0 && f.Store.IsNew("CASHFLOW", r.Raw, now)) added++;
                snap[p] = (o.Select(r => r.V).Where(v => v.TotalCashflow != 0).ToArray(), b.Select(r => r.V).Where(v => v.TotalCashflow != 0).ToArray());
                fetchedAt[p] = now;
            }
            var dis = await f.Api.DisbsadAsync(midnight, now, ct);
            var net = await f.Api.NetbsadAsync(midnight, now, ct);
            var mid = await f.Api.MarketIndexAsync(midnight, now.AddMinutes(30), ct);
            foreach (var r in dis) f.Store.IsNew("DISBSAD", r.Raw, now);
            foreach (var r in net) f.Store.IsNew("NETBSAD", r.Raw, now);
            foreach (var r in mid) f.Store.IsNew("MID", r.Raw, now);
            f.Store.Flush();
            if (added > 0) self.LastNewAt = now;
            self.Newest = snap.Count == 0 ? null : SettlementTime.PeriodStartUtc(d, snap.Keys.Max());
            return (new CashData(d, new Dictionary<int, (Cashflow[], Cashflow[])>(snap), dis.Select(r => r.V).ToArray(), net.Select(r => r.V).ToArray(), mid.Select(r => r.V).ToArray()), self.Newest);
        }) { Name = "Costs", Source = "indicative cashflows, DISBSAD, NETBSAD, MID", Every = TimeSpan.FromSeconds(120) };
    }

    public string Title => "Per meter";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => new Feed[] { Cash };
    public void Key(ConsoleKeyInfo k) { }
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    // ---- arithmetic on published values -----------------------------------------------------------------------
    Model Build(CashData c)
    {
        var date = c.Date; int cur = SettlementTime.At(DateTime.UtcNow).Period;
        bool Wind(string? u) => u != null && _f.BmuById.TryGetValue(u, out var b) && b.FuelType == "WIND";
        var offers = new double[cur + 2]; var bids = new double[cur + 2]; var windBid = new double[cur + 2]; var has = new bool[cur + 2];
        var perUnit = new Dictionary<string, double>(); var singles = new List<(string, int, double)>();
        foreach (var (p, (o, b)) in c.Periods)
        {
            if (p > cur) continue; has[p] = true;
            foreach (var r in o) { offers[p] += r.TotalCashflow; perUnit[r.BmUnit ?? ""] = perUnit.GetValueOrDefault(r.BmUnit ?? "") + r.TotalCashflow; singles.Add((r.BmUnit ?? "", p, r.TotalCashflow)); }
            foreach (var r in b) { bids[p] += r.TotalCashflow; if (Wind(r.BmUnit)) windBid[p] += r.TotalCashflow; perUnit[r.BmUnit ?? ""] = perUnit.GetValueOrDefault(r.BmUnit ?? "") + r.TotalCashflow; singles.Add((r.BmUnit ?? "", p, r.TotalCashflow)); }
        }
        var dis = new double[cur + 2]; var hasDis = new bool[cur + 2];
        foreach (var r in c.Dis) if (r.SettlementPeriod <= cur) { dis[r.SettlementPeriod] += r.Cost; hasDis[r.SettlementPeriod] = true; }
        var nbs = new double[cur + 2]; var hasNet = new bool[cur + 2];
        foreach (var r in c.Net) if (r.SettlementPeriod <= cur) { nbs[r.SettlementPeriod] = r.NetBuyPriceCostAdjustmentEnergy + r.NetSellPriceCostAdjustmentEnergy; hasNet[r.SettlementPeriod] = true; }
        var prices = (_f.Price.Data?.Rows ?? Array.Empty<SystemPrice>()).ToDictionary(x => x.SettlementPeriod);
        var demand = (_f.Demand.Data?.Rows ?? Array.Empty<DemandOutturn>()).Where(x => x.InitialDemandOutturn != null).ToDictionary(x => x.SettlementPeriod, x => x.InitialDemandOutturn!.Value);
        double Total(double[] a, bool[] h) { double s = 0; for (int p = 1; p <= cur; p++) if (h[p]) s += a[p]; return s; }
        int Count(bool[] h) => h.Skip(1).Take(cur).Count(x => x);

        var niv = new double[cur + 2]; var hasNiv = new bool[cur + 2];
        foreach (var (p, x) in prices) if (p <= cur) { niv[p] = x.NetImbalanceVolume * x.SystemSellPrice; hasNiv[p] = true; }
        var wh = new double[cur + 2]; var hasWh = new bool[cur + 2];
        foreach (var g in c.Mid.GroupBy(m => m.SettlementPeriod))
        {
            if (g.Key > cur || !demand.TryGetValue(g.Key, out var mw)) continue;
            var best = g.Where(m => m.Volume > 0).OrderByDescending(m => m.Volume).FirstOrDefault(); if (best == null) continue;
            wh[g.Key] = best.Price * mw * 0.5; hasWh[g.Key] = true;
        }
        var net = new double[cur + 2]; var hasNet2 = new bool[cur + 2];
        for (int p = 1; p <= cur; p++) { net[p] = offers[p] + bids[p]; hasNet2[p] = has[p]; }
        var items = new List<Item>
        {
            new("Accepted offers (cashflow)", "indicative cashflows", Total(offers, has), Count(has)),
            new("Accepted bids (cashflow)", "indicative cashflows", Total(bids, has), Count(has)),
            new("Net accepted actions (offers + bids)", "indicative cashflows", Total(net, hasNet2), Count(hasNet2)),
            new("  of which wind farms' bids", "cashflows, wind from Elexon unit list", Total(windBid, has), Count(has)),
            new("Other balancing adjustments", "DISBSAD cost", Total(dis, hasDis), Count(hasDis)),
            new("Price adjustments (cost)", "NETBSAD", Total(nbs, hasNet), Count(hasNet)),
            new("Net imbalance x system sell price", "system prices (arithmetic)", Total(niv, hasNiv), Count(hasNiv)),
            new("Demand x market index price", "MID x INDO x 0.5 h (arithmetic)", Total(wh, hasWh), Count(hasWh)),
        };
        var netBm = new List<Chart.Pt>(); var cum = new List<Chart.Pt>(); var perMwh = new List<Chart.Pt>(); double run = 0; double dMwh = 0;
        for (int p = 1; p <= cur; p++)
        {
            if (demand.TryGetValue(p, out var dm)) dMwh += dm * 0.5;
            if (!has[p]) continue;
            netBm.Add(new Chart.Pt(p, net[p]));
            run += net[p] + (hasDis[p] ? dis[p] : 0);
            cum.Add(new Chart.Pt(p, run / _meters));
            if (demand.TryGetValue(p, out var dem) && dem > 0) perMwh.Add(new Chart.Pt(p, (net[p] + (hasDis[p] ? dis[p] : 0)) / (dem * 0.5)));
        }
        string Name(string u) => _f.BmuById.TryGetValue(u, out var b) ? (b.NationalGridBmUnit ?? u) : u;
        string Nm(string u) => _f.BmuById.TryGetValue(u, out var b) ? (b.BmUnitName ?? "") : "";
        string Fu(string u) => _f.BmuById.TryGetValue(u, out var b) ? (b.FuelType ?? "-") : "-";
        var units = perUnit.Select(kv => (Name(kv.Key), Nm(kv.Key), Fu(kv.Key), kv.Value)).ToList();
        return new Model(items, netBm, cum, perMwh, units, singles.Select(s => (Name(s.Item1), s.Item2, s.Item3)).ToList(), cur, dMwh);
    }

    public IRenderable Render(int w, int h)
    {
        var c = Cash.Data;
        string meters = $"assumes {_meters / 1e6:0.0}m domestic meters (configurable with --meters)";
        if (c == null) return Box("Per meter", $"{meters} · source: Elexon indicative cashflows", new Lines(Cash.Error != null ? $"[red]! {Esc(Cash.Error)}[/]" : "[grey]loading the half-hourly cashflows (about 100 Elexon calls the first time)...[/]"), Cash.Error != null);
        int key = (_f.Price.Data?.Rows.Length ?? 0) * 1000 + (_f.Demand.Data?.Rows.Length ?? 0);
        if (!ReferenceEquals(c, _modelFor) || key != _modelKey) { _model = Build(c); _modelFor = c; _modelKey = key; }
        var m = _model!;
        string PerM(double x) => Gbp(x / _meters, Math.Abs(x / _meters) < 1 ? 4 : 2);
        var t = NewTable("Item", "Source", "Total today", "Per meter today", "Per meter, per half-hour", "Per meter: a day", "a month (30 days)", "a year (365 days)");
        int n = SettlementTime.PeriodsInDay(c.Date);
        foreach (var it in m.Items)
        {
            double perP = it.Periods > 0 ? it.Total / it.Periods : 0;
            t.AddRow(new Lines(Esc(it.Label)), new Lines($"[grey]{Esc(it.Source)}[/]"), new Lines(GbpCompact(it.Total)), new Lines(PerM(it.Total)), new Lines(PerM(perP)),
                new Lines(PerM(perP * n)), new Lines(PerM(perP * n * 30)), new Lines(PerM(perP * n * 365)));
        }
        int cw = Math.Min(w / 2 - 6, 110); int rows = Math.Clamp((h - 22) / 3 - 3, 3, 8);
        var ticks = Chart.PeriodTicks(c.Date, n, cw);
        var charts = new List<string>();
        charts.AddRange(Chart.Plot("Net accepted-action cashflow in each half-hour", "£ (offers + bids, signs as published)", m.NetBm, 1, n + 1, cw, rows, x => GbpCompact(x), ticks, v => v >= 0 ? "orange1" : "deepskyblue1", null, null, 1));
        charts.AddRange(Chart.Plot("Running total per meter (net actions + other adjustments)", "£ per meter", m.CumPerMeter, 1, n + 1, cw, rows, x => Gbp(x, 4), ticks, _ => "yellow", null, null, 1));
        charts.AddRange(Chart.Plot("Balancing cost per MWh of demand", "£/MWh (net actions + other adjustments ÷ demand)", m.PerMwh, 1, n + 1, cw, rows, x => Gbp(x, 2), ticks, _ => "green", null, null, 1));

        var units = m.Units.OrderByDescending(u => u.Cash).ToList();
        var recv = NewTable("Unit", "Name", "Fuel", "Net cashflow today");
        foreach (var u in units.Where(u => u.Cash > 0).Take(8)) recv.AddRow(new Lines(Esc(u.Unit)), new Lines(Esc(Trunc(u.Name, 24))), new Lines(Esc(u.Fuel)), new Lines(Gbp(u.Cash, 0)));
        var payers = NewTable("Unit", "Name", "Fuel", "Net cashflow today");
        foreach (var u in units.AsEnumerable().Reverse().Where(u => u.Cash < 0).Take(8)) payers.AddRow(new Lines(Esc(u.Unit)), new Lines(Esc(Trunc(u.Name, 24))), new Lines(Esc(u.Fuel)), new Lines(Gbp(u.Cash, 0)));
        var big = NewTable("Unit", "Half-hour", "Cashflow");
        foreach (var s in m.Singles.OrderByDescending(s => Math.Abs(s.Cash)).Take(8)) big.AddRow(new Lines(Esc(s.Unit)), new Lines($"{s.Period} ({Hm(SettlementTime.PeriodStartUtc(c.Date, s.Period))})"), new Lines(Gbp(s.Cash, 0)));
        IRenderable right = new Rows(new Lines("[bold]Largest net positive cashflows by unit today[/] [grey](sign as published)[/]"), recv,
            new Lines("[bold]Largest net negative cashflows by unit today[/] [grey](sign as published)[/]"), payers,
            new Lines("[bold]Largest single cashflows today[/] [grey](unit and half-hour, both signs)[/]"), big);
        var grid = new Grid().AddColumn(new GridColumn().Width(cw + 4)).AddColumn();
        grid.AddRow(new Lines(string.Join("\n", charts)), right);
        var notes = new Lines("[grey]Projections are simple: today's average per half-hour x the half-hours in a day, x 30 for a month, x 365 for a year. They are not forecasts.\n" +
                              "Cashflows are Elexon's indicative settlement cashflows; the sign is as published. Wind = fuel type in Elexon's unit list. Not published, so not shown: imbalance cashflow, constraint cost.[/]");
        string sub = $"{meters} · {Ui.AsOf(Cash)} · other inputs: system prices, MID, INDO";
        return Box("Cost per household meter (Elexon published values, simple arithmetic)", sub, new Rows(t, grid, notes), Cash.Error != null);
    }
}
