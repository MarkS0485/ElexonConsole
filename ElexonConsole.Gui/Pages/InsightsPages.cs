using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ElexonConsole.Data;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Insights;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

/// <summary>The "Insights API" group: a searchable list of every operation in the catalog, grouped by spec tag, and the generic page of the selected one.
/// Pages are built when first opened and kept, so going back to one shows its last result without a new request.</summary>
public sealed class InsightsBrowser
{
    readonly AppModel _m; readonly ContentControl _host = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly StackPanel _list = new() { Spacing = 0 }; readonly TextBox _search = new() { Watermark = "search code, path or summary" }; readonly TextBlock _count = W.T("", Ty.Caption, Pal.Muted);
    readonly Dictionary<string, InsightsPage> _pages = new(); readonly List<(string Tag, TextBlock Head, List<(CatalogOperation Op, Border Row)> Rows)> _groups = new();
    // ---- favourites (starred Insights and Mark's View pages, favourites.json) and the API changes page, above the tag groups ----
    readonly TextBlock _favHead = Head("FAVOURITES"), _changesHead = Head("API CHANGES"); readonly StackPanel _favList = new() { Spacing = 0 };
    readonly TextBlock _favEmpty = W.Note("Star a page with " + InsightsPage.StarOff + " to keep it here (Mark's View pages too)."); readonly Border _changesRow;
    readonly List<(string Key, CatalogOperation? Op, string Text, Border Row)> _favRows = new();
    ApiChangesPage? _changes; bool _onChanges;
    public Control View { get; }
    public InsightsPage? Current { get; private set; }
    /// <summary>Whether the "API changes" page is showing rather than an operation's page.</summary>
    public bool ShowingChanges => _onChanges;
    public ApiChangesPage Changes => _changes ??= new ApiChangesPage(op => Open(op));
    /// <summary>Favourites listed (those whose page exists).</summary>
    public int FavouriteRows => _favRows.Count;

    static TextBlock Head(string text) { var h = W.T(text, Ty.Caption, Pal.Accent, true); h.Margin = new Thickness(4, 10, 0, 4); return h; }

