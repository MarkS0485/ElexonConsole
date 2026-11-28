using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Gui.Pages;

namespace ElexonConsole.Gui;

/// <summary>A page of the app. <see cref="Update"/> is called about once a second while the page is showing, on the UI thread, and must only read data the model already holds.
/// A page that <see cref="Fills"/> is a star-sized grid that takes the whole body; other pages are put in a scroll viewer.</summary>
public interface IPage
{
    string Title { get; }
    Control View { get; }
    void Update();
    bool Fills => false;
}

/// <summary>A tab that holds one or more pages as in-page sections: a full-width title card (with section pills when there are several) and the selected page.</summary>
public sealed class TabPage : IPage
{
    readonly IReadOnlyList<IPage> _subs; readonly TitleCard _title = new(); readonly ContentControl _host = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly StackPanel _pills = new() { Orientation = Orientation.Horizontal, Spacing = 6 }; int _sel;
    readonly Dictionary<IPage, ScrollViewer> _scrollers = new();
    public string Title { get; }
    public Control View { get; }
    public bool Fills => true;
    public IReadOnlyList<IPage> Subs => _subs;

    static readonly Dictionary<string, string> Sub = new()
    {
        ["Market"] = "prices, imbalance, interconnectors, carbon and the live high-price acceptances  -  from Elexon Insights",
        ["High price"] = "acceptances priced at or above the threshold, the beep code, running totals and what they mean against total generation",
        ["Generation"] = "frequency, generation by fuel and interconnector, demand, balancing activity and the carbon estimate",
        ["Flows and carbon"] = "interconnector flows per link and the carbon intensity estimate (fixed factors, not validated)",
        ["Gauges"] = "dials built only from published values",
        ["BESS"] = "battery storage units: charging and discharging now (scheduled from PN and accepted BOALF levels, not metered) and an estimated state of charge",
        ["Financials"] = "balancing spend today against yesterday and the last week, the end-of-day ESTIMATE, prices, movers and the day totals; indicative (EBOCF, DISBSAD)",
        ["Markets"] = "market index and system prices, half-hour by half-hour",
        ["Settlement"] = "settlement day table: prices, imbalance, settled volumes, balancing service adjustments",
        ["Price stack"] = "which accepted bids and offers set the marginal price, linked to their acceptances",
        ["Per meter"] = "published money values divided by an assumed number of household meters",
        ["Forecasts"] = "wind and solar against the day-ahead forecast, demand against the NDF and TSDF forecasts",
        ["Triad and peak"] = "forecast half-hours likely to be among the season's three highest demand peaks",
        ["Compare days"] = "today against yesterday or the same day last week",
        ["Replay"] = "scrub back through the recorded snapshots with no network",
        ["Generators"] = "generating BM units with planned output, limits and acceptances today",
        ["Unit"] = "planned output, bid and offer prices, limits, cashflow and acceptances of one BM unit",
        ["Reference"] = "Elexon's reference structure: fuel types, unit types, interconnectors, GSP groups, owners",
        ["Services"] = "balancing services volume, non-BM service actions, unit dynamic parameters and ramp rates",
        ["Alerts"] = "alerts active, the log, and the thresholds",
        ["Notices"] = "system warnings, unavailability messages, spare capacity and loss-of-load probability",
        ["Health"] = "Elexon API status, request counts and the age of every data feed",
        ["Tags"] = "tag a moment and save the data around it",
        ["Glossary"] = "plain English to Elexon dataset names",
    };

