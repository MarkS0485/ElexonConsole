using System.Globalization;
using System.Text;
using System.Text.Json;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using ElexonConsole.UI;

namespace ElexonConsole.Data;

/// <summary>
/// Saves the data around a tag without any further command. At the moment of tagging it writes what the live feeds already
/// hold for the window so far (frequency readings, balancing acceptances, system prices and net imbalance, generation mix,
/// the history rows) as CSV in tag-data/tag-N/. Once the tag's "after" window has passed (plus a few minutes for Elexon to
/// publish), it runs the same export as the <c>export --tag</c> command into the same folder, which adds the full raw JSON
/// and CSV per dataset and manifest.json. The export is the only network use and only happens because a tag was made;
/// <c>--no-tag-export</c> turns it off. A tag whose export did not finish before the app closed is finished at the next start.
/// </summary>
public sealed class TagSaver
{
    readonly IElexonApi _api; readonly Store _store;
    /// <summary>When false only the local snapshot is written and nothing is downloaded (--no-tag-export).</summary>
    public bool Download { get; set; } = true;
    readonly List<(Tag Tag, DateTime Due)> _pending = new(); readonly object _gate = new();
    volatile bool _busy;
    public string RootDir => Path.Combine(_store.Dir, "tag-data");
    public string DirOf(Tag t) => Path.Combine(RootDir, "tag-" + t.N);