    public InsightsBrowser(AppModel m)
    {
        _m = m;
        _favEmpty.Margin = new Thickness(6, 0, 6, 4);
        _changesRow = Entry("Check for API changes", "compare the catalog with the live spec", false, "Download Elexon's current OpenAPI document (only when you press the button on that page) and list what changed against this build's catalog", OpenChanges, () => _onChanges);
        _list.Children.Add(_favHead); _list.Children.Add(_favEmpty); _list.Children.Add(_favList); _list.Children.Add(_changesHead); _list.Children.Add(_changesRow);
        foreach (var (tag, ops) in ApiCatalog.ByTag())
        {
            var head = Head($"{tag.ToUpperInvariant()}  ({ops.Count})");
            _list.Children.Add(head); var rows = new List<(CatalogOperation, Border)>();
            foreach (var op in ops) { var r = Entry(op); _list.Children.Add(r); rows.Add((op, r)); }
            _groups.Add((tag, head, rows));
        }
        _search.TextChanged += (_, _) => Filter();
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _search.Text = ""; e.Handled = true; }
            else if (e.Key == Key.Enter && _groups.SelectMany(g => g.Rows).FirstOrDefault(r => r.Row.IsVisible).Op is { } first) { Open(first); e.Handled = true; }
        };
        ToolTip.SetTip(_search, "Every word must match a dataset code, the endpoint path, the summary or the tag. Enter opens the first match, Esc clears.");
        var nav = Kit.Card("Insights API", Kit.Stack((_search, 0), (_count, 0), (Kit.Scroll(_list), 1)), $"{ApiCatalog.Operations.Count} operations");
        var g = new Grid { ColumnDefinitions = { new ColumnDefinition(new GridLength(320)), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = Sp.Gap };
        g.Children.Add(nav); Grid.SetColumn(_host, 1); g.Children.Add(_host); View = g;
        _m.Favs.Changed += () => Dispatcher.UIThread.Post(() => { BuildFavourites(); foreach (var p in _pages.Values) p.PaintStar(); });
        BuildFavourites(); Filter();
        Open(ApiCatalog.Find("GET /datasets/FUELINST") ?? ApiCatalog.Operations[0], fetch: false);
    }

    Border Entry(CatalogOperation op) =>
        Entry(op.Summary, op.Path, op.Deprecated, $"{op.Summary}\n{op.Method} {op.Path}{(op.DatasetCodes.Count > 0 ? "\n" + string.Join(", ", op.DatasetCodes) : "")}", () => Open(op), () => !_onChanges && Current?.Operation == op, mono: true);

    Border Entry(string title, string sub, bool muted, string tip, Action open, Func<bool> selected, bool mono = false)
    {
        var name = W.T(title, Ty.Body, muted ? Pal.Muted : Pal.Text); var path = W.T(sub, Ty.Caption, Pal.Muted); if (mono) path.FontFamily = Pal.MonoFont;
        var b = new Border { Padding = new Thickness(6, 3), CornerRadius = Sp.Control, Cursor = new Cursor(StandardCursorType.Hand), Focusable = true, Background = Brushes.Transparent, Child = new StackPanel { Spacing = 0, Children = { name, path } }, Tag = selected };
        ToolTip.SetTip(b, tip);
        b.PointerPressed += (_, _) => open(); b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) open(); };
        b.PointerEntered += (_, _) => { if (!selected()) b.Background = Pal.Hover; }; b.PointerExited += (_, _) => Paint();
        return b;
    }

    void Paint()
    {
        foreach (var c in _list.Children.Concat(_favList.Children)) if (c is Border { Tag: Func<bool> sel } b) b.Background = sel() ? Pal.PanelHi : Brushes.Transparent;
    }

    /// <summary>The favourites group: starred Insights API pages and Mark's View pages, in the order they were starred. Keys of pages that no longer
    /// exist (an operation removed from the API) stay in the file but are not listed.</summary>
    void BuildFavourites()
    {
        _favList.Children.Clear(); _favRows.Clear();
        foreach (var key in _m.Favs.Keys)
        {
            if (Favourites.IsMarks(key))
            {
                if (_m.MarksTitle?.Invoke(key) is not { } title) continue;
                var k = key; var row = Entry(title, "Mark's View", false, $"{title}\nopens in Mark's View", () => _m.OpenMarks?.Invoke(k), () => false);
                _favRows.Add((key, null, title, row)); _favList.Children.Add(row);
            }
            else if (ApiCatalog.Find(key) is { } op) { var row = Entry(op); _favRows.Add((key, op, op.Summary, row)); _favList.Children.Add(row); }
        }
        Filter(); Paint();
    }

    void Filter()
    {
        var hits = InsightsPageModel.Search(ApiCatalog.Operations, _search.Text).ToHashSet(); int n = 0;
        var words = (_search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool searching = words.Length > 0;
        foreach (var g in _groups)
        {
            int k = 0; foreach (var (op, row) in g.Rows) { row.IsVisible = hits.Contains(op); if (row.IsVisible) k++; }
            g.Head.IsVisible = k > 0; g.Head.Text = $"{g.Tag.ToUpperInvariant()}  ({k})"; n += k;
        }
        int f = 0;
        foreach (var (_, op, text, row) in _favRows) { row.IsVisible = op != null ? hits.Contains(op) : words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)); if (row.IsVisible) f++; }
        _favHead.Text = $"FAVOURITES  ({f})"; _favHead.IsVisible = !searching || f > 0; _favEmpty.IsVisible = !searching && _favRows.Count == 0;
        bool ch = words.All(w => "api changes check spec diff swagger openapi".Contains(w, StringComparison.OrdinalIgnoreCase));
        _changesHead.IsVisible = ch; _changesRow.IsVisible = ch;
        _count.Text = n == ApiCatalog.Operations.Count ? $"{n} operations in {_groups.Count} groups" : $"{n} of {ApiCatalog.Operations.Count} operations match";
    }

    /// <summary>Shows an operation's page; a page opened for the first time fetches once (never again on its own).</summary>
    public void Open(CatalogOperation op, bool fetch = true)
    {
        if (!_pages.TryGetValue(op.Id, out var p)) { p = new InsightsPage(_m, op); _pages[op.Id] = p; if (fetch) p.Fetch(); }
        _onChanges = false; Current = p; _host.Content = p.View; Paint(); p.Update();
    }

    /// <summary>Shows the "API changes" page (it downloads nothing until its button is pressed).</summary>
    public void OpenChanges() { _onChanges = true; _host.Content = Changes.View; Paint(); }

    /// <summary>Fetches the open operation's page again (REFRESH NOW); the API changes page is never refreshed this way, it only downloads on its own button.</summary>
    public void Refresh() { if (!_onChanges) Current?.Fetch(); }
    public void Update() { if (!_onChanges) Current?.Update(); }
}

/// <summary>The generic page of one Insights API operation, laid out from its catalog entry: a header (summary, endpoint, the request URL, the spec's description,
/// provenance), a parameter bar made from the operation's parameters, and the rows in a table with the API's own column names in schema order. Data is
/// fetched when the page is first opened and on Refresh only. Export writes the response exactly as published (JSON) or the API's own CSV.</summary>
public sealed class InsightsPage : IPage
{
    /// <summary>Rows drawn in the table; the export always has every row.</summary>
    public const int MaxRows = 500;
    readonly AppModel _m; readonly InsightsPageModel _pm; readonly DataTable _table = new();
    readonly TextBlock _url = W.T("", Ty.Mono, Pal.Text), _status = W.T("", Ty.Caption, Pal.Muted), _error = W.Note(), _tableNote = W.T("", Ty.Caption, Pal.Muted);
    readonly Dictionary<string, Func<string?>> _readers = new(); readonly Dictionary<string, Action<string?>> _writers = new();
    readonly Button _fetch, _json, _csv; readonly ScrollViewer _descBox;
    // ---- automatic chart (drawn from the rows off the UI thread; the table keeps every row) ----
    readonly LineChart _chart = new(); readonly ComboBox _plot = new() { MinWidth = 150 }, _show = new() { MinWidth = 110 }; readonly TextBlock _showLabel = W.Label("SHOW"); readonly WrapPanel _legend = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _chartInfo = W.T("", Ty.Caption, Pal.Muted), _noChart = W.T("", Ty.Caption, Pal.Muted); readonly Border _chartCard; readonly ChartTablePanel _split; readonly ResponseShape _specShape;
    AutoChart? _auto; string? _value, _selected; bool _settingPlot; int _chartVersion;
    InsightsResult? _result; bool _busy; int _version, _shown = -1;

