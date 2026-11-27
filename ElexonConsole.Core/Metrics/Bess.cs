using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ElexonConsole.Elexon;

namespace ElexonConsole.Metrics;

/// <summary>Battery settings, read from bess.json in the data folder (written with the defaults the first time). Everything here is an assumption the
/// user can change: the energy duration (MWh per MW of rated export), the round-trip efficiency, and which BM units count as batteries.</summary>
public sealed class BessConfig
{
    /// <summary>Assumed hours of storage at rated export power for every battery without its own value. Default 2 h.</summary>
    public double DurationHours { get; set; } = 2;
    /// <summary>Assumed round-trip efficiency, 0..1. Default 0.85. Split evenly: charging stores sqrt(RTE) of the energy taken, discharging draws 1/sqrt(RTE).</summary>
    public double RoundTripEfficiency { get; set; } = 0.85;
    /// <summary>BM unit ids always treated as batteries (added to what the rule finds).</summary>
    public List<string> Include { get; set; } = new();
    /// <summary>BM unit ids never treated as batteries.</summary>
    public List<string> Exclude { get; set; } = new();
    /// <summary>Per-unit duration in hours, by BM unit id (overrides <see cref="DurationHours"/>).</summary>
    public Dictionary<string, double> UnitDurationHours { get; set; } = new();

    static readonly JsonSerializerOptions Opt = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public const string FileName = "bess.json";

    /// <summary>Reads bess.json from the data folder, writing a default one (to edit) if there is none.</summary>
    public static BessConfig Load(string dataDir)
    {
        var path = Path.Combine(dataDir, FileName); var c = new BessConfig();
        try
        {
            if (File.Exists(path)) c = JsonSerializer.Deserialize<BessConfig>(File.ReadAllText(path), Opt) ?? c;
            else { Directory.CreateDirectory(dataDir); File.WriteAllText(path, JsonSerializer.Serialize(c, Opt)); }
        }
        catch (JsonException) { } catch (IOException) { } catch (UnauthorizedAccessException) { }
        if (!(c.DurationHours > 0)) c.DurationHours = 2;
        if (!(c.RoundTripEfficiency > 0 && c.RoundTripEfficiency <= 1)) c.RoundTripEfficiency = 0.85;
        return c;
    }
}

/// <summary>A BM unit treated as a battery. <paramref name="Why"/> says which part of the rule matched.</summary>
public sealed record BessUnit(string Id, string Name, string Party, double ExportMw, double ImportMw, double DurationH, string Why)
{
    public double EnergyMwh => ExportMw * DurationH;
}

