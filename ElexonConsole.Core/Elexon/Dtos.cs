namespace ElexonConsole.Elexon;

// Field names confirmed against live Elexon Insights responses.
public sealed record FreqPoint(DateTime MeasurementTime, double Frequency);

public sealed record Boalf(string? BmUnit, string? NationalGridBmUnit, long AcceptanceNumber, DateTime AcceptanceTime,
    DateTime TimeFrom, DateTime TimeTo, double LevelFrom, double LevelTo, bool SoFlag, string? SettlementDate = null, int SettlementPeriodFrom = 0)
{
    /// <summary>Elexon BM unit id, falling back to the National Grid id if absent.</summary>
    public string Unit => BmUnit ?? NationalGridBmUnit ?? "";
}

/// <summary>Settled acceptance volume (MWh) for one acceptance in one settlement period. Offers are +, bids are -.</summary>
public sealed record Boav(string? BmUnit, long AcceptanceId, int SettlementPeriod, double TotalVolumeAccepted);

public sealed record Bmu(string? ElexonBmUnit, string? NationalGridBmUnit, string? FuelType, string? BmUnitName, string? LeadPartyName,
    string? BmUnitType = null, string? GspGroupId = null, string? GspGroupName = null, string? InterconnectorId = null,
    double? GenerationCapacity = null, double? DemandCapacity = null, string? ProductionOrConsumptionFlag = null);

public sealed record FuelInst(DateTime StartTime, int SettlementPeriod, string FuelType, double Generation);

public sealed record DemandOutturn(DateTime StartTime, int SettlementPeriod, double? InitialDemandOutturn, double? InitialTransmissionSystemDemandOutturn);

public sealed record SystemPrice(DateTime StartTime, int SettlementPeriod, double SystemSellPrice, double SystemBuyPrice, double NetImbalanceVolume);

public sealed record SysWarn(DateTime PublishTime, string? WarningType, string? WarningText);

public sealed record Lolp(DateTime StartTime, int SettlementPeriod, int ForecastHorizon, DateTime PublishTime, double LossOfLoadProbability, double DeratedMargin);

public sealed record DailyMargin(DateTime ForecastDate, double Margin);

/// <summary>PN style profile segment.</summary>
public sealed record Physical(string? BmUnit, int SettlementPeriod, DateTime TimeFrom, DateTime TimeTo, double LevelFrom, double LevelTo);
/// <summary>MELS / MILS notification.</summary>
public sealed record Notification(string? BmUnit, int SettlementPeriod, DateTime TimeFrom, DateTime TimeTo, double LevelFrom, double LevelTo, DateTime NotificationTime, long NotificationSequence);
public sealed record Bod(string? BmUnit, int SettlementPeriod, DateTime TimeFrom, DateTime TimeTo, double LevelFrom, double LevelTo, double Bid, double Offer, int PairId);
public sealed record Mid(DateTime StartTime, string? DataProvider, int SettlementPeriod, double Price, double Volume);
public sealed record Disbsad(string? SettlementDate, int SettlementPeriod, long Id, double Cost, double Volume, bool SoFlag, string? AssetId, string? PartyId, string? Service);
public sealed record Netbsad(string? SettlementDate, int SettlementPeriod, double NetBuyPriceCostAdjustmentEnergy, double NetBuyPriceVolumeAdjustmentEnergy, double NetBuyPriceVolumeAdjustmentSystem,
    double NetSellPriceCostAdjustmentEnergy, double NetSellPriceVolumeAdjustmentEnergy, double NetSellPriceVolumeAdjustmentSystem);
public sealed record RemitRef(long Id, string? Mrid, int RevisionNumber, DateTime PublishTime);
public sealed record Remit(long Id, string? Mrid, int RevisionNumber, DateTime PublishTime, string? MessageHeading, string? EventType, string? UnavailabilityType,
    string? AssetId, string? AffectedUnit, string? FuelType, double? NormalCapacity, double? AvailableCapacity, double? UnavailableCapacity, string? EventStatus,
    DateTime? EventStartTime, DateTime? EventEndTime, string? Cause, string? RelatedInformation);
