using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record ForecastData(DateOnly Date, WindSolar[] Actual, WindSolar[] DayAhead, WindFor[] WindFor,
    DemandForecast[] First, DemandForecast[] Latest, string? Note);

/// <summary>Screen 0: wind and solar actual (AGWS, B1630) against the day-ahead forecast (DGWS, B1440) with the error,
/// and national / transmission demand outturn (INDO, ITSDO) against the NDF/TSDF forecasts with the error.</summary>
public sealed class ForecastsScreen : IScreen
{
    readonly Feeds _f;
    public Feed<ForecastData> Fc { get; }

    public ForecastsScreen(Feeds f)
    {
        _f = f; Feed<ForecastData> self = null!;
        self = Fc = new Feed<ForecastData>(async ct =>
        {
            var now = DateTime.UtcNow; var d = SettlementTime.LocalDate(now); var mid = SettlementTime.MidnightUtc(d); var end = SettlementTime.MidnightUtc(d.AddDays(1));
            var notes = new List<string>(); int added = 0;
            async Task<T[]> Try<T>(string name, Func<Task<IReadOnlyList<Rec<T>>>> get, string dataset)
            {
                try
                {
                    var rows = await get();
                    foreach (var r in rows) if (f.Store.IsNew(dataset, r.Raw, now)) added++;
                    return rows.Select(r => r.V).ToArray();
                }
                catch (Exception e) when (e is not OperationCanceledException) { notes.Add(name + ": " + e.Message); return Array.Empty<T>(); }
            }
            var actual = await Try("AGWS", () => f.Api.WindSolarActualAsync(mid, now.AddHours(1), ct), "AGWS");
            var dayAhead = await Try("DGWS", () => f.Api.WindSolarDayAheadAsync(mid, end, ct), "DGWS");
            var wf = (await Try("WINDFOR", () => f.Api.WindForecastAsync(ct), "WINDFOR")).Where(x => x.StartTime >= mid && x.StartTime < end).ToArray();
            var first = await Try("NDF/TSDF earliest", () => f.Api.DemandForecastAsync(true, mid, end, ct), "NDF_EARLIEST");
            var latest = await Try("NDF/TSDF latest", () => f.Api.DemandForecastAsync(false, mid, end, ct), "NDF_LATEST");
            f.Store.Flush();
            if (notes.Count == 5) throw new InvalidOperationException(notes[0]);
            if (added > 0) self.LastNewAt = now;
            self.Newest = actual.Length == 0 ? null : actual.Max(a => a.StartTime).AddMinutes(30);
            return (new ForecastData(d, actual, dayAhead, wf, first.Where(x => x.Boundary is null or "N").ToArray(), latest.Where(x => x.Boundary is null or "N").ToArray(),
                notes.Count == 0 ? null : string.Join("; ", notes)), self.Newest);
        }) { Name = "Forecasts", Source = "AGWS, DGWS, WINDFOR, NDF/TSDF", Every = TimeSpan.FromSeconds(300) };
    }