/// <summary>Finds GB battery BM units in Elexon's reference list. Elexon has no battery fuel type (batteries are OTHER or blank), so the rule is:
/// a transmission (T_) or embedded (E_) unit, fuel type OTHER or blank (so pumped storage PS, CCGT and nuclear are out), import and export
/// capacity both published and within a factor of two of each other, and either the name or lead party says battery, BESS or storage, or the
/// id follows the battery naming habit of a station code ending in B (T_THURB-1, E_ARBRB-1). bess.json include and exclude lists override the rule.</summary>
public static class BessIdentify
{
    static readonly Regex Words = new(@"batter|\bbess\b|storage", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex IdB = new(@"^[TE]_[A-Z0-9]{3,5}B-\d+$", RegexOptions.Compiled);

    public static List<BessUnit> Find(IEnumerable<Bmu> all, BessConfig cfg)
    {
        var res = new List<BessUnit>(); var ex = new HashSet<string>(cfg.Exclude, StringComparer.OrdinalIgnoreCase); var inc = new HashSet<string>(cfg.Include, StringComparer.OrdinalIgnoreCase);
        foreach (var b in all)
        {
            var id = b.ElexonBmUnit; if (id == null || ex.Contains(id)) continue;
            double g = b.GenerationCapacity ?? 0, d = Math.Abs(b.DemandCapacity ?? 0);
            string? why = null;
            if (inc.Contains(id)) why = "include list";
            else if (b.BmUnitType is "T" or "E" && (b.FuelType is null or "OTHER") && g > 0 && d > 0 && d >= 0.5 * g && d <= 2 * g)
                why = Words.IsMatch(b.BmUnitName ?? "") ? "name" : Words.IsMatch(b.LeadPartyName ?? "") ? "lead party" : IdB.IsMatch(id) ? "id pattern" : null;
            if (why == null) continue;
            res.Add(new BessUnit(id, string.IsNullOrWhiteSpace(b.BmUnitName) || b.BmUnitName == id ? (b.LeadPartyName ?? id) : b.BmUnitName!, b.LeadPartyName ?? "", g, d,
                cfg.UnitDurationHours.TryGetValue(id, out var h) && h > 0 ? h : cfg.DurationHours, why));
        }
        return res.OrderBy(u => u.Id, StringComparer.Ordinal).ToList();
    }
}

/// <summary>One battery over the settlement day. MW is scheduled (PN overridden by accepted BOALF levels), not metered.
/// SoC figures are estimates in MWh with a feasible range; <see cref="Consistent"/> is false when the day's swing does not fit the assumed energy capacity.</summary>
public sealed record BessUnitDay(BessUnit Unit, double NowMw, double MwhOut, double MwhIn, double SocMwh, double SocLoMwh, double SocHiMwh, bool Consistent, double PnCoverage, int Acceptances)
{
    public double SocPct => Unit.EnergyMwh > 0 ? 100 * SocMwh / Unit.EnergyMwh : 0;
    public double SocLoPct => Unit.EnergyMwh > 0 ? 100 * SocLoMwh / Unit.EnergyMwh : 0;
    public double SocHiPct => Unit.EnergyMwh > 0 ? 100 * SocHiMwh / Unit.EnergyMwh : 0;
    public string State => NowMw >= BessModel.ActiveMw ? "DISCHARGING" : NowMw <= -BessModel.ActiveMw ? "CHARGING" : "IDLE";
}

/// <summary>The fleet for the day: per-minute fleet MW (past = PN plus accepted levels up to now; after now = the notified plan), KPIs, per-unit rows and notes on gaps.</summary>
public sealed record BessReport(DateOnly Date, DateTime NowUtc, DateTime MidnightUtc, int NowMinute, double[] FleetMw, int[] FleetKnown, IReadOnlyList<BessUnitDay> Units,
    double DischargingMw, double ChargingMw, double NetMw, int Active, double CapacityMw, double EnergyMwh, double MwhOut, double MwhIn,
    double FleetSocPct, double FleetSocLoPct, double FleetSocHiPct, double UtilisationPct, string Headline, IReadOnlyList<string> Notes);

/// <summary>Builds the battery report from PN and BOALF. No API call here: the caller fetches PN for the units (one PnDayAsync per ~40 units) and passes today's BOALF rows.</summary>
public static class BessModel
{
    /// <summary>A unit counts as charging or discharging at or above this many MW.</summary>
    public const double ActiveMw = 1;

