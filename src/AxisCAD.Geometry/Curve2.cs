namespace AxisCAD.Geometry;

public enum CurveKind
{
    Segment,
    Arc,
    Circle,

    /// <summary>Full ellipse or elliptical arc (see <see cref="Curve2.Ellipse"/>).</summary>
    Ellipse,
}

/// <summary>
/// Bounded planar curve primitive used by snapping and editing: a straight segment, a circular arc
/// (signed sweep), a full circle, or an ellipse/elliptical arc. Parameter t runs 0→1 from start to end (by
/// length for segments, by angle for arcs, by eccentric angle for ellipses; a circle starts at angle 0
/// counterclockwise).
/// </summary>
public readonly record struct Curve2
{
    private Curve2(CurveKind kind, Point2 start, Point2 end, Arc2 arc, Ellipse2 ellipse = default)
    {
        Kind = kind;
        Start = start;
        End = end;
        Arc = arc;
        Ellipse = ellipse;
    }

    public CurveKind Kind { get; }

    /// <summary>Start point (for a circle, the point at angle 0).</summary>
    public Point2 Start { get; }

    public Point2 End { get; }

    /// <summary>Arc data for arcs and circles; default for other kinds.</summary>
    public Arc2 Arc { get; }

    /// <summary>Ellipse data for <see cref="CurveKind.Ellipse"/>; default for other kinds.</summary>
    public Ellipse2 Ellipse { get; }

    public bool IsClosed => Kind == CurveKind.Circle || (IsEllipse && Ellipse.IsFull);

    private bool IsEllipse => Kind == CurveKind.Ellipse;

    public static Curve2 Segment(Point2 a, Point2 b) => new(CurveKind.Segment, a, b, default);

    public static Curve2 FromArc(Arc2 arc) => new(CurveKind.Arc, arc.StartPoint, arc.EndPoint, arc);

    /// <summary>Arc whose end points are known exactly (e.g. polyline vertices) and must not be recomputed.</summary>
    public static Curve2 FromArc(Arc2 arc, Point2 exactStart, Point2 exactEnd) => new(CurveKind.Arc, exactStart, exactEnd, arc);

    public static Curve2 Circle(Point2 center, double radius)
    {
        var start = new Point2(center.X + radius, center.Y);
        return new(CurveKind.Circle, start, start, new Arc2(center, radius, 0, Angles.TwoPi));
    }

    public static Curve2 FromEllipse(Ellipse2 e) => new(CurveKind.Ellipse, e.StartPoint, e.EndPoint, default, e);

    public double Length => Kind switch
    {
        CurveKind.Segment => Start.DistanceTo(End),
        CurveKind.Ellipse => Ellipse.Length,
        _ => Arc.Length,
    };

    public Point2 MidPoint => Kind switch
    {
        CurveKind.Segment => Point2.Midpoint(Start, End),
        CurveKind.Ellipse => Ellipse.MidPoint,
        _ => Arc.MidPoint,
    };

    public Bounds2 Bounds => Kind switch
    {
        CurveKind.Segment => Bounds2.FromPoints(Start, End),
        CurveKind.Ellipse => Ellipse.Bounds,
        _ => Arc.Bounds,
    };

    public Point2 PointAt(double t) => Kind switch
    {
        CurveKind.Segment => Point2.Lerp(Start, End, t),
        CurveKind.Ellipse => Ellipse.PointAtParam(Ellipse.StartParam + (Ellipse.Sweep * t)),
        _ => Arc.PointAt(Arc.StartAngle + (Arc.Sweep * t)),
    };

    /// <summary>Unit tangent in the direction of increasing t.</summary>
    public Vector2 TangentAt(double t)
    {
        if (Kind == CurveKind.Segment)
        {
            return (End - Start).TryNormalize(0, out var u) ? u : Vector2.UnitX;
        }

        if (IsEllipse)
        {
            var d = Ellipse.DerivativeAt(Ellipse.StartParam + (Ellipse.Sweep * t)) * Math.Sign(Ellipse.Sweep);
            return d.TryNormalize(0, out var e) ? e : Vector2.UnitX;
        }

        var angle = Arc.StartAngle + (Arc.Sweep * t);
        var (s, c) = Math.SinCos(angle);
        var radial = new Vector2(-s, c); // counterclockwise tangent
        return Arc.Sweep >= 0 ? radial : -radial;
    }

    /// <summary>
    /// Parameter of the projection of <paramref name="p"/> onto the curve's carrier (infinite line, full
    /// circle or full ellipse). Values outside [0,1] are beyond the ends; for arcs the nearer side of the gap is chosen.
    /// </summary>
    public double ParameterOf(Point2 p)
    {
        if (Kind == CurveKind.Segment)
        {
            var d = End - Start;
            var len2 = d.LengthSquared;
            return len2 > 0 ? (p - Start).Dot(d) / len2 : 0;
        }

        var angle = IsEllipse ? Ellipse.ParamOf(p) : (p - Arc.Center).Angle;
        var startAngle = IsEllipse ? Ellipse.StartParam : Arc.StartAngle;
        var sweep = IsEllipse ? Ellipse.Sweep : Arc.Sweep;
        var span = Math.Abs(sweep);
        var rel = sweep >= 0 ? Angles.Normalize(angle - startAngle) : Angles.Normalize(startAngle - angle);
        if (IsClosed)
        {
            return rel / Angles.TwoPi;
        }

        if (rel > span)
        {
            // In the gap: report as before-start (negative) or after-end (> 1), whichever is nearer.
            var after = rel - span;
            var before = Angles.TwoPi - rel;
            return after <= before ? rel / span : -before / span;
        }

        return rel / span;
    }

    /// <summary>True when <paramref name="p"/> (assumed on the carrier) lies on the bounded curve within tolerance.</summary>
    public bool ContainsProjected(Point2 p, double linearTolerance)
    {
        if (IsClosed)
        {
            return true;
        }

        var t = ParameterOf(p);
        var slack = Length > 0 ? linearTolerance / Length : 0;
        return t >= -slack && t <= 1 + slack;
    }

    public Point2 ClosestPoint(Point2 p) => Kind switch
    {
        CurveKind.Segment => Intersections.ClosestPointOnSegment(p, Start, End),
        CurveKind.Ellipse => Ellipse.ClosestPoint(p),
        _ => Arc.ClosestPoint(p),
    };

    public double DistanceTo(Point2 p) => p.DistanceTo(ClosestPoint(p));

    /// <summary>The sub-curve between parameters t0 and t1 (t0 &lt; t1, may extend beyond [0,1] for segments and arcs).</summary>
    public Curve2 Between(double t0, double t1)
    {
        if (Kind == CurveKind.Segment)
        {
            return Segment(PointAt(t0), PointAt(t1));
        }

        if (IsEllipse)
        {
            var e = Ellipse;
            return FromEllipse(e with { StartParam = e.StartParam + (e.Sweep * t0), Sweep = e.Sweep * (t1 - t0) });
        }

        var start = Arc.StartAngle + (Arc.Sweep * t0);
        return FromArc(new Arc2(Arc.Center, Arc.Radius, start, Arc.Sweep * (t1 - t0)));
    }

    public Curve2 Reversed() => Kind switch
    {
        CurveKind.Segment => Segment(End, Start),
        CurveKind.Arc => FromArc(new Arc2(Arc.Center, Arc.Radius, Arc.EndAngle, -Arc.Sweep), End, Start),
        CurveKind.Ellipse => new Curve2(CurveKind.Ellipse, End, Start, default, Ellipse with { StartParam = Ellipse.EndParam, Sweep = -Ellipse.Sweep }),
        _ => this,
    };
}