    /// <summary>Series colours in fixed order (the app's palette; red is kept for alerts).</summary>
    static readonly IBrush[] SeriesBrushes = { Pal.Accent, Pal.Green, Pal.Amber, Pal.Magenta, Pal.Orange, new SolidColorBrush(Color.Parse("#4F7CFF")), new SolidColorBrush(Color.Parse("#FF7AB6")), new SolidColorBrush(Color.Parse("#B8C4CF")) };

    /// <summary>The operation as the catalog has it (the page requests it with the curation's corrections, <see cref="InsightsPageModel.Operation"/>).</summary>
    public CatalogOperation Operation => _pm.Spec;
    public InsightsResult? Result => _result;
    /// <summary>The chart drawn for the last result (null before any result).</summary>
    public AutoChart? Chart => _auto;
    public bool Busy => _busy;
    /// <summary>The chart's series as drawn (smoke).</summary>
    public int DrawnSeries => _chartCard.IsVisible ? _chart.Series.Count : 0;
    public string NoChartText => _noChart.IsVisible ? _noChart.Text ?? "" : "";
    public string Title => _pm.Operation.Summary;
    public Control View { get; }
    public bool Fills => true;

    public InsightsPage(AppModel m, CatalogOperation op)
    {
        _m = m; _pm = new InsightsPageModel(op, DateTime.UtcNow);        _url.FontFamily = Pal.MonoFont; _error.Foreground = Pal.Red; _error.IsVisible = false;
        // ---- header ----
        var title = W.T(op.Summary, Ty.Title, Pal.Accent, true);
        _star = new ToggleButton { VerticalAlignment = VerticalAlignment.Center }; PaintStar();
        _star.IsCheckedChanged += (_, _) => { if (!_paintingStar) _m.Favs.Set(op.Id, _star.IsChecked == true); };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _star, title } };
        if (op.Deprecated) titleRow.Children.Add(Kit.Pill("DEPRECATED", Pal.Amber));
        var endpoint = W.T($"{op.Method} {op.Path}", Ty.Mono, Pal.Text, true); endpoint.FontFamily = Pal.MonoFont;
        var meta = W.T($"{op.Tag}{(op.DatasetCodes.Count > 0 ? "  ·  " + string.Join(", ", op.DatasetCodes) : "")}  ·  rows {RowsText(op.RowsAt)}  ·  {op.Columns.Count} columns in the spec", Ty.Caption, Pal.Muted);
        var copy = Kit.Btn("COPY URL", () => _ = Copy(_pm.Request().Url), "Copy the full request URL");
        var urlRow = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
        urlRow.Children.Add(W.Label("REQUEST")); Grid.SetColumn(_url, 1); urlRow.Children.Add(_url); Grid.SetColumn(copy, 2); urlRow.Children.Add(copy);
        _descBox = new ScrollViewer { MaxHeight = HelpMaxHeight, IsVisible = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 10, 0) };
        _helpBtn = new ToggleButton { Content = "HELP" }; ToolTip.SetTip(_helpBtn, "What the spec says about this endpoint, each parameter and each response column, and this page's notes");
        _helpBtn.IsCheckedChanged += (_, _) => { if (_helpBtn.IsChecked == true && _descBox.Content == null) _descBox.Content = BuildHelp(); _descBox.IsVisible = _helpBtn.IsChecked == true; };
        var descBtn = _helpBtn;
        var provenance = W.T("As published by Elexon Insights: the API's own field names, order and values", Ty.Caption, Pal.Muted);
        // the curation's notes: where the live API requires something its spec does not say (amber), and plain notes about the default window
        var notes = new StackPanel { Spacing = 2 };
        foreach (var n in _pm.PageNotes) { var t = W.Note(); t.Text = n; t.Foreground = n.StartsWith("Spec mismatch", StringComparison.Ordinal) ? Pal.Amber : Pal.Muted; ToolTip.SetTip(t, n); notes.Children.Add(t); }
        notes.IsVisible = notes.Children.Count > 0;
        var header = Kit.Frame(Kit.Stack((titleRow, 0), (endpoint, 0), (meta, 0), (urlRow, 0), (new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { descBtn, provenance } }, 0), (_descBox, 0), (notes, 0), (_status, 0), (_error, 0)));
        ToolTip.SetTip(_url, "The request this page makes (format=json); the CSV export uses format=csv");

        // ---- parameter bar ----
        var items = new List<Control>();
        foreach (var f in _pm.Fields) { var lab = W.Label(f.Name + (f.Required ? " *" : "")); ToolTip.SetTip(lab, f.Hint); var c = Editor(f); if (ToolTip.GetTip(c) == null) ToolTip.SetTip(c, f.Hint); items.Add(lab); items.Add(c); }
        _fetch = Kit.Btn("REFRESH", Fetch, "Fetch with these parameters (pages never poll on their own)");
        var reset = Kit.Btn("DEFAULTS", Reset, "Back to the starting values (today, the current settlement period, the last 24 hours)");
        _json = Kit.Btn("EXPORT JSON", () => _ = ExportJson(), "Save the last response exactly as published");
        _csv = Kit.Btn("EXPORT CSV", () => _ = ExportCsv(), "Fetch the API's own CSV (format=csv) for these parameters and save it");
        _csv.IsEnabled = op.OffersCsv; if (!op.OffersCsv) ToolTip.SetTip(_csv, "This endpoint offers no CSV format");
        items.AddRange(new Control[] { _fetch, reset, _json, _csv });
        var pnote = _pm.Fields.Count == 0 ? "this endpoint takes no parameters" : "* required  ·  dates are UK settlement days, times are UTC  ·  hover a name for the spec's description";
        var bar = Kit.Card("Parameters", Kit.Strip(items.ToArray()), pnote, false);

        // ---- table ----
        var hs = new ScrollViewer { Content = _table, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var table = Kit.Card("Rows", Kit.Stack((_noChart, 0), (_tableNote, 0), (hs, 1)), "column names and order as the API publishes them");

        // ---- chart ----
        _specShape = ResponseShape.Of(op);
        _plot.SelectionChanged += (_, _) => { if (!_settingPlot && _plot.SelectedItem is string v && v != _auto?.Value) { _value = v; Rechart(); } };
        ToolTip.SetTip(_plot, "The numeric column to plot");
        _show.SelectionChanged += (_, _) => { if (!_settingPlot && _show.SelectedItem is string v && v != _auto?.Selected) { _selected = v; Rechart(); } };
        ToolTip.SetTip(_show, "The rows mix quantities of different units: the chart draws one at a time");
        _show.IsVisible = false; _showLabel.IsVisible = false; _showLabel.Margin = new Thickness(8, 0, 0, 0); _showLabel.VerticalAlignment = VerticalAlignment.Center;
        var chartTop = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 8 };
        var picks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _plot, _showLabel, _show } };
        chartTop.Children.Add(W.Label("PLOT")); Grid.SetColumn(picks, 1); chartTop.Children.Add(picks); _legend.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(_legend, 2); chartTop.Children.Add(_legend);
        _chartCard = Kit.Card("Chart", Kit.Stack((chartTop, 0), (_chart, 1), (_chartInfo, 0)), "drawn from the rows; times in UK local time");
        _chartCard.IsVisible = false;
        _split = new ChartTablePanel(_chartCard, table);
        View = Kit.Rows((header, 0), (bar, 0), (_split, 1));
        Render(); ShowChart();
    }

    /// <summary>Builds the chart for a result off the UI thread (tens of thousands of rows are fine: the drawing is downsampled, the table is not).</summary>
    static AutoChart BuildChart(CatalogOperation op, InsightsResult r, string? value, string? selected)
    {
        try { return CuratedChart.Build(op, r, value, selected); }   // the operation's curated chart, else the automatic one
        catch (Exception e) { return AutoChart.None("the chart could not be built: " + e.Message); }
    }

    void Rechart()
    {
        if (_result is not { } r) return;
        int v = ++_chartVersion; var value = _value; var selected = _selected;
        _ = Task.Run(() =>
        {
            var c = BuildChart(_pm.Operation, r, value, selected);
            Dispatcher.UIThread.Post(() => { if (v != _chartVersion || !ReferenceEquals(r, _result)) return; _auto = c; ShowChart(); });
        });
    }

    void ShowChart()
    {
        var c = _auto;
        bool on = c is { Kind: not AutoChartKind.None }, picker = c?.Select != null;
        // the chart card stays up when the rows are drawn one value at a time, so another value can be picked even when this one has nothing to draw
        _chartCard.IsVisible = on || picker; _chart.IsVisible = on || picker;   // the layout check looks at every chart that is visible itself
        _chart.RefLines = on ? c!.Refs.Select(x => (x.Value, x.Label, (IBrush)Pal.Muted)).ToList() : Array.Empty<(double, string, IBrush)>();
        if (c != null)
        {
            _settingPlot = true;
            try
            {
                if (!_plot.Items.Cast<object>().Select(o => (string)o).SequenceEqual(c.NumericChoices)) { _plot.Items.Clear(); foreach (var n in c.NumericChoices) _plot.Items.Add(n); }
                _plot.SelectedItem = c.Value; _plot.IsEnabled = c.NumericChoices.Count > 1;
                _show.IsVisible = picker; _showLabel.IsVisible = picker;
                if (picker)
                {
                    _showLabel.Text = c.Select!.ToUpperInvariant();
                    if (!_show.Items.Cast<object>().Select(o => (string)o).SequenceEqual(c.SelectChoices)) { _show.Items.Clear(); foreach (var n in c.SelectChoices) _show.Items.Add(n); }
                    _show.SelectedItem = c.Selected;
                }
            }
            finally { _settingPlot = false; }
        }
        if (!on || c == null)
        {
            string why = c?.Reason ?? (_pm.View.Chart is { Kind: "none" } nc ? nc.Reason ?? "not charted" : _specShape.NoChartReason is { } sr ? sr + " (from the spec's columns)" : _busy ? "drawn when the data arrives" : "drawn when the response has a time axis or categories and a numeric column");
            if (picker) why = $"{c!.Select} {c.Selected}: {why}";
            _noChart.Text = (c == null && _specShape.NoChartReason == null && _pm.View.Chart is not { Kind: "none" } ? "chart: " : "no chart: ") + why; _noChart.IsVisible = true; ToolTip.SetTip(_noChart, _noChart.Text);
            _chart.SetEmpty(why); _legend.Children.Clear(); _chartInfo.Text = picker ? $"{c!.SelectChoices.Count} {c.Select} values in the rows; pick one above" : ""; return;
        }
        _noChart.IsVisible = false;
        var kind = c.Kind switch { AutoChartKind.Step => SeriesKind.Steps, AutoChartKind.Bar => SeriesKind.Bars, AutoChartKind.Stacked => SeriesKind.Band, AutoChartKind.Dots => SeriesKind.Dots, _ => SeriesKind.Line };
        var series = c.Series.Select((s, i) => new ChartSeries("", SeriesBrushes[i % SeriesBrushes.Length], s.Points, kind, c.Kind == AutoChartKind.Bar ? 1 : c.HoldMinutes, s.Lower)).ToList();
        // a stacked series with negative values also has a band below zero, in the same colour
        series.AddRange(c.Series.Select((s, i) => (s, i)).Where(x => x.s.NegTop != null).Select(x => new ChartSeries("", SeriesBrushes[x.i % SeriesBrushes.Length], x.s.NegTop!, SeriesKind.Band, c.HoldMinutes, x.s.NegLower)));
        if (c.Kind == AutoChartKind.Stacked) series.Reverse();   // draw the top band first so each band's edge line sits on the one above it
        var vals = series.SelectMany(s => s.Lower != null ? s.Pts.Concat(s.Lower) : s.Pts).Select(p => p.V).ToList();
        double lo = vals.Min(), hi = vals.Max();
        double? ylo = null, yhi = null;
        if (c.Kind is AutoChartKind.Bar or AutoChartKind.Stacked) { ylo = Math.Min(0, lo); yhi = Math.Max(0, hi); double pad = (yhi.Value - ylo.Value) * 0.06; if (ylo < 0) ylo -= pad; yhi += pad; if (yhi - ylo < 1e-9) { yhi += 1; } }
        double range = Math.Max(1e-9, (yhi ?? hi) - (ylo ?? lo)); double step = range / 4; int dec = step >= 10 ? 0 : step >= 1 ? 1 : Math.Clamp((int)Math.Ceiling(-Math.Log10(step)) + 1, 1, 4);
        _chart.Set(c.Value ?? "", c.Value + (c.Key != null ? $" by {c.Key}" : ""), series, 0, c.X1, c.Ticks, ylo, yhi, v => v.ToString(dec == 0 ? "N0" : "N" + dec, CultureInfo.InvariantCulture));
        _legend.Children.Clear();
        if (c.Key != null && c.Kind != AutoChartKind.Bar)
        {
            for (int i = 0; i < c.Series.Count; i++)
            {
                var sw = new Border { Width = 9, Height = 5, CornerRadius = new CornerRadius(1.5), Background = SeriesBrushes[i % SeriesBrushes.Length], VerticalAlignment = VerticalAlignment.Center };
                _legend.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 1, 14, 1), Children = { sw, W.T(c.Series[i].Name, Ty.Caption, Pal.Muted) } });
            }
            if (c.OtherKeys > 0) _legend.Children.Add(W.T($"+{c.OtherKeys} more in the table", Ty.Caption, Pal.Muted));
        }
        _chartInfo.Text = c.Note; ToolTip.SetTip(_chartInfo, c.Note);
    }

    static string RowsText(string at) => at switch { CatalogOperation.RowsData => "in data[]", CatalogOperation.RowsRoot => "a bare array", CatalogOperation.RowsObject => "one object", _ => "not described by the spec" };

    // ---- favourite star ----
    public const string StarOn = "★", StarOff = "☆";
    readonly ToggleButton _star, _helpBtn; bool _paintingStar;
    public bool IsFavourite => _m.Favs.Contains(_pm.Spec.Id);
    /// <summary>Shows whether the page is a favourite (also called when the list changes elsewhere).</summary>
    public void PaintStar()
    {
        _paintingStar = true;
        try { bool on = IsFavourite; _star.IsChecked = on; _star.Content = on ? StarOn : StarOff; _star.Foreground = on ? Pal.Amber : Pal.Muted; ToolTip.SetTip(_star, on ? "A favourite: listed at the top of the Insights API list. Press to remove it." : "Add to favourites (listed at the top of the Insights API list, kept between runs)"); }
        finally { _paintingStar = false; }
    }

    // ---- help ----
    /// <summary>Height of the help panel before it scrolls.</summary>
    public const double HelpMaxHeight = 210;
    /// <summary>Opens or closes the help panel (smoke).</summary>
    public void ShowHelp(bool on) => _helpBtn.IsChecked = on;
    public bool HelpShown => _descBox.IsVisible;

    /// <summary>The help panel: the spec's description of the operation, then every parameter and response column (name, type, the spec's description), then the
    /// page's curated notes. All of the spec's text is shown as plain text (<see cref="SpecText.Plain"/>); nothing in it is interpreted as markup.</summary>
    Control BuildHelp()
    {
        var h = OperationHelp.For(_pm);
        var p = new StackPanel { Spacing = 4 };
        TextBlock Section(string s) { var t = W.Label(s); t.Foreground = Pal.Accent; t.Margin = new Thickness(0, 6, 0, 0); return t; }
        var about = W.Note(h.Description); about.Foreground = Pal.Text; p.Children.Add(Section("ABOUT THIS ENDPOINT")); p.Children.Add(about);
        Grid Table(IReadOnlyList<HelpItem> items)
        {
            var g = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 14, RowSpacing = 3 };
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i]; g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var n = W.T(it.Name, Ty.Mono, Pal.Text, true); n.FontFamily = Pal.MonoFont; n.VerticalAlignment = VerticalAlignment.Top;
                var ty = W.T(it.Type + (it.Flags != null ? "\n" + it.Flags : ""), Ty.Caption, Pal.Muted); ty.VerticalAlignment = VerticalAlignment.Top;
                var d = W.Note(it.Description.Length > 0 ? it.Description : "(no description in the spec)"); if (it.Description.Length > 0) d.Foreground = Pal.Text;
                Grid.SetRow(n, i); Grid.SetRow(ty, i); Grid.SetColumn(ty, 1); Grid.SetRow(d, i); Grid.SetColumn(d, 2);
                g.Children.Add(n); g.Children.Add(ty); g.Children.Add(d);
            }
            return g;
        }
        p.Children.Add(Section($"PARAMETERS  ({h.Parameters.Count})"));
        if (h.Parameters.Count > 0) p.Children.Add(Table(h.Parameters)); else p.Children.Add(W.Note("This endpoint takes no parameters."));
        p.Children.Add(Section($"RESPONSE COLUMNS  ({h.Columns.Count})"));
        if (h.Columns.Count > 0) p.Children.Add(Table(h.Columns)); else p.Children.Add(W.Note("The spec does not describe the response rows."));
        if (h.Notes.Count > 0)
        {
            p.Children.Add(Section("NOTES FOR THIS PAGE"));
            foreach (var n in h.Notes) { var t = W.Note("- " + n); t.Foreground = n.StartsWith("Spec mismatch", StringComparison.Ordinal) ? Pal.Amber : Pal.Muted; p.Children.Add(t); }
        }
        return p;
    }

    Control Editor(ParamField f)
    {
        var p = f.Parameter; string name = f.Name;
        string? Get() => _pm.Values.GetValueOrDefault(name);
        void Set(string? v) => _pm.Values[name] = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        Control c;
        switch (f.Kind)
        {
            case ParamKind.Date when !p.IsArray:
            {
                var d = new CalendarDatePicker { Width = 130, SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "yyyy-MM-dd", Watermark = "yyyy-MM-dd", IsTodayHighlighted = true };
                void Write(string? v) => d.SelectedDate = v != null && RequestBuilder.TryDate(v, out var x) ? x.ToDateTime(TimeOnly.MinValue) : null;
                d.SelectedDateChanged += (_, _) => Set(d.SelectedDate is { } x ? RequestBuilder.Date(DateOnly.FromDateTime(x)) : null);
                _writers[name] = Write; Write(Get()); c = d; break;
            }
            case ParamKind.DateTime when !p.IsArray:
            {
                var d = new CalendarDatePicker { Width = 130, SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "yyyy-MM-dd", Watermark = "yyyy-MM-dd", IsTodayHighlighted = true };
                var t = new TextBox { Width = 70, Watermark = "HH:mm" }; ToolTip.SetTip(t, "time of day, UTC");
                void Compose()
                {
                    if (d.SelectedDate is not { } x) { Set(null); return; }
                    var tm = (t.Text ?? "").Trim(); if (tm.Length == 0) tm = "00:00";
                    Set($"{x:yyyy-MM-dd}T{tm}" + (tm.Length == 5 ? ":00Z" : "Z"));
                }
                void Write(string? v)
                {
                    if (v != null && RequestBuilder.TryDateTime(v, out var u)) { d.SelectedDate = u.Date; t.Text = u.ToString(u.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture); }
                    else { d.SelectedDate = null; t.Text = ""; }
                }
                _writers[name] = Write; Write(Get());
                d.SelectedDateChanged += (_, _) => Compose(); t.TextChanged += (_, _) => Compose();
                c = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { d, t, W.T("UTC", Ty.Caption, Pal.Muted) } }; break;
            }
            case ParamKind.SettlementPeriod or ParamKind.Integer when !p.IsArray:
            {
                bool sp = f.Kind == ParamKind.SettlementPeriod;
                var n = new NumericUpDown { Width = sp ? 120 : 136, Minimum = sp ? 1 : decimal.MinValue, Maximum = sp ? 50 : decimal.MaxValue, Increment = 1, FormatString = "0", AllowSpin = true, Watermark = f.Required ? "" : "any" };
                void Write(string? v) => n.Value = v != null && decimal.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : null;
                n.ValueChanged += (_, e) => Set(e.NewValue is { } x ? ((long)x).ToString(CultureInfo.InvariantCulture) : null);
                _writers[name] = Write; Write(Get()); c = n; break;
            }
            case ParamKind.Enum or ParamKind.Boolean when !p.IsArray:
            {
                var opts = f.Kind == ParamKind.Boolean ? new[] { "true", "false" } : p.Enum!.ToArray();
                var cb = new ComboBox { MinWidth = 110 }; if (!f.Required) cb.Items.Add("(any)"); foreach (var o in opts) cb.Items.Add(o);
                void Write(string? v) => cb.SelectedItem = v != null && opts.Contains(v) ? v : f.Required ? opts[0] : "(any)";
                cb.SelectionChanged += (_, _) => Set(cb.SelectedItem as string is { } s && s != "(any)" ? s : null);
                _writers[name] = Write; Write(Get()); c = cb; break;
            }
            case ParamKind.BmUnit:
            {
                var a = new AutoCompleteBox { Width = p.IsArray ? 220 : 160, Watermark = p.IsArray ? "BM units, comma separated" : "BM unit id", FilterMode = AutoCompleteFilterMode.Custom, MinimumPrefixLength = 1, MaxDropDownHeight = 260 };
                static string Last(string? s) { s ??= ""; int i = s.LastIndexOf(','); return (i >= 0 ? s[(i + 1)..] : s).Trim(); }
                void Load()
                {
                    var ids = UnitIds(); a.ItemsSource = ids;
                    // the list comes from the reference feed (Mark's View loads it in the background); until then any id can still be typed
                    a.Watermark = ids.Count > 0 ? (p.IsArray ? "BM units, comma separated" : "BM unit id") : "BM unit id (list not loaded yet)";
                    ToolTip.SetTip(a, f.Hint + (ids.Count > 0 ? $"\n{ids.Count:N0} known BM unit ids (Elexon and National Grid): type any part of one" : "\nthe list of known BM units has not loaded yet; type the id"));
                }
                Load();
                a.TextFilter = (search, item) => item != null && Last(search).Length > 0 && item.Contains(Last(search), StringComparison.OrdinalIgnoreCase);
                if (p.IsArray) a.TextSelector = (search, item) => { search ??= ""; int i = search.LastIndexOf(','); return (i >= 0 ? search[..(i + 1)] + " " : "") + item; };
                a.GotFocus += (_, _) => { if (a.ItemsSource is not IReadOnlyList<string> { Count: > 0 }) Load(); };
                a.TextChanged += (_, _) => Set(a.Text);
                _writers[name] = v => a.Text = v ?? ""; a.Text = Get() ?? ""; c = a; break;
            }
            default:
            {
                var t = new TextBox { Width = p.IsArray ? 200 : 150, Watermark = p.IsArray ? "values, comma separated" : f.Required ? "required" : "any" };
                if (p.Enum is { Count: > 0 }) t.Watermark = string.Join(", ", p.Enum.Take(4)) + (p.Enum.Count > 4 ? ", ..." : "");
                t.TextChanged += (_, _) => Set(t.Text); _writers[name] = v => t.Text = v ?? ""; t.Text = Get() ?? ""; c = t; break;
            }
        }
        return c;
    }

    IReadOnlyList<string> UnitIds() => _m.Feeds.RefBmus.SelectMany(b => new[] { b.ElexonBmUnit, b.NationalGridBmUnit }).Where(s => !string.IsNullOrEmpty(s)).Select(s => s!).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();

    void Reset()
    {
        _pm.Reset(DateTime.UtcNow);
        foreach (var (k, w) in _writers) w(_pm.Values.GetValueOrDefault(k));
        Render();
    }

    /// <summary>Fetches with the current parameters (on open and on Refresh only).</summary>
    public void Fetch()
    {
        var b = _pm.Request();
        if (!b.Ok) { _result = null; _busy = false; _version++; RenderError("cannot build the request: " + string.Join("; ", b.Errors), b.Url); _auto = AutoChart.None("no data"); ShowChart(); return; }
        int v = ++_version; _busy = true; var req = _pm.ToRequest(); var src = _m.Insights; var value = _value; var selected = _selected; int cv = ++_chartVersion;
        _ = Task.Run(async () =>
        {
            InsightsResult r;
            try { r = await src.FetchAsync(req, CancellationToken.None); }
            catch (Exception e) { r = new InsightsResult(req.Operation.Id, req.Values, b.Url, DateTime.UtcNow, null, null, "", src.Name, e.Message, null, Array.Empty<System.Text.Json.JsonElement>(), req.Operation.Columns.Select(c => c.Name).ToList()); }
            var chart = BuildChart(req.Operation, r, value, selected);   // off the UI thread, with the fetch
            Dispatcher.UIThread.Post(() => { if (v != _version) return; _result = r; _busy = false; if (cv == _chartVersion) _auto = chart; Render(); ShowChart(); if (cv != _chartVersion) Rechart(); });
        });
        _auto = null; Render(); ShowChart();
    }

    public void Update() { _url.Text = _pm.Request().Url; ToolTip.SetTip(_url, _url.Text); if (_shown != _version) Render(); }

    void RenderError(string msg, string url)
    {
        _error.Text = msg + "\n" + url; _error.IsVisible = true; _status.Text = "";
        _table.Set(_pm.Operation.Columns.Select(c => c.Name).DefaultIfEmpty("(value)").ToArray(), Widths(_pm.Operation.Columns.Select(c => c.Name).DefaultIfEmpty("(value)").ToArray(), Array.Empty<string[]>()), Array.Empty<TableRow>(), msg);
        _tableNote.Text = ""; _shown = _version;
    }

    void Render()
    {
        _url.Text = _pm.Request().Url; ToolTip.SetTip(_url, _url.Text); _shown = _version;
        _fetch.IsEnabled = !_busy; _json.IsEnabled = _result is { Raw.Length: > 0 };
        var cols = (_result?.Columns ?? _pm.Operation.Columns.Select(c => c.Name).ToList()).DefaultIfEmpty("(value)").ToArray();
        if (_busy) { _status.Text = "fetching..."; _error.IsVisible = false; _table.Set(cols, Widths(cols, Array.Empty<string[]>()), Array.Empty<TableRow>(), "fetching from Elexon Insights..."); _tableNote.Text = ""; return; }
        if (_result == null) { _status.Text = "not fetched yet: press REFRESH"; _error.IsVisible = false; _table.Set(cols, Widths(cols, Array.Empty<string[]>()), Array.Empty<TableRow>(), "not fetched yet"); _tableNote.Text = ""; return; }
        var r = _result;
        _status.Text = $"source {r.Source}  ·  fetched {W.Hms(r.FetchedUtc)} UK ({r.FetchedUtc:HH:mm:ss} UTC)  ·  HTTP {(r.HttpStatus?.ToString() ?? "-")}  ·  {r.Rows.Count} rows  ·  {r.Raw.Length:N0} bytes{(r.ContentType != null ? "  ·  " + r.ContentType : "")}";
        bool offline = r.Error?.StartsWith("offline", StringComparison.Ordinal) == true;
        string? hint = r.Error == null || offline ? null : r.HttpStatus != null || r.Error.StartsWith("no response", StringComparison.Ordinal) ? InsightsPageModel.ErrorHint(r.HttpStatus) : null;
        _error.IsVisible = r.Error != null; _error.Text = r.Error != null ? r.Error + (hint != null ? "\n" + hint : "") + "\n" + r.Url : "";
        var cells = r.Rows.Take(MaxRows).Select(row => cols.Select(c => ResponseRows.Cell(row, c)).ToArray()).ToList();
        string empty = r.Error != null ? (offline ? "no data: " + r.Error + " (the app was started with --offline: the generated pages make no requests)" : "no data: " + r.Error + (hint != null ? "\n" + hint : ""))
            : r.Note != null && r.Rows.Count == 0 ? r.Note + (r.Raw.Length > 0 ? ":\n" + (r.Raw.Length > 2000 ? r.Raw[..2000] + "..." : r.Raw) : "")
            : InsightsPageModel.EmptyText(_pm.Operation, r.Parameters);
        _table.Set(cols, Widths(cols, cells), cells.Select(x => new TableRow(x)).ToList(), empty);
        _tableNote.Text = r.Rows.Count > MaxRows ? $"first {MaxRows} of {r.Rows.Count:N0} rows shown; EXPORT JSON saves them all" : r.Note ?? "";
    }

    /// <summary>Column widths from the header and a sample of values, so wide tables scroll sideways rather than squeezing every column.</summary>
    static double[] Widths(string[] cols, IReadOnlyList<string[]> cells) =>
        cols.Select((c, i) => Math.Clamp(18 + 7.2 * Math.Max(c.Length, cells.Take(60).Select(r => i < r.Length ? r[i].Length : 0).DefaultIfEmpty(0).Max()), 64, 340)).ToArray();

    async Task Copy(string text) { var top = TopLevel.GetTopLevel(View); if (top?.Clipboard != null) await top.Clipboard.SetTextAsync(text); }

    async Task ExportJson()
    {
        if (_result is not { Raw.Length: > 0 } r) return;
        await Save(r.Raw, "json", r.ContentType?.Contains("xml") == true ? "xml" : "json");
    }

    async Task ExportCsv()
    {
        var b = _pm.CsvRequest(); if (b == null) return;
        _status.Text = "fetching the API's CSV...";
        var r = await Task.Run(() => _m.Insights.FetchAsync(_pm.ToRequest("csv"), CancellationToken.None));
        if (!r.Ok || r.Raw.Length == 0) { _error.IsVisible = true; _error.Text = "CSV export failed: " + (r.Error ?? "empty response") + "\n" + r.Url; return; }
        await Save(r.Raw, "csv", "csv"); Render();
    }

    async Task Save(string text, string kind, string ext)
    {
        var top = TopLevel.GetTopLevel(View); if (top == null) return;
        string code = new(_pm.Operation.Code.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"Save the {kind.ToUpperInvariant()} response", SuggestedFileName = $"{code.Trim('_')}_{DateTime.UtcNow:yyyyMMdd-HHmmss}.{ext}", DefaultExtension = ext,
            FileTypeChoices = new[] { new FilePickerFileType(ext.ToUpperInvariant()) { Patterns = new[] { "*." + ext } } },
        });
        if (file == null) return;
        await using var s = await file.OpenWriteAsync(); s.SetLength(0);
        await using var w = new StreamWriter(s, new System.Text.UTF8Encoding(false)); await w.WriteAsync(text);
        _status.Text = $"saved {file.Name}";
    }
}

