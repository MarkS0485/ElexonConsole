using System.Globalization;
using System.Text;
using System.Text.Json;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;

namespace ElexonConsole.Data;

/// <summary>Re-downloads the datasets the dashboard uses for a time window and writes raw JSON, a flat CSV per
/// dataset, the matching raw-capture lines and a manifest.json.</summary>
public static class Exporter
{
    static readonly JsonSerializerOptions Pretty = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task ExportWindowAsync(IElexonApi api, Store store, string dir, string label, Tag? tag, DateTime from, DateTime to, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        var datasets = new List<object>();
        foreach (var (name, paths) in Plan(from, to))
        {
            string? error = null; int records = 0;
            try
            {
                var elements = new List<string>();
                foreach (var p in paths)
                {
                    using var doc = JsonDocument.Parse(await api.GetRawAsync(p, ct));
                    foreach (var el in doc.RootElement.EnumerateArray()) elements.Add(el.GetRawText());
                }
                records = elements.Count;
                File.WriteAllText(Path.Combine(dir, name + ".json"), "[" + string.Join(",\n", elements) + "]", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(dir, name + ".csv"), ToCsv(name, elements), new UTF8Encoding(false));
            }
            catch (Exception e) when (e is not OperationCanceledException) { error = e.Message; }
            datasets.Add(new { name, urls = paths.Select(p => $"{ElexonApi.BaseUrl}/{p}").ToArray(), records, json = name + ".json", csv = name + ".csv", error });
        }
        int captured = CopyCapture(store, Path.Combine(dir, "capture.jsonl"), from, to.AddMinutes(5));
        var manifest = new
        {
            label, tag, note = tag?.Note,
            window = new { fromUtc = ElexonApi.T(from), toUtc = ElexonApi.T(to) },
            exportedUtc = ElexonApi.T(DateTime.UtcNow),
            source = "Elexon Insights Solution (BMRS), keyless public API; data under the Elexon licence",
            datasets,
            capture = new { file = "capture.jsonl", lines = captured, selection = "lines whose fetchedUtc is within the window plus 5 minutes" },
            notes = new[] { "INDO_ITSDO and DISEBSP are published per settlement day, so whole days overlapping the window are exported.",
                            "BOAV is exported for each settlement period overlapping the window (offer and bid sides)." },
        };
        File.WriteAllText(Path.Combine(dir, "manifest.json"), JsonSerializer.Serialize(manifest, Pretty));
    }

    static IEnumerable<(string, List<string>)> Plan(DateTime from, DateTime to)
    {
        yield return ("FREQ", new() { ElexonApi.Paths.Frequency(from, to) });
        yield return ("BOALF", new() { ElexonApi.Paths.Acceptances(from, to) });
        var boav = new List<string>();
        var (d0, p0) = SettlementTime.At(from); var (d1, p1) = SettlementTime.At(to);
        for (var d = d0; d <= d1; d = d.AddDays(1))
            for (int p = d == d0 ? p0 : 1; p <= (d == d1 ? p1 : SettlementTime.PeriodsInDay(d)); p++)
            { boav.Add(ElexonApi.Paths.Volumes(d, p, true)); boav.Add(ElexonApi.Paths.Volumes(d, p, false)); }
        yield return ("BOAV", boav);
        yield return ("FUELINST", new() { ElexonApi.Paths.FuelInst(from, to) });
        var days = Enumerable.Range(0, d1.DayNumber - d0.DayNumber + 1).Select(i => d0.AddDays(i)).ToList();
        yield return ("INDO_ITSDO", days.Select(d => ElexonApi.Paths.Demand(d, null)).ToList());
        yield return ("DISEBSP", days.Select(d => ElexonApi.Paths.Prices(d, null)).ToList());
        yield return ("SYSWARN", new() { ElexonApi.Paths.Warnings(from, to) });
        yield return ("LOLPDRM", new() { ElexonApi.Paths.LossOfLoad(from, to) });
        yield return ("MID", new() { ElexonApi.Paths.MarketIndex(from, to) });
        yield return ("DISBSAD", new() { ElexonApi.Paths.Disbsad(from, to) });
        yield return ("NETBSAD", new() { ElexonApi.Paths.Netbsad(from, to) });
    }

