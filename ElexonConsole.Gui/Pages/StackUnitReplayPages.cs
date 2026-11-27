using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ElexonConsole.Data;
using ElexonConsole.Elexon;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Metrics;
using ElexonConsole.UI;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

public sealed record StackBundle(DateOnly Date, int Period, StackRow[] Offers, StackRow[] Bids, SystemPrice? Price, IReadOnlyDictionary<(string, long), Boalf[]> Links);

/// <summary>The settlement price stack for one half-hour: which accepted bids or offers set the marginal price, each linked to its BOALF acceptance. Click a row to open the unit.</summary>
public sealed class StackPage : IPage
{
    readonly AppModel _m; DateOnly _date; int _p; bool _flip;
    readonly TextBlock _label = T("", Ty.Header, Pal.Text, true), _sum = Body(); readonly DataTable _table = new();
    public string Title => "Price stack";
    public Control View { get; }
    public bool Fills => true;

    public StackPage(AppModel m)
    {
        _m = m;
        var prev = Kit.Btn("◀ EARLIER", () => Step(-1), "Previous half-hour"); var next = Kit.Btn("LATER ▶", () => Step(1), "Next half-hour");
        var day = Kit.Btn("◀ DAY", () => Step(-48), "Same half-hour, previous day"); var day2 = Kit.Btn("DAY ▶", () => Step(48), "Same half-hour, next day");
        var other = new CheckBox { Content = "Other side" }; other.IsCheckedChanged += (_, _) => _flip = other.IsChecked == true; ToolTip.SetTip(other, "Show the stack that did not set the price");
        _table.RowClicked += tag => { if (tag is string u && u.Length > 0) m.OpenUnit?.Invoke(u); };
        View = Kit.Rows((Kit.Card("Half-hour", Kit.Strip(day, prev, _label, next, day2, other), "settlement stack ISPSTACK", false), 0), (Kit.Card("Price setting", _sum, null, false), 0),
            (Kit.Card("Stack", _table, "offers most expensive first, bids cheapest first; * = sets the system price; click a row to open the unit"), 1));
    }

    void Init()
    {
        var (d, cur) = SettlementTime.At(DateTime.UtcNow);
        if (_date == default) _date = d;
        if (_p == 0) { var rows = _m.Feeds.Price.Data?.Rows; _p = _date == d && rows is { Length: > 0 } ? rows[^1].SettlementPeriod : Math.Max(1, cur - 2); }
    }

    void Step(int delta)
    {
        Init(); int n = SettlementTime.PeriodsInDay(_date); _p += delta;
        while (_p < 1) { _date = _date.AddDays(-1); _p += SettlementTime.PeriodsInDay(_date); }
        while (_p > SettlementTime.PeriodsInDay(_date)) { _p -= SettlementTime.PeriodsInDay(_date); _date = _date.AddDays(1); }
    }

    async Task<StackBundle> Load(DateOnly d, int p)
    {
        var now = DateTime.UtcNow; var of = _m.Api.StackAsync(d, p, true, default); var bd = _m.Api.StackAsync(d, p, false, default); var pr = _m.Api.SystemPricesAsync(d, p, default);
        await Task.WhenAll(of, bd, pr);
        foreach (var r in of.Result.Concat(bd.Result)) _m.Store.IsNew("ISPSTACK", r.Raw, now);
        var offers = of.Result.Select(r => r.V).ToArray(); var bids = bd.Result.Select(r => r.V).ToArray();
        var want = offers.Concat(bids).Where(r => r.Id != null && r.AcceptanceId != null && (r.ParAdjustedVolume ?? 0) != 0).Select(r => (r.Id!, r.AcceptanceId!.Value)).Distinct().Take(24).ToList();
        var links = new Dictionary<(string, long), Boalf[]>();
        foreach (var (u, n) in want)
        {
            var local = _m.Feeds.AccRows.Where(b => b.Unit == u && b.AcceptanceNumber == n).OrderBy(b => b.TimeFrom).ToArray();
            if (local.Length > 0) { links[(u, n)] = local; continue; }
            try { var rows = await _m.Api.AcceptanceByNumberAsync(n, default); links[(u, n)] = rows.Select(r => r.V).Where(b => b.Unit == u || b.NationalGridBmUnit == u).OrderBy(b => b.TimeFrom).ToArray(); }
            catch (Exception) { links[(u, n)] = Array.Empty<Boalf>(); }
        }
        _m.Store.Flush();
        return new StackBundle(d, p, offers, bids, pr.Result.Select(r => r.V).FirstOrDefault(), links);
    }

