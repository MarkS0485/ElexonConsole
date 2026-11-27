using ElexonConsole.Data;
using ElexonConsole.Elexon;

namespace ElexonConsole.Metrics;

/// <summary>The day's published money datasets: indicative BM unit cashflows (EBOCF, offer and bid side), DISBSAD, NETBSAD and the market index.</summary>
public sealed record CashDay(DateOnly Date, Cashflow[] Offers, Cashflow[] Bids, Disbsad[] Dis, Netbsad[] Net, Mid[] Mid);

/// <summary>One day-total line: what it is, the dataset it comes from, and the total in £ as published (signs as Elexon publishes them).</summary>
public sealed record MoneyItem(string Label, string Source, double Total);

/// <summary>The day-total money lines shared by the desktop Per meter page and the Financials day-totals panel, so the two cannot disagree.</summary>
public static class DayMoney
{
    /// <summary>Loads today's money datasets: the whole-day EBOCF cashflows for both sides (large responses), DISBSAD, NETBSAD and MID, capturing what is new.</summary>
    public static async Task<CashDay> LoadTodayAsync(IElexonApi api, Store store, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow; var (d, _) = SettlementTime.At(now); var m0 = SettlementTime.MidnightUtc(d);
        var o = await api.CashflowsDayAsync(d, true, ct); var b = await api.CashflowsDayAsync(d, false, ct); var di = await api.DisbsadAsync(m0, now, ct); var ne = await api.NetbsadAsync(m0, now, ct); var mi = await api.MarketIndexAsync(m0, now.AddMinutes(30), ct);
        foreach (var r in di) store.IsNew("DISBSAD", r.Raw, now); foreach (var r in ne) store.IsNew("NETBSAD", r.Raw, now); foreach (var r in mi) store.IsNew("MID", r.Raw, now); store.Flush();
        return new CashDay(d, o.Select(r => r.V).Where(v => v.TotalCashflow != 0).ToArray(), b.Select(r => r.V).Where(v => v.TotalCashflow != 0).ToArray(), di.Select(r => r.V).ToArray(), ne.Select(r => r.V).ToArray(), mi.Select(r => r.V).ToArray());
    }

    /// <summary>The day totals: accepted offers and bids (EBOCF), their net, other balancing adjustments (DISBSAD cost), the NETBSAD buy and sell cost adjustments,
    /// and two plain arithmetic lines (imbalance x system sell price, market index price x national demand x 0.5 h).</summary>
    public static IReadOnlyList<MoneyItem> Items(CashDay c, IReadOnlyList<SystemPrice> prices, IReadOnlyList<DemandOutturn> demand)
    {
        double off = c.Offers.Sum(x => x.TotalCashflow), bid = c.Bids.Sum(x => x.TotalCashflow), dis = c.Dis.Sum(x => x.Cost);
        double netBuy = c.Net.Sum(x => x.NetBuyPriceCostAdjustmentEnergy), netSell = c.Net.Sum(x => x.NetSellPriceCostAdjustmentEnergy);
        double imb = prices.Sum(x => x.NetImbalanceVolume * x.SystemSellPrice);
        var midBy = c.Mid.GroupBy(x => x.SettlementPeriod).ToDictionary(g => g.Key, g => g.Where(x => x.Volume > 0).Select(x => x.Price).DefaultIfEmpty(double.NaN).Max());
        double mkt = demand.Where(x => x.InitialDemandOutturn != null && midBy.TryGetValue(x.SettlementPeriod, out var mp) && !double.IsNaN(mp)).Sum(x => midBy[x.SettlementPeriod] * x.InitialDemandOutturn!.Value * 0.5);
        return new MoneyItem[]
        {
            new("Accepted offers (indicative cashflow)", "EBOCF offers", off), new("Accepted bids (indicative cashflow)", "EBOCF bids", bid), new("Net accepted offers and bids", "EBOCF", off + bid),
            new("Other balancing adjustments", "DISBSAD cost", dis), new("Net price adjustments, buy side", "NETBSAD", netBuy), new("Net price adjustments, sell side", "NETBSAD", netSell),
            new("Imbalance x system sell price (arithmetic)", "NIV x SSP", imb), new("Market index price x national demand x 0.5 h (arithmetic)", "MID x INDO", mkt),
        };
    }
}
