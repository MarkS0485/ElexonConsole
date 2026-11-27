using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ElexonConsole.Gui.Controls;

/// <summary>The styled building blocks shared by every page, so pages carry no styling of their own: <see cref="TitleCard"/>, <see cref="KpiBand"/>,
/// <see cref="Kit.Card"/>, <see cref="Kit.Pill"/>, <see cref="FuelRow"/>, <see cref="DataTable"/>, plus the chart and gauge controls in Charts.cs.
/// Everything stretches: containers are star-sized grids and no control here has a fixed width. Sizes come from <see cref="Ty"/> and <see cref="Sp"/> only.</summary>
public static class Kit
{
    /// <summary>Marks a border as a card so the layout check can verify its content fits.</summary>
    public const string CardTag = "card";

    static Control Head(string title, string? note)
    {
        var g = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
        g.Children.Add(W.T(title.ToUpperInvariant(), Ty.Header, Pal.Accent, true));
        if (note != null) { var n = W.T(note, Ty.Caption, Pal.Muted); n.Margin = new Thickness(10, 1, 0, 0); ToolTip.SetTip(n, note); Grid.SetColumn(n, 1); g.Children.Add(n); }
        return g;
    }

    /// <summary>The GridSim card: panel colour, 1 px border, 6 px corners, the cyan upper-case header with an optional muted note, then the body.
    /// With <paramref name="fill"/> the body takes the rest of the card's height (charts, tables, dials); otherwise it keeps its natural height.</summary>
    public static Border Card(string title, Control body, string? note = null, bool fill = true)
    {
        var g = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(fill ? GridLength.Star : GridLength.Auto) }, RowSpacing = Sp.Inner };
        g.Children.Add(Head(title, note)); Grid.SetRow(body, 1); g.Children.Add(body);
        return Frame(g);
    }

    /// <summary>A card whose body scrolls inside the card when it is taller than the space it is given (lists, long text).</summary>
    public static Border ScrollCard(string title, Control body, string? note = null) => Card(title, Scroll(body), note);

    /// <summary>A card without a header (a control strip).</summary>
    public static Border Frame(Control child) =>
        new() { Tag = CardTag, Background = Pal.Panel, BorderBrush = Pal.Border, BorderThickness = new Thickness(1), CornerRadius = Sp.Card, Padding = Sp.Pad, Child = child, ClipToBounds = true };

    public static ScrollViewer Scroll(Control body) => new() { Content = body, Padding = new Thickness(0, 0, 10, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    /// <summary>Small status pill: <see cref="Pal.Green"/> import / ok, <see cref="Pal.Amber"/> export / warning, <see cref="Pal.Red"/> alert.</summary>
    public static Border Pill(string text, IBrush bg) =>
        new() { Background = bg, CornerRadius = Sp.Pill, Padding = new Thickness(6, 1), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = text, FontSize = Ty.Micro, FontWeight = FontWeight.Bold, Foreground = bg == Pal.Red ? Brushes.White : Pal.Bg } };

    /// <summary>Muted footnote under a page (what the figures are, and are not).</summary>
    public static TextBlock Footnote(TextBlock t) { t.Margin = new Thickness(2, 0); return t; }

    /// <summary>A control strip: label and control pairs and buttons in one wrapping row, all the same height.</summary>
    public static WrapPanel Strip(params Control[] items)
    {
        var p = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in items) { c.Margin = new Thickness(0, 2, c is TextBlock ? 6 : 12, 2); c.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(c); }
        return p;
    }

    /// <summary>A button in the app's flat style (the look itself comes from the app styles).</summary>
    public static Button Btn(string text, Action click, string? tip = null) { var b = new Button { Content = text }; b.Click += (_, _) => click(); if (tip != null) ToolTip.SetTip(b, tip); return b; }

    /// <summary>Columns of star widths with the card gap.</summary>
    public static Grid Row(params (Control Child, double Star)[] cols)
    {
        var g = new Grid { ColumnSpacing = Sp.Gap };
        for (int i = 0; i < cols.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(cols[i].Star, GridUnitType.Star)));
            var c = cols[i].Child; Grid.SetColumn(c, i); g.Children.Add(c);
        }
        return g;
    }

    /// <summary>Stacks controls in star-weighted rows with the card gap (weight 0 = natural height).</summary>
    public static Grid Rows(params (Control Child, double Star)[] rows)
    {
        var g = new Grid { RowSpacing = Sp.Gap };
        for (int i = 0; i < rows.Length; i++)
        {
            g.RowDefinitions.Add(new RowDefinition(rows[i].Star <= 0 ? GridLength.Auto : new GridLength(rows[i].Star, GridUnitType.Star)));
            var c = rows[i].Child; Grid.SetRow(c, i); g.Children.Add(c);
        }
        return g;
    }

    /// <summary>Stacks controls inside a card in star-weighted rows with the inner gap (weight 0 = natural height).</summary>
    public static Grid Stack(params (Control Child, double Star)[] rows) { var g = Rows(rows); g.RowSpacing = Sp.Inner; return g; }
}