    public void Update()
    {
        Init(); var d = _date; var p = _p;
        _label.Text = $"{d:ddd dd MMM yyyy}  half-hour {p} ({Hm(SettlementTime.PeriodStartUtc(d, p))})";
        var (sd, _, err) = _m.Od.Get($"stack:{d}:{p}", _ => Load(d, p), TimeSpan.FromMinutes(5));
        if (sd == null) { _sum.Text = err != null ? "could not load this half-hour: " + err : "loading the price stack..."; _table.Set(new[] { "#" }, new double[] { 0 }, Array.Empty<TableRow>(), err == null ? "loading..." : "no data"); return; }
        var pr = sd.Price; bool offerSets = pr == null ? sd.Offers.Any(r => (r.ParAdjustedVolume ?? 0) != 0) : pr.NetImbalanceVolume > 0; bool showOffers = _flip ? !offerSets : offerSets;
        var all = showOffers ? sd.Offers : sd.Bids; double Price(StackRow r) => r.FinalPrice ?? r.OriginalPrice ?? 0;
        var inStack = all.Where(r => (r.NivAdjustedVolume ?? 0) != 0).ToList();
        var shown = (showOffers ? inStack.OrderByDescending(Price) : inStack.OrderBy(Price)).ThenBy(r => r.Id).Take(40).ToList();
        var par = (offerSets ? sd.Offers : sd.Bids).Where(r => (r.ParAdjustedVolume ?? 0) != 0).ToList(); double pv = par.Sum(r => Math.Abs(r.ParAdjustedVolume!.Value)); double avg = pv > 0 ? par.Sum(r => Price(r) * Math.Abs(r.ParAdjustedVolume!.Value)) / pv : double.NaN;
        _sum.Text = (pr != null ? $"System sell price {Gbp(pr.SystemSellPrice, 2)}/MWh, buy {Gbp(pr.SystemBuyPrice, 2)}/MWh, net imbalance {N0(pr.NetImbalanceVolume)} MWh ({(pr.NetImbalanceVolume > 0 ? "system short: the offer stack sets the price" : "system long: the bid stack sets the price")})\n" : "No system price published for this half-hour yet.\n") +
            (par.Count == 0 ? "No action carries a price-setting (PAR) volume." : $"Price set by {par.Count} action(s) over {F(pv, 2)} MWh: volume-weighted average of their final prices {Gbp(avg, 2)}/MWh (indicative).") +
            $"\nShowing the {(showOffers ? "offer" : "bid")} stack{(_flip ? " (other side)" : "")}: {inStack.Count} actions in the price stack, {all.Length - inStack.Count} removed by flagging or tagging.";
        double cum = 0; var rows = new List<TableRow>(); int i = 0;
        foreach (var r in shown)
        {
            i++; cum += Math.Abs(r.NivAdjustedVolume ?? 0); string id = r.Id ?? "-"; bool sets = (r.ParAdjustedVolume ?? 0) != 0; _m.Feeds.BmuById.TryGetValue(id, out var b);
            string flags = string.Join(" ", new[] { r.SoFlag == true ? "SO" : null, r.CadlFlag == true ? "CADL" : null, r.RepricedIndicator ? "repriced" : null }.Where(x => x != null));
            string at = "-", lv = "-"; if (r.AcceptanceId != null && sd.Links.TryGetValue((id, r.AcceptanceId.Value), out var ls) && ls.Length > 0) { at = Hms(ls[0].AcceptanceTime); lv = $"{N0(ls[0].LevelFrom)} > {N0(ls[^1].LevelTo)}"; }
            var br = sets ? Pal.Amber : null;
            rows.Add(new TableRow(new[] { i.ToString(), (sets ? "* " : "") + id, Names.Station(b, id), r.AcceptanceId?.ToString() ?? "-", Gbp(Price(r), 2), r.OriginalPrice is { } o ? Gbp(o, 2) : "-", F(r.Volume, 2), r.NivAdjustedVolume is { } nv ? F(nv, 2) : "-",
                (r.ParAdjustedVolume ?? 0) != 0 ? F(r.ParAdjustedVolume!.Value, 3) : "-", flags, at, lv, F(cum, 1) }, id, Enumerable.Repeat(br, 13).ToArray()));
        }
        _table.Set(new[] { "#", "BM unit", "Station", "Accept. #", "Final £/MWh", "Original £/MWh", "Volume", "In-stack", "PAR", "Flags", "Accepted", "Level MW", "Cum. MWh" }, new double[] { 36, 130, 0, 80, 90, 100, 80, 80, 70, 110, 80, 110, 80 }, rows, "no rows");
    }
}

