using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// The drawn geometry of one dimension (extension lines, dimension line or arc, arrows, text) in model
/// coordinates, built once per immutable dimension instance. Sizes are style size × style scale.
/// </summary>
internal sealed class DimensionGraphics
{
    private readonly List<Point2[]> _strokes = [];
    private readonly List<Curve2> _curves = [];
    private readonly List<Loop2> _fills = [];
    private readonly List<Point2[]> _textFrames = [];
    private readonly HashSet<Point2[]> _glyphs = new(ReferenceEqualityComparer.Instance);
    private (Point2 Start, Point2 End)[] _breakable = [];

    /// <summary>The straight extension and dimension lines before breaks are applied (text strokes excluded).</summary>
    public IReadOnlyList<(Point2 Start, Point2 End)> BreakableLines => _breakable;

    public Bounds2 Bounds { get; private set; } = Bounds2.Empty;

    public static DimensionGraphics Build(DimensionEntity d)
    {
        var g = new DimensionGraphics();
        var s = d.Style;
        var f = s.Scale * d.SizeFactor;
        var k = new Sizes(s.TextHeight * f, s.ArrowSize * f, s.ExtensionOffset * f, s.ExtensionExtend * f, s.TextGap * f);
        switch (d.Kind)
        {
            case DimensionKind.Linear:
            case DimensionKind.Aligned:
                g.BuildLinear(d, k);
                break;
            case DimensionKind.Angular:
                g.BuildAngular(d, k);
                break;
            case DimensionKind.ArcLength:
                g.BuildArcLength(d, k);
                break;
            case DimensionKind.Ordinate:
                g.BuildOrdinate(d, k);
                break;
            default:
                g.BuildRadial(d, k);
                break;
        }

        g._breakable = [.. g._strokes.Where(st => st.Length == 2 && !g._glyphs.Contains(st)).Select(st => (st[0], st[1]))];
        if (d.Breaks is { } breaks)
        {
            g.ApplyBreaks(breaks.Points, k.Arrow > 0 ? k.Arrow : k.Text);
        }

        g.ComputeBounds();
        return g;
    }

    /// <summary>Cuts a gap <paramref name="gap"/> wide, centred on each break point, out of the straight lines it lies on.</summary>
    private void ApplyBreaks(IReadOnlyList<Point2> points, double gap)
    {
        if (!(gap > 0))
        {
            return;
        }

        var result = new List<Point2[]>(_strokes.Count);
        foreach (var stroke in _strokes)
        {
            if (stroke.Length != 2 || _glyphs.Contains(stroke))
            {
                result.Add(stroke);
                continue;
            }

            var (a, b) = (stroke[0], stroke[1]);
            var length = a.DistanceTo(b);
            var tolerance = 1e-6 * Math.Max(1, length);
            var cuts = points
                .Where(p => length > 0 && Intersections.DistanceToSegment(p, a, b) <= tolerance)
                .Select(p => (b - a).Dot(p - a) / length)
                .Select(t => (From: Math.Max(0, t - (gap / 2)), To: Math.Min(length, t + (gap / 2))))
                .OrderBy(c => c.From)
                .ToList();
            if (cuts.Count == 0)
            {
                result.Add(stroke);
                continue;
            }

            var u = (b - a) / length;
            var at = 0.0;
            foreach (var (from, to) in cuts)
            {
                if (from > at + 1e-12)
                {
                    result.Add([a + (u * at), a + (u * from)]);
                }

                at = Math.Max(at, to);
            }

            if (length > at + 1e-12)
            {
                result.Add([a + (u * at), b]);
            }
        }

        _strokes.Clear();
        _strokes.AddRange(result);
    }

