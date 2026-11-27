using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ElexonConsole.Elexon;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Metrics;
using ElexonConsole.UI;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

/// <summary>Gauges: dials built only from published values (frequency, rate of change, low-carbon share, price, demand, inertia estimate, margin, balancing activity).</summary>
public sealed class GaugesPage : IPage
{
    readonly AppModel _m; readonly Dial[] _d = Enumerable.Range(0, 8).Select(_ => new Dial()).ToArray(); readonly TextBlock _note = Note();
    public string Title => "Gauges";
    public Control View { get; }
    public bool Fills => true;

    public GaugesPage(AppModel m)
    {
        _m = m;
        string[] heads = { "Frequency", "Rate of change (RoCoF)", "Low-carbon share", "System price today", "Demand today", "Inertia estimate", "Margin (next 6 h)", "Balancing activity" };
        string[] notes = { "Hz, FREQ", "Hz/s, FREQ", "% of generation, FUELINST", "£/MWh, DISEBSP", "MW, INDO", "GVA·s, estimate", "MW, LOLPDRM", "actions a minute, BOALF" };
        Grid Line(int from) => Kit.Row(Enumerable.Range(from, 4).Select(i => ((Control)Kit.Card(heads[i], _d[i], notes[i]), 1.0)).ToArray());
        View = Kit.Rows((Line(0), 1), (Line(4), 1), (Kit.Footnote(_note), 0));
    }

    static (double, double, double, double)[] Z(params (double, double, double, double)[] z) => z;

    public void Update()
    {
        var f = _m.Feeds; var now = DateTime.UtcNow;
        IReadOnlyList<(double, double, IBrush)> Th(double lo, double hi, bool highBad = true) => highBad ? new (double, double, IBrush)[] { (lo, lo + (hi - lo) * 0.7, Pal.Green), (lo + (hi - lo) * 0.7, lo + (hi - lo) * 0.9, Pal.Amber), (lo + (hi - lo) * 0.9, hi, Pal.Red) } : new (double, double, IBrush)[] { (lo, lo + (hi - lo) * 0.1, Pal.Red), (lo + (hi - lo) * 0.1, lo + (hi - lo) * 0.3, Pal.Amber), (lo + (hi - lo) * 0.3, hi, Pal.Green) };
        if (f.Freq.Data is { } fd)
        {
            var s = fd.Stats; _d[0].Set(s.Current, 49.4, 50.6, new (double, double, IBrush)[] { (49.4, 49.5, Pal.Red), (49.5, 49.8, Pal.Amber), (49.8, 50.2, Pal.Green), (50.2, 50.5, Pal.Amber), (50.5, 50.6, Pal.Red) }, s.Current.ToString("F3") + " Hz", $"today {s.Min:F3} to {s.Max:F3}");
            var p = fd.Points; double? ro = p.Length >= 2 && (p[^1].MeasurementTime - p[^2].MeasurementTime).TotalSeconds is >= 1 and <= 60 ? (p[^1].Frequency - p[^2].Frequency) / (p[^1].MeasurementTime - p[^2].MeasurementTime).TotalSeconds : null;
            double scale = Math.Max(0.02, Math.Ceiling(Math.Max(Math.Abs(s.MaxRocof), Math.Abs(s.MinRocof)) * 1.25 / 0.01) * 0.01);
            _d[1].Set(ro ?? 0, -scale, scale, new (double, double, IBrush)[] { (-scale, -scale / 2, Pal.Amber), (-scale / 2, scale / 2, Pal.Green), (scale / 2, scale, Pal.Amber) }, ro is { } r ? $"{r:+0.0000;-0.0000} Hz/s" : "n/a", "from 15 s readings; averages fast swings");
        }
        if (f.Fuel.Data is { } fu)
        {
            double total = fu.Rows.Where(r => !r.FuelType.StartsWith("INT")).Sum(r => r.Generation), low = fu.Rows.Where(r => Derived_LowCarbon.Contains(r.FuelType)).Sum(r => r.Generation);
            _d[2].Set(total > 0 ? 100 * low / total : 0, 0, 100, Th(0, 100, false), $"{(total > 0 ? 100 * low / total : 0):F0}%", "wind, nuclear, hydro, biomass of total generation");
        }
        if (f.Price.Data is { Rows.Length: > 0 } pr)
        {
            double lo = pr.Rows.Min(x => x.SystemSellPrice), hi = Math.Max(lo + 1, pr.Rows.Max(x => x.SystemSellPrice)), cur = pr.Rows[^1].SystemSellPrice;
            _d[3].Set(cur, lo, hi, Th(lo, hi), "£" + N0(cur), $"range today £{N0(lo)} to £{N0(hi)}");
        }
        if (f.Demand.Data is { Rows.Length: > 0 } dm && dm.Rows.Any(x => x.InitialDemandOutturn != null))
        {
            var v = dm.Rows.Where(x => x.InitialDemandOutturn != null).Select(x => x.InitialDemandOutturn!.Value).ToList(); double lo = v.Min(), hi = Math.Max(lo + 1, v.Max()), cur = v[^1];
            _d[4].Set(cur, lo, hi, Th(lo, hi), N0(cur) + " MW", $"range today {N0(lo)} to {N0(hi)} MW");
        }
        if (f.InertiaEst.Data is { } ie) _d[5].Set(ie.Current, Math.Min(ie.Min, ie.Current) * 0.9, Math.Max(ie.Max, ie.Current) * 1.1, Th(Math.Min(ie.Min, ie.Current) * 0.9, Math.Max(ie.Max, ie.Current) * 1.1, false), F(ie.Current, 1), "estimate (GridGlass method), GVA·s");
        if (f.Margin.Data is { } mg) { var next = mg.Lolp.Where(l => l.StartTime >= now.AddMinutes(-30)).Take(12).ToList(); if (next.Count > 0) { double m = next.Min(l => l.DeratedMargin); _d[6].Set(m, 0, 30000, new (double, double, IBrush)[] { (0, _m.Cfg.LowMarginMw, Pal.Red), (_m.Cfg.LowMarginMw, 8000, Pal.Amber), (8000, 30000, Pal.Green) }, N0(m) + " MW", $"lowest derated margin in the next {next.Count} half-hours"); } }
        if (f.Acc.Data is { } a) { double avg = Math.Max(0.1, a.AvgPerHour / 60), hi = Math.Max(avg * 3, a.PerMinute * 1.2); _d[7].Set(a.PerMinute, 0, hi, Th(0, hi), a.PerMinute.ToString("F1") + "/min", $"today's average {avg:F1}/min; {a.Count} actions so far"); }
        _note.Text = "Every dial is a published value or plain arithmetic on one; the inertia dial is an estimate.";
    }

