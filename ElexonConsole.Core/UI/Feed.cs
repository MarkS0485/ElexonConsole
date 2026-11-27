namespace ElexonConsole.UI;

/// <summary>A background-refreshed data source for one panel. Keeps the last good data when a refresh fails.</summary>
public abstract class Feed
{
    public string Name { get; init; } = "";
    public string Source { get; init; } = "";
    public TimeSpan Every { get; init; } = TimeSpan.FromSeconds(60);
    public DateTime NextDue { get; protected set; } = DateTime.MinValue;
    public bool Busy { get; protected set; }
    public string? Error { get; protected set; }
    public DateTime? AsOf { get; protected set; }
    /// <summary>Newest record time seen (publication lag is visible against the clock).</summary>
    public DateTime? Newest { get; set; }
    /// <summary>Wall-clock time a not-previously-seen record last arrived.</summary>
    public DateTime? LastNewAt { get; set; }
    public bool HasData { get; protected set; }
    /// <summary>Wall-clock time of the last successful fetch, the last attempt, and how many attempts have failed in total.</summary>
    public DateTime? LastOkAt { get; protected set; }
    public DateTime? LastAttemptAt { get; protected set; }
    public int Failures { get; protected set; }
    public int Runs { get; protected set; }
    /// <summary>When set, the scheduler only polls this feed while the gate returns true (screen-specific feeds).</summary>
    public Func<bool>? Gate { get; set; }
    public void RefreshNow() => NextDue = DateTime.MinValue;
    public abstract Task RunAsync(CancellationToken ct);
}

public sealed class Feed<T> : Feed where T : class
{
    readonly Func<CancellationToken, Task<(T Data, DateTime? AsOf)>> _fetch;
    T? _data;
    public T? Data => _data;

    public Feed(Func<CancellationToken, Task<(T, DateTime?)>> fetch) => _fetch = fetch;

    public override async Task RunAsync(CancellationToken ct)
    {
        Busy = true; LastAttemptAt = DateTime.UtcNow; Runs++; var sw = System.Diagnostics.Stopwatch.StartNew();
        Log.Info($"feed {Source} start");
        try
        {
            var (d, asOf) = await _fetch(ct);
            Log.Info($"feed {Source} ok in {sw.ElapsedMilliseconds} ms");
            _data = d; AsOf = asOf; HasData = true; Error = null; LastOkAt = DateTime.UtcNow;
            NextDue = DateTime.UtcNow + Every;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            Failures++;
            Error = e.Message.Length > 80 ? e.Message[..80] : e.Message;
            Log.Info($"feed {Source} FAILED in {sw.ElapsedMilliseconds} ms: {e.Message}");
            NextDue = DateTime.UtcNow + (Every < TimeSpan.FromSeconds(15) ? Every : TimeSpan.FromSeconds(15));
        }
        finally { Busy = false; }
    }
}
