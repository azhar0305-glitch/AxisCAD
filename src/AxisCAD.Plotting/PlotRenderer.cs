using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Plotting;

/// <summary>One path segment in paper millimetres: a straight line, or a cubic Bézier with two control points.</summary>
public readonly record struct PlotSegment(Point2 Control1, Point2 Control2, Point2 End, bool IsCurve)
{
    public static PlotSegment Line(Point2 end) => new(end, end, end, false);

    public static PlotSegment Cubic(Point2 c1, Point2 c2, Point2 end) => new(c1, c2, end, true);
}

/// <summary>A connected run of segments; a closed figure returns to its start.</summary>
public sealed record PlotFigure(Point2 Start, IReadOnlyList<PlotSegment> Segments, bool Closed);

/// <summary>A gradient fill on paper (D-050): shape, axis in paper millimetres, and the two inks.</summary>
public sealed record PlotGradient(GradientShape Shape, Point2 From, Point2 To, PlotColor Start, PlotColor End);

/// <summary>Decoded image pixels for plotting (D-051): rows from the top, four bytes per pixel (R, G, B, unpremultiplied alpha).</summary>
public sealed class PlotRaster
{
    public PlotRaster(int width, int height, ReadOnlyMemory<byte> rgba)
    {
        if (width <= 0 || height <= 0 || rgba.Length != (long)width * height * 4)
        {
            throw new ArgumentException("The pixel buffer does not match the image size.", nameof(rgba));
        }

        Width = width;
        Height = height;
        Rgba = rgba;
    }

    public int Width { get; }

    public int Height { get; }

    public ReadOnlyMemory<byte> Rgba { get; }

