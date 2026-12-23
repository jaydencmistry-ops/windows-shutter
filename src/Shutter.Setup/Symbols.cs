// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// What tells the kinds of block apart besides colour: a moon, focus brackets or a cup at the start
// of each bar, and a hatch on free time. The timeline, the colour key, the editor and the schedule
// film all draw them from here. Plus the padlock and bin.

using System.Windows;
using System.Windows.Media;
using Shutter.UI;

namespace Shutter.Setup;

static class Symbols
{
    static Geometry G(string d) { var g = Geometry.Parse(d); g.Freeze(); return g; }
    static readonly Geometry Moon = G("M6.2 1.2 a6.9 6.9 0 1 0 8.6 8.7 A6.4 6.4 0 0 1 6.2 1.2 z");
    static readonly Geometry Cup = G("F0 M1.6 3.6 C1.6 2.3 4 1.7 6.7 1.7 S11.8 2.3 11.8 3.6 q0 0.4 -0.05 0.8 h0.75 a2.1 2.1 0 0 1 0 4.2 h-1.7 C9.9 10.5 8.5 11.3 6.7 11.3 C3.6 11.3 1.6 8.3 1.6 3.6 z "
        + "M11.5 5.5 q-0.1 1.1 -0.35 2 h1.2 a1 1 0 0 0 0 -2 z M3 3.6 c0 0.5 1.6 0.85 3.7 0.85 s3.7 -0.35 3.7 -0.85 s-1.6 -0.85 -3.7 -0.85 S3 3.1 3 3.6 z "
        + "M0.3 11 q1 0.2 2.4 0.2 q1.6 1.3 4 1.3 t4 -1.3 q1.4 0 2.4 -0.2 q-0.8 2.9 -6.4 2.9 T0.3 11 z");
    static readonly Geometry Brackets = G("F1 M1 1 H6 V3 H3 V6 H1 z M10 1 H15 V6 H13 V3 H10 z M1 10 H3 V13 H6 V15 H1 z M13 10 H15 V15 H10 V13 H13 z M8 5.8 a2.2 2.2 0 1 1 0 4.4 a2.2 2.2 0 1 1 0 -4.4 z");
    static readonly Geometry Lock = G("F0 M3 7 V5 a4 4 0 0 1 8 0 V7 a1.6 1.6 0 0 1 1.6 1.6 V14 a1.6 1.6 0 0 1 -1.6 1.6 H3 A1.6 1.6 0 0 1 1.4 14 V8.6 A1.6 1.6 0 0 1 3 7 z M4.7 7 H9.3 V5 a2.3 2.3 0 0 0 -4.6 0 z");
    static readonly Geometry Bin = G("M10 11 v6 M14 11 v6 M19 6 v14 a2 2 0 0 1 -2 2 H7 a2 2 0 0 1 -2 -2 V6 M3 6 h18 M8 6 V4 a2 2 0 0 1 2 -2 h4 a2 2 0 0 1 2 2 v2");

    /// The kind's symbol, about 11 px, centred on a point.
    public static void Draw(DrawingContext dc, Kind k, double cx, double cy, Brush b)
    {
        var (g, dx, dy, sx, sy) = k switch
        {
            Kind.Sleep => (Moon, 5.5, 5.3, 0.68, 0.68),
            Kind.Smart => (Brackets, 5.0, 5.0, 0.625, 0.625),
            _ => (Cup, 5.7, 5.3, 0.88, 0.74),
        };
        dc.PushTransform(new MatrixTransform(sx, 0, 0, sy, cx - dx, cy - dy));
        dc.DrawGeometry(b, null, g);
        dc.Pop();
    }

    /// Diagonal lines over a bar: free time.
    public static void Hatch(DrawingContext dc, Geometry clip, Rect r, Color bg)
    {
        var pen = new Pen(Theme.B(bg, 0.4), 2.5);
        pen.Freeze();
        dc.PushClip(clip);
        for (var x = r.Left - r.Height; x < r.Right; x += 7) dc.DrawLine(pen, new Point(x, r.Bottom), new Point(x + r.Height, r.Top));
        dc.Pop();
    }

    public static void DrawBin(DrawingContext dc, double x, double y, double size, Brush b)
    {
        dc.PushTransform(new MatrixTransform(size / 24, 0, 0, size / 24, x, y));
        dc.DrawGeometry(null, new Pen(b, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Bin);
        dc.Pop();
    }

    public static FrameworkElement Padlock(Brush b, double size) =>
        new System.Windows.Shapes.Path { Data = Lock, Fill = b, Stretch = Stretch.Uniform, Height = size, VerticalAlignment = VerticalAlignment.Center };

    public static FrameworkElement BinIcon(Brush b, double size) => new System.Windows.Shapes.Path
    {
        Data = Bin, Stroke = b, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        Stretch = Stretch.Uniform, Height = size, Width = size,
    };
}

/// A little bar in a kind's colour, with its symbol and hatch: the key under the timeline.
sealed class Swatch : FrameworkElement
{
    readonly Kind kind; readonly bool symbol;
    public Swatch(Kind k, double w, double h, bool symbol) { kind = k; Width = w; Height = h; this.symbol = symbol; VerticalAlignment = VerticalAlignment.Center; }

    protected override void OnRender(DrawingContext dc)
    {
        var r = new Rect(0, 0, Width, Height);
        var g = new RectangleGeometry(r, 6, 6);
        dc.DrawGeometry(C.B(C.KindColor(kind)), null, g);
        if (kind == Kind.Free) Symbols.Hatch(dc, g, r, C.T.Bg);
        if (symbol) Symbols.Draw(dc, kind, Width / 2, Height / 2, C.B(C.T.Bg));
    }
}

/// Just the symbol, in any colour (the Smart block status line).
sealed class SymbolIcon : FrameworkElement
{
    readonly Kind kind; readonly Brush brush;
    public SymbolIcon(Kind k, Brush b) { kind = k; brush = b; Width = Height = 12; VerticalAlignment = VerticalAlignment.Center; }
    protected override void OnRender(DrawingContext dc) => Symbols.Draw(dc, kind, 6, 6, brush);
}
