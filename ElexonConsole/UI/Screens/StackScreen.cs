using ElexonConsole.Elexon;
using ElexonConsole.Metrics;
using Spectre.Console;
using Spectre.Console.Rendering;
using static ElexonConsole.UI.Charts;
using static ElexonConsole.UI.Screens.Ui;

namespace ElexonConsole.UI.Screens;

public sealed record StackData(DateOnly Date, int Period, StackRow[] Offers, StackRow[] Bids, SystemPrice? Price, IReadOnlyDictionary<(string, long), Boalf[]> Links);

/// <summary>Price stack: which accepted actions set the marginal price for a half-hour. Source is the settlement
/// stack (ISPSTACK). A row with a non-zero PAR-adjusted volume is one of the actions whose prices are averaged into the
/// system price. Each row is linked to its BOALF acceptance.</summary>
public sealed class StackScreen : IScreen
{
    readonly Feeds _f; readonly OnDemand _od = new();
    DateOnly _date; int _p; bool _flip, _all; int _cursor, _offset; List<string> _units = new();

    public StackScreen(Feeds f) => _f = f;
    public string Title => "Stack";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public DateOnly Date { get => _date; set => _date = value; }
    public int Period { get => _p; set => _p = value; }

    (DateOnly, int) Current()
    {
        if (_p == 0)
        {
            var rows = _f.Price.Data?.Rows;
            var (d, cur) = SettlementTime.At(DateTime.UtcNow);
            if (_date == default) _date = d;
            _p = _date == d && rows is { Length: > 0 } ? rows[^1].SettlementPeriod : Math.Max(1, cur - 2);
        }
        if (_date == default) _date = SettlementTime.LocalDate(DateTime.UtcNow);
        return (_date, _p);
    }

    public Task PrepareAsync(CancellationToken ct) { var (d, p) = Current(); return _od.WaitAsync(Key(d, p), c => Load(d, p)); }
    static string Key(DateOnly d, int p) => $"stack:{d:yyyy-MM-dd}:{p}";

    async Task<StackData> Load(DateOnly d, int p)
    {
        var now = DateTime.UtcNow;
        var of = _f.Api.StackAsync(d, p, true, CancellationToken.None); var bd = _f.Api.StackAsync(d, p, false, CancellationToken.None);
        var pr = _f.Api.SystemPricesAsync(d, p, CancellationToken.None);
        await Task.WhenAll(of, bd, pr);
        foreach (var r in of.Result.Concat(bd.Result)) _f.Store.IsNew("ISPSTACK", r.Raw, now);
        var offers = of.Result.Select(r => r.V).ToArray(); var bids = bd.Result.Select(r => r.V).ToArray();
        // link the price-setting rows (and the next few) to BOALF: today's feed first, then the acceptance-number endpoint
        var want = offers.Concat(bids).Where(r => r.Id != null && r.AcceptanceId != null && (r.ParAdjustedVolume is { } v && v != 0)).Select(r => (r.Id!, r.AcceptanceId!.Value)).Distinct().Take(24).ToList();
        var links = new Dictionary<(string, long), Boalf[]>();
        foreach (var (u, n) in want)
        {
            var local = _f.AccRows.Where(b => b.Unit == u && b.AcceptanceNumber == n).OrderBy(b => b.TimeFrom).ToArray();
            if (local.Length > 0) { links[(u, n)] = local; continue; }
            try
            {
                var rows = await _f.Api.AcceptanceByNumberAsync(n, CancellationToken.None);
                foreach (var r in rows) _f.Store.IsNew("BOALF", r.Raw, now);
                links[(u, n)] = rows.Select(r => r.V).Where(b => b.Unit == u || b.NationalGridBmUnit == u).OrderBy(b => b.TimeFrom).ToArray();
            }
            catch (Exception e) when (e is not OperationCanceledException) { links[(u, n)] = Array.Empty<Boalf>(); }
        }
        _f.Store.Flush();
        return new StackData(d, p, offers, bids, pr.Result.Select(r => r.V).FirstOrDefault(), links);
    }

    void Step(int delta)
    {
        var (d, p) = Current(); p += delta;
        int n = SettlementTime.PeriodsInDay(d);
        if (p < 1) { d = d.AddDays(-1); p = SettlementTime.PeriodsInDay(d); } else if (p > n) { d = d.AddDays(1); p = 1; }
        _date = d; _p = p; _cursor = _offset = 0;
    }

    public void Key(ConsoleKeyInfo k)
    {
        switch (k.Key)
        {
            case ConsoleKey.LeftArrow: Step(-1); return;
            case ConsoleKey.RightArrow: Step(1); return;
            case ConsoleKey.Enter: if (_cursor < _units.Count) _f.RequestedUnit = _units[_cursor]; return;
        }
        switch (char.ToLowerInvariant(k.KeyChar))
        {
            case 'o': _flip = !_flip; _cursor = _offset = 0; return;
            case 'a': _all = !_all; _cursor = _offset = 0; return;
            case '[': Step(-48); return;
            case ']': Step(48); return;
        }
        Ui.Nav(k, ref _cursor, Math.Max(1, _units.Count), 20);
    }