public sealed record UnitBundle(string Unit, Physical[] Pn, Bod[] Bod, Notification[] Mels, Notification[] Mils, Cashflow[] Offers, Cashflow[] Bids, string? CashNote);

/// <summary>One BM unit: planned output (PN, the final physical notification), bid and offer prices, limits, indicative cashflow and acceptances together.</summary>
public sealed class UnitPage : IPage
{
    readonly AppModel _m; string _unit = ""; readonly TextBox _box = new() { Width = 220, Watermark = "BM unit id, e.g. T_DINO-5" };
    readonly TextBlock _head = T("", Ty.Body, Pal.Text, true), _lim = Body(), _cash = Body();
    readonly LineChart _pn = PageUtil.Chart(); readonly DataTable _bod = new(), _acc = new(), _cashT = new();
    public string Title => "Unit";
    public Control View { get; }
    public bool Fills => true;
    public void Open(string unit) { _unit = unit; _box.Text = unit; }

    public UnitPage(AppModel m)
    {
        _m = m; var go = Kit.Btn("OPEN", () => _unit = (_box.Text ?? "").Trim(), "Open this BM unit");
        _box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) _unit = (_box.Text ?? "").Trim(); };
        var top = Kit.Card("BM unit", Kit.Strip(_box, go, _head), null, false);
        var mid = Kit.Row((Kit.Card("Planned output today", _pn, "PN, MW"), 1.3), (Kit.Card("Bid and offer prices, current half-hour", _bod, "BOD"), 1));
        var bottom = Kit.Row((Kit.Card("Limits and cashflow", Kit.Stack((_lim, 0), (_cash, 0), (_cashT, 1)), "MELS, MILS, EBOCF"), 1), (Kit.Card("Balancing actions accepted today", _acc, "BOALF; direction from BOAV where settled"), 1.6));
        View = Kit.Rows((top, 0), (mid, 1), (bottom, 1));
    }

    async Task<UnitBundle> Load(string unit)
    {
        var now = DateTime.UtcNow; var (d, p) = SettlementTime.At(now); var mid = SettlementTime.MidnightUtc(d); var ps = SettlementTime.PeriodStartUtc(d, p); var api = _m.Api;
        var pn = api.PhysicalAsync(unit, mid, mid.AddDays(1).AddMinutes(-1), default); var bod = api.BodAsync(unit, ps, ps.AddMinutes(29), default);
        var mel = api.NotificationsForUnitAsync(true, unit, now.AddMinutes(-30), now.AddMinutes(29), default); var mil = api.NotificationsForUnitAsync(false, unit, now.AddMinutes(-30), now.AddMinutes(29), default);
        var co = api.CashflowsForUnitAsync(d, unit, true, default); var cb = api.CashflowsForUnitAsync(d, unit, false, default);
        string? note = null; Cashflow[] o = Array.Empty<Cashflow>(), b = Array.Empty<Cashflow>();
        try { await Task.WhenAll(co, cb); o = co.Result.Select(r => r.V).ToArray(); b = cb.Result.Select(r => r.V).ToArray(); } catch (Exception e) { note = e.Message; }
        await Task.WhenAll(pn, bod, mel, mil);
        foreach (var r in pn.Result) _m.Store.IsNew("PN", r.Raw, now); foreach (var r in bod.Result) _m.Store.IsNew("BOD", r.Raw, now); _m.Store.Flush();
        return new UnitBundle(unit, pn.Result.Select(r => r.V).OrderBy(v => v.TimeFrom).ToArray(), bod.Result.Select(r => r.V).ToArray(), mel.Result.Select(r => r.V).ToArray(), mil.Result.Select(r => r.V).ToArray(), o, b, note);
    }

    public void Update()
    {
        if (_unit.Length == 0) { _head.Text = "Type a BM unit id, or click a row on the High price or Price stack page."; return; }
        _m.Feeds.BmuById.TryGetValue(_unit, out var b);
        _head.Text = $"{_unit}  {Names.Station(b, _unit)}  ·  lead party {b?.LeadPartyName ?? "-"}  ·  fuel {b?.FuelType ?? "-"}  ·  type {b?.BmUnitType ?? "-"}  ·  capacity {(b?.GenerationCapacity is { } gc ? N0(gc) + " MW" : "-")}";
        var (u, _, err) = _m.Od.Get("unit:" + _unit, _ => Load(_unit), TimeSpan.FromSeconds(60));
        var now = DateTime.UtcNow; var (d, p) = SettlementTime.At(now); var mid = SettlementTime.MidnightUtc(d);
        if (u == null) { _lim.Text = err != null ? "could not load this unit: " + err : "loading unit data..."; _pn.SetEmpty(err == null ? "loading..." : "no data"); return; }
        _pn.Set("Planned output (PN)", "MW", new[] { new ChartSeries("PN", Pal.Accent, u.Pn.Select(x => new ChartPt((x.TimeFrom - mid).TotalMinutes, x.LevelFrom)).ToList(), SeriesKind.Steps, 30) }, 0, 1440, Ticks.Time(mid, mid.AddDays(1)));
        _bod.Set(new[] { "Price pair", "Level from MW", "Level to MW", "Bid (turn down) £/MWh", "Offer (turn up) £/MWh" }, new double[] { 84, 0, 0, 0, 0 }, u.Bod.Where(x => x.SettlementPeriod == p).OrderBy(x => x.PairId).Select(x => new TableRow(new[] { x.PairId.ToString(), N0(x.LevelFrom), N0(x.LevelTo), Gbp(x.Bid, 2), Gbp(x.Offer, 2) })).ToList(), "none published");
        string notif(Notification[] ns) { var n = ns.Where(x => x.TimeFrom <= now && now < x.TimeTo).OrderByDescending(x => x.NotificationTime).ThenByDescending(x => x.NotificationSequence).FirstOrDefault(); return n == null ? "-" : $"{N0(n.LevelFrom)}>{N0(n.LevelTo)} MW (notified {Hms(n.NotificationTime)})"; }
        _lim.Text = $"Max export limit {notif(u.Mels)}\nMax import limit {notif(u.Mils)}";
        var cf = new SortedDictionary<int, (double O, double B)>();
        foreach (var c in u.Offers) cf[c.SettlementPeriod] = (cf.GetValueOrDefault(c.SettlementPeriod).O + c.TotalCashflow, cf.GetValueOrDefault(c.SettlementPeriod).B);
        foreach (var c in u.Bids) cf[c.SettlementPeriod] = (cf.GetValueOrDefault(c.SettlementPeriod).O, cf.GetValueOrDefault(c.SettlementPeriod).B + c.TotalCashflow);
        double tO = cf.Values.Sum(v => v.O), tB = cf.Values.Sum(v => v.B);
        _cash.Text = $"Indicative cashflow today (EBOCF, as published): offers {Gbp(tO)}, bids {Gbp(tB)}, net {Gbp(tO + tB)}" + (u.CashNote != null ? " · " + u.CashNote : "");
        _cashT.Set(new[] { "Half-hour", "Starts", "Offers £", "Bids £", "Net £" }, new double[] { 80, 64, 0, 0, 0 }, cf.Reverse().Take(10).Select(kv => new TableRow(new[] { kv.Key.ToString(), Hm(SettlementTime.PeriodStartUtc(d, kv.Key)), Gbp(kv.Value.O, 2), Gbp(kv.Value.B, 2), Gbp(kv.Value.O + kv.Value.B, 2) })).ToList(), "none published");
        var net = new Dictionary<long, double>();
        foreach (var (_, (offers, bids)) in _m.Feeds.BoavToday) foreach (var x in offers.Concat(bids).Where(x => x.BmUnit == _unit)) net[x.AcceptanceId] = net.GetValueOrDefault(x.AcceptanceId) + x.TotalVolumeAccepted;
        var accs = _m.Feeds.AccRows.Where(r => r.Unit == _unit && r.AcceptanceTime >= mid).GroupBy(r => r.AcceptanceNumber).Select(g => g.OrderBy(r => r.TimeFrom).ToList()).OrderByDescending(g => g[0].AcceptanceTime).Take(25).ToList();
        _acc.Set(new[] { "Accepted at", "Number", "Level MW (from > to)", "Change", "Direction", "System operator" }, new double[] { 96, 90, 0, 70, 0, 120 }, accs.Select(g =>
        {
            double f0 = g[0].LevelFrom, t0 = g[^1].LevelTo; bool settled = net.TryGetValue(g[0].AcceptanceNumber, out var nv) && Math.Abs(nv) > 1e-6;
            return new TableRow(new[] { Hms(g[0].AcceptanceTime), g[0].AcceptanceNumber.ToString(), $"{N0(f0)} > {N0(t0)}", $"{t0 - f0:+#,0;-#,0;0}", settled ? (nv > 0 ? "offer (more power)" : "bid (less power)") : "awaiting settled volume", g.Any(r => r.SoFlag) ? "yes" : "-" });
        }).ToList(), "none today");
    }
}