/// <summary>Full-width page title card: cyan upper-case title, muted one-line subtitle, optional right-hand slot (sub-page pills).</summary>
public sealed class TitleCard : Border
{
    readonly TextBlock _title = W.T("", Ty.Title, Pal.Accent, true), _sub = W.T("", Ty.Caption, Pal.Muted); readonly ContentControl _right = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    public TitleCard(string title = "", string sub = "")
    {
        Tag = Kit.CardTag; Background = Pal.Panel; BorderBrush = Pal.Border; BorderThickness = new Thickness(1); CornerRadius = Sp.Card; Padding = new Thickness(14, 8);
        var g = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 16 };
        var left = new StackPanel { Spacing = 2, Children = { _title, _sub } }; g.Children.Add(left); Grid.SetColumn(_right, 1); g.Children.Add(_right); Child = g; Set(title, sub);
    }
    public void Set(string title, string sub) { _title.Text = title.ToUpperInvariant(); _sub.Text = sub; }
    public Control? Right { get => (Control?)_right.Content; set => _right.Content = value; }
}

/// <summary>Section pill of the title card: accent when selected, muted with a hover state otherwise.</summary>
public sealed class SectionPill : Border
{
    readonly TextBlock _t; bool _on;
    public SectionPill(string text, Action click)
    {
        _t = new TextBlock { Text = text.ToUpperInvariant(), FontSize = Ty.Caption, FontWeight = FontWeight.Bold };
        BorderBrush = Pal.Border; BorderThickness = new Thickness(1); CornerRadius = Sp.Control; Padding = new Thickness(10, 4); Cursor = new Cursor(StandardCursorType.Hand); Child = _t; Focusable = true;
        PointerPressed += (_, _) => click(); KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) click(); };
        PointerEntered += (_, _) => { if (!_on) { Background = Pal.Hover; _t.Foreground = Pal.Text; } }; PointerExited += (_, _) => Paint();
        Paint();
    }
    public bool On { get => _on; set { _on = value; Paint(); } }
    void Paint() { Background = _on ? Pal.Accent : Pal.PanelHi; _t.Foreground = _on ? Pal.Bg : Pal.Muted; }
}

/// <summary>Full-width band of equal-width KPI tiles inside one card.</summary>
public sealed class KpiBand : Border
{
    readonly UniformGrid _grid = new() { Rows = 1 };
    public KpiBand(params Tile[] tiles)
    {
        Tag = Kit.CardTag; Background = Pal.Panel; BorderBrush = Pal.Border; BorderThickness = new Thickness(1); CornerRadius = Sp.Card; Padding = new Thickness(10, 8);
        _grid.Columns = tiles.Length; foreach (var t in tiles) _grid.Children.Add(t); Child = _grid;
    }
}

/// <summary>Fuel row of the generation view: colour swatch, name, thin bar track with the share filled, then the value right-aligned in monospace and a muted share.</summary>
public sealed class FuelRow : Grid
{
    readonly Border _swatch = new() { Width = 9, Height = 9, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _name = W.T("", Ty.Body, Pal.Text, true);
    readonly TextBlock _value = new() { FontSize = Ty.Mono, FontWeight = FontWeight.Bold, Foreground = Pal.Text, FontFamily = Pal.MonoFont, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _sub = new() { FontSize = Ty.Caption, Foreground = Pal.Muted, FontFamily = Pal.MonoFont, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    readonly Bar _bar = new();
    sealed class Bar : Control
    {
        public double Frac; public IBrush Brush = Pal.Accent; public Bar() { Height = 5; HorizontalAlignment = HorizontalAlignment.Stretch; VerticalAlignment = VerticalAlignment.Center; }
        public override void Render(DrawingContext ctx) { double w = Bounds.Width; ctx.DrawRectangle(Pal.Track, null, new Rect(0, 0, w, 5), 2, 2); ctx.DrawRectangle(Brush, null, new Rect(0, 0, Math.Clamp(Frac, 0, 1) * w, 5), 2, 2); }
        public void Refresh() => InvalidateVisual();
    }
    public FuelRow()
    {
        ColumnDefinitions.Add(new ColumnDefinition(new GridLength(16))); ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1.1, GridUnitType.Star))); ColumnDefinitions.Add(new ColumnDefinition(new GridLength(2, GridUnitType.Star)));
        ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1.2, GridUnitType.Star))); ColumnDefinitions.Add(new ColumnDefinition(new GridLength(0.8, GridUnitType.Star))); MinHeight = Sp.Row;
        Children.Add(_swatch); Grid.SetColumn(_name, 1); Children.Add(_name); Grid.SetColumn(_bar, 2); _bar.Margin = new Thickness(8, 0); Children.Add(_bar); Grid.SetColumn(_value, 3); Children.Add(_value); Grid.SetColumn(_sub, 4); Children.Add(_sub);
    }
    public void Set(string name, IBrush swatch, double frac, string value, string sub) { _name.Text = name; _swatch.Background = swatch; _bar.Brush = swatch; _bar.Frac = frac; _value.Text = value; _sub.Text = sub; _bar.Refresh(); }
}

/// <summary>A labelled figure row of a list card (name left, value right in monospace), used for the interconnector list and short key/value lists.</summary>
public sealed class ValueRow : Grid
{
    public ValueRow(string name, string value, IBrush? valueBrush = null, Control? middle = null)
    {
        ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1.3, GridUnitType.Star))); ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        MinHeight = Sp.Row; Children.Add(W.T(name, Ty.Body, Pal.Text, true));
        if (middle != null) { middle.Margin = new Thickness(8, 0); Grid.SetColumn(middle, 1); Children.Add(middle); }
        var v = new TextBlock { Text = value, FontFamily = Pal.MonoFont, FontSize = Ty.Mono, FontWeight = FontWeight.Bold, Foreground = valueBrush ?? Pal.Text, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(v, 2); Children.Add(v);
    }
}