    public static BessReport Build(DateOnly date, DateTime nowUtc, IReadOnlyList<BessUnit> units, IEnumerable<Physical> pn, IEnumerable<Boalf> acc, BessConfig cfg, IEnumerable<string>? notesIn = null)
    {
        var mid = SettlementTime.MidnightUtc(date); int minutes = SettlementTime.PeriodsInDay(date) * 30;
        int now = Math.Clamp((int)Math.Floor((nowUtc - mid).TotalMinutes), 0, minutes);
        var pnBy = pn.Where(p => p.BmUnit != null).GroupBy(p => p.BmUnit!).ToDictionary(g => g.Key, g => g.ToList());
        var accBy = acc.GroupBy(a => a.Unit).ToDictionary(g => g.Key, g => g.OrderBy(a => a.AcceptanceNumber).ThenBy(a => a.TimeFrom).ToList());
        double eta = Math.Sqrt(cfg.RoundTripEfficiency);
        var fleet = new double[minutes]; var known0 = new int[minutes]; var rows = new List<BessUnitDay>(); var notes = new List<string>(notesIn ?? Array.Empty<string>());
        int noPn = 0;

        void Fill(double[] arr, DateTime from, DateTime to, double l0, double l1)
        {
            double span = (to - from).TotalMinutes; if (span <= 0) return;
            int a = Math.Max(0, (int)Math.Ceiling((from - mid).TotalMinutes - 0.5)), b = Math.Min(minutes, (int)Math.Ceiling((to - mid).TotalMinutes - 0.5));
            for (int m = a; m < b; m++) { double f = Math.Clamp((m + 0.5 - (from - mid).TotalMinutes) / span, 0, 1); arr[m] = l0 + (l1 - l0) * f; }
        }

        foreach (var u in units)
        {
            var mw = new double[minutes]; Array.Fill(mw, double.NaN);
            if (pnBy.TryGetValue(u.Id, out var ps)) foreach (var p in ps.OrderBy(p => p.TimeFrom)) Fill(mw, p.TimeFrom, p.TimeTo, p.LevelFrom, p.LevelTo);
            int accN = 0;
            if (accBy.TryGetValue(u.Id, out var al)) { var acArr = new double[minutes]; Array.Fill(acArr, double.NaN); foreach (var a in al) Fill(acArr, a.TimeFrom, a.TimeTo, a.LevelFrom, a.LevelTo);
                for (int m = 0; m < minutes; m++) if (!double.IsNaN(acArr[m])) mw[m] = acArr[m]; accN = al.Select(a => a.AcceptanceNumber).Distinct().Count(); }
            int known = 0; double outE = 0, inE = 0, path = 0, pMin = 0, pMax = 0;
            for (int m = 0; m < minutes; m++)
            {
                double v = double.IsNaN(mw[m]) ? 0 : mw[m]; fleet[m] += v; if (!double.IsNaN(mw[m])) known0[m]++;
                if (m >= now) continue;
                if (!double.IsNaN(mw[m])) known++;
                if (v > 0) { outE += v / 60; path -= v / eta / 60; } else { inE += -v / 60; path += -v * eta / 60; }
                pMin = Math.Min(pMin, path); pMax = Math.Max(pMax, path);
            }
            double cap = u.EnergyMwh, lo0 = -pMin, hi0 = cap - pMax; bool ok = lo0 <= hi0 + 1e-9;
            double est = Math.Clamp(lo0 + path, 0, cap), lo = ok ? Math.Clamp(lo0 + path, 0, cap) : 0, hi = ok ? Math.Clamp(hi0 + path, 0, cap) : cap;
            double cov = now == 0 ? 1 : (double)known / now; if (cov < 0.5) noPn++;
            double nowMw = now < minutes && !double.IsNaN(mw[Math.Min(now, minutes - 1)]) ? mw[Math.Min(now, minutes - 1)] : 0;
            rows.Add(new BessUnitDay(u, nowMw, outE, inE, est, lo, hi, ok, cov, accN));
        }
        double dis = rows.Where(r => r.NowMw > 0).Sum(r => r.NowMw), chg = rows.Where(r => r.NowMw < 0).Sum(r => -r.NowMw), capMw = units.Sum(u => u.ExportMw), eMwh = units.Sum(u => u.EnergyMwh);
        int active = rows.Count(r => Math.Abs(r.NowMw) >= ActiveMw);
        double soc = eMwh > 0 ? 100 * rows.Sum(r => r.SocMwh) / eMwh : 0, socLo = eMwh > 0 ? 100 * rows.Sum(r => r.SocLoMwh) / eMwh : 0, socHi = eMwh > 0 ? 100 * rows.Sum(r => r.SocHiMwh) / eMwh : 0;
        if (noPn > 0) notes.Add($"{noPn} of {units.Count} units have no physical notification for most of the day so far; they are counted as 0 MW.");
        int bad = rows.Count(r => !r.Consistent); if (bad > 0) notes.Add($"{bad} units moved more energy today than their assumed capacity allows (duration too short?); their range is shown as 0-100%.");
        if (now < 60) notes.Add("Less than an hour of the settlement day so far: the state-of-charge range is wide.");
        string head = units.Count == 0 ? "No battery units identified in the reference list yet." :
            $"GB batteries are discharging {W0(dis)} MW and charging {W0(chg)} MW across {active} active units (net {(dis - chg >= 0 ? "+" : "-")}{W0(Math.Abs(dis - chg))} MW); estimated fleet state of charge ~{soc:0}% (range {socLo:0}-{socHi:0}%).";
        return new BessReport(date, nowUtc, mid, now, fleet, known0, rows, dis, chg, dis - chg, active, capMw, eMwh, rows.Sum(r => r.MwhOut), rows.Sum(r => r.MwhIn),
            soc, socLo, socHi, capMw > 0 ? 100 * (dis + chg) / capMw : 0, head, notes);
    }

