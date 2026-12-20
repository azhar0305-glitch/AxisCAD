using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;

namespace AxisCAD.Desktop.Plotting;

/// <summary>
/// Printer adapter (docs/DXF_AND_PRINTING.md "Printing"): draws <see cref="PlotPlan"/>s as vector WPF drawings on
/// <see cref="FixedPage"/>s sized to the physical page, for the XPS print path. Paper millimetres map to device
/// independent units (1/96 inch) exactly once, with the Y axis flipped to the page's top-left origin. Strokes, fills
/// and gradients stay vector path geometry in the print job; only attached pictures are bitmaps, as they are in the file.
/// </summary>
public sealed class WpfPlotTarget : IPlotTarget
{
    /// <summary>WPF units (1/96 inch) per millimetre.</summary>
    public const double DipsPerMm = 96 / 25.4;

    /// <summary>
    /// WPF has no device hairline (a zero-width pen draws nothing), so a zero weight prints at this width, which is
    /// one dot at 254 dpi and below the finest weight in the standard series.
    /// </summary>
    public const double HairlineMm = 0.1;

    private readonly List<FixedPage> _pages = [];
    private DrawingGroup? _group;
    private DrawingContext? _context;
    private double _width;
    private double _height;
    private int _clipDepth;

    public IReadOnlyList<FixedPage> Pages => _pages;

    /// <summary>Builds a fixed document with one page per plan. Must run on a WPF (STA) thread.</summary>
    public static FixedDocument CreateDocument(IEnumerable<PlotPlan> plans, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var target = new WpfPlotTarget();
        foreach (var plan in plans)
        {
            PlotRenderer.Render(plan, target, cancellationToken);
        }

        var document = new FixedDocument();
        foreach (var page in target._pages)
        {
            var content = new PageContent();
            ((System.Windows.Markup.IAddChild)content).AddChild(page);
            document.Pages.Add(content);
        }

        return document;
    }

    public void BeginPage(double widthMm, double heightMm)
    {
        if (_context is not null)
        {
            throw new InvalidOperationException("The previous page was not ended.");
        }

        _width = widthMm;
        _height = heightMm;
        _group = new DrawingGroup();
        _context = _group.Open();
        _clipDepth = 0;
    }

    public void PushClip(Bounds2 clipMm)
    {
        var a = Map(new Point2(clipMm.MinX, clipMm.MaxY));
        var b = Map(new Point2(clipMm.MaxX, clipMm.MinY));
        var clip = new RectangleGeometry(new Rect(a, b));
        clip.Freeze();
        Context.PushClip(clip);
        _clipDepth++;
    }

    public void PopClip()
    {
        if (_clipDepth == 0)
        {
            throw new InvalidOperationException("No clip to restore.");
        }

        Context.Pop();
        _clipDepth--;
    }

    public void Stroke(IReadOnlyList<PlotFigure> figures, PlotColor color, double widthMm)
    {
        ArgumentNullException.ThrowIfNull(figures);
        var brush = Brush(color);
        var pen = new Pen(brush, (widthMm > 0 ? widthMm : HairlineMm) * DipsPerMm)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        Context.DrawGeometry(null, pen, Geometry(figures, FillRule.Nonzero, filled: false));
    }

    public void Fill(IReadOnlyList<PlotFigure> figures, PlotColor color)
    {
        ArgumentNullException.ThrowIfNull(figures);
        if (figures.Count > 0)
        {
            Context.DrawGeometry(Brush(color), null, Geometry(figures, FillRule.EvenOdd, filled: true));
        }
    }

