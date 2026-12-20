using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;
using UglyToad.PdfPig.Graphics.Colors;

namespace AxisCAD.IO.Pdf;

/// <summary>
/// One page to model objects (D-042). Coordinates go from PDF points to millimetres on the page as it is shown
/// (the page's /Rotate applied, lower-left corner at the origin), then are multiplied by the scale. Straight runs
/// become lines and polylines; Bézier pieces that follow a circle become arcs (merged across pieces, full turns
/// become circles), other curves become short straight segments. Filled shapes become solid hatches.
/// </summary>
internal sealed class PdfPageConverter
{
    public static readonly LayerId GeometryLayer = new(new Guid("5d8e7a52-0b1c-4f43-9a51-0d5e2c6f1a01"));
    public static readonly LayerId FillLayer = new(new Guid("5d8e7a52-0b1c-4f43-9a51-0d5e2c6f1a02"));
    public static readonly LayerId TextLayer = new(new Guid("5d8e7a52-0b1c-4f43-9a51-0d5e2c6f1a03"));

    private const double PointsToMm = 25.4 / 72;

    /// <summary>How far (on paper, in points) a converted curve may stray from the original.</summary>
    private const double PaperTolerance = 0.02;

    /// <summary>Approximate cap height of a font as a share of its size; AxisCAD text height is the cap height.</summary>
    private const double CapHeightRatio = 0.7;

    private readonly Page _page;
    private readonly PdfImportOptions _options;
    private readonly PdfImportReport _report;
    private readonly CancellationToken _cancel;
    private readonly double _k;
    private readonly double _tolerance;
    private readonly List<Entity> _entities = [];
    private readonly PdfRectangle _box;
    private readonly int _rotation;

    public PdfPageConverter(Page page, PdfImportOptions options, PdfImportReport report, CancellationToken cancellationToken)
    {
        _page = page;
        _options = options;
        _report = report;
        _cancel = cancellationToken;
        _k = PointsToMm * options.Scale;
        _tolerance = PaperTolerance * _k;
        _box = page.CropBox.Bounds;
        _rotation = ((page.Rotation.Value % 360) + 360) % 360;
        if (_rotation != 0 && (Math.Abs(_box.Left) > 1e-6 || Math.Abs(_box.Bottom) > 1e-6))
        {
            report.Note("The page is turned and its page box does not start at 0,0; its corner may not land exactly on the picked point.");
        }
    }

    private bool Full => _entities.Count >= _options.MaxEntities;

    public DrawingState Convert()
    {
        foreach (var path in _page.Paths)
        {
            _cancel.ThrowIfCancellationRequested();
            Path(path);
        }

        Text();

        var images = _page.NumberOfImages;
        if (images > 0)
        {
            _report.Note($"{images} picture(s) on the page were not imported: AxisCAD cannot show pictures.");
        }

        _report.Converted = _entities.Count;
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        return state with
        {
            Layers = state.Layers.AddRange(
            [
                new Layer(GeometryLayer, "PDF geometry"),
                new Layer(FillLayer, "PDF fills"),
                new Layer(TextLayer, "PDF text"),
            ]),
            Entities = _entities.ToImmutableDictionary(e => e.Id, e => e),
            DrawOrder = [.. _entities.Select(e => e.Id)],
        };
    }

    // ------------------------------------------------------------------ paths

    private void Path(PdfPath path)
    {
        if (path.IsClipping || !(path.IsStroked || path.IsFilled))
        {
            return;
        }

        _report.Total++;
        if (Full)
        {
            _report.Skipped("path", $"more than {_options.MaxEntities:N0} objects; a page is placed as one block, which holds at most that many");
            return;
        }

        var all = path.Select(Chain).ToList();
        var chains = all.Where(c => c.Pieces.Count > 0).ToList();

        // A zero-length stroke with round or square caps prints as a dot (dotted linetypes, point markers).
        if (path.IsStroked)
        {
            foreach (var dot in all.Where(c => c.Pieces.Count == 0 && c.Dot is not null))
            {
                _report.Degraded("dot", "imported as a point; its printed size is not kept");
                Add(new PointEntity(EntityId.New(), GeometryLayer, dot.Dot!.Value) { Color = Color(path.StrokeColor) });
            }
        }

        if (chains.Count == 0)
        {
            if (path.IsStroked && all.Any(c => c.Dot is not null))
            {
                return;
            }

            _report.Skipped("path", "zero length (a dot or an empty path); nothing to draw as a line");
            return;
        }

        if (chains.Any(c => c.Flattened))
        {
            _report.Degraded("curve", "not part of a circle; drawn as short straight segments");
        }

        var filledAsHatch = false;
        if (path.IsFilled)
        {
            filledAsHatch = Fill(path, chains);
        }

        if (path.IsStroked || (path.IsFilled && !filledAsHatch))
        {
            if (path.IsStroked && path.LineDashPattern is { } dash && dash.Array.Count > 0)
            {
                _report.Degraded("dashed line", "drawn continuous; give its layer a linetype to dash it");
            }

            var color = Color(path.IsStroked ? path.StrokeColor : path.FillColor);
            foreach (var chain in chains)
            {
                Add(Outline(chain, path.IsFilled && !path.IsStroked ? FillLayer : GeometryLayer) with { Color = color });
            }
        }
    }

