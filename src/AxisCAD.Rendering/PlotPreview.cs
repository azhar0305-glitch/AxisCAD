using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using SkiaSharp;

namespace AxisCAD.Rendering;

/// <summary>
/// Draws a <see cref="PlotPlan"/> for the plot dialog's preview (PRT-03): the page fitted into the control with a
/// shadow, the printable area dashed, and the plot content drawn through the same <see cref="PlotRenderer"/> as the
/// PDF and printer output, so the preview shows what will be printed rather than the screen rendering.
/// </summary>
public static class PlotPreview
{
    private const float MarginPx = 16;

    /// <summary>Renders the plan into a <paramref name="width"/> × <paramref name="height"/> pixel area.</summary>
    /// <returns>Pixels per paper millimetre used for the page.</returns>
    public static double Render(SKCanvas canvas, int width, int height, PlotPlan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(plan);
        canvas.Clear(new SKColor(0x6B, 0x6F, 0x76));
        var scale = Math.Min((width - (2 * MarginPx)) / plan.PageWidthMm, (height - (2 * MarginPx)) / plan.PageHeightMm);
        if (!(scale > 0))
        {
            return 0;
        }

        var left = (width - (plan.PageWidthMm * scale)) / 2;
        var top = (height - (plan.PageHeightMm * scale)) / 2;
        var target = new SkiaPlotTarget(canvas, left, top, scale, plan.Printable);
        PlotRenderer.Render(plan, target, cancellationToken);
        return scale;
    }
}

/// <summary>
/// An <see cref="IPlotTarget"/> on a Skia canvas: paper millimetres (origin lower left, Y up) map to pixels with the
/// page's top-left corner at (<c>left</c>, <c>top</c>). A zero width is drawn as a one-pixel hairline.
/// </summary>
public sealed class SkiaPlotTarget : IPlotTarget
{
    private readonly SKCanvas _canvas;
    private readonly double _left;
    private readonly double _top;
    private readonly double _scale;
    private readonly Bounds2? _printable;
    private double _pageHeight;
    private int _clipDepth;

    public SkiaPlotTarget(SKCanvas canvas, double left, double top, double pixelsPerMm, Bounds2? printable = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        _canvas = canvas;
        _left = left;
        _top = top;
        _scale = pixelsPerMm;
        _printable = printable;
    }

    public void BeginPage(double widthMm, double heightMm)
    {
        _pageHeight = heightMm;
        var page = Rect(new Bounds2(0, 0, widthMm, heightMm));
        using (var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 70), IsAntialias = true })
        {
            var s = page;
            s.Offset(4, 4);
            _canvas.DrawRect(s, shadow);
        }

        using (var white = new SKPaint { Color = SKColors.White })
        {
            _canvas.DrawRect(page, white);
        }

        if (_printable is { } p)
        {
            using var effect = SKPathEffect.CreateDash([4, 4], 0);
            using var dashed = new SKPaint
            {
                Color = new SKColor(0x9A, 0xA0, 0xA8),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 0,
                PathEffect = effect,
            };
            _canvas.DrawRect(Rect(p), dashed);
        }
    }

    public void PushClip(Bounds2 clipMm)
    {
        _canvas.Save();
        _clipDepth++;
        _canvas.ClipRect(Rect(clipMm), SKClipOperation.Intersect, antialias: false);
    }

    public void PopClip()
    {
        if (_clipDepth == 0)
        {
            throw new InvalidOperationException("No clip to restore.");
        }

        _canvas.Restore();
        _clipDepth--;
    }

    public void Stroke(IReadOnlyList<PlotFigure> figures, PlotColor color, double widthMm)
    {
        ArgumentNullException.ThrowIfNull(figures);
        using var path = BuildPath(figures);
        using var paint = new SKPaint
        {
            Color = new SKColor(color.R, color.G, color.B),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (float)Math.Max(widthMm * _scale, 0), // 0 = Skia hairline
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true,
        };
        _canvas.DrawPath(path, paint);
    }

    public void Fill(IReadOnlyList<PlotFigure> figures, PlotColor color)
    {
        ArgumentNullException.ThrowIfNull(figures);
        using var path = BuildPath(figures, SKPathFillType.EvenOdd);
        using var paint = new SKPaint { Color = new SKColor(color.R, color.G, color.B), Style = SKPaintStyle.Fill, IsAntialias = true };
        _canvas.DrawPath(path, paint);
    }

    public void FillGradient(IReadOnlyList<PlotFigure> figures, PlotGradient gradient)
    {
        ArgumentNullException.ThrowIfNull(figures);
        ArgumentNullException.ThrowIfNull(gradient);
        using var path = BuildPath(figures, SKPathFillType.EvenOdd);
        var start = new SKColor(gradient.Start.R, gradient.Start.G, gradient.Start.B);
        var end = new SKColor(gradient.End.R, gradient.End.G, gradient.End.B);
        var from = Map(gradient.From);
        var to = Map(gradient.To);
        using var shader = gradient.Shape switch
        {
            GradientShape.Radial => SKShader.CreateRadialGradient(from, Math.Max(1f, SKPoint.Distance(from, to)), [end, start], [0f, 1f], SKShaderTileMode.Clamp),
            GradientShape.Cylinder => SKShader.CreateLinearGradient(from, to, [start, end, start], [0f, 0.5f, 1f], SKShaderTileMode.Clamp),
            _ => SKShader.CreateLinearGradient(from, to, [start, end], [0f, 1f], SKShaderTileMode.Clamp),
        };
        using var paint = new SKPaint { Shader = shader, Style = SKPaintStyle.Fill, IsAntialias = true };
        _canvas.DrawPath(path, paint);
    }

    public void DrawImage(PlotRaster image, Point2 origin, Vector2 u, Vector2 v)
    {
        ArgumentNullException.ThrowIfNull(image);
        using var picture = ImageCache.ToSkImage(image);
        if (picture is null)
        {
            return;
        }

        _canvas.Save();
        _canvas.Concat(ImageCache.PixelMatrix(Map(origin + v), Map(origin + v + u), Map(origin), image.Width, image.Height));
        using var paint = new SKPaint { IsAntialias = true };
        _canvas.DrawImage(picture, 0, 0, new SKSamplingOptions(SKFilterMode.Linear), paint);
        _canvas.Restore();
    }

    public void EndPage()
    {
        while (_clipDepth > 0)
        {
            _canvas.Restore();
            _clipDepth--;
        }
    }

    private SKPoint Map(Point2 p) => new((float)(_left + (p.X * _scale)), (float)(_top + ((_pageHeight - p.Y) * _scale)));

    private SKRect Rect(Bounds2 b)
    {
        var a = Map(new Point2(b.MinX, b.MaxY));
        var c = Map(new Point2(b.MaxX, b.MinY));
        return new SKRect(a.X, a.Y, c.X, c.Y);
    }

    private SKPath BuildPath(IReadOnlyList<PlotFigure> figures, SKPathFillType fillType = SKPathFillType.Winding)
    {
        using var path = new SKPathBuilder { FillType = fillType };
        foreach (var f in figures)
        {
            path.MoveTo(Map(f.Start));
            foreach (var s in f.Segments)
            {
                if (s.IsCurve)
                {
                    path.CubicTo(Map(s.Control1), Map(s.Control2), Map(s.End));
                }
                else
                {
                    path.LineTo(Map(s.End));
                }
            }

            if (f.Closed)
            {
                path.Close();
            }
        }

        return path.Detach();
    }
}
