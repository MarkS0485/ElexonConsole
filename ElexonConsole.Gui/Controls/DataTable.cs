using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ElexonConsole.Gui.Controls;

/// <summary>One table row: cell texts, optional per-cell brushes and a tag handed back when the row is clicked.</summary>
public sealed record TableRow(string[] Cells, object? Tag = null, IBrush?[]? Brushes = null, Control?[]? Controls = null);

/// <summary>The one table style: a fixed header row (muted caption), then rows of one height with subtle zebra striping that scroll under the header when the table is
/// given less height than it needs. Columns whose cells are all figures are right-aligned in monospace, with the header aligned to match; time columns are monospace.
/// Rows are rebuilt on every <see cref="Set"/>; a click raises <see cref="RowClicked"/> with the row's tag.</summary>
public sealed class DataTable : Grid
{
    readonly StackPanel _rows = new() { Spacing = 0 }; readonly ContentControl _head = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 10, 0) };
    public event Action<object?>? RowClicked;
    double[] _widths = Array.Empty<double>(); bool[] _num = Array.Empty<bool>(), _mono = Array.Empty<bool>();

    static readonly Regex Num = new(@"^~?[-+]?£?-?[\d][\d,]*(\.\d+)?(\*|%| ?\(.*\))?( ?>[-+]?[\d,]+(\.\d+)?)?$", RegexOptions.Compiled);
    static readonly Regex Time = new(@"^\d\d:\d\d(:\d\d)?$", RegexOptions.Compiled);
    static bool Blank(string s) => s is "" or "-" or "n/a";

    public DataTable()
    {
        RowDefinitions.Add(new RowDefinition(GridLength.Auto)); RowDefinitions.Add(new RowDefinition(GridLength.Star));
        Children.Add(_head);
        var sv = new ScrollViewer { Content = _rows, Padding = new Thickness(0, 0, 10, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        SetRow(sv, 1); Children.Add(sv);
    }

    /// <param name="widths">Width per column at scale 1; 0 or less means "share the rest" (star).</param>
    public void Set(string[] headers, double[] widths, IReadOnlyList<TableRow> rows, string? empty = null)
    {
        _widths = widths; _rows.Children.Clear();
        _num = new bool[headers.Length]; _mono = new bool[headers.Length];
        for (int c = 0; c < headers.Length; c++)
        {
            var vals = rows.Where(r => (r.Controls == null || c >= r.Controls.Length || r.Controls[c] == null) && c < r.Cells.Length).Select(r => r.Cells[c].Trim()).Where(s => !Blank(s)).ToList();
            _num[c] = vals.Count > 0 && vals.All(s => Num.IsMatch(s));
            _mono[c] = _num[c] || (vals.Count > 0 && vals.All(s => Time.IsMatch(s)));
        }
        _head.Content = MakeRow(headers, null, null, null, true, 0);
        int i = 0;
        foreach (var r in rows) _rows.Children.Add(MakeRow(r.Cells, r.Brushes, r.Controls, r.Tag, false, i++));
        if (rows.Count == 0 && empty != null) _rows.Children.Add(new TextBlock { Text = empty, Foreground = Pal.Muted, FontSize = Ty.Caption, Margin = new Thickness(8, 8), TextWrapping = TextWrapping.Wrap });
    }

    Control MakeRow(string[] cells, IBrush?[]? brushes, Control?[]? controls, object? tag, bool header, int index)
    {
        var g = new Grid { MinHeight = header ? Sp.Row : Sp.Row };
        for (int c = 0; c < cells.Length; c++)
            g.ColumnDefinitions.Add(new ColumnDefinition(c < _widths.Length && _widths[c] > 0 ? new GridLength(_widths[c]) : GridLength.Star));
        for (int c = 0; c < cells.Length; c++)
        {
            bool num = c < _num.Length && _num[c], mono = c < _mono.Length && _mono[c];
            Control cell;
            if (controls != null && c < controls.Length && controls[c] != null) cell = controls[c]!;
            else
            {
                var t = new TextBlock { Text = cells[c], TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, TextAlignment = num ? TextAlignment.Right : TextAlignment.Left };
                if (header) { t.FontSize = Ty.Caption; t.FontWeight = FontWeight.SemiBold; t.Foreground = Pal.Muted; }
                else
                {
                    t.FontSize = mono ? Ty.Mono : Ty.Body; if (mono) t.FontFamily = Pal.MonoFont;
                    t.Foreground = brushes != null && c < brushes.Length && brushes[c] != null ? brushes[c] : Pal.Text;
                    if (cells[c].Length > 24) ToolTip.SetTip(t, cells[c]);
                }
                cell = t;
            }
            cell.Margin = new Thickness(8, header ? 4 : 2); Grid.SetColumn(cell, c); g.Children.Add(cell);
        }
        IBrush bg = header ? Pal.PanelHi : (index % 2 == 0 ? Pal.Panel : Pal.Zebra);
        var b = new Border { Child = g, Background = bg, BorderBrush = Pal.Border, BorderThickness = new Thickness(0, 0, 0, header ? 1 : 0), CornerRadius = header ? new CornerRadius(3, 3, 0, 0) : default };
        if (!header && tag != null)
        {
            b.Cursor = new Cursor(StandardCursorType.Hand);
            b.PointerPressed += (_, _) => RowClicked?.Invoke(tag);
            b.PointerEntered += (_, _) => b.Background = Pal.Hover;
            b.PointerExited += (_, _) => b.Background = bg;
        }
        return b;
    }
}
