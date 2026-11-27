using System.Text.RegularExpressions;
using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record RemitData(Remit[] Messages, int Listed);

/// <summary>Screen 6: SYSWARN history for today, REMIT unavailability messages, margin / LOLPDRM, in full.</summary>
public sealed class NoticesScreen : IScreen
{
    readonly Feeds _f; int _offset;
    public Feed<RemitData> RemitFeed { get; }

    public NoticesScreen(Feeds f)
    {
        _f = f; Feed<RemitData> self = null!;
        self = RemitFeed = new Feed<RemitData>(async ct =>
        {
            var now = DateTime.UtcNow;
            var list = await f.Api.RemitListAsync(now.AddHours(-24), now.AddMinutes(1), ct);
            var ids = list.Select(r => r.V).OrderByDescending(r => r.PublishTime).Take(40).Select(r => r.Id).ToList();
            var msgs = ids.Count == 0 ? new List<Rec<Remit>>() : (await f.Api.RemitMessagesAsync(ids, ct)).ToList();
            int added = 0;
            foreach (var m in msgs) if (f.Store.IsNew("REMIT", m.Raw, now)) added++;
            f.Store.Flush();
            var v = msgs.Select(m => m.V).OrderByDescending(m => m.PublishTime).ToArray();
            if (added > 0) self.LastNewAt = now;
            self.Newest = v.Length == 0 ? null : v[0].PublishTime;
            return (new RemitData(v, list.Count), self.Newest);
        }) { Name = "Outages", Source = "REMIT", Every = TimeSpan.FromSeconds(300) };
    }

    public string Title => "Notices";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => new Feed[] { RemitFeed };
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;
    public void Key(ConsoleKeyInfo k)
    {
        int c = _offset; Ui.Nav(k, ref c, 100000, 20);
        if (k.Key == ConsoleKey.UpArrow) _offset = Math.Max(0, _offset - 1);
        else if (k.Key == ConsoleKey.DownArrow) _offset++;
        else if (k.Key == ConsoleKey.PageUp) _offset = Math.Max(0, _offset - 20);
        else if (k.Key == ConsoleKey.PageDown) _offset += 20;
        else if (k.Key == ConsoleKey.Home) _offset = 0;
    }

    static readonly Regex Ws = new(@"(\\r|\\n)+", RegexOptions.Compiled);

