using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ElexonConsole.UI;

namespace ElexonConsole.Gui.Controls;

public enum SeriesKind { Line, Dots, Bars, Steps, Area, Dash, Band }

/// <summary>One series of a <see cref="LineChart"/>. <paramref name="Hold"/> is how far along X a point's value extends (bars and steps; a negative hold on
/// steps holds each value until the next point, the last until the end of the axis). A <see cref="SeriesKind.Band"/> fills between <paramref name="Lower"/>
/// (its bottom edge, at the same X values) and <paramref name="Pts"/> (its top edge): one layer of a stacked area, stepped when Hold is positive.</summary>
public sealed record ChartSeries(string Name, IBrush Brush, IReadOnlyList<ChartPt> Pts, SeriesKind Kind = SeriesKind.Line, double Hold = 0, IReadOnlyList<ChartPt>? Lower = null);

/// <summary>The one chart style, drawn with Avalonia's drawing primitives (no chart library) to sit inside a card, which carries the title: the unit as a small muted caption
/// top left, the legend top right, hairline gridlines, muted axis labels, 1.6 px lines and a soft area fill under area series.</summary>
public sealed class LineChart : Control
{
    public IReadOnlyList<ChartSeries> Series { get; set; } = Array.Empty<ChartSeries>();
    public double X0 { get; set; }
    public double X1 { get; set; } = 1;
    public double? YLo { get; set; }
    public double? YHi { get; set; }
    public Func<double, string> YFmt { get; set; } = v => v.ToString("N0", CultureInfo.InvariantCulture);
    public IReadOnlyList<(double X, string Label)> XTicks { get; set; } = Array.Empty<(double, string)>();
    public string Unit { get; set; } = "";
    /// <summary>Shown in the plot while there is no data (loading or error text).</summary>
    public string Empty { get; set; } = "loading...";
    /// <summary>Optional vertical marker (for example "now"), drawn as a dashed line with a small label.</summary>
    public (double X, string Label)? XMarker { get; set; }
    /// <summary>Horizontal reference lines (value, label, brush).</summary>
    public IReadOnlyList<(double Y, string Label, IBrush Brush)> RefLines { get; set; } = Array.Empty<(double, string, IBrush)>();

    public LineChart() { MinHeight = 110; HorizontalAlignment = HorizontalAlignment.Stretch; VerticalAlignment = VerticalAlignment.Stretch; ClipToBounds = true; }

