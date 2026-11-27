using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record AssetNow(IReadOnlyDictionary<string, Physical> Pn, IReadOnlyDictionary<string, Notification> Mels,
    IReadOnlyDictionary<string, Notification> Mils, int Period, DateTime PnAsOf, DateTime? NotifAsOf);

public sealed record UnitDetail(Physical[] Pn, Bod[] Bod, Notification[] Mels, Notification[] Mils, DateTime FetchedUtc, Cashflow[] Offers, Cashflow[] Bids, string? CashNote);

/// <summary>Screen 2: generation BM units from Elexon reference data, with current PN/MEL/MIL; Enter opens a unit.</summary>
public sealed class AssetsScreen : IScreen
{
    readonly Feeds _f; readonly OnDemand _od = new();
    public Feed<AssetNow> Assets { get; }
    int _cursor, _offset, _fuelIx; string _search = ""; string? _typing; string? _detail; bool _typingOpen;
    Boalf[]? _accRef; Dictionary<string, int> _accCount = new();
    string[] _fuels = Array.Empty<string>();

    public AssetsScreen(Feeds f)
    {
        _f = f;
        DateTime notifAt = DateTime.MinValue; var mels = new Dictionary<string, Notification>(); var mils = new Dictionary<string, Notification>();
        Feed<AssetNow> self = null!;
        self = Assets = new Feed<AssetNow>(async ct =>
        {
            var now = DateTime.UtcNow; var (d, p) = SettlementTime.At(now);
            var pnRows = await f.Api.PnAllAsync(d, p, ct);
            var pn = new Dictionary<string, Physical>();
            foreach (var r in pnRows.Select(r => r.V).Where(v => v.BmUnit != null))
            {
                bool cover = r.TimeFrom <= now && now < r.TimeTo;
                if (!pn.TryGetValue(r.BmUnit!, out var old)) pn[r.BmUnit!] = r;
                else if (cover || (!(old.TimeFrom <= now && now < old.TimeTo) && r.TimeFrom > old.TimeFrom)) pn[r.BmUnit!] = r;
            }
            if ((now - notifAt).TotalMinutes > 5)
            {
                mels = Pick(await f.Api.NotificationsAsync(true, now.AddMinutes(-30), now.AddMinutes(29), ct), now);
                mils = Pick(await f.Api.NotificationsAsync(false, now.AddMinutes(-30), now.AddMinutes(29), ct), now);
                notifAt = now;
            }
            self.Newest = pn.Count == 0 ? null : pn.Values.Max(v => v.TimeFrom);
            self.LastNewAt = now;
            return (new AssetNow(pn, mels, mils, p, now, notifAt), (DateTime?)now);
        }) { Name = "Planned output", Source = "PN / MELS / MILS", Every = TimeSpan.FromSeconds(60) };
    }

    static Dictionary<string, Notification> Pick(IReadOnlyList<Rec<Notification>> rows, DateTime now)
    {
        var res = new Dictionary<string, Notification>();
        foreach (var n in rows.Select(r => r.V).Where(v => v.BmUnit != null && v.TimeFrom <= now && now < v.TimeTo))
            if (!res.TryGetValue(n.BmUnit!, out var o) || (n.NotificationTime, n.NotificationSequence).CompareTo((o.NotificationTime, o.NotificationSequence)) > 0) res[n.BmUnit!] = n;
        return res;
    }

    public string Title => "Generators";
    public bool Capturing => _typing != null;
    public bool InDetail => _detail != null;
    public IEnumerable<Feed> Feeds => new Feed[] { Assets };

    public Task PrepareAsync(CancellationToken ct) => DetailUnitForOnce is { } u ? _od.WaitAsync($"det:{u}", c => LoadDetail(u)) : Task.CompletedTask;
    public string? DetailUnitForOnce { get; set; }
    public void OpenUnit(string unit) { _detail = unit; _typing = null; }
    public void OpenForOnce(string unit) { _detail = unit; DetailUnitForOnce = unit; }

    // ---- data ---------------------------------------------------------------------------------------------------
    IEnumerable<Bmu> Units() => _f.RefBmus.Where(b => b.ElexonBmUnit != null && b.ProductionOrConsumptionFlag == "P");