    static readonly string[] Derived_LowCarbon = { "WIND", "NUCLEAR", "NPSHYD", "BIOMASS" };
}

public sealed record RemitBundle(Remit[] Messages, int Listed);

/// <summary>Notices: system warnings today, unavailability messages (REMIT, latest 40 of the last 24 hours), spare capacity and loss-of-load probability.</summary>
public sealed class NoticesPage : IPage
{
    readonly AppModel _m; readonly TextBlock _warn = Body(), _remit = Body(); readonly DataTable _lolp = new(), _daily = new();
    public string Title => "Notices";
    public Control View { get; }
    public bool Fills => true;
    public NoticesPage(AppModel m)
    {
        _m = m;
        var margin = Kit.Rows((Kit.Card("Spare capacity and loss-of-load probability", _lolp, "LOLPDRM, next half-hours"), 3), (Kit.Card("Daily margin forecast", _daily, "OCNMFD2"), 2));
        View = Kit.Row((Kit.ScrollCard("System warnings today", _warn, "SYSWARN"), 1), (Kit.ScrollCard("Outage and unavailability messages", _remit, "REMIT, last 24 h"), 1.2), (margin, 1));
    }

    static readonly Regex Ws = new(@"(\\r|\\n)+", RegexOptions.Compiled);

    public void Update()
    {
        var f = _m.Feeds; var today = SettlementTime.LocalDate(DateTime.UtcNow);
        var ws = (f.Warn.Data?.Rows ?? Array.Empty<SysWarn>()).Where(x => SettlementTime.LocalDate(x.PublishTime) == today).ToList();
        _warn.Text = ws.Count == 0 ? "none published today" : string.Join("\n\n", ws.Select(x => $"{Hms(x.PublishTime)}  {x.WarningType}\n{Ws.Replace(x.WarningText ?? "", "\n")}"));
        var (r, _, err) = _m.Od.Get("remit", async _ =>
        {
            var now = DateTime.UtcNow; var list = await _m.Api.RemitListAsync(now.AddHours(-24), now.AddMinutes(1), default);
            var ids = list.Select(x => x.V).OrderByDescending(x => x.PublishTime).Take(40).Select(x => x.Id).ToList();
            var msgs = ids.Count == 0 ? new List<Rec<Remit>>() : (await _m.Api.RemitMessagesAsync(ids, default)).ToList();
            foreach (var x in msgs) _m.Store.IsNew("REMIT", x.Raw, now); _m.Store.Flush();
            return new RemitBundle(msgs.Select(x => x.V).OrderByDescending(x => x.PublishTime).ToArray(), list.Count);
        }, TimeSpan.FromMinutes(5));
        _remit.Text = r == null ? (err != null ? "could not load the messages: " + err : "loading the messages...") : $"newest {r.Messages.Length} of {r.Listed} published in 24 h\n\n" + string.Join("\n\n", r.Messages.Select(m =>
            $"{Hms(m.PublishTime)}  {m.MessageHeading}  (rev {m.RevisionNumber}, {m.EventStatus})\n  {m.AssetId} {m.AffectedUnit} {m.FuelType}: normal {N0(m.NormalCapacity ?? 0)} MW, available {N0(m.AvailableCapacity ?? 0)} MW, unavailable {N0(m.UnavailableCapacity ?? 0)} MW\n  {m.EventType} ({m.UnavailabilityType}) {(m.EventStartTime is { } a ? SettlementTime.ToLocal(a).ToString("ddd dd MMM HH:mm") : "-")} to {(m.EventEndTime is { } b ? SettlementTime.ToLocal(b).ToString("ddd dd MMM HH:mm") : "-")}; cause: {m.Cause}"));
        var mg = f.Margin.Data;
        _lolp.Set(new[] { "Per", "Starts", "Spare MW", "LOLP", "Ahead h", "Published" }, new double[] { 40, 0, 0, 0, 0, 0 },
            (mg?.Lolp ?? Array.Empty<Lolp>()).Select(x => new TableRow(new[] { x.SettlementPeriod.ToString(), Hm(x.StartTime), N0(x.DeratedMargin), x.LossOfLoadProbability.ToString("F4"), x.ForecastHorizon.ToString(), Hms(x.PublishTime) },
                null, new IBrush?[] { null, null, x.DeratedMargin <= _m.Cfg.LowMarginMw ? Pal.Red : null })).ToList(), mg == null ? "loading..." : "none published");
        _daily.Set(new[] { "Date", "Margin MW" }, new double[] { 0, 0 }, (mg?.Daily ?? Array.Empty<DailyMargin>()).Select(x => new TableRow(new[] { x.ForecastDate.ToString("ddd dd MMM yyyy"), N0(x.Margin) })).ToList(), mg == null ? "loading..." : "none published");
    }
}