    static FormattedText Ft(string s, double size, IBrush b, bool bold = false) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Pal.UiBold : Pal.UiFace, size, b);

    /// <summary>Sets the data. <paramref name="title"/> is ignored on screen (the card carries the title) and kept for callers that name the series set.</summary>
    public void Set(string title, string unit, IReadOnlyList<ChartSeries> series, double x0, double x1, IReadOnlyList<(double, string)>? ticks = null, double? lo = null, double? hi = null, Func<double, string>? yFmt = null)
    {
        Unit = unit; Series = series; X0 = x0; X1 = x1; XTicks = ticks ?? Array.Empty<(double, string)>(); YLo = lo; YHi = hi; if (yFmt != null) YFmt = yFmt;
        InvalidateVisual();
    }

    public void SetEmpty(string text) { Empty = text; Series = Array.Empty<ChartSeries>(); InvalidateVisual(); }

    public override void Render(DrawingContext ctx)
    {
        var r = new Rect(Bounds.Size);
        // legend (top right) and unit (top left) share the top line
        double lx = r.Width;
        if (Series.Count > 1 || (Series.Count == 1 && Series[0].Name.Length > 0))
            foreach (var s in Series.Reverse())
            {
                if (s.Name.Length == 0) continue;
                var f = Ft(s.Name, Ty.Caption, Pal.Muted); lx -= f.Width;
                ctx.DrawText(f, new Point(lx, 0));
                ctx.DrawRectangle(s.Brush, null, new Rect(lx - 14, f.Height / 2 - 2.5, 9, 5), 1.5, 1.5);
                lx -= 30;
            }
        double T = 0;
        if (Unit.Length > 0 || lx < r.Width) { var u = Ft(Unit, Ty.Caption, Pal.Muted, true); if (Unit.Length > 0) ctx.DrawText(u, new Point(0, 0)); T = u.Height + 8; }
        var all = Series.SelectMany(s => s.Lower != null ? s.Pts.Concat(s.Lower) : s.Pts).ToList();
        if (all.Count == 0 || X1 <= X0) { ctx.DrawText(Ft(Empty, Ty.Caption, Pal.Muted), new Point(0, T + 4)); return; }
        double lo = YLo ?? all.Min(p => p.V), hi = YHi ?? all.Max(p => p.V);
        foreach (var rl in RefLines) { lo = Math.Min(lo, rl.Y); hi = Math.Max(hi, rl.Y); }
        if (hi - lo < 1e-9) { lo -= 1; hi += 1; }
        double pad = (YLo == null && YHi == null) ? (hi - lo) * 0.05 : 0; lo -= pad; hi += pad;
        var yl = Enumerable.Range(0, 5).Select(i => (V: lo + (hi - lo) * i / 4, F: Ft(YFmt(lo + (hi - lo) * i / 4), Ty.Micro, Pal.Muted))).ToList();
        double L = yl.Max(x => x.F.Width) + 8, B = 18, R = 4;
        var plot = new Rect(L, T + 4, Math.Max(10, r.Width - L - R), Math.Max(10, r.Height - T - 4 - B));
        double PX(double x) => plot.Left + (x - X0) / (X1 - X0) * plot.Width;
        double PY(double v) => plot.Bottom - (v - lo) / (hi - lo) * plot.Height;
        var grid = new Pen(Pal.Grid, 1);
        foreach (var (v, f) in yl)
        {
            double y = Math.Round(PY(v)) + 0.5;
            ctx.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            ctx.DrawText(f, new Point(plot.Left - 6 - f.Width, Math.Max(0, Math.Min(y - f.Height / 2, r.Height - f.Height))));
        }
        double lastRight = double.NegativeInfinity;
        foreach (var (x, label) in XTicks)
        {
            if (x < X0 || x > X1) continue; double px = Math.Round(PX(x)) + 0.5;
            ctx.DrawLine(grid, new Point(px, plot.Top), new Point(px, plot.Bottom));
            var f = Ft(label, Ty.Micro, Pal.Muted); double tx = Math.Max(plot.Left - L / 2, Math.Min(px - f.Width / 2, r.Width - f.Width));   // never throws on a chart narrower than its labels
            if (tx < lastRight + 6) continue;   // skip labels that would collide on a narrow chart
            ctx.DrawText(f, new Point(tx, plot.Bottom + 4)); lastRight = tx + f.Width;
        }
        if (XMarker is { } xm && xm.X >= X0 && xm.X <= X1)
        {
            double px = Math.Round(PX(xm.X)) + 0.5; ctx.DrawLine(new Pen(Pal.Text, 1, DashStyle.Dash), new Point(px, plot.Top), new Point(px, plot.Bottom));
            var f = Ft(xm.Label, Ty.Micro, Pal.Text); ctx.DrawText(f, new Point(Math.Min(px + 4, plot.Right - f.Width), plot.Top + 2));
        }
        foreach (var (y, label, brush) in RefLines)
        {
            double py = PY(y); ctx.DrawLine(new Pen(brush, 1, DashStyle.Dash), new Point(plot.Left, py), new Point(plot.Right, py));
            ctx.DrawText(Ft(label, Ty.Micro, brush), new Point(plot.Left + 4, py - 14));
        }
        using (ctx.PushClip(plot.Inflate(2)))
            foreach (var s in Series)
            {
                var pts = s.Pts.OrderBy(p => p.X).ToList(); if (pts.Count == 0) continue;
                var pen = new Pen(s.Brush, 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                switch (s.Kind)
                {
                    case SeriesKind.Line:
                    case SeriesKind.Area:
                        {
                            if (pts.Count == 1) { ctx.DrawEllipse(s.Brush, null, new Point(PX(pts[0].X), PY(pts[0].V)), 3, 3); break; }
                            if (s.Kind == SeriesKind.Area)
                            {
                                double baseY = PY(Math.Clamp(0, lo, hi));
                                var g = new StreamGeometry();
                                using (var c = g.Open()) { c.BeginFigure(new Point(PX(pts[0].X), baseY), true); foreach (var p in pts) c.LineTo(new Point(PX(p.X), PY(p.V))); c.LineTo(new Point(PX(pts[^1].X), baseY)); c.EndFigure(true); }
                                ctx.DrawGeometry(s.Brush is ISolidColorBrush sb ? new SolidColorBrush(sb.Color, 0.14) : s.Brush, null, g);
                            }
                            var line = new StreamGeometry();
                            using (var c = line.Open()) { c.BeginFigure(new Point(PX(pts[0].X), PY(pts[0].V)), false); foreach (var p in pts.Skip(1)) c.LineTo(new Point(PX(p.X), PY(p.V))); c.EndFigure(false); }
                            ctx.DrawGeometry(null, pen, line);
                            break;
                        }
                    case SeriesKind.Dash:
                        {
                            var dash = new Pen(s.Brush, 1.4, new DashStyle(new double[] { 4, 3 }, 0));
                            for (int i = 1; i < pts.Count; i++) ctx.DrawLine(dash, new Point(PX(pts[i - 1].X), PY(pts[i - 1].V)), new Point(PX(pts[i].X), PY(pts[i].V)));
                            break;
                        }
                    case SeriesKind.Dots:
                        foreach (var p in pts) ctx.DrawEllipse(s.Brush, null, new Point(PX(p.X), PY(p.V)), 3, 3);
                        break;
                    case SeriesKind.Band:
                        {
                            var lower = (s.Lower ?? Array.Empty<ChartPt>()).OrderBy(p => p.X).ToList(); if (lower.Count != pts.Count) break;
                            // the outline: the top edge left to right, then the bottom edge back; a stepped band holds each value for Hold along X
                            IEnumerable<Point> Edge(IReadOnlyList<ChartPt> e) => s.Hold > 0
                                ? e.SelectMany(p => new[] { new Point(PX(p.X), PY(p.V)), new Point(PX(p.X + s.Hold), PY(p.V)) })
                                : e.Select(p => new Point(PX(p.X), PY(p.V)));
                            var top = Edge(pts).ToList(); var bottom = Edge(lower).Reverse().ToList();
                            var g = new StreamGeometry();
                            using (var c = g.Open()) { c.BeginFigure(top[0], true); foreach (var q in top.Skip(1).Concat(bottom)) c.LineTo(q); c.EndFigure(true); }
                            ctx.DrawGeometry(s.Brush is ISolidColorBrush bs ? new SolidColorBrush(bs.Color, 0.72) : s.Brush, null, g);
                            var edge = new StreamGeometry();
                            using (var c = edge.Open()) { c.BeginFigure(top[0], false); foreach (var q in top.Skip(1)) c.LineTo(q); c.EndFigure(false); }
                            ctx.DrawGeometry(null, new Pen(s.Brush, 1, lineJoin: PenLineJoin.Round), edge);
                            break;
                        }
                    case SeriesKind.Steps:
                        for (int i = 0; i < pts.Count; i++)
                        {
                            var p = pts[i]; double hold = s.Hold > 0 ? s.Hold : s.Hold < 0 ? (i + 1 < pts.Count ? pts[i + 1].X : X1) - p.X : 1, y = PY(p.V); ctx.DrawLine(pen, new Point(PX(p.X), y), new Point(PX(p.X + hold), y));
                            if (i + 1 < pts.Count && Math.Abs(pts[i + 1].X - (p.X + hold)) <= Math.Max(hold * 0.01, 1e-9)) ctx.DrawLine(new Pen(s.Brush, 1, lineCap: PenLineCap.Round), new Point(PX(p.X + hold), y), new Point(PX(p.X + hold), PY(pts[i + 1].V)));
                        }
                        break;
                    case SeriesKind.Bars:
                        double zero = PY(Math.Clamp(0, lo, hi)); var fill = s.Brush is ISolidColorBrush bb ? new SolidColorBrush(bb.Color, 0.85) : s.Brush;
                        foreach (var p in pts)
                        {
                            double x0 = PX(p.X), x1 = PX(p.X + (s.Hold > 0 ? s.Hold : 1)), y = PY(p.V), w = Math.Abs(x1 - x0), gap = Math.Min(2, w * 0.2);
                            ctx.DrawRectangle(fill, null, new Rect(Math.Min(x0, x1) + gap / 2, Math.Min(y, zero), Math.Max(1, w - gap), Math.Max(1, Math.Abs(zero - y))));
                        }
                        break;
                }
            }
    }
}

