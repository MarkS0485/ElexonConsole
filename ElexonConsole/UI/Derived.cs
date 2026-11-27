using ElexonConsole.Elexon;
using ElexonConsole.Metrics;

namespace ElexonConsole.UI;

/// <summary>Plain-English names for Elexon codes, kept in one place.</summary>
public static class Names
{
    static readonly Dictionary<string, string> Fuels = new()
    {
        ["WIND"] = "Wind", ["CCGT"] = "Gas (CCGT)", ["NUCLEAR"] = "Nuclear", ["BIOMASS"] = "Biomass", ["NPSHYD"] = "Hydro",
        ["PS"] = "Pumped", ["OCGT"] = "Gas (OCGT)", ["COAL"] = "Coal", ["OIL"] = "Oil", ["OTHER"] = "Other",
    };
    static readonly Dictionary<string, string> Colours = new()
    {
        ["WIND"] = "green", ["CCGT"] = "orange1", ["NUCLEAR"] = "magenta", ["BIOMASS"] = "olive", ["NPSHYD"] = "deepskyblue1",
        ["PS"] = "blue", ["OCGT"] = "darkorange", ["COAL"] = "grey", ["OIL"] = "grey", ["OTHER"] = "silver",
    };
    static readonly Dictionary<string, string> Ics = new()
    {
        ["INTELEC"] = "ElecLink FR", ["INTEW"] = "East-West IE", ["INTFR"] = "IFA FR", ["INTGRNL"] = "Greenlink IE",
        ["INTIFA2"] = "IFA2 FR", ["INTIRL"] = "Moyle NI", ["INTNED"] = "BritNed NL", ["INTNEM"] = "Nemo BE",
        ["INTNSL"] = "NSL NO", ["INTVKL"] = "Viking DK",
    };
    public static string Fuel(string code) => Fuels.GetValueOrDefault(code, code);
    public static string FuelColour(string code) => Colours.GetValueOrDefault(code, "white");
    public static string Interconnector(string code) => Ics.GetValueOrDefault(code, code);
}

/// <summary>Plain arithmetic on published values for the gauges. Nothing here estimates or models anything.</summary>
public static class Derived
{
    /// <summary>Fuel types counted as low carbon. Shown on screen wherever the share is shown.</summary>
    public static readonly string[] LowCarbonFuels = { "WIND", "NUCLEAR", "NPSHYD", "BIOMASS" };
    public static readonly string[] AlertWords = { "HIGH RISK", "MARGIN NOTICE", "CAPACITY MARKET", "DEMAND CONTROL" };

    public static (double Share, double LowMw, double TotalMw) LowCarbon(FuelData d)
    {
        double total = d.Rows.Where(r => !r.FuelType.StartsWith("INT")).Sum(r => r.Generation);
        double low = d.Rows.Where(r => LowCarbonFuels.Contains(r.FuelType)).Sum(r => r.Generation);
        return (total > 0 ? low / total : 0, low, total);
    }

    public static Zone[] FreqZones(bool dim = false)
    {
        string c(string x) => dim ? "grey" : x;
        return new[] { new Zone(49.4, 49.5, c("red")), new Zone(49.5, 49.8, c("yellow")), new Zone(49.8, 50.2, c("green")), new Zone(50.2, 50.5, c("yellow")), new Zone(50.5, 50.6, c("red")) };
    }

    /// <summary>Rate of change over the latest 1-60 s gap in the 15 s data, Hz/s.</summary>
    public static double? CurrentRocof(FreqData d)
    {
        var p = d.Points; if (p.Length < 2) return null;
        double dt = (p[^1].MeasurementTime - p[^2].MeasurementTime).TotalSeconds;
        return dt is >= 1 and <= 60 ? (p[^1].Frequency - p[^2].Frequency) / dt : null;
    }

    /// <summary>Lamp rule (also printed on the Gauges screen): red = a live margin alert or any published
    /// probability of 1% or more; amber = any probability above zero, or another warning today; green otherwise.</summary>
    public static (string Colour, string Text, string Detail) MarginLamp(Feeds f)
    {
        var lolp = f.Margin.Data?.Lolp ?? Array.Empty<Lolp>();
        var now = DateTime.UtcNow; var today = SettlementTime.LocalDate(now);
        var upcoming = lolp.Where(l => l.StartTime >= now.AddMinutes(-30)).Take(12).ToList();
        var warns = (f.Warn.Data?.Rows ?? Array.Empty<SysWarn>()).Where(w => SettlementTime.LocalDate(w.PublishTime) == today).ToList();
        string Txt(SysWarn w) => (w.WarningType ?? "") + " " + (w.WarningText ?? "");
        // the newest margin-alert message of the day decides: a later cancellation ends the alert
        var latestAlert = warns.Where(w => AlertWords.Any(k => Txt(w).Contains(k, StringComparison.OrdinalIgnoreCase))).OrderByDescending(w => w.PublishTime).FirstOrDefault();
        var live = latestAlert != null && !Txt(latestAlert).Contains("CANCELL", StringComparison.OrdinalIgnoreCase) ? new List<SysWarn> { latestAlert } : new List<SysWarn>();
        double maxP = upcoming.Count == 0 ? 0 : upcoming.Max(l => l.LossOfLoadProbability);
        double minMargin = upcoming.Count == 0 ? double.NaN : upcoming.Min(l => l.DeratedMargin);
        string detail = upcoming.Count == 0 ? "no forecast published yet" : $"lowest spare capacity in the next {upcoming.Count} half-hours: {minMargin:N0} MW; highest probability {maxP:F4}";
        if (f.Margin.Data == null) return ("grey", "waiting for data", detail);
        if (live.Count > 0 || maxP >= 0.01) return ("red", live.Count > 0 ? "latest margin notice today is still in force" : "loss-of-load probability 1% or more", detail);
        if (maxP > 0 || warns.Count > 0) return ("yellow", maxP > 0 ? "some loss-of-load probability published" : "system warnings issued today", detail);
        return ("green", "all published probabilities are zero, no margin alert in force", detail);
    }
}