    /// <summary>A solid hatch for a filled path; false (and the outline instead) when the shape cannot be a hatch.</summary>
    private bool Fill(PdfPath path, List<ChainData> chains)
    {
        if (IsWhite(path.FillColor))
        {
            _report.Skipped("white fill", "usually a page background or a mask; it would hide the drawing");
            return true; // handled: nothing to draw for the fill itself
        }

        var color = Color(path.FillColor);
        var loops = chains.Where(c => c.Vertices.Length >= 2).Select(c => new HatchLoop(c.Vertices)).ToImmutableArray();
        if (!loops.IsEmpty)
        {
            var hatch = new HatchEntity(EntityId.New(), FillLayer, loops, HatchPattern.Solid) { Color = color };
            if (hatch.Validate(Tolerance.Default) is null)
            {
                Add(hatch);
                return true;
            }
        }

        // One path often holds several separate shapes that touch (arrowheads meeting at a tip); one hatch cannot
        // have touching boundaries, but each shape can be its own hatch. Shapes that still fail become outlines.
        var anyOutline = false;
        foreach (var chain in chains)
        {
            var single = chain.Vertices.Length >= 2
                ? new HatchEntity(EntityId.New(), FillLayer, [new HatchLoop(chain.Vertices)], HatchPattern.Solid) { Color = color }
                : null;
            if (single is not null && single.Validate(Tolerance.Default) is null)
            {
                Add(single);
            }
            else
            {
                anyOutline = true;
                Add(Outline(chain, FillLayer) with { Color = color });
            }
        }

        if (anyOutline)
        {
            _report.Degraded("filled shape", "its outline could not be filled (it crosses itself or has no area); imported as an outline");
        }

        return true;
    }

    private Entity Outline(ChainData chain, LayerId layer)
    {
        var pieces = chain.Pieces;
        if (chain.Closed && pieces.All(p => p.Arc is not null) && pieces.Count >= 2)
        {
            var first = pieces[0].Arc!.Value;
            var sweep = pieces.Sum(p => p.Arc!.Value.Sweep);
            if (pieces.All(p => Same(p.Arc!.Value, first)) && Math.Abs(Math.Abs(sweep) - Angles.TwoPi) < 1e-3)
            {
                return new CircleEntity(EntityId.New(), layer, first.Center, first.Radius);
            }
        }

        if (chain.Closed && pieces.Count == 2 && pieces.All(p => p.Arc is null))
        {
            return new LineEntity(EntityId.New(), layer, pieces[0].Start, pieces[0].End); // drawn there and back
        }

        if (!chain.Closed && pieces.Count == 1)
        {
            var p = pieces[0];
            return p.Arc is { } arc
                ? ArcEntity.Create(EntityId.New(), layer, arc)
                : new LineEntity(EntityId.New(), layer, p.Start, p.End);
        }

        return new PolylineEntity(EntityId.New(), layer, chain.Vertices, chain.Closed);
    }

    private void Add(Entity entity)
    {
        if (Full)
        {
            _report.Skipped(entity.TypeName.ToLowerInvariant(), $"more than {_options.MaxEntities:N0} objects");
            return;
        }

        if (entity.Validate(Tolerance.Default) is { } error)
        {
            _report.Skipped(entity.TypeName.ToLowerInvariant(), error);
            return;
        }

        _entities.Add(entity);
    }

    // ------------------------------------------------------------------ chains

