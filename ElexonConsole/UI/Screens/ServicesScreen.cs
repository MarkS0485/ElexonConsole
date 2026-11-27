using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record ServicesData(DateOnly QasDate, ServiceVolume[] Qas, Disbsad[] Dis, DynamicRow[] Dyn, RateRow[] Rates, int Period, string? Note);

/// <summary>Balancing services: QAS volumes, non-BM service actions (DISBSAD by service) and the BM units' dynamic
/// parameters and ramp rates. Elexon Insights publishes no dynamic containment, regulation or response product data;
/// these are the closest published sources.</summary>
public sealed class ServicesScreen : IScreen
{
    readonly Feeds _f;
    public Feed<ServicesData> Svc { get; }

    static readonly (string Code, string Name, string Field)[] DynNames =
    {
        ("SEL", "Stable export limit", "level"), ("SIL", "Stable import limit", "level"), ("MZT", "Minimum zero time", "period"), ("MNZT", "Minimum non-zero time", "period"),
        ("MDV", "Maximum delivery volume", "volume"), ("MDP", "Maximum delivery period", "period"), ("NTB", "Notice to deliver bids", "notice"),
        ("NTO", "Notice to deliver offers", "notice"), ("NDZ", "Notice to deviate from zero", "notice"),
    };
    static readonly (string Code, string Name)[] RateNames = { ("RURE", "Run up rate export"), ("RDRE", "Run down rate export"), ("RURI", "Run up rate import"), ("RDRI", "Run down rate import") };

    public ServicesScreen(Feeds f)
    {
        _f = f; Feed<ServicesData> self = null!; var qasRows = Array.Empty<ServiceVolume>(); var qasDay = default(DateOnly); var qasAt = DateTime.MinValue;
        self = Svc = new Feed<ServicesData>(async ct =>
        {
            var now = DateTime.UtcNow; var (d, p) = SettlementTime.At(now); var notes = new List<string>(); int added = 0;
            async Task<T[]> Try<T>(string name, Func<Task<IReadOnlyList<Rec<T>>>> get, string dataset)
            {
                try { var rows = await get(); foreach (var r in rows) if (f.Store.IsNew(dataset, r.Raw, now)) added++; return rows.Select(r => r.V).ToArray(); }
                catch (Exception e) when (e is not OperationCanceledException) { notes.Add(name + ": " + e.Message); return Array.Empty<T>(); }
            }
            // QAS is published well after the settlement day (about two weeks in practice): probe back from yesterday
            // with one-hour requests, fetch the newest day that has rows, and keep it for six hours.
            if (qasAt < now.AddHours(-6) || qasRows.Length == 0)
            {
                qasRows = Array.Empty<ServiceVolume>();
                for (int back = 1; back <= 30 && qasRows.Length == 0; back++)
                {
                    var day = d.AddDays(-back); var m0 = SettlementTime.MidnightUtc(day);
                    var probe = await Try("QAS", () => f.Api.ServiceVolumesAsync(m0, m0.AddHours(1), ct), "QAS");
                    if (notes.Count > 0) break;
                    if (probe.Length == 0) continue;
                    qasRows = await Try("QAS", () => f.Api.ServiceVolumesAsync(m0, SettlementTime.MidnightUtc(day.AddDays(1)).AddSeconds(-1), ct), "QAS");
                    qasDay = day;
                }
                qasAt = now;
            }
            var qas = qasRows; var qd = qasDay;
            var dis = await Try("DISBSAD", () => f.Api.DisbsadAsync(SettlementTime.MidnightUtc(d), now, ct), "DISBSAD");
            var dyn = await Try("dynamic parameters", () => f.Api.DynamicAsync(d, p, ct), "DYNAMIC");
            var rates = await Try("ramp rates", () => f.Api.RatesAsync(d, p, ct), "RATES");
            f.Store.Flush();
            if (notes.Count >= 4) throw new InvalidOperationException(notes[0]);
            if (added > 0) self.LastNewAt = now;
            self.Newest = dyn.Length == 0 ? null : dyn.Max(x => x.Time);
            return (new ServicesData(qd, qas, dis, dyn, rates, p, notes.Count == 0 ? null : string.Join("; ", notes)), self.Newest);
        }) { Name = "Balancing services", Source = "QAS, DISBSAD, dynamic parameters, ramp rates", Every = TimeSpan.FromSeconds(300) };
    }

    public string Title => "Services";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => new Feed[] { Svc };
    public void Key(ConsoleKeyInfo k) { }
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    static double Median(List<double> v) { v.Sort(); return v.Count == 0 ? 0 : v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2; }

