using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

/// <summary>Health: Elexon API status (health endpoint), this process's request counts and rate-limit hits, and the age of
/// the last successful fetch for every feed (one feed per endpoint group).</summary>
public sealed class HealthScreen : IScreen
{
    readonly Feeds _f; readonly Func<IEnumerable<Feed>> _all;
    public HealthScreen(Feeds f, Func<IEnumerable<Feed>> all) { _f = f; _all = all; }
    public string Title => "Health";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public void Key(ConsoleKeyInfo k) { }
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>One-line status for the footer.</summary>
    public static string Summary(Feeds f)
    {
        var s = f.Api.Stats; var h = f.Health.Data;
        bool limited = s.LastTooManyAt is { } t && DateTime.UtcNow - t < TimeSpan.FromMinutes(5);
        string col = limited ? "yellow" : h == null ? "grey" : h.Status == 200 ? "green" : "red";
        string txt = limited ? "API rate limited" : h == null ? "API ?" : h.Status == 200 ? $"API ok {h.Milliseconds} ms" : "API " + h.Text;
        return $"[{col}]●[/][grey]{Esc(txt)} {s.InLast(TimeSpan.FromMinutes(1))}/min[/]";
    }

    public IRenderable Render(int w, int h)
    {
        var s = _f.Api.Stats; var hh = _f.Health.Data; var now = DateTime.UtcNow;
        var L = new List<string> { "[bold underline]Elexon API[/]" };
        if (hh == null) L.Add("  health endpoint: [grey]not checked yet[/]");
        else
        {
            string col = hh.Status == 200 ? "green" : hh.Status == 429 ? "yellow" : "red";
            L.Add($"  health endpoint: [bold {col}]{Esc(hh.Text)}[/] (HTTP {(hh.Status?.ToString() ?? "none")}, {hh.Milliseconds} ms), checked {Age(now - hh.CheckedUtc)} ago{(hh.Error != null ? " · " + Esc(hh.Error) : "")}");
        }
        L.Add($"  this session: {s.Total} requests, {s.InLast(TimeSpan.FromMinutes(1))} in the last minute, {s.InLast(TimeSpan.FromMinutes(10))} in the last 10 minutes");
        L.Add($"  rate-limit responses (429): [bold]{s.TooManyRequests}[/]{(s.LastTooManyAt is { } t ? $", last {Age(now - t)} ago{(s.LastRetryAfter is { } ra ? $", server asked for {ra.TotalSeconds:0} s" : "")}" : "")}   server errors (5xx): {s.ServerErrors}   connection failures: {s.Failures}   last status: {(s.LastStatus?.ToString() ?? "-")}{(s.LastAt is { } la ? $" {Age(now - la)} ago" : "")}");
        L.Add("  [grey]Requests are retried with exponential backoff on 429 and 5xx. The health check is a single request a minute and is never retried.[/]");
        var feeds = _all().ToList();
        var t2 = NewTable("Data", "Endpoint", "Polls every", "Last success", "Last attempt", "Newest data", "Failures", "Status");
        foreach (var f in feeds.OrderBy(x => x.Name))
        {
            bool stale = f.LastOkAt is { } ok ? now - ok > f.Every * 3 + TimeSpan.FromSeconds(30) : false;
            string status = f.Busy ? "[cyan]fetching[/]" : f.Error != null ? $"[red]{Esc(Trunc(f.Error, 50))}[/]" : f.Gate != null && !f.Gate() ? "[grey]idle (screen not open)[/]" : f.LastOkAt == null ? "[grey]waiting[/]" : stale ? "[yellow]stale[/]" : "[green]ok[/]";
            t2.AddRow(Esc(f.Name), Esc(Trunc(f.Source, 36)), Age(f.Every), f.LastOkAt is { } o ? Age(now - o) + " ago" : "-", f.LastAttemptAt is { } a ? Age(now - a) + " ago" : "-",
                f.Newest is { } n ? Hms(n) + $" ({Age(now - n)} ago)" : "-", $"{f.Failures}/{f.Runs}", status);
        }
        string sub = "source: Elexon /health and this program's own request log · feeds that belong to a screen poll only while that screen is open · on-demand fetches (unit detail, price stack) are not listed";
        return Box("Health and rate limits", sub, new Rows(new Lines(string.Join("\n", L)), new Lines(""), t2), hh != null && hh.Status != 200);
    }
}