    public TabPage(string title, params IPage[] subs)
    {
        Title = title; _subs = subs;
        var g = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }, RowSpacing = Sp.Gap };
        g.Children.Add(_title); Grid.SetRow(_host, 1); g.Children.Add(_host); View = g;
        if (subs.Length > 1) { _title.Right = _pills; for (int i = 0; i < subs.Length; i++) { int ix = i; _pills.Children.Add(new SectionPill(subs[i].Title, () => Select(ix))); } }
        Select(0);
    }

    // ---- favourite star (the favourites list is at the top of the Insights API list) ----
    ElexonConsole.Data.Favourites? _favs; ToggleButton? _star; bool _paintingStar;
    /// <summary>The favourites key of a section of this tab.</summary>
    public string KeyOf(IPage p) => ElexonConsole.Data.Favourites.MarksKey(Title, p.Title);

    /// <summary>Adds the star that adds the selected section to the favourites.</summary>
    public void EnableFavourites(ElexonConsole.Data.Favourites favs)
    {
        _favs = favs; _star = new ToggleButton { VerticalAlignment = VerticalAlignment.Center };
        _star.IsCheckedChanged += (_, _) => { if (!_paintingStar && _favs != null) _favs.Set(KeyOf(_subs[_sel]), _star.IsChecked == true); };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        if (_subs.Count > 1) { _title.Right = null; right.Children.Add(_pills); }
        right.Children.Add(_star); _title.Right = right; PaintStar();
    }

    public void PaintStar()
    {
        if (_star == null || _favs == null) return;
        _paintingStar = true;
        try { bool on = _favs.Contains(KeyOf(_subs[_sel])); _star.IsChecked = on; _star.Content = on ? InsightsPage.StarOn : InsightsPage.StarOff; _star.Foreground = on ? Pal.Amber : Pal.Muted; ToolTip.SetTip(_star, on ? "A favourite: listed at the top of the Insights API list. Press to remove it." : "Add this page to the favourites (listed at the top of the Insights API list, kept between runs)"); }
        finally { _paintingStar = false; }
    }

    public void Select(int i)
    {
        _sel = Math.Clamp(i, 0, _subs.Count - 1); var p = _subs[_sel];
        PaintStar();
        _title.Set(p.Title == Title ? Title : $"{Title}  ·  {p.Title}", Sub.GetValueOrDefault(p.Title, ""));
        if (!p.Fills && !_scrollers.ContainsKey(p)) _scrollers[p] = new ScrollViewer { Content = p.View, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _host.Content = p.Fills ? p.View : _scrollers[p];
        for (int k = 0; k < _pills.Children.Count; k++) ((SectionPill)_pills.Children[k]).On = k == _sel;
        p.Update();
    }

    public void Show(IPage p) { int i = _subs.ToList().IndexOf(p); if (i >= 0) Select(i); }
    public bool Contains(IPage p) => _subs.Contains(p);
    public void Update() => _subs[_sel].Update();
    public void UpdateAllSubs() { foreach (var s in _subs) s.Update(); }
}

