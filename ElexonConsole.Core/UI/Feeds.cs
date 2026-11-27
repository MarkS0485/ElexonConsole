using ElexonConsole.Data;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;

namespace ElexonConsole.UI;

public sealed record FreqData(FreqPoint[] Points, FreqStats Stats);
public sealed record FuelData(DateTime StartTime, int Period, IReadOnlyList<FuelInst> Rows);
public sealed record DemandData(DemandOutturn[] Rows);
public sealed record PriceData(SystemPrice[] Rows);
public sealed record WarnData(SysWarn[] Rows);
public sealed record MarginData(Lolp[] Lolp, DailyMargin[] Daily, string? Note);
public sealed record VolData(int Periods);
/// <summary>One acceptance with a priced side. Offer = more power. <c>Settled</c> is true when direction and volume come from BOAV, false when the direction is inferred from the level change.</summary>
public sealed record HighAcc(DateTime Time, string Unit, int Period, long Number, bool Offer, bool Settled, double Price, double? VolumeMwh, string Key, IReadOnlyDictionary<int, PeriodVolume> ByPeriod);
public sealed record HighPriceData(HighAcc[] Rows, DateOnly Date);
/// <summary>All of today's complete FUELINST snapshots: publication-slot start time to MW by FUELINST code.</summary>
public sealed record FuelDay(DateOnly Date, DateTime Midnight, IReadOnlyList<(DateTime T, IReadOnlyDictionary<string, double> Mw)> Snaps);
public sealed record InertiaData(ChartPt[] Pts, DateTime Start, double Current, DateTime At, double Min, DateTime MinAt, double Max, DateTime MaxAt, double Avg);

/// <summary>All data feeds. Each polls at roughly its publication cadence and fetches incrementally from the
/// newest record seen, with an overlap; exact-text de-duplication decides what is "new" (and gets captured).</summary>
public sealed class Feeds
{
    readonly IElexonApi _api; readonly Store _store;
    static DateTime Now => DateTime.UtcNow;

    public Feed<FreqData> Freq { get; }
    public Feed<BalancingStats> Acc { get; }
    public Feed<VolData> Vol { get; }
    public Feed<FuelData> Fuel { get; }
    public Feed<DemandData> Demand { get; }
    public Feed<PriceData> Price { get; }
    public Feed<InertiaData> InertiaEst { get; }
    public Feed<WarnData> Warn { get; }
    public Feed<MarginData> Margin { get; }
    public Feed<HealthResult> Health { get; }
    public Feed<HighPriceData> HighPrice { get; }
    public IReadOnlyList<Feed> All { get; }
    /// <summary>Today's FUELINST snapshots, kept by the inertia feed (no extra request).</summary>
    public FuelDay? FuelToday => _fuelToday;
    volatile FuelDay? _fuelToday;

    // shared state
    readonly Dictionary<string, Bmu> _bmus = new();
    volatile Bmu[] _refBmus = Array.Empty<Bmu>();
    volatile Boalf[] _accRows = Array.Empty<Boalf>();
    public IElexonApi Api => _api;
    /// <summary>Set by a screen to ask the host to open a BM unit in the Generators screen.</summary>
    public string? RequestedUnit { get; set; }
    public Store Store => _store;
    /// <summary>Full BM unit reference list (Elexon reference data), loaded with the acceptance feed.</summary>
    public IReadOnlyList<Bmu> RefBmus => _refBmus;
    public IReadOnlyDictionary<string, Bmu> BmuById => _bmus;
    /// <summary>All of today's BOALF rows seen so far.</summary>
    public IReadOnlyList<Boalf> AccRows => _accRows;
    public IReadOnlyDictionary<int, (IReadOnlyList<Boav> Offers, IReadOnlyList<Boav> Bids)> BoavToday => _boav;
    volatile Dictionary<int, (IReadOnlyList<Boav> Offers, IReadOnlyList<Boav> Bids)> _boav = new();

    public Feeds(IElexonApi api, Store store)
    {
        _api = api; _store = store;
        Freq = MakeFreq(); Acc = MakeAcc(); Vol = MakeVol(); Fuel = MakeFuel();
        Demand = MakeDemand(); Price = MakePrice(); InertiaEst = MakeInertia(); Warn = MakeWarn(); Margin = MakeMargin(); Health = MakeHealth(); HighPrice = MakeHighPrice();
        All = new Feed[] { Freq, Acc, Vol, Fuel, Demand, Price, Warn, Margin, InertiaEst, Health, HighPrice };
    }

