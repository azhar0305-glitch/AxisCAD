namespace AxisCAD.Geometry;

/// <summary>
/// Ellipse or elliptical arc: P(t) = Center + MajorAxis·cos t + MinorAxis·sin t, where MinorAxis is
/// MajorAxis rotated +90° and scaled by <see cref="Ratio"/>. The parameter t is the eccentric angle (not the
/// polar angle of the point). The arc runs from <see cref="StartParam"/> through the signed
/// <see cref="Sweep"/>; |Sweep| = 2π is the full ellipse. Line intersections are exact (affine map to the unit
/// circle); closest point, perpendicular feet, length and curve–curve intersections are numeric with
/// documented tolerances (D-020).
/// </summary>
public readonly record struct Ellipse2(Point2 Center, Vector2 MajorAxis, double Ratio, double StartParam, double Sweep)
{
    /// <summary>Samples per full turn for numeric root bracketing.</summary>
    public const int Samples = 256;

    public static Ellipse2 Full(Point2 center, Vector2 majorAxis, double ratio) => new(center, majorAxis, ratio, 0, Angles.TwoPi);

    public double MajorRadius => MajorAxis.Length;

    public double MinorRadius => MajorRadius * Ratio;

    public Vector2 MinorAxis => MajorAxis.Perpendicular * Ratio;

    /// <summary>Angle of the major axis.</summary>
    public double Rotation => MajorAxis.Angle;

    public double EndParam => StartParam + Sweep;

    public bool IsFull => Math.Abs(Math.Abs(Sweep) - Angles.TwoPi) <= 1e-12;

    public Point2 StartPoint => PointAtParam(StartParam);

    public Point2 EndPoint => PointAtParam(EndParam);

    public Point2 PointAtParam(double t)
    {
        var (s, c) = Math.SinCos(t);
        var m = MinorAxis;
        return new Point2(Center.X + (MajorAxis.X * c) + (m.X * s), Center.Y + (MajorAxis.Y * c) + (m.Y * s));
    }

    /// <summary>dP/dt.</summary>
    public Vector2 DerivativeAt(double t)
    {
        var (s, c) = Math.SinCos(t);
        return (MajorAxis * -s) + (MinorAxis * c);
    }

    /// <summary>Eccentric angle of a point (exact for points on the curve; the radial projection otherwise).</summary>
    public double ParamOf(Point2 p)
    {
        var a = MajorRadius;
        var b = MinorRadius;
        var d = p - Center;
        var u = d.Dot(MajorAxis) / a;
        var v = d.Dot(MajorAxis.Perpendicular) / a;
        return Math.Atan2(v / b, u / a);
    }

    /// <summary>True when the eccentric angle lies on the arc.</summary>
    public bool ContainsParam(double t, double angularTolerance = 1e-10)
    {
        if (IsFull)
        {
            return true;
        }

        var rel = Sweep >= 0 ? Angles.Normalize(t - StartParam) : Angles.Normalize(StartParam - t);
        return rel <= Math.Abs(Sweep) + angularTolerance || rel >= Angles.TwoPi - angularTolerance;
    }

    /// <summary>Implicit value (u/a)² + (v/b)² − 1 in the ellipse frame: negative inside, zero on, positive outside.</summary>
    public double Implicit(Point2 p)
    {
        var a = MajorRadius;
        var d = p - Center;
        var u = d.Dot(MajorAxis) / (a * a);
        var v = d.Dot(MajorAxis.Perpendicular) / (a * MinorRadius);
        return (u * u) + (v * v) - 1;
    }

    /// <summary>End points of both axes (the four "quadrant" points) that lie on the arc.</summary>
    public IEnumerable<Point2> AxisPoints()
    {
        for (var k = 0; k < 4; k++)
        {
            var t = k * Math.PI / 2;
            if (ContainsParam(t))
            {
                yield return PointAtParam(t);
            }
        }
    }

    /// <summary>Exact axis-aligned bounds from the parameters of horizontal and vertical extrema.</summary>
    public Bounds2 Bounds
    {
        get
        {
            var m = MinorAxis;
            var b = IsFull ? Bounds2.Empty : Bounds2.Empty.Include(StartPoint).Include(EndPoint);
            var tx = Math.Atan2(m.X, MajorAxis.X);
            var ty = Math.Atan2(m.Y, MajorAxis.Y);
            foreach (var t in new[] { tx, tx + Math.PI, ty, ty + Math.PI })
            {
                if (ContainsParam(t))
                {
                    b = b.Include(PointAtParam(t));
                }
            }

            return b;
        }
    }

    /// <summary>Arc length between eccentric angles (signed by direction), Gauss–Legendre on 32 panels per turn.</summary>
    public double LengthBetween(double t0, double t1)
    {
        var span = t1 - t0;
        var panels = Math.Max(1, (int)Math.Ceiling(Math.Abs(span) / Angles.TwoPi * 32));
        var h = span / panels;
        var sum = 0.0;
        for (var i = 0; i < panels; i++)
        {
            var mid = t0 + ((i + 0.5) * h);
            for (var k = 0; k < GaussNodes.Length; k++)
            {
                sum += GaussWeights[k] * DerivativeAt(mid + (GaussNodes[k] * h / 2)).Length;
            }
        }

        return Math.Abs(sum * h / 2);
    }

    public double Length => LengthBetween(StartParam, EndParam);

    /// <summary>Point halfway along the arc by length.</summary>
    public Point2 MidPoint => PointAtParam(ParamAtLength(Length / 2));

    /// <summary>Eccentric angle at arc length <paramref name="s"/> from the start (bisection to 1e-13 of a turn).</summary>
    public double ParamAtLength(double s)
    {
        double lo = 0, hi = 1;
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            if (LengthBetween(StartParam, StartParam + (Sweep * mid)) < s)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return StartParam + (Sweep * (lo + hi) / 2);
    }

    /// <summary>Eccentric angles (on the full carrier) where the line from <paramref name="p"/> meets the curve at a right angle.</summary>
    public IReadOnlyList<double> PerpendicularParams(Point2 p)
    {
        var self = this;
        return Roots(t => (self.PointAtParam(t) - p).Dot(self.DerivativeAt(t)), 0, Angles.TwoPi);
    }

    /// <summary>
    /// Eccentric angles (on the full carrier) where a line from <paramref name="p"/> touches the ellipse: the
    /// tangent there passes through <paramref name="p"/>. None when <paramref name="p"/> is inside.
    /// </summary>
    public IReadOnlyList<double> TangentParams(Point2 p)
    {
        var self = this;
        return Roots(t => (self.PointAtParam(t) - p).Cross(self.DerivativeAt(t)), 0, Angles.TwoPi);
    }

    /// <summary>Closest point on the arc (feet of perpendiculars and the arc ends).</summary>
    public Point2 ClosestPoint(Point2 p)
    {
        var self = this;
        var candidates = PerpendicularParams(p).Where(t => self.ContainsParam(t)).Select(PointAtParam).ToList();
        if (!IsFull)
        {
            candidates.Add(StartPoint);
            candidates.Add(EndPoint);
        }

        return candidates.Count == 0 ? StartPoint : candidates.MinBy(p.DistanceTo);
    }

    public double DistanceTo(Point2 p) => p.DistanceTo(ClosestPoint(p));

    /// <summary>Intersections of the full carrier with the line through <paramref name="p"/> along <paramref name="d"/> (exact via the unit circle).</summary>
    public IReadOnlyList<Point2> IntersectLine(Point2 p, Vector2 d, double linearTolerance)
    {
        var a = MajorRadius;
        var b = MinorRadius;
        if (!(a > 0) || !(b > 0))
        {
            return [];
        }

        var ux = MajorAxis / a;
        var uy = MajorAxis.Perpendicular / a;
        var rel = p - Center;
        var p2 = new Point2(rel.Dot(ux) / a, rel.Dot(uy) / b);
        var d2 = new Vector2(d.Dot(ux) / a, d.Dot(uy) / b);
        var hits = CurveIntersections.LineCircle(p2, d2, Point2.Origin, 1, linearTolerance / b);
        var self = this;
        return hits.Select(h => self.PointAtParam(Math.Atan2(h.Y, h.X))).ToList();
    }

    /// <summary>
    /// Intersections of the full carrier with the zero set of <paramref name="implicitOther"/> (a function that
    /// changes sign across the other curve). Sign changes over <see cref="Samples"/> samples are bisected; touching
    /// points (no sign change) are found where |f| has a local minimum within <paramref name="linearTolerance"/>.
    /// </summary>
    public IReadOnlyList<Point2> IntersectImplicit(Func<Point2, double> implicitOther, Func<Point2, double> distanceToOther, double linearTolerance)
    {
        var self = this;
        var result = Roots(t => implicitOther(self.PointAtParam(t)), 0, Angles.TwoPi).Select(PointAtParam).ToList();
        var step = Angles.TwoPi / Samples;
        double f(double t) => distanceToOther(self.PointAtParam(t));
        var values = new double[Samples];
        for (var i = 0; i < Samples; i++)
        {
            values[i] = f(i * step);
        }

        for (var i = 0; i < Samples; i++)
        {
            var prev = values[(i + Samples - 1) % Samples];
            var next = values[(i + 1) % Samples];
            if (values[i] <= prev && values[i] <= next && values[i] <= linearTolerance + (step * MajorRadius))
            {
                var t = GoldenMin(f, (i - 1) * step, (i + 1) * step);
                var q = PointAtParam(t);
                if (f(t) <= linearTolerance && !result.Any(r => r.DistanceTo(q) <= linearTolerance * 10))
                {
                    result.Add(q);
                }
            }
        }

        return result;
    }

    private static List<double> Roots(Func<double, double> f, double from, double to)
    {
        var roots = new List<double>();
        var step = (to - from) / Samples;
        var t0 = from;
        var f0 = f(t0);
        for (var i = 1; i <= Samples; i++)
        {
            var t1 = from + (i * step);
            var f1 = f(t1);
            if (f0 == 0)
            {
                roots.Add(t0);
            }
            else if (f0 * f1 < 0)
            {
                double lo = t0, hi = t1, flo = f0;
                for (var k = 0; k < 64 && hi - lo > 1e-15; k++)
                {
                    var mid = (lo + hi) / 2;
                    var fm = f(mid);
                    if (flo * fm <= 0)
                    {
                        hi = mid;
                    }
                    else
                    {
                        lo = mid;
                        flo = fm;
                    }
                }

                roots.Add((lo + hi) / 2);
            }

            t0 = t1;
            f0 = f1;
        }

        return roots;
    }

    private static double GoldenMin(Func<double, double> f, double a, double b)
    {
        var g = (Math.Sqrt(5) - 1) / 2;
        var c = b - (g * (b - a));
        var d = a + (g * (b - a));
        for (var i = 0; i < 80 && b - a > 1e-15; i++)
        {
            if (f(c) < f(d))
            {
                b = d;
            }
            else
            {
                a = c;
            }

            c = b - (g * (b - a));
            d = a + (g * (b - a));
        }

        return (a + b) / 2;
    }

    private static readonly double[] GaussNodes =
        [-0.9324695142031521, -0.6612093864662645, -0.2386191860831969, 0.2386191860831969, 0.6612093864662645, 0.9324695142031521];

    private static readonly double[] GaussWeights =
        [0.1713244923791704, 0.3607615730481386, 0.4679139345726910, 0.4679139345726910, 0.3607615730481386, 0.1713244923791704];
}