    public IRenderable Render(int w, int h)
    {
        int tw = Math.Max(40, w - 10); var L = new List<string>();
        var today = SettlementTime.LocalDate(DateTime.UtcNow);
        var wf = _f.Warn; var mf = _f.Margin;
        L.Add($"[bold underline]System warnings[/] [grey]({Esc(AsOf(wf))}){(wf.Error != null ? " ERROR " + Esc(wf.Error) : "")}[/]");
        var ws = (wf.Data?.Rows ?? Array.Empty<SysWarn>()).Where(x => SettlementTime.LocalDate(x.PublishTime) == today).ToList();
        if (ws.Count == 0) L.Add("  [green]none published today[/]");
        foreach (var x in ws)
        {
            string text = Ws.Replace(x.WarningText ?? "", "\n");
            bool red = Derived.AlertWords.Any(k => ((x.WarningType ?? "") + text).Contains(k, StringComparison.OrdinalIgnoreCase)) && !text.Contains("CANCELL", StringComparison.OrdinalIgnoreCase);
            string col = red ? "red" : "yellow";
            L.Add($"  [bold {col}]{Hms(x.PublishTime)}  {Esc(x.WarningType)}[/]");
            foreach (var l in Wrap(text, tw)) L.Add("    " + Esc(l));
        }
        L.Add("");
        var rf = RemitFeed;
        L.Add($"[bold underline]Outage and unavailability messages[/] [grey]({Esc(AsOf(rf))}; newest {(rf.Data?.Messages.Length ?? 0)} of {rf.Data?.Listed ?? 0} published in 24 h){(rf.Error != null ? " ERROR " + Esc(rf.Error) : "")}[/]");
        if (rf.Data == null) L.Add("  [grey]loading...[/]");
        else foreach (var m in rf.Data.Messages)
        {
            L.Add($"  [bold]{Hms(m.PublishTime)}[/] {Esc(m.MessageHeading)}  [grey]rev {m.RevisionNumber}, {Esc(m.EventStatus)}[/]");
            L.Add($"    {Esc(m.AssetId)} {Esc(m.AffectedUnit)} [grey]{Esc(m.FuelType)}[/]  normal {N0(m.NormalCapacity ?? 0)} MW  available {N0(m.AvailableCapacity ?? 0)} MW  unavailable {N0(m.UnavailableCapacity ?? 0)} MW");
            L.Add($"    {Esc(m.EventType)} ({Esc(m.UnavailabilityType)})  {(m.EventStartTime is { } a ? SettlementTime.ToLocal(a).ToString("ddd dd MMM HH:mm") : "-")} to {(m.EventEndTime is { } b ? SettlementTime.ToLocal(b).ToString("ddd dd MMM HH:mm") : "-")}  cause: {Esc(m.Cause)}");
            if (!string.IsNullOrWhiteSpace(m.RelatedInformation)) foreach (var l in Wrap(m.RelatedInformation, tw - 4)) L.Add("      [grey]" + Esc(l) + "[/]");
        }
        L.Add("");
        L.Add($"[bold underline]Spare capacity and loss-of-load probability[/] [grey]({Esc(AsOf(mf))}){(mf.Error != null ? " ERROR " + Esc(mf.Error) : "")}[/]");
        if (mf.Data == null) L.Add("  [grey]loading...[/]");
        else
        {
            foreach (var x in mf.Data.Lolp)
                L.Add($"  half-hour {x.SettlementPeriod,-3} {Hm(x.StartTime)}  spare capacity {N0(x.DeratedMargin),7} MW   probability {F(x.LossOfLoadProbability, 4)}   forecast {x.ForecastHorizon} h ahead   published {Hms(x.PublishTime)}");
            L.Add("[bold underline]Daily margin forecast[/]");
            foreach (var x in mf.Data.Daily) L.Add($"  {x.ForecastDate:ddd dd MMM yyyy}  margin {N0(x.Margin)} MW");
        }
        int room = Math.Max(5, h - 5);
        _offset = Math.Clamp(_offset, 0, Math.Max(0, L.Count - room));
        var shown = L.Skip(_offset).Take(room);
        return Box("Notices", $"system warnings, outage messages, spare capacity · lines {_offset + 1}-{Math.Min(L.Count, _offset + room)} of {L.Count} · arrows / PgUp / PgDn scroll", new Lines(string.Join("\n", shown)));
    }
}

/// <summary>Screen 5: Elexon's own reference structure: fuel types, interconnectors, GSP groups, lead parties, BMU types.</summary>
public sealed class GridScreen : IScreen
{
    readonly Feeds _f; readonly OnDemand _od = new();
    public GridScreen(Feeds f) => _f = f;
    public string Title => "Reference";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public void Key(ConsoleKeyInfo k) { }
    public Task PrepareAsync(CancellationToken ct) => _od.WaitAsync("ic", c => _f.Api.InterconnectorsAsync(c));

    static string Prefix(string id) { var m = Regex.Match(id, @"^[^_]{0,2}_+"); return m.Success ? m.Value : "(none)"; }