/// <summary>GridSim-style gauge: a thin track arc over a 240 degree sweep with tick marks, thin coloured zone bands just inside it, an optional threshold mark,
/// a thin needle with a small hub, the value centred under the hub and the caption below. Sizes follow the control's size but text stays on the type scale.</summary>
public sealed class Dial : Control
{
    public double Value { get; set; }
    public double Lo { get; set; }
    public double Hi { get; set; } = 1;
    public double? Marker { get; set; }
    public IReadOnlyList<(double From, double To, IBrush Brush)> Zones { get; set; } = Array.Empty<(double, double, IBrush)>();
    public string ValueText { get; set; } = "";
    public string Caption { get; set; } = "";
    bool _has;

    public Dial() { MinWidth = 120; MinHeight = 110; HorizontalAlignment = HorizontalAlignment.Stretch; VerticalAlignment = VerticalAlignment.Stretch; ClipToBounds = true; }

    public void Set(double value, double lo, double hi, IReadOnlyList<(double, double, IBrush)> zones, string valueText, string caption, double? marker = null)
    {
        Value = value; Lo = lo; Hi = hi; Zones = zones; ValueText = valueText; Caption = caption; Marker = marker; _has = true; InvalidateVisual();
    }

    static FormattedText Ft(string s, double size, IBrush b, bool bold = false) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Pal.UiBold : Pal.UiFace, size, b);
    static string Fmt(double v) => Math.Abs(v) >= 100 ? v.ToString("N0", CultureInfo.InvariantCulture) : Math.Abs(v) >= 10 ? v.ToString("0.#", CultureInfo.InvariantCulture) : v.ToString("0.###", CultureInfo.InvariantCulture);

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        var cap = Ft(Caption, Ty.Caption, Pal.Muted); cap.MaxTextWidth = Math.Max(20, w - 8); cap.TextAlignment = TextAlignment.Center; cap.MaxLineCount = 2; cap.Trimming = TextTrimming.CharacterEllipsis;
        double capH = Caption.Length > 0 ? cap.Height + 4 : 0;
        // the arc's bounding box is 2r wide and r(1 + sin 30) = 1.5r tall; leave room for the end labels and the value under the hub
        double valSize = Ty.Lead, radius = Math.Max(24, Math.Min(w / 2 - 22, (h - capH - 26) / 1.5 - 2));
        if (radius > 90) valSize = Ty.Kpi;
        double cx = w / 2, cy = Math.Max(radius + 6, (h - capH - radius * 1.5 - 18) / 2 + radius + 4);
        double A(double v) => (210 - Math.Clamp((v - Lo) / (Hi - Lo == 0 ? 1 : Hi - Lo), 0, 1) * 240) * Math.PI / 180;
        Point P(double a, double rr) => new(cx + rr * Math.Cos(a), cy - rr * Math.Sin(a));
        void Arc(double v0, double v1, IBrush brush, double rr, double thick)
        {
            double a0 = A(v0), a1 = A(v1);
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(P(a0, rr), false); c.ArcTo(P(a1, rr), new Size(rr, rr), 0, Math.Abs(a0 - a1) > Math.PI, SweepDirection.Clockwise); c.EndFigure(false); }
            ctx.DrawGeometry(null, new Pen(brush, thick, lineCap: PenLineCap.Flat), g);
        }
        double band = Math.Clamp(radius * 0.035, 3, 6);
        Arc(Lo, Hi, Pal.Track, radius, 2);
        foreach (var (f, t, b) in Zones) if (t > f) Arc(Math.Max(f, Lo), Math.Min(t, Hi), b, radius - band / 2 - 3, band);
        var tick = new Pen(Pal.Muted, 1);
        for (int i = 0; i <= 20; i++) { double a = (210 - i * 12) * Math.PI / 180; bool major = i % 5 == 0; ctx.DrawLine(major ? new Pen(Pal.Text, 1.2) : tick, P(a, radius + 1), P(a, radius + (major ? 7 : 4))); }
        if (Marker is { } m) { double a = A(m); ctx.DrawLine(new Pen(Pal.Text, 2), P(a, radius + 8), P(a, radius - band - 5)); }
        var lo = Ft(Fmt(Lo), Ty.Micro, Pal.Muted); var lp = P(A(Lo), radius); ctx.DrawText(lo, new Point(lp.X - lo.Width / 2, lp.Y + 8));
        var hi = Ft(Fmt(Hi), Ty.Micro, Pal.Muted); var hp = P(A(Hi), radius); ctx.DrawText(hi, new Point(hp.X - hi.Width / 2, hp.Y + 8));
        if (_has)
        {
            double na = A(Value);
            ctx.DrawLine(new Pen(Pal.Accent, Math.Max(1.6, radius / 45), lineCap: PenLineCap.Round), P(na + Math.PI, radius * 0.1), P(na, radius - band - 8));
            ctx.DrawEllipse(Pal.Accent, null, new Point(cx, cy), Math.Max(3, radius / 22), Math.Max(3, radius / 22));
        }
        var vt = Ft(_has ? ValueText : "n/a", valSize, _has ? Pal.Text : Pal.Muted, true); var vp = new Point(cx - vt.Width / 2, cy + radius * 0.2);
        ctx.DrawRectangle(new SolidColorBrush(((ISolidColorBrush)Pal.Panel).Color, 0.85), null, new Rect(vp.X - 6, vp.Y, vt.Width + 12, vt.Height), 4, 4); ctx.DrawText(vt, vp);
        if (capH > 0) ctx.DrawText(cap, new Point(4, Math.Min(h - capH + 2, cy + radius * 0.5 + 22)));
    }
}

