using ElexonConsole.Data;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using ElexonConsole.UI.Screens;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;

namespace ElexonConsole.UI;

public sealed record DashboardOptions(int BeforeMin, int AfterMin);

/// <summary>Screen host: tab bar, key routing, tagging, polling scheduler and the one-shot renderer.</summary>
public sealed class Host
{
    readonly Feeds _feeds; readonly Store _store; readonly DashboardOptions _opt;
    readonly List<IScreen> _screens; readonly List<Feed> _all;
    int _cur;
    string? _tagBuf; string _tagMsg = "";

    public Host(IElexonApi api, Store store, Feeds feeds, DashboardOptions opt, double meters = 27_000_000)
    {
        _feeds = feeds; _store = store; _opt = opt;
        _screens = new List<IScreen>
        {
            new DashboardScreen(feeds), new AssetsScreen(feeds), new MarketsScreen(feeds),
            new SettlementScreen(feeds), new GridScreen(feeds), new NoticesScreen(feeds), new GaugesScreen(feeds), new EconomicsScreen(feeds, meters), new GlossaryScreen(),
        };
        _all = feeds.All.ToList();
        for (int i = 0; i < _screens.Count; i++)
        {
            int idx = i;
            foreach (var f in _screens[i].Feeds) { f.Gate = () => _cur == idx; _all.Add(f); }
        }
    }

    public int ScreenCount => _screens.Count;
    public AssetsScreen Assets => (AssetsScreen)_screens[1];
    public SettlementScreen Settlement => (SettlementScreen)_screens[3];

    // ---- chrome ---------------------------------------------------------------------------------------------
    IRenderable Header()
    {
        var now = DateTime.UtcNow; var (d, p) = SettlementTime.At(now);
        var start = SettlementTime.PeriodStartUtc(d, p);
        var due = _all.Where(f => !f.Busy && (f.Gate?.Invoke() ?? true)).Select(f => (f, f.NextDue)).OrderBy(x => x.NextDue).FirstOrDefault();
        string next = due.f == null ? "fetching..." : $"next fetch {Math.Max(0, (int)(due.NextDue - now).TotalSeconds)}s ({Esc(due.f.Source)})";
        string Key(int i) => i == _screens.Count - 1 ? "?" : (i + 1).ToString();
        var tabs = string.Join(" ", _screens.Select((s, i) => i == _cur ? $"[bold white on #012169] {Key(i)} {s.Title} [/]" : $"[grey][[{Key(i)}]] {s.Title}[/]"));
        return new Panel(new Lines(
            $"[bold white on #012169] ELEXON CONSOLE [/]  UK [bold]{SettlementTime.ToLocal(now):HH:mm:ss}[/] {SettlementTime.ZoneAbbrev(now)}   " +
            $"settlement [bold]{d:yyyy-MM-dd}[/] period [bold]{p}[/]/{SettlementTime.PeriodsInDay(d)} ({Hm(start)}-{Hm(start.AddMinutes(30))})   [grey]{next}[/]\n{tabs}"))
        { Border = BoxBorder.Rounded, BorderStyle = new Style(Color.Blue), Expand = true };
    }

    static string Hm(DateTime utc) => SettlementTime.ToLocal(utc).ToString("HH:mm");

    IRenderable Footer()
    {
        var dots = string.Join(" ", _all.Where(f => f.HasData || f.Error != null || f.Busy || (f.Gate == null)).Select(f =>
        {
            string c = f.Error != null ? "red" : f.Busy ? "cyan" : f.HasData ? "green" : "grey";
            return $"[{c}]●[/][grey]{Esc(f.Name)}[/]";
        }));
        var tags = _store.Tags;
        string last = tags.Count == 0 ? "" : $"  last tag #{tags[^1].N} {tags[^1].LocalTime[11..16]}{(tags[^1].Note is { } n ? " " + Esc(n.Length > 40 ? n[..40] : n) : "")}";
        string line = _tagBuf != null
            ? $"[bold yellow]TAG note (Enter = save, Esc = cancel):[/] {Esc(_tagBuf)}[blink]_[/]"
            : $"[grey]q quit  r refresh  t tag  1-{_screens.Count - 1} screens  ? glossary[/]  tags: [bold]{tags.Count}[/]{last}  {_tagMsg}";
        return new Lines($"{dots}\n{line}\n");
    }