    private sealed record Piece(Point2 Start, Point2 End, Arc2? Arc);

    private sealed record ChainData(List<Piece> Pieces, bool Closed, bool Flattened)
    {
        /// <summary>Where a subpath of zero length was drawn (a dot when stroked), or null.</summary>
        public Point2? Dot { get; init; }

        public ImmutableArray<PolylineVertex> Vertices { get; } = MakeVertices(Pieces, Closed);

        private static ImmutableArray<PolylineVertex> MakeVertices(List<Piece> pieces, bool closed)
        {
            var list = pieces.Select(p => new PolylineVertex(p.Start, p.Arc is { } a ? Math.Tan(a.Sweep / 4) : 0)).ToList();
            if (!closed && pieces.Count > 0)
            {
                list.Add(new PolylineVertex(pieces[^1].End));
            }

            return [.. list];
        }
    }

    private ChainData Chain(PdfSubpath subpath)
    {
        var pieces = new List<Piece>();
        var flattened = false;
        var closed = false;
        Point2? start = null;
        Point2? drawn = null;
        foreach (var command in subpath.Commands)
        {
            switch (command)
            {
                case PdfSubpath.Move m:
                    start ??= Map(m.Location);
                    break;
                case PdfSubpath.Line l:
                    drawn ??= Map(l.From);
                    AddLine(pieces, Map(l.From), Map(l.To));
                    break;
                case PdfSubpath.CubicBezierCurve c:
                    flattened |= AddCurve(pieces, Map(c.StartPoint), Map(c.FirstControlPoint), Map(c.SecondControlPoint), Map(c.EndPoint));
                    break;
                case PdfSubpath.QuadraticBezierCurve q:
                    {
                        // Raise to cubic: control points at 2/3 towards the quadratic control point.
                        Point2 s = Map(q.StartPoint), cp = Map(q.ControlPoint), e = Map(q.EndPoint);
                        flattened |= AddCurve(pieces, s, s + ((cp - s) * (2.0 / 3)), e + ((cp - e) * (2.0 / 3)), e);
                        break;
                    }

                case PdfSubpath.Close:
                    closed = true;
                    break;
            }
        }

        if (pieces.Count > 0)
        {
            var first = pieces[0].Start;
            var last = pieces[^1].End;
            if (last.DistanceTo(first) <= _tolerance)
            {
                closed = true;
                pieces[^1] = pieces[^1] with { End = first };
            }
            else if (closed)
            {
                AddLine(pieces, last, first);
            }

            if (closed && pieces.Count > 1 && pieces[^1].Arc is null && pieces[^1].Start.DistanceTo(pieces[^1].End) <= _tolerance)
            {
                pieces.RemoveAt(pieces.Count - 1);
            }
        }

        return new ChainData(MergeArcs(pieces), closed && pieces.Count > 1, flattened) { Dot = pieces.Count == 0 ? drawn : null };
    }

    private void AddLine(List<Piece> pieces, Point2 a, Point2 b)
    {
        if (a.DistanceTo(b) > _tolerance)
        {
            pieces.Add(new Piece(a, b, null));
        }
    }

    /// <summary>Adds an arc when the curve follows a circle; otherwise straight segments (returns true).</summary>
    private bool AddCurve(List<Piece> pieces, Point2 p0, Point2 p1, Point2 p2, Point2 p3)
    {
        if (p0.DistanceTo(p3) <= _tolerance && p0.DistanceTo(p1) <= _tolerance && p0.DistanceTo(p2) <= _tolerance)
        {
            return false;
        }

        if (FitArc(p0, p1, p2, p3) is { } arc)
        {
            pieces.Add(new Piece(p0, p3, arc));
            return false;
        }

        var bend = Math.Max(DistanceToChord(p1, p0, p3), DistanceToChord(p2, p0, p3));
        if (bend <= _tolerance)
        {
            AddLine(pieces, p0, p3);
            return false;
        }

        var n = Math.Clamp((int)Math.Ceiling(Math.Sqrt(bend / _tolerance)), 2, 64);
        var previous = p0;
        for (var i = 1; i <= n; i++)
        {
            var next = Bezier(p0, p1, p2, p3, (double)i / n);
            AddLine(pieces, previous, next);
            previous = pieces.Count > 0 ? pieces[^1].End : previous;
        }

        return true;
    }