/// <summary>Stock-chart style price panel: one candle per bucket (open, high, low, close; green when it closed up, red when down) with volume bars underneath,
/// muted axes, hairline gridlines. Drawn with the same primitives and type scale as <see cref="LineChart"/>.</summary>
public sealed class CandleChart : Control
{
    public sealed record Candle(double X, double Open, double High, double Low, double Close, double Volume, string Label);
    IReadOnlyList<Candle> _c = Array.Empty<Candle>(); double _x0, _x1 = 1; string _unit = "", _volUnit = "", _empty = "loading...";
    public CandleChart() { MinHeight = 120; HorizontalAlignment = HorizontalAlignment.Stretch; VerticalAlignment = VerticalAlignment.Stretch; ClipToBounds = true; }
    public void Set(IReadOnlyList<Candle> c, double x0, double x1, string unit, string volUnit) { _c = c; _x0 = x0; _x1 = x1; _unit = unit; _volUnit = volUnit; InvalidateVisual(); }
    public void SetEmpty(string text) { _empty = text; _c = Array.Empty<Candle>(); InvalidateVisual(); }
    static FormattedText Ft(string s, double size, IBrush b, bool bold = false) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Pal.UiBold : Pal.UiFace, size, b);

    public override void Render(DrawingContext ctx)
    {
        var u = Ft(_unit, Ty.Caption, Pal.Muted, true); ctx.DrawText(u, new Point(0, 0)); double T = u.Height + 8;
        if (_c.Count == 0) { ctx.DrawText(Ft(_empty, Ty.Caption, Pal.Muted), new Point(0, T + 4)); return; }
        double lo = _c.Min(c => c.Low), hi = _c.Max(c => c.High); if (hi - lo < 1) { lo -= 1; hi += 1; } double pad = (hi - lo) * 0.06; lo -= pad; hi += pad;
        var yl = Enumerable.Range(0, 5).Select(i => (V: lo + (hi - lo) * i / 4, F: Ft("£" + (lo + (hi - lo) * i / 4).ToString("N0", CultureInfo.InvariantCulture), Ty.Micro, Pal.Muted))).ToList();
        double L = yl.Max(x => x.F.Width) + 8, B = 18, total = Bounds.Height - T - B, volH = Math.Max(16, total * 0.24);
        var price = new Rect(L, T, Math.Max(10, Bounds.Width - L - 4), Math.Max(10, total - volH - 6)); var vol = new Rect(L, price.Bottom + 6, price.Width, volH);
        double PX(double x) => price.Left + (x - _x0) / (_x1 - _x0) * price.Width; double PY(double v) => price.Bottom - (v - lo) / (hi - lo) * price.Height;
        var grid = new Pen(Pal.Grid, 1);
        foreach (var (v, f) in yl) { double y = Math.Round(PY(v)) + 0.5; ctx.DrawLine(grid, new Point(price.Left, y), new Point(price.Right, y)); ctx.DrawText(f, new Point(price.Left - 6 - f.Width, y - f.Height / 2)); }
        ctx.DrawLine(grid, new Point(vol.Left, vol.Bottom + 0.5), new Point(vol.Right, vol.Bottom + 0.5));
        var vf = Ft(_volUnit, Ty.Micro, Pal.Muted); ctx.DrawText(vf, new Point(vol.Left - 6 - vf.Width, vol.Top));
        double vmax = Math.Max(1, _c.Max(c => c.Volume)), slot = price.Width / Math.Max(1, (_x1 - _x0)), bw = Math.Max(2, slot * 0.6); double lastRight = double.NegativeInfinity;
        foreach (var c in _c)
        {
            double cx = PX(c.X); bool up = c.Close >= c.Open; var br = up ? Pal.Green : Pal.Red;
            ctx.DrawLine(new Pen(br, 1), new Point(cx, PY(c.High)), new Point(cx, PY(c.Low)));
            double y0 = PY(Math.Max(c.Open, c.Close)), y1 = PY(Math.Min(c.Open, c.Close));
            ctx.DrawRectangle(up ? new SolidColorBrush(((ISolidColorBrush)Pal.Green).Color, 0.85) : br, null, new Rect(cx - bw / 2, y0, bw, Math.Max(1.5, y1 - y0)));
            double vh = c.Volume / vmax * vol.Height; ctx.DrawRectangle(new SolidColorBrush(((ISolidColorBrush)Pal.Accent).Color, 0.45), null, new Rect(cx - bw / 2, vol.Bottom - vh, bw, vh));
            if (c.Label.Length > 0) { var f = Ft(c.Label, Ty.Micro, Pal.Muted); double tx = cx - f.Width / 2; if (tx > lastRight + 6) { ctx.DrawText(f, new Point(tx, vol.Bottom + 3)); lastRight = tx + f.Width; } }
        }
    }
}