/// <summary>The chart card and the rows card of a generic page: stacked (chart above the table) when there is height for both, side by side when the
/// window is short, the table alone when there is no chart. A panel rather than a grid so the choice is made inside one layout pass.</summary>
public sealed class ChartTablePanel : Panel
{
    /// <summary>Below this height the chart sits beside the table rather than above it.</summary>
    public const double StackMin = 440;
    readonly Control _chart, _table;
    public ChartTablePanel(Control chart, Control table) { _chart = chart; _table = table; Children.Add(chart); Children.Add(table); }

    public bool Stacked { get; private set; } = true;

    (Rect Chart, Rect Table) Split(Size s)
    {
        double w = double.IsInfinity(s.Width) ? 1000 : s.Width, h = double.IsInfinity(s.Height) ? 800 : s.Height, g = Sp.Gap;
        if (!_chart.IsVisible) return (default, new Rect(0, 0, w, h));
        Stacked = h >= StackMin;
        if (Stacked) { double ch = Math.Round(Math.Max(220, h * 0.5)); return (new Rect(0, 0, w, ch), new Rect(0, ch + g, w, Math.Max(0, h - ch - g))); }
        double cw = Math.Round((w - g) * 0.5); return (new Rect(0, 0, cw, h), new Rect(cw + g, 0, Math.Max(0, w - cw - g), h));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (c, t) = Split(availableSize);
        if (_chart.IsVisible) _chart.Measure(c.Size); _table.Measure(t.Size);
        return new Size(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (c, t) = Split(finalSize);
        if (_chart.IsVisible) _chart.Arrange(c); _table.Arrange(t);
        return finalSize;
    }
}