public enum LineRelation
{
    /// <summary>The carriers meet in exactly one point.</summary>
    Intersecting,

    /// <summary>Distinct parallel carriers: no intersection.</summary>
    Parallel,

    /// <summary>Same carrier line (overlapping or collinear): infinitely many or ambiguous.</summary>
    Coincident,
}

/// <summary>
/// Intersections between curve primitives (G-01). Computed on the carriers (infinite line / full circle /
/// full ellipse) in coordinates relative to one input to stay accurate far from the origin, then filtered to
/// the bounded curves unless extension is requested. Tangency within tolerance yields a single point. No
/// division by zero. Ellipse–line is exact; ellipse–circle/arc/ellipse is numeric (<see cref="Ellipse2"/>).
/// </summary>
public static class CurveIntersections
{
    public static IReadOnlyList<Point2> Intersect(Curve2 a, Curve2 b, double linearTolerance, bool extendA = false, bool extendB = false)
    {
        var raw = Carriers(a, b, linearTolerance);
        var result = new List<Point2>(raw.Count);
        foreach (var p in raw)
        {
            if ((extendA || a.ContainsProjected(p, linearTolerance)) && (extendB || b.ContainsProjected(p, linearTolerance))
                && !result.Any(q => q.DistanceTo(p) <= linearTolerance))
            {
                result.Add(p);
            }
        }

        return result;
    }

