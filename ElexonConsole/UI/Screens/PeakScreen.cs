using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record PeakData(DayPeak[] Indicative, DayPeak[] Triad, DemandForecast[] DayAhead, DailyDemandForecast[] Daily, string? Note);

/// <summary>Triad / peak watch: flags forecast half-hours likely to be among the season's three highest transmission
/// system demand peaks, using the day-ahead forecast (TSDF), the 14-day forecast (TSDFD), the margin forecasts and the
/// indicative peaks so far this season. An indication, not the official determination.</summary>
public sealed class PeakScreen : IScreen
{
    readonly Feeds _f;
    public Feed<PeakData> Peak { get; }

    public PeakScreen(Feeds f)
    {
        _f = f; Feed<PeakData> self = null!;
        self = Peak = new Feed<PeakData>(async ct =>
        {
            var now = DateTime.UtcNow; var notes = new List<string>(); int added = 0;
            async Task<T[]> Try<T>(string name, Func<Task<IReadOnlyList<Rec<T>>>> get, string dataset)
            {
                try { var rows = await get(); foreach (var r in rows) if (f.Store.IsNew(dataset, r.Raw, now)) added++; return rows.Select(r => r.V).ToArray(); }
                catch (Exception e) when (e is not OperationCanceledException) { notes.Add(name + ": " + e.Message); return Array.Empty<T>(); }
            }
            var ind = await Try("indicative peaks", () => f.Api.IndicativePeaksAsync(ct), "PEAK_INDICATIVE");
            var tri = await Try("triad peaks", () => f.Api.TriadPeaksAsync(ct), "PEAK_TRIAD");
            var da = await Try("day-ahead forecast", () => f.Api.DemandDayAheadAsync(ct), "NDF_TSDF");
            var daily = await Try("14-day forecast", () => f.Api.DemandDailyAsync(ct), "NDFD_TSDFD");
            f.Store.Flush();
            if (notes.Count == 4) throw new InvalidOperationException(notes[0]);
            if (added > 0) self.LastNewAt = now;
            DayPeak ToPeak(DemandPeak p) => new(DateOnly.Parse(p.SettlementDate), p.SettlementPeriod, p.Demand);
            self.Newest = da.Length == 0 ? null : da.Max(x => x.PublishTime);
            return (new PeakData(ind.Select(ToPeak).ToArray(), tri.Select(ToPeak).ToArray(), da.Where(x => x.Boundary is null or "N").ToArray(), daily, notes.Count == 0 ? null : string.Join("; ", notes)), self.Newest);
        }) { Name = "Peak watch", Source = "peak/indicative, peak/triad, NDF/TSDF, NDFD/TSDFD", Every = TimeSpan.FromSeconds(300) };
    }

    public string Title => "Peak";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => new Feed[] { Peak };
    public void Key(ConsoleKeyInfo k) { }
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    static string Flag(TriadWatch.Level l) => l switch { TriadWatch.Level.Likely => "[bold red]LIKELY[/]", TriadWatch.Level.Close => "[yellow]close[/]", _ => "" };

