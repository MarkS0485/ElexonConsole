using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using ElexonConsole.Elexon;
using ElexonConsole.UI;

namespace ElexonConsole.Metrics;

/// <summary>One settlement day of balancing money, by half-hour. Signs are Elexon's: a BM unit cashflow (EBOCF) is volume x price paid to the unit,
/// so accepted offers are positive (the system pays for more output) and accepted bids are mostly negative (the unit pays to cut output; a bid at a
/// negative price, typically wind, is positive). DISBSAD cost is the published cost of non-BM balancing actions. Spend = offers + bids + DISBSAD.
/// Indicative, from the latest calculation run when fetched; later settlement runs are not re-read for a cached day.</summary>
public sealed class FinDay
{
    public DateOnly Date { get; }
    public int Periods { get; }
    public double[] Offer, Bid, Dis, Ssp, Niv;
    public bool[] Published;
    /// <summary>Net cashflow (offer + bid) per unit and period.</summary>
    public Dictionary<string, double[]> Units { get; } = new(StringComparer.Ordinal);

    public FinDay(DateOnly d)
    {
        Date = d; Periods = SettlementTime.PeriodsInDay(d);
        Offer = new double[Periods]; Bid = new double[Periods]; Dis = new double[Periods]; Ssp = Enumerable.Repeat(double.NaN, Periods).ToArray(); Niv = Enumerable.Repeat(double.NaN, Periods).ToArray(); Published = new bool[Periods];
    }

    public double Spend(int i) => Offer[i] + Bid[i] + Dis[i];
    public int PublishedCount => Published.Count(x => x);
    public bool Complete => PublishedCount == Periods;
    /// <summary>Spend over periods 1..n (n clamped), counting only published periods.</summary>
    public double SpendTo(int n) { double s = 0; for (int i = 0; i < Math.Min(n, Periods); i++) if (Published[i]) s += Spend(i); return s; }
    public double Total => SpendTo(Periods);

    // ---- CSV cache: fin/fin-yyyy-MM-dd.csv (per period) and fin/fin-units-yyyy-MM-dd.csv (per unit and period, non-zero only) ----
    public static string PathOf(string dataDir, DateOnly d) => Path.Combine(dataDir, "fin", $"fin-{d:yyyy-MM-dd}.csv");
    static string UnitsPath(string dataDir, DateOnly d) => Path.Combine(dataDir, "fin", $"fin-units-{d:yyyy-MM-dd}.csv");

