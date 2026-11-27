namespace ElexonConsole.Elexon;

/// <summary>A parsed row plus the exact JSON text Elexon published for it.</summary>
public sealed record Rec<T>(T V, string Raw);

/// <summary>Everything the dashboard needs from Elexon. Swap the implementation to change the data layer.</summary>
public interface IElexonApi
{
    /// <summary>Gets published system frequency readings for a UTC time window.</summary>
    Task<IReadOnlyList<Rec<FreqPoint>>> FrequencyAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    /// <summary>Acceptances whose profile (timeFrom) falls in the window.</summary>
    Task<IReadOnlyList<Rec<Boalf>>> AcceptancesAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    /// <summary>Settled acceptance volumes for one period; <paramref name="offers"/> selects the offer or bid side.</summary>
    Task<IReadOnlyList<Rec<Boav>>> AcceptanceVolumesAsync(DateOnly settlementDate, int period, bool offers, CancellationToken ct);
    /// <summary>Gets the Balancing Mechanism unit reference list.</summary>
    Task<IReadOnlyList<Bmu>> BmUnitsAsync(CancellationToken ct);
    /// <summary>Gets generation by fuel type for a UTC publication window.</summary>
    Task<IReadOnlyList<Rec<FuelInst>>> FuelInstAsync(DateTime publishFromUtc, DateTime publishToUtc, CancellationToken ct);
    /// <summary>Gets demand outturn for one settlement period or the whole day when <paramref name="period"/> is null.</summary>
    Task<IReadOnlyList<Rec<DemandOutturn>>> DemandAsync(DateOnly date, int? period, CancellationToken ct);
    /// <summary>Gets system prices for one settlement period or the whole day when <paramref name="period"/> is null.</summary>
    Task<IReadOnlyList<Rec<SystemPrice>>> SystemPricesAsync(DateOnly date, int? period, CancellationToken ct);
    Task<IReadOnlyList<Rec<SysWarn>>> WarningsAsync(DateTime publishFromUtc, DateTime publishToUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<Lolp>>> LossOfLoadAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<DailyMargin>>> DailyMarginAsync(CancellationToken ct);
    /// <summary>Raw JSON array text for any API path (used by export).</summary>
    Task<string> GetRawAsync(string path, CancellationToken ct);

    Task<IReadOnlyList<Rec<Physical>>> PhysicalAsync(string bmUnit, DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<Physical>>> PnAllAsync(DateOnly date, int period, CancellationToken ct);
    /// <summary>Latest MELS/MILS notifications for all units in a window of at most one hour.</summary>
    Task<IReadOnlyList<Rec<Notification>>> NotificationsAsync(bool mels, DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<Notification>>> NotificationsForUnitAsync(bool mels, string bmUnit, DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<Bod>>> BodAsync(string bmUnit, DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<Mid>>> MarketIndexAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<Disbsad>>> DisbsadAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<Netbsad>>> NetbsadAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<RemitRef>>> RemitListAsync(DateTime publishFromUtc, DateTime publishToUtc, CancellationToken ct);
    Task<IReadOnlyList<Rec<Remit>>> RemitMessagesAsync(IEnumerable<long> ids, CancellationToken ct);
    /// <summary>Indicative cashflow (GBP) per BM unit for one half-hour; offers or bids side.</summary>
    Task<IReadOnlyList<Rec<Cashflow>>> CashflowsAsync(DateOnly settlementDate, int period, bool offers, CancellationToken ct);
    Task<IReadOnlyList<Interconnector>> InterconnectorsAsync(CancellationToken ct);
}