    public IRenderable Render(int w, int h)
    {
        var d = Peak.Data;
        if (d == null) return Box("Peak watch", "source: Elexon peak/indicative, NDF, TSDF", new Lines(Peak.Error != null ? $"[red]! {Esc(Peak.Error)}[/]" : "[grey]loading...[/]"));
        var now = DateTime.UtcNow; var today = SettlementTime.LocalDate(now);
        var triads = TriadWatch.Select(d.Indicative); var th = TriadWatch.Threshold(triads);
        var lolp = (_f.Margin.Data?.Lolp ?? Array.Empty<Lolp>()).ToDictionary(l => l.StartTime, l => l.DeratedMargin);
        var daily = (_f.Margin.Data?.Daily ?? Array.Empty<DailyMargin>()).ToDictionary(m => DateOnly.FromDateTime(m.ForecastDate), m => m.Margin);
        var L = new List<string>();
        L.Add(TriadWatch.InSeason(today) ? "[bold]Triad season (November to February) is in progress[/]" : "[grey]Outside the Triad season (November to February): flags are off, the lists below show the latest season published[/]");
        L.Add("[bold]Highest three days so far[/] [grey](indicative operational peaks, days at least 10 clear days apart)[/]");
        if (triads.Count == 0) L.Add("  [grey]none yet[/]");
        for (int i = 0; i < triads.Count; i++) L.Add($"  {i + 1}. {triads[i].Date:ddd dd MMM} half-hour {triads[i].Period} ({Hm(SettlementTime.PeriodStartUtc(triads[i].Date, triads[i].Period))})  [bold]{N0(triads[i].Mw)} MW[/]");
        if (d.Triad.Length > 0) L.Add($"[grey]Elexon triad list: {string.Join(", ", d.Triad.OrderByDescending(x => x.Mw).Select(x => $"{x.Date:dd MMM} {N0(x.Mw)}"))}[/]");
        L.Add(th is { } t ? $"[bold]Third highest (threshold)[/] {N0(t)} MW. A forecast half-hour is [bold red]LIKELY[/] when it would enter the top three, [yellow]close[/] when within {(int)(TriadWatch.CloseFraction * 100)}% of the threshold; close becomes likely when the derated margin is at or below {N0(TriadWatch.TightMarginMw)} MW."
            : "[grey]Fewer than three Triad days so far: every forecast half-hour in season would enter, so only the peak of each day is flagged[/]");
        var cur = _f.Demand.Data?.Rows.Where(r => r.InitialTransmissionSystemDemandOutturn != null).ToArray();
        if (cur is { Length: > 0 }) { var mx = cur.MaxBy(r => r.InitialTransmissionSystemDemandOutturn)!; L.Add($"[bold]Today so far[/] highest outturn {N0(mx.InitialTransmissionSystemDemandOutturn!.Value)} MW at half-hour {mx.SettlementPeriod}" + (th is { } t2 ? $" ({100 * mx.InitialTransmissionSystemDemandOutturn!.Value / t2:0}% of the threshold)" : "")); }

        // forecast half-hours
        var fc = d.DayAhead.Where(x => x.TransmissionSystemDemand != null && x.StartTime >= now.AddMinutes(-30)).OrderBy(x => x.StartTime).ToList();
        DayPeak P(DemandForecast x) => new(DateOnly.FromDateTime(SettlementTime.ToLocal(x.StartTime)), x.SettlementPeriod, x.TransmissionSystemDemand!.Value);
        var dayMax = fc.GroupBy(x => SettlementTime.LocalDate(x.StartTime)).ToDictionary(g => g.Key, g => g.Max(x => x.TransmissionSystemDemand!.Value));
        var rowsFc = fc.Select(x => (X: x, Pk: P(x), Mg: lolp.TryGetValue(x.StartTime, out var m) ? (double?)m : null)).ToList();
        // a half-hour counts as a candidate when it is the highest of its day or would enter the top three
        var cand = rowsFc.Select(r => (r.X, r.Pk, r.Mg, Lvl: TriadWatch.Flag(d.Indicative, triads, r.Pk, r.Mg), IsDayMax: r.Pk.Mw >= dayMax[SettlementTime.LocalDate(r.X.StartTime)]))
            .Where(r => r.IsDayMax || r.Lvl != TriadWatch.Level.None).OrderByDescending(r => r.Pk.Mw).Take(Math.Clamp(h - 36, 4, 12)).ToList();
        var ft = NewTable("Half-hour starts", "Per", "Forecast MW", "% of 3rd", "Margin MW", "Flag");
        foreach (var r in cand)
            ft.AddRow(SettlementTime.ToLocal(r.X.StartTime).ToString("ddd dd MMM HH:mm"), r.X.SettlementPeriod.ToString(), N0(r.Pk.Mw), th is { } t3 ? $"{100 * r.Pk.Mw / t3:0}%" : "-",
                r.Mg is { } mg ? (mg <= TriadWatch.TightMarginMw ? $"[red]{N0(mg)}[/]" : N0(mg)) : "[grey]not published[/]", Flag(r.Lvl));
        var pts = fc.Select(x => new ChartPt((x.StartTime - SettlementTime.MidnightUtc(today)).TotalMinutes, x.TransmissionSystemDemand!.Value)).ToList();
        var mid = SettlementTime.MidnightUtc(today); int cw = Math.Max(40, (w >= 170 ? w / 2 : w) - 14);
        var series = new List<OverlaySeries> { new("forecast transmission system demand (TSDF)", "cyan", '●', pts) };
        if (th is { } t4 && pts.Count > 0) series.Add(new("third highest so far", "red", '─', Enumerable.Range(0, 48).Select(i => new ChartPt(i * 60.0, t4)).ToList()));
        var chart = Overlay.Plot("Forecast demand, now to tomorrow", "MW", series, Math.Max(0, (now - mid).TotalMinutes - 30), 2880, cw, Math.Clamp(h / 6, 4, 8), x => N0(x),
            Chart.TimeTicks(mid, mid.AddDays(2), cw), 30);

        // 14-day
        var dt = NewTable("Date", "Forecast MW", "% of 3rd", "Margin MW", "Flag");
        foreach (var x in d.Daily.Where(x => x.TransmissionSystemDemand != null).OrderBy(x => x.ForecastDate))
        {
            var dd = DateOnly.FromDateTime(x.ForecastDate); var pk = new DayPeak(dd, 0, x.TransmissionSystemDemand!.Value);
            double? mg = daily.TryGetValue(dd, out var m) ? m : null;
            dt.AddRow(dd.ToString("ddd dd MMM"), N0(pk.Mw), th is { } t5 ? $"{100 * pk.Mw / t5:0}%" : "-", mg is { } m2 ? (m2 <= TriadWatch.TightMarginMw ? $"[red]{N0(m2)}[/]" : N0(m2)) : "-", Flag(TriadWatch.Flag(d.Indicative, triads, pk, mg)));
        }
        IRenderable left = new Rows(new Lines(string.Join("\n", L)), new Lines("[bold]Forecast half-hours most likely to peak[/] [grey](each day's highest, plus any that would enter the top three)[/]"), ft);
        IRenderable right = new Rows(new Lines(string.Join("\n", chart)), new Lines("[bold]Next days[/] [grey](daily forecast TSDFD as published, OCNMFD2 margin)[/]"), dt);
        IRenderable body;
        if (w >= 170) { var g = new Grid().AddColumn().AddColumn(); g.AddRow(left, right); body = g; } else body = new Rows(left, right);
        string sub = $"source: Elexon demand/peak/indicative and /triad, NDF and TSDF day-ahead, NDFD and TSDFD, LOLPDRM, OCNMFD2 · an indication from published forecasts, not the official Triad determination" + (d.Note != null ? $" · PARTIAL: {d.Note}" : "");
        return Box("Triad and peak watch", sub, body, Peak.Error != null);
    }
}
