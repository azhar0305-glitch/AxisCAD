using AxisCAD.Geometry;

namespace AxisCAD.Rendering;

/// <summary>A position on the canvas in device-independent pixels (DIPs), origin top-left, Y down.</summary>
public readonly record struct ScreenPoint(double X, double Y);

/// <summary>
/// Unrotated orthographic world↔screen transform (docs/ARCHITECTURE.md §4). <see cref="Scale"/> is DIPs per
/// drawing unit. DPI (DIP→pixel) is applied once by the renderer, never here.
/// </summary>
public readonly record struct ViewTransform(double CenterX, double CenterY, double Scale, double Width, double Height)
{
    public const double MinScale = 1e-9;
    public const double MaxScale = 1e9;

    public static ViewTransform Default(double width, double height) => new(0, 0, 1, width, height);

    public Point2 Center => new(CenterX, CenterY);

    public ScreenPoint WorldToScreen(Point2 p) =>
        new((Width / 2) + ((p.X - CenterX) * Scale), (Height / 2) - ((p.Y - CenterY) * Scale));

    public Point2 ScreenToWorld(ScreenPoint s) =>
        new(CenterX + ((s.X - (Width / 2)) / Scale), CenterY - ((s.Y - (Height / 2)) / Scale));

    /// <summary>Converts a screen distance (DIPs) into drawing units at this zoom.</summary>
    public double DipsToWorld(double dips) => dips / Scale;

    public Bounds2 VisibleWorld => Bounds2.FromPoints(ScreenToWorld(new ScreenPoint(0, Height)), ScreenToWorld(new ScreenPoint(Width, 0)));

    public ViewTransform WithViewport(double width, double height) =>
        this with { Width = Math.Max(1, width), Height = Math.Max(1, height) };

    /// <summary>Zooms by <paramref name="factor"/> keeping the world point under <paramref name="anchor"/> fixed.</summary>
    public ViewTransform ZoomAt(ScreenPoint anchor, double factor)
    {
        if (!(factor > 0) || !double.IsFinite(factor))
        {
            return this;
        }

        var world = ScreenToWorld(anchor);
        var scale = Math.Clamp(Scale * factor, MinScale, MaxScale);
        return this with
        {
            Scale = scale,
            CenterX = world.X - ((anchor.X - (Width / 2)) / scale),
            CenterY = world.Y + ((anchor.Y - (Height / 2)) / scale),
        };
    }

    /// <summary>Moves the view so content follows a pointer drag of (dx, dy) DIPs.</summary>
    public ViewTransform Pan(double dxDips, double dyDips) => this with
    {
        CenterX = CenterX - (dxDips / Scale),
        CenterY = CenterY + (dyDips / Scale),
    };

    /// <summary>
    /// Fits <paramref name="bounds"/> into the viewport with a margin on each side (fraction of the viewport). The bottom
    /// <paramref name="bottomInsetDips"/> of the viewport is left out (UI covering the canvas there, such as the floating
    /// command line); at most 60 % of the height is given up.
    /// </summary>
    public ViewTransform Fit(Bounds2 bounds, double margin = 0.05, double bottomInsetDips = 0)
    {
        if (bounds.IsEmpty)
        {
            return this;
        }

        var inset = double.IsFinite(bottomInsetDips) ? Math.Clamp(bottomInsetDips, 0, Height * 0.6) : 0;
        var usableW = Width * (1 - (2 * margin));
        var usableH = (Height - inset) * (1 - (2 * margin));
        var scale = Scale;
        if (bounds.Width > 0 || bounds.Height > 0)
        {
            var sx = bounds.Width > 0 ? usableW / bounds.Width : double.PositiveInfinity;
            var sy = bounds.Height > 0 ? usableH / bounds.Height : double.PositiveInfinity;
            scale = Math.Clamp(Math.Min(sx, sy), MinScale, MaxScale);
        }

        var c = bounds.Center;
        return this with { CenterX = c.X, CenterY = c.Y - (inset / 2 / scale), Scale = scale };
    }
}