public sealed record AssetNow(IReadOnlyDictionary<string, Physical> Pn, IReadOnlyDictionary<string, Notification> Mels, IReadOnlyDictionary<string, Notification> Mils, int Period);

/// <summary>Generators: generating BM units from the reference list with planned output (PN) and limits now and acceptances today; click a row for the unit page.</summary>
public sealed class GeneratorsPage : IPage
{
    readonly AppModel _m; readonly ComboBox _fuel = new() { Width = 150 }; readonly TextBox _search = new() { Width = 220, Watermark = "search id, name, owner" }; readonly DataTable _t = new(); readonly TextBlock _note = T("", Ty.Caption, Pal.Muted);
    public string Title => "Generators";
    public Control View { get; }
    public bool Fills => true;

    public GeneratorsPage(AppModel m)
    {
        _m = m; _t.RowClicked += tag => { if (tag is string u) m.OpenUnit?.Invoke(u); }; _fuel.Items.Add("ALL"); _fuel.SelectedIndex = 0;
        View = Kit.Rows((Kit.Card("Filter", Kit.Strip(Label("Fuel"), _fuel, Label("Search"), _search, _note), "units ordered by actions accepted today", false), 0),
            (Kit.Card("Generating units", _t, "Elexon reference data, PN, MELS, MILS; click a row to open a unit"), 1));
    }