public sealed record Cashflow(string? BmUnit, int SettlementPeriod, double TotalCashflow);
public sealed record Interconnector(string? InterconnectorId, string? InterconnectorName, string? InterconnectorBiddingZone);

/// <summary>Wind or solar quantity (MW) per half-hour and PSR type: actual (AGWS, B1630) or day-ahead forecast (DGWS, B1440).</summary>
public sealed record WindSolar(DateTime StartTime, int SettlementPeriod, string? PsrType, double Quantity, DateTime? PublishTime = null);
/// <summary>Latest wind forecast for wind farms visible to the system operator (WINDFOR).</summary>
public sealed record WindFor(DateTime StartTime, int SettlementPeriod, double Generation, DateTime PublishTime);
/// <summary>Demand forecast (NDF national, TSDF transmission system) for one half-hour.</summary>
public sealed record DemandForecast(DateTime StartTime, int SettlementPeriod, double? NationalDemand, double? TransmissionSystemDemand, DateTime PublishTime, string? Boundary = null);

/// <summary>One row of the settlement bid-offer stack (ISPSTACK). <c>Id</c> is the BM unit; <c>AcceptanceId</c> is the BOALF acceptance number.
/// Rows with a non-zero <c>ParAdjustedVolume</c> are the actions whose prices form the system price.</summary>
public sealed record StackRow(int SettlementPeriod, int SequenceNumber, string? Id, long? AcceptanceId, int? BidOfferPairId, bool? CadlFlag, bool? SoFlag,
    bool? StorProviderFlag, bool RepricedIndicator, double? OriginalPrice, double? FinalPrice, double Volume, double? NivAdjustedVolume, double? ParAdjustedVolume,
    double? TlmAdjustedVolume, double? TlmAdjustedCost, double? ReserveScarcityPrice);

/// <summary>A daily demand peak from the indicative or Triad peak endpoints (ITSDO, FUELHH, S0142).</summary>
public sealed record DemandPeak(string SettlementDate, int SettlementPeriod, DateTime HalfHourEndTime, double Demand, string? SettlementRunType = null);
/// <summary>Daily demand forecast 2-14 days ahead (NDFD, TSDFD).</summary>
public sealed record DailyDemandForecast(DateTime ForecastDate, double? NationalDemand, double? TransmissionSystemDemand, DateTime PublishTime);

/// <summary>Balancing services volume (QAS) for one BM unit and settlement period, MWh; can be negative.</summary>
public sealed record ServiceVolume(string? SettlementDate, int SettlementPeriod, string? BmUnit, string? NationalGridBmUnit, double BmUnitApplicableBalancingServicesVolume);
/// <summary>One dynamic parameter value for a BM unit (SEL, SIL, MZT, MNZT, MDV, MDP, NTB, NTO, NDZ). Value is the published level, period, volume or notice.</summary>
public sealed record DynamicRow(string? Dataset, string? BmUnit, string? NationalGridBmUnit, DateTime Time, double Value, int SettlementPeriod);
/// <summary>Ramp rate data for a BM unit (RDRE, RURE, RDRI, RURI).</summary>
public sealed record RateRow(string? Dataset, string? BmUnit, string? NationalGridBmUnit, DateTime Time, double Rate1, double? Elbow2, double? Rate2, double? Elbow3, double? Rate3, int SettlementPeriod);

/// <summary>An acceptance with the bid and offer prices of its price pair, from the settlement acceptances endpoint (ISPSTACK, BOALF, BOD).
/// An acceptance can appear on several rows (one per pair and period).</summary>
public sealed record AcceptancePrice(string? SettlementDate, int SettlementPeriod, string? BmUnit, string? NationalGridBmUnit, long AcceptanceNumber,
    DateTime AcceptanceTime, double? BidPrice, double? OfferPrice, int? BidOfferPairId)
{
    public string Unit => BmUnit ?? NationalGridBmUnit ?? "";
}
