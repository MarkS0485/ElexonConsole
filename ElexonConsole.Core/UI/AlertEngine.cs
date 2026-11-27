using ElexonConsole.Metrics;

namespace ElexonConsole.UI;

public sealed record AlertEvent(DateTime Utc, string Kind, string Message);

/// <summary>Checks the live feeds against the configured thresholds. A condition raises an alert when it becomes true and
/// is cleared when it stops being true. A new alert is written to the diagnostic log and to alerts.log in the data folder,
/// and sounds the terminal bell (at most once per kind per cooldown). Evaluation only reads data the feeds already hold.</summary>
public sealed class AlertEngine
{
    readonly object _gate = new();
    readonly Dictionary<string, AlertEvent> _active = new();
    readonly List<AlertEvent> _log = new();
    readonly Dictionary<string, DateTime> _belled = new();
    readonly HashSet<string> _warnSeen = new();
    readonly Dictionary<string, int> _hpSeen = new();   // acceptance key -> beeps it triggered (persisted so a restart never beeps twice)
    readonly string? _hpFile;
    bool _hpLoaded;
    public BeepQueue Beeps { get; }
    readonly IBeepSink _sink;
    /// <summary>Beeps a high-price acceptance triggered, or null when it has not been handled in live mode.</summary>
    public int? BeepsFor(string key) { lock (_gate) return _hpSeen.TryGetValue(key, out var n) ? n : null; }
    readonly string? _file;
    DateTime? _freqChecked; bool _first = true;

    public AlertConfig Cfg { get; }
    public bool Muted { get; set; }
    /// <summary>True when the bell may sound (live display only).</summary>
    public bool Live { get; set; }
    public DateTime? LastEvaluated { get; private set; }

    public AlertEngine(AlertConfig cfg, string? dataDir, IBeepSink? sink = null) { Cfg = cfg; _sink = sink ?? new ConsoleBeepSink(); Beeps = new BeepQueue(_sink); _file = dataDir == null ? null : Path.Combine(dataDir, "alerts.log"); _hpFile = dataDir == null ? null : Path.Combine(dataDir, "high-price-seen.tsv"); }

    public IReadOnlyList<AlertEvent> Active { get { lock (_gate) return _active.Values.OrderByDescending(a => a.Utc).ToList(); } }
    public IReadOnlyList<AlertEvent> Events { get { lock (_gate) return _log.ToList(); } }
    public void ClearLog() { lock (_gate) _log.Clear(); }

    void Raise(string key, string kind, string msg, DateTime now, bool sticky)
    {
        lock (_gate)
        {
            if (sticky && _active.ContainsKey(key)) return;
            var ev = new AlertEvent(now, kind, msg);
            if (sticky) _active[key] = ev;
            _log.Insert(0, ev); if (_log.Count > 500) _log.RemoveAt(_log.Count - 1);
            UI.Log.Info($"ALERT {kind}: {msg}");
            try { if (_file != null) File.AppendAllText(_file, $"{now:yyyy-MM-dd'T'HH:mm:ss'Z'}\t{kind}\t{msg}\n"); } catch (IOException) { }
            bool ring = kind != "high price" && Cfg.Bell && !Muted && Live && !_first && (!_belled.TryGetValue(kind, out var at) || (now - at).TotalMinutes >= Cfg.CooldownMinutes);
            if (ring) { _belled[kind] = now; _sink.Bell(); }
        }
    }

    void Clear(string key) { lock (_gate) _active.Remove(key); }

