using System.Globalization;
using System.Text;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using ElexonConsole.UI;

namespace ElexonConsole.Data;

/// <summary>One recorded snapshot: UTC time and one value per <see cref="History.Columns"/> entry (null = not known then).</summary>
public sealed record HistoryRow(DateTime T, double?[] V);

/// <summary>
/// Plain CSV history of the dashboard's headline numbers, one file per UTC day (history/yyyy-MM-dd.csv in the data folder),
/// one row per snapshot, written from the values the live feeds already hold (no extra requests). The Replay screen reads
/// these files back so the app can scrub through past time with no network. The full raw data is in capture/.
/// </summary>
public sealed class History
{
    /// <summary>Column names, with units in the name. Fuel columns are the FUELINST codes; interconnectors are the INT* codes (positive = import).</summary>
    public static readonly string[] Columns =
    {
        "frequency_hz", "national_demand_mw", "transmission_demand_mw", "demand_period", "system_sell_price_gbp_per_mwh", "system_buy_price_gbp_per_mwh",
        "net_imbalance_volume_mwh", "price_period", "margin_lowest_next6_mw", "loss_of_load_probability_max_next6", "carbon_estimate_g_per_kwh",
        "inertia_estimate_gva_s", "acceptances_today", "offer_volume_mwh_today", "bid_volume_mwh_today", "net_interconnector_mw", "alerts_active",
        "gen_BIOMASS_mw", "gen_CCGT_mw", "gen_COAL_mw", "gen_NPSHYD_mw", "gen_NUCLEAR_mw", "gen_OCGT_mw", "gen_OIL_mw", "gen_OTHER_mw", "gen_PS_mw", "gen_WIND_mw",
        "gen_INTELEC_mw", "gen_INTEW_mw", "gen_INTFR_mw", "gen_INTGRNL_mw", "gen_INTIFA2_mw", "gen_INTIRL_mw", "gen_INTNED_mw", "gen_INTNEM_mw", "gen_INTNSL_mw", "gen_INTVKL_mw",
    };
    static readonly Dictionary<string, int> Index = Columns.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);

    readonly object _gate = new();
    public string Dir { get; }
    DateTime _last = DateTime.MinValue;

    public History(string dataDir) { Dir = Path.Combine(dataDir, "history"); }

    static string F(double? v) => v is { } d && !double.IsNaN(d) ? d.ToString("0.######", CultureInfo.InvariantCulture) : "";

    /// <summary>Appends one snapshot built from the feeds' current data. Returns false when there was nothing to record.</summary>
    public bool Record(Feeds f, DateTime nowUtc, int alertsActive)
    {
        var v = new double?[Columns.Length];
        void Set(string c, double? x) => v[Index[c]] = x;
        if (f.Freq.Data is { } fd) Set("frequency_hz", fd.Stats.Current);
        if (f.Demand.Data is { Rows.Length: > 0 } dd) { var r = dd.Rows[^1]; Set("national_demand_mw", r.InitialDemandOutturn); Set("transmission_demand_mw", r.InitialTransmissionSystemDemandOutturn); Set("demand_period", r.SettlementPeriod); }
        if (f.Price.Data is { Rows.Length: > 0 } pd) { var r = pd.Rows[^1]; Set("system_sell_price_gbp_per_mwh", r.SystemSellPrice); Set("system_buy_price_gbp_per_mwh", r.SystemBuyPrice); Set("net_imbalance_volume_mwh", r.NetImbalanceVolume); Set("price_period", r.SettlementPeriod); }
        if (f.Margin.Data is { } md)
        {
            var next = md.Lolp.Where(l => l.StartTime >= nowUtc.AddMinutes(-30)).Take(6).ToList();
            if (next.Count > 0) { Set("margin_lowest_next6_mw", next.Min(l => l.DeratedMargin)); Set("loss_of_load_probability_max_next6", next.Max(l => l.LossOfLoadProbability)); }
        }
        if (f.Fuel.Data is { } fu)
        {
            foreach (var r in fu.Rows) if (Index.TryGetValue("gen_" + r.FuelType + "_mw", out var i)) v[i] = r.Generation;
            Set("net_interconnector_mw", fu.Rows.Where(r => r.FuelType.StartsWith("INT", StringComparison.Ordinal)).Sum(r => r.Generation));
            Set("carbon_estimate_g_per_kwh", Carbon.Estimate(fu.Rows.Select(r => (r.FuelType, r.Generation)))?.Intensity);
        }
        if (f.InertiaEst.Data is { } ie) Set("inertia_estimate_gva_s", ie.Current);
        if (f.Acc.Data is { } ad) { Set("acceptances_today", ad.Count); Set("offer_volume_mwh_today", ad.OfferMwh); Set("bid_volume_mwh_today", ad.BidMwh); }
        Set("alerts_active", alertsActive);
        if (f.Freq.Data == null && f.Fuel.Data == null && f.Price.Data == null && f.Demand.Data == null) return false;
        lock (_gate)
        {
            if ((nowUtc - _last).TotalSeconds < 5) return false;
            _last = nowUtc;
            try
            {
                Directory.CreateDirectory(Dir);
                string path = Path.Combine(Dir, nowUtc.ToString("yyyy-MM-dd") + ".csv");
                bool fresh = !File.Exists(path) || new FileInfo(path).Length == 0;
                using var w = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
                if (fresh) w.Write("time_utc," + string.Join(",", Columns) + "\n");
                w.Write(nowUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") + "," + string.Join(",", v.Select(F)) + "\n");
            }
            catch (IOException e) { UI.Log.Info("history write failed: " + e.Message); return false; }
        }
        return true;
    }

    public IReadOnlyList<string> Files() => Directory.Exists(Dir) ? Directory.GetFiles(Dir, "*.csv").OrderBy(x => x).ToList() : new List<string>();

    /// <summary>Reads the newest <paramref name="maxFiles"/> daily files, oldest row first.</summary>
    public List<HistoryRow> Load(int maxFiles = 14)
    {
        var rows = new List<HistoryRow>();
        foreach (var file in Files().TakeLast(maxFiles))
        {
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs);
                var head = sr.ReadLine()?.Split(','); if (head == null || head.Length < 2) continue;
                var map = head.Skip(1).Select(c => Index.TryGetValue(c, out var i) ? i : -1).ToArray();
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    var p = line.Split(',');
                    if (p.Length < 2 || !DateTime.TryParse(p[0], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)) continue;
                    var v = new double?[Columns.Length];
                    for (int k = 1; k < p.Length && k - 1 < map.Length; k++)
                        if (map[k - 1] >= 0 && double.TryParse(p[k], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) v[map[k - 1]] = d;
                    rows.Add(new HistoryRow(DateTime.SpecifyKind(t, DateTimeKind.Utc), v));
                }
            }
            catch (IOException) { }
        }
        return rows;
    }

    public static int Col(string name) => Index[name];
}
