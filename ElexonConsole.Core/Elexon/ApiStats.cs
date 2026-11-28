namespace ElexonConsole.Elexon;

/// <summary>Counts of the HTTP requests this process has made to Elexon, for the health screen. Nothing leaves the machine.</summary>
public sealed class ApiStats
{
    readonly object _gate = new();
    readonly Queue<DateTime> _recent = new();
    public long Total { get; private set; }
    public long TooManyRequests { get; private set; }
    public long ServerErrors { get; private set; }
    public long Failures { get; private set; }
    public int? LastStatus { get; private set; }
    public DateTime? LastAt { get; private set; }
    public DateTime? LastTooManyAt { get; private set; }
    public TimeSpan? LastRetryAfter { get; private set; }

    public void Record(int? status, TimeSpan? retryAfter = null)
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow; Total++; LastAt = now; LastStatus = status; _recent.Enqueue(now);
            if (status == 429) { TooManyRequests++; LastTooManyAt = now; LastRetryAfter = retryAfter; }
            else if (status is >= 500) ServerErrors++;
            else if (status == null) Failures++;
        }
    }

    /// <summary>Requests made in the last <paramref name="window"/>.</summary>
    public int InLast(TimeSpan window)
    {
        lock (_gate)
        {
            var cut = DateTime.UtcNow - TimeSpan.FromMinutes(10);
            while (_recent.Count > 0 && _recent.Peek() < cut) _recent.Dequeue();
            var from = DateTime.UtcNow - window; return _recent.Count(t => t >= from);
        }
    }
}

/// <summary>One HTTP response exactly as received: the full URL, status (null when the request never got an answer), content type, body text and when it arrived.</summary>
public sealed record RawResponse(string Url, int? Status, string? Reason, string? ContentType, string Body, DateTime FetchedUtc, string? Error);

/// <summary>Result of one call to the Elexon /health endpoint (no retries).</summary>
public sealed record HealthResult(int? Status, long Milliseconds, string? Error, DateTime CheckedUtc)
{
    public string Text => Status switch { 200 => "healthy", 429 => "rate limited (too many requests)", 503 => "unhealthy or degraded", null => "unreachable", var s => $"HTTP {s}" };
}