/// <summary>Replay: scrub back through the snapshots recorded in history/*.csv. Works with no network.</summary>
public sealed class ReplayPage : IPage
{
    readonly AppModel _m; readonly Slider _slider = new() { Minimum = 0, Maximum = 1, Value = 1 }; readonly TextBlock _when = T("", Ty.Header, Pal.Text, true), _vals = Body();
    readonly LineChart _freq = PageUtil.Chart(), _dem = PageUtil.Chart(), _price = PageUtil.Chart(), _wind = PageUtil.Chart(), _carbon = PageUtil.Chart();
    DateOnly? _day; bool _follow = true; List<DateOnly> _days = new(); int _count; bool _setting;
    public string Title => "Replay";
    public Control View { get; }
    public bool Fills => true;

    public ReplayPage(AppModel m)
    {
        _m = m;
        _slider.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty && !_setting) _follow = _slider.Value >= _slider.Maximum - 0.5; };
        ToolTip.SetTip(_slider, "Drag to move through the day's snapshots; at the right end it follows the newest");
        var prev = Kit.Btn("◀ DAY", () => Shift(-1), "Previous recorded day"); var next = Kit.Btn("DAY ▶", () => Shift(1), "Next recorded day");
        var live = Kit.Btn("NEWEST", () => { _follow = true; _day = _days.Count > 0 ? _days[^1] : null; }, "Jump to the newest snapshot and follow it");
        var left = Kit.Rows((Kit.Card("Position", Kit.Stack((Kit.Strip(prev, next, live), 0), (_when, 0), (_slider, 0)), "recorded snapshots, one a minute while the app runs", false), 0), (Kit.ScrollCard("Values at the cursor", _vals), 1));
        var right = Kit.Rows((Kit.Row((Kit.Card("Frequency", _freq), 1), (Kit.Card("National demand", _dem), 1)), 1), (Kit.Row((Kit.Card("System sell price", _price), 1), (Kit.Card("Wind (metered)", _wind), 1)), 1), (Kit.Card("Carbon intensity estimate", _carbon, "not validated"), 1));
        View = Kit.Row((left, 1), (right, 2));
    }

    void Shift(int d) { int i = _days.IndexOf(_day ?? default); if (i >= 0 && i + d >= 0 && i + d < _days.Count) { _day = _days[i + d]; _follow = false; _setting = true; _slider.Value = 0; _setting = false; } }

    public void Update()
    {
        var (all, _, err) = _m.Od.Get("history", c => Task.Run(() => _m.History.Load()), TimeSpan.FromSeconds(15));
        if (all == null) { _vals.Text = err ?? "reading history..."; return; }
        if (all.Count == 0) { _vals.Text = $"No history recorded yet. While the app runs it writes one snapshot a minute to CSV files in:\n{_m.History.Dir}"; return; }
        _days = all.Select(r => SettlementTime.LocalDate(r.T)).Distinct().OrderBy(x => x).ToList();
        if (_day == null || !_days.Contains(_day.Value)) _day = _days[^1];
        var dr = all.Where(r => SettlementTime.LocalDate(r.T) == _day).ToList(); if (dr.Count == 0) return;
        _setting = true; _slider.Maximum = Math.Max(1, dr.Count - 1); if (_follow) _slider.Value = dr.Count - 1; _setting = false; _count = dr.Count;
        int idx = Math.Clamp((int)Math.Round(_slider.Value), 0, dr.Count - 1); var cur = dr[idx]; var mid = SettlementTime.MidnightUtc(_day.Value);
        double? C(HistoryRow r, string c) => r.V[History.Col(c)];
        _when.Text = $"{SettlementTime.ToLocal(cur.T):ddd dd MMM yyyy HH:mm:ss} {SettlementTime.ZoneAbbrev(cur.T)}   snapshot {idx + 1} of {dr.Count}   ({Age(DateTime.UtcNow - cur.T)} ago)";
        string V2(double? x, string f, string u = "") => x is { } d ? d.ToString(f, System.Globalization.CultureInfo.InvariantCulture) + u : "-";
        var gens = History.Columns.Where(c => c.StartsWith("gen_")).Select(c => (Code: c[4..^3], Mw: C(cur, c))).Where(x => x.Mw != null).OrderByDescending(x => x.Mw).ToList();
        _vals.Text = string.Join("\n", new[]
        {
            $"Frequency {V2(C(cur, "frequency_hz"), "0.000", " Hz")}", $"National demand {V2(C(cur, "national_demand_mw"), "N0", " MW")}, transmission system {V2(C(cur, "transmission_demand_mw"), "N0", " MW")}",
            $"System price sell {(C(cur, "system_sell_price_gbp_per_mwh") is { } s ? Gbp(s, 2) : "-")}, buy {(C(cur, "system_buy_price_gbp_per_mwh") is { } b ? Gbp(b, 2) : "-")} per MWh; net imbalance {V2(C(cur, "net_imbalance_volume_mwh"), "N0", " MWh")}",
            $"Lowest margin (next 6 h) {V2(C(cur, "margin_lowest_next6_mw"), "N0", " MW")}", $"Carbon estimate {V2(C(cur, "carbon_estimate_g_per_kwh"), "N0", " gCO2/kWh")} (not validated); inertia estimate {V2(C(cur, "inertia_estimate_gva_s"), "0.0", " GVA·s")}",
            $"Interconnectors net {V2(C(cur, "net_interconnector_mw"), "N0", " MW")} (positive = import)", $"Balancing today: {V2(C(cur, "acceptances_today"), "N0")} actions, offers {V2(C(cur, "offer_volume_mwh_today"), "N0", " MWh")}, bids {V2(C(cur, "bid_volume_mwh_today"), "N0", " MWh")}", "",
            "Generation: " + string.Join(", ", gens.Select(x => $"{(x.Code.StartsWith("INT") ? Names.Interconnector(x.Code) : Names.Fuel(x.Code))} {N0(x.Mw!.Value)}")),
        });
        void Plot(LineChart ch, string title, string unit, string col, IBrush brush, Func<double, string>? fmt = null)
        {
            var pts = dr.Where(r => C(r, col) != null).Select(r => new ChartPt((r.T - mid).TotalMinutes, C(r, col)!.Value)).ToList();
            var ser = new List<ChartSeries> { new(title, brush, pts, SeriesKind.Area) };
            if (C(cur, col) is { } cv) ser.Add(new("cursor", Pal.Text, new[] { new ChartPt((cur.T - mid).TotalMinutes, cv) }, SeriesKind.Dots));
            ch.Set(title, unit, ser, 0, 1440, Ticks.Time(mid, mid.AddDays(1)), null, null, fmt);
        }
        Plot(_freq, "Frequency", "Hz", "frequency_hz", Pal.Green, v => v.ToString("F2")); Plot(_dem, "National demand", "MW", "national_demand_mw", Pal.Accent); Plot(_price, "System sell price", "£/MWh", "system_sell_price_gbp_per_mwh", Pal.Amber, v => "£" + N0(v));
        Plot(_wind, "Wind (metered)", "MW", "gen_WIND_mw", Pal.Green); Plot(_carbon, "Carbon intensity estimate", "gCO2/kWh", "carbon_estimate_g_per_kwh", Pal.Orange);
    }
}