    public IEnumerable<DisplayPart> Parts(CadColor color, LayerId layer)
    {
        foreach (var s in _strokes)
        {
            yield return new StrokePart(s, false, color, layer);
        }

        foreach (var c in _curves)
        {
            yield return new CurvePart(c, color, layer, IgnoreLinetype: true);
        }

        if (_fills.Count > 0)
        {
            // Each arrow is its own loop; separate parts so overlapping arrows do not cancel (even-odd).
            foreach (var f in _fills)
            {
                yield return new FillPart([f], color, layer);
            }
        }
    }

    public double DistanceTo(Point2 p)
    {
        var best = double.PositiveInfinity;
        foreach (var s in _strokes)
        {
            for (var i = 1; i < s.Length; i++)
            {
                best = Math.Min(best, Intersections.DistanceToSegment(p, s[i - 1], s[i]));
            }
        }

        foreach (var c in _curves)
        {
            best = Math.Min(best, c.DistanceTo(p));
        }

        foreach (var f in _textFrames.Concat(_fills.Select(l => l.Pieces.Select(x => x.Start).ToArray())))
        {
            if (InsideConvex(f, p))
            {
                return 0;
            }
        }

        return best;
    }

    public bool Crosses(Bounds2 window)
    {
        foreach (var s in _strokes.Concat(_textFrames.Select(f => f.Append(f[0]).ToArray())))
        {
            for (var i = 1; i < s.Length; i++)
            {
                if (Intersections.SegmentIntersectsBounds(s[i - 1], s[i], window))
                {
                    return true;
                }
            }
        }

        foreach (var c in _curves)
        {
            if (c.Kind == CurveKind.Arc ? Intersections.ArcIntersectsBounds(c.Arc, window, 1e-9) : Intersections.SegmentIntersectsBounds(c.Start, c.End, window))
            {
                return true;
            }
        }

        return _textFrames.Any(f => InsideConvex(f, window.Center));
    }

    private static bool InsideConvex(Point2[] poly, Point2 p)
    {
        if (poly.Length < 3)
        {
            return false;
        }

        var sign = 0;
        for (var i = 0; i < poly.Length; i++)
        {
            var c = (poly[(i + 1) % poly.Length] - poly[i]).Cross(p - poly[i]);
            var sc = Math.Sign(c);
            if (sc == 0)
            {
                continue;
            }

            if (sign == 0)
            {
                sign = sc;
            }
            else if (sc != sign)
            {
                return false;
            }
        }

        return true;
    }

    private void ComputeBounds()
    {
        var b = Bounds2.Empty;
        foreach (var p in _strokes.SelectMany(s => s).Concat(_textFrames.SelectMany(f => f)))
        {
            b = b.Include(p);
        }

        foreach (var c in _curves)
        {
            b = b.Union(c.Bounds);
        }

        foreach (var f in _fills)
        {
            b = b.Union(f.Bounds);
        }

        Bounds = b;
    }

    private void Line(Point2 a, Point2 b) => _strokes.Add([a, b]);

    /// <summary>Arrowhead with its tip at <paramref name="tip"/> pointing along <paramref name="direction"/>.</summary>
    private void Arrow(Point2 tip, Vector2 direction, Sizes k, ArrowKind kind)
    {
        if (!direction.TryNormalize(0, out var d))
        {
            return;
        }

        if (kind == ArrowKind.Tick)
        {
            var t = (d + d.Perpendicular) * (k.Arrow / 2 / Math.Sqrt(2));
            Line(tip - t, tip + t);
            return;
        }

        var back = tip - (d * k.Arrow);
        var w = d.Perpendicular * (k.Arrow / 6);
        if (Loop2.TryFromPoints([tip, back + w, back - w], 1e-12, out _) is { } loop)
        {
            _fills.Add(loop);
        }
    }