    private Arc2? FitArc(Point2 p0, Point2 p1, Point2 p2, Point2 p3)
    {
        var mid = Bezier(p0, p1, p2, p3, 0.5);
        if (Circumcentre(p0, mid, p3) is not { } centre)
        {
            return null;
        }

        var radius = centre.DistanceTo(p0);
        var allowed = Math.Max(_tolerance, radius * 1e-3);
        foreach (var t in (ReadOnlySpan<double>)[0.125, 0.25, 0.375, 0.625, 0.75, 0.875])
        {
            if (Math.Abs(centre.DistanceTo(Bezier(p0, p1, p2, p3, t)) - radius) > allowed)
            {
                return null;
            }
        }

        var a0 = Math.Atan2(p0.Y - centre.Y, p0.X - centre.X);
        var a3 = Math.Atan2(p3.Y - centre.Y, p3.X - centre.X);
        var ccw = (mid - p0).Cross(p3 - mid) > 0;
        var sweep = ccw ? Positive(a3 - a0) : -Positive(a0 - a3);
        if (Math.Abs(sweep) > Math.PI * 1.1 || Math.Abs(sweep) < 1e-9)
        {
            return null;
        }

        return new Arc2(centre, radius, a0, sweep);
    }

    /// <summary>Joins consecutive arc pieces on the same circle (a circle is often written as 4 or 8 curves).</summary>
    private List<Piece> MergeArcs(List<Piece> pieces)
    {
        var merged = new List<Piece>(pieces.Count);
        foreach (var piece in pieces)
        {
            if (merged.Count > 0 && merged[^1].Arc is { } a && piece.Arc is { } b && Same(a, b)
                && Math.Sign(a.Sweep) == Math.Sign(b.Sweep) && Math.Abs(a.Sweep + b.Sweep) < Math.PI * 1.5)
            {
                merged[^1] = new Piece(merged[^1].Start, piece.End, a with { Sweep = a.Sweep + b.Sweep });
            }
            else
            {
                merged.Add(piece);
            }
        }

        return merged;
    }

    private bool Same(Arc2 a, Arc2 b) =>
        a.Center.DistanceTo(b.Center) <= Math.Max(_tolerance, a.Radius * 1e-3) && Math.Abs(a.Radius - b.Radius) <= Math.Max(_tolerance, a.Radius * 1e-3);

    // ------------------------------------------------------------------ text

    private sealed class TextLine(Letter first, Point2 start, Point2 end, double size)
    {
        public Letter First { get; } = first;
        public Point2 Start { get; } = start;
        public Point2 End { get; set; } = end;
        public double Size { get; } = size;
        public System.Text.StringBuilder Content { get; } = new();
    }

    private void Text()
    {
        TextLine? line = null;
        var invisible = 0;
        foreach (var word in _page.GetWords())
        {
            _cancel.ThrowIfCancellationRequested();
            var letters = word.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
            if (letters.Count == 0)
            {
                continue;
            }

            if (letters.All(l => l.RenderingMode is TextRenderingMode.Neither or TextRenderingMode.NeitherClip))
            {
                invisible++;
                continue;
            }

            var start = Map(letters[0].StartBaseLine);
            var end = Map(letters[^1].EndBaseLine);
            var size = letters[0].PointSize * _k;
            var text = string.Concat(letters.Select(l => l.Value));
            if (line is not null && Continues(line, start, end, size))
            {
                line.Content.Append(' ').Append(text);
                line.End = end;
                continue;
            }

            Emit(line);
            line = new TextLine(letters[0], start, end, size);
            line.Content.Append(text);
        }

        Emit(line);
        if (invisible > 0)
        {
            _report.Note($"{invisible} invisible word(s) were left out (hidden text, often added by scanning software).");
        }
    }

    /// <summary>True when a word sits on the same baseline just after the line, so it belongs to it.</summary>
    private static bool Continues(TextLine line, Point2 start, Point2 end, double size)
    {
        if (Math.Abs(size - line.Size) > line.Size * 0.1)
        {
            return false;
        }

        var direction = line.End - line.Start;
        if (direction.Length < 1e-12)
        {
            return false;
        }

        var unit = direction / direction.Length;
        var wordDirection = end - start;
        if (wordDirection.Length > 1e-12 && Math.Abs(unit.Cross(wordDirection / wordDirection.Length)) > 0.02)
        {
            return false;
        }

        var offset = start - line.End;
        var along = offset.Dot(unit);
        var across = Math.Abs(unit.Cross(offset));
        return across < size * 0.3 && along > -size * 0.1 && along < size * 1.5;
    }