    public IRenderable Render(int w, int h)
    {
        var (d, p) = Current();
        var (sd, loading, err) = _od.Get(Key(d, p), _ => Load(d, p), TimeSpan.FromMinutes(5));
        string head = $"{d:yyyy-MM-dd} half-hour {p} ({Hm(SettlementTime.PeriodStartUtc(d, p))}) ";
        if (sd == null) return Box("Price stack", "source: Elexon ISPSTACK (settlement stack), DISEBSP, BOALF", new Lines(head + (err != null ? $"[red]! {Esc(err)}[/]" : "[grey]loading...[/]")));
        var pr = sd.Price;
        bool offerSets = pr == null ? sd.Offers.Any(r => r.ParAdjustedVolume is { } v && v != 0) : pr.NetImbalanceVolume > 0;
        bool showOffers = _flip ? !offerSets : offerSets;
        var rowsAll = showOffers ? sd.Offers : sd.Bids;
        double Price(StackRow r) => r.FinalPrice ?? r.OriginalPrice ?? 0;
        var inStack = rowsAll.Where(r => (r.NivAdjustedVolume ?? 0) != 0).ToList();
        var shown = (_all ? rowsAll.ToList() : inStack);
        // offers: most expensive first; bids: cheapest first (the order in which the PAR volume is taken)
        shown = (showOffers ? shown.OrderByDescending(Price) : shown.OrderBy(Price)).ThenBy(r => r.Id).ToList();
        var par = (offerSets ? sd.Offers : sd.Bids).Where(r => (r.ParAdjustedVolume ?? 0) != 0).ToList();
        double parVol = par.Sum(r => Math.Abs(r.ParAdjustedVolume!.Value));
        double parAvg = parVol > 0 ? par.Sum(r => Price(r) * Math.Abs(r.ParAdjustedVolume!.Value)) / parVol : double.NaN;
        var L = new List<string>();
        if (pr != null)
            L.Add($"[bold]System sell price[/] {Gbp(pr.SystemSellPrice)}/MWh   [bold]system buy price[/] {Gbp(pr.SystemBuyPrice)}/MWh   [bold]net imbalance[/] {N0(pr.NetImbalanceVolume)} MWh ({(pr.NetImbalanceVolume > 0 ? "system short: the offer stack sets the price" : "system long: the bid stack sets the price")})");
        else L.Add("[grey]no system price published for this half-hour yet[/]");
        L.Add(par.Count == 0 ? "[grey]No action carries a price-setting (PAR) volume in the stack for this half-hour[/]"
            : $"[bold]Price set by {par.Count} action(s)[/] over {F(parVol, 2)} MWh (the PAR volume): volume-weighted average of their final prices is [bold yellow]{Gbp(parAvg)}[/]/MWh [grey](indicative; Elexon's published price may differ slightly by adjustments)[/]");
        L.Add($"[grey]Showing the {(showOffers ? "offer" : "bid")} stack{(_flip ? " (other side, not the price-setting one)" : "")}: {inStack.Count} actions enter the price stack, {rowsAll.Length - inStack.Count} are removed by flagging (system operator, CADL, repriced) or tagging. Offers are ranked most expensive first, bids cheapest first.[/]");
        var t = NewTable("#", "BM unit", "Name", "Accept. #", "Final price £/MWh", "Original £/MWh", "Volume MWh", "In-stack MWh", "PAR MWh", "Flags", "Accepted at", "Level MW (from > to)", "Cumulative MWh");
        _units = shown.Select(r => r.Id ?? "").ToList(); int rows = Ui.Window(_cursor, shown.Count, h - 14, ref _offset);
        double cum = 0;
        for (int i = 0; i < shown.Count; i++)
        {
            var r = shown[i]; cum += Math.Abs(r.NivAdjustedVolume ?? 0);
            if (i < _offset || i >= _offset + rows) { continue; }
            string id = r.Id ?? "-";
            bool sets = (r.ParAdjustedVolume ?? 0) != 0; bool cur = i == _cursor;
            string cell(string s) => cur ? $"[black on yellow]{Esc(s)}[/]" : sets ? $"[bold yellow]{Esc(s)}[/]" : Esc(s);
            _f.BmuById.TryGetValue(id, out var b);
            string flags = string.Join(" ", new[] { r.SoFlag == true ? "SO" : null, r.CadlFlag == true ? "CADL" : null, r.RepricedIndicator ? "repriced" : null, r.StorProviderFlag == true ? "STOR" : null }.Where(x => x != null));
            string at = "-", lv = "-";
            if (r.AcceptanceId != null && sd.Links.TryGetValue((id, r.AcceptanceId.Value), out var ls) && ls.Length > 0) { at = Hms(ls[0].AcceptanceTime); lv = $"{N0(ls[0].LevelFrom)} > {N0(ls[^1].LevelTo)}"; }
            else if (sets) at = "[grey]n/a[/]";
            t.AddRow(new Lines(cell((i + 1).ToString())), new Lines(cell((sets ? "* " : "") + id)), new Lines(cell(Trunc(b?.BmUnitName, 24))), new Lines(cell(r.AcceptanceId?.ToString() ?? "-")),
                new Lines(cell(Gbp(Price(r)))), new Lines(cell(r.OriginalPrice is { } o ? Gbp(o) : "-")), new Lines(cell(F(r.Volume, 2))), new Lines(cell(r.NivAdjustedVolume is { } nv ? F(nv, 2) : "-")),
                new Lines(cell(r.ParAdjustedVolume is { } pv && pv != 0 ? F(pv, 3) : "-")), new Lines(cell(flags)), new Lines(cell(at)), new Lines(cell(lv)), new Lines(cell(F(cum, 1))));
        }
        string sub = $"source: Elexon ISPSTACK for {head}, system price from DISEBSP, acceptances from BOALF · left/right = half-hour, [ ] = day, o = other side, a = include removed rows, Enter = open unit" + (err != null ? $" · ERROR {err}" : "");
        return Box($"Price stack: {head}", sub, new Rows(new Lines(string.Join("\n", L)), t), err != null);
    }
}