    async Task<AssetNow> Load()
    {
        var now = DateTime.UtcNow; var (d, p) = SettlementTime.At(now); var api = _m.Api;
        var rows = await api.PnAllAsync(d, p, default); var pn = new Dictionary<string, Physical>();
        foreach (var v in rows.Select(r => r.V).Where(v => v.BmUnit != null))
        {
            bool cover = v.TimeFrom <= now && now < v.TimeTo;
            if (!pn.TryGetValue(v.BmUnit!, out var old) || cover || (!(old.TimeFrom <= now && now < old.TimeTo) && v.TimeFrom > old.TimeFrom)) pn[v.BmUnit!] = v;
        }
        Dictionary<string, Notification> Pick(IReadOnlyList<Rec<Notification>> r) { var res = new Dictionary<string, Notification>(); foreach (var n in r.Select(x => x.V).Where(v => v.BmUnit != null && v.TimeFrom <= now && now < v.TimeTo)) if (!res.TryGetValue(n.BmUnit!, out var o) || (n.NotificationTime, n.NotificationSequence).CompareTo((o.NotificationTime, o.NotificationSequence)) > 0) res[n.BmUnit!] = n; return res; }
        var mel = Pick(await api.NotificationsAsync(true, now.AddMinutes(-30), now.AddMinutes(29), default)); var mil = Pick(await api.NotificationsAsync(false, now.AddMinutes(-30), now.AddMinutes(29), default));
        return new AssetNow(pn, mel, mil, p);
    }