/// <summary>Tiny line (sparkline) for KPI tiles and table rows: the series as a 1.4 px line in the given colour with a dot on the last point; a zero line when the series crosses zero.</summary>
public sealed class Spark : Control
{
    IReadOnlyList<double> _v = Array.Empty<double>(); IBrush _b = Pal.Accent;
    public Spark() { Height = 18; MinWidth = 40; HorizontalAlignment = HorizontalAlignment.Stretch; VerticalAlignment = VerticalAlignment.Center; }
    public void Set(IReadOnlyList<double> v, IBrush? brush = null) { _v = v; _b = brush ?? Pal.Accent; InvalidateVisual(); }
    public override void Render(DrawingContext ctx)
    {
        var v = _v.Where(x => !double.IsNaN(x)).ToList(); if (v.Count < 2) return;
        double lo = Math.Min(0, v.Min()), hi = Math.Max(0, v.Max()); if (hi - lo < 1e-9) hi = lo + 1;
        double w = Bounds.Width, h = Bounds.Height; Point P(int i) => new(i * (w - 3) / (v.Count - 1) + 1, h - 1 - (v[i] - lo) / (hi - lo) * (h - 2));
        if (lo < 0 && hi > 0) { double zy = h - 1 - (0 - lo) / (hi - lo) * (h - 2); ctx.DrawLine(new Pen(Pal.Border, 1), new Point(0, zy), new Point(w, zy)); }
        var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(P(0), false); for (int i = 1; i < v.Count; i++) c.LineTo(P(i)); c.EndFigure(false); }
        ctx.DrawGeometry(null, new Pen(_b, 1.4, lineJoin: PenLineJoin.Round), g); ctx.DrawEllipse(_b, null, P(v.Count - 1), 2, 2);
    }
}

