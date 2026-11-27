using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ElexonConsole.Gui;

/// <summary>Palette matched to the GridSim Avalonia app's Palette.axaml (dark navy panels, cyan accent). GridSim bundles the Barlow font; here it is used when installed, with system fallbacks.
/// Colour meanings are fixed across the app: green = import / ok / within band, amber = export / warning / key figure, red = alert, cyan = accent and the primary chart series.</summary>
public static class Pal
{
    static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
    public static readonly IBrush Bg = B("#0A0E13"), Panel = B("#131A23"), PanelHi = B("#1B2430"), Zebra = B("#161E28"), Hover = B("#223041"), Border = B("#26323F"), Accent = B("#21C7E6"),
        Text = B("#E6EDF3"), Muted = B("#8492A0"), Green = B("#2FD27F"), Amber = B("#F3C13A"), Red = B("#FF5B5B"), Track = B("#1E2733"), Grid = B("#1C2530"),
        Orange = B("#FF9F43"), Magenta = B("#C77DFF");
    public static readonly FontFamily UiFont = new("Barlow, Bahnschrift, Segoe UI, Arial");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New");
    public static readonly Typeface UiFace = new(UiFont), UiBold = new(UiFont, FontStyle.Normal, FontWeight.SemiBold), MonoFace = new(MonoFont);
}

/// <summary>The one type scale. Every text in the app uses one of these sizes (the smoke check fails on any other); the whole window is then scaled by the shell's
/// factor, so the proportions between them stay the same at every window size. KPI value is about 2.3x body, as in the GridSim screenshots.</summary>
public static class Ty
{
    /// <summary>Pills and badges.</summary>
    public const double Micro = 9.5;
    /// <summary>Captions: KPI labels, card notes, page subtitle, table headers, chart axes and legends, footnotes. Muted.</summary>
    public const double Caption = 10.5;
    /// <summary>Figures in monospace (tables, lists), set a half point under body so they sit on the same line height.</summary>
    public const double Mono = 11.5;
    /// <summary>Body text, table cells, buttons and inputs.</summary>
    public const double Body = 12;
    /// <summary>Card (panel) headers and tabs: cyan, upper case, semibold.</summary>
    public const double Header = 12.5;
    /// <summary>Page title in the title card.</summary>
    public const double Title = 14;
    /// <summary>Lead text: headline sentences and single big figures inside a card.</summary>
    public const double Lead = 17;
    /// <summary>Shell brand.</summary>
    public const double Brand = 21;
    /// <summary>Shell clock.</summary>
    public const double Clock = 24;
    /// <summary>KPI values.</summary>
    public const double Kpi = 28;
    public static readonly double[] All = { Micro, Caption, Mono, Body, Header, Title, Lead, Brand, Clock, Kpi };
}

/// <summary>The one spacing and radius scale.</summary>
public static class Sp
{
    /// <summary>Gap between cards, both ways.</summary>
    public const double Gap = 10;
    /// <summary>Gap between a card header and its body, and between stacked blocks inside a card.</summary>
    public const double Inner = 8;
    /// <summary>Inner padding of a card.</summary>
    public static readonly Thickness Pad = new(12, 10);
    /// <summary>Height of buttons, inputs and pills rows in control strips.</summary>
    public const double Ctl = 26;
    /// <summary>Table row height.</summary>
    public const double Row = 22;
    public static readonly CornerRadius Card = new(6), Control = new(4), Pill = new(3);
}

/// <summary>Terse builders so pages stay short. Every text goes through these so it lands on the type scale.</summary>
public static class W
{
    public static TextBlock T(string text, double size = Ty.Body, IBrush? fg = null, bool bold = false, bool wrap = false) =>
        new() { Text = text, FontSize = size, Foreground = fg ?? Pal.Text, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center,
               TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis };

    /// <summary>Wrapping body text, top-aligned (the usual multi-line text inside a card).</summary>
    public static TextBlock Body(string text = "") { var t = T(text, Ty.Body, Pal.Text, false, true); t.VerticalAlignment = VerticalAlignment.Top; t.LineHeight = Ty.Body * 1.45; return t; }
    /// <summary>Wrapping muted caption (explanations, footnotes, loading and error states).</summary>
    public static TextBlock Note(string text = "") { var t = T(text, Ty.Caption, Pal.Muted, false, true); t.VerticalAlignment = VerticalAlignment.Top; return t; }
    /// <summary>Lead text: a headline sentence or a single big figure.</summary>
    public static TextBlock Lead(string text = "") { var t = T(text, Ty.Lead, Pal.Text, true, true); t.VerticalAlignment = VerticalAlignment.Top; return t; }
    /// <summary>Field label in a control strip.</summary>
    public static TextBlock Label(string text) => T(text, Ty.Caption, Pal.Muted, true);

    public static StackPanel V(double spacing = Sp.Inner, params Control[] kids) { var p = new StackPanel { Orientation = Orientation.Vertical, Spacing = spacing }; p.Children.AddRange(kids); return p; }
    public static StackPanel H(double spacing = Sp.Inner, params Control[] kids) { var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing }; p.Children.AddRange(kids); return p; }

    public static string N0(double v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    public static string F(double v, int d) => v.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture);
    public static string Gbp(double v, int d = 0) => (v < 0 ? "-" : "") + "£" + Math.Abs(v).ToString("N" + d, System.Globalization.CultureInfo.InvariantCulture);
    public static string Hms(DateTime utc) => ElexonConsole.Metrics.SettlementTime.ToLocal(utc).ToString("HH:mm:ss");
    public static string Hm(DateTime utc) => ElexonConsole.Metrics.SettlementTime.ToLocal(utc).ToString("HH:mm");
    public static string Age(TimeSpan t) => t.TotalSeconds < 0 ? "0s" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h{t.Minutes:00}m" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m{t.Seconds:00}s" : $"{(int)t.TotalSeconds}s";
}

/// <summary>KPI tile of the KPI band, as in the GridSim KPI rows: small muted upper-case label, the value large and bold with its unit small and muted on the same line, then a one-line muted caption.</summary>
public sealed class Tile : StackPanel
{
    readonly TextBlock _value = new() { FontSize = Ty.Kpi, FontWeight = FontWeight.Bold, Foreground = Pal.Text, VerticalAlignment = VerticalAlignment.Bottom },
        _sub = W.T("", Ty.Caption, Pal.Muted);
    public Tile(string label, string unit)
    {
        Margin = new Thickness(6, 2); Spacing = 1; VerticalAlignment = VerticalAlignment.Center;
        Children.Add(W.T(label.ToUpperInvariant(), Ty.Caption, Pal.Muted, true));
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { _value } };
        if (unit.Length > 0) line.Children.Add(new TextBlock { Text = unit, FontSize = Ty.Body, FontWeight = FontWeight.SemiBold, Foreground = Pal.Muted, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 5) });
        Children.Add(line); Children.Add(_sub);
    }
    public void Set(string value, string sub, IBrush? brush = null) { _value.Text = value; _sub.Text = sub; ToolTip.SetTip(_sub, sub.Length > 0 ? sub : null); _value.Foreground = brush ?? Pal.Text; }
    /// <summary>Colours the caption (for up / down changes) instead of the default muted grey.</summary>
    public void SubBrush(IBrush? b) => _sub.Foreground = b ?? Pal.Muted;
    ElexonConsole.Gui.Controls.Spark? _spark;
    /// <summary>Adds (once) and fills a sparkline under the caption.</summary>
    public void SetSpark(IReadOnlyList<double> v, IBrush? brush = null) { if (_spark == null) { _spark = new ElexonConsole.Gui.Controls.Spark { Margin = new Thickness(0, 3, 0, 0) }; Children.Add(_spark); } _spark.Set(v, brush); }
}