    public void Save(string dataDir)
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(dataDir, "fin"));
            var sb = new StringBuilder("settlement_date,period,offer_cashflow_gbp,bid_cashflow_gbp,disbsad_cost_gbp,spend_gbp,system_sell_price_gbp_per_mwh,niv_mwh,published\n");
            for (int i = 0; i < Periods; i++)
                sb.Append(CultureInfo.InvariantCulture, $"{Date:yyyy-MM-dd},{i + 1},{Offer[i]:0.##},{Bid[i]:0.##},{Dis[i]:0.##},{Spend(i):0.##},{(double.IsNaN(Ssp[i]) ? "" : Ssp[i].ToString("0.##", CultureInfo.InvariantCulture))},{(double.IsNaN(Niv[i]) ? "" : Niv[i].ToString("0.##", CultureInfo.InvariantCulture))},{(Published[i] ? "true" : "false")}\n");
            File.WriteAllText(PathOf(dataDir, Date), sb.ToString());
            var su = new StringBuilder("settlement_date,unit,period,net_cashflow_gbp\n");
            foreach (var (u, v) in Units) for (int i = 0; i < v.Length; i++) if (v[i] != 0) su.Append(CultureInfo.InvariantCulture, $"{Date:yyyy-MM-dd},{u},{i + 1},{v[i]:0.##}\n");
            File.WriteAllText(UnitsPath(dataDir, Date), su.ToString());
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static FinDay? Load(string dataDir, DateOnly d)
    {
        var p = PathOf(dataDir, d); if (!File.Exists(p)) return null;
        try
        {
            var f = new FinDay(d); double D(string s) => s.Length == 0 ? double.NaN : double.Parse(s, CultureInfo.InvariantCulture);
            foreach (var line in File.ReadLines(p).Skip(1))
            {
                var c = line.Split(','); if (c.Length < 9) continue; int i = int.Parse(c[1], CultureInfo.InvariantCulture) - 1; if (i < 0 || i >= f.Periods) continue;
                f.Offer[i] = D(c[2]); f.Bid[i] = D(c[3]); f.Dis[i] = D(c[4]); f.Ssp[i] = D(c[6]); f.Niv[i] = D(c[7]); f.Published[i] = c[8] == "true";
            }
            var up = UnitsPath(dataDir, d);
            if (File.Exists(up))
                foreach (var line in File.ReadLines(up).Skip(1))
                {
                    var c = line.Split(','); if (c.Length < 4) continue; int i = int.Parse(c[2], CultureInfo.InvariantCulture) - 1; if (i < 0 || i >= f.Periods) continue;
                    if (!f.Units.TryGetValue(c[1], out var arr)) f.Units[c[1]] = arr = new double[f.Periods]; arr[i] = D(c[3]);
                }
            return f;
        }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>A top unit by today's spend (the watchlist).</summary>
public sealed record FinMover(string Unit, string Name, string Fuel, double Gbp, double Mwh, double SharePct, double? VsYesterday, double[] ByPeriod)
{
    public double? GbpPerMwh => Math.Abs(Mwh) > 0.5 ? Gbp / Mwh : null;
}

/// <summary>Everything the Financials tab and screen show. "So far" figures use published periods only; pending periods are counted, never treated as zero.</summary>
public sealed record FinReport(DateOnly Date, DateTime NowUtc, int CurrentPeriod, int LastPublished, int Pending, FinDay Today, FinDay? Yesterday, FinDay? LastWeek, IReadOnlyList<FinDay> History,
    double TodaySoFar, double? YesterdayTotal, double? YesterdaySameTime, double? Avg7, double? Avg7SameTime, double? Mtd, int MtdDays, int MtdDaysWanted,
    double? Estimate, double? EstimateLow, double? EstimateHigh, string EstimateNote, double[]? ProjectedCum, double[]? ProjectedLow, double[]? ProjectedHigh,
    double? CostPerMwh, double? AvgSsp, double? NivNow, double AcceptedMwh, double[] PeriodMwh, IReadOnlyList<FinMover> Movers, IReadOnlyList<(string Fuel, double Gbp)> Fuels, string Headline, IReadOnlyList<string> Notes);

/// <summary>Loads and keeps the balancing money. Today: the per-period EBOCF cashflow endpoints (small, fast; all published periods on the first call, then the
/// newest few again every refresh for late revisions) plus DISBSAD and system prices. Earlier days: read from the fin/ CSV cache, or backfilled in the
/// background one day at a time (yesterday and the same weekday last week first, then the rest of the last 7 days, then the month to date), each
/// day then cached. All calls go through the shared client (request counts, back-off and rate-limit handling, capture).</summary>
public sealed class FinancialsService
{
    readonly Feeds _f; readonly string _dir; FinDay? _today; readonly ConcurrentDictionary<DateOnly, FinDay> _hist = new(); Task? _backfill; string? _backfillError;
    /// <summary>Periods of today that must be published before the day is extrapolated.</summary>
    public const int MinPeriodsForEstimate = 6;
    public FinancialsService(Feeds feeds, string dataDir) { _f = feeds; _dir = dataDir; }

    async Task FetchPeriodsAsync(FinDay day, IEnumerable<int> periods, CancellationToken ct)
    {
        var now = DateTime.UtcNow; using var gate = new SemaphoreSlim(4);
        var res = await Task.WhenAll(periods.Select(async p =>
        {
            await gate.WaitAsync(ct);
            try { var o = await _f.Api.CashflowsAsync(day.Date, p, true, ct); var b = await _f.Api.CashflowsAsync(day.Date, p, false, ct); return (p, o, b); }
            finally { gate.Release(); }
        }));
        foreach (var (p, o, b) in res)
        {
            int i = p - 1; if (i < 0 || i >= day.Periods) continue;
            day.Offer[i] = o.Sum(r => r.V.TotalCashflow); day.Bid[i] = b.Sum(r => r.V.TotalCashflow); day.Published[i] = o.Count + b.Count > 0;
            foreach (var u in day.Units.Values) u[i] = 0;
            foreach (var r in o.Concat(b)) { if (r.V.BmUnit is not { } id) continue; if (!day.Units.TryGetValue(id, out var arr)) day.Units[id] = arr = new double[day.Periods]; arr[i] += r.V.TotalCashflow; }
        }
    }

    async Task FillDisAndPricesAsync(FinDay day, CancellationToken ct)
    {
        var m0 = SettlementTime.MidnightUtc(day.Date); var m1 = SettlementTime.MidnightUtc(day.Date.AddDays(1)); var now = DateTime.UtcNow;
        var dis = await _f.Api.DisbsadAsync(m0, now < m1 ? now : m1, ct);
        Array.Clear(day.Dis); foreach (var r in dis) { _f.Store.IsNew("DISBSAD", r.Raw, now); int i = r.V.SettlementPeriod - 1; if (i >= 0 && i < day.Periods) day.Dis[i] += r.V.Cost; }
        IEnumerable<SystemPrice> pr = day.Date == SettlementTime.LocalDate(now) && _f.Price.Data is { } pd ? pd.Rows : (await _f.Api.SystemPricesAsync(day.Date, null, ct)).Select(r => r.V);
        foreach (var x in pr) { int i = x.SettlementPeriod - 1; if (i >= 0 && i < day.Periods) { day.Ssp[i] = x.SystemSellPrice; day.Niv[i] = x.NetImbalanceVolume; } }
        _f.Store.Flush();
    }

    IEnumerable<DateOnly> Wanted(DateOnly today)
    {
        foreach (var k in new[] { 1, 7, 2, 3, 4, 5, 6 }) yield return today.AddDays(-k);
        for (var d = new DateOnly(today.Year, today.Month, 1); d < today.AddDays(-7); d = d.AddDays(1)) yield return d;
    }

    async Task BackfillAsync(DateOnly today, CancellationToken ct)
    {
        foreach (var d in Wanted(today))
        {
            if (_hist.ContainsKey(d)) continue;
            var cached = FinDay.Load(_dir, d);
            if (cached != null && (cached.Complete || d < today.AddDays(-2))) { _hist[d] = cached; continue; }
            var day = new FinDay(d);
            await FetchPeriodsAsync(day, Enumerable.Range(1, day.Periods), ct); await FillDisAndPricesAsync(day, ct);
            day.Save(_dir); _hist[d] = day;
            await Task.Delay(TimeSpan.FromSeconds(20), ct);   // one day at a time, spaced out
        }
    }

    /// <summary>Refreshes today and returns the report; starts (or continues) the background backfill of earlier days.</summary>
    public async Task<FinReport> RefreshAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow; var (d, cur) = SettlementTime.At(now);
        if (_today == null || _today.Date != d) { _today = new FinDay(d); _hist.Clear(); }
        int last = 0; for (int i = 0; i < _today.Periods; i++) if (_today.Published[i]) last = i + 1;
        var todo = Enumerable.Range(1, Math.Min(cur + 1, _today.Periods)).Where(p => !_today.Published[p - 1] || p >= last - 2).ToList();
        await FetchPeriodsAsync(_today, todo, ct); await FillDisAndPricesAsync(_today, ct);
        foreach (var w in Wanted(d)) if (!_hist.ContainsKey(w) && FinDay.Load(_dir, w) is { } cached && (cached.Complete || w < d.AddDays(-2))) _hist[w] = cached;   // cached days at once (file reads only)
        if (_backfill == null || _backfill.IsCompleted)
        {
            if (_backfill is { IsFaulted: true }) _backfillError = _backfill.Exception?.GetBaseException().Message;
            _backfill = Task.Run(() => BackfillAsync(d, CancellationToken.None));
        }
        return Build(now);
    }

    /// <summary>Builds the report from what is loaded (no requests).</summary>
    public FinReport Build(DateTime now)
    {
        var t = _today!; var d = t.Date; var cur = Math.Min(SettlementTime.At(now).Period, t.Periods);
        int last = 0; for (int i = 0; i < t.Periods; i++) if (t.Published[i]) last = i + 1;
        int pending = Enumerable.Range(0, Math.Min(cur, t.Periods)).Count(i => !t.Published[i]);
        _hist.TryGetValue(d.AddDays(-1), out var yd); _hist.TryGetValue(d.AddDays(-7), out var lw);
        var h7 = Enumerable.Range(1, 7).Select(k => _hist.TryGetValue(d.AddDays(-k), out var x) ? x : null).Where(x => x != null && x.PublishedCount >= x.Periods - 2).Cast<FinDay>().ToList();
        double so = t.SpendTo(last);
        double? avg7 = h7.Count > 0 ? h7.Average(x => x.Total) : null, avg7At = h7.Count > 0 ? h7.Average(x => x.SpendTo(last)) : null;
        var month = Enumerable.Range(1, d.Day - 1).Select(k => new DateOnly(d.Year, d.Month, k)).ToList();
        var mDays = month.Select(x => _hist.TryGetValue(x, out var f) ? f : null).Where(x => x != null).ToList();
        double? mtd = mDays.Count == month.Count ? mDays.Sum(x => x!.Total) + so : null;
        var notes = new List<string>();
        if (pending > 0) notes.Add($"{pending} half-hour{(pending == 1 ? "" : "s")} up to now not published yet (pending, not counted as zero).");
        if (h7.Count < 7) notes.Add($"History: {h7.Count} of the last 7 days loaded{(_backfill is { IsCompleted: false } ? "; backfilling in the background, one day at a time" : "")}.");
        if (_backfillError != null) notes.Add("Backfill stopped: " + _backfillError);
        if (mtd == null && month.Count > 0) notes.Add($"Month to date needs {month.Count - mDays.Count} more earlier day{(month.Count - mDays.Count == 1 ? "" : "s")} in the cache.");

        // ---- estimate: blended per-period profile, scaled by today's actual-to-profile ratio; range from the history's own scatter of that method ----
        double? est = null, lo = null, hi = null; string estNote; double[]? pc = null, pl = null, ph = null; int n = t.Periods;
        if (last < MinPeriodsForEstimate) estNote = $"too early: {last} of {MinPeriodsForEstimate} half-hours published";
        else if (h7.Count < 3) estNote = "waiting for at least 3 earlier days of history";
        else
        {
            var prof = new double[n];
            for (int i = 0; i < n; i++) { double m7 = h7.Where(x => i < x.Periods).Average(x => x.Spend(i)); prof[i] = lw != null && i < lw.Periods ? 0.5 * lw.Spend(i) + 0.5 * m7 : m7; }
            double pDone = prof.Take(last).Sum(), pRest = prof.Skip(last).Sum();
            if (pDone <= 0) estNote = "the history profile is not positive so far today; no ratio to scale by";
            else
            {
                double r = so / pDone, rest = r * pRest; est = so + rest;
                var errs = h7.Select(x => { double hd = Enumerable.Range(0, last).Sum(i => x.Spend(i)), hr = Enumerable.Range(last, Math.Max(0, x.Periods - last)).Sum(i => x.Spend(i)); double pr = hd / pDone * pRest; return pr != 0 ? hr - pr : 0; }).ToList();
                double eLo = errs.Min(), eHi = errs.Max(); lo = est + Math.Min(0, eLo); hi = est + Math.Max(0, eHi);
                pc = new double[n]; pl = new double[n]; ph = new double[n]; double acc = so, accP = 0;
                for (int i = 0; i < n; i++)
                {
                    if (i < last) { pc[i] = pl[i] = ph[i] = double.NaN; continue; }
                    accP += prof[i]; double frac = pRest != 0 ? accP / pRest : 1; acc = so + r * accP;
                    pc[i] = acc; pl[i] = acc + Math.Min(0, eLo) * frac; ph[i] = acc + Math.Max(0, eHi) * frac;
                }
                estNote = $"ESTIMATE: today's {last} published half-hours ran at {r:0.00}x the blended profile (same weekday last week and the {h7.Count}-day mean); the rest of the day is that profile scaled by the same ratio; the range is how far this method was out on each of those days";
            }
        }

        // ---- volumes, prices, movers ----
        double accMwh = 0; var unitMwh = new Dictionary<string, double>(StringComparer.Ordinal); var periodMwh = new double[n];
        if (SettlementTime.LocalDate(now) == d)
            foreach (var (p, (offers, bids)) in _f.BoavToday)
                foreach (var v in offers.Concat(bids)) { accMwh += Math.Abs(v.TotalVolumeAccepted); if (p >= 1 && p <= n) periodMwh[p - 1] += Math.Abs(v.TotalVolumeAccepted); if (v.BmUnit != null) unitMwh[v.BmUnit] = unitMwh.GetValueOrDefault(v.BmUnit) + v.TotalVolumeAccepted; }
        var ssp = Enumerable.Range(0, last).Select(i => t.Ssp[i]).Where(x => !double.IsNaN(x)).ToList();
        double? niv = Enumerable.Range(0, n).Reverse().Select(i => t.Niv[i]).FirstOrDefault(x => !double.IsNaN(x), double.NaN) is var nv && !double.IsNaN(nv) ? nv : null;
        double absTotal = t.Units.Values.Sum(v => Math.Abs(v.Take(last).Sum()));
        var movers = t.Units.Select(kv => (Id: kv.Key, V: kv.Value, G: kv.Value.Take(last).Sum())).Where(x => x.G != 0).OrderByDescending(x => Math.Abs(x.G)).Take(40).Select(x =>
        {
            _f.BmuById.TryGetValue(x.Id, out var b); double? vy = yd != null && yd.Units.TryGetValue(x.Id, out var ya) ? x.G - ya.Take(last).Sum() : yd != null ? x.G : null;
            return new FinMover(x.Id, Names.Station(b, x.Id), b?.FuelType ?? "-", x.G, unitMwh.GetValueOrDefault(x.Id), absTotal > 0 ? 100 * Math.Abs(x.G) / absTotal : 0, vy, x.V.Take(Math.Max(1, last)).ToArray());
        }).ToList();
        var fuels = t.Units.GroupBy(kv => _f.BmuById.TryGetValue(kv.Key, out var b) ? b.FuelType ?? "(none)" : "(not in list)").Select(g => (g.Key, g.Sum(kv => kv.Value.Take(last).Sum()))).OrderByDescending(x => Math.Abs(x.Item2)).ToList();

        string M(double v) => (v < 0 ? "-£" : "£") + (Math.Abs(v) >= 1e6 ? (Math.Abs(v) / 1e6).ToString("0.00", CultureInfo.InvariantCulture) + "m" : Math.Abs(v) >= 1e3 ? (Math.Abs(v) / 1e3).ToString("0", CultureInfo.InvariantCulture) + "k" : Math.Abs(v).ToString("0", CultureInfo.InvariantCulture));
        double? ySame = yd?.SpendTo(last);
        string head = $"Balancing has cost {M(so)} so far today (to half-hour {last})" +
            (ySame is { } ys ? $", {M(Math.Abs(so - ys))} {(so >= ys ? "more" : "less")} than yesterday at this time ({(ys != 0 ? $"{100 * (so - ys) / Math.Abs(ys):+0;-0}%" : "n/a")})" : "") +
            (est is { } e ? $"; on current pace the day finishes near {M(e)} (ESTIMATE, range {M(lo!.Value)}-{M(hi!.Value)})." : $"; {estNote}.");
        return new FinReport(d, now, cur, last, pending, t, yd, lw, h7, so, yd?.Total, ySame, avg7, avg7At, mtd, mDays.Count + 1, month.Count + 1, est, lo, hi, estNote, pc, pl, ph,
            accMwh > 0 ? so / accMwh : null, ssp.Count > 0 ? ssp.Average() : null, niv, accMwh, periodMwh, movers, fuels, head, notes);
    }
}
