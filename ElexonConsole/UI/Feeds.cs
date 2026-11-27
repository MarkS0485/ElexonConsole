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
public sealed record InertiaData(Chart.Pt[] Pts, DateTime Start, double Current, DateTime At, double Min, DateTime MinAt, double Max, DateTime MaxAt, double Avg);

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
    public IReadOnlyList<Feed> All { get; }

    // shared state
    readonly Dictionary<string, Bmu> _bmus = new();
    volatile Bmu[] _refBmus = Array.Empty<Bmu>();
    volatile Boalf[] _accRows = Array.Empty<Boalf>();
    public IElexonApi Api => _api;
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
        Demand = MakeDemand(); Price = MakePrice(); InertiaEst = MakeInertia(); Warn = MakeWarn(); Margin = MakeMargin();
        All = new Feed[] { Freq, Acc, Vol, Fuel, Demand, Price, Warn, Margin, InertiaEst };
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
            var pts = groups.Select(g => (T: g.Key, V: Inertia.Estimate(g.Select(kv => (kv.Key.Item2, kv.Value))))).ToList();
            var mn = pts.MinBy(p => p.V); var mx = pts.MaxBy(p => p.V); var last = pts[^1];
            Mark(self, added, last.T);
            return (new InertiaData(pts.Select(p => new Chart.Pt((p.T - midnight).TotalMinutes, p.V)).ToArray(), midnight, last.V, last.T, mn.V, mn.T, mx.V, mx.T, pts.Average(p => p.V)), (DateTime?)last.T);
        }) { Name = "Inertia", Source = "FUELINST (estimate)", Every = TimeSpan.FromSeconds(60) };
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