    /// <summary>Adds text with its bottom-centre (or top-centre) at <paramref name="anchor"/>, reading along <paramref name="direction"/>.</summary>
    private void Text(string text, Point2 anchor, Vector2 direction, Sizes k, TextHAlign h = TextHAlign.Center, TextVAlign v = TextVAlign.Bottom)
    {
        if (!direction.TryNormalize(0, out var d))
        {
            d = Vector2.UnitX;
        }

        var layout = TextLayout.Create(text, k.Text, 1, 0, 0, h, v);
        var n = d.Perpendicular;
        Point2 W(Point2 local) => anchor + (d * local.X) + (n * local.Y);
        foreach (var stroke in layout.Strokes)
        {
            Point2[] glyph = [.. stroke.Select(W)];
            _glyphs.Add(glyph);
            _strokes.Add(glyph);
        }

        var box = layout.Box;
        _textFrames.Add([W(new(box.MinX, box.MinY)), W(new(box.MaxX, box.MinY)), W(new(box.MaxX, box.MaxY)), W(new(box.MinX, box.MaxY))]);
    }

    /// <summary>The reading direction for text along <paramref name="u"/>: never upside down.</summary>
    private static Vector2 Readable(Vector2 u)
    {
        var a = Angles.Normalize(u.Angle);
        return a > (Math.PI / 2) + 1e-9 && a <= (3 * Math.PI / 2) + 1e-9 ? -u : u;
    }

    private void BuildLinear(DimensionEntity d, Sizes k)
    {
        Vector2 u;
        if (d.Kind == DimensionKind.Linear)
        {
            u = new Vector2(Math.Cos(d.Rotation), Math.Sin(d.Rotation));
        }
        else if (!(d.P2 - d.P1).TryNormalize(0, out u))
        {
            u = Vector2.UnitX;
        }

        var d1 = d.LinePoint + (u * (d.P1 - d.LinePoint).Dot(u));
        var d2 = d.LinePoint + (u * (d.P2 - d.LinePoint).Dot(u));
        Extension(d.P1, d1, k);
        Extension(d.P2, d2, k);
        Line(d1, d2);
        var length = d1.DistanceTo(d2);
        if (length > 0)
        {
            if (length >= 2.5 * k.Arrow || d.Style.Arrow == ArrowKind.Tick)
            {
                Arrow(d1, d1 - d2, k, d.Style.Arrow);
                Arrow(d2, d2 - d1, k, d.Style.Arrow);
            }
            else
            {
                // Too short for arrows inside: arrows point in from outside on extended dimension line.
                var w = (d2 - d1) / length;
                Line(d1, d1 - (w * 2 * k.Arrow));
                Line(d2, d2 + (w * 2 * k.Arrow));
                Arrow(d1, w, k, d.Style.Arrow);
                Arrow(d2, -w, k, d.Style.Arrow);
            }
        }

        var td = Readable(u);
        Text(d.DisplayText, Point2.Midpoint(d1, d2) + (td.Perpendicular * k.Gap), td, k);
    }

    private void Extension(Point2 origin, Point2 onLine, Sizes k)
    {
        var v = onLine - origin;
        var len = v.Length;
        if (!(len > k.Offset))
        {
            return;
        }

        var dir = v / len;
        Line(origin + (dir * k.Offset), onLine + (dir * k.Extend));
    }

    private void BuildRadial(DimensionEntity d, Sizes k)
    {
        var c = d.P3;
        var r = d.P1.DistanceTo(c);
        var a = d.LinePoint - c;
        if (!a.TryNormalize(0, out var dir) && !(d.P1 - c).TryNormalize(0, out dir))
        {
            dir = Vector2.UnitX;
        }

        var pc = c + (dir * r);
        var outside = a.Length > r;
        if (d.Kind == DimensionKind.Diameter)
        {
            var opposite = c - (dir * r);
            if (outside)
            {
                Line(pc, d.LinePoint);
                Arrow(pc, -dir, k, ArrowKind.Closed);
            }
            else
            {
                Line(opposite, pc);
                Arrow(pc, dir, k, ArrowKind.Closed);
                Arrow(opposite, -dir, k, ArrowKind.Closed);
            }
        }
        else if (outside)
        {
            Line(pc, d.LinePoint);
            Arrow(pc, -dir, k, ArrowKind.Closed);
        }
        else
        {
            Line(c, pc);
            Arrow(pc, dir, k, ArrowKind.Closed);
        }

        if (outside)
        {
            // Horizontal text beside the end of the leader, on the side the leader points to.
            var right = dir.X >= 0;
            Text(d.DisplayText, d.LinePoint + new Vector2(right ? k.Gap : -k.Gap, 0), Vector2.UnitX, k,
                right ? TextHAlign.Left : TextHAlign.Right, TextVAlign.Middle);
        }
        else
        {
            var td = Readable(dir);
            Text(d.DisplayText, d.LinePoint + (td.Perpendicular * k.Gap), td, k);
        }
    }