    /// <summary>Classifies two lines through (p, p+r) and (q, q+s); <paramref name="t"/> is the parameter along the first.</summary>
    public static LineRelation LineLine(Point2 p, Vector2 r, Point2 q, Vector2 s, double linearTolerance, out double t)
    {
        t = double.NaN;
        var rl = r.Length;
        var sl = s.Length;
        if (!(rl > 0) || !(sl > 0))
        {
            return LineRelation.Parallel;
        }

        var denom = r.Cross(s);
        var qp = q - p;
        // Parallel when the angle between them is negligible relative to the tolerance at this scale.
        if (Math.Abs(denom) <= 1e-12 * rl * sl)
        {
            var offset = Math.Abs(qp.Cross(r)) / rl; // distance between the carriers
            return offset <= linearTolerance ? LineRelation.Coincident : LineRelation.Parallel;
        }

        t = qp.Cross(s) / denom;
        return LineRelation.Intersecting;
    }

    /// <summary>Points where the line through <paramref name="p"/> with direction <paramref name="d"/> meets the circle.</summary>
    public static IReadOnlyList<Point2> LineCircle(Point2 p, Vector2 d, Point2 center, double radius, double linearTolerance)
    {
        if (!d.TryNormalize(0, out var u) || !(radius > 0))
        {
            return [];
        }

        var toCenter = center - p;
        var along = toCenter.Dot(u);
        var foot = p + (u * along);
        var h = Math.Abs(toCenter.Cross(u)); // distance from centre to the line
        if (h > radius + linearTolerance)
        {
            return [];
        }

        if (Math.Abs(h - radius) <= linearTolerance)
        {
            return [foot]; // tangent
        }

        var half = Math.Sqrt(Math.Max(0, (radius - h) * (radius + h)));
        return [foot - (u * half), foot + (u * half)];
    }

    public static IReadOnlyList<Point2> CircleCircle(Point2 c1, double r1, Point2 c2, double r2, double linearTolerance)
    {
        var v = c2 - c1;
        var d = v.Length;
        if (!(d > linearTolerance))
        {
            return []; // concentric: none or coincident (ambiguous)
        }

        if (d > r1 + r2 + linearTolerance || d < Math.Abs(r1 - r2) - linearTolerance)
        {
            return [];
        }

        var u = v / d;
        var a = ((d * d) + (r1 * r1) - (r2 * r2)) / (2 * d);
        var h2 = (r1 * r1) - (a * a);
        var basePoint = c1 + (u * a);
        if (h2 <= 0 || Math.Abs(d - (r1 + r2)) <= linearTolerance || Math.Abs(d - Math.Abs(r1 - r2)) <= linearTolerance)
        {
            return [c1 + (u * Math.Clamp(a, -r1, r1))]; // tangent
        }

        var h = Math.Sqrt(h2);
        var n = u.Perpendicular;
        return [basePoint + (n * h), basePoint - (n * h)];
    }

    private static IReadOnlyList<Point2> Carriers(Curve2 a, Curve2 b, double tol)
    {
        if (a.Kind == CurveKind.Ellipse || b.Kind == CurveKind.Ellipse)
        {
            return a.Kind == CurveKind.Ellipse ? EllipseCarriers(a, b, tol) : EllipseCarriers(b, a, tol);
        }

        var aLine = a.Kind == CurveKind.Segment;
        var bLine = b.Kind == CurveKind.Segment;
        if (aLine && bLine)
        {
            return LineLine(a.Start, a.End - a.Start, b.Start, b.End - b.Start, tol, out var t) == LineRelation.Intersecting
                ? [a.Start + ((a.End - a.Start) * t)]
                : [];
        }

        if (aLine)
        {
            return LineCircle(a.Start, a.End - a.Start, b.Arc.Center, b.Arc.Radius, tol);
        }

        if (bLine)
        {
            return LineCircle(b.Start, b.End - b.Start, a.Arc.Center, a.Arc.Radius, tol);
        }

        return CircleCircle(a.Arc.Center, a.Arc.Radius, b.Arc.Center, b.Arc.Radius, tol);
    }

    /// <summary>Ellipse carrier against any carrier: exact for lines, numeric (sampled and bisected) otherwise.</summary>
    private static IReadOnlyList<Point2> EllipseCarriers(Curve2 ellipse, Curve2 other, double tol)
    {
        var e = ellipse.Ellipse with { StartParam = 0, Sweep = Angles.TwoPi };
        switch (other.Kind)
        {
            case CurveKind.Segment:
                return e.IntersectLine(other.Start, other.End - other.Start, tol);
            case CurveKind.Ellipse:
                {
                    var o = other.Ellipse with { StartParam = 0, Sweep = Angles.TwoPi };
                    return e.IntersectImplicit(o.Implicit, o.DistanceTo, tol);
                }

            default:
                {
                    var c = other.Arc.Center;
                    var r = other.Arc.Radius;
                    return e.IntersectImplicit(p => p.DistanceTo(c) - r, p => Math.Abs(p.DistanceTo(c) - r), tol);
                }
        }
    }
}
