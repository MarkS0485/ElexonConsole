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
    /// <summary>Physical notifications (PN) for a whole settlement day for the listed BM units (datasets/PN/stream; keep the list to about 40 units per call).</summary>
    Task<IReadOnlyList<Rec<Physical>>> PnDayAsync(DateOnly date, IReadOnlyList<string> units, CancellationToken ct);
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
    /// <summary>Actual wind and solar generation per half-hour (AGWS, B1630).</summary>
    Task<IReadOnlyList<Rec<WindSolar>>> WindSolarActualAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    /// <summary>Day-ahead wind and solar forecast per half-hour (DGWS, B1440).</summary>
    Task<IReadOnlyList<Rec<WindSolar>>> WindSolarDayAheadAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    /// <summary>Latest wind forecast for operationally metered wind farms (WINDFOR).</summary>
    Task<IReadOnlyList<Rec<WindFor>>> WindForecastAsync(CancellationToken ct);
    /// <summary>NDF/TSDF forecasts per half-hour: the earliest published, or the latest published, for each period in the window.</summary>
    Task<IReadOnlyList<Rec<DemandForecast>>> DemandForecastAsync(bool earliest, DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    /// <summary>Settlement bid-offer stack for one period (ISPSTACK), offer or bid side.</summary>
    Task<IReadOnlyList<Rec<StackRow>>> StackAsync(DateOnly settlementDate, int period, bool offers, CancellationToken ct);
    /// <summary>All BOALF rows (profile segments) of one acceptance number.</summary>
    Task<IReadOnlyList<Rec<Boalf>>> AcceptanceByNumberAsync(long acceptanceNumber, CancellationToken ct);
    /// <summary>Indicative cashflows (GBP) of one BM unit for a whole settlement day, offers or bids side.</summary>
    Task<IReadOnlyList<Rec<Cashflow>>> CashflowsForUnitAsync(DateOnly settlementDate, string bmUnit, bool offers, CancellationToken ct);
    /// <summary>Indicative daily peak transmission system demand for the current Triad season (operational metering).</summary>
    Task<IReadOnlyList<Rec<DemandPeak>>> IndicativePeaksAsync(CancellationToken ct);
    /// <summary>Triad peaks for the current or latest season (operational metering).</summary>
    Task<IReadOnlyList<Rec<DemandPeak>>> TriadPeaksAsync(CancellationToken ct);
    /// <summary>Current day and day-ahead demand forecast per half-hour (NDF, TSDF).</summary>
    Task<IReadOnlyList<Rec<DemandForecast>>> DemandDayAheadAsync(CancellationToken ct);
    /// <summary>Daily demand forecast 2 to 14 days ahead (NDFD, TSDFD).</summary>
    Task<IReadOnlyList<Rec<DailyDemandForecast>>> DemandDailyAsync(CancellationToken ct);
    /// <summary>Balancing services volume per BM unit and period (QAS), by time window.</summary>
    Task<IReadOnlyList<Rec<ServiceVolume>>> ServiceVolumesAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct);
    /// <summary>Dynamic parameters of all BM units for one settlement period (SEL, SIL, MZT, MNZT, MDV, MDP, NTB, NTO, NDZ).</summary>
    Task<IReadOnlyList<Rec<DynamicRow>>> DynamicAsync(DateOnly settlementDate, int period, CancellationToken ct);
    /// <summary>Ramp rates of all BM units for one settlement period (RDRE, RURE, RDRI, RURI). Quota limited by Elexon.</summary>
    Task<IReadOnlyList<Rec<RateRow>>> RatesAsync(DateOnly settlementDate, int period, CancellationToken ct);
    /// <summary>Request counts for this process (health screen).</summary>
    ApiStats Stats { get; }
    /// <summary>One call to the health endpoint (no retries).</summary>
    Task<HealthResult> HealthAsync(CancellationToken ct);
    /// <summary>Acceptances of one settlement period with the bid and offer prices of the pairs involved.</summary>
    Task<IReadOnlyList<Rec<AcceptancePrice>>> AcceptancePricesAsync(DateOnly settlementDate, int period, CancellationToken ct);
    /// <summary>Indicative cashflows (GBP) of every BM unit for a whole settlement day (a large response), offers or bids side.</summary>
    Task<IReadOnlyList<Rec<Cashflow>>> CashflowsDayAsync(DateOnly settlementDate, bool offers, CancellationToken ct);
    Task<IReadOnlyList<Interconnector>> InterconnectorsAsync(CancellationToken ct);
}