    public TagSaver(IElexonApi api, Store store)
    {
        _api = api; _store = store;
        // pick up tags whose export was still waiting when the app last closed
        if (Directory.Exists(RootDir))
            foreach (var d in Directory.GetDirectories(RootDir))
                if (File.Exists(Path.Combine(d, "pending.json")))
                    try
                    {
                        var t = JsonSerializer.Deserialize<Tag>(File.ReadAllText(Path.Combine(d, "pending.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web));
                        if (t != null) _pending.Add((t, Due(t)));
                    }
                    catch (JsonException) { }
    }

    static DateTime Utc(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
    static DateTime Due(Tag t) => Utc(t.WindowToUtc).AddMinutes(3);
    public int PendingCount { get { lock (_gate) return _pending.Count; } }
    public DateTime? NextDue { get { lock (_gate) return _pending.Count == 0 ? null : _pending.Min(p => p.Due); } }

    static string Q(string? s) => s != null && s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s ?? "";
    static string Iso(DateTime t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Writes the snapshot of what is known now and queues the full export. Never throws.</summary>
    public string? OnTag(Tag tag, Feeds f, History? history)
    {
        try
        {
            var dir = DirOf(tag); Directory.CreateDirectory(dir);
            var from = Utc(tag.WindowFromUtc); var to = Utc(tag.WindowToUtc); var now = DateTime.UtcNow; var end = now < to ? now : to;
            var enc = new UTF8Encoding(false);
            // frequency
            if (f.Freq.Data is { } fd)
                File.WriteAllText(Path.Combine(dir, "snapshot-frequency.csv"), "time_utc,frequency_hz\n" + string.Concat(fd.Points.Where(p => p.MeasurementTime >= from && p.MeasurementTime <= end).Select(p => $"{Iso(p.MeasurementTime)},{N(p.Frequency)}\n")), enc);
            // balancing acceptances (BOALF rows) accepted in the window
            var acc = f.AccRows.Where(a => a.AcceptanceTime >= from && a.AcceptanceTime <= end).OrderBy(a => a.AcceptanceTime).ToList();
            File.WriteAllText(Path.Combine(dir, "snapshot-acceptances.csv"),
                "bm_unit,acceptance_number,acceptance_time_utc,time_from_utc,time_to_utc,level_from_mw,level_to_mw,system_operator_flag\n" +
                string.Concat(acc.Select(a => $"{Q(a.Unit)},{a.AcceptanceNumber},{Iso(a.AcceptanceTime)},{Iso(a.TimeFrom)},{Iso(a.TimeTo)},{N(a.LevelFrom)},{N(a.LevelTo)},{a.SoFlag}\n")), enc);
            // system prices and net imbalance for the periods the window touches
            if (f.Price.Data is { } pd)
            {
                var rows = pd.Rows.Where(r => { var t = r.StartTime; return t.AddMinutes(30) > from && t <= end; });
                File.WriteAllText(Path.Combine(dir, "snapshot-system-prices.csv"), "start_utc,settlement_period,system_sell_price_gbp_per_mwh,system_buy_price_gbp_per_mwh,net_imbalance_volume_mwh\n" +
                    string.Concat(rows.Select(r => $"{Iso(r.StartTime)},{r.SettlementPeriod},{N(r.SystemSellPrice)},{N(r.SystemBuyPrice)},{N(r.NetImbalanceVolume)}\n")), enc);
            }
            // generation mix snapshots
            if (f.FuelToday is { } fu)
            {
                var codes = fu.Snaps.SelectMany(s => s.Mw.Keys).Distinct().OrderBy(c => c).ToList();
                File.WriteAllText(Path.Combine(dir, "snapshot-generation.csv"), "time_utc," + string.Join(",", codes.Select(c => c + "_mw")) + "\n" +
                    string.Concat(fu.Snaps.Where(s => s.T >= from && s.T <= end).Select(s => Iso(s.T) + "," + string.Join(",", codes.Select(c => s.Mw.TryGetValue(c, out var v) ? N(v) : "")) + "\n")), enc);
            }
            // recorded history rows
            if (history != null)
            {
                var rows = history.Load(3).Where(r => r.T >= from && r.T <= end).ToList();
                File.WriteAllText(Path.Combine(dir, "snapshot-history.csv"), "time_utc," + string.Join(",", History.Columns) + "\n" +
                    string.Concat(rows.Select(r => Iso(r.T) + "," + string.Join(",", r.V.Select(v => v is { } d ? N(d) : "")) + "\n")), enc);
            }
            File.WriteAllText(Path.Combine(dir, "tag.json"), JsonSerializer.Serialize(tag, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), enc);
            File.WriteAllText(Path.Combine(dir, "README.txt"),
                $"Tag #{tag.N}: {tag.Note}\nSaved at {tag.UtcTime} UTC. Window {tag.WindowFromUtc} to {tag.WindowToUtc}.\n" +
                "snapshot-*.csv hold what the dashboard had already received when the tag was made (the part of the window before the tag).\n" +
                (Download ? "When the window has passed the app downloads the full data for it into this folder (manifest.json lists it).\n" : "Full download is off (--no-tag-export); run: ElexonConsole export --tag " + tag.N + " --out <dir>\n"), enc);
            if (Download)
            {
                File.WriteAllText(Path.Combine(dir, "pending.json"), JsonSerializer.Serialize(tag, new JsonSerializerOptions(JsonSerializerDefaults.Web)), enc);
                lock (_gate) _pending.Add((tag, Due(tag)));
            }
            return dir;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { UI.Log.Info("tag snapshot failed: " + e.Message); return null; }
    }

    /// <summary>Runs any export that is due. Call about every 15 seconds; it returns at once when one is already running.</summary>
    public async Task RunDueAsync(DateTime nowUtc, CancellationToken ct)
    {
        if (_busy || !Download) return;
        (Tag Tag, DateTime Due) job;
        lock (_gate) { var due = _pending.Where(p => p.Due <= nowUtc).OrderBy(p => p.Due).ToList(); if (due.Count == 0) return; job = due[0]; }
        _busy = true;
        try
        {
            var t = job.Tag; var dir = DirOf(t);
            UI.Log.Info($"tag {t.N}: exporting window data into {dir}");
            await Exporter.ExportWindowAsync(_api, _store, dir, "tag-" + t.N, t, Utc(t.WindowFromUtc), Utc(t.WindowToUtc), ct);
            try { File.Delete(Path.Combine(dir, "pending.json")); } catch (IOException) { }
            lock (_gate) _pending.RemoveAll(p => p.Tag.N == t.N);
            UI.Log.Info($"tag {t.N}: export done");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            UI.Log.Info("tag export failed, will retry: " + e.Message);
            lock (_gate) { var i = _pending.FindIndex(p => p.Tag.N == job.Tag.N); if (i >= 0) _pending[i] = (_pending[i].Tag, nowUtc.AddMinutes(5)); }
        }
        finally { _busy = false; }
    }
}
