namespace AxisCAD.Geometry;

/// <summary>
/// Circular arc: centre, radius, start angle and signed sweep (radians; positive = counter-clockwise).
/// This is the single internal arc convention (docs/ARCHITECTURE.md §2).
/// </summary>
public readonly record struct Arc2(Point2 Center, double Radius, double StartAngle, double Sweep)
{
    public double EndAngle => StartAngle + Sweep;
    public Point2 StartPoint => PointAt(StartAngle);
    public Point2 EndPoint => PointAt(EndAngle);
    public double Length => Radius * Math.Abs(Sweep);
    public Point2 MidPoint => PointAt(StartAngle + (Sweep / 2));

    public Point2 PointAt(double angle)
    {
        var (s, c) = Math.SinCos(angle);
        return new(Center.X + (Radius * c), Center.Y + (Radius * s));
    }

    /// <summary>
    /// Builds the arc for a polyline segment with bulge = tan(sweep/4). Returns false for a straight
    /// segment (|bulge| at or below tolerance) or a zero-length chord.
    /// </summary>
    public static bool TryFromBulge(Point2 start, Point2 end, double bulge, double linearTolerance, out Arc2 arc)
    {
        arc = default;
        if (!double.IsFinite(bulge) || Math.Abs(bulge) <= 1e-12)
        {
            return false;
        }

        var chord = end - start;
        var c = chord.Length;
        if (!(c > linearTolerance))
        {
            return false;
        }

        var sweep = 4 * Math.Atan(bulge);
        var half = c / 2;
        var radius = half / Math.Abs(Math.Sin(sweep / 2));
        var n = new Vector2(-chord.Y / c, chord.X / c); // left normal of start→end
        var offset = half / Math.Tan(sweep / 2);        // signed; flips side for |sweep| > π
        var center = Point2.Midpoint(start, end) + (n * offset);
        var startAngle = (start - center).Angle;
        arc = new Arc2(center, radius, startAngle, sweep);
        return true;
    }

    /// <summary>
    /// The arc from <paramref name="start"/> through <paramref name="through"/> to <paramref name="end"/>.
    /// Returns false for collinear or coincident points (no finite circle). Computed relative to the start
    /// point so it stays accurate for large coordinates.
    /// </summary>
    public static bool TryFromThreePoints(Point2 start, Point2 through, Point2 end, double linearTolerance, out Arc2 arc)
    {
        arc = default;
        if (!TryCircumcenter(start, through, end, linearTolerance, out var center))
        {
            return false;
        }

        var a0 = (start - center).Angle;
        var ccwToEnd = Angles.Normalize((end - center).Angle - a0);
        var ccwToThrough = Angles.Normalize((through - center).Angle - a0);
        var sweep = ccwToThrough <= ccwToEnd ? ccwToEnd : ccwToEnd - Angles.TwoPi;
        arc = new Arc2(center, center.DistanceTo(start), a0, sweep);
        return true;
    }

    /// <summary>Centre of the circle through three points; false when they are (nearly) collinear or coincide.</summary>
    public static bool TryCircumcenter(Point2 a, Point2 b, Point2 c, double linearTolerance, out Point2 center)
    {
        center = default;
        var ab = b - a;
        var ac = c - a;
        var d = 2 * ab.Cross(ac);
        var scale = Math.Max(ab.Length, ac.Length);
        // Collinear when the triangle's height is within tolerance of zero.
        if (!(scale > linearTolerance) || Math.Abs(d) / 2 <= linearTolerance * scale || ab.Length <= linearTolerance
            || ac.Length <= linearTolerance || (c - b).Length <= linearTolerance)
        {
            return false;
        }

        var ab2 = ab.LengthSquared;
        var ac2 = ac.LengthSquared;
        var ux = ((ac.Y * ab2) - (ab.Y * ac2)) / d;
        var uy = ((ab.X * ac2) - (ac.X * ab2)) / d;
        center = a + new Vector2(ux, uy);
        return center.IsFinite;
    }

    /// <summary>True when <paramref name="angle"/> lies on the swept range (inclusive, angular tolerance).</summary>
    public bool ContainsAngle(double angle, double angularTolerance = 1e-10)
    {
        if (Math.Abs(Sweep) >= Angles.TwoPi - angularTolerance)
        {
            return true;
        }

        var rel = Sweep >= 0 ? Angles.Normalize(angle - StartAngle) : Angles.Normalize(StartAngle - angle);
        var span = Math.Abs(Sweep);
        return rel <= span + angularTolerance || rel >= Angles.TwoPi - angularTolerance;
    }

    public Bounds2 Bounds => AxisExtrema().Aggregate(Bounds2.Empty.Include(StartPoint).Include(EndPoint), (b, p) => b.Include(p));

    /// <summary>The axis-extreme points (0°, 90°, 180°, 270°) lying on the sweep, computed without trigonometry.</summary>
    public IEnumerable<Point2> AxisExtrema()
    {
        if (ContainsAngle(0))
        {
            yield return new Point2(Center.X + Radius, Center.Y);
        }

        if (ContainsAngle(Math.PI / 2))
        {
            yield return new Point2(Center.X, Center.Y + Radius);
        }

        if (ContainsAngle(Math.PI))
        {
            yield return new Point2(Center.X - Radius, Center.Y);
        }

        if (ContainsAngle(3 * Math.PI / 2))
        {
            yield return new Point2(Center.X, Center.Y - Radius);
        }
    }

    public Point2 ClosestPoint(Point2 p)
    {
        var d = p - Center;
        if (d.Length > 0 && ContainsAngle(d.Angle))
        {
            return PointAt(d.Angle);
        }

        var s = StartPoint;
        var e = EndPoint;
        return p.DistanceTo(s) <= p.DistanceTo(e) ? s : e;
    }

    public double DistanceTo(Point2 p) => p.DistanceTo(ClosestPoint(p));
}
