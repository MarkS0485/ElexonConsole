using System.Collections.Concurrent;
using System.Text;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;

namespace ElexonConsole.UI.Screens;

public interface IScreen
{
    string Title { get; }
    /// <summary>True while the screen is reading typed text (search box); global keys are then suppressed.</summary>
    bool Capturing { get; }
    /// <summary>True while a drill-down is open (Esc then goes back instead of quitting).</summary>
    bool InDetail { get; }
    IRenderable Render(int w, int h);
    void Key(ConsoleKeyInfo k);
    /// <summary>Feeds that should only poll while this screen is showing.</summary>
    IEnumerable<Feed> Feeds { get; }
    /// <summary>Fetch whatever the screen needs once (used by --once / --screen).</summary>
    Task PrepareAsync(CancellationToken ct);
}

/// <summary>Stale-while-revalidate cache for data fetched only when a screen asks for it.</summary>
public sealed class OnDemand
{
    sealed class Entry { public object? Data; public string? Error; public bool Busy; public DateTime At = DateTime.MinValue; }
    readonly ConcurrentDictionary<string, Entry> _c = new();

    public (T? Data, bool Loading, string? Error) Get<T>(string key, Func<CancellationToken, Task<T>> fetch, TimeSpan? ttl = null) where T : class
    {
        var e = _c.GetOrAdd(key, _ => new Entry());
        bool due;
        lock (e) { due = !e.Busy && (e.At == DateTime.MinValue || (ttl != null && DateTime.UtcNow - e.At > ttl)); if (due) e.Busy = true; }
        if (due)
            _ = Task.Run(async () =>
            {
                try { var d = await fetch(CancellationToken.None); lock (e) { e.Data = d; e.Error = null; } }
                catch (Exception ex) { lock (e) e.Error = ex.Message.Length > 100 ? ex.Message[..100] : ex.Message; }
                finally { lock (e) { e.At = DateTime.UtcNow; e.Busy = false; } }
            });
        lock (e) return (e.Data as T, e.Busy && e.Data == null, e.Error);
    }

    /// <summary>Awaits completion of a Get (for --once).</summary>
    public async Task<T?> WaitAsync<T>(string key, Func<CancellationToken, Task<T>> fetch) where T : class
    {
        for (int i = 0; i < 1200; i++)
        {
            var (d, loading, err) = Get(key, fetch);
            if (d != null || (!loading && err != null)) return d;
            await Task.Delay(250);
        }
        return null;
    }
}

public static class Ui
{
    public static string Hms(DateTime utc) => SettlementTime.ToLocal(utc).ToString("HH:mm:ss");
    public static string Hm(DateTime utc) => SettlementTime.ToLocal(utc).ToString("HH:mm");
    public static string Trunc(string? s, int n) => s == null ? "" : s.Length <= n ? s : s[..Math.Max(0, n - 1)] + "~";

    public static Panel Box(string title, string subtitle, IRenderable body, bool error = false) =>
        new(new Rows(new Lines($"[grey]{Esc(subtitle)}[/]"), body))
        { Header = new PanelHeader($" {title} "), Expand = true, Border = BoxBorder.Rounded, BorderStyle = new Style(error ? Color.Red : Color.Blue), Padding = new Padding(1, 0) };

    public static string AsOf(Feed f) => f.Newest is { } n ? $"source: Elexon {f.Source} · latest {Hms(n)} ({Age(DateTime.UtcNow - n)} ago)" + (f.LastNewAt is { } l ? $" · new data {Hms(l)}" : "") : $"source: Elexon {f.Source}";
    public static string Age(TimeSpan t) => t.TotalSeconds < 0 ? "0s" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h{t.Minutes:00}m" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m{t.Seconds:00}s" : $"{(int)t.TotalSeconds}s";

    public static Table NewTable(params string[] cols)
    {
        var t = new Table().Border(TableBorder.Simple).Expand();
        foreach (var c in cols) t.AddColumn(new TableColumn($"[grey]{Esc(c)}[/]").NoWrap());
        return t;
    }

    public static IEnumerable<string> Wrap(string text, int width)
    {
        foreach (var para in text.Replace("\r", "").Split('\n'))
        {
            var sb = new StringBuilder();
            foreach (var word in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (sb.Length + word.Length + 1 > width && sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(word);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }
    }

    /// <summary>Moves a cursor within a list and keeps the scroll offset so the cursor stays visible.</summary>
    public static void Nav(ConsoleKeyInfo k, ref int cursor, int count, int page)
    {
        switch (k.Key)
        {
            case ConsoleKey.UpArrow: cursor--; break;
            case ConsoleKey.DownArrow: cursor++; break;
            case ConsoleKey.PageUp: cursor -= page; break;
            case ConsoleKey.PageDown: cursor += page; break;
            case ConsoleKey.Home: cursor = 0; break;
            case ConsoleKey.End: cursor = count - 1; break;
        }
        cursor = Math.Clamp(cursor, 0, Math.Max(0, count - 1));
    }

    public static int Window(int cursor, int count, int rows, ref int offset)
    {
        rows = Math.Max(1, rows);
        if (cursor < offset) offset = cursor;
        if (cursor >= offset + rows) offset = cursor - rows + 1;
        offset = Math.Clamp(offset, 0, Math.Max(0, count - rows));
        return rows;
    }
}