    public void Evaluate(Feeds f, DateTime now)
    {
        LastEvaluated = now;
        // frequency: every reading since the last check (the 15 second data can dip and recover between checks)
        if (f.Freq.Data is { } fd && fd.Points.Length > 0)
        {
            var pts = fd.Points; var from = _freqChecked ?? pts[^1].MeasurementTime.AddSeconds(-1);
            var fresh = pts.Where(p => p.MeasurementTime > from).ToList();
            if (fresh.Count == 0) fresh.Add(pts[^1]);
            var bad = fresh.Where(p => p.Frequency < Cfg.FreqLowHz || p.Frequency > Cfg.FreqHighHz).OrderByDescending(p => Math.Abs(p.Frequency - 50)).FirstOrDefault();
            if (bad != null)
                Raise("freq", "frequency", $"{bad.Frequency:F3} Hz at {Ui(bad.MeasurementTime)} is outside {Cfg.FreqLowHz:F2}-{Cfg.FreqHighHz:F2} Hz", now, true);
            if (pts[^1].Frequency >= Cfg.FreqLowHz && pts[^1].Frequency <= Cfg.FreqHighHz) Clear("freq");
            _freqChecked = pts[^1].MeasurementTime;
        }
        // system warnings published recently and not seen before
        if (f.Warn.Data is { } wd)
            foreach (var w in wd.Rows.Where(w => w.PublishTime >= now.AddMinutes(-(_first ? 30 : 120))))
            {
                string id = w.PublishTime.Ticks + "|" + w.WarningType + "|" + w.WarningText;
                if (_warnSeen.Add(id))
                    Raise("warn:" + id, "SYSWARN", $"{Ui(w.PublishTime)} {w.WarningType}: {Short(w.WarningText)}", now, false);
            }
        // latest system price and net imbalance: once per half-hour
        if (f.Price.Data is { Rows.Length: > 0 } pd)
        {
            var p = pd.Rows[^1]; double price = Math.Max(p.SystemSellPrice, p.SystemBuyPrice);
            if (price >= Cfg.PriceSpikeGbpPerMwh) Raise("price", "price", $"system price £{price:F2}/MWh in half-hour {p.SettlementPeriod} is at or above £{Cfg.PriceSpikeGbpPerMwh:F0}", now, true); else Clear("price");
            if (p.NetImbalanceVolume <= Cfg.NivAtOrBelowMwh) Raise("niv", "NIV", $"net imbalance {p.NetImbalanceVolume:F0} MWh in half-hour {p.SettlementPeriod} is at or below {Cfg.NivAtOrBelowMwh:F0} (system long)", now, true); else Clear("niv");
        }
        // margin: lowest derated margin over the next six half-hours
        if (f.Margin.Data is { } md)
        {
            var next = md.Lolp.Where(l => l.StartTime >= now.AddMinutes(-30)).Take(6).ToList();
            if (next.Count > 0)
            {
                var lo = next.MinBy(l => l.DeratedMargin)!;
                if (lo.DeratedMargin <= Cfg.LowMarginMw) Raise("margin", "margin", $"derated margin {lo.DeratedMargin:N0} MW for half-hour {lo.SettlementPeriod} is at or below {Cfg.LowMarginMw:N0} MW", now, true); else Clear("margin");
            }
        }
        EvaluateHighPrice(f, now);
        _first = false;
    }

    /// <summary>Raises an alert (alerts.log, footer badge, Alerts page) and queues the beep code for each new acceptance at or above
    /// the threshold. Only in the live display: a one-shot render or an offline replay never beeps and never marks anything as seen.
    /// Acceptances older than 30 minutes (found on a first load) are listed with 0 beeps.</summary>
    void EvaluateHighPrice(Feeds f, DateTime now)
    {
        var data = f.HighPrice.Data;
        lock (_gate)
        {
            _active.Where(a => a.Value.Kind == "high price" && now - a.Value.Utc > TimeSpan.FromMinutes(10)).Select(a => a.Key).ToList().ForEach(k => _active.Remove(k));
            if (!_hpLoaded)
            {
                _hpLoaded = true;
                try { if (_hpFile != null && File.Exists(_hpFile)) foreach (var l in File.ReadLines(_hpFile)) { var p = l.Split('\t'); if (p.Length == 2 && int.TryParse(p[1], out var n)) _hpSeen[p[0]] = n; } } catch (IOException) { }
            }
        }
        if (!Live || data == null) return;
        foreach (var r in data.Rows.Where(r => Math.Abs(r.Price) >= Cfg.HighPriceThresholdGbpPerMwh).OrderBy(r => r.Time))
        {
            lock (_gate) if (_hpSeen.ContainsKey(r.Key)) continue;
            bool recent = r.Time >= now.AddMinutes(-30);
            int? code = BeepCode.Count(r.Price, Cfg.HighPriceThresholdGbpPerMwh, Cfg.HighPriceStepGbpPerMwh);
            bool sound = recent && code != null && Cfg.Bell && !Muted;
            int beeps = sound ? BeepCode.Prefix + code!.Value : 0;
            lock (_gate) _hpSeen[r.Key] = beeps;
            try { if (_hpFile != null) File.AppendAllText(_hpFile, $"{r.Key}\t{beeps}\n"); } catch (IOException) { }
            if (!recent) continue;
            f.BmuById.TryGetValue(r.Unit, out var b); string station = Names.Station(b, r.Unit);
            Raise("highprice:" + r.Key, "high price", HighPriceMessage(station, r.Offer, r.Price), now, true);
            if (sound) Beeps.Enqueue(code!.Value);
        }
    }

    public static string HighPriceMessage(string station, bool offer, double price) =>
        $"High {(offer ? "offer" : "bid")} accepted - {station} accepted at £{price:0}/MWh";

    static string Ui(DateTime utc) => SettlementTime.ToLocal(utc).ToString("HH:mm:ss");
    static string Short(string? s) { s = (s ?? "").Replace("\r", " ").Replace("\n", " "); return s.Length > 140 ? s[..140] + "..." : s; }
}