    static void Mark(Feed f, int newCount, DateTime? newest)
    {
        if (newCount > 0) f.LastNewAt = Now;
        if (newest != null) f.Newest = newest;
    }

    // ---- FREQ: 15 s ---------------------------------------------------------------------------------------
    Feed<FreqData> MakeFreq()
    {
        var pts = new List<FreqPoint>(); DateOnly day = default; Feed<FreqData> self = null!;
        return self = new Feed<FreqData>(async ct =>
        {
            var now = Now; var d = SettlementTime.LocalDate(now);
            if (d != day) { pts.Clear(); day = d; }
            var from = pts.Count == 0 ? SettlementTime.MidnightUtc(d) : pts[^1].MeasurementTime.AddSeconds(-60);
            var rows = await _api.FrequencyAsync(from, now.AddMinutes(1), ct);
            int added = 0;
            foreach (var r in rows.OrderBy(r => r.V.MeasurementTime))
                { bool isNew = _store.IsNew("FREQ", r.Raw, now); if (pts.Count == 0 || r.V.MeasurementTime > pts[^1].MeasurementTime) pts.Add(r.V); if (isNew) added++; }
            _store.Flush();
            var stats = FrequencyStats.Compute(pts) ?? throw new InvalidOperationException("no frequency data today");
            Mark(self, added, stats.At);
            return (new FreqData(pts.ToArray(), stats), (DateTime?)stats.At);
        }) { Name = "Frequency", Source = "FREQ", Every = TimeSpan.FromSeconds(15) };
    }

    // ---- BOALF acceptances: 15 s ------------------------------------------------------------------------
    Feed<BalancingStats> MakeAcc()
    {
        var rows = new Dictionary<string, Boalf>(); var firstSeen = new Dictionary<(string, long), DateTime>();
        DateOnly day = default; bool loaded = false; Feed<BalancingStats> self = null!;
        return self = new Feed<BalancingStats>(async ct =>
        {
            var now = Now; var d = SettlementTime.LocalDate(now); var midnight = SettlementTime.MidnightUtc(d);
            if (d != day) { rows.Clear(); firstSeen.Clear(); day = d; loaded = false; }
            if (_bmus.Count == 0)
                {
                var all = await _api.BmUnitsAsync(ct);
                foreach (var b in all) if (b.ElexonBmUnit != null) _bmus.TryAdd(b.ElexonBmUnit, b);
                _refBmus = all.ToArray();
            }
            DateTime latest = rows.Count == 0 ? midnight : rows.Values.Max(r => r.AcceptanceTime);
            var from = rows.Count == 0 ? midnight : latest.AddMinutes(-15);
            var recs = await _api.AcceptancesAsync(from, now.AddHours(12), ct);
            int added = 0;
            foreach (var r in recs)
                {
                    bool isNew = _store.IsNew("BOALF", r.Raw, now);
                    rows[r.Raw] = r.V;
                    if (isNew) { added++; if (loaded) firstSeen.TryAdd((r.V.Unit, r.V.AcceptanceNumber), now); }
                }
            if (!loaded) _store.MarkFull("BOALF", d);
            _store.Flush(); loaded = true;
            _accRows = rows.Values.ToArray();
            var stats = BalancingMetrics.Compute(rows.Values, _boav, _bmus, firstSeen, now);
            Mark(self, added, stats.Latest);
            return (stats, stats.Latest);
        }) { Name = "Actions", Source = "BOALF", Every = TimeSpan.FromSeconds(15) };
    }