/// <summary>Shell laid out like the GridSim screenshots: header band (dot, brand, small-caps fields, find box, big mono clock, status pill) with a cyan rule, one row of tabs with
/// a cyan underline on the active one, the page filling the body, a control strip and a thin footer. The whole window is scaled by a factor taken from its size so the
/// layout looks the same on a 1100x700 window and on a 4K monitor.</summary>
public sealed class MainWindow : Window
{
    readonly AppModel _m; readonly List<TabPage> _tabs = new(); readonly ContentControl _host = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal }; readonly LayoutTransformControl _scale = new(); readonly Grid _root;
    readonly Ellipse _dot = new() { Width = 14, Height = 14, Fill = Pal.Accent, VerticalAlignment = VerticalAlignment.Center }, _lamp = new() { Width = 11, Height = 11, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _lampText = new() { FontWeight = FontWeight.Bold, FontSize = Ty.Body, VerticalAlignment = VerticalAlignment.Center }, _clockBig = new() { FontFamily = Pal.MonoFont, FontSize = Ty.Clock, FontWeight = FontWeight.Bold, Foreground = Pal.Text, VerticalAlignment = VerticalAlignment.Center },
        _clockCap = W.T("", Ty.Caption, Pal.Muted), _settle = W.T("", Ty.Body, Pal.Accent, true), _status = W.T("", Ty.Caption, Pal.Muted), _tagMsg = W.T("", Ty.Caption, Pal.Green);
    readonly Border _badge = new() { IsVisible = false, Background = Pal.Red, CornerRadius = Sp.Pill, Padding = new Thickness(8, 1), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _badgeText = W.T("", Ty.Caption, Brushes.White, true);
    TabPage? _current; readonly InsightsBrowser _insights; bool _api;
    readonly SectionPill _gMark, _gApi;
    public int PageCount => _tabs.Sum(t => t.Subs.Count);
    public IReadOnlyList<TabPage> Tabs => _tabs;
    public double ScaleFactor { get; private set; } = 1;

    static Border Field(string label, Control c) => new() { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { W.Label(label), c } } };
    static Button Flat(string text, string tip) { var b = new Button { Content = text }; ToolTip.SetTip(b, tip); return b; }

    public MainWindow(AppModel m)
    {
        _m = m; Title = "Elexon Console  -  GB Grid Market Data"; Width = 1600; Height = 940; MinWidth = 1100; MinHeight = 700; WindowState = WindowState.Maximized; Background = Pal.Bg; FontSize = Ty.Body; FontFamily = Pal.UiFont;
        var unit = new UnitPage(m);
        _tabs.Add(new TabPage("Market", new MarketPage(m)));
        _tabs.Add(new TabPage("High price", new HighPricePage(m)));
        _tabs.Add(new TabPage("Generation", new GenerationPage(m), new FlowsPage(m), new GaugesPage(m)));
        _tabs.Add(new TabPage("BESS", new BessPage(m)));
        _tabs.Add(new TabPage("Financials", new FinancialsPage(m)));
        _tabs.Add(new TabPage("Settlement", new MarketsPage(m), new SettlementPage(m), new StackPage(m), new PerMeterPage(m)));
        _tabs.Add(new TabPage("Outlook", new ForecastsPage(m), new PeakPage(m), new ComparePage(m), new ReplayPage(m)));
        _tabs.Add(new TabPage("Assets", new GeneratorsPage(m), unit, new ReferencePage(m), new ServicesPage(m)));
        _tabs.Add(new TabPage("Alerts", new AlertsPage(m), new NoticesPage(m), new HealthPage(m)));
        _tabs.Add(new TabPage("Tools", new TagsPage(m), new GlossaryPage()));
        _m.OpenUnit = id => { unit.Open(id); var t = _tabs.First(x => x.Contains(unit)); t.Show(unit); Select(t); };
        foreach (var t in _tabs) t.EnableFavourites(m.Favs);
        _m.MarksTitle = key => FindMarks(key) is { } x ? (x.Page.Title == x.Tab.Title ? x.Tab.Title : $"{x.Tab.Title}  ·  {x.Page.Title}") : null;
        _m.OpenMarks = key => { if (FindMarks(key) is { } x) { x.Tab.Show(x.Page); Select(x.Tab); } };
        m.Favs.Changed += () => Dispatcher.UIThread.Post(() => { foreach (var t in _tabs) t.PaintStar(); });
        _insights = new InsightsBrowser(m);
        _gMark = new SectionPill("Mark's View", () => { if (_current != null) Select(_current); }); _gApi = new SectionPill("Insights API", ShowApi);
        ToolTip.SetTip(_gMark, "The app's own pages: market, generation, settlement, outlook, assets, alerts and tools"); ToolTip.SetTip(_gApi, "Every Elexon Insights API endpoint, one page each, in the API's own format");

        // ---- header band ----
        var brand = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = Ty.Brand, FontWeight = FontWeight.Bold, Margin = new Thickness(10, 0, 0, 0) };
        brand.Inlines = new Avalonia.Controls.Documents.InlineCollection { new Avalonia.Controls.Documents.Run("ELEXON") { Foreground = Pal.Text }, new Avalonia.Controls.Documents.Run("CONSOLE") { Foreground = Pal.Accent }, new Avalonia.Controls.Documents.Run("  GB GRID MARKET DATA") { FontSize = Ty.Body, Foreground = Pal.Muted } };
        var find = new TextBox { Width = 160, Watermark = "BM unit id, Enter", VerticalAlignment = VerticalAlignment.Center }; ToolTip.SetTip(find, "Type a BM unit id (for example T_DINO-5) and press Enter to open it on the Assets / Unit page");
        find.KeyDown += (_, e) => { if (e.Key == Key.Enter && (find.Text ?? "").Trim().Length > 0) { _m.OpenUnit?.Invoke(find.Text!.Trim()); find.Text = ""; } };
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { _dot, brand, Field("SOURCE", W.T(m.Offline ? "recorded history" : "Elexon Insights", Ty.Body, Pal.Text, true)), Field("SETTLEMENT", _settle), Field("FIND UNIT", find) } };
        ToolTip.SetTip(_settle, "Settlement date and half-hour (period) now, UK local time");
        var pill = new Border { Background = Pal.PanelHi, BorderBrush = Pal.Border, BorderThickness = new Thickness(1), CornerRadius = Sp.Control, Padding = new Thickness(10, 4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { _lamp, _lampText } } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Children = { _clockBig, new Border { Margin = new Thickness(8, 0, 0, 3), Child = _clockCap, VerticalAlignment = VerticalAlignment.Bottom }, pill } };
        var hg = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } }; hg.Children.Add(left); Grid.SetColumn(right, 1); hg.Children.Add(right);
        var header = new Border { Background = Pal.Panel, BorderBrush = Pal.Accent, BorderThickness = new Thickness(0, 0, 0, 1.5), Height = 56, Padding = new Thickness(16, 0), Child = hg };

        // ---- one row of tabs ----
        var groups = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0), Children = { _gMark, _gApi } };
        var tabs = new Border { Padding = new Thickness(8, 4, 8, 0), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { groups, new Border { Width = 1, Height = 24, Background = Pal.Border, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }, _tabStrip } } };

        // ---- control strip and footer ----
        var refresh = Flat("REFRESH NOW", "Poll every live feed now instead of waiting for its next turn (and fetch the open Insights API page again)"); refresh.Click += (_, _) => { foreach (var f in _m.Feeds.All) f.RefreshNow(); if (_api) _insights.Refresh(); };
        var tag = Flat("TAG NOW", "Tag this moment and save the data around it"); var note = new TextBox { Width = 260, Watermark = "note (optional)" }; var save = new Button { Content = "SAVE TAG" };
        var fly = new Flyout { Content = new StackPanel { Spacing = Sp.Inner, Width = 280, Children = { W.T("TAG THIS MOMENT", Ty.Header, Pal.Accent, true), note, save, W.Note("Saves the data so far to tag-data/, then the full export once the window has passed.") } } };
        save.Click += (_, _) => { var (t, dir) = _m.TagNow(note.Text); _tagMsg.Text = $"tagged #{t.N}{(dir == null ? "" : " - data saved")}"; note.Text = ""; fly.Hide(); }; tag.Flyout = fly;
        var mute = new ToggleButton { Content = "MUTE BEEPS", IsChecked = m.Alerts.Muted }; ToolTip.SetTip(mute, "Silence the alert and high-price beeps (alerts still show)");
        mute.IsCheckedChanged += (_, _) => m.Alerts.Muted = mute.IsChecked == true;
        var strip = new Border { Background = Pal.Bg, Padding = new Thickness(14, 6), Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Sp.Inner, Children = { refresh, tag, mute, _tagMsg, new Border { Margin = new Thickness(8, 0, 0, 0), Child = W.T("ctrl+tab / ctrl+shift+tab: next / previous tab", Ty.Caption, Pal.Muted) } } } };
        _badge.Child = _badgeText;
        var fg = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        fg.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Children = { _badge, _status } });
        var app = W.T("ElexonConsole  -  GB Grid Market Data", Ty.Caption, Pal.Muted, true); Grid.SetColumn(app, 1); fg.Children.Add(app);
        var footer = new Border { Background = Pal.Panel, BorderBrush = Pal.Border, BorderThickness = new Thickness(0, 1, 0, 0), Height = 26, Padding = new Thickness(16, 0), Child = fg };

        _host.Margin = new Thickness(14, 10, 14, 4);
        _root = new Grid { Background = Pal.Bg, RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) } };
        _root.Children.Add(header); Grid.SetRow(tabs, 1); _root.Children.Add(tabs); Grid.SetRow(_host, 2); _root.Children.Add(_host); Grid.SetRow(strip, 3); _root.Children.Add(strip); Grid.SetRow(footer, 4); _root.Children.Add(footer);
        _scale.Child = _root; Content = _scale;
        KeyDown += (_, e) => { if (!_api && e.Key == Key.Tab && (e.KeyModifiers & KeyModifiers.Control) != 0) { Step((e.KeyModifiers & KeyModifiers.Shift) != 0 ? -1 : 1); e.Handled = true; } };
        SizeChanged += (_, e) => SetScaleFor(e.NewSize);
        BuildTabStrip(); Select(_tabs[0]); UpdateFooter();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Tick(); timer.Start(); Closing += (_, _) => timer.Stop();
    }

    /// <summary>Text and layout scale with the window: 1.0 at 1600x940, clamped to 0.85 to 2.6, so a 4K monitor gets proportionally larger text and a 1100x700 window still fits.</summary>
    public void SetScaleFor(Size s)
    {
        ScaleFactor = Math.Clamp(Math.Min(s.Width / 1600.0, s.Height / 940.0), 0.85, 2.6);
        _scale.LayoutTransform = new ScaleTransform(ScaleFactor, ScaleFactor);
    }

    /// <summary>The Mark's View tab and section a favourites key names (null when no such page exists any more).</summary>
    (TabPage Tab, IPage Page)? FindMarks(string key)
    {
        foreach (var t in _tabs) foreach (var p in t.Subs) if (t.KeyOf(p) == key) return (t, p);
        return null;
    }

    void Step(int d) { int i = _tabs.IndexOf(_current!); if (i >= 0) Select(_tabs[(i + d + _tabs.Count) % _tabs.Count]); }

    void BuildTabStrip()
    {
        _tabStrip.Children.Clear();
        foreach (var t in _tabs)
        {
            var tt = t; bool on = t == _current;
            var tb = new TextBlock { Text = t.Title.ToUpperInvariant(), FontSize = Ty.Header, FontWeight = FontWeight.Bold, Foreground = on ? Pal.Text : Pal.Muted };
            var b = new Border { Padding = new Thickness(18, 10), Margin = new Thickness(0, 0, 4, 0), Cursor = new Cursor(StandardCursorType.Hand), Child = tb, Background = on ? Pal.Panel : Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 2), BorderBrush = on ? Pal.Accent : Brushes.Transparent, CornerRadius = new CornerRadius(4, 4, 0, 0), Focusable = true };
            b.PointerPressed += (_, _) => Select(tt); b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) Select(tt); };
            b.PointerEntered += (_, _) => { if (!on) { tb.Foreground = Pal.Text; b.Background = Pal.Panel; } }; b.PointerExited += (_, _) => { if (!on) { tb.Foreground = Pal.Muted; b.Background = Brushes.Transparent; } };
            _tabStrip.Children.Add(b);
        }
    }

    public void Select(TabPage t) { _api = false; _current = t; _tabStrip.IsVisible = true; PaintGroups(); BuildTabStrip(); _host.Content = t.View; t.Update(); }

    /// <summary>Shows the Insights API group: the operation list and the open generic page (Mark's View keeps its selected tab).</summary>
    public void ShowApi() { _api = true; _tabStrip.IsVisible = false; PaintGroups(); _host.Content = _insights.View; _insights.Update(); }

    void PaintGroups() { _gMark.On = !_api; _gApi.On = _api; }

    void Tick() { _m.Tick(); UpdateFooter(); if (_api) _insights.Update(); else _current?.Update(); }

    void UpdateFooter()
    {
        var (text, ok, warn) = _m.ApiStatus(); var act = _m.Alerts.Active; var now = DateTime.UtcNow; var (_, per) = ElexonConsole.Metrics.SettlementTime.At(now);
        _status.Text = text; _badge.IsVisible = act.Count > 0;
        if (act.Count > 0) _badgeText.Text = $"ALERT {act[0].Kind}{(act.Count > 1 ? $" +{act.Count - 1}" : "")}: {(act[0].Message.Length > 90 ? act[0].Message[..90] : act[0].Message)}";
        _clockBig.Text = ElexonConsole.Metrics.SettlementTime.ToLocal(now).ToString("HH:mm:ss"); _clockCap.Text = $"half-hour {per}";
        _settle.Text = $"{ElexonConsole.Metrics.SettlementTime.LocalDate(now):yyyy-MM-dd}  P{per}/{ElexonConsole.Metrics.SettlementTime.PeriodsInDay(ElexonConsole.Metrics.SettlementTime.LocalDate(now))}";
        _lamp.Fill = act.Count > 0 ? Pal.Red : ok ? Pal.Green : warn ? Pal.Amber : Pal.Muted;
        _lampText.Text = act.Count > 0 ? "ALERT " + act[0].Kind.ToUpperInvariant() : _m.Offline ? "OFFLINE" : ok ? "LIVE" : warn ? "DEGRADED" : "WAITING"; _lampText.Foreground = _lamp.Fill;
    }

    // ---- smoke support ----
    public void SmokeOpenUnit(string id) => _m.OpenUnit?.Invoke(id);
    /// <summary>Updates the footer and every page of every tab once.</summary>
    public void SmokeUpdateAll() { UpdateFooter(); foreach (var t in _tabs) t.UpdateAllSubs(); }

    /// <summary>Lays the shell out at a size (as a window of that size would) for the layout check and screenshots.</summary>
    public void LayoutAt(Size size) { SetScaleFor(size); _scale.Measure(size); _scale.Arrange(new Rect(size)); }

    /// <summary>Layout problems at the current arrangement: cards with no size, content clipped outside its card, charts, dials and tables with no size, and any text whose size is not on the type scale (<see cref="Ty"/>).</summary>
    public List<string> CheckLayout(string label)
    {
        var bad = new List<string>();
        void Walk(Visual v, string path)
        {
            if (v is Control c && c.IsVisible)
            {
                if (c.Tag as string == Kit.CardTag && (c.Bounds.Width < 40 || c.Bounds.Height < 20)) bad.Add($"{label}: card {path} is {c.Bounds.Width:0}x{c.Bounds.Height:0}");
                if ((c is LineChart or Dial or DataTable) && (c.Bounds.Width <= 0 || c.Bounds.Height <= 0)) bad.Add($"{label}: {c.GetType().Name} {path} has size {c.Bounds.Width:0}x{c.Bounds.Height:0}");
                if (c is Border b && b.Tag as string == Kit.CardTag && b.Child is Control ch && b.Bounds.Width > 0 && (ch.Bounds.Right > b.Bounds.Width + 1 || ch.Bounds.Bottom > b.Bounds.Height + 1)) bad.Add($"{label}: content of card {path} is clipped ({ch.Bounds.Right:0}x{ch.Bounds.Bottom:0} in {b.Bounds.Width:0}x{b.Bounds.Height:0})");
                if (c is TextBlock tb && !Ty.All.Contains(tb.FontSize)) bad.Add($"{label}: text '{(tb.Text ?? "").Split('\n')[0][..Math.Min(30, (tb.Text ?? "").Split('\n')[0].Length)]}' is {tb.FontSize} pt, not on the type scale");
            }
            int i = 0; foreach (var k in v.GetVisualChildren()) Walk(k, path + "/" + k.GetType().Name + i++);
        }
        Walk(_scale, "root"); return bad;
    }

    /// <summary>Opens a generated Insights API page (smoke).</summary>
    public InsightsPage SmokeShowInsights(ElexonConsole.Insights.CatalogOperation op, int waitMs) 
    {
        ShowApi(); _insights.Open(op);
        for (int i = 0; i < waitMs / 20 && _insights.Current!.Result == null; i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }   // the first fetch completes off the UI thread
        _insights.Update(); return _insights.Current!;
    }

    /// <summary>Opens a generated Insights API page and fetches it again from the current source, waiting for the result and its chart (smoke).</summary>
    public InsightsPage SmokeRefetchInsights(ElexonConsole.Insights.CatalogOperation op, int waitMs)
    {
        ShowApi(); _insights.Open(op, fetch: false); var p = _insights.Current!; p.Fetch();
        for (int i = 0; i < waitMs / 20 && p.Busy; i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
        Dispatcher.UIThread.RunJobs(); _insights.Update(); return p;
    }

    /// <summary>Shows the "API changes" page with a comparison (or its starting state), without downloading anything (smoke).</summary>
    public ApiChangesPage SmokeShowChanges(ElexonConsole.Insights.ApiDiff? d) { ShowApi(); _insights.OpenChanges(); _insights.Changes.Show(d); Dispatcher.UIThread.RunJobs(); return _insights.Changes; }

    /// <summary>The favourites listed at the top of the Insights API list (smoke).</summary>
    public int SmokeFavouriteRows { get { Dispatcher.UIThread.RunJobs(); return _insights.FavouriteRows; } }

    /// <summary>Selects a tab by title (smoke).</summary>
    public void SelectTab(string title) { var t = _tabs.First(x => x.Title == title); Select(t); }

    /// <summary>Renders the laid-out shell to a PNG.</summary>
    public void SaveShot(Size size, string path)
    {
        Dispatcher.UIThread.RunJobs(); SetScaleFor(size); _scale.Measure(size); _scale.Arrange(new Rect(size));
        using (var warm = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96))) warm.Render(_scale);   // first pass builds the render data of freshly created controls
        Dispatcher.UIThread.RunJobs(); SetScaleFor(size); _scale.Measure(size); _scale.Arrange(new Rect(size));
        using (var rtb = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96))) { rtb.Render(_scale); rtb.Save(path); }   // disposed at once: 4K bitmaps left to the finaliser exhausted native memory
        GC.Collect(); GC.WaitForPendingFinalizers();
    }
}
