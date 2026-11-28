using System.Globalization;
using ElexonConsole.Data;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using ElexonConsole.UI;
using ElexonConsole.UI.Screens;

namespace ElexonConsole.Gui;

/// <summary>Plays beeps for the desktop app: Console.Beep on Windows, the BEL character elsewhere or when that fails. It runs on the beep
/// queue's worker thread, never on the UI thread.</summary>
public sealed class GuiBeepSink : IBeepSink
{
    bool _works = true;
    public void Beep(int milliseconds)
    {
        if (_works && OperatingSystem.IsWindows())
        {
            try { Console.Beep(880, milliseconds); return; } catch (Exception) { _works = false; }
        }
        try { Console.Write('\a'); } catch (Exception) { }
        Thread.Sleep(milliseconds);
    }
    public void Bell() => Beep(120);
}

/// <summary>Everything the pages share: the API client, store, polling feeds, alert engine and history, plus the background scheduler.
/// The pages read feed data on the UI thread and never fetch on it.</summary>
public sealed class AppModel
{
    public IElexonApi Api { get; }
    public Store Store { get; }
    public Feeds Feeds { get; }
    public AlertEngine Alerts { get; }
    public AlertConfig Cfg { get; }
    public History History { get; }
    public OnDemand Od { get; } = new();
    /// <summary>Where the generated Insights API pages get their data: the live API through the shared client, or nothing with --offline (the smoke test also
    /// sets the offline source, so the generated pages make no requests).</summary>
    public ElexonConsole.Insights.IInsightsSource Insights { get; set; }
    public TagSaver Tags { get; }
    public int BeforeMin { get; } = 30;
    public int AfterMin { get; } = 30;
    public string DataDir => Store.Dir;
    public bool Offline { get; }
    /// <summary>Assumed number of household meters for the per-meter page (--meters, default 27,000,000).</summary>
    public double Meters { get; } = 27_000_000;
    /// <summary>Set by the window: opens a BM unit on the unit page.</summary>
    public Action<string>? OpenUnit { get; set; }
    /// <summary>The starred pages (favourites.json in the data folder), shown at the top of the Insights API list.</summary>
    public Favourites Favs { get; set; }
    /// <summary>Set by the window: opens a Mark's View page by its favourites key (<see cref="Favourites.MarksKey"/>).</summary>
    public Action<string>? OpenMarks { get; set; }
    /// <summary>Set by the window: the titles of Mark's View pages by favourites key, for the favourites list.</summary>
    public Func<string, string?>? MarksTitle { get; set; }
    CancellationTokenSource? _cts; DateTime _lastHist = DateTime.MinValue; int _tick;

    public AppModel(IReadOnlyDictionary<string, string> opt)
    {
        opt.TryGetValue("data", out var dir);
        Log.Init(Path.GetFullPath(dir ?? Store.DefaultDir()));
        Store = new Store(dir);
        var api = new ElexonApi(); Api = api;
        Insights = opt.ContainsKey("offline") ? new ElexonConsole.Insights.OfflineInsightsSource() : new ElexonConsole.Insights.LiveInsightsSource(api);
        Feeds = new Feeds(api, Store);
        Cfg = AlertConfig.Load(Store.Dir, opt);
        Alerts = new AlertEngine(Cfg, Store.Dir, new GuiBeepSink());
        History = new History(Store.Dir);
        Favs = Favourites.Load(Store.Dir);
        if (Favs.LoadProblem != null) Log.Info(Favs.LoadProblem);
        Offline = opt.ContainsKey("offline");
        if (opt.TryGetValue("meters", out var mt) && double.TryParse(mt, NumberStyles.Float, CultureInfo.InvariantCulture, out var mv) && mv > 0) Meters = mv;
        Tags = new TagSaver(api, Store) { Download = !opt.ContainsKey("no-tag-export") && !Offline };
        if (opt.TryGetValue("before", out var bf) && int.TryParse(bf, out var bm)) BeforeMin = bm;
        if (opt.TryGetValue("after", out var af) && int.TryParse(af, out var am)) AfterMin = am;
        TriadWatch.TightMarginMw = Cfg.LowMarginMw;
        SetFloor();
    }

    public void SetFloor() => Feeds.HighPriceFloor = Math.Min(100, Cfg.HighPriceThresholdGbpPerMwh);

    /// <summary>Starts the background polling (the same cadences as the console app). Offline mode polls nothing.</summary>
    public void Start()
    {
        if (Offline) return;
        _cts = new CancellationTokenSource(); var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                _ = Tags.RunDueAsync(DateTime.UtcNow, ct);
                foreach (var f in Feeds.All) if (!f.Busy && f.NextDue <= DateTime.UtcNow) _ = f.RunAsync(ct);
                try { await Task.Delay(250, ct); } catch (OperationCanceledException) { }
            }
        }, ct);
    }

    /// <summary>Tags this moment: records the tag, writes the snapshot CSVs for the window so far and queues the full export (the same as the console's t key).</summary>
    public (Tag Tag, string? Dir) TagNow(string? note)
    {
        var t = Store.AddTag(DateTime.UtcNow, note, BeforeMin, AfterMin, SettlementTime.ToLocal, SettlementTime.At);
        return (t, Tags.OnTag(t, Feeds, History));
    }

    public void Stop() { _cts?.Cancel(); Store.Flush(true); }

    /// <summary>Called about once a second on the UI thread: alert checks every two seconds, a history snapshot every minute.</summary>
    public void Tick()
    {
        if (Offline) return;
        if (_tick++ % 2 == 0) { Alerts.Live = true; Alerts.Evaluate(Feeds, DateTime.UtcNow); }
        if ((DateTime.UtcNow - _lastHist).TotalSeconds >= 60 && History.Record(Feeds, DateTime.UtcNow, Alerts.Active.Count)) _lastHist = DateTime.UtcNow;
    }

    /// <summary>One poll of every feed (for --smoke): acceptance prices last, as they need the BOALF and BOAV feeds.</summary>
    public async Task PollOnceAsync()
    {
        await Task.WhenAll(Feeds.All.Where(f => f != Feeds.Acc && f != Feeds.HighPrice).Select(f => f.RunAsync(CancellationToken.None)));
        await Feeds.Acc.RunAsync(CancellationToken.None); await Feeds.HighPrice.RunAsync(CancellationToken.None);
        Store.Flush(true);
    }

    /// <summary>One-line API status for the footer.</summary>
    public (string Text, bool Ok, bool Warn) ApiStatus()
    {
        var s = Api.Stats; var h = Feeds.Health.Data;
        bool limited = s.LastTooManyAt is { } t && DateTime.UtcNow - t < TimeSpan.FromMinutes(5);
        string txt = Offline ? "offline: replaying recorded history" : limited ? "API rate limited" : h == null ? "API not checked yet" : h.Status == 200 ? $"API healthy {h.Milliseconds} ms" : "API " + h.Text;
        return ($"{txt}  ·  {s.InLast(TimeSpan.FromMinutes(1))} requests/min, {s.TooManyRequests} rate-limited", !limited && (Offline || h?.Status == 200), limited || (h != null && h.Status != 200));
    }
}
