namespace ElexonConsole.Metrics;

/// <summary>Volume of one acceptance in one settlement period: settled BOAV (Settled = true) or the best available estimate from BOALF levels.</summary>
public readonly record struct PeriodVolume(double Mwh, bool Settled);

/// <summary>An acceptance reduced to what the totals need.</summary>
public sealed record PricedAcceptance(string Unit, int Period, bool Offer, double Price, IReadOnlyDictionary<int, PeriodVolume> ByPeriod);

public sealed record HighPriceTotals(
    string Window, double Hours, int Count, int Units, int OfferCount, int BidCount,
    double Mwh, double EstimatedMwh, double OfferMwh, double BidMwh, double CostGbp, double OfferCostGbp, double BidCostGbp,
    double? AvgPrice, double? MaxPrice, IReadOnlyList<(string Unit, double CostGbp)> TopByCost,
    double? MovedMw, double? GenerationMw, double? PercentOfGeneration)
{
    public bool Estimated => EstimatedMwh > 0;
}

/// <summary>
/// Running totals for acceptances priced at or above a threshold, over a window of settlement periods.
/// Per acceptance and period the volume is the settled BOAV volume where published, otherwise an estimate from the BOALF levels
/// (marked estimated). Cost is the sum of |MWh| x |price| (gross value at the accepted price, offers and bids both counted by size).
/// Average price = cost / MWh (volume weighted). Moved MW = MWh / window hours. Percent = moved MW / average generation MW x 100,
/// which equals MWh moved / generation MWh over the same window. Missing inputs give null, never a guess.
/// </summary>
public static class HighPriceMath
{
    /// <param name="periods">Settlement periods in the window.</param>
    /// <param name="generationMw">Average total generation over the same window (FUELINST, interconnectors excluded), or null if unknown.</param>
    public static HighPriceTotals Compute(string window, IEnumerable<PricedAcceptance> all, double threshold, ISet<int> periods, double? generationMw, bool offersOnly = false)
    {
        double hours = periods.Count * 0.5;
        int offerN = 0, bidN = 0; double mwh = 0, est = 0, oMwh = 0, bMwh = 0, oCost = 0, bCost = 0; double? max = null;
        var units = new HashSet<string>(); var costBy = new Dictionary<string, double>();
        foreach (var a in all)
        {
            if (Math.Abs(a.Price) < threshold || (offersOnly && !a.Offer)) continue;
            double v = 0, e = 0; bool any = false;
            foreach (var (p, pv) in a.ByPeriod) if (periods.Contains(p)) { v += Math.Abs(pv.Mwh); if (!pv.Settled) e += Math.Abs(pv.Mwh); any = true; }
            if (!any && !(a.ByPeriod.Count == 0 && periods.Contains(a.Period))) continue;
            double cost = v * Math.Abs(a.Price);
            mwh += v; est += e;
            if (a.Offer) { offerN++; oMwh += v; oCost += cost; } else { bidN++; bMwh += v; bCost += cost; }
            units.Add(a.Unit); costBy[a.Unit] = costBy.GetValueOrDefault(a.Unit) + cost;
            max = max is { } m ? Math.Max(m, Math.Abs(a.Price)) : Math.Abs(a.Price);
        }
        double total = oCost + bCost;
        double? avg = mwh > 0 ? total / mwh : null;
        double? moved = hours > 0 && offerN + bidN > 0 ? mwh / hours : null;
        double? pct = moved is { } mv && generationMw is { } g && g > 0 ? mv / g * 100 : null;
        return new HighPriceTotals(window, hours, offerN + bidN, units.Count, offerN, bidN, mwh, est, oMwh, bMwh, total, oCost, bCost, avg, max,
            costBy.OrderByDescending(kv => kv.Value).Take(3).Select(kv => (kv.Key, kv.Value)).ToList(), moved, generationMw, pct);
    }

    /// <summary>Energy of an acceptance in one period, relative to the output level before it, from its BOALF segments (level interpolated
    /// linearly inside each segment). An estimate: BOALF gives output levels, not the difference from the unit's notified plan.</summary>
    public static double EstimateMwh(IReadOnlyList<(DateTime From, DateTime To, double LevelFrom, double LevelTo)> segments, DateTime periodStart, DateTime periodEnd)
    {
        if (segments.Count == 0) return 0;
        var segs = segments.OrderBy(s => s.From).ToList(); double l0 = segs[0].LevelFrom, total = 0;
        foreach (var s in segs)
        {
            var a = s.From > periodStart ? s.From : periodStart; var b = s.To < periodEnd ? s.To : periodEnd;
            double span = (s.To - s.From).TotalSeconds; if (b <= a) continue;
            double At(DateTime t) => span <= 0 ? s.LevelTo : s.LevelFrom + (s.LevelTo - s.LevelFrom) * (t - s.From).TotalSeconds / span;
            total += ((At(a) - l0) + (At(b) - l0)) / 2 * (b - a).TotalHours;
        }
        return total;
    }
}