    void RefreshAcc()
    {
        var rows = _f.AccRows as Boalf[];
        if (rows == null || ReferenceEquals(rows, _accRef)) return;
        _accRef = rows;
        var mid = SettlementTime.MidnightUtc(SettlementTime.LocalDate(DateTime.UtcNow));
        _accCount = rows.Where(r => r.AcceptanceTime >= mid).Select(r => (r.Unit, r.AcceptanceNumber)).Distinct().GroupBy(x => x.Unit).ToDictionary(g => g.Key, g => g.Count());
    }

    List<Bmu> Filtered()
    {
        RefreshAcc();
        _fuels = new[] { "ALL" }.Concat(Units().Select(b => b.FuelType ?? "(none)").Distinct().OrderBy(x => x)).ToArray();
        _fuelIx = Math.Clamp(_fuelIx, 0, _fuels.Length - 1);
        string fuel = _fuels[_fuelIx];
        var q = Units().Where(b => fuel == "ALL" || (b.FuelType ?? "(none)") == fuel);
        if (_search.Length > 0)
            q = q.Where(b => new[] { b.ElexonBmUnit, b.NationalGridBmUnit, b.BmUnitName, b.LeadPartyName }.Any(s => s != null && s.Contains(_search, StringComparison.OrdinalIgnoreCase)));
        return q.OrderByDescending(b => _accCount.GetValueOrDefault(b.ElexonBmUnit!)).ThenBy(b => b.ElexonBmUnit).ToList();
    }

    // ---- keys ---------------------------------------------------------------------------------------------------
    public void Key(ConsoleKeyInfo k)
    {
        if (_typing != null)
        {
            if (k.Key == ConsoleKey.Enter && _typingOpen) { var id = _typing.Trim(); _typing = null; _typingOpen = false; if (id.Length > 0) _detail = _f.RefBmus.FirstOrDefault(b => string.Equals(b.ElexonBmUnit, id, StringComparison.OrdinalIgnoreCase) || string.Equals(b.NationalGridBmUnit, id, StringComparison.OrdinalIgnoreCase))?.ElexonBmUnit ?? id; }
            else if (k.Key == ConsoleKey.Enter) { _search = _typing; _typing = null; _cursor = 0; _offset = 0; }
            else if (k.Key == ConsoleKey.Escape) { _typing = null; _typingOpen = false; }
            else if (k.Key == ConsoleKey.Backspace && _typing.Length > 0) _typing = _typing[..^1];
            else if (!char.IsControl(k.KeyChar) && _typing.Length < 40) _typing += k.KeyChar;
            return;
        }
        if (_detail != null) { if (k.Key is ConsoleKey.Escape or ConsoleKey.Backspace) _detail = null; return; }
        var list = Filtered();
        switch (char.ToLowerInvariant(k.KeyChar))
        {
            case 'f': _fuelIx = (_fuelIx + 1) % _fuels.Length; _cursor = _offset = 0; return;
            case '/': _typing = ""; return;
            case 'u': _typing = ""; _typingOpen = true; return;
            case 'c': _search = ""; _fuelIx = 0; _cursor = _offset = 0; return;
        }
        if (k.Key == ConsoleKey.Enter && list.Count > 0) { _detail = list[Math.Min(_cursor, list.Count - 1)].ElexonBmUnit; return; }
        Ui.Nav(k, ref _cursor, list.Count, 20);
    }

    // ---- render -------------------------------------------------------------------------------------------------
    public IRenderable Render(int w, int h) => _detail != null ? RenderDetail(w, h, _detail) : RenderList(w, h);