    // ---- BOAV settled volumes per period: 60 s (period endpoints; periods already final are not re-pulled) ---
    Feed<VolData> MakeVol()
    {
        var fetchedAt = new Dictionary<int, DateTime>(); DateOnly day = default; Feed<VolData> self = null!;
        return self = new Feed<VolData>(async ct =>
        {
            var now = Now; var (d, cur) = SettlementTime.At(now);
            if (d != day) { fetchedAt.Clear(); _boav = new(); day = d; }
            var todo = new List<int>();
            for (int p = 1; p <= cur; p++)
            {
                var end = SettlementTime.PeriodStartUtc(d, p).AddMinutes(30);
                bool final = fetchedAt.TryGetValue(p, out var at) && at >= end.AddMinutes(30);
                if (!final && (!fetchedAt.ContainsKey(p) || end > now.AddHours(-3))) todo.Add(p);
            }
            var snap = new Dictionary<int, (IReadOnlyList<Boav>, IReadOnlyList<Boav>)>(_boav);
            int added = 0;
            using var gate = new SemaphoreSlim(4);
            var tasks = todo.Select(async p =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    var offers = await _api.AcceptanceVolumesAsync(d, p, true, ct);
                    var bids = await _api.AcceptanceVolumesAsync(d, p, false, ct);
                    return (p, offers, bids);
                }
                finally { gate.Release(); }
            }).ToList();
            foreach (var (p, offers, bids) in await Task.WhenAll(tasks))
            {
                foreach (var r in offers) if (_store.IsNew("BOAV", r.Raw, now)) added++;
                foreach (var r in bids) if (_store.IsNew("BOAV", r.Raw, now)) added++;
                snap[p] = (offers.Select(r => r.V).ToList(), bids.Select(r => r.V).ToList());
                fetchedAt[p] = now;
            }
            _store.Flush();
            _boav = snap;
            Acc.RefreshNow();
            Mark(self, added, snap.Count == 0 ? null : SettlementTime.PeriodStartUtc(d, snap.Keys.Max()));
            return (new VolData(snap.Count), self.Newest);
        }) { Name = "Settled volume", Source = "BOAV", Every = TimeSpan.FromSeconds(60) };
    }

    // ---- FUELINST: 60 s (published every 5 min) -------------------------------------------------------------
    Feed<FuelData> MakeFuel()
    {
        var rows = new Dictionary<(DateTime, string), FuelInst>(); Feed<FuelData> self = null!;
        return self = new Feed<FuelData>(async ct =>
        {
            var now = Now;
            var from = rows.Count == 0 ? now.AddMinutes(-20) : rows.Keys.Max(k => k.Item1).AddMinutes(-10);
            int added = 0;
            foreach (var r in await _api.FuelInstAsync(from, now.AddMinutes(5), ct))
                { if (_store.IsNew("FUELINST", r.Raw, now)) added++; rows[(r.V.StartTime, r.V.FuelType)] = r.V; }
            _store.Flush();
            foreach (var k in rows.Keys.Where(k => k.Item1 < now.AddHours(-1)).ToList()) rows.Remove(k);
            if (rows.Count == 0) throw new InvalidOperationException("no FUELINST rows");
            var start = rows.Keys.Max(k => k.Item1);
            var latest = rows.Values.Where(r => r.StartTime == start).ToList();
            Mark(self, added, start);
            return (new FuelData(start, latest[0].SettlementPeriod, latest), (DateTime?)start);
        }) { Name = "Generation", Source = "FUELINST", Every = TimeSpan.FromSeconds(60) };
    }

    // ---- Demand outturn (INDO/ITSDO) and system prices: published per period; poll 120 s ------------------
    Feed<DemandData> MakeDemand()
    {
        var rows = new SortedDictionary<int, DemandOutturn>(); DateOnly day = default; Feed<DemandData> self = null!;
        return self = new Feed<DemandData>(async ct =>
        {
            var now = Now; var (d, cur) = SettlementTime.At(now);
            if (d != day) { rows.Clear(); day = d; }
            int added = 0;
            async Task Pull(int? p)
            {
                foreach (var r in await _api.DemandAsync(d, p, ct))
                    { if (_store.IsNew("INDO_ITSDO", r.Raw, now)) added++; rows[r.V.SettlementPeriod] = r.V; }
            }
            if (rows.Count == 0) await Pull(null);
            else for (int p = rows.Keys.Max(); p <= cur; p++) await Pull(p);
            _store.Flush();
            if (rows.Count == 0) throw new InvalidOperationException("no demand outturn published yet today");
            var last = rows.Values.Last(); Mark(self, added, last.StartTime.AddMinutes(30));
            return (new DemandData(rows.Values.ToArray()), (DateTime?)last.StartTime.AddMinutes(30));
        }) { Name = "Demand", Source = "INDO / ITSDO", Every = TimeSpan.FromSeconds(120) };
    }

    Feed<PriceData> MakePrice()
    {
        var rows = new SortedDictionary<int, SystemPrice>(); DateOnly day = default; Feed<PriceData> self = null!;
        return self = new Feed<PriceData>(async ct =>
        {
            var now = Now; var (d, cur) = SettlementTime.At(now);
            if (d != day) { rows.Clear(); day = d; }
            int added = 0;
            async Task Pull(int? p)
            {
                foreach (var r in await _api.SystemPricesAsync(d, p, ct))
                    { if (_store.IsNew("DISEBSP", r.Raw, now)) added++; rows[r.V.SettlementPeriod] = r.V; }
            }
            if (rows.Count == 0) await Pull(null);
            else for (int p = rows.Keys.Max(); p <= cur; p++) await Pull(p);
            _store.Flush();
            if (rows.Count == 0) throw new InvalidOperationException("no system prices published yet today");
            var last = rows.Values.Last(); Mark(self, added, last.StartTime.AddMinutes(30));
            return (new PriceData(rows.Values.ToArray()), (DateTime?)last.StartTime.AddMinutes(30));
        }) { Name = "Price", Source = "DISEBSP", Every = TimeSpan.FromSeconds(120) };
    }

    // ---- Inertia estimate (GridGlass method) from today's FUELINST: 60 s ------------------------------------
    Feed<InertiaData> MakeInertia()
    {
        var rows = new Dictionary<(DateTime, string), double>(); DateOnly day = default; Feed<InertiaData> self = null!;
        return self = new Feed<InertiaData>(async ct =>
        {
            var now = Now; var d = SettlementTime.LocalDate(now); var midnight = SettlementTime.MidnightUtc(d);
            if (d != day) { rows.Clear(); day = d; }
            var from = rows.Count == 0 ? midnight : rows.Keys.Max(k => k.Item1).AddMinutes(-10);
            int added = 0;
            foreach (var r in await _api.FuelInstAsync(from, now.AddMinutes(5), ct))
            {
                if (_store.IsNew("FUELINST", r.Raw, now)) added++;
                rows[(r.V.StartTime, r.V.FuelType)] = r.V.Generation;
            }
            _store.Flush();
            var groups = rows.GroupBy(kv => kv.Key.Item1).Where(g => g.Count() >= 10).OrderBy(g => g.Key).ToList();
            if (groups.Count == 0) throw new InvalidOperationException("no FUELINST rows today");
            _fuelToday = new FuelDay(d, midnight, groups.Select(g => (g.Key, (IReadOnlyDictionary<string, double>)g.ToDictionary(kv => kv.Key.Item2, kv => kv.Value))).ToList());
            var pts = groups.Select(g => (T: g.Key, V: Inertia.Estimate(g.Select(kv => (kv.Key.Item2, kv.Value))))).ToList();
            var mn = pts.MinBy(p => p.V); var mx = pts.MaxBy(p => p.V); var last = pts[^1];
            Mark(self, added, last.T);
            return (new InertiaData(pts.Select(p => new ChartPt((p.T - midnight).TotalMinutes, p.V)).ToArray(), midnight, last.V, last.T, mn.V, mn.T, mx.V, mx.T, pts.Average(p => p.V)), (DateTime?)last.T);
        }) { Name = "Inertia", Source = "FUELINST (estimate)", Every = TimeSpan.FromSeconds(60) };
    }

    // ---- API health: 60 s, one request, never retried (a 429 or 503 is the answer, not an error) ---------------------
    Feed<HealthResult> MakeHealth()
    {
        Feed<HealthResult> self = null!;
        return self = new Feed<HealthResult>(async ct =>
        {
            var r = await _api.HealthAsync(ct);
            self.Newest = r.CheckedUtc; self.LastNewAt = r.CheckedUtc;
            return (r, (DateTime?)r.CheckedUtc);
        }) { Name = "API health", Source = "health", Every = TimeSpan.FromSeconds(60) };
    }

    // ---- Acceptance prices (settlement acceptances endpoint): 30 s; whole day on the first run, then the latest two periods -------
    /// <summary>Prices at or above this size are kept; the screen filters by the live threshold (set from the alert configuration).</summary>
    public double HighPriceFloor { get; set; } = 100;

    Feed<HighPriceData> MakeHighPrice()
    {
        var byPeriod = new Dictionary<int, AcceptancePrice[]>(); DateOnly day = default; Feed<HighPriceData> self = null!;
        return self = new Feed<HighPriceData>(async ct =>
        {
            var now = Now; var (d, cur) = SettlementTime.At(now);
            if (d != day) { byPeriod.Clear(); day = d; }
            var todo = Enumerable.Range(1, cur).Where(p => !byPeriod.ContainsKey(p) || p >= cur - 1).ToList();
            using var gate = new SemaphoreSlim(4); int added = 0;
            var tasks = todo.Select(async p => { await gate.WaitAsync(ct); try { return (p, rows: await _api.AcceptancePricesAsync(d, p, ct)); } finally { gate.Release(); } }).ToList();
            foreach (var (p, rows) in await Task.WhenAll(tasks))
            {
                foreach (var r in rows) if (_store.IsNew("ACCPRICE", r.Raw, now)) added++;
                byPeriod[p] = rows.Select(r => r.V).ToArray();
            }
            _store.Flush();
            // direction and volume: settled BOAV when published, otherwise the level change of the acceptance's BOALF rows
            var levels = _accRows.GroupBy(r => (r.Unit, r.AcceptanceNumber)).ToDictionary(g => g.Key, g => { var o = g.OrderBy(r => r.TimeFrom).ToList(); return o[^1].LevelTo - o[0].LevelFrom; });
            // settled BOAV per (unit, acceptance, period); offers are positive, bids negative
            var vol = new Dictionary<(string, long), Dictionary<int, double>>();
            foreach (var (offers, bids) in _boav.Values)
                foreach (var b in offers.Concat(bids).Where(b => b.BmUnit != null))
                {
                    if (!vol.TryGetValue((b.BmUnit!, b.AcceptanceId), out var per)) vol[(b.BmUnit!, b.AcceptanceId)] = per = new();
                    per[b.SettlementPeriod] = per.GetValueOrDefault(b.SettlementPeriod) + b.TotalVolumeAccepted;
                }
            var segs = _accRows.GroupBy(r => (r.Unit, r.AcceptanceNumber)).ToDictionary(g => g.Key, g => g.Select(r => (r.TimeFrom, r.TimeTo, r.LevelFrom, r.LevelTo)).ToList());
            var res = new List<HighAcc>();
            foreach (var g in byPeriod.Values.SelectMany(x => x).GroupBy(r => (r.Unit, r.AcceptanceNumber)))
            {
                var first = g.OrderBy(r => r.SettlementPeriod).First();
                double offerP = g.Where(r => r.OfferPrice != null).Select(r => r.OfferPrice!.Value).DefaultIfEmpty(double.NaN).Max();
                double bidP = g.Where(r => r.BidPrice != null).Select(r => r.BidPrice!.Value).OrderByDescending(Math.Abs).DefaultIfEmpty(double.NaN).First();
                vol.TryGetValue((g.Key.Unit, g.Key.AcceptanceNumber), out var perP);
                double net = perP?.Values.Sum() ?? 0; bool settled = perP != null && Math.Abs(net) > 1e-6;
                bool offer;
                if (settled) offer = net > 0;
                else if (levels.TryGetValue((g.Key.Unit, g.Key.AcceptanceNumber), out var dl) && Math.Abs(dl) > 0) offer = dl > 0;
                else continue;   // direction unknown until BOALF levels or BOAV arrive: not flagged on a guess
                double price = offer ? offerP : bidP;
                if (double.IsNaN(price) || Math.Abs(price) < HighPriceFloor) continue;
                // per period volume: settled where BOAV has it, else the BOALF estimate
                var by = new Dictionary<int, PeriodVolume>();
                if (segs.TryGetValue((g.Key.Unit, g.Key.AcceptanceNumber), out var sg) && sg.Count > 0)
                {
                    int p0 = SettlementTime.At(sg.Min(x => x.TimeFrom)).Period, p1 = SettlementTime.At(sg.Max(x => x.TimeTo).AddSeconds(-1)).Period;
                    for (int p = Math.Max(1, p0); p <= Math.Min(p1, Math.Max(p0, cur)) && p <= p0 + 6; p++)
                    {
                        if (perP != null && perP.TryGetValue(p, out var sv)) by[p] = new PeriodVolume(Math.Abs(sv), true);
                        else { var ps = SettlementTime.PeriodStartUtc(d, p); by[p] = new PeriodVolume(Math.Abs(HighPriceMath.EstimateMwh(sg, ps, ps.AddMinutes(30))), false); }
                    }
                }
                if (perP != null) foreach (var (p, sv) in perP) if (!by.ContainsKey(p) || !by[p].Settled) by[p] = new PeriodVolume(Math.Abs(sv), true);
                res.Add(new HighAcc(first.AcceptanceTime, g.Key.Unit, first.SettlementPeriod, g.Key.AcceptanceNumber, offer, settled && by.Values.All(v => v.Settled), price,
                    by.Count == 0 ? null : by.Values.Sum(v => v.Mwh), $"{d:yyyy-MM-dd}|{g.Key.Unit}|{g.Key.AcceptanceNumber}", by));
            }
            Mark(self, added, res.Count == 0 ? null : res.Max(r => r.Time));
            return (new HighPriceData(res.OrderByDescending(r => r.Time).ToArray(), d), (DateTime?)now);
        }) { Name = "Acceptance prices", Source = "settlement acceptances", Every = TimeSpan.FromSeconds(30) };
    }

    // ---- SYSWARN: 30 s -----------------------------------------------------------------------------------
    Feed<WarnData> MakeWarn()
    {
        var rows = new Dictionary<string, SysWarn>(); Feed<WarnData> self = null!;
        return self = new Feed<WarnData>(async ct =>
        {
            var now = Now;
            var from = rows.Count == 0 ? now.AddHours(-48) : rows.Values.Max(w => w.PublishTime).AddMinutes(-5);
            int added = 0;
            foreach (var r in await _api.WarningsAsync(from, now.AddMinutes(1), ct))
                { if (_store.IsNew("SYSWARN", r.Raw, now)) added++; rows[r.Raw] = r.V; }
            _store.Flush();
            var cut = now.AddHours(-48);
            var list = rows.Values.Where(w => w.PublishTime >= cut).OrderByDescending(w => w.PublishTime).ToArray();
            Mark(self, added, list.Length == 0 ? null : list[0].PublishTime);
            return (new WarnData(list), self.Newest);
        }) { Name = "Warnings", Source = "SYSWARN", Every = TimeSpan.FromSeconds(30) };
    }

    // ---- Margin forecasts as published by Elexon (LOLPDRM, OCNMFD2): 5 min -----------------------------------
    Feed<MarginData> MakeMargin()
    {
        Lolp[] lolp = Array.Empty<Lolp>(); DailyMargin[] daily = Array.Empty<DailyMargin>(); Feed<MarginData> self = null!;
        return self = new Feed<MarginData>(async ct =>
        {
            var now = Now; int added = 0; var errs = new List<string>();
            try
            {
                var rows = await _api.LossOfLoadAsync(now.AddMinutes(-30), now.AddHours(6), ct);
                foreach (var r in rows) if (_store.IsNew("LOLPDRM", r.Raw, now)) added++;
                // per period take the row with the smallest forecast horizon, i.e. the latest publication
                lolp = rows.Select(r => r.V).GroupBy(l => l.StartTime).Select(g => g.OrderBy(l => l.ForecastHorizon).First()).OrderBy(l => l.StartTime).ToArray();
            }
            catch (Exception e) when (e is not OperationCanceledException) { errs.Add("LOLPDRM: " + e.Message); }
            try
            {
                var rows = await _api.DailyMarginAsync(ct);
                foreach (var r in rows) if (_store.IsNew("OCNMFD2", r.Raw, now)) added++;
                daily = rows.Select(r => r.V).OrderBy(m => m.ForecastDate).ToArray();
            }
            catch (Exception e) when (e is not OperationCanceledException) { errs.Add("OCNMFD2: " + e.Message); }
            _store.Flush();
            if (errs.Count == 2) throw new InvalidOperationException(string.Join("; ", errs));
            Mark(self, added, lolp.Length == 0 ? null : lolp.Max(l => l.PublishTime));
            return (new MarginData(lolp, daily, errs.Count == 0 ? null : errs[0]), self.Newest);
        }) { Name = "Margin", Source = "LOLPDRM / OCNMFD2", Every = TimeSpan.FromSeconds(300) };
    }
}