    public void Update()
    {
        var units = _m.Feeds.RefBmus.Where(b => b.ElexonBmUnit != null && b.ProductionOrConsumptionFlag == "P").ToList();
        if (units.Count == 0) { _note.Text = "loading the unit reference list..."; _t.Set(new[] { "Unit" }, new double[] { 0 }, Array.Empty<TableRow>(), "loading..."); return; }
        var fuels = new[] { "ALL" }.Concat(units.Select(b => b.FuelType ?? "(none)").Distinct().OrderBy(x => x)).ToList();
        if (_fuel.Items.Count != fuels.Count) { var sel = _fuel.SelectedItem as string; _fuel.Items.Clear(); foreach (var x in fuels) _fuel.Items.Add(x); _fuel.SelectedItem = sel != null && fuels.Contains(sel) ? sel : "ALL"; }
        string fu = _fuel.SelectedItem as string ?? "ALL"; string q = (_search.Text ?? "").Trim();
        var mid = SettlementTime.MidnightUtc(SettlementTime.LocalDate(DateTime.UtcNow));
        var acc = _m.Feeds.AccRows.Where(r => r.AcceptanceTime >= mid).Select(r => (r.Unit, r.AcceptanceNumber)).Distinct().GroupBy(x => x.Unit).ToDictionary(g => g.Key, g => g.Count());
        var list = units.Where(b => fu == "ALL" || (b.FuelType ?? "(none)") == fu).Where(b => q.Length == 0 || new[] { b.ElexonBmUnit, b.NationalGridBmUnit, b.BmUnitName, b.LeadPartyName }.Any(s => s != null && s.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(b => acc.GetValueOrDefault(b.ElexonBmUnit!)).ThenBy(b => b.ElexonBmUnit).ToList();
        var (a, _, err) = _m.Od.Get("assets", _ => Load(), TimeSpan.FromMinutes(1));
        string L(double x, double y) => x == y ? N0(x) : $"{N0(x)}>{N0(y)}";
        _t.Set(new[] { "Unit", "Name", "Owner (lead party)", "Fuel", "Type", "Planned MW", "Max export MW", "Max import MW", "Actions today" }, new double[] { 110, 0, 0, 74, 50, 100, 110, 110, 100 }, list.Take(80).Select(b =>
        {
            string id = b.ElexonBmUnit!; string pn = a != null && a.Pn.TryGetValue(id, out var p) ? L(p.LevelFrom, p.LevelTo) : "-", mel = a != null && a.Mels.TryGetValue(id, out var m) ? L(m.LevelFrom, m.LevelTo) : "-", mil = a != null && a.Mils.TryGetValue(id, out var n) ? L(n.LevelFrom, n.LevelTo) : "-";
            return new TableRow(new[] { id, Names.Station(b, id), b.LeadPartyName ?? "-", b.FuelType ?? "-", b.BmUnitType ?? "-", pn, mel, mil, N0(acc.GetValueOrDefault(id)) }, id);
        }).ToList(), "no units match");
        _note.Text = $"{list.Count} units{(list.Count > 80 ? " (first 80 shown)" : "")}" + (a == null ? " · planned output and limits loading" + (err != null ? ": " + err : "") : $" · planned output for half-hour {a.Period}");
    }
}

public sealed record ServicesBundle(DateOnly QasDate, ServiceVolume[] Qas, Disbsad[] Dis, DynamicRow[] Dyn, RateRow[] Rates, int Period, string? Note);

/// <summary>Balancing services: QAS volumes, non-BM service actions by service, unit dynamic parameters and ramp rates. Elexon Insights has no dynamic containment, regulation or response data.</summary>
public sealed class ServicesPage : IPage
{
    readonly AppModel _m; readonly TextBlock _qas = Body(), _note = Note(); readonly DataTable _dis = new(), _dyn = new(), _rate = new(), _top = new(); readonly LineChart _chart = PageUtil.Chart();
    ServiceVolume[] _qasRows = Array.Empty<ServiceVolume>(); DateOnly _qasDay; DateTime _qasAt = DateTime.MinValue;
    public string Title => "Services";
    public Control View { get; }
    public bool Fills => true;

    static readonly (string C, string N, string F)[] Dyn = { ("SEL", "Stable export limit", "level"), ("SIL", "Stable import limit", "level"), ("MZT", "Minimum zero time", "period"), ("MNZT", "Minimum non-zero time", "period"), ("MDV", "Maximum delivery volume", "volume"), ("MDP", "Maximum delivery period", "period"), ("NTB", "Notice to deliver bids", "notice"), ("NTO", "Notice to deliver offers", "notice"), ("NDZ", "Notice to deviate from zero", "notice") };
    static readonly (string C, string N)[] Rate = { ("RURE", "Run up rate export"), ("RDRE", "Run down rate export"), ("RURI", "Run up rate import"), ("RDRI", "Run down rate import") };

    public ServicesPage(AppModel m)
    {
        _m = m; _note.Text = "Not available from Elexon Insights: dynamic containment, regulation and moderation service volumes, prices and holdings are not in the Insights API. These are the closest published sources.";
        var left = Kit.Rows((Kit.Card("Balancing services volume (QAS)", Kit.Stack((_qas, 0), (_chart, 1)), "MWh per half-hour; published about two weeks late"), 1), (Kit.Card("Largest units in QAS", _top, "by total volume"), 1));
        var right = Kit.Rows((Kit.Card("Non-BM service actions today", _dis, "DISBSAD by service"), 1), (Kit.Card("Unit dynamic parameters", _dyn, "current half-hour: published level, period, volume or notice"), 2.2), (Kit.Card("Ramp rates", _rate, "rate 1 as published; polled every 5 minutes"), 1.3));
        View = Kit.Rows((Kit.Row((left, 1), (right, 1)), 1), (Kit.Footnote(_note), 0));
    }

    async Task<ServicesBundle> Load()
    {
        var now = DateTime.UtcNow; var (d, p) = SettlementTime.At(now); var notes = new List<string>(); var api = _m.Api;
        async Task<T[]> Try<T>(string n, Func<Task<IReadOnlyList<Rec<T>>>> get, string ds) { try { var rows = await get(); foreach (var r in rows) _m.Store.IsNew(ds, r.Raw, now); return rows.Select(r => r.V).ToArray(); } catch (Exception e) { notes.Add(n + ": " + e.Message); return Array.Empty<T>(); } }
        if (_qasAt < now.AddHours(-6) || _qasRows.Length == 0)
        {
            _qasRows = Array.Empty<ServiceVolume>();
            for (int back = 1; back <= 30 && _qasRows.Length == 0; back++)
            {
                var day = d.AddDays(-back); var m0 = SettlementTime.MidnightUtc(day); var probe = await Try("QAS", () => api.ServiceVolumesAsync(m0, m0.AddHours(1), default), "QAS");
                if (notes.Count > 0) break; if (probe.Length == 0) continue;
                _qasRows = await Try("QAS", () => api.ServiceVolumesAsync(m0, SettlementTime.MidnightUtc(day.AddDays(1)).AddSeconds(-1), default), "QAS"); _qasDay = day;
            }
            _qasAt = now;
        }
        var dis = await Try("DISBSAD", () => api.DisbsadAsync(SettlementTime.MidnightUtc(d), now, default), "DISBSAD"); var dyn = await Try("dynamic", () => api.DynamicAsync(d, p, default), "DYNAMIC"); var rates = await Try("rates", () => api.RatesAsync(d, p, default), "RATES");
        _m.Store.Flush(); if (notes.Count >= 4) throw new InvalidOperationException(notes[0]);
        return new ServicesBundle(_qasDay, _qasRows, dis, dyn, rates, p, notes.Count == 0 ? null : string.Join("; ", notes));
    }

    static double Median(List<double> v) { v.Sort(); return v.Count == 0 ? 0 : v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2; }

    public void Update()
    {
        var (d, _, err) = _m.Od.Get("services", _ => Load(), TimeSpan.FromMinutes(5));
        if (d == null) { _qas.Text = err != null ? "could not load the services data: " + err : "loading the services data (QAS can take a while)..."; return; }
        if (d.Qas.Length == 0) _qas.Text = "No QAS rows found for any of the last 30 days.";
        else
        {
            double pos = d.Qas.Where(x => x.BmUnitApplicableBalancingServicesVolume > 0).Sum(x => x.BmUnitApplicableBalancingServicesVolume), neg = d.Qas.Where(x => x.BmUnitApplicableBalancingServicesVolume < 0).Sum(x => x.BmUnitApplicableBalancingServicesVolume);
            _qas.Text = $"Settlement day {d.QasDate:yyyy-MM-dd}: {d.Qas.Select(x => x.BmUnit ?? x.NationalGridBmUnit).Distinct().Count()} units, {d.Qas.Length} rows, positive {N0(pos)} MWh, negative {N0(neg)} MWh" + (d.Note != null ? " · PARTIAL: " + d.Note : "");
            int periods = SettlementTime.PeriodsInDay(d.QasDate);
            _chart.Set("Net balancing services volume", "MWh", new[] { new ChartSeries("net", Pal.Orange, d.Qas.GroupBy(x => x.SettlementPeriod).Select(g => new ChartPt(g.Key, g.Sum(x => x.BmUnitApplicableBalancingServicesVolume))).ToList(), SeriesKind.Bars, 1) }, 1, periods + 1, Ticks.Period(d.QasDate, periods));
            _top.Set(new[] { "BM unit", "Name", "Rows", "Total MWh", "Largest half-hour MWh" }, new double[] { 120, 0, 60, 100, 150 }, d.Qas.GroupBy(x => x.BmUnit ?? x.NationalGridBmUnit ?? "?").OrderByDescending(g => Math.Abs(g.Sum(x => x.BmUnitApplicableBalancingServicesVolume))).Take(10).Select(g =>
            { _m.Feeds.BmuById.TryGetValue(g.Key, out var b); return new TableRow(new[] { g.Key, Names.Station(b, g.Key), g.Count().ToString(), F(g.Sum(x => x.BmUnitApplicableBalancingServicesVolume), 1), F(g.MaxBy(x => Math.Abs(x.BmUnitApplicableBalancingServicesVolume))!.BmUnitApplicableBalancingServicesVolume, 1) }); }).ToList());
        }
        _dis.Set(new[] { "Service", "Actions", "Volume MWh", "Cost £", "Average £/MWh" }, new double[] { 0, 80, 110, 120, 120 }, d.Dis.GroupBy(x => x.Service ?? "(none)").OrderByDescending(g => Math.Abs(g.Sum(x => x.Cost))).Select(g => { double vol = g.Sum(x => Math.Abs(x.Volume)), cost = g.Sum(x => x.Cost); return new TableRow(new[] { g.Key, g.Count().ToString(), F(g.Sum(x => x.Volume), 1), Gbp(cost), vol > 0 ? Gbp(cost / vol, 2) : "-" }); }).ToList(), "none today");
        _dyn.Set(new[] { "Parameter", "Name", "Field", "Units", "Lowest", "Median", "Highest" }, new double[] { 90, 0, 70, 70, 80, 80, 80 }, Dyn.Select(x =>
        { var v = d.Dyn.Where(r => r.Dataset == x.C).GroupBy(r => r.BmUnit ?? r.NationalGridBmUnit).Select(g => g.OrderByDescending(r => r.Time).First().Value).ToList(); return new TableRow(new[] { x.C, x.N, x.F, v.Count.ToString(), v.Count == 0 ? "-" : N0(v.Min()), v.Count == 0 ? "-" : N0(Median(v)), v.Count == 0 ? "-" : N0(v.Max()) }); }).ToList());
        _rate.Set(new[] { "Parameter", "Name", "Units", "Rate 1 lowest", "Median", "Highest" }, new double[] { 90, 0, 70, 110, 90, 90 }, Rate.Select(x =>
        { var v = d.Rates.Where(r => r.Dataset == x.C).GroupBy(r => r.BmUnit ?? r.NationalGridBmUnit).Select(g => g.OrderByDescending(r => r.Time).First().Rate1).ToList(); return new TableRow(new[] { x.C, x.N, v.Count.ToString(), v.Count == 0 ? "-" : F(v.Min(), 1), v.Count == 0 ? "-" : F(Median(v), 1), v.Count == 0 ? "-" : F(v.Max(), 1) }); }).ToList());
    }
}

/// <summary>Reference: Elexon's own reference structure (fuel types, unit types, interconnectors, GSP groups, owners). Counts and capacities are sums of the published fields.</summary>
public sealed class ReferencePage : IPage
{
    readonly AppModel _m; readonly DataTable _fuel = new(), _types = new(), _ic = new(), _icUnits = new(), _gsp = new(), _lead = new(); readonly TextBlock _note = Note();
    public string Title => "Reference";
    public Control View { get; }
    public bool Fills => true;
    public ReferencePage(AppModel m)
    {
        _m = m;
        var c1 = Kit.Rows((Kit.Card("Fuel types", _fuel), 3), (Kit.Card("Unit type codes as published", _types, "Elexon's spec gives no definitions"), 2));
        var c2 = Kit.Rows((Kit.Card("Interconnectors", _ic, "reference/interconnectors/all"), 1), (Kit.Card("Units that carry an interconnector id", _icUnits), 1));
        var c3 = Kit.Rows((Kit.Card("Supply-point (GSP) groups", _gsp), 1), (Kit.Card("Owners (lead parties) by number of units", _lead), 1));
        View = Kit.Rows((Kit.Row((c1, 1), (c2, 1.2), (c3, 1.2)), 1), (Kit.Footnote(_note), 0));
    }

    public void Update()
    {
        var bm = _m.Feeds.RefBmus; if (bm.Count == 0) { _note.Text = "loading the BM unit reference list..."; return; }
        var (ic, _, err) = _m.Od.Get("ic", c => _m.Api.InterconnectorsAsync(c), TimeSpan.FromHours(12));
        _fuel.Set(new[] { "Fuel type", "Units", "Generation MW", "Demand MW" }, new double[] { 0, 70, 110, 110 }, bm.GroupBy(b => b.FuelType ?? "(none)").OrderByDescending(g => g.Count()).Select(g => new TableRow(new[] { g.Key, g.Count().ToString(), N0(g.Sum(b => b.GenerationCapacity ?? 0)), N0(g.Sum(b => Math.Abs(b.DemandCapacity ?? 0))) })).ToList());
        _types.Set(new[] { "Unit type code", "Units" }, new double[] { 0, 80 }, bm.GroupBy(b => b.BmUnitType ?? "(none)").OrderByDescending(g => g.Count()).Select(g => new TableRow(new[] { g.Key, g.Count().ToString() })).ToList());
        _ic.Set(new[] { "Interconnector id", "Name", "Bidding zone" }, new double[] { 130, 0, 130 }, (ic ?? Array.Empty<Interconnector>()).Select(x => new TableRow(new[] { x.InterconnectorId ?? "", x.InterconnectorName ?? "", x.InterconnectorBiddingZone ?? "" })).ToList(), err ?? "loading...");
        _icUnits.Set(new[] { "Interconnector id on unit", "Units", "Unit ids", "Generation MW" }, new double[] { 170, 60, 0, 110 }, bm.Where(b => b.InterconnectorId != null).GroupBy(b => b.InterconnectorId!).OrderBy(g => g.Key).Select(g => new TableRow(new[] { g.Key, g.Count().ToString(), string.Join(" ", g.Select(b => b.ElexonBmUnit)), N0(g.Sum(b => b.GenerationCapacity ?? 0)) })).ToList());
        _gsp.Set(new[] { "Group", "Name", "Units", "Generation MW" }, new double[] { 70, 0, 60, 110 }, bm.Where(b => b.GspGroupId != null).GroupBy(b => (b.GspGroupId, b.GspGroupName)).OrderBy(g => g.Key.GspGroupId).Select(g => new TableRow(new[] { g.Key.GspGroupId ?? "", g.Key.GspGroupName ?? "", g.Count().ToString(), N0(g.Sum(b => b.GenerationCapacity ?? 0)) })).ToList());
        _lead.Set(new[] { "Owner (lead party)", "Units", "Generation MW" }, new double[] { 0, 60, 110 }, bm.Where(b => b.LeadPartyName != null).GroupBy(b => b.LeadPartyName!).OrderByDescending(g => g.Count()).Take(30).Select(g => new TableRow(new[] { g.Key, g.Count().ToString(), N0(g.Sum(b => b.GenerationCapacity ?? 0)) })).ToList());
        _note.Text = $"reference/bmunits/all ({bm.Count} BM units). Counts and capacities are sums of the published fields; no maps, no topology.";
    }
}

/// <summary>Tags: tag the moment with a note (snapshot CSVs now, full export after the window), and the list of tags with where their data is.</summary>
public sealed class TagsPage : IPage
{
    readonly AppModel _m; readonly TextBox _note = new() { Width = 340, Watermark = "note (optional)" }; readonly TextBlock _msg = T("", Ty.Body, Pal.Green), _help = Note(); readonly DataTable _t = new();
    public string Title => "Tags";
    public Control View { get; }
    public bool Fills => true;

    public TagsPage(AppModel m)
    {
        _m = m; var go = Kit.Btn("TAG NOW", Tag, "Tag this moment and save the data around it");
        _note.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Tag(); };
        _help.Text = $"A tag records the moment with a window of {m.BeforeMin} minutes before and {m.AfterMin} after. It writes the snapshot CSVs the app already holds (frequency, balancing acceptances, system prices and NIV, generation, history) to tag-data/tag-N/ at once, and, unless started with --no-tag-export, downloads the full data for the window about three minutes after it ends (the same export as the console's export command).";
        View = Kit.Rows((Kit.Card("Tag this moment", Kit.Stack((Kit.Strip(_note, go, _msg), 0), (_help, 0)), null, false), 0), (Kit.Card("Tags", _t, "newest first"), 1));
    }

    void Tag() { var (t, dir) = _m.TagNow(_note.Text); _msg.Text = $"tagged #{t.N} at {t.LocalTime[11..19]}" + (dir == null ? " (could not write the snapshot)" : $"; data so far saved in {dir}"); _note.Text = ""; }

    public void Update()
    {
        var tags = _m.Store.Tags;
        _t.Set(new[] { "#", "Local time", "Period", "Note", "Window (UTC)", "Data" }, new double[] { 40, 150, 100, 0, 250, 0 }, tags.Reverse().Select(t =>
        {
            string dir = _m.Tags.DirOf(t); bool done = File.Exists(Path.Combine(dir, "manifest.json")), snap = Directory.Exists(dir);
            return new TableRow(new[] { t.N.ToString(), t.LocalTime.Replace('T', ' '), $"{t.SettlementDate} P{t.Period}", t.Note ?? "", $"{t.WindowFromUtc[11..16]} to {t.WindowToUtc[11..16]}", done ? "full export in " + dir : snap ? "snapshot saved; full export pending in " + dir : "none" });
        }).ToList(), "no tags yet");
    }
}

/// <summary>Glossary: plain English to Elexon dataset names.</summary>
public sealed class GlossaryPage : IPage
{
    readonly DataTable _t = new();
    public string Title => "Glossary";
    public Control View { get; }
    public GlossaryPage()
    {
        _t.Set(new[] { "Term", "Elexon code", "Meaning" }, new double[] { 260, 230, 0 }, Glossary.Terms.Select(x =>
            new TableRow(new[] { x.Term, x.Code, "" }, null, new IBrush?[] { null, Pal.Accent }, new Control?[] { null, null, Body(x.Meaning) })).ToList());
        View = Kit.Card("Plain English to Elexon dataset names", _t, $"{Glossary.Terms.Length} terms");
    }
    public bool Fills => true;
    public void Update() { }
}
