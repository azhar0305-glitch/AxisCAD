namespace AxisCAD.Geometry;

/// <summary>Closest-point and intersection predicates used by hit testing and window selection.</summary>
public static class Intersections
{
    /// <summary>Closest point on segment AB to P. A zero-length segment returns A.</summary>
    public static Point2 ClosestPointOnSegment(Point2 p, Point2 a, Point2 b)
    {
        var ab = b - a;
        var len2 = ab.LengthSquared;
        if (!(len2 > 0))
        {
            return a;
        }

        var t = Math.Clamp((p - a).Dot(ab) / len2, 0, 1);
        return a + (ab * t);
    }

    public static double DistanceToSegment(Point2 p, Point2 a, Point2 b) => p.DistanceTo(ClosestPointOnSegment(p, a, b));

    /// <summary>Liang–Barsky: true when segment AB has at least one point inside or on the box.</summary>
    public static bool SegmentIntersectsBounds(Point2 a, Point2 b, Bounds2 box)
    {
        if (box.IsEmpty)
        {
            return false;
        }

        double t0 = 0, t1 = 1;
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        return Clip(-dx, a.X - box.MinX, ref t0, ref t1)
            && Clip(dx, box.MaxX - a.X, ref t0, ref t1)
            && Clip(-dy, a.Y - box.MinY, ref t0, ref t1)
            && Clip(dy, box.MaxY - a.Y, ref t0, ref t1);

        static bool Clip(double p, double q, ref double t0, ref double t1)
        {
            if (p == 0)
            {
                return q >= 0; // parallel: inside iff on the inner side of this edge
            }

            var r = q / p;
            if (p < 0)
            {
                if (r > t1)
                {
                    return false;
                }

                if (r > t0)
                {
                    t0 = r;
                }
            }
            else
            {
                if (r < t0)
                {
                    return false;
                }

                if (r < t1)
                {
                    t1 = r;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Parameters t ∈ [0,1] where segment AB meets the circle (centre C, radius r). Tangency yields one value.
    /// A zero-length segment yields none.
    /// </summary>
    public static IReadOnlyList<double> SegmentCircle(Point2 a, Point2 b, Point2 c, double r, double linearTolerance)
    {
        var d = b - a;
        var f = a - c;
        var qa = d.Dot(d);
        if (!(qa > 0))
        {
            return [];
        }

        var qb = 2 * f.Dot(d);
        var qc = f.Dot(f) - (r * r);
        var disc = (qb * qb) - (4 * qa * qc);
        var len = Math.Sqrt(qa);

        // Tangency tolerance: distance from centre to the line within linear tolerance of r.
        var lineDist = Math.Abs(d.Cross(c - a)) / len;
        var result = new List<double>(2);
        if (Math.Abs(lineDist - r) <= linearTolerance)
        {
            var tt = -qb / (2 * qa);
            if (tt >= -linearTolerance / len && tt <= 1 + (linearTolerance / len))
            {
                result.Add(Math.Clamp(tt, 0, 1));
            }

            return result;
        }

        if (disc < 0)
        {
            return result;
        }

        var sq = Math.Sqrt(disc);
        // Numerically stable quadratic roots.
        var q = -0.5 * (qb + (Math.Sign(qb == 0 ? 1 : qb) * sq));
        var t1 = q / qa;
        var t2 = q != 0 ? qc / q : -t1;
        foreach (var t in t1 <= t2 ? new[] { t1, t2 } : [t2, t1])
        {
            if (t >= 0 && t <= 1)
            {
                result.Add(t);
            }
        }

        return result;
    }

    /// <summary>True when the circle's curve (not its disc) touches the box.</summary>
    public static bool CircleCurveIntersectsBounds(Point2 c, double r, Bounds2 box)
    {
        if (box.IsEmpty)
        {
            return false;
        }

        var nearest = c.DistanceTo(box.ClosestPoint(c));
        var farthest = box.Corners().Max(k => c.DistanceTo(k));
        return nearest <= r && farthest >= r;
    }

    /// <summary>True when any point of the arc lies inside or on the box.</summary>
    public static bool ArcIntersectsBounds(Arc2 arc, Bounds2 box, double linearTolerance)
    {
        if (box.IsEmpty)
        {
            return false;
        }

        if (box.Contains(arc.StartPoint) || box.Contains(arc.EndPoint))
        {
            return true;
        }

        if (!CircleCurveIntersectsBounds(arc.Center, arc.Radius, box))
        {
            return false;
        }

        var corners = box.Corners().ToArray();
        for (var i = 0; i < 4; i++)
        {
            var a = corners[i];
            var b = corners[(i + 1) % 4];
            foreach (var t in SegmentCircle(a, b, arc.Center, arc.Radius, linearTolerance))
            {
                var p = Point2.Lerp(a, b, t);
                if (arc.ContainsAngle((p - arc.Center).Angle))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