    IRenderable RenderList(int w, int h)
    {
        var list = Filtered(); var a = Assets.Data;
        int rows = Ui.Window(_cursor, list.Count, h - 10, ref _offset);
        var t = NewTable("Unit", "Name", "Owner (lead party)", "Fuel", "Type", "Planned output MW", "Max export MW", "Max import MW", "Actions today");
        string L(double a1, double b1) => a1 == b1 ? N0(a1) : $"{N0(a1)}>{N0(b1)}";
        for (int i = _offset; i < Math.Min(list.Count, _offset + rows); i++)
        {
            var b = list[i]; string id = b.ElexonBmUnit!; bool cur = i == _cursor;
            string cell(string s) => cur ? $"[black on yellow]{Esc(s)}[/]" : Esc(s);
            string pn = a != null && a.Pn.TryGetValue(id, out var p) ? L(p.LevelFrom, p.LevelTo) : "-";
            string mel = a != null && a.Mels.TryGetValue(id, out var m) ? L(m.LevelFrom, m.LevelTo) : "-";
            string mil = a != null && a.Mils.TryGetValue(id, out var n) ? L(n.LevelFrom, n.LevelTo) : "-";
            t.AddRow(new Lines(cell(id)), new Lines(cell(Trunc(b.BmUnitName, 30))), new Lines(cell(Trunc(b.LeadPartyName, 30))), new Lines(cell(b.FuelType ?? "-")),
                new Lines(cell(b.BmUnitType ?? "-")), new Lines(cell(pn)), new Lines(cell(mel)), new Lines(cell(mil)), new Lines(cell(N0(_accCount.GetValueOrDefault(id)))));
        }
        string sub = $"Unit list: Elexon reference data (generating units) · " +
                     (a == null ? "planned output and limits loading..." : $"planned output for half-hour {a.Period} as of {Hms(a.PnAsOf)}; export/import limits in force now, as of {(a.NotifAsOf is { } na ? Hms(na) : "-")} · actions accepted today") +
                     (Assets.Error != null ? $" · ERROR {Assets.Error}" : "");
        string filter = $"fuel [bold]{Esc(_fuels.Length == 0 ? "ALL" : _fuels[_fuelIx])}[/] (f)   search [bold]{Esc(_typing ?? _search)}{(_typing != null ? "_" : "")}[/] (/)   open any unit by id (u{(_typingOpen ? ": typing id" : "")})   clear (c)   {list.Count} units   Enter = open a unit   arrows/PgUp/PgDn move";
        return Box("Generators", sub, new Rows(new Lines(filter), t), Assets.Error != null);
    }

    // ---- detail -------------------------------------------------------------------------------------------------
    async Task<UnitDetail> LoadDetail(string unit)
    {
        var now = DateTime.UtcNow; var (d, p) = SettlementTime.At(now);
        var mid = SettlementTime.MidnightUtc(d); var ps = SettlementTime.PeriodStartUtc(d, p);
        var pn = _f.Api.PhysicalAsync(unit, mid, mid.AddDays(1).AddMinutes(-1), CancellationToken.None);
        var bod = _f.Api.BodAsync(unit, ps, ps.AddMinutes(29), CancellationToken.None);
        var mel = _f.Api.NotificationsForUnitAsync(true, unit, now.AddMinutes(-30), now.AddMinutes(29), CancellationToken.None);
        var mil = _f.Api.NotificationsForUnitAsync(false, unit, now.AddMinutes(-30), now.AddMinutes(29), CancellationToken.None);
        var cfo = _f.Api.CashflowsForUnitAsync(d, unit, true, CancellationToken.None);
        var cfb = _f.Api.CashflowsForUnitAsync(d, unit, false, CancellationToken.None);
        string? cashNote = null; Cashflow[] cOff = Array.Empty<Cashflow>(), cBid = Array.Empty<Cashflow>();
        try { await Task.WhenAll(cfo, cfb); cOff = cfo.Result.Select(r => r.V).ToArray(); cBid = cfb.Result.Select(r => r.V).ToArray(); foreach (var r in cfo.Result.Concat(cfb.Result)) _f.Store.IsNew("CASHFLOW", r.Raw, now); }
        catch (Exception e) { cashNote = e.Message; }
        await Task.WhenAll(pn, bod, mel, mil);
        foreach (var r in pn.Result) _f.Store.IsNew("PN", r.Raw, now);
        foreach (var r in bod.Result) _f.Store.IsNew("BOD", r.Raw, now);
        foreach (var r in mel.Result) _f.Store.IsNew("MELS", r.Raw, now);
        foreach (var r in mil.Result) _f.Store.IsNew("MILS", r.Raw, now);
        _f.Store.Flush();
        return new UnitDetail(pn.Result.Select(r => r.V).OrderBy(v => v.TimeFrom).ToArray(), bod.Result.Select(r => r.V).ToArray(),
            mel.Result.Select(r => r.V).ToArray(), mil.Result.Select(r => r.V).ToArray(), now, cOff, cBid, cashNote);
    }

