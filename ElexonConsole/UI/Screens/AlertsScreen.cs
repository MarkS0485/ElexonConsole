using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

/// <summary>Alerts: thresholds in force, alerts active now and the log of everything raised this session.</summary>
public sealed class AlertsScreen : IScreen
{
    readonly AlertEngine _e; int _offset;
    public AlertsScreen(AlertEngine e) => _e = e;
    public string Title => "Alerts";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    public void Key(ConsoleKeyInfo k)
    {
        switch (char.ToLowerInvariant(k.KeyChar))
        {
            case 'm': _e.Muted = !_e.Muted; return;
            case 'x': _e.ClearLog(); _offset = 0; return;
        }
        if (k.Key == ConsoleKey.UpArrow) _offset = Math.Max(0, _offset - 1);
        else if (k.Key == ConsoleKey.DownArrow) _offset++;
        else if (k.Key == ConsoleKey.PageUp) _offset = Math.Max(0, _offset - 20);
        else if (k.Key == ConsoleKey.PageDown) _offset += 20;
        else if (k.Key == ConsoleKey.Home) _offset = 0;
    }

    public IRenderable Render(int w, int h)
    {
        var c = _e.Cfg;
        var cfg = NewTable("Alert", "Fires when", "Setting");
        cfg.AddRow("Frequency", "any reading outside the band", $"{c.FreqLowHz:F2} to {c.FreqHighHz:F2} Hz");
        cfg.AddRow("System warning", "a new SYSWARN is published", "any");
        cfg.AddRow("Price spike", "the higher of system sell and buy price is at or above", $"{Gbp(c.PriceSpikeGbpPerMwh, 0)}/MWh");
        cfg.AddRow("Negative NIV", "net imbalance volume is at or below", $"{N0(c.NivAtOrBelowMwh)} MWh");
        cfg.AddRow("Low margin", "lowest derated margin in the next six half-hours is at or below", $"{N0(c.LowMarginMw)} MW");
        cfg.AddRow("Bell", $"sounds on a new alert, at most once per kind every {c.CooldownMinutes} min", c.Bell ? (_e.Muted ? "[yellow]muted (m)[/]" : "[green]on[/]") : "off (--no-bell)");
        var act = _e.Active;
        var A = new List<string> { $"[bold underline]Active now[/] [grey]({act.Count}){(_e.LastEvaluated is { } le ? ", checked " + Hms(le) : ", not checked yet")}[/]" };
        if (act.Count == 0) A.Add("  [green]none[/]");
        foreach (var a in act) A.Add($"  [bold red]{Esc(a.Kind)}[/] since {Hms(a.Utc)}  {Esc(a.Message)}");
        var log = _e.Events;
        int room = Math.Max(5, h - 28);
        _offset = Math.Clamp(_offset, 0, Math.Max(0, log.Count - room));
        var L = new List<string> { $"[bold underline]Log this session[/] [grey]({log.Count} events, newest first; also in alerts.log and ElexonConsole.log in the data folder){(log.Count > room ? $"; lines {_offset + 1}-{Math.Min(log.Count, _offset + room)}" : "")}[/]" };
        if (log.Count == 0) L.Add("  [grey]nothing raised yet[/]");
        foreach (var a in log.Skip(_offset).Take(room)) L.Add($"  {Hms(a.Utc)}  [bold]{Esc(a.Kind),-10}[/] {Esc(a.Message)}");
        string sub = "thresholds: --alert-freq-low, --alert-freq-high, --alert-price, --alert-niv, --alert-margin, --alert-cooldown, --no-bell, or alerts.json in the data folder · m mute bell, x clear log, arrows scroll";
        return Box("Alerts", sub, new Rows(cfg, new Lines(string.Join("\n", A)), new Lines(string.Join("\n", L))));
    }
}