    public string Title => "Forecasts";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => new Feed[] { Fc };
    public void Key(ConsoleKeyInfo k) { }
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    static bool IsWind(WindSolar x) => x.PsrType != null && x.PsrType.StartsWith("Wind", StringComparison.OrdinalIgnoreCase);
    static bool IsSolar(WindSolar x) => x.PsrType != null && x.PsrType.StartsWith("Solar", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sum of the quantities per settlement period (latest publication per start time and PSR type).</summary>
    static SortedDictionary<int, double> ByPeriod(IEnumerable<WindSolar> rows, Func<WindSolar, bool> pick) =>
        new(rows.Where(pick).GroupBy(r => (r.StartTime, r.PsrType)).Select(g => g.OrderByDescending(r => r.PublishTime).First())
            .GroupBy(r => r.SettlementPeriod).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity)));

    public IRenderable Render(int w, int h)
    {
        var d = Fc.Data;
        if (d == null) return Box("Forecasts", "source: Elexon AGWS, DGWS, WINDFOR, NDF, TSDF", new Lines(Fc.Error != null ? $"[red]! {Esc(Fc.Error)}[/]" : "[grey]loading...[/]"));
        var date = d.Date; var mid = SettlementTime.MidnightUtc(date); int periods = SettlementTime.PeriodsInDay(date); double span = periods * 30;
        bool side = w >= 170; int cw = side ? w / 2 - 10 : w - 8; int ch = Math.Clamp(side ? (h - 26) / 2 : (h - 30) / 4, 4, 9);
        var ticks = Chart.TimeTicks(mid, mid.AddMinutes(span), cw);
        ChartPt X(DateTime t, double v) => new((t - mid).TotalMinutes, v);
        string e(double v) => (v >= 0 ? "+" : "") + N0(v);

        // ---- wind and solar -------------------------------------------------------------------------------------
        var windA = ByPeriod(d.Actual, IsWind); var windF = ByPeriod(d.DayAhead, IsWind);
        var solA = ByPeriod(d.Actual, IsSolar); var solF = ByPeriod(d.DayAhead, IsSolar);
        ChartPt P(int p, double v) => X(SettlementTime.PeriodStartUtc(date, p), v);
        var L = new List<string> { "[bold underline]Wind and solar: actual against day-ahead forecast[/]" };
        var ws = new List<OverlaySeries> { new("actual (B1630)", "green", '●', windA.Select(kv => P(kv.Key, kv.Value)).ToList()),
                                           new("day-ahead forecast (B1440)", "cyan", '○', windF.Select(kv => P(kv.Key, kv.Value)).ToList()) };
        if (d.WindFor.Length > 0) ws.Add(new("WINDFOR (visible wind farms)", "magenta", '·', d.WindFor.Select(x => X(x.StartTime, x.Generation)).ToList()));
        var fuel = _f.FuelToday;
        if (fuel != null) ws.Add(new("FUELINST WIND (metered, 5 min)", "yellow", '∙', fuel.Snaps.Where(s => s.Mw.ContainsKey("WIND")).Select(s => X(s.T, s.Mw["WIND"])).ToList()));
        L.AddRange(Overlay.Plot("Wind generation, onshore + offshore", "MW", ws, 0, span, cw, ch, x => N0(x), ticks, 30, 0, null, "B1630 and B1440 include estimated embedded wind"));
        var ss = new List<OverlaySeries> { new("actual (B1630)", "green", '●', solA.Select(kv => P(kv.Key, kv.Value)).ToList()), new("day-ahead forecast (B1440)", "cyan", '○', solF.Select(kv => P(kv.Key, kv.Value)).ToList()) };
        L.AddRange(Overlay.Plot("Solar generation", "MW", ss, 0, span, cw, Math.Max(3, ch - 1), x => N0(x), ticks, 30, 0));

        // live error
        L.Add("[bold]Live error[/] [grey](actual minus forecast; positive = more than forecast)[/]");
        int lastA = windA.Count == 0 ? 0 : windA.Keys.Max();
        if (lastA > 0 && windF.TryGetValue(lastA, out var fw))
        {
            double aw = windA[lastA], err = aw - fw; double pc = fw != 0 ? 100 * err / fw : 0;
            L.Add($"  Wind, half-hour {lastA} ({Hm(SettlementTime.PeriodStartUtc(date, lastA))}): actual {N0(aw)} MW, forecast {N0(fw)} MW, error [bold {(Math.Abs(pc) > 15 ? "red" : Math.Abs(pc) > 7 ? "yellow" : "green")}]{e(err)} MW ({(pc >= 0 ? "+" : "")}{pc:0.0}%)[/]");
        }
        else L.Add("  [grey]Wind: no actual published yet for a half-hour that has a forecast[/]");
        int lastS = solA.Count == 0 ? 0 : solA.Keys.Max();
        if (lastS > 0 && solF.TryGetValue(lastS, out var fs)) L.Add($"  Solar, half-hour {lastS}: actual {N0(solA[lastS])} MW, forecast {N0(fs)} MW, error {e(solA[lastS] - fs)} MW");
        var curSnap = fuel?.Snaps.LastOrDefault(s => s.Mw.ContainsKey("WIND"));
        var wfNow = curSnap == null ? null : d.WindFor.OrderBy(x => Math.Abs((x.StartTime.AddMinutes(30) - curSnap.Value.T).TotalMinutes)).FirstOrDefault(x => x.StartTime <= curSnap.Value.T && curSnap.Value.T < x.StartTime.AddMinutes(30));
        if (curSnap != null && wfNow != null)
            L.Add($"  Metered wind now {N0(curSnap.Value.Mw["WIND"])} MW at {Hm(curSnap.Value.T)} against WINDFOR {N0(wfNow.Generation)} MW for the half-hour: error {e(curSnap.Value.Mw["WIND"] - wfNow.Generation)} MW [grey](both cover wind farms visible to the system operator)[/]");
        bool narrow = w < 220;   // below 220 columns each half of the screen is under 110 cells wide: fewer, shorter columns
        var wt = narrow ? NewTable("Per", "Starts", "Wind MW", "Forecast MW", "Error MW", "Error %")
                        : NewTable("Half-hour", "Starts", "Wind actual MW", "Wind forecast MW", "Error MW", "Error %", "Solar actual MW", "Solar forecast MW", "Error MW");
        int rows = Math.Clamp(h - 2 * ch - 22, 3, 12);
        foreach (var p in windA.Keys.OrderByDescending(x => x).Take(rows))
        {
            bool hf = windF.TryGetValue(p, out var f1); bool sf = solA.ContainsKey(p) && solF.ContainsKey(p);
            var cells = new List<string> { p.ToString(), Hm(SettlementTime.PeriodStartUtc(date, p)), N0(windA[p]), hf ? N0(f1) : "-", hf ? e(windA[p] - f1) : "-", hf && f1 != 0 ? $"{100 * (windA[p] - f1) / f1:+0.0;-0.0}%" : "-" };
            if (!narrow) cells.AddRange(new[] { solA.TryGetValue(p, out var sa) ? N0(sa) : "-", solF.TryGetValue(p, out var sf1) ? N0(sf1) : "-", sf ? e(solA[p] - solF[p]) : "-" });
            wt.AddRow(cells.ToArray());
        }
        IRenderable windPanel = new Rows(new Lines(string.Join("\n", L)), wt);

        // ---- demand ------------------------------------------------------------------------------------------------
        var D = new List<string> { "[bold underline]Demand: outturn against forecast[/]" };
        var dem = _f.Demand.Data?.Rows ?? Array.Empty<DemandOutturn>();
        var firstBy = d.First.GroupBy(x => x.SettlementPeriod).ToDictionary(g => g.Key, g => g.OrderBy(x => x.PublishTime).First());
        var latestBy = d.Latest.GroupBy(x => x.SettlementPeriod).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.PublishTime).First());
        var nat = new List<OverlaySeries>
        {
            new("outturn (INDO)", "green", '●', dem.Where(x => x.InitialDemandOutturn != null).Select(x => P(x.SettlementPeriod, x.InitialDemandOutturn!.Value)).ToList()),
            new("first forecast (NDF earliest)", "cyan", '○', firstBy.Where(kv => kv.Value.NationalDemand != null).Select(kv => P(kv.Key, kv.Value.NationalDemand!.Value)).ToList()),
            new("latest forecast (NDF)", "magenta", '·', latestBy.Where(kv => kv.Value.NationalDemand != null).Select(kv => P(kv.Key, kv.Value.NationalDemand!.Value)).ToList()),
        };
        D.AddRange(Overlay.Plot("National demand (NDF against INDO)", "MW", nat, 0, span, cw, ch, x => N0(x), ticks, 30));
        var tsd = new List<OverlaySeries>
        {
            new("outturn (ITSDO)", "green", '●', dem.Where(x => x.InitialTransmissionSystemDemandOutturn != null).Select(x => P(x.SettlementPeriod, x.InitialTransmissionSystemDemandOutturn!.Value)).ToList()),
            new("first forecast (TSDF earliest)", "cyan", '○', firstBy.Where(kv => kv.Value.TransmissionSystemDemand != null).Select(kv => P(kv.Key, kv.Value.TransmissionSystemDemand!.Value)).ToList()),
            new("latest forecast (TSDF)", "magenta", '·', latestBy.Where(kv => kv.Value.TransmissionSystemDemand != null).Select(kv => P(kv.Key, kv.Value.TransmissionSystemDemand!.Value)).ToList()),
        };
        D.AddRange(Overlay.Plot("Transmission system demand (TSDF against ITSDO)", "MW", tsd, 0, span, cw, Math.Max(3, ch - 1), x => N0(x), ticks, 30));
        D.Add("[bold]Forecast error[/] [grey](outturn minus forecast; positive = demand higher than forecast; first forecast = earliest published for that half-hour)[/]");
        var dt = narrow ? NewTable("Per", "Starts", "Outturn MW", "First fc MW", "Error MW", "Error %")
                        : NewTable("Half-hour", "Starts", "Outturn MW", "First forecast MW", "Error MW", "Error %", "Latest forecast MW", "Error MW");
        foreach (var x in dem.Where(x => x.InitialDemandOutturn != null).OrderByDescending(x => x.SettlementPeriod).Take(Math.Clamp(h - 2 * ch - 22, 3, 12)))
        {
            double o = x.InitialDemandOutturn!.Value; bool hf = firstBy.TryGetValue(x.SettlementPeriod, out var f1) && f1.NationalDemand != null; bool hl = latestBy.TryGetValue(x.SettlementPeriod, out var l1) && l1.NationalDemand != null;
            var cells = new List<string> { x.SettlementPeriod.ToString(), Hm(x.StartTime), N0(o), hf ? N0(f1!.NationalDemand!.Value) : "-", hf ? e(o - f1!.NationalDemand!.Value) : "-",
                hf && f1!.NationalDemand != 0 ? $"{100 * (o - f1.NationalDemand!.Value) / f1.NationalDemand.Value:+0.0;-0.0}%" : "-" };
            if (!narrow) cells.AddRange(new[] { hl ? N0(l1!.NationalDemand!.Value) : "-", hl ? e(o - l1!.NationalDemand!.Value) : "-" });
            dt.AddRow(cells.ToArray());
        }
        IRenderable demPanel = new Rows(new Lines(string.Join("\n", D)), dt);

        IRenderable body;
        if (side) { var g = new Grid().AddColumn().AddColumn(); g.AddRow(windPanel, demPanel); body = g; }
        else body = new Rows(windPanel, demPanel);
        string sub = (Fc.Newest is { } nw ? $"source: Elexon AGWS latest half-hour ends {Hms(nw)}" : "source: Elexon AGWS") + " · DGWS, WINDFOR, NDF, TSDF · polled every 5 min" + (d.Note != null ? $" · PARTIAL: {d.Note}" : "") + (Fc.Error != null ? $" · ERROR {Fc.Error}" : "");
        return Box("Forecasts against actuals", sub, body, Fc.Error != null);
    }
}
