using AxisCAD.Geometry;
using AxisCAD.Model;
using SkiaSharp;

namespace AxisCAD.Rendering;

/// <summary>Selection rubber band in screen DIPs. Crossing (right-to-left) is drawn dashed.</summary>
public readonly record struct SelectionWindow(ScreenPoint From, ScreenPoint To, bool Crossing);

/// <summary>Object snap marker shapes; each kind has a distinct outline so it is not identified by colour alone.</summary>
public enum SnapMarkerShape
{
    Square,
    Triangle,
    Circle,
    Diamond,
    Cross,
    Perpendicular,
    Hourglass,
    CircleCross,

    /// <summary>A circle with a line touching its top (tangent).</summary>
    CircleTangent,

    /// <summary>Two offset squares (insertion point).</summary>
    Insertion,

    /// <summary>A square with a dot (centroid of a closed shape).</summary>
    SquareDot,

    /// <summary>A square with a cross (apparent intersection).</summary>
    SquareCross,

    /// <summary>A short line with a dot beyond its end (extension).</summary>
    Extension,

    /// <summary>Two slanted parallel strokes.</summary>
    Parallel,
}

/// <summary>A snap marker at an exact model point.</summary>
public readonly record struct SnapMarker(Point2 Location, SnapMarkerShape Shape);

/// <summary>Everything needed to draw one frame. Geometry is double; floats appear only at the Skia boundary.</summary>
public sealed record RenderFrame
{
    public required ViewTransform View { get; init; }

    /// <summary>Pixels per DIP for the target surface (e.g. 1.25 at 125 % scaling).</summary>
    public required float DpiScale { get; init; }

    public required DrawingState State { get; init; }
    public required RenderTheme Theme { get; init; }
    public IReadOnlySet<EntityId> Selected { get; init; } = new HashSet<EntityId>();
    public IReadOnlyList<Entity> PreviewEntities { get; init; } = [];
    public IReadOnlyList<(Point2 From, Point2 To)> PreviewGuides { get; init; } = [];
    public ScreenPoint? Cursor { get; init; }

    /// <summary>Crosshair arm length as a percentage of the view's larger side, 1 to 100; 100 reaches the edges (D-060).</summary>
    public int CrosshairSizePercent { get; init; } = 100;

    /// <summary>Show the X/Y axis icon: at the origin when it fits there, otherwise at the lower-left corner (D-060).</summary>
    public bool ShowAxisIcon { get; init; }
    public bool ShowPickbox { get; init; }
    public double PickboxDips { get; init; } = 8;
    public bool ShowGrid { get; init; } = true;
    public bool ShowAxes { get; init; } = true;
    public SelectionWindow? Window { get; init; }
    public SnapMarker? Snap { get; init; }

    /// <summary>Tracking guides from an origin through a point, each drawn dashed to the edge of the view (polar or object snap tracking).</summary>
    public IReadOnlyList<(Point2 Origin, Point2 Through)> TrackingRays { get; init; } = [];

    /// <summary>Points picked up for object snap tracking, marked with a small cross (D-048).</summary>
    public IReadOnlyList<Point2> TrackedPoints { get; init; } = [];

    /// <summary>The two axis angles (radians) of the isometric plane when isometric drafting is on: the grid and crosshair follow them (D-048).</summary>
    public (double First, double Second)? IsometricAxes { get; init; }

    /// <summary>Grip points of the selection (model coordinates) and the index of the active grip, if any.</summary>
    public IReadOnlyList<Point2> Grips { get; init; } = [];

    public int? HotGrip { get; init; }

    public double GripDips { get; init; } = 8;

    /// <summary>Draw layer lineweights at their physical width (a display preference); off draws hairlines.</summary>
    public bool ShowLineweights { get; init; }

    /// <summary>Draw constraint markers and dimensional constraint labels (D-054). Never plotted.</summary>
    public bool ShowConstraints { get; init; }

    /// <summary>Formats a dimensional constraint's value for its label (lengths in drawing units, angles in radians).</summary>
    public Func<double, bool, string>? FormatConstraintValue { get; init; }
}

/// <summary>Draws the model canvas with SkiaSharp. Owns and disposes its native paint objects.</summary>
public sealed class SceneRenderer : IDisposable
{
    /// <summary>Maximum chord deviation for arc tessellation, in DIPs.</summary>
    public const double ArcChordToleranceDips = 0.25;

    /// <summary>Opacity of objects on locked layers (they stay visible but read as not editable).</summary>
    public const byte LockedLayerAlpha = 128;