/// <summary>Thin 0-100% track with an estimate tick and its range shaded (used for battery state-of-charge estimates).</summary>
public sealed class RangeBar : Control
{
    double _v, _lo, _hi; bool _ok = true;
    public RangeBar() { Height = 10; MinWidth = 40; HorizontalAlignment = HorizontalAlignment.Stretch; VerticalAlignment = VerticalAlignment.Center; }
    /// <summary>Fractions 0..1; <paramref name="ok"/> false draws the range muted (inconsistent estimate).</summary>
    public void Set(double v, double lo, double hi, bool ok) { _v = Math.Clamp(v, 0, 1); _lo = Math.Clamp(lo, 0, 1); _hi = Math.Clamp(hi, 0, 1); _ok = ok; InvalidateVisual(); }
    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, y = Bounds.Height / 2 - 2.5;
        ctx.DrawRectangle(Pal.Track, null, new Rect(0, y, w, 5), 2, 2);
        var band = _ok ? new SolidColorBrush(((ISolidColorBrush)Pal.Accent).Color, 0.35) : new SolidColorBrush(((ISolidColorBrush)Pal.Muted).Color, 0.35);
        ctx.DrawRectangle(band, null, new Rect(_lo * w, y, Math.Max(2, (_hi - _lo) * w), 5), 2, 2);
        ctx.DrawRectangle(_ok ? Pal.Accent : Pal.Muted, null, new Rect(Math.Clamp(_v * w - 1.5, 0, w - 3), y - 2.5, 3, 10), 1, 1);
    }
}

/// <summary>Signed horizontal bar: negative (export) grows left of the centre in amber, positive (import) grows right in green.</summary>
public sealed class SignedBar : Control
{
    public double Value { get; set; }
    public double Scale { get; set; } = 1;
    public IBrush Neg { get; set; } = Pal.Amber;
    public IBrush Pos { get; set; } = Pal.Green;
    public SignedBar() { Height = 14; MinWidth = 60; HorizontalAlignment = HorizontalAlignment.Stretch; }
    public void Set(double value, double scale) { Value = value; Scale = Math.Max(1, scale); InvalidateVisual(); }
    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, mid = w / 2; ctx.DrawRectangle(Pal.Track, null, new Rect(0, 4.5, w, 5), 2, 2);
        double len = Math.Min(1, Math.Abs(Value) / Scale) * mid;
        ctx.DrawRectangle(Value < 0 ? Neg : Pos, null, new Rect(Value < 0 ? mid - len : mid, 4.5, Math.Max(0, len), 5), 2, 2);
        ctx.DrawLine(new Pen(Pal.Muted, 1), new Point(mid, 1), new Point(mid, Bounds.Height - 1));
    }
}
