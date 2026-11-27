using System.Text;
using System.Text.Json;

namespace ElexonConsole.Data;

public sealed record Tag(int N, string LocalTime, string UtcTime, string SettlementDate, int Period, string? Note,
    string WindowFromUtc, string WindowToUtc, int BeforeMin, int AfterMin);

/// <summary>Data folder: per-day raw capture (capture/yyyy-MM-dd.jsonl) and tags.jsonl. Capture lines are
/// {"dataset":..,"fetchedUtc":..,"raw":&lt;exactly the JSON Elexon published&gt;}.</summary>
/// <summary>Per settlement date and dataset: how much of it the local capture holds.</summary>
public sealed class IdxEntry
{
    public int Records { get; set; }
    public SortedSet<int> Periods { get; set; } = new();
    public string? FirstFetchedUtc { get; set; }
    public string? LastFetchedUtc { get; set; }
    /// <summary>The whole settlement day of this dataset was fetched from Elexon (not just a live tail).</summary>
    public bool Full { get; set; }
}

public sealed class Store
{
    static readonly System.Text.RegularExpressions.Regex DateRx = new("\"settlementDate\":\"(\\d{4}-\\d\\d-\\d\\d)\"", System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly System.Text.RegularExpressions.Regex PeriodRx = new("\"settlementPeriod(?:From)?\":(\\d+)", System.Text.RegularExpressions.RegexOptions.Compiled);
    Dictionary<string, Dictionary<string, IdxEntry>> _index = new();
    bool _indexDirty; DateTime _indexSaved = DateTime.MinValue;
    public string IndexPath => Path.Combine(Dir, "index", "index.json");
    public const string CaptureDirName = "capture";
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly object _gate = new();
    readonly Dictionary<string, HashSet<ulong>> _seen = new();
    readonly Task _prefill;
    readonly List<Tag> _tags = new();
    StreamWriter? _writer; string? _writerDay;

    public string Dir { get; }
    public string TagsPath => Path.Combine(Dir, "tags.jsonl");
    public string CaptureDir => Path.Combine(Dir, CaptureDirName);

    public static string DefaultDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ElexonConsole");

    public Store(string? dir)
    {
        Dir = Path.GetFullPath(dir ?? DefaultDir());
        Directory.CreateDirectory(CaptureDir); Directory.CreateDirectory(Path.Combine(Dir, "index"));
        try { if (File.Exists(IndexPath)) _index = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, IdxEntry>>>(File.ReadAllText(IndexPath), Json) ?? new(); } catch (JsonException) { }
        if (File.Exists(TagsPath))
            foreach (var line in File.ReadLines(TagsPath))
                try { var t = JsonSerializer.Deserialize<Tag>(line, Json); if (t != null) _tags.Add(t); } catch (JsonException) { }
        // Prefill the de-duplication sets (64-bit hashes, not strings) from the last two days of capture so a restart
        // does not re-write records. It runs in the background; only the feeds wait for it, never the UI.
        _prefill = Task.Run(Prefill);
    }

    void Prefill()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); int n = 0;
        try
        {
            var local = new Dictionary<string, HashSet<ulong>>();
            foreach (var f in Directory.GetFiles(CaptureDir, "*.jsonl").OrderByDescending(x => x).Take(2))
            {
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs);
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    int i = line.IndexOf("\"raw\":", StringComparison.Ordinal);
                    if (i < 0 || line.Length < 14) continue;
                    string ds = line.Substring(12, line.IndexOf('"', 12) - 12);
                    if (!local.TryGetValue(ds, out var set)) local[ds] = set = new HashSet<ulong>();
                    set.Add(Hash64(line.AsSpan(i + 6, line.Length - i - 7))); n++;
                }
            }
            lock (_gate) foreach (var (ds, set) in local) Seen(ds).UnionWith(set);
        }
        catch (Exception e) { UI.Log.Info("store prefill failed: " + e.Message); }
        UI.Log.Info($"store prefill done: {n} capture records hashed in {sw.ElapsedMilliseconds} ms");
    }

    static ulong Hash64(ReadOnlySpan<char> s)
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
        return h;
    }

    HashSet<ulong> Seen(string ds) => _seen.TryGetValue(ds, out var s) ? s : _seen[ds] = new HashSet<ulong>();

    /// <summary>True (and the record is appended to the day's capture file) the first time this exact raw JSON is seen.</summary>
    public bool IsNew(string dataset, string raw, DateTime fetchedUtc)
    {
        _prefill.Wait();   // called from background fetch tasks only
        lock (_gate)
        {
            if (!Seen(dataset).Add(Hash64(raw))) return false;
            string day = fetchedUtc.ToString("yyyy-MM-dd");
            if (_writerDay != day)
            {
                _writer?.Dispose();
                _writer = new StreamWriter(new FileStream(Path.Combine(CaptureDir, day + ".jsonl"), FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                _writerDay = day;
            }
            _writer!.Write("{\"dataset\":\"" + dataset + "\",\"fetchedUtc\":\"" + fetchedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") + "\",\"raw\":" + raw + "}\n");
            Track(dataset, raw, fetchedUtc);
            return true;
        }
    }

    void Track(string dataset, string raw, DateTime fetchedUtc)
    {
        var dm = DateRx.Match(raw); if (!dm.Success) return;
        var e = Entry(dm.Groups[1].Value, dataset, create: true)!;
        string f = fetchedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        e.Records++; e.FirstFetchedUtc ??= f; e.LastFetchedUtc = f;
        var pm = PeriodRx.Match(raw); if (pm.Success) e.Periods.Add(int.Parse(pm.Groups[1].Value));
        _indexDirty = true;
    }

    IdxEntry? Entry(string date, string dataset, bool create = false)
    {
        if (!_index.TryGetValue(date, out var ds)) { if (!create) return null; _index[date] = ds = new(); }
        if (!ds.TryGetValue(dataset, out var e)) { if (!create) return null; ds[dataset] = e = new IdxEntry(); }
        return e;
    }

    /// <summary>What the local capture holds for a settlement date and dataset (null when nothing).</summary>
    public IdxEntry? Coverage(DateOnly date, string dataset) { lock (_gate) return Entry(date.ToString("yyyy-MM-dd"), dataset); }

    /// <summary>Records that the whole settlement day of this dataset has been fetched and captured.</summary>
    public void MarkFull(string dataset, DateOnly date)
    {
        lock (_gate)
        {
            var e = Entry(date.ToString("yyyy-MM-dd"), dataset, create: true)!;
            e.Full = true; e.LastFetchedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"); e.FirstFetchedUtc ??= e.LastFetchedUtc; _indexDirty = true;
        }
    }

    /// <summary>Raw JSON of every captured record of a dataset whose settlementDate is <paramref name="date"/>.</summary>
    public List<string> ReadCaptured(string dataset, DateOnly date)
    {
        Flush();
        var res = new List<string>();
        string prefix = "{\"dataset\":\"" + dataset + "\"", want = "\"settlementDate\":\"" + date.ToString("yyyy-MM-dd") + "\"";
        for (int k = -1; k <= 3; k++)
        {
            string f = Path.Combine(CaptureDir, date.ToDateTime(TimeOnly.MinValue).AddDays(k).ToString("yyyy-MM-dd") + ".jsonl");
            if (!File.Exists(f)) continue;
            using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs);
            string? line;
            while ((line = sr.ReadLine()) != null)
            {
                if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
                int i = line.IndexOf("\"raw\":", StringComparison.Ordinal);
                if (i < 0) continue;
                string raw = line.Substring(i + 6, line.Length - i - 7);
                if (raw.Contains(want, StringComparison.Ordinal)) res.Add(raw);
            }
        }
        return res;
    }

    public void Flush(bool saveIndex = false)
    {
        lock (_gate)
        {
            _writer?.Flush();
            if (_indexDirty && (saveIndex || (DateTime.UtcNow - _indexSaved).TotalSeconds > 20))
            {
                File.WriteAllText(IndexPath, JsonSerializer.Serialize(_index, Json));
                _indexDirty = false; _indexSaved = DateTime.UtcNow;
            }
        }
    }

    public IReadOnlyList<Tag> Tags { get { lock (_gate) return _tags.ToList(); } }

    public Tag AddTag(DateTime nowUtc, string? note, int before, int after, Func<DateTime, DateTime> toLocal, Func<DateTime, (DateOnly, int)> settlement)
    {
        lock (_gate)
        {
            var (d, p) = settlement(nowUtc);
            var tag = new Tag(_tags.Count + 1, toLocal(nowUtc).ToString("yyyy-MM-dd'T'HH:mm:ss"), nowUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                d.ToString("yyyy-MM-dd"), p, string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                nowUtc.AddMinutes(-before).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), nowUtc.AddMinutes(after).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), before, after);
            File.AppendAllText(TagsPath, JsonSerializer.Serialize(tag, Json) + "\n");
            _tags.Add(tag);
            return tag;
        }
    }
}
