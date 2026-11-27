using System.Collections.Concurrent;

namespace ElexonConsole.UI.Screens;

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

    /// <summary>Keys whose last load failed, with the error (for the desktop smoke test).</summary>
    public IEnumerable<(string Key, string Error)> Errors() => _c.Where(kv => kv.Value.Error != null).Select(kv => (kv.Key, kv.Value.Error!)).ToList();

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