    static string W0(double v) => v.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>Writes the day so far to bess/bess-yyyy-MM-dd.csv in the data folder: one row per settlement period for the fleet and each unit
    /// (scheduled MWh out and in), plus bess-units-yyyy-MM-dd.csv with each unit's totals and SoC estimate, so the day can be looked at again without the network. Overwritten on each call.</summary>
    public static string? WriteCsv(string dataDir, BessReport r)
    {
        try
        {
            var dir = Path.Combine(dataDir, "bess"); Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"bess-{r.Date:yyyy-MM-dd}.csv");
            var sb = new StringBuilder("settlement_date,period,start_utc,fleet_avg_mw,fleet_mwh_out,fleet_mwh_in,scheduled_not_metered\n");
            int periods = r.FleetMw.Length / 30;
            for (int p = 0; p < periods && p * 30 < r.NowMinute; p++)
            {
                double o = 0, i = 0, s = 0; int n = Math.Min(30, r.NowMinute - p * 30);
                for (int m = p * 30; m < p * 30 + n; m++) { var v = r.FleetMw[m]; s += v; if (v > 0) o += v / 60; else i += -v / 60; }
                sb.Append(CultureInfo.InvariantCulture, $"{r.Date:yyyy-MM-dd},{p + 1},{r.MidnightUtc.AddMinutes(30 * p):yyyy-MM-ddTHH:mm:ssZ},{s / n:0.0},{o:0.00},{i:0.00},true\n");
            }
            File.WriteAllText(path, sb.ToString());
            var su = new StringBuilder("settlement_date,unit,name,export_mw,assumed_duration_h,mwh_out,mwh_in,now_mw,soc_estimate_pct,soc_low_pct,soc_high_pct,consistent,pn_coverage,acceptances\n");
            foreach (var u in r.Units)
                su.Append(CultureInfo.InvariantCulture, $"{r.Date:yyyy-MM-dd},{u.Unit.Id},\"{u.Unit.Name.Replace("\"", "'")}\",{u.Unit.ExportMw:0.0},{u.Unit.DurationH:0.##},{u.MwhOut:0.00},{u.MwhIn:0.00},{u.NowMw:0.0},{u.SocPct:0.0},{u.SocLoPct:0.0},{u.SocHiPct:0.0},{(u.Consistent ? "true" : "false")},{u.PnCoverage:0.00},{u.Acceptances}\n");
            File.WriteAllText(Path.Combine(dir, $"bess-units-{r.Date:yyyy-MM-dd}.csv"), su.ToString());
            return path;
        }
        catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
    }
}

/// <summary>Loads the battery report: identifies the units from the reference list the acceptance feed already holds, fetches the day's PN for them in
/// chunks of 40 units (datasets/PN/stream, through the shared client, so the request counts, rate-limit handling and capture apply), takes today's BOALF
/// rows from the acceptance feed (no extra request), builds the report and writes the day's CSVs.</summary>
public static class BessLoader
{
    public static async Task<BessReport> LoadAsync(ElexonConsole.UI.Feeds feeds, BessConfig cfg, string dataDir, CancellationToken ct)
    {
        var now = DateTime.UtcNow; var d = SettlementTime.LocalDate(now); var mid = SettlementTime.MidnightUtc(d);
        IReadOnlyList<Bmu> refs = feeds.RefBmus; if (refs.Count == 0) refs = await feeds.Api.BmUnitsAsync(ct);
        var units = BessIdentify.Find(refs, cfg);
        var pn = new List<Physical>(); var notes = new List<string>(); int failed = 0; string? firstErr = null;
        foreach (var chunk in units.Chunk(40))
        {
            try
            {
                var rows = await feeds.Api.PnDayAsync(d, chunk.Select(u => u.Id).ToList(), ct);
                foreach (var r in rows) feeds.Store.IsNew("PN", r.Raw, now);
                pn.AddRange(rows.Select(r => r.V));
            }
            catch (Exception e) when (e is not OperationCanceledException) { failed += chunk.Length; firstErr ??= e.Message; }
        }
        feeds.Store.Flush();
        if (units.Count > 0 && failed == units.Count) throw new InvalidOperationException("physical notifications could not be loaded: " + firstErr);
        if (failed > 0) notes.Add($"PARTIAL: physical notifications for {failed} units could not be loaded ({firstErr}); they are counted as 0 MW.");
        if (!feeds.Acc.HasData) notes.Add("Acceptances (BOALF) not loaded yet: levels are the notified plan (PN) only.");
        var ids = units.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        var acc = feeds.AccRows.Where(a => ids.Contains(a.Unit) && a.TimeTo > mid).ToList();
        var rep = BessModel.Build(d, now, units, pn, acc, cfg, notes);
        BessModel.WriteCsv(dataDir, rep);
        return rep;
    }
}