    static int CopyCapture(Store store, string outFile, DateTime from, DateTime to)
    {
        string a = ElexonApi.T(from), b = ElexonApi.T(to); int n = 0;
        using var w = new StreamWriter(outFile, false, new UTF8Encoding(false));
        foreach (var f in Directory.GetFiles(store.CaptureDir, "*.jsonl").OrderBy(x => x))
        {
            string day = Path.GetFileNameWithoutExtension(f);
            if (string.CompareOrdinal(day, from.AddDays(-1).ToString("yyyy-MM-dd")) < 0 || string.CompareOrdinal(day, to.AddDays(1).ToString("yyyy-MM-dd")) > 0) continue;
            foreach (var line in File.ReadLines(f))
            {
                int i = line.IndexOf("\"fetchedUtc\":\"", StringComparison.Ordinal);
                if (i < 0 || line.Length < i + 34) continue;
                string t = line.Substring(i + 14, 20);
                if (string.CompareOrdinal(t, a) >= 0 && string.CompareOrdinal(t, b) <= 0) { w.WriteLine(line); n++; }
            }
        }
        return n;
    }

    // ---- flat CSV ------------------------------------------------------------------------------------------------
    static readonly Dictionary<string, string> MoneyColumns = new(StringComparer.Ordinal)
    {
        ["DISEBSP.systemSellPrice"] = "system_sell_price_gbp_per_mwh", ["DISEBSP.systemBuyPrice"] = "system_buy_price_gbp_per_mwh",
        ["DISEBSP.sellPriceAdjustment"] = "sell_price_adjustment_gbp_per_mwh", ["DISEBSP.buyPriceAdjustment"] = "buy_price_adjustment_gbp_per_mwh",
        ["DISEBSP.replacementPrice"] = "replacement_price_gbp_per_mwh", ["DISEBSP.reserveScarcityPrice"] = "reserve_scarcity_price_gbp_per_mwh",
        ["LOLPDRM.deratedMargin"] = "derated_margin_mw", ["MID.price"] = "price_gbp_per_mwh", ["MID.volume"] = "volume_mwh", ["DISBSAD.cost"] = "cost_gbp", ["DISBSAD.volume"] = "volume_mwh",
        ["NETBSAD.netBuyPriceCostAdjustmentEnergy"] = "net_buy_price_cost_adjustment_energy_gbp", ["NETBSAD.netSellPriceCostAdjustmentEnergy"] = "net_sell_price_cost_adjustment_energy_gbp",
        ["NETBSAD.buyPricePriceAdjustment"] = "buy_price_adjustment_gbp_per_mwh", ["NETBSAD.sellPricePriceAdjustment"] = "sell_price_adjustment_gbp_per_mwh",
    };

    static string ToCsv(string dataset, List<string> elements)
    {
        var rows = new List<Dictionary<string, string>>(); var cols = new List<string>(); var seen = new HashSet<string>();
        foreach (var raw in elements)
        {
            using var doc = JsonDocument.Parse(raw); var row = new Dictionary<string, string>();
            Flatten("", doc.RootElement, row);
            foreach (var k in row.Keys) if (seen.Add(k)) cols.Add(k);
            rows.Add(row);
        }
        var sb = new StringBuilder(); sb.AppendLine(string.Join(",", cols.Select(c => Q(MoneyColumns.GetValueOrDefault(dataset + "." + c, c)))));
        foreach (var r in rows) sb.AppendLine(string.Join(",", cols.Select(c => Q(r.GetValueOrDefault(c, "")))));
        return sb.ToString();
    }

    static void Flatten(string prefix, JsonElement el, Dictionary<string, string> row)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in el.EnumerateObject()) Flatten(prefix == "" ? p.Name : prefix + "." + p.Name, p.Value, row);
                break;
            case JsonValueKind.String: row[prefix] = el.GetString() ?? ""; break;
            case JsonValueKind.Null: row[prefix] = ""; break;
            default: row[prefix] = el.GetRawText(); break;
        }
    }

    static string Q(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