    public void FillGradient(IReadOnlyList<PlotFigure> figures, PlotGradient gradient)
    {
        ArgumentNullException.ThrowIfNull(figures);
        ArgumentNullException.ThrowIfNull(gradient);
        if (figures.Count == 0)
        {
            return;
        }

        var start = Color.FromRgb(gradient.Start.R, gradient.Start.G, gradient.Start.B);
        var end = Color.FromRgb(gradient.End.R, gradient.End.G, gradient.End.B);
        var from = Map(gradient.From);
        var to = Map(gradient.To);
        GradientBrush brush;
        if (gradient.Shape == GradientShape.Radial)
        {
            var r = (to - from).Length;
            brush = new RadialGradientBrush(end, start) { MappingMode = BrushMappingMode.Absolute, Center = from, GradientOrigin = from, RadiusX = r, RadiusY = r };
        }
        else
        {
            var stops = gradient.Shape == GradientShape.Cylinder
                ? new GradientStopCollection { new(start, 0), new(end, 0.5), new(start, 1) }
                : new GradientStopCollection { new(start, 0), new(end, 1) };
            brush = new LinearGradientBrush(stops) { MappingMode = BrushMappingMode.Absolute, StartPoint = from, EndPoint = to };
        }

        brush.Freeze();
        Context.DrawGeometry(brush, null, Geometry(figures, FillRule.EvenOdd, filled: true));
    }

    public void DrawImage(PlotRaster image, Point2 origin, Vector2 u, Vector2 v)
    {
        ArgumentNullException.ThrowIfNull(image);

        // Straight RGBA → BGRA for WPF.
        var src = image.Rgba.Span;
        var bgra = new byte[src.Length];
        for (var i = 0; i < src.Length; i += 4)
        {
            bgra[i] = src[i + 2];
            bgra[i + 1] = src[i + 1];
            bgra[i + 2] = src[i];
            bgra[i + 3] = src[i + 3];
        }

        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, bgra, image.Width * 4);
        bitmap.Freeze();
        var topLeft = Map(origin + v);
        var a = Map(origin + v + u) - topLeft;
        var b = Map(origin) - topLeft;
        var transform = new MatrixTransform(new Matrix(a.X, a.Y, b.X, b.Y, topLeft.X, topLeft.Y));
        transform.Freeze();
        Context.PushTransform(transform);
        Context.DrawImage(bitmap, new Rect(0, 0, 1, 1));
        Context.Pop();
    }

    public void EndPage()
    {
        while (_clipDepth > 0)
        {
            Context.Pop();
            _clipDepth--;
        }

        Context.Close();
        _context = null;
        _group!.Freeze();
        var page = new FixedPage { Width = _width * DipsPerMm, Height = _height * DipsPerMm, Background = Brushes.White };
        page.Children.Add(new DrawingHost(_group) { Width = page.Width, Height = page.Height });
        _pages.Add(page);
        _group = null;
    }

    private DrawingContext Context => _context ?? throw new InvalidOperationException("No page has been begun.");

    private Point Map(Point2 p) => new(p.X * DipsPerMm, (_height - p.Y) * DipsPerMm);

    private static SolidColorBrush Brush(PlotColor c)
    {
        var brush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    private StreamGeometry Geometry(IReadOnlyList<PlotFigure> figures, FillRule rule, bool filled)
    {
        var geometry = new StreamGeometry { FillRule = rule };
        using (var g = geometry.Open())
        {
            foreach (var f in figures)
            {
                g.BeginFigure(Map(f.Start), filled, f.Closed);
                foreach (var s in f.Segments)
                {
                    if (s.IsCurve)
                    {
                        g.BezierTo(Map(s.Control1), Map(s.Control2), Map(s.End), isStroked: true, isSmoothJoin: true);
                    }
                    else
                    {
                        g.LineTo(Map(s.End), isStroked: true, isSmoothJoin: true);
                    }
                }
            }
        }

        geometry.Freeze();
        return geometry;
    }

    /// <summary>Puts a vector drawing on a fixed page; the XPS serializer writes its geometry as paths.</summary>
    private sealed class DrawingHost(Drawing drawing) : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawingContext) => drawingContext.DrawDrawing(drawing);
    }
}
