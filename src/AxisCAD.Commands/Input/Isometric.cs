using AxisCAD.Geometry;

namespace AxisCAD.Commands.Input;

/// <summary>The three faces of an isometric drawing (D-048).</summary>
public enum IsoPlane
{
    Left,
    Top,
    Right,
}

/// <summary>
/// Isometric drafting geometry (D-048). The isometric axes are drawn at 30°, 90° and 150°; each plane uses two of them
/// (left: 90° and 150°, top: 30° and 150°, right: 30° and 90°). Lengths along the axes are true lengths (an isometric
/// drawing, not a foreshortened projection). The grid is the triangular lattice spanned by unit steps along 30° and 150°.
/// </summary>
public static class Isometric
{
    public static readonly double Axis30 = Angles.DegreesToRadians(30);
    public static readonly double Axis90 = Angles.DegreesToRadians(90);
    public static readonly double Axis150 = Angles.DegreesToRadians(150);

    /// <summary>The two axis angles (radians) of <paramref name="plane"/>.</summary>
    public static (double First, double Second) Axes(IsoPlane plane) => plane switch
    {
        IsoPlane.Left => (Axis90, Axis150),
        IsoPlane.Top => (Axis30, Axis150),
        _ => (Axis30, Axis90),
    };

    public static IsoPlane Next(IsoPlane plane) => plane switch
    {
        IsoPlane.Left => IsoPlane.Top,
        IsoPlane.Top => IsoPlane.Right,
        _ => IsoPlane.Left,
    };

    public static string Describe(IsoPlane plane) => plane switch
    {
        IsoPlane.Left => "Left",
        IsoPlane.Top => "Top",
        _ => "Right",
    };

    public static Vector2 Direction(double angle)
    {
        var (s, c) = Transform2.ExactSinCos(angle);
        return new Vector2(c, s);
    }

    /// <summary>
    /// ORTHO in an isometric plane: the point along whichever of the plane's four axis directions from
    /// <paramref name="anchor"/> is closest to the pointer. With a spacing, the distance is rounded to it.
    /// </summary>
    public static Point2 Constrain(Point2 raw, Point2 anchor, IsoPlane plane, double spacing)
    {
        var d = raw - anchor;
        var (a1, a2) = Axes(plane);
        var best = Direction(a1);
        var bestDot = double.NegativeInfinity;
        foreach (var angle in new[] { a1, a1 + Math.PI, a2, a2 + Math.PI })
        {
            var dir = Direction(angle);
            var dot = d.Dot(dir);
            if (dot > bestDot)
            {
                bestDot = dot;
                best = dir;
            }
        }

        var along = Math.Max(0, bestDot);
        if (spacing > 0)
        {
            along = PointerAssist.Snap(along, spacing);
        }

        return anchor + (best * along);
    }

    /// <summary>The isometric grid point nearest <paramref name="p"/>: i·u + j·v with u at 30° and v at 150°, both of length <paramref name="spacing"/>.</summary>
    public static Point2 SnapToLattice(Point2 p, double spacing)
    {
        if (!(spacing > 0))
        {
            return p;
        }

        var u = Direction(Axis30) * spacing;
        var v = Direction(Axis150) * spacing;
        var det = u.Cross(v);
        var w = p - Point2.Origin;
        var i = w.Cross(v) / det;
        var j = u.Cross(w) / det;
        var best = p;
        var bestDistance = double.PositiveInfinity;
        foreach (var bi in new[] { Math.Floor(i), Math.Ceiling(i) })
        {
            foreach (var bj in new[] { Math.Floor(j), Math.Ceiling(j) })
            {
                var q = Point2.Origin + (u * bi) + (v * bj);
                var dist = q.DistanceTo(p);
                if (dist < bestDistance)
                {
                    bestDistance = dist;
                    best = q;
                }
            }
        }

        return best;
    }

    /// <summary>
    /// An isocircle: the circle of <paramref name="radius"/> drawn on <paramref name="plane"/>, i.e. the ellipse
    /// c + r(cos t·a + sin t·b) with a and b the plane's unit axis directions. It touches the midpoints of the
    /// isometric square around it. Returns the major half-axis vector and the minor/major ratio.
    /// </summary>
    public static (Vector2 MajorAxis, double Ratio) Circle(IsoPlane plane, double radius)
    {
        var (a1, a2) = Axes(plane);
        var a = Direction(a1);
        var b = Direction(a2);

        // M = [a b]; the half-axes are the singular vectors of M scaled by r. M·Mᵀ = a·aᵀ + b·bᵀ.
        var sxx = (a.X * a.X) + (b.X * b.X);
        var sxy = (a.X * a.Y) + (b.X * b.Y);
        var syy = (a.Y * a.Y) + (b.Y * b.Y);
        var mean = (sxx + syy) / 2;
        var root = Math.Sqrt((((sxx - syy) / 2) * ((sxx - syy) / 2)) + (sxy * sxy));
        var major = Math.Sqrt(mean + root);
        var minor = Math.Sqrt(Math.Max(0, mean - root));
        var angle = 0.5 * Math.Atan2(2 * sxy, sxx - syy);
        return (Vector2.FromPolar(major * radius, angle), minor / major);
    }
}
