using System.Globalization;
using System.Text.Json;

namespace ElexonConsole.Metrics;

/// <summary>Alert thresholds. Defaults are overridden by an optional alerts.json in the data folder, then by command-line
/// options (--alert-freq-low, --alert-freq-high, --alert-price, --alert-niv, --alert-margin, --alert-cooldown, --no-bell).</summary>
public sealed class AlertConfig
{
    /// <summary>Alert when frequency is below this (Hz). Default is the lower edge of the normal band.</summary>
    public double FreqLowHz { get; set; } = 49.8;
    /// <summary>Alert when frequency is above this (Hz). Default is the upper edge of the normal band.</summary>
    public double FreqHighHz { get; set; } = 50.2;
    /// <summary>Alert when the system price (the higher of sell and buy) is at or above this, £/MWh.</summary>
    public double PriceSpikeGbpPerMwh { get; set; } = 300;
    /// <summary>Alert when net imbalance volume is at or below this, MWh (the system is long). Use 0 to flag any negative value.</summary>
    public double NivAtOrBelowMwh { get; set; } = -500;
    /// <summary>Alert when the lowest derated margin over the next six half-hours is at or below this, MW.</summary>
    public double LowMarginMw { get; set; } = 3000;
    /// <summary>High-price acceptances at or above this price (by size, £/MWh) raise an alert and a beep code.</summary>
    public double HighPriceThresholdGbpPerMwh { get; set; } = 500;
    /// <summary>One beep after the pause for each this many £/MWh of price.</summary>
    public double HighPriceStepGbpPerMwh { get; set; } = 500;
    /// <summary>Terminal bell on a new alert.</summary>
    public bool Bell { get; set; } = true;
    /// <summary>Minutes before the same alert kind can sound the bell again.</summary>
    public int CooldownMinutes { get; set; } = 5;

    /// <summary>Writes the settings to alerts.json in the data folder (the file the console app also reads). Returns false if it could not be written.</summary>
    public bool Save(string dataDir)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            File.WriteAllText(Path.Combine(dataDir, "alerts.json"), JsonSerializer.Serialize(this, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static AlertConfig Load(string dataDir, IReadOnlyDictionary<string, string> opt)
    {
        var c = new AlertConfig();
        var path = Path.Combine(dataDir, "alerts.json");
        if (File.Exists(path))
            try { c = JsonSerializer.Deserialize<AlertConfig>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? c; } catch (JsonException) { }
        double D(string k, double def) => opt.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : def;
        c.FreqLowHz = D("alert-freq-low", c.FreqLowHz); c.FreqHighHz = D("alert-freq-high", c.FreqHighHz);
        c.PriceSpikeGbpPerMwh = D("alert-price", c.PriceSpikeGbpPerMwh); c.NivAtOrBelowMwh = D("alert-niv", c.NivAtOrBelowMwh);
        c.LowMarginMw = D("alert-margin", c.LowMarginMw);
        c.HighPriceThresholdGbpPerMwh = D("high-price-threshold", c.HighPriceThresholdGbpPerMwh); c.HighPriceStepGbpPerMwh = D("high-price-step", c.HighPriceStepGbpPerMwh);
        if (!(c.HighPriceStepGbpPerMwh > 0)) c.HighPriceStepGbpPerMwh = BeepCode.DefaultStep; c.CooldownMinutes = (int)D("alert-cooldown", c.CooldownMinutes);
        if (opt.ContainsKey("no-bell")) c.Bell = false;
        return c;
    }
}