    public IRenderable Render(int w, int h)
    {
        var bm = _f.RefBmus;
        if (bm.Count == 0) return Box("Elexon reference data", "reference/bmunits/all", new Lines("[grey]loading BM unit reference...[/]"));
        var (ic, _, icErr) = _od.Get("ic", c => _f.Api.InterconnectorsAsync(c), TimeSpan.FromHours(12));
        int rows = Math.Max(6, h - 12);
        string N(double? x) => x is null ? "-" : N0(x.Value);
        var fuel = NewTable("Fuel type", "Units", "Generation MW", "Demand MW");
        foreach (var g in bm.GroupBy(b => b.FuelType ?? "(none)").OrderByDescending(g => g.Count()).Take(rows))
            fuel.AddRow(Esc(g.Key), g.Count().ToString(), N0(g.Sum(b => b.GenerationCapacity ?? 0)), N0(g.Sum(b => Math.Abs(b.DemandCapacity ?? 0))));
        var types = NewTable("Unit type code", "Units");
        foreach (var g in bm.GroupBy(b => b.BmUnitType ?? "(none)").OrderByDescending(g => g.Count())) types.AddRow(Esc(g.Key), g.Count().ToString());
        var pre = NewTable("Unit id prefix", "Units");
        foreach (var g in bm.Where(b => b.ElexonBmUnit != null).GroupBy(b => Prefix(b.ElexonBmUnit!)).OrderByDescending(g => g.Count()).Take(10)) pre.AddRow(Esc(g.Key), g.Count().ToString());
        var ict = NewTable("Interconnector id", "Name", "Bidding zone");
        foreach (var x in ic ?? Array.Empty<Interconnector>()) ict.AddRow(Esc(x.InterconnectorId), Esc(x.InterconnectorName), Esc(x.InterconnectorBiddingZone));
        var icb = NewTable("Interconnector id on unit", "Number of units", "Unit ids", "Generation MW");
        foreach (var g in bm.Where(b => b.InterconnectorId != null).GroupBy(b => b.InterconnectorId!).OrderBy(g => g.Key))
            icb.AddRow(Esc(g.Key), g.Count().ToString(), Esc(Trunc(string.Join(" ", g.Select(b => b.ElexonBmUnit)), 40)), N0(g.Sum(b => b.GenerationCapacity ?? 0)));
        var gsp = NewTable("Supply-point group", "Name", "Units", "Generation MW");
        foreach (var g in bm.Where(b => b.GspGroupId != null).GroupBy(b => (b.GspGroupId, b.GspGroupName)).OrderBy(g => g.Key.GspGroupId))
            gsp.AddRow(Esc(g.Key.GspGroupId), Esc(g.Key.GspGroupName), g.Count().ToString(), N0(g.Sum(b => b.GenerationCapacity ?? 0)));
        var lp = NewTable("Owner (lead party)", "Units", "Generation MW");
        foreach (var g in bm.Where(b => b.LeadPartyName != null).GroupBy(b => b.LeadPartyName!).OrderByDescending(g => g.Count()).Take(rows + 6))
            lp.AddRow(Esc(Trunc(g.Key, 34)), g.Count().ToString(), N0(g.Sum(b => b.GenerationCapacity ?? 0)));
        string cap(string s) => $"[bold]{s}[/]";
        var left = new Rows(new Lines(cap("Fuel types")), fuel, new Lines(cap("Unit type codes as published")), types, new Lines(cap("Unit id prefixes")), pre);
        var mid = new Rows(new Lines(cap("Interconnectors (reference/interconnectors/all)" + (icErr != null ? " ERROR " + icErr : ""))), ict, new Lines(cap("Units that carry an interconnector id")), icb, new Lines(cap("Supply-point (GSP) groups")), gsp);
        var right = new Rows(new Lines(cap("Owners (lead parties) by number of units")), lp);
        IRenderable body;
        if (w >= 170) { var g = new Grid().AddColumn().AddColumn().AddColumn(); g.AddRow(left, mid, right); body = g; }
        else body = new Rows(left, mid, right);
        return Box("Elexon reference data", $"reference/bmunits/all ({bm.Count} BM units), reference/interconnectors/all · counts and capacities are sums of the published fields; no definitions are shown for BMU type codes because the Elexon spec carries none", body);
    }
}
