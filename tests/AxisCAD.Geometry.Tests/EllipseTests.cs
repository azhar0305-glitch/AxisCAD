namespace AxisCAD.Geometry.Tests;

/// <summary>G-01/G-02 for ellipses: analytic points, bounds, length, intersections, closest point.</summary>
public class EllipseTests
{
    private const double Eps = 1e-9;

    // x²/25 + y²/9 = 1
    private static readonly Ellipse2 E = Ellipse2.Full(Point2.Origin, new Vector2(5, 0), 0.6);

    private static void Close(Point2 expected, Point2 actual, double eps = Eps)
    {
        Assert.Equal(expected.X, actual.X, eps);
        Assert.Equal(expected.Y, actual.Y, eps);
    }

    [Fact]
    public void Points_axes_and_implicit_form()
    {
        Close(new Point2(5, 0), E.PointAtParam(0));
        Close(new Point2(0, 3), E.PointAtParam(Math.PI / 2));
        Assert.Equal(4, E.AxisPoints().Count());
        Assert.Equal(0, E.Implicit(E.PointAtParam(1.234)), 12);
        Assert.Equal(1.234, E.ParamOf(E.PointAtParam(1.234)), 12);
    }

    [Fact]
    public void Rotated_bounds_are_exact()
    {
        var angle = Angles.DegreesToRadians(30);
        var e = Ellipse2.Full(new Point2(100, 200), Vector2.FromPolar(5, angle), 0.6);
        var (s, c) = Math.SinCos(angle);
        var hx = Math.Sqrt((25 * c * c) + (9 * s * s));
        var hy = Math.Sqrt((25 * s * s) + (9 * c * c));
        var b = e.Bounds;
        Assert.Equal(100 - hx, b.MinX, Eps);
        Assert.Equal(100 + hx, b.MaxX, Eps);
        Assert.Equal(200 - hy, b.MinY, Eps);
        Assert.Equal(200 + hy, b.MaxY, Eps);
    }

    [Fact]
    public void Arc_bounds_include_only_its_extrema()
    {
        var quarter = E with { Sweep = Math.PI / 2 }; // (5,0) → (0,3)
        var b = quarter.Bounds;
        Assert.Equal(new Bounds2(0, 0, 5, 3), new Bounds2(Math.Round(b.MinX, 12), Math.Round(b.MinY, 12), Math.Round(b.MaxX, 12), Math.Round(b.MaxY, 12)));
    }

    [Fact]
    public void Length_matches_circle_and_ramanujan()
    {
        Assert.Equal(4 * Math.PI, Ellipse2.Full(Point2.Origin, new Vector2(2, 0), 1).Length, 1e-10);
        // Ramanujan's second approximation is accurate far beyond 1e-9 relative at this eccentricity.
        var h = Math.Pow((5 - 3) / 8.0, 2);
        var expected = Math.PI * 8 * (1 + (3 * h / (10 + Math.Sqrt(4 - (3 * h)))));
        Assert.Equal(expected, E.Length, 1e-8);
        Assert.Equal(E.Length / 4, (E with { Sweep = Math.PI / 2 }).Length, 1e-9);
    }

    [Fact]
    public void Line_intersections_are_exact_including_tangent()
    {
        var hits = E.IntersectLine(new Point2(3, -10), new Vector2(0, 1), 1e-9);
        Assert.Equal(2, hits.Count);
        Assert.Contains(hits, p => p.DistanceTo(new Point2(3, 2.4)) < Eps);
        Assert.Contains(hits, p => p.DistanceTo(new Point2(3, -2.4)) < Eps);
        var tangent = E.IntersectLine(new Point2(-10, 3), new Vector2(1, 0), 1e-9);
        Close(new Point2(0, 3), Assert.Single(tangent));
        Assert.Empty(E.IntersectLine(new Point2(-10, 3.1), new Vector2(1, 0), 1e-9));
    }

    [Fact]
    public void Circle_and_ellipse_intersections()
    {
        var x = Math.Sqrt(7.0 / 9 * 225 / 16);
        var hits = CurveIntersections.Intersect(Curve2.FromEllipse(E), Curve2.Circle(Point2.Origin, 4), 1e-9);
        Assert.Equal(4, hits.Count);
        foreach (var p in new[] { new Point2(x, 2.25), new Point2(-x, 2.25), new Point2(x, -2.25), new Point2(-x, -2.25) })
        {
            Assert.Contains(hits, h => h.DistanceTo(p) < 1e-9);
        }

        var other = Ellipse2.Full(Point2.Origin, new Vector2(0, 5), 0.6); // the same ellipse turned 90°
        var cross = CurveIntersections.Intersect(Curve2.FromEllipse(E), Curve2.FromEllipse(other), 1e-9);
        var v = Math.Sqrt(225.0 / 34);
        Assert.Equal(4, cross.Count);
        Assert.All(cross, p => Assert.Equal(v, Math.Abs(p.X), 1e-9));
        Assert.All(cross, p => Assert.Equal(v, Math.Abs(p.Y), 1e-9));

        // Internally tangent circle (r = 3 touches at the minor-axis ends) is found without a sign change.
        var touch = CurveIntersections.Intersect(Curve2.FromEllipse(E), Curve2.Circle(Point2.Origin, 3), 1e-7);
        Assert.Equal(2, touch.Count);
        Assert.Contains(touch, p => p.DistanceTo(new Point2(0, 3)) < 1e-6);
    }

    [Fact]
    public void Closest_point_matches_dense_sampling()
    {
        var rng = new Random(3);
        for (var i = 0; i < 50; i++)
        {
            var p = new Point2((rng.NextDouble() * 20) - 10, (rng.NextDouble() * 20) - 10);
            var best = Enumerable.Range(0, 200_000).Select(k => E.PointAtParam(k * Angles.TwoPi / 200_000)).Min(q => q.DistanceTo(p));
            Assert.Equal(best, E.DistanceTo(p), 1e-6);
        }

        Close(new Point2(0, 3), E.ClosestPoint(new Point2(0, 10)));
        Close(new Point2(5, 0), E.ClosestPoint(new Point2(9, 0)));
    }

    [Fact]
    public void Elliptical_arc_curve_parameters_and_reversal()
    {
        var arc = Curve2.FromEllipse(E with { StartParam = 0, Sweep = Math.PI }); // upper half
        Assert.False(arc.IsClosed);
        Assert.Equal(0.5, arc.ParameterOf(new Point2(0, 3)), 12);
        Assert.True(arc.ParameterOf(new Point2(0, -3)) is < 0 or > 1);
        var rev = arc.Reversed();
        Close(arc.End, rev.Start);
        Close(arc.Start, rev.End);
        Close(new Point2(0, 3), rev.PointAt(0.5));
        var sub = arc.Between(0.25, 0.75);
        Close(E.PointAtParam(Math.PI / 4), sub.Start);
        Assert.True(Curve2.FromEllipse(E).IsClosed);
        // Intersections are filtered to the arc.
        Assert.Single(CurveIntersections.Intersect(arc, Curve2.Segment(new Point2(3, -10), new Point2(3, 10)), 1e-9));
    }
}