    private void BuildAngular(DimensionEntity d, Sizes k)
    {
        var v = d.P3;
        var (start, sweep, startRay, endRay) = d.AngularSector();
        var radius = d.LinePoint.DistanceTo(v);
        if (!(radius > 0))
        {
            radius = Math.Min(d.P1.DistanceTo(v), d.P2.DistanceTo(v));
        }

        var arc = new Arc2(v, radius, start, sweep);
        _curves.Add(Curve2.FromArc(arc));
        AngularExtension(d, v, startRay, radius, k);
        AngularExtension(d, v, endRay, radius, k);

        var s = arc.StartPoint;
        var e = arc.EndPoint;
        var tangentStart = new Vector2(-Math.Sin(start), Math.Cos(start));
        var tangentEnd = new Vector2(-Math.Sin(start + sweep), Math.Cos(start + sweep));
        if (arc.Length >= 2.5 * k.Arrow)
        {
            Arrow(s, -tangentStart, k, ArrowKind.Closed);
            Arrow(e, tangentEnd, k, ArrowKind.Closed);
        }
        else
        {
            Arrow(s, tangentStart, k, ArrowKind.Closed);
            Arrow(e, -tangentEnd, k, ArrowKind.Closed);
        }

        var mid = start + (sweep / 2);
        var m = new Vector2(Math.Cos(mid), Math.Sin(mid));
        var td = Readable(m.Perpendicular);
        var outward = td.Perpendicular.Dot(m) > 0;
        Text(d.DisplayText, v + (m * (radius + k.Gap)), td, k, TextHAlign.Center, outward ? TextVAlign.Bottom : TextVAlign.Top);
    }

    /// <summary>
    /// Arc length: a dimension arc concentric with the measured arc through <see cref="DimensionEntity.LinePoint"/>,
    /// radial extension lines from the arc ends, arrows at both ends and the text at the middle of the arc.
    /// </summary>
    private void BuildArcLength(DimensionEntity d, Sizes k)
    {
        var c = d.P3;
        var r = d.P1.DistanceTo(c);
        var radius = d.LinePoint.DistanceTo(c);
        if (!(radius > 0))
        {
            radius = r;
        }

        var start = (d.P1 - c).Angle;
        var sweep = d.ArcSweep;
        var arc = new Arc2(c, radius, start, sweep);
        _curves.Add(Curve2.FromArc(arc));
        foreach (var end in (ReadOnlySpan<Point2>)[d.P1, d.P2])
        {
            var u = (end - c) / r;
            var gap = radius - r;
            if (Math.Abs(gap) > k.Offset)
            {
                var s = Math.Sign(gap);
                Line(end + (u * (s * k.Offset)), c + (u * (radius + (s * k.Extend))));
            }
        }

        var tangentStart = new Vector2(-Math.Sin(start), Math.Cos(start));
        var tangentEnd = new Vector2(-Math.Sin(start + sweep), Math.Cos(start + sweep));
        var inside = arc.Length >= 2.5 * k.Arrow;
        Arrow(arc.StartPoint, inside ? -tangentStart : tangentStart, k, d.Style.Arrow);
        Arrow(arc.EndPoint, inside ? tangentEnd : -tangentEnd, k, d.Style.Arrow);

        var mid = start + (sweep / 2);
        var m = new Vector2(Math.Cos(mid), Math.Sin(mid));
        var td = Readable(m.Perpendicular);
        var outward = td.Perpendicular.Dot(m) > 0;

        // The arc sign goes above the value (drafting practice) rather than in front of it.
        var text = d.DisplayText;
        var sign = text.StartsWith('⌒');
        Text(sign ? text[1..] : text, c + (m * (radius + k.Gap)), td, k, TextHAlign.Center, outward ? TextVAlign.Bottom : TextVAlign.Top);
        if (sign && text.Length > 1)
        {
            ArcSignAbove(_textFrames[^1], td, k);
        }
    }