    IRenderable RenderDetail(int w, int h, string unit)
    {
        _f.BmuById.TryGetValue(unit, out var b);
        var (det, loading, err) = _od.Get($"det:{unit}", _ => LoadDetail(unit), TimeSpan.FromSeconds(60));
        var now = DateTime.UtcNow; var (d, p) = SettlementTime.At(now); var mid = SettlementTime.MidnightUtc(d);
        var parts = new List<IRenderable>();
        parts.Add(new Lines($"[bold]{Esc(unit)}[/]  {Esc(b?.BmUnitName)}  [grey]lead party[/] {Esc(b?.LeadPartyName)}  [grey]fuel[/] {Esc(b?.FuelType ?? "-")}  [grey]type[/] {Esc(b?.BmUnitType ?? "-")}  " +
            $"[grey]GSP group[/] {Esc(b?.GspGroupId ?? "-")}  [grey]generation capacity[/] {(b?.GenerationCapacity is { } gc ? N0(gc) + " MW" : "-")}   [grey](Esc = back)[/]"));
        if (det == null) parts.Add(new Lines(err != null ? $"[red]! {Esc(err)}[/]" : "[grey]loading unit data...[/]"));
        else
        {
            int sw = Math.Max(20, w - 12);
            // PN trace: the published level at the start of each profile segment, in time order (no resampling)
            var pnv = det.Pn.Select(x => x.LevelFrom).ToList();
            parts.Add(new Lines($"[bold]Planned output today (FPN)[/] [grey]({det.Pn.Length} published steps; lowest {(pnv.Count > 0 ? N0(pnv.Min()) : "-")}, highest {(pnv.Count > 0 ? N0(pnv.Max()) : "-")} MW)[/]"));
            var pnPts = det.Pn.Select(x => new ChartPt((x.TimeFrom - mid).TotalMinutes, x.LevelFrom)).ToList();
            parts.Add(new Lines(string.Join("\n", Chart.Plot("Planned output", "MW at the start of each published step", pnPts, 0, 1440, sw, 4, x => N0(x), Chart.TimeTicks(mid, mid.AddDays(1), sw), _ => "deepskyblue1"))));
            var bod = det.Bod.Where(x => x.SettlementPeriod == p).OrderBy(x => x.PairId).ToList();
            var bt = NewTable("Price pair", "Level from MW", "Level to MW", "Bid (turn down) £/MWh", "Offer (turn up) £/MWh");
            foreach (var x in bod) bt.AddRow(x.PairId.ToString(), N0(x.LevelFrom), N0(x.LevelTo), Gbp(x.Bid, 2), Gbp(x.Offer, 2));
            parts.Add(new Lines($"[bold]Bid and offer prices, half-hour {p}[/] [grey](BOD){(bod.Count == 0 ? " none published" : "")}[/]"));
            if (bod.Count > 0) parts.Add(bt);
            string notif(Notification[] ns) { var n = ns.Where(x => x.TimeFrom <= now && now < x.TimeTo).OrderByDescending(x => x.NotificationTime).ThenByDescending(x => x.NotificationSequence).FirstOrDefault(); return n == null ? "-" : $"{N0(n.LevelFrom)}>{N0(n.LevelTo)} MW (notified {Hms(n.NotificationTime)})"; }
            parts.Add(new Lines($"[bold]Max export limit[/] {notif(det.Mels)}    [bold]Max import limit[/] {notif(det.Mils)}    [grey]fetched {Hms(det.FetchedUtc)}[/]"));
            // indicative cashflow today (EBOCF): one row per half-hour with a value; sign as published
            var cf = new SortedDictionary<int, (double O, double B)>();
            foreach (var c in det.Offers) cf[c.SettlementPeriod] = (cf.GetValueOrDefault(c.SettlementPeriod).O + c.TotalCashflow, cf.GetValueOrDefault(c.SettlementPeriod).B);
            foreach (var c in det.Bids) cf[c.SettlementPeriod] = (cf.GetValueOrDefault(c.SettlementPeriod).O, cf.GetValueOrDefault(c.SettlementPeriod).B + c.TotalCashflow);
            double tO = cf.Values.Sum(v => v.O), tB = cf.Values.Sum(v => v.B);
            parts.Add(new Lines($"[bold]Indicative cashflow today[/] [grey](EBOCF, as published){(det.CashNote != null ? " ERROR " + Esc(det.CashNote) : "")}[/]  offers {Gbp(tO, 0)}   bids {Gbp(tB, 0)}   [bold]net {Gbp(tO + tB, 0)}[/]" + (cf.Count == 0 ? "  [grey]none published[/]" : "")));
            if (cf.Count > 0)
            {
                var ct2 = NewTable("Half-hour", "Starts", "Offers £", "Bids £", "Net £");
                foreach (var kv in cf.Reverse().Take(Math.Clamp(h - 40, 3, 8))) ct2.AddRow(kv.Key.ToString(), Hm(SettlementTime.PeriodStartUtc(d, kv.Key)), Gbp(kv.Value.O), Gbp(kv.Value.B), Gbp(kv.Value.O + kv.Value.B));
                parts.Add(ct2);
            }
        }
        // acceptances today with direction
        var net = new Dictionary<long, double>(); var volRows = new List<(int P, double O, double B)>();
        foreach (var (pp, (offers, bids)) in _f.BoavToday.OrderBy(kv => kv.Key))
        {
            double o = offers.Where(x => x.BmUnit == unit).Sum(x => Math.Max(0, x.TotalVolumeAccepted)), bd = bids.Where(x => x.BmUnit == unit).Sum(x => Math.Max(0, -x.TotalVolumeAccepted));
            foreach (var x in offers.Concat(bids).Where(x => x.BmUnit == unit)) net[x.AcceptanceId] = net.GetValueOrDefault(x.AcceptanceId) + x.TotalVolumeAccepted;
            if (o > 0 || bd > 0) volRows.Add((pp, o, bd));
        }
        var accs = _f.AccRows.Where(r => r.Unit == unit && r.AcceptanceTime >= mid).GroupBy(r => r.AcceptanceNumber)
            .Select(g => g.OrderBy(r => r.TimeFrom).ToList()).OrderByDescending(g => g[0].AcceptanceTime).ToList();
        int room = Math.Max(3, (h - 24) / 2);
        var at = NewTable("Accepted at", "Number", "Output level MW (from > to)", "Level change", "Direction", "System operator");
        foreach (var g in accs.Take(room))
        {
            double f0 = g[0].LevelFrom, t0 = g[^1].LevelTo; bool settled = net.TryGetValue(g[0].AcceptanceNumber, out var nv) && Math.Abs(nv) > 1e-6;
            string dir = settled ? (nv > 0 ? "[green]▲ offer (more power)[/]" : "[red]▼ bid (less power)[/]") : "[grey]· awaiting settled volume[/]";
            at.AddRow(Hms(g[0].AcceptanceTime), g[0].AcceptanceNumber.ToString(), $"{N0(f0)} > {N0(t0)}", $"{t0 - f0:+#,0;-#,0;0}", dir, g.Any(r => r.SoFlag) ? "[magenta]yes[/]" : "-");
        }
        parts.Add(new Lines($"[bold]Balancing actions accepted today[/] [grey]({accs.Count}, newest first)[/]"));
        parts.Add(accs.Count == 0 ? new Lines("[grey]none[/]") : at);
        var vt = NewTable("Half-hour", "Offers settled MWh", "Bids settled MWh");
        foreach (var r in volRows.TakeLast(room)) vt.AddRow(r.P.ToString(), F(r.O, 1), F(r.B, 1));
        parts.Add(new Lines("[bold]Settled volume today[/] [grey](half-hours with volume)[/]"));
        parts.Add(volRows.Count == 0 ? new Lines("[grey]none published[/]") : vt);
        return Box("Unit detail", "this unit's data is fetched when opened and cached for 60 s · source: Elexon PN (final physical notification), BOD, MELS, MILS, EBOCF cashflows; actions accepted (BOALF) and settled volume (BOAV) from the live feeds", new Rows(parts), err != null);
    }
}