    /// <summary>Smallest console the layouts are designed for; below it a plain message is shown instead.</summary>
    public const int MinW = 200, MinH = 50;

    static IRenderable TooSmall(int w, int h) => new Align(new Lines(
        "[bold]Enlarge the window to at least " + MinW + "x" + MinH + " cells[/] [grey](recommended 240x65)[/]" + (char)10 +
        "[grey]currently " + w + "x" + h + "[/]" + (char)10 + (char)10 + "[grey]Press F11 or Alt+Enter for full screen. q quits.[/]"), HorizontalAlignment.Center, VerticalAlignment.Middle);

    public IRenderable Build(int w, int h, int screen)
    {
        if (w < MinW || h < MinH) return new Layout("root", TooSmall(w, h));
        var root = new Layout("root");
        root.SplitRows(new Layout("header", Header()).Size(4),
            new Layout("body", _screens[screen].Render(w, Math.Max(10, h - 4 - 3))),
            new Layout("footer", Footer()).Size(3));
        return root;
    }

    // ---- live -------------------------------------------------------------------------------------------------
    static (int W, int H) Size()
    {
        try { return (Console.WindowWidth, Console.WindowHeight); } catch (Exception) { return (120, 30); }
    }

    static void RestoreCursor() { try { Console.Write("\u001b[?25h"); } catch (Exception) { } }

    CancellationTokenSource? _cts;
    /// <summary>Diagnostic: characters injected as key presses, one per second ('E' = Esc, '~' = Enter). See --keys.</summary>
    public string? InjectKeys { get; set; }
    int _injected; DateTime _nextInject = DateTime.UtcNow.AddSeconds(4);
    void Quit(string why) { Log.Info("quit: " + why); _cts?.Cancel(); }