    private readonly SKPaint _stroke = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1 };
    private readonly SKPaint _grid = new() { Style = SKPaintStyle.Stroke, IsAntialias = false, StrokeWidth = 1 };
    private readonly SKPaint _fill = new() { Style = SKPaintStyle.Fill, IsAntialias = false };
    private readonly SKPathEffect _dash = SKPathEffect.CreateDash([6f, 4f], 0);
    private readonly SKPathEffect _selectionDash = SKPathEffect.CreateDash([5f, 3f], 0);
    private bool _disposed;

    /// <summary>Entities drawn in the last frame after culling (diagnostics).</summary>
    public int LastDrawnEntityCount { get; private set; }

    public void Render(SKCanvas canvas, RenderFrame frame)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(frame);
        ObjectDisposedException.ThrowIf(_disposed, this);

        canvas.Save();
        LastDrawnEntityCount = 0;
        try
        {
            canvas.Clear(frame.Theme.Background);
            canvas.Scale(frame.DpiScale); // DIP → pixel, applied exactly once
            var view = frame.View;
            if (frame.State.ActiveLayout is { } layout)
            {
                // Paper space: the sheet at 1:1 millimetres, viewports showing the model, then paper objects.
                DrawSheet(canvas, view, layout.Page);
                DrawViewports(canvas, frame);
                DrawEntities(canvas, frame, view, SpatialIndex.For(frame.State), RenderTheme.Paper, selectable: true, frame.State.LinetypeScale);
            }
            else
            {
                if (frame.ShowGrid)
                {
                    if (frame.IsometricAxes is not null)
                    {
                        DrawIsometricGrid(canvas, view, frame.Theme);
                    }
                    else
                    {
                        DrawGrid(canvas, view, frame.Theme);
                    }
                }

                if (frame.ShowAxes)
                {
                    DrawAxes(canvas, view, frame.Theme);
                }

                DrawEntities(canvas, frame, view, SpatialIndex.For(frame.State), frame.Theme, selectable: true, Linetypes.ModelUnitsPerMm(frame.State.Units, frame.State.LinetypeScale));
                if (frame.ShowAxisIcon)
                {
                    DrawAxisIcon(canvas, view, frame.Theme);
                }
            }

            if (frame.ShowConstraints)
            {
                ConstraintOverlay.Draw(canvas, frame, _stroke, _dash);
            }

            DrawGrips(canvas, frame);
            DrawTracking(canvas, frame);
            DrawPreview(canvas, frame);
            DrawWindow(canvas, frame);
            DrawCursor(canvas, frame);
            DrawSnap(canvas, frame);
        }
        finally
        {
            canvas.Restore();
        }
    }

    private void DrawGrid(SKCanvas canvas, ViewTransform view, RenderTheme theme)
    {
        var minor = GridSpacing.Choose(view.Scale, 12);
        var major = GridSpacing.MajorFor(minor);
        DrawGridLines(canvas, view, minor, theme.GridMinor);
        DrawGridLines(canvas, view, major, theme.GridMajor);
    }

    private void DrawGridLines(SKCanvas canvas, ViewTransform view, double spacing, SKColor color)
    {
        var visible = view.VisibleWorld;
        var first = Math.Ceiling(visible.MinX / spacing);
        var last = Math.Floor(visible.MaxX / spacing);
        var firstY = Math.Ceiling(visible.MinY / spacing);
        var lastY = Math.Floor(visible.MaxY / spacing);
        if (last - first > 2000 || lastY - firstY > 2000)
        {
            return; // safety bound; GridSpacing keeps lines ≥12 DIPs apart so this should not trigger
        }

        _grid.Color = color;
        var h = (float)view.Height;
        var w = (float)view.Width;
        for (var i = first; i <= last; i++)
        {
            var x = (float)((view.Width / 2) + (((i * spacing) - view.CenterX) * view.Scale));
            canvas.DrawLine(x, 0, x, h, _grid);
        }

        for (var j = firstY; j <= lastY; j++)
        {
            var y = (float)((view.Height / 2) - (((j * spacing) - view.CenterY) * view.Scale));
            canvas.DrawLine(0, y, w, y, _grid);
        }
    }

    /// <summary>
    /// The isometric grid (D-048): lines at 30°, 90° and 150° through the points i·u + j·v (u at 30°, v at 150°, both one
    /// grid step long), the lattice isometric grid snap uses. Each family is spaced step·√3/2 apart.
    /// </summary>
    private void DrawIsometricGrid(SKCanvas canvas, ViewTransform view, RenderTheme theme)
    {
        var minor = GridSpacing.Choose(view.Scale, 16);
        var major = GridSpacing.MajorFor(minor);
        DrawIsometricLines(canvas, view, minor, theme.GridMinor);
        DrawIsometricLines(canvas, view, major, theme.GridMajor);
    }

    private void DrawIsometricLines(SKCanvas canvas, ViewTransform view, double step, SKColor color)
    {
        var visible = view.VisibleWorld;
        var gap = step * Math.Sqrt(3) / 2;
        var reach = visible.Width + visible.Height;
        var center = new Point2((visible.MinX + visible.MaxX) / 2, (visible.MinY + visible.MaxY) / 2);
        _grid.Color = color;
        foreach (var degrees in new[] { 30.0, 90, 150 })
        {
            var angle = degrees * Math.PI / 180;
            var dir = new Vector2(Math.Cos(angle), Math.Sin(angle));
            var normal = new Vector2(-dir.Y, dir.X);

            // Lines n·p = k·gap; only those crossing the view.
            var c = normal.Dot(center - Point2.Origin);
            var half = reach / 2;
            var first = Math.Ceiling((c - half) / gap);
            var last = Math.Floor((c + half) / gap);
            if (last - first > 2000)
            {
                return; // safety bound, as for the square grid
            }

            for (var k = first; k <= last; k++)
            {
                var foot = Point2.Origin + (normal * (k * gap));
                var along = dir.Dot(center - foot);
                var a = view.WorldToScreen(foot + (dir * (along - reach)));
                var b = view.WorldToScreen(foot + (dir * (along + reach)));
                canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, _grid);
            }
        }
    }

    private void DrawAxes(SKCanvas canvas, ViewTransform view, RenderTheme theme)
    {
        var o = view.WorldToScreen(Point2.Origin);
        _grid.Color = theme.AxisX;
        if (o.Y >= 0 && o.Y <= view.Height)
        {
            canvas.DrawLine(0, (float)o.Y, (float)view.Width, (float)o.Y, _grid);
        }

        _grid.Color = theme.AxisY;
        if (o.X >= 0 && o.X <= view.Width)
        {
            canvas.DrawLine((float)o.X, 0, (float)o.X, (float)view.Height, _grid);
        }
    }

    /// <summary>
    /// Visible entities come from the spatial index in draw order. Consecutive entities with the same colour
    /// are stroked as one path (same pixels, far fewer draw calls); selected entities are drawn last, on top.
    /// </summary>
    private void DrawEntities(SKCanvas canvas, RenderFrame frame, ViewTransform view, SpatialIndex index, RenderTheme theme, bool selectable, double unitsPerMm)
    {
        var visible = view.VisibleWorld.Inflate(view.DipsToWorld(4));
        var drawn = 0;
        var layers = frame.State.Layers.ToDictionary(l => l.Id);
        var patterns = DashPatterns(frame.State.Layers, view, unitsPerMm);
        var widths = frame.ShowLineweights ? LineweightWidths(frame.State.Layers, frame.DpiScale) : new Dictionary<LayerId, float>();
        var selected = new List<Entity>();
        var chain = new List<Curve2>();
        var pieces = new List<Curve2>();
        var batch = new SKPathBuilder();
        try
        {
            Pen? batchPen = null;
            var batchSize = 0;
            foreach (var e in index.Query(visible))
            {
                var layer = layers.GetValueOrDefault(e.LayerId);
                if (layer is not { IsDisplayed: true })
                {
                    continue;
                }

                drawn++;
                if (selectable && frame.Selected.Contains(e.Id))
                {
                    selected.Add(e);
                    continue;
                }

                if (!IsPrimitive(e))
                {
                    // Composite geometry (text, dimensions, hatches, inserts): each part has its own colour and layer.
                    // Connected curve parts on a dashed layer are collected into one chain so the pattern runs on.
                    double[]? chainPattern = null;
                    LayerId chainLayer = default;
                    foreach (var part in e.Display())
                    {
                        var partLayer = part.Layer == e.LayerId ? layer : layers.GetValueOrDefault(part.Layer);
                        if (partLayer is not { IsDisplayed: true })
                        {
                            continue;
                        }

                        var partPen = new Pen(Faded(ResolveColor(part.Color, partLayer, theme), partLayer, part.Transparency ?? e.Transparency), widths.GetValueOrDefault(part.Layer, ModelStrokeWidth));
                        if (part is CurvePart { IgnoreLinetype: false } cp && patterns.GetValueOrDefault(part.Layer) is { } pattern)
                        {
                            var connected = chain.Count > 0 && chainLayer == part.Layer && partPen == batchPen
                                && chain[^1].End.DistanceTo(cp.Curve.Start) <= view.DipsToWorld(0.01);
                            if (!connected)
                            {
                                AppendChain(batch, view, chain, chainPattern, visible, pieces);
                                if (partPen != batchPen || batchSize >= MaxBatch)
                                {
                                    Flush(canvas, batch, batchPen);
                                    batchPen = partPen;
                                    batchSize = 0;
                                }

                                chainPattern = pattern;
                                chainLayer = part.Layer;
                                batchSize++;
                            }

                            chain.Add(cp.Curve);
                            continue;
                        }

                        AppendChain(batch, view, chain, chainPattern, visible, pieces);
                        if (part is MaskPart mask)
                        {
                            Flush(canvas, batch, batchPen);
                            batchSize = 0;
                            DrawFill(canvas, view, new FillPart([mask.Loop], mask.Color, mask.Layer), theme.Background);
                            continue;
                        }

                        if (part is ImagePart image)
                        {
                            Flush(canvas, batch, batchPen);
                            batchSize = 0;
                            DrawImage(canvas, view, image, partPen.Color);
                            continue;
                        }

                        if (part is FillPart fill)
                        {
                            Flush(canvas, batch, batchPen);
                            batchSize = 0;
                            DrawFill(canvas, view, fill, partPen.Color);
                            continue;
                        }

                        if (partPen != batchPen || batchSize >= MaxBatch)
                        {
                            Flush(canvas, batch, batchPen);
                            batchPen = partPen;
                            batchSize = 0;
                        }

                        AppendPart(batch, view, part);
                        batchSize++;
                    }

                    AppendChain(batch, view, chain, chainPattern, visible, pieces);
                    continue;
                }

                var color = new Pen(Faded(ResolveColor(e, layer, theme), layer, e.Transparency), widths.GetValueOrDefault(e.LayerId, ModelStrokeWidth));
                if (color != batchPen || batchSize >= MaxBatch)
                {
                    Flush(canvas, batch, batchPen);
                    batchPen = color;
                    batchSize = 0;
                }

                if (e is not PointEntity && patterns.GetValueOrDefault(e.LayerId) is { } dashes)
                {
                    chain.AddRange(e.Curves());
                    AppendChain(batch, view, chain, dashes, visible, pieces);
                }
                else
                {
                    AppendEntity(batch, view, e);
                }

                batchSize++;
            }

            Flush(canvas, batch, batchPen);
            if (selected.Count > 0)
            {
                _stroke.PathEffect = _selectionDash;
                foreach (var e in selected)
                {
                    AppendAny(batch, view, e);
                }

                Flush(canvas, batch, new Pen(theme.Selection, SelectionStrokeWidth));
            }
        }
        finally
        {
            batch.Dispose();
            _stroke.PathEffect = null;
            _stroke.StrokeWidth = 1;
        }

        LastDrawnEntityCount += drawn;
    }

    /// <summary>The page in paper millimetres: white sheet with a shadow, and the printable area dashed.</summary>
    private void DrawSheet(SKCanvas canvas, ViewTransform view, PageSetup page)
    {
        var sheet = ScreenRect(view, page.PageBounds);
        _fill.Color = new SKColor(0, 0, 0, 0x50);
        canvas.DrawRect(SKRect.Create(sheet.Left + 4, sheet.Top + 4, sheet.Width, sheet.Height), _fill);
        _fill.Color = RenderTheme.Paper.Background;
        canvas.DrawRect(sheet, _fill);
        _stroke.Color = RenderTheme.Paper.GridMajor;
        _stroke.StrokeWidth = 1;
        _stroke.PathEffect = _dash;
        canvas.DrawRect(ScreenRect(view, page.PrintableBounds), _stroke);
        _stroke.PathEffect = null;
    }

    /// <summary>Each viewport shows model space through its frame: model → paper → screen, clipped to the frame.</summary>
    private void DrawViewports(SKCanvas canvas, RenderFrame frame)
    {
        var view = frame.View;
        var model = SpatialIndex.ForModel(frame.State);
        foreach (var e in SpatialIndex.For(frame.State).Query(view.VisibleWorld))
        {
            if (e is not ViewportEntity vp || frame.State.FindLayer(vp.LayerId) is { IsFrozen: true })
            {
                continue;
            }

            // WorldToScreen(m) = view.WorldToScreen(vp.ModelToPaper(m)) for this model view.
            var center = vp.PaperToModel(view.Center);
            var modelView = view with { CenterX = center.X, CenterY = center.Y, Scale = Math.Clamp(view.Scale * vp.Scale, ViewTransform.MinScale, ViewTransform.MaxScale) };
            canvas.Save();
            try
            {
                canvas.ClipRect(ScreenRect(view, vp.Bounds));
                // Dash patterns are sized on paper: a viewport at 1:50 shows the same dash lengths as paper space.
                DrawEntities(canvas, frame, modelView, model, RenderTheme.Paper, selectable: false, frame.State.LinetypeScale / vp.Scale);
            }
            finally
            {
                canvas.Restore();
            }
        }
    }

    private static SKRect ScreenRect(ViewTransform view, Bounds2 b)
    {
        var a = view.WorldToScreen(b.Min);
        var c = view.WorldToScreen(b.Max);
        return new SKRect((float)Math.Min(a.X, c.X), (float)Math.Min(a.Y, c.Y), (float)Math.Max(a.X, c.X), (float)Math.Max(a.Y, c.Y));
    }

    /// <summary>Entities per batched path; bounds the path size Skia has to stroke at once.</summary>
    private const int MaxBatch = 2048;

    /// <summary>
    /// Model geometry is drawn as anti-aliased hairlines (exactly one device pixel at any DPI), Skia's fast
    /// stroking path; selected objects use a 2-DIP dashed stroke. See docs/DECISIONS.md D-018.
    /// </summary>
    public const float ModelStrokeWidth = 0;

    /// <summary>Width of the dashed outline of selected objects, in DIPs.</summary>
    private const float SelectionStrokeWidth = 2;

    /// <summary>Displayed lineweights are capped so a heavy layer cannot cover the drawing (10 mm would be 38 DIPs).</summary>
    public const double MaxLineweightDips = 12;

    /// <summary>Colour and width of one batched stroke.</summary>
    private readonly record struct Pen(SKColor Color, float Width);

    /// <summary>
    /// Stroke width in DIPs for a lineweight shown on screen: its physical size at 96 DIPs per inch, independent of
    /// zoom, capped at <see cref="MaxLineweightDips"/>. Weights thinner than one device pixel, and layers without a
    /// weight, stay hairlines (<see cref="ModelStrokeWidth"/>).
    /// </summary>
    public static float LineweightDips(double? lineWeightMm, float dpiScale)
    {
        if (lineWeightMm is not { } mm || !double.IsFinite(mm) || mm <= 0)
        {
            return ModelStrokeWidth;
        }

        var dips = Math.Min(mm * 96 / 25.4, MaxLineweightDips);
        return dips * dpiScale < 1 ? ModelStrokeWidth : (float)dips;
    }

    private static Dictionary<LayerId, float> LineweightWidths(IEnumerable<Layer> layers, float dpiScale) =>
        layers.ToDictionary(l => l.Id, l => LineweightDips(l.LineWeightMm, dpiScale));

    private void Flush(SKCanvas canvas, SKPathBuilder batch, Pen? pen)
    {
        if (pen is not { } p)
        {
            return;
        }

        using var path = batch.Detach();
        if (!path.IsEmpty)
        {
            _stroke.Color = p.Color;
            _stroke.StrokeWidth = p.Width;
            canvas.DrawPath(path, _stroke);
        }
    }

    private void DrawPreview(SKCanvas canvas, RenderFrame frame)
    {
        _stroke.Color = frame.Theme.Preview;
        _stroke.StrokeWidth = 1;
        using (var preview = new SKPathBuilder())
        {
            foreach (var e in frame.PreviewEntities)
            {
                AppendAny(preview, frame.View, e);
            }

            using var path = preview.Detach();
            canvas.DrawPath(path, _stroke);
        }

        _stroke.PathEffect = _dash;
        foreach (var (from, to) in frame.PreviewGuides)
        {
            var a = frame.View.WorldToScreen(from);
            var b = frame.View.WorldToScreen(to);
            canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, _stroke);
        }

        _stroke.PathEffect = null;
    }

    private void DrawWindow(SKCanvas canvas, RenderFrame frame)
    {
        if (frame.Window is not { } w)
        {
            return;
        }

        var rect = SKRect.Create(
            (float)Math.Min(w.From.X, w.To.X),
            (float)Math.Min(w.From.Y, w.To.Y),
            (float)Math.Abs(w.To.X - w.From.X),
            (float)Math.Abs(w.To.Y - w.From.Y));
        _fill.Color = w.Crossing ? frame.Theme.CrossingFill : frame.Theme.WindowFill;
        canvas.DrawRect(rect, _fill);
        _stroke.Color = w.Crossing ? frame.Theme.CrossingStroke : frame.Theme.WindowStroke;
        _stroke.PathEffect = w.Crossing ? _dash : null;
        canvas.DrawRect(rect, _stroke);
        _stroke.PathEffect = null;
    }

    private void DrawCursor(SKCanvas canvas, RenderFrame frame)
    {
        if (frame.Cursor is not { } c)
        {
            return;
        }

        _grid.Color = frame.Theme.Crosshair;
        var x = (float)Math.Round(c.X) + 0.5f;
        var y = (float)Math.Round(c.Y) + 0.5f;
        var arm = CrosshairArm(frame.View, frame.CrosshairSizePercent);
        if (frame.IsometricAxes is { } axes)
        {
            // The crosshair follows the isometric plane's two axes (screen y points down).
            var reach = (float)(arm ?? (frame.View.Width + frame.View.Height));
            foreach (var angle in new[] { axes.First, axes.Second })
            {
                var dx = (float)Math.Cos(angle) * reach;
                var dy = -(float)Math.Sin(angle) * reach;
                canvas.DrawLine(x - dx, y - dy, x + dx, y + dy, _grid);
            }
        }
        else if (arm is { } a)
        {
            canvas.DrawLine(x - (float)a, y, x + (float)a, y, _grid);
            canvas.DrawLine(x, y - (float)a, x, y + (float)a, _grid);
        }
        else
        {
            canvas.DrawLine(0, y, (float)frame.View.Width, y, _grid);
            canvas.DrawLine(x, 0, x, (float)frame.View.Height, _grid);
        }

        if (frame.ShowPickbox)
        {
            var half = (float)(frame.PickboxDips / 2);
            canvas.DrawRect(SKRect.Create(x - half, y - half, half * 2, half * 2), _grid);
        }
    }

    /// <summary>
    /// The crosshair arm length in DIPs for a size percentage: that share of the view's larger side. Null at 100 %, where
    /// the lines run edge to edge (D-060).
    /// </summary>
    public static double? CrosshairArm(ViewTransform view, int sizePercent) =>
        sizePercent >= 100 ? null : Math.Max(1, sizePercent) / 100.0 * Math.Max(view.Width, view.Height);

    /// <summary>Length of each arm of the axis icon, in DIPs.</summary>
    public const double AxisIconArm = 40;

    /// <summary>Room beside the arms for the X and Y labels, and the gap kept from the view's edges, in DIPs.</summary>
    private const double AxisIconMargin = 16;

    /// <summary>
    /// Where the axis icon's corner goes (D-060): on the origin when the whole icon fits in the view there, so it marks
    /// where 0,0 is; otherwise at the lower-left corner of the view, showing only the directions of X and Y.
    /// </summary>
    public static (ScreenPoint Corner, bool AtOrigin) AxisIconPlacement(ViewTransform view)
    {
        var o = view.WorldToScreen(Point2.Origin);
        var reach = AxisIconArm + AxisIconMargin;
        var fits = o.X >= AxisIconMargin && o.X + reach <= view.Width && o.Y - reach >= 0 && o.Y + AxisIconMargin <= view.Height;
        return fits ? (o, true) : (new ScreenPoint(AxisIconMargin, view.Height - AxisIconMargin), false);
    }

    private void DrawAxisIcon(SKCanvas canvas, ViewTransform view, RenderTheme theme)
    {
        // Drawn in the foreground colour: at the origin the arms lie on the red and green axis lines and must stand out.
        var (corner, _) = AxisIconPlacement(view);
        var x = (float)Math.Round(corner.X) + 0.5f;
        var y = (float)Math.Round(corner.Y) + 0.5f;
        var arm = (float)AxisIconArm;
        _stroke.StrokeWidth = 1;
        _stroke.PathEffect = null;
        _stroke.Color = theme.Foreground;
        canvas.DrawLine(x, y, x + arm, y, _stroke);
        canvas.DrawLine(x, y, x, y - arm, _stroke);
        DrawIconLabel(canvas, "X", x + arm + 8, y);
        DrawIconLabel(canvas, "Y", x, y - arm - 9);
        _grid.Color = theme.Foreground;
        canvas.DrawRect(SKRect.Create(x - 4, y - 4, 8, 8), _grid);
    }

    /// <summary>A short label centred on (x, y) in the built-in stroke font, in the current stroke colour.</summary>
    private void DrawIconLabel(SKCanvas canvas, string label, float x, float y)
    {
        var text = TextLayout.Create(label, 11, 1, 0, 0, TextHAlign.Center, TextVAlign.Middle);
        foreach (var s in text.Strokes)
        {
            for (var i = 1; i < s.Length; i++)
            {
                // Local text Y is up; screen Y is down.
                canvas.DrawLine(x + (float)s[i - 1].X, y - (float)s[i - 1].Y, x + (float)s[i].X, y - (float)s[i].Y, _stroke);
            }
        }
    }

    private void DrawGrips(SKCanvas canvas, RenderFrame frame)
    {
        if (frame.Grips.Count == 0)
        {
            return;
        }

        var half = (float)(frame.GripDips / 2);
        var visible = frame.View.VisibleWorld;
        for (var i = 0; i < frame.Grips.Count; i++)
        {
            var g = frame.Grips[i];
            if (!visible.Contains(g))
            {
                continue;
            }

            var s = frame.View.WorldToScreen(g);
            var rect = SKRect.Create((float)s.X - half, (float)s.Y - half, half * 2, half * 2);
            _fill.Color = i == frame.HotGrip ? frame.Theme.GripHot : frame.Theme.Grip;
            canvas.DrawRect(rect, _fill);
            _stroke.Color = frame.Theme.Background;
            _stroke.StrokeWidth = 1;
            canvas.DrawRect(rect, _stroke);
        }
    }

    private void DrawTracking(SKCanvas canvas, RenderFrame frame)
    {
        _stroke.Color = frame.Theme.Tracking;
        _stroke.StrokeWidth = 1;
        foreach (var p in frame.TrackedPoints)
        {
            var s = frame.View.WorldToScreen(p);
            const float r = 4;
            canvas.DrawLine((float)s.X - r, (float)s.Y, (float)s.X + r, (float)s.Y, _stroke);
            canvas.DrawLine((float)s.X, (float)s.Y - r, (float)s.X, (float)s.Y + r, _stroke);
        }

        _stroke.PathEffect = _dash;
        foreach (var ray in frame.TrackingRays)
        {
            var a = frame.View.WorldToScreen(ray.Origin);
            var b = frame.View.WorldToScreen(ray.Through);
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            if (!(len > 0))
            {
                continue;
            }

            // Extend past the far edge of the view; the canvas clips it.
            var reach = frame.View.Width + frame.View.Height;
            var ex = a.X + (dx / len * reach);
            var ey = a.Y + (dy / len * reach);
            canvas.DrawLine((float)a.X, (float)a.Y, (float)ex, (float)ey, _stroke);
        }

        _stroke.PathEffect = null;
    }

    private void DrawSnap(SKCanvas canvas, RenderFrame frame)
    {
        if (frame.Snap is not { } snap)
        {
            return;
        }

        var s = frame.View.WorldToScreen(snap.Location);
        float x = (float)s.X, y = (float)s.Y, r = 6;
        _stroke.Color = frame.Theme.SnapMarker;
        _stroke.StrokeWidth = 2;
        switch (snap.Shape)
        {
            case SnapMarkerShape.Square:
                canvas.DrawRect(SKRect.Create(x - r, y - r, 2 * r, 2 * r), _stroke);
                break;
            case SnapMarkerShape.Triangle:
                DrawPolygon(canvas, [(x, y - r), (x + r, y + r), (x - r, y + r)]);
                break;
            case SnapMarkerShape.Circle:
                canvas.DrawCircle(x, y, r, _stroke);
                break;
            case SnapMarkerShape.Diamond:
                DrawPolygon(canvas, [(x, y - r), (x + r, y), (x, y + r), (x - r, y)]);
                break;
            case SnapMarkerShape.Cross:
                canvas.DrawLine(x - r, y - r, x + r, y + r, _stroke);
                canvas.DrawLine(x - r, y + r, x + r, y - r, _stroke);
                break;
            case SnapMarkerShape.Perpendicular:
                canvas.DrawLine(x - r, y + r, x + r, y + r, _stroke);
                canvas.DrawLine(x - r, y + r, x - r, y - r, _stroke);
                canvas.DrawLine(x - r, y, x, y, _stroke);
                canvas.DrawLine(x, y, x, y + r, _stroke);
                break;
            case SnapMarkerShape.Hourglass:
                DrawPolygon(canvas, [(x - r, y - r), (x + r, y - r), (x - r, y + r), (x + r, y + r)]);
                break;
            case SnapMarkerShape.CircleTangent:
                canvas.DrawCircle(x, y + 1, r - 1, _stroke);
                canvas.DrawLine(x - r - 1, y - r, x + r + 1, y - r, _stroke);
                break;
            case SnapMarkerShape.CircleCross:
                canvas.DrawCircle(x, y, r, _stroke);
                canvas.DrawLine(x - r, y - r, x + r, y + r, _stroke);
                canvas.DrawLine(x - r, y + r, x + r, y - r, _stroke);
                break;
            case SnapMarkerShape.Insertion:
                canvas.DrawRect(SKRect.Create(x - r, y - r, r * 1.3f, r * 1.3f), _stroke);
                canvas.DrawRect(SKRect.Create(x - (r * 0.3f), y - (r * 0.3f), r * 1.3f, r * 1.3f), _stroke);
                break;
            case SnapMarkerShape.SquareDot:
                canvas.DrawRect(SKRect.Create(x - r, y - r, 2 * r, 2 * r), _stroke);
                canvas.DrawCircle(x, y, 1.5f, _stroke);
                break;
            case SnapMarkerShape.SquareCross:
                canvas.DrawRect(SKRect.Create(x - r, y - r, 2 * r, 2 * r), _stroke);
                canvas.DrawLine(x - (r * 0.6f), y - (r * 0.6f), x + (r * 0.6f), y + (r * 0.6f), _stroke);
                canvas.DrawLine(x - (r * 0.6f), y + (r * 0.6f), x + (r * 0.6f), y - (r * 0.6f), _stroke);
                break;
            case SnapMarkerShape.Extension:
                canvas.DrawLine(x - r, y, x - (r * 0.2f), y, _stroke);
                canvas.DrawCircle(x + (r * 0.5f), y, 1.5f, _stroke);
                break;
            case SnapMarkerShape.Parallel:
                canvas.DrawLine(x - r, y + (r * 0.5f), x, y - r, _stroke);
                canvas.DrawLine(x, y + r, x + r, y - (r * 0.5f), _stroke);
                break;
        }

        _stroke.StrokeWidth = 1;
    }

    private void DrawPolygon(SKCanvas canvas, (float X, float Y)[] points)
    {
        using var builder = new SKPathBuilder();
        builder.MoveTo(points[0].X, points[0].Y);
        for (var i = 1; i < points.Length; i++)
        {
            builder.LineTo(points[i].X, points[i].Y);
        }

        builder.Close();
        using var path = builder.Detach();
        canvas.DrawPath(path, _stroke);
    }

    /// <summary>Below this on-screen pattern length (DIPs) a dashed linetype is drawn continuous: the dashes would not read.</summary>
    public const double MinPatternDips = 4;

    /// <summary>Most dash pieces drawn for one object; beyond that it is drawn continuous.</summary>
    public const int MaxDashPieces = 20_000;

    /// <summary>The dash pattern (drawing units) of each layer whose linetype is dashed and large enough to see.</summary>
    private static Dictionary<LayerId, double[]> DashPatterns(IEnumerable<Layer> layers, ViewTransform view, double unitsPerMm)
    {
        var result = new Dictionary<LayerId, double[]>();
        foreach (var layer in layers)
        {
            var pattern = Linetypes.Resolve(layer.Linetype);
            if (!pattern.IsContinuous && pattern.PeriodMm * unitsPerMm * view.Scale >= MinPatternDips)
            {
                result[layer.Id] = pattern.Scaled(unitsPerMm);
            }
        }

        return result;
    }

    /// <summary>Appends a chain of connected curves dashed (continuous if there would be too many dashes), then clears it.</summary>
    private static void AppendChain(SKPathBuilder path, ViewTransform view, List<Curve2> chain, double[]? pattern, Bounds2 visible, List<Curve2> pieces)
    {
        if (chain.Count == 0)
        {
            return;
        }

        pieces.Clear();
        if (pattern is not null && LinetypeDasher.TryDash(chain, pattern, visible, MaxDashPieces, pieces))
        {
            foreach (var piece in pieces)
            {
                if (piece.Kind == CurveKind.Segment && piece.Start == piece.End)
                {
                    var s = view.WorldToScreen(piece.Start);
                    path.MoveTo((float)s.X, (float)s.Y);
                    path.LineTo((float)s.X + 0.5f, (float)s.Y);
                }
                else
                {
                    AppendCurve(path, view, piece, moveToStart: true);
                }
            }
        }
        else
        {
            for (var i = 0; i < chain.Count; i++)
            {
                AppendCurve(path, view, chain[i], moveToStart: i == 0 || chain[i - 1].End != chain[i].Start);
            }
        }

        chain.Clear();
    }

    /// <summary>Appends any entity in one colour (selection highlight, preview).</summary>
    private static void AppendAny(SKPathBuilder path, ViewTransform view, Entity entity)
    {
        if (IsPrimitive(entity))
        {
            AppendEntity(path, view, entity);
            return;
        }

        foreach (var part in entity.Display())
        {
            AppendPart(path, view, part);
        }
    }

    private static bool IsPrimitive(Entity e) => e is LineEntity or CircleEntity or ArcEntity or EllipseEntity or PolylineEntity or PointEntity;

    /// <summary>
    /// Transparency (the object's own, else its layer's, D-048) lowers the opacity; objects on locked layers are faded
    /// further, so they stay visible but read as not editable.
    /// </summary>
    public static SKColor Faded(SKColor color, Layer layer, int? transparency)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var opacity = (100 - Math.Clamp(transparency ?? layer.Transparency, 0, Entity.MaxTransparency)) / 100.0;
        if (layer.IsLocked)
        {
            opacity *= LockedLayerAlpha / 255.0;
        }

        return color.WithAlpha((byte)Math.Round(color.Alpha * opacity, MidpointRounding.AwayFromZero));
    }

    /// <summary>Attached image files (D-051); null draws every image as a crossed box.</summary>
    public ImageCache? Images { get; set; }

    /// <summary>An attached image at its place, faded like the object; a crossed box when the file cannot be loaded.</summary>
    private void DrawImage(SKCanvas canvas, ViewTransform view, ImagePart part, SKColor color)
    {
        var tl = view.WorldToScreen(part.Origin + part.V);
        var tr = view.WorldToScreen(part.Origin + part.V + part.U);
        var bl = view.WorldToScreen(part.Origin);
        var br = view.WorldToScreen(part.Origin + part.U);
        var topLeft = new SKPoint((float)tl.X, (float)tl.Y);
        var topRight = new SKPoint((float)tr.X, (float)tr.Y);
        var bottomLeft = new SKPoint((float)bl.X, (float)bl.Y);
        var bottomRight = new SKPoint((float)br.X, (float)br.Y);
        var image = Images?.Get(part.Path, out _);
        if (image is null)
        {
            _stroke.Color = color;
            _stroke.StrokeWidth = 1;
            // A crossed box, outline included even when frames are hidden, so the gap is not mistaken for a blank area (as in plots).
            canvas.DrawLine(topLeft, bottomRight, _stroke);
            canvas.DrawLine(topRight, bottomLeft, _stroke);
            canvas.DrawLine(topLeft, topRight, _stroke);
            canvas.DrawLine(topRight, bottomRight, _stroke);
            canvas.DrawLine(bottomRight, bottomLeft, _stroke);
            canvas.DrawLine(bottomLeft, topLeft, _stroke);
            return;
        }

        canvas.Save();
        canvas.Concat(ImageCache.PixelMatrix(topLeft, topRight, bottomLeft, image.Width, image.Height));
        _fill.Color = SKColors.White.WithAlpha(color.Alpha);
        _fill.IsAntialias = true;
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), _fill);
        _fill.IsAntialias = false;
        canvas.Restore();
    }

    private void DrawFill(SKCanvas canvas, ViewTransform view, FillPart fill, SKColor color)
    {
        using var builder = new SKPathBuilder();
        builder.FillType = SKPathFillType.EvenOdd;
        AppendPart(builder, view, fill);
        using var path = builder.Detach();
        _fill.Color = color;
        _fill.IsAntialias = true;
        using var shader = fill.Gradient is { } g ? GradientShader(view, g, color) : null;
        _fill.Shader = shader;
        canvas.DrawPath(path, _fill);
        _fill.Shader = null;
        _fill.IsAntialias = false;
    }

    /// <summary>The shader of a gradient fill (D-050): from the part's colour to the end colour, at the part's opacity.</summary>
    public static SKShader GradientShader(ViewTransform view, FillGradient gradient, SKColor start)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        var end = new SKColor(gradient.EndColor.R, gradient.EndColor.G, gradient.EndColor.B, start.Alpha);
        var a = view.WorldToScreen(gradient.From);
        var b = view.WorldToScreen(gradient.To);
        var from = new SKPoint((float)a.X, (float)a.Y);
        var to = new SKPoint((float)b.X, (float)b.Y);
        return gradient.Shape switch
        {
            GradientShape.Radial => SKShader.CreateRadialGradient(from, Math.Max(1f, (float)Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)))), [end, start], [0f, 1f], SKShaderTileMode.Clamp),
            GradientShape.Cylinder => SKShader.CreateLinearGradient(from, to, [start, end, start], [0f, 0.5f, 1f], SKShaderTileMode.Clamp),
            _ => SKShader.CreateLinearGradient(from, to, [start, end], [0f, 1f], SKShaderTileMode.Clamp),
        };
    }

    /// <summary>Appends one display part as stroke subpaths (a fill contributes its loop outlines).</summary>
    private static void AppendPart(SKPathBuilder path, ViewTransform view, DisplayPart part)
    {
        switch (part)
        {
            case StrokePart s when s.Points.Count > 0:
                {
                    var a = view.WorldToScreen(s.Points[0]);
                    path.MoveTo((float)a.X, (float)a.Y);
                    for (var i = 1; i < s.Points.Count; i++)
                    {
                        var q = view.WorldToScreen(s.Points[i]);
                        path.LineTo((float)q.X, (float)q.Y);
                    }

                    if (s.Points.Count == 1)
                    {
                        path.LineTo((float)a.X + 0.5f, (float)a.Y);
                    }

                    if (s.Closed)
                    {
                        path.Close();
                    }

                    break;
                }

            case CurvePart c:
                AppendCurve(path, view, c.Curve, moveToStart: true);
                break;
            case PointPart p:
                {
                    var s = view.WorldToScreen(p.Location);
                    float x = (float)s.X, y = (float)s.Y;
                    path.MoveTo(x - 3, y);
                    path.LineTo(x + 3, y);
                    path.MoveTo(x, y - 3);
                    path.LineTo(x, y + 3);
                    break;
                }

            case MaskPart m:
                for (var i = 0; i < m.Loop.Pieces.Count; i++)
                {
                    AppendCurve(path, view, m.Loop.Pieces[i], moveToStart: i == 0);
                }

                path.Close();
                break;
            case FillPart f:
                foreach (var loop in f.Loops)
                {
                    for (var i = 0; i < loop.Pieces.Count; i++)
                    {
                        AppendCurve(path, view, loop.Pieces[i], moveToStart: i == 0);
                    }

                    path.Close();
                }

                break;
        }
    }

    /// <summary>Appends a curve; with <paramref name="moveToStart"/> false it continues the current contour.</summary>
    private static void AppendCurve(SKPathBuilder path, ViewTransform view, Curve2 curve, bool moveToStart)
    {
        if (curve.Kind == CurveKind.Segment)
        {
            if (ClipLongSegment(view, curve) is not { } visible)
            {
                return;
            }

            if (!visible.Equals(curve))
            {
                curve = visible;
                moveToStart = true; // a clipped piece never continues the previous contour
            }
        }

        if (curve.Kind == CurveKind.Circle)
        {
            var c = view.WorldToScreen(curve.Arc.Center);
            path.AddCircle((float)c.X, (float)c.Y, (float)(curve.Arc.Radius * view.Scale));
            return;
        }

        var start = view.WorldToScreen(curve.Start);
        if (moveToStart)
        {
            path.MoveTo((float)start.X, (float)start.Y);
        }
        else
        {
            path.LineTo((float)start.X, (float)start.Y);
        }

        switch (curve.Kind)
        {
            case CurveKind.Arc:
                AppendArc(path, view, curve.Arc);
                break;
            case CurveKind.Ellipse:
                {
                    var e = curve.Ellipse;
                    var rScreen = e.MajorRadius * view.Scale;
                    var step = rScreen > ArcChordToleranceDips ? 2 * Math.Acos(1 - (ArcChordToleranceDips / rScreen)) : Math.PI / 4;
                    var n = (int)Math.Clamp(Math.Ceiling(Math.Abs(e.Sweep) / step), 8, 4096);
                    for (var k = 1; k <= n; k++)
                    {
                        var q = view.WorldToScreen(e.PointAtParam(e.StartParam + (e.Sweep * k / n)));
                        path.LineTo((float)q.X, (float)q.Y);
                    }

                    break;
                }

            default:
                {
                    var end = view.WorldToScreen(curve.End);
                    path.LineTo((float)end.X, (float)end.Y);
                    break;
                }
        }
    }

    /// <summary>Beyond this on-screen length (DIPs) a segment is clipped to the view before float conversion.</summary>
    private const double ClipSegmentDips = 1e5;

    /// <summary>
    /// The segment, clipped to the visible area when it is very long on screen (construction lines, far zoom), so
    /// coordinates handed to Skia stay small; null when it misses the view.
    /// </summary>
    private static Curve2? ClipLongSegment(ViewTransform view, Curve2 segment)
    {
        if (segment.Length * view.Scale <= ClipSegmentDips)
        {
            return segment;
        }

        var box = view.VisibleWorld.Inflate(view.DipsToWorld(8));
        double t0 = 0, t1 = 1;
        var d = segment.End - segment.Start;
        foreach (var (delta, origin, min, max) in new[] { (d.X, segment.Start.X, box.MinX, box.MaxX), (d.Y, segment.Start.Y, box.MinY, box.MaxY) })
        {
            if (delta == 0)
            {
                if (origin < min || origin > max)
                {
                    return null;
                }

                continue;
            }

            var a = (min - origin) / delta;
            var b = (max - origin) / delta;
            t0 = Math.Max(t0, Math.Min(a, b));
            t1 = Math.Min(t1, Math.Max(a, b));
        }

        return t0 <= t1 ? Curve2.Segment(segment.PointAt(t0), segment.PointAt(t1)) : null;
    }

    /// <summary>Below this on-screen size (DIPs) a curved object is drawn as a dot instead of being tessellated.</summary>
    private const double DotSizeDips = 1;

    /// <summary>Appends the entity's outline (screen DIPs) to <paramref name="path"/> as its own subpaths.</summary>
    private static void AppendEntity(SKPathBuilder path, ViewTransform view, Entity entity)
    {
        if (entity is not LineEntity and not PointEntity)
        {
            var b = entity.Bounds;
            if (Math.Max(b.Width, b.Height) * view.Scale < DotSizeDips)
            {
                var c = view.WorldToScreen(b.Center);
                path.MoveTo((float)c.X, (float)c.Y);
                path.LineTo((float)c.X + 0.5f, (float)c.Y);
                return;
            }
        }

        switch (entity)
        {
            case LineEntity l:
                {
                    var a = view.WorldToScreen(l.Start);
                    var b = view.WorldToScreen(l.End);
                    path.MoveTo((float)a.X, (float)a.Y);
                    path.LineTo((float)b.X, (float)b.Y);
                    break;
                }

            case CircleEntity c:
                {
                    var s = view.WorldToScreen(c.Center);
                    path.AddCircle((float)s.X, (float)s.Y, (float)(c.Radius * view.Scale));
                    break;
                }

            case PointEntity p:
                {
                    var s = view.WorldToScreen(p.Location);
                    float x = (float)s.X, y = (float)s.Y;
                    path.MoveTo(x - 3, y);
                    path.LineTo(x + 3, y);
                    path.MoveTo(x, y - 3);
                    path.LineTo(x, y + 3);
                    break;
                }

            case PolylineEntity pl:
                AppendPolyline(path, view, pl);
                break;

            case ArcEntity a:
                {
                    var s = view.WorldToScreen(a.StartPoint);
                    path.MoveTo((float)s.X, (float)s.Y);
                    AppendArc(path, view, a.Arc);
                    break;
                }

            case EllipseEntity el:
                AppendEllipse(path, view, el.Ellipse);
                break;
        }
    }

    /// <summary>
    /// Appends the ellipse as line segments in equal eccentric-angle steps. The ellipse is a circle of the major
    /// radius compressed along the minor axis, and that compression can only reduce a chord's deviation, so the
    /// circle step for the major radius keeps the deviation within <see cref="ArcChordToleranceDips"/>.
    /// </summary>
    private static void AppendEllipse(SKPathBuilder path, ViewTransform view, Ellipse2 e)
    {
        var rScreen = e.MajorRadius * view.Scale;
        var step = rScreen > ArcChordToleranceDips ? 2 * Math.Acos(1 - (ArcChordToleranceDips / rScreen)) : Math.PI / 4;
        var n = (int)Math.Clamp(Math.Ceiling(Math.Abs(e.Sweep) / step), 8, 4096);
        var s = view.WorldToScreen(e.PointAtParam(e.StartParam));
        path.MoveTo((float)s.X, (float)s.Y);
        for (var k = 1; k <= n; k++)
        {
            var q = view.WorldToScreen(e.PointAtParam(e.StartParam + (e.Sweep * k / n)));
            path.LineTo((float)q.X, (float)q.Y);
        }

        if (e.IsFull)
        {
            path.Close();
        }
    }

    /// <summary>Appends the arc as line segments whose chord deviation stays within <see cref="ArcChordToleranceDips"/>.</summary>
    private static void AppendArc(SKPathBuilder path, ViewTransform view, Arc2 arc)
    {
        var rScreen = arc.Radius * view.Scale;
        var step = rScreen > ArcChordToleranceDips ? 2 * Math.Acos(1 - (ArcChordToleranceDips / rScreen)) : Math.PI / 4;
        var n = (int)Math.Clamp(Math.Ceiling(Math.Abs(arc.Sweep) / step), 1, 4096);
        for (var k = 1; k <= n; k++)
        {
            var q = view.WorldToScreen(arc.PointAt(arc.StartAngle + (arc.Sweep * k / n)));
            path.LineTo((float)q.X, (float)q.Y);
        }
    }

    private static void AppendPolyline(SKPathBuilder path, ViewTransform view, PolylineEntity pl)
    {
        if (pl.Vertices.Length == 0)
        {
            return;
        }

        var start = view.WorldToScreen(pl.Vertices[0].Position);
        path.MoveTo((float)start.X, (float)start.Y);
        foreach (var seg in pl.Segments(Tolerance.Default))
        {
            if (seg.Arc is { } arc)
            {
                AppendArc(path, view, arc);
            }
            else
            {
                var q = view.WorldToScreen(seg.End);
                path.LineTo((float)q.X, (float)q.Y);
            }
        }

        if (pl.IsClosed)
        {
            path.Close();
        }
    }

    public static SKColor ResolveColor(Entity entity, Layer? layer, RenderTheme theme) => ResolveColor(entity?.Color ?? CadColor.ByLayer, layer, theme);

    public static SKColor ResolveColor(CadColor color, Layer? layer, RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var c = color;
        if (c.Kind is CadColorKind.ByLayer or CadColorKind.ByBlock)
        {
            c = layer?.Color ?? CadColor.Foreground;
        }

        return c.Kind == CadColorKind.Rgb ? new SKColor(c.R, c.G, c.B) : theme.Foreground;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stroke.Dispose();
        _grid.Dispose();
        _fill.Dispose();
        _dash.Dispose();
        _selectionDash.Dispose();
    }
}