    public IRenderable Render(int w, int h)
    {
        var d = Svc.Data;
        if (d == null) return Box("Balancing services", "source: Elexon QAS, DISBSAD, dynamic parameters", new Lines(Svc.Error != null ? $"[red]! {Esc(Svc.Error)}[/]" : "[grey]loading...[/]"));
        var A = new List<string> { "[bold underline]Balancing services volume (QAS)[/] [grey]MWh per BM unit and half-hour, from the system operator; can be negative[/]" };
        IRenderable qasTable;
        if (d.Qas.Length == 0) { A.Add($"  [grey]No QAS rows found for any of the last 30 days; it is published some time after the day ends[/]"); qasTable = new Lines(""); }
        else
        {
            double pos = d.Qas.Where(x => x.BmUnitApplicableBalancingServicesVolume > 0).Sum(x => x.BmUnitApplicableBalancingServicesVolume), neg = d.Qas.Where(x => x.BmUnitApplicableBalancingServicesVolume < 0).Sum(x => x.BmUnitApplicableBalancingServicesVolume);
            A.Add($"  Settlement day [bold]{d.QasDate:yyyy-MM-dd}[/]: {d.Qas.Select(x => x.BmUnit ?? x.NationalGridBmUnit).Distinct().Count()} units, {d.Qas.Length} rows, positive {N0(pos)} MWh, negative {N0(neg)} MWh");
            var byP = d.Qas.GroupBy(x => x.SettlementPeriod).Select(g => new ChartPt(g.Key, g.Sum(x => x.BmUnitApplicableBalancingServicesVolume))).ToList();
            int periods = SettlementTime.PeriodsInDay(d.QasDate); int cw = Math.Max(40, (w >= 170 ? w / 2 : w) - 14);
            A.AddRange(Chart.Plot("Net balancing services volume per half-hour", "MWh", byP, 1, periods + 1, cw, 5, x => N0(x), Chart.PeriodTicks(d.QasDate, periods, cw), v => v >= 0 ? "green" : "orange1", null, null, 1));
            var t = NewTable("BM unit", "Name", "Rows", "Total MWh", "Largest half-hour MWh");
            foreach (var g in d.Qas.GroupBy(x => x.BmUnit ?? x.NationalGridBmUnit ?? "?").OrderByDescending(g => Math.Abs(g.Sum(x => x.BmUnitApplicableBalancingServicesVolume))).Take(Math.Clamp(h - 50, 4, 10)))
            {
                _f.BmuById.TryGetValue(g.Key, out var b);
                t.AddRow(Esc(g.Key), Esc(Trunc(b?.BmUnitName, 26)), g.Count().ToString(), F(g.Sum(x => x.BmUnitApplicableBalancingServicesVolume), 1), F(g.MaxBy(x => Math.Abs(x.BmUnitApplicableBalancingServicesVolume))!.BmUnitApplicableBalancingServicesVolume, 1));
            }
            qasTable = t;
        }
        var B = new List<string> { $"[bold underline]Non-BM balancing service actions today (DISBSAD, by service)[/] [grey]{d.Dis.Length} actions since midnight[/]" };
        var st = NewTable("Service", "Actions", "Volume MWh", "Cost £", "Average £/MWh");
        foreach (var g in d.Dis.GroupBy(x => x.Service ?? "(none)").OrderByDescending(g => Math.Abs(g.Sum(x => x.Cost))))
        {
            double vol = g.Sum(x => Math.Abs(x.Volume)), cost = g.Sum(x => x.Cost);
            st.AddRow(Esc(g.Key), g.Count().ToString(), F(g.Sum(x => x.Volume), 1), Gbp(cost, 0), vol > 0 ? Gbp(cost / vol) : "-");
        }
        var C = new List<string> { $"[bold underline]Unit dynamic parameters, half-hour {d.Period}[/] [grey](BM units' own declared limits and notice times; value is the published level, period, volume or notice)[/]" };
        var dt = NewTable("Parameter", "Name", "Field", "Units reporting", "Lowest", "Median", "Highest");
        foreach (var (code, name, field) in DynNames)
        {
            var v = d.Dyn.Where(x => x.Dataset == code).GroupBy(x => x.BmUnit ?? x.NationalGridBmUnit).Select(g => g.OrderByDescending(x => x.Time).First().Value).ToList();
            dt.AddRow(code, name, field, v.Count.ToString(), v.Count == 0 ? "-" : N0(v.Min()), v.Count == 0 ? "-" : N0(Median(v)), v.Count == 0 ? "-" : N0(v.Max()));
        }
        var rt = NewTable("Parameter", "Name", "Units reporting", "Rate 1 lowest", "Rate 1 median", "Rate 1 highest");
        foreach (var (code, name) in RateNames)
        {
            var v = d.Rates.Where(x => x.Dataset == code).GroupBy(x => x.BmUnit ?? x.NationalGridBmUnit).Select(g => g.OrderByDescending(x => x.Time).First().Rate1).ToList();
            rt.AddRow(code, name, v.Count.ToString(), v.Count == 0 ? "-" : F(v.Min(), 1), v.Count == 0 ? "-" : F(Median(v), 1), v.Count == 0 ? "-" : F(v.Max(), 1));
        }
        var note = new Lines("[yellow]Not available from Elexon Insights:[/] dynamic containment, regulation and moderation service volumes, prices and holdings are not in the Insights API. The tables below are the closest published sources: QAS (applicable balancing services volume), DISBSAD service actions, and the BM unit dynamic and ramp-rate parameters.");
        IRenderable left = new Rows(new Lines(string.Join("\n", A)), qasTable, new Lines(string.Join("\n", B)), st);
        IRenderable right = new Rows(new Lines(string.Join("\n", C)), dt, new Lines("[bold]Ramp rates[/] [grey](rate 1 as published; elbows and further rates are in the raw capture)[/]"), rt);
        IRenderable body;
        if (w >= 170) { var g = new Grid().AddColumn().AddColumn(); g.AddRow(left, right); body = g; } else body = new Rows(left, right);
        string sub = "source: Elexon balancing/nonbm/volumes (QAS), datasets/DISBSAD, balancing/dynamic/all, balancing/dynamic/rates/all" + (d.Note != null ? $" · PARTIAL: {d.Note}" : "") + (Svc.Error != null ? $" · ERROR {Svc.Error}" : "");
        return Box("Balancing services and dynamic parameters", sub, new Rows(note, body), Svc.Error != null);
    }
}
