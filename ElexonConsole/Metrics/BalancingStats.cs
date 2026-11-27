using ElexonConsole.Elexon;

namespace ElexonConsole.Metrics;

public enum Dir { Up, Down, Unknown }

/// <param name="Settled">true when direction comes from settled BOAV volumes, false when inferred from levels.</param>
public sealed record DispatchRow(DateTime AcceptedAt, string Unit, string Fuel, Dir Dir, bool Settled, double LevelFrom, double LevelTo, bool So, DateTime? FirstSeen);
public sealed record CurtailedUnit(string Unit, string Name, double Mwh);

public sealed record BalancingStats(
    int Count, int SoCount, DateTime? Latest, double PerMinute, int Last60, double AvgPerHour,
    int[] PerPeriod, int CurrentPeriod, double OfferMwh, double BidMwh, int BoavPeriods,
    double WindBidMwh, IReadOnlyList<CurtailedUnit> TopWind, IReadOnlyList<DispatchRow> Recent);

public static class BalancingMetrics
{
    /// <param name="boav">Per settlement period: (offer rows, bid rows) from BOAV.</param>
    public static BalancingStats Compute(IEnumerable<Boalf> rows, IReadOnlyDictionary<int, (IReadOnlyList<Boav> Offers, IReadOnlyList<Boav> Bids)> boav,
        IReadOnlyDictionary<string, Bmu> bmus, IReadOnlyDictionary<(string, long), DateTime> firstSeen, DateTime nowUtc, int topN = 6, int recentN = 60)
    {
        var date = SettlementTime.LocalDate(nowUtc);
        var midnight = SettlementTime.MidnightUtc(date);
        int periods = SettlementTime.PeriodsInDay(date);
        int curPeriod = SettlementTime.At(nowUtc).Period;

        // One acceptance = (BM unit, acceptanceNumber); its rows are the profile segments. "Since midnight" is UK local.
        var acceptances = rows.Where(r => r.AcceptanceTime >= midnight)
            .GroupBy(r => (r.Unit, r.AcceptanceNumber))
            .Select(g => g.OrderBy(r => r.TimeFrom).ToList()).ToList();

        // Net settled volume per acceptance: offers are +, bids are -.
        var net = new Dictionary<(string, long), double>();
        double offerMwh = 0, bidMwh = 0;
        var windBids = new Dictionary<string, double>();
        foreach (var (offers, bids) in boav.Values)
        {
            foreach (var o in offers) { Add(net, o); offerMwh += Math.Max(0, o.TotalVolumeAccepted); }
            foreach (var b in bids)
            {
                Add(net, b);
                double v = Math.Max(0, -b.TotalVolumeAccepted);
                bidMwh += v;
                if (v > 0 && bmus.TryGetValue(b.BmUnit ?? "", out var u) && u.FuelType == "WIND")
                    windBids[b.BmUnit!] = windBids.GetValueOrDefault(b.BmUnit!) + v;
            }
        }

        var latest = acceptances.Count == 0 ? (DateTime?)null : acceptances.Max(a => a[0].AcceptanceTime);
        double elapsedMin = latest is null ? 0 : (latest.Value - midnight).TotalMinutes;
        int last60 = latest is null ? 0 : acceptances.Count(a => a[0].AcceptanceTime > latest.Value.AddMinutes(-60));
        var perPeriod = new int[periods];
        foreach (var a in acceptances)
        {
            int p = SettlementTime.At(a[0].AcceptanceTime).Period;
            if (p >= 1 && p <= periods) perPeriod[p - 1]++;
        }

        var recent = acceptances.OrderByDescending(a => a[0].AcceptanceTime).Take(recentN).Select(a =>
        {
            double from = a[0].LevelFrom, to = a[^1].LevelTo;
            var first = a[0];
            Dir dir = Dir.Unknown; bool settled = false;
            if (net.TryGetValue((first.Unit, first.AcceptanceNumber), out var n) && Math.Abs(n) > 1e-6)
            { dir = n > 0 ? Dir.Up : Dir.Down; settled = true; }
            string fuel = bmus.TryGetValue(first.Unit, out var u) ? u.FuelType ?? "-" : "-";
            return new DispatchRow(first.AcceptanceTime, first.NationalGridBmUnit ?? first.Unit, fuel, dir, settled, from, to, a.Any(r => r.SoFlag), firstSeen.TryGetValue((first.Unit, first.AcceptanceNumber), out var fs) ? fs : null);
        }).ToList();

        var top = windBids.OrderByDescending(kv => kv.Value).Take(topN)
            .Select(kv => new CurtailedUnit(bmus[kv.Key].NationalGridBmUnit ?? kv.Key, bmus[kv.Key].BmUnitName ?? "", kv.Value)).ToList();

        return new BalancingStats(acceptances.Count, acceptances.Count(a => a.Any(r => r.SoFlag)), latest,
            elapsedMin > 0 ? acceptances.Count / elapsedMin : 0, last60,
            elapsedMin > 0 ? acceptances.Count / elapsedMin * 60 : 0, perPeriod, curPeriod,
            offerMwh, bidMwh, boav.Count, windBids.Values.Sum(), top, recent);
    }

    static void Add(Dictionary<(string, long), double> net, Boav b) =>
        net[(b.BmUnit ?? "", b.AcceptanceId)] = net.GetValueOrDefault((b.BmUnit ?? "", b.AcceptanceId)) + b.TotalVolumeAccepted;
}