    public async Task RunLiveAsync()
    {
        using var cts = new CancellationTokenSource();
        _cts = cts;
        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; Log.Info("Ctrl+C: quitting"); cts.Cancel(); };
        Console.CancelKeyPress += onCancel;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RestoreCursor();
        // All fetching runs on background tasks; nothing on this path ever waits on the network.
        var sched = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                foreach (var f in _all)
                    if (!f.Busy && f.NextDue <= DateTime.UtcNow && (f.Gate?.Invoke() ?? true)) _ = f.RunAsync(cts.Token);
                try { await Task.Delay(250, cts.Token); } catch (OperationCanceledException) { }
            }
        });
        bool firstFrame = true;
        try
        {
            while (!cts.IsCancellationRequested)
            {
                var (w0, h0) = Size();
                Log.Info($"live display starting at {w0}x{h0}");
                await AnsiConsole.Live(Build(w0, h0, _cur)).AutoClear(false).Overflow(VerticalOverflow.Crop)
                    .StartAsync(async ctx =>
                    {
                        int tick = 0, changed = 0;
                        while (!cts.IsCancellationRequested)
                        {
                            while (Console.KeyAvailable) HandleKey(Console.ReadKey(true));   // polled, never blocking
                            if (InjectKeys != null && _injected < InjectKeys.Length && DateTime.UtcNow >= _nextInject)
                            {
                                char ic = InjectKeys[_injected++]; _nextInject = DateTime.UtcNow.AddSeconds(1.5);
                                HandleKey(ic == 'E' ? new ConsoleKeyInfo('\u001b', ConsoleKey.Escape, false, false, false)
                                        : ic == '~' ? new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false)
                                        : new ConsoleKeyInfo(ic, ConsoleKey.NoName, false, false, false));
                            }
                            var (w, h) = Size();
                            if ((w, h) != (w0, h0)) { if (++changed >= 4) { Log.Info($"size change {w0}x{h0} -> {w}x{h}"); return; } }
                            else changed = 0;
                            if (tick++ % 5 == 0 || firstFrame)
                            {
                                ctx.UpdateTarget(Build(w0, h0, _cur));
                                ctx.Refresh();
                                if (firstFrame) { firstFrame = false; Log.Info("first frame drawn"); }
                            }
                            try { await Task.Delay(50, cts.Token); } catch (OperationCanceledException) { }
                        }
                    });
                if (!cts.IsCancellationRequested) { try { Console.Clear(); } catch (IOException) { } }
            }
        }
        finally
        {
            cts.Cancel(); await sched;
            Console.CancelKeyPress -= onCancel;
            RestoreCursor(); _store.Flush(true);
            Log.Info("exited cleanly");
        }
    }

    bool HandleKey(ConsoleKeyInfo k)
    {
        Log.Info($"key {k.Key} '{(char.IsControl(k.KeyChar) ? '.' : k.KeyChar)}' screen {_cur + 1}");
        if (k.Key == ConsoleKey.C && (k.Modifiers & ConsoleModifiers.Control) != 0) { Quit("Ctrl+C key"); return true; }
        if (_tagBuf != null)
        {
            if (k.Key == ConsoleKey.Enter)
            {
                var t = _store.AddTag(DateTime.UtcNow, _tagBuf, _opt.BeforeMin, _opt.AfterMin, SettlementTime.ToLocal, SettlementTime.At);
                _tagMsg = $"[green]tagged #{t.N}[/]"; _tagBuf = null; Log.Info($"tag {t.N} saved");
            }
            else if (k.Key == ConsoleKey.Escape) { _tagBuf = null; _tagMsg = ""; }
            else if (k.Key == ConsoleKey.Backspace && _tagBuf.Length > 0) _tagBuf = _tagBuf[..^1];
            else if (!char.IsControl(k.KeyChar) && _tagBuf.Length < 120) _tagBuf += k.KeyChar;
            return false;
        }
        var scr = _screens[_cur];
        if (scr.Capturing) { scr.Key(k); return false; }
        if (k.Key == ConsoleKey.Escape && !scr.InDetail) { Quit("Esc"); return true; }
        if (k.Key != ConsoleKey.Escape)
        {
            char c = char.ToLowerInvariant(k.KeyChar);
            if (c == '?') { _cur = _screens.Count - 1; Log.Info("screen -> glossary"); return false; }
            if (c >= '1' && c < '1' + _screens.Count - 1) { _cur = c - '1'; Log.Info($"screen -> {_cur + 1} {_screens[_cur].Title}"); return false; }
            switch (c)
            {
                case 'q': Quit("q"); return true;
                case 'r': foreach (var f in _all) f.RefreshNow(); _tagMsg = "[grey]refreshing[/]"; return false;
                case 't': _tagBuf = ""; return false;
            }
        }
        scr.Key(k);
        return false;
    }

    // ---- one-shot ---------------------------------------------------------------------------------------------
    public async Task<int> RunOnceAsync(int screen, int width = 240, int height = 65)
    {
        if (Console.IsOutputRedirected) { AnsiConsole.Profile.Width = width; AnsiConsole.Profile.Height = height; }
        _cur = screen;
        var gated = _all.Where(f => f.Gate != null && f.Gate()).ToList();
        await Task.WhenAll(_feeds.All.Where(f => f != _feeds.Acc).Concat(gated).Select(f => f.RunAsync(CancellationToken.None)));
        await _feeds.Acc.RunAsync(CancellationToken.None);
        await _screens[screen].PrepareAsync(CancellationToken.None);
        _store.Flush(true);
        AnsiConsole.Write(Build(AnsiConsole.Profile.Width, AnsiConsole.Profile.Height, screen));
        int bad = 0;
        foreach (var f in _feeds.All.Concat(gated))
        {
            AnsiConsole.MarkupLine(f.Error == null ? $"[green]OK[/]   {Esc(f.Name)} ({Esc(f.Source)}) newest {(f.Newest is { } n ? Esc(n.ToString("u")) : "-")}"
                                                    : $"[red]FAIL[/] {Esc(f.Name)} ({Esc(f.Source)}): {Esc(f.Error)}");
            if (f.Error != null) bad++;
        }
        return bad == 0 ? 0 : 1;
    }
}
