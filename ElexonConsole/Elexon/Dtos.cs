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