    private void Emit(TextLine? line)
    {
        if (line is null)
        {
            return;
        }

        _report.Total++;
        var content = line.Content.ToString();
        if (content.Length > TextEntity.MaxLength)
        {
            content = content[..TextEntity.MaxLength];
        }

        var direction = line.End - line.Start;
        var rotation = direction.Length > 1e-12 ? Angles.Normalize(Math.Atan2(direction.Y, direction.X)) : 0;
        var height = line.Size * CapHeightRatio;
        _report.Degraded("text", "shown in the drawing's Standard text style; the PDF font and exact height are not kept");
        Add(new TextEntity(EntityId.New(), TextLayer, line.Start, content, height, rotation, TextStyle.CreateStandard()) { Color = Color(line.First.Color) });
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Page point to model millimetres. PdfPig already reports points as the page is shown (its /Rotate applied,
    /// verified for 0/90/180/270 in tests), so only the crop box origin of an unrotated page is removed and the scale
    /// applied. A rotated page with a crop box away from the origin keeps PdfPig's placement (noted in the report).
    /// </summary>
    private Point2 Map(PdfPoint p) => _rotation == 0
        ? new Point2((p.X - _box.Left) * _k, (p.Y - _box.Bottom) * _k)
        : new Point2(p.X * _k, p.Y * _k);

    /// <summary>Black and white map to the layer colour (they mean "ink" and would vanish on a dark background).</summary>
    private static CadColor Color(IColor? color)
    {
        if (color is null)
        {
            return CadColor.ByLayer;
        }

        var (r, g, b) = color.ToRGBValues();
        if (IsNear(r, g, b, 0) || IsNear(r, g, b, 1))
        {
            return CadColor.ByLayer;
        }

        return CadColor.FromRgb(ToByte(r), ToByte(g), ToByte(b));
    }

    private static bool IsWhite(IColor? color)
    {
        if (color is null)
        {
            return false;
        }

        var (r, g, b) = color.ToRGBValues();
        return IsNear(r, g, b, 1);
    }

    private static bool IsNear(double r, double g, double b, double value) =>
        Math.Abs(r - value) < 0.06 && Math.Abs(g - value) < 0.06 && Math.Abs(b - value) < 0.06;

    private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);

    private static Point2 Bezier(Point2 p0, Point2 p1, Point2 p2, Point2 p3, double t)
    {
        var u = 1 - t;
        var a = u * u * u;
        var b = 3 * u * u * t;
        var c = 3 * u * t * t;
        var d = t * t * t;
        return new Point2((a * p0.X) + (b * p1.X) + (c * p2.X) + (d * p3.X), (a * p0.Y) + (b * p1.Y) + (c * p2.Y) + (d * p3.Y));
    }

    private static double DistanceToChord(Point2 p, Point2 a, Point2 b)
    {
        var ab = b - a;
        var length = ab.Length;
        return length < 1e-12 ? p.DistanceTo(a) : Math.Abs(ab.Cross(p - a)) / length;
    }

    private static Point2? Circumcentre(Point2 a, Point2 b, Point2 c)
    {
        var d = 2 * ((a.X * (b.Y - c.Y)) + (b.X * (c.Y - a.Y)) + (c.X * (a.Y - b.Y)));
        var scale = Math.Max(a.DistanceTo(b), b.DistanceTo(c));
        if (Math.Abs(d) <= 1e-9 * scale * scale)
        {
            return null;
        }

        var a2 = (a.X * a.X) + (a.Y * a.Y);
        var b2 = (b.X * b.X) + (b.Y * b.Y);
        var c2 = (c.X * c.X) + (c.Y * c.Y);
        return new Point2(
            ((a2 * (b.Y - c.Y)) + (b2 * (c.Y - a.Y)) + (c2 * (a.Y - b.Y))) / d,
            ((a2 * (c.X - b.X)) + (b2 * (a.X - c.X)) + (c2 * (b.X - a.X))) / d);
    }

    private static double Positive(double angle)
    {
        var a = angle % Angles.TwoPi;
        return a <= 0 ? a + Angles.TwoPi : a;
    }
}