    /// <summary>True when some pixel is not fully opaque.</summary>
    public bool HasAlpha
    {
        get
        {
            var span = Rgba.Span;
            for (var i = 3; i < span.Length; i += 4)
            {
                if (span[i] != 255)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>
/// A device-neutral vector output (PDF writer, printer, preview). Coordinates are paper millimetres with the origin
/// at the lower-left corner of the page and Y up; each target converts to its own units exactly once.
/// Strokes use round caps and joins (a zero-length figure prints as a dot); fills are even-odd.
/// </summary>
public interface IPlotTarget
{
    void BeginPage(double widthMm, double heightMm);

    /// <summary>Further drawing is limited to the intersection with <paramref name="clipMm"/> until <see cref="PopClip"/>.</summary>
    void PushClip(Bounds2 clipMm);

    void PopClip();

    /// <summary>Strokes the figures. A width of 0 is a hairline (the thinnest line the device draws).</summary>
    void Stroke(IReadOnlyList<PlotFigure> figures, PlotColor color, double widthMm);

    void Fill(IReadOnlyList<PlotFigure> figures, PlotColor color);

    /// <summary>Fills the figures (even-odd) with a gradient. Default: the start ink, for targets without gradients.</summary>
    void FillGradient(IReadOnlyList<PlotFigure> figures, PlotGradient gradient) => Fill(figures, gradient.Start);

    /// <summary>
    /// Draws an image into the parallelogram with lower-left corner <paramref name="origin"/>, bottom edge
    /// <paramref name="u"/> and left edge <paramref name="v"/> (paper millimetres). Default: nothing.
    /// </summary>
    void DrawImage(PlotRaster image, Point2 origin, Vector2 u, Vector2 v)
    {
    }

    void EndPage();
}

/// <summary>
/// Draws a <see cref="PlotPlan"/> to an <see cref="IPlotTarget"/> as vectors: lines stay lines, arcs and ellipses
/// become cubic Béziers (at most 45° per piece, radial error below 5e-6 of the radius), text is the stroke font's
/// line paths, hatches are filled regions or line paths. Objects on hidden, frozen or non-plotting layers are left
/// out. Consecutive strokes with the same ink and weight are merged into one path; drawing order is kept.
/// </summary>
public sealed class PlotRenderer
{
    private const double MaxBezierSweep = Math.PI / 4;
    private readonly IPlotTarget _target;
    private readonly PlotPlan _plan;
    private readonly Dictionary<LayerId, Layer> _layers;
    private readonly List<PlotFigure> _batch = [];
    private PlotColor _batchColor;
    private double _batchWidth = -1;
    private int _sinceCheck;
    private CancellationToken _cancel;
    private Dictionary<LayerId, double[]> _patterns = [];
    private Bounds2? _dashClip;
    private bool _paperPatterns;
    private Bounds2 _area;
    private readonly List<Curve2> _chain = [];
    private readonly List<Curve2> _pieces = [];

    /// <summary>Below this length on paper (mm) a dash pattern is plotted continuous: the dashes would not read.</summary>
    public const double MinPatternPaperMm = 0.5;

    /// <summary>Most dash pieces plotted for one object; beyond that it is plotted continuous.</summary>
    public const int MaxDashPieces = 200_000;

    private PlotRenderer(PlotPlan plan, IPlotTarget target)
    {
        _plan = plan;
        _target = target;
        _layers = plan.State.Layers.ToDictionary(l => l.Id);
    }

    /// <summary>Objects drawn (after layer filtering), for diagnostics and tests.</summary>
    public int DrawnObjects { get; private set; }

    public static int Render(PlotPlan plan, IPlotTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(target);
        var r = new PlotRenderer(plan, target) { _cancel = cancellationToken };
        r.Run();
        return r.DrawnObjects;
    }

    private void Run()
    {
        _cancel.ThrowIfCancellationRequested();
        _target.BeginPage(_plan.PageWidthMm, _plan.PageHeightMm);
        _target.PushClip(_plan.Printable);
        foreach (var item in _plan.Items)
        {
            switch (item)
            {
                case PlotModelView view:
                    Flush();
                    UsePatterns(ModelUnitsPerMm(view), view.ModelToPaper, view.ModelArea);
                    _paperPatterns = false;
                    _area = view.ModelArea;
                    _target.PushClip(view.Clip);
                    foreach (var e in SpatialIndex.ForModel(_plan.State).Query(view.ModelArea))
                    {
                        DrawEntity(e, view.ModelToPaper);
                    }

                    Flush();
                    _target.PopClip();
                    break;
                case PlotPaperEntity paper:
                    if (!_paperPatterns)
                    {
                        UsePatterns(_plan.State.LinetypeScale, Transform2.Identity, null);
                        _paperPatterns = true;
                        _area = new Bounds2(0, 0, _plan.PageWidthMm, _plan.PageHeightMm);
                    }

                    DrawEntity(paper.Entity, Transform2.Identity);
                    break;
            }
        }

        Flush();
        _target.PopClip();
        _target.EndPage();
    }

    private void DrawEntity(Entity e, Transform2 t)
    {
        if (++_sinceCheck >= 256)
        {
            _sinceCheck = 0;
            _cancel.ThrowIfCancellationRequested();
        }

        if (!Plots(e.LayerId, out _))
        {
            return;
        }

        DrawnObjects++;
        if (e is ConstructionLineEntity cl)
        {
            // Only the part on the sheet is output, so paper coordinates stay small and exact.
            if (cl.ClipTo(_area) is { } part)
            {
                _chain.Add(Curve2.Segment(part.From, part.To));
                if (_patterns.GetValueOrDefault(cl.LayerId) is { } pattern)
                {
                    StrokeChain(pattern, t, cl.Color, cl.LayerId);
                }
                else
                {
                    Stroke(Figure(_chain[0], t), cl.Color, cl.LayerId);
                    _chain.Clear();
                }
            }

            return;
        }

        if (e is PointEntity p)
        {
            Stroke(new PlotFigure(t.Apply(p.Location), [PlotSegment.Line(t.Apply(p.Location))], false), p.Color, p.LayerId);
            return;
        }

        if (e is LineEntity or CircleEntity or ArcEntity or EllipseEntity or PolylineEntity
            && _patterns.GetValueOrDefault(e.LayerId) is { } dashes)
        {
            _chain.AddRange(e.Curves());
            StrokeChain(dashes, t, e.Color, e.LayerId);
            return;
        }

        double[]? chainPattern = null;
        CurvePart? chainHead = null;
        foreach (var part in e.Display())
        {
            if (part is CurvePart { IgnoreLinetype: false } cp && _patterns.GetValueOrDefault(cp.Layer) is { } pattern)
            {
                var connected = chainHead is { } head && head.Layer == cp.Layer && head.Color == cp.Color
                    && _chain[^1].End.DistanceTo(cp.Curve.Start) <= 1e-9 * Math.Max(1, Math.Abs(cp.Curve.Start.X) + Math.Abs(cp.Curve.Start.Y));
                if (!connected)
                {
                    if (chainHead is { } done)
                    {
                        StrokeChain(chainPattern!, t, done.Color, done.Layer);
                    }

                    chainHead = cp;
                    chainPattern = pattern;
                }

                _chain.Add(cp.Curve);
                continue;
            }

            if (chainHead is { } pending)
            {
                StrokeChain(chainPattern!, t, pending.Color, pending.Layer);
                chainHead = null;
            }

            switch (part)
            {
                case StrokePart s when s.Points.Count > 0:
                    {
                        var segs = new PlotSegment[Math.Max(1, s.Points.Count - 1)];
                        for (var i = 1; i < s.Points.Count; i++)
                        {
                            segs[i - 1] = PlotSegment.Line(t.Apply(s.Points[i]));
                        }

                        if (s.Points.Count == 1)
                        {
                            segs[0] = PlotSegment.Line(t.Apply(s.Points[0]));
                        }

                        Stroke(new PlotFigure(t.Apply(s.Points[0]), segs, s.Closed), s.Color, s.Layer);
                        break;
                    }

                case CurvePart c:
                    Stroke(Figure(c.Curve, t), c.Color, c.Layer);
                    break;
                case FillPart f:
                    FillLoops(f, t);
                    break;
                case MaskPart m:
                    FillLoops(new FillPart([m.Loop], m.Color, m.Layer), t, PlotColor.White);
                    break;
                case ImagePart img:
                    DrawImage(img, t);
                    break;
                case PointPart pt:
                    Stroke(new PlotFigure(t.Apply(pt.Location), [PlotSegment.Line(t.Apply(pt.Location))], false), pt.Color, pt.Layer);
                    break;
            }
        }

        if (chainHead is { } last)
        {
            StrokeChain(chainPattern!, t, last.Color, last.Layer);
        }
    }

    /// <summary>
    /// Pattern units per millimetre for a model view: a model plot uses the drawing's own scaling (as on screen in
    /// model space); a layout viewport sizes dashes on paper, divided by its scale (D-032).
    /// </summary>
    private double ModelUnitsPerMm(PlotModelView view)
    {
        var state = _plan.State;
        if (_plan.PaperPerUnit is not null || !view.ModelToPaper.TryGetUniformScale(1e-9, out var paperPerUnit) || !(paperPerUnit > 0))
        {
            return Linetypes.ModelUnitsPerMm(state.Units, state.LinetypeScale);
        }

        return state.LinetypeScale / paperPerUnit;
    }

    /// <summary>Prepares the dash patterns (in the coordinates of the entities about to be drawn) for each layer.</summary>
    private void UsePatterns(double unitsPerMm, Transform2 toPaper, Bounds2? clip)
    {
        _dashClip = clip;
        _patterns = [];
        var paperPerUnit = toPaper.TryGetUniformScale(1e-9, out var s) ? s : 1;
        foreach (var layer in _plan.State.Layers)
        {
            var pattern = Linetypes.Resolve(layer.Linetype);
            if (!pattern.IsContinuous && pattern.PeriodMm * unitsPerMm * paperPerUnit >= MinPatternPaperMm)
            {
                _patterns[layer.Id] = pattern.Scaled(unitsPerMm);
            }
        }
    }

    /// <summary>Strokes the collected chain dashed (continuous if there would be too many dashes), then clears it.</summary>
    private void StrokeChain(double[] pattern, Transform2 t, CadColor color, LayerId layer)
    {
        _pieces.Clear();
        var dashed = LinetypeDasher.TryDash(_chain, pattern, _dashClip, MaxDashPieces, _pieces);
        foreach (var piece in dashed ? _pieces : _chain)
        {
            Stroke(Figure(piece, t), color, layer);
        }

        _chain.Clear();
    }

    private bool Plots(LayerId id, out Layer layer)
    {
        layer = _layers.GetValueOrDefault(id)!;
        return layer is { IsDisplayed: true, IsPlottable: true };
    }

    private (PlotColor Color, double Width) Ink(CadColor color, LayerId layerId)
    {
        var layer = _layers[layerId];
        var resolved = color.Kind is CadColorKind.ByLayer or CadColorKind.ByBlock ? layer.Color : color;
        return _plan.Profile.Resolve(resolved, layer.LineWeightMm);
    }

    private void Stroke(PlotFigure figure, CadColor color, LayerId layer)
    {
        if (!Plots(layer, out _))
        {
            return;
        }

        var (ink, width) = Ink(color, layer);
        if (ink != _batchColor || !width.Equals(_batchWidth) || _batch.Count >= 4096)
        {
            Flush();
            _batchColor = ink;
            _batchWidth = width;
        }

        _batch.Add(figure);
    }

    /// <summary>Fills the loops in their ink, or in <paramref name="paper"/> for a mask (the paper colour).</summary>
    private void FillLoops(FillPart fill, Transform2 t, PlotColor? paper = null)
    {
        if (!Plots(fill.Layer, out _))
        {
            return;
        }

        Flush();
        var ink = paper ?? Ink(fill.Color, fill.Layer).Color;
        PlotGradient? gradient = null;
        if (paper is null && fill.Gradient is { } g)
        {
            var end = _plan.Profile.Resolve(g.EndColor, _layers[fill.Layer].LineWeightMm).Color;
            gradient = new PlotGradient(g.Shape, t.Apply(g.From), t.Apply(g.To), ink, end);
        }

        var figures = new List<PlotFigure>(fill.Loops.Count);
        foreach (var loop in fill.Loops)
        {
            var segs = new List<PlotSegment>();
            Point2? start = null;
            foreach (var piece in loop.Pieces)
            {
                var f = Figure(piece, t);
                start ??= f.Start;
                if (segs.Count > 0 || f.Start != start)
                {
                    segs.Add(PlotSegment.Line(f.Start));
                }

                segs.AddRange(f.Segments);
            }

            if (start is { } s0)
            {
                figures.Add(new PlotFigure(s0, segs, true));
            }
        }

        if (gradient is not null)
        {
            _target.FillGradient(figures, gradient);
        }
        else
        {
            _target.Fill(figures, ink);
        }
    }

    /// <summary>An attached image: its pixels when the plan can load them; a missing image plots nothing (its frame is a separate part).</summary>
    private void DrawImage(ImagePart image, Transform2 t)
    {
        if (!Plots(image.Layer, out _))
        {
            return;
        }

        if (_plan.Images?.Invoke(image.Path) is not { } raster)
        {
            // As on screen: a missing picture prints as a crossed box, so the gap is not mistaken for a blank area.
            var a = t.Apply(image.Origin);
            var b = t.Apply(image.Origin + image.U);
            var c = t.Apply(image.Origin + image.U + image.V);
            var d = t.Apply(image.Origin + image.V);
            Stroke(new PlotFigure(a, [PlotSegment.Line(b), PlotSegment.Line(c), PlotSegment.Line(d)], true), image.Color, image.Layer);
            Stroke(new PlotFigure(a, [PlotSegment.Line(c)], false), image.Color, image.Layer);
            Stroke(new PlotFigure(b, [PlotSegment.Line(d)], false), image.Color, image.Layer);
            return;
        }

        Flush();
        _target.DrawImage(raster, t.Apply(image.Origin), t.Apply(image.U), t.Apply(image.V));
    }

    private void Flush()
    {
        if (_batch.Count > 0)
        {
            _target.Stroke([.. _batch], _batchColor, _batchWidth);
            _batch.Clear();
        }
    }

    /// <summary>A model curve as a paper figure: the transform is applied to end and control points (exact for affine maps).</summary>
    public static PlotFigure Figure(Curve2 curve, Transform2 t)
    {
        switch (curve.Kind)
        {
            case CurveKind.Segment:
                return new PlotFigure(t.Apply(curve.Start), [PlotSegment.Line(t.Apply(curve.End))], false);
            case CurveKind.Circle:
                {
                    var a = curve.Arc;
                    var e = new Ellipse2(a.Center, new Vector2(a.Radius, 0), 1, 0, Angles.TwoPi);
                    return EllipseFigure(e, t, closed: true);
                }

            case CurveKind.Arc:
                {
                    var a = curve.Arc;
                    var e = new Ellipse2(a.Center, new Vector2(a.Radius, 0), 1, a.StartAngle, a.Sweep);
                    var f = EllipseFigure(e, t, closed: false);

                    // Keep the stored end points exactly (they may come from polyline vertices).
                    var segs = f.Segments.ToArray();
                    var last = segs[^1];
                    segs[^1] = last with { End = t.Apply(curve.End) };
                    return new PlotFigure(t.Apply(curve.Start), segs, false);
                }

            default:
                return EllipseFigure(curve.Ellipse, t, closed: curve.Ellipse.IsFull);
        }
    }

    /// <summary>
    /// Cubic Bézier pieces of an elliptical arc P(θ) = C + M cos θ + m sin θ: each piece of sweep φ uses control
    /// points P ± (4/3)·tan(φ/4)·P′, the affine image of the standard circular-arc construction.
    /// </summary>
    private static PlotFigure EllipseFigure(Ellipse2 e, Transform2 t, bool closed)
    {
        var n = Math.Max(1, (int)Math.Ceiling(Math.Abs(e.Sweep) / MaxBezierSweep - 1e-9));
        var phi = e.Sweep / n;
        var k = 4.0 / 3.0 * Math.Tan(phi / 4);
        var segs = new PlotSegment[n];
        var a = e.StartParam;
        var p0 = e.PointAtParam(a);
        for (var i = 0; i < n; i++)
        {
            var b = e.StartParam + (e.Sweep * (i + 1) / n);
            var p3 = e.PointAtParam(b);
            var c1 = p0 + (e.DerivativeAt(a) * k);
            var c2 = p3 - (e.DerivativeAt(b) * k);
            segs[i] = PlotSegment.Cubic(t.Apply(c1), t.Apply(c2), t.Apply(p3));
            a = b;
            p0 = p3;
        }

        return new PlotFigure(t.Apply(e.PointAtParam(e.StartParam)), segs, closed);
    }
}