    /// <summary>A shallow arc over the text in <paramref name="frame"/> (corners bottom-left, bottom-right, top-right, top-left).</summary>
    private void ArcSignAbove(Point2[] frame, Vector2 readingDirection, Sizes k)
    {
        var up = readingDirection.Perpendicular;
        var halfWidth = frame[0].DistanceTo(frame[1]) * 0.4;
        var rise = k.Text * 0.35;
        var baseCentre = Point2.Midpoint(frame[2], frame[3]) + (up * (k.Text * 0.4));
        var points = new Point2[13];
        for (var i = 0; i < points.Length; i++)
        {
            var a = Math.PI * i / (points.Length - 1);
            points[i] = baseCentre + (readingDirection * (-halfWidth * Math.Cos(a))) + (up * (rise * Math.Sin(a)));
        }

        _strokes.Add(points);
    }

    /// <summary>
    /// Ordinate: a leader from the feature point, square to the measured direction, to
    /// <see cref="DimensionEntity.LinePoint"/>, with a jog in its middle third when the end is offset sideways; the
    /// text continues the leader beyond its end.
    /// </summary>
    private void BuildOrdinate(DimensionEntity d, Sizes k)
    {
        var u = d.Direction;
        var n = u.Perpendicular;
        var w = d.LinePoint - d.P1;
        var along = w.Dot(n);
        var side = along >= 0 ? 1.0 : -1.0;
        var reach = Math.Abs(along);
        var lateral = w.Dot(u);
        var s = n * side;
        var start = d.P1 + (s * Math.Min(k.Offset, reach));
        if (Math.Abs(lateral) <= 1e-12)
        {
            Line(start, d.LinePoint);
        }
        else
        {
            var b = d.P1 + (s * Math.Max(Math.Min(k.Offset, reach), reach / 3));
            var c = b + (u * lateral) + (s * (reach / 3));
            _strokes.Add([start, b, c, d.LinePoint]);
        }

        var td = Readable(s);
        var forward = td.Dot(s) > 0;
        Text(d.DisplayText, d.LinePoint + (s * k.Gap), td, k, forward ? TextHAlign.Left : TextHAlign.Right, TextVAlign.Middle);
    }

    /// <summary>Extension along a ray when the arc lies beyond the measured point on that ray.</summary>
    private void AngularExtension(DimensionEntity d, Point2 vertex, Vector2 ray, double radius, Sizes k)
    {
        if (!ray.TryNormalize(0, out var u))
        {
            return;
        }

        // The defining point on this ray (P1 or P2) when the ray points toward it; else the line passes the vertex.
        var reach = 0.0;
        foreach (var p in (ReadOnlySpan<Point2>)[d.P1, d.P2])
        {
            var w = p - vertex;
            if (Math.Abs(w.Cross(u)) <= 1e-9 * w.Length && w.Dot(u) > reach)
            {
                reach = w.Dot(u);
            }
        }

        if (radius > reach + k.Offset)
        {
            Line(vertex + (u * (reach + k.Offset)), vertex + (u * (radius + k.Extend)));
        }
    }

    private readonly record struct Sizes(double Text, double Arrow, double Offset, double Extend, double Gap);
}
