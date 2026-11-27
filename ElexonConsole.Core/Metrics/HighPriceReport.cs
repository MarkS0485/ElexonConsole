using ElexonConsole.Elexon;
using ElexonConsole.UI;

namespace ElexonConsole.Metrics;

/// <summary>Everything the high price page shows below the table: day and current-half-hour totals, the latest-half-hour totals
/// behind the headline sentence, and the sentence itself. The formulas are those of <see cref="HighPriceMath"/>.</summary>
public sealed record HighPriceReport(HighPriceTotals Day, HighPriceTotals Now, HighPriceTotals? Head, int? HeadPeriod, string Headline, string HeadlineWindow, double? SystemMeanPrice, int CurrentPeriod, DateOnly Date)
{
    /// <summary>Average total generation MW (FUELINST, interconnectors excluded) over the given periods; null when no snapshot is available.</summary>
    public static double? GenerationMw(FuelDay? fuel, DateOnly date, ISet<int> periods)
    {
        if (fuel == null || fuel.Snaps.Count == 0 || periods.Count == 0) return null;
        var from = SettlementTime.PeriodStartUtc(date, periods.Min()); var to = SettlementTime.PeriodStartUtc(date, periods.Max()).AddMinutes(30);
        double Total(IReadOnlyDictionary<string, double> m) => m.Where(kv => !kv.Key.StartsWith("INT", StringComparison.Ordinal)).Sum(kv => kv.Value);
        var inside = fuel.Snaps.Where(s => s.T >= from && s.T < to).ToList();
        if (inside.Count > 0) return inside.Average(s => Total(s.Mw));
        var before = fuel.Snaps.Where(s => s.T < to).ToList();
        return before.Count > 0 ? Total(before[^1].Mw) : null;
    }

    static string N0(double v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    static string Mw(double v) => v < 10 ? v.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : N0(v);
    static string Pct(double v) => v.ToString(v >= 1 ? "F1" : "F2", System.Globalization.CultureInfo.InvariantCulture);

    public static HighPriceReport Build(IEnumerable<HighAcc> rows, double threshold, DateOnly date, int cur, FuelDay? fuel, IReadOnlyList<SystemPrice>? prices)
    {
        var pa = rows.Select(r => new PricedAcceptance(r.Unit, r.Period, r.Offer, r.Price, r.ByPeriod)).ToList();
        var dayPeriods = Enumerable.Range(1, cur).ToHashSet();
        var day = HighPriceMath.Compute("day", pa, threshold, dayPeriods, GenerationMw(fuel, date, dayPeriods));
        var curSet = new HashSet<int> { cur };
        var now = HighPriceMath.Compute("period", pa, threshold, curSet, GenerationMw(fuel, date, curSet));
        int? lastP = pa.Where(r => r.Offer && Math.Abs(r.Price) >= threshold).SelectMany(r => r.ByPeriod.Count > 0 ? r.ByPeriod.Keys.ToArray() : new[] { r.Period }).Where(p => p <= cur).Select(p => (int?)p).Max();
        HighPriceTotals? head = null;
        if (lastP is { } lp) { var set = new HashSet<int> { lp }; head = HighPriceMath.Compute("latest half-hour", pa, threshold, set, GenerationMw(fuel, date, set), offersOnly: true); }
        string avg = head?.AvgPrice is { } a ? N0(a) : "n/a", mw = head?.MovedMw is { } m ? Mw(m) : "n/a", pc = head?.PercentOfGeneration is { } p ? Pct(p) : "n/a", gen = head?.GenerationMw is { } g ? N0(g) : "n/a";
        string star = head != null && head.Estimated ? "*" : "";
        string headline = $"NESO paid £{avg}{star} per MWh to move just {mw}{star} MW of power, representing an imbalance of {pc}{star}% against the {gen} MW total generation value.";
        string window = head == null
            ? $"n/a: no offer at or above £{threshold:0}/MWh yet today. Window rule: the latest half-hour with such an offer; offers only; MW = MWh / 0.5 h; generation = mean FUELINST generation (interconnectors excluded) in that half-hour. * = includes estimated volume."
            : $"Window: half-hour {lastP} ({SettlementTime.ToLocal(SettlementTime.PeriodStartUtc(date, lastP!.Value)):HH:mm}-{SettlementTime.ToLocal(SettlementTime.PeriodStartUtc(date, lastP.Value).AddMinutes(30)):HH:mm}), offers only, {head.Count} acceptance(s), {head.Mwh:F1} MWh at a volume-weighted £{avg}; MW = MWh / 0.5 h; generation = mean FUELINST generation (interconnectors excluded); % = MW / generation x 100. Published data, not a claim of cause.";
        double? sys = prices is { Count: > 0 } ? prices.Average(x => x.SystemSellPrice) : null;
        return new HighPriceReport(day, now, head, lastP, headline, window, sys, cur, date);
    }
}
