namespace AxisCAD.Geometry.Tests;

/// <summary>G-01 intersections (parallel, coincident, tangent) and curve parameterisation.</summary>
public class CurveTests
{
    private const double Tol = 1e-9;

    [Fact]
    public void Segments_crossing_meet_at_one_point()
    {
        var a = Curve2.Segment(new Point2(0, 0), new Point2(10, 10));
        var b = Curve2.Segment(new Point2(0, 10), new Point2(10, 0));
        var p = Assert.Single(CurveIntersections.Intersect(a, b, Tol));
        Assert.Equal(new Point2(5, 5), p);
    }

    [Fact]
    public void Parallel_and_coincident_lines_are_classified_without_division_by_zero()
    {
        Assert.Equal(LineRelation.Parallel,
            CurveIntersections.LineLine(new Point2(0, 0), new Vector2(1, 0), new Point2(0, 1), new Vector2(5, 0), Tol, out var t1));
        Assert.True(double.IsNaN(t1));
        Assert.Equal(LineRelation.Coincident,
            CurveIntersections.LineLine(new Point2(0, 0), new Vector2(1, 0), new Point2(3, 0), new Vector2(-2, 0), Tol, out _));
        var a = Curve2.Segment(new Point2(0, 0), new Point2(10, 0));
        var b = Curve2.Segment(new Point2(5, 0), new Point2(15, 0));
        Assert.Empty(CurveIntersections.Intersect(a, b, Tol)); // overlap is ambiguous, not a point
    }

    [Fact]
    public void Segments_that_miss_intersect_only_when_extended()
    {
        var a = Curve2.Segment(new Point2(0, 0), new Point2(4, 0));
        var b = Curve2.Segment(new Point2(6, -1), new Point2(6, 1));
        Assert.Empty(CurveIntersections.Intersect(a, b, Tol));
        var p = Assert.Single(CurveIntersections.Intersect(a, b, Tol, extendA: true));
        Assert.Equal(new Point2(6, 0), p);
    }

    [Fact]
    public void Line_tangent_to_circle_gives_one_point()
    {
        var line = Curve2.Segment(new Point2(-10, 5), new Point2(10, 5));
        var circle = Curve2.Circle(new Point2(0, 0), 5);
        var p = Assert.Single(CurveIntersections.Intersect(line, circle, Tol));
        Assert.Equal(0, p.X, 12);
        Assert.Equal(5, p.Y, 12);
    }

    [Fact]
    public void Line_through_circle_gives_two_points_and_arc_filters_them()
    {
        var line = Curve2.Segment(new Point2(-10, 0), new Point2(10, 0));
        var circle = Curve2.Circle(new Point2(0, 0), 5);
        var points = CurveIntersections.Intersect(line, circle, Tol);
        Assert.Equal(2, points.Count);
        Assert.Contains(points, p => p.DistanceTo(new Point2(5, 0)) < 1e-12);
        Assert.Contains(points, p => p.DistanceTo(new Point2(-5, 0)) < 1e-12);

        var upperHalf = Curve2.FromArc(new Arc2(new Point2(0, 0), 5, 0.1, Math.PI - 0.2)); // misses both
        Assert.Empty(CurveIntersections.Intersect(line, upperHalf, Tol));
        Assert.Equal(2, CurveIntersections.Intersect(line, upperHalf, Tol, extendB: true).Count);
    }

    [Theory]
    [InlineData(10, 5, 5, 1)]   // external tangency
    [InlineData(2, 5, 3, 1)]    // internal tangency
    [InlineData(6, 5, 5, 2)]    // two points
    [InlineData(20, 5, 5, 0)]   // separate
    [InlineData(0, 5, 3, 0)]    // concentric
    public void Circle_circle_cases(double dx, double r1, double r2, int expected)
    {
        var a = Curve2.Circle(new Point2(0, 0), r1);
        var b = Curve2.Circle(new Point2(dx, 0), r2);
        var points = CurveIntersections.Intersect(a, b, Tol);
        Assert.Equal(expected, points.Count);
        foreach (var p in points)
        {
            Assert.Equal(r1, p.DistanceTo(new Point2(0, 0)), 9);
            Assert.Equal(r2, p.DistanceTo(new Point2(dx, 0)), 9);
        }
    }

    [Fact]
    public void Intersections_stay_accurate_far_from_origin()
    {
        var o = 1e7;
        var a = Curve2.Segment(new Point2(o, o), new Point2(o + 10, o + 10));
        var b = Curve2.Segment(new Point2(o, o + 10), new Point2(o + 10, o));
        var p = Assert.Single(CurveIntersections.Intersect(a, b, 1e-6));
        Assert.Equal(o + 5, p.X, 1e-6);
        Assert.Equal(o + 5, p.Y, 1e-6);
    }

    [Fact]
    public void Near_parallel_lines_still_intersect_with_finite_values()
    {
        var a = Curve2.Segment(new Point2(0, 0), new Point2(1000, 0));
        var b = Curve2.Segment(new Point2(0, -1e-3), new Point2(1000, 1e-3));
        var p = Assert.Single(CurveIntersections.Intersect(a, b, Tol));
        Assert.True(p.IsFinite);
        Assert.Equal(500, p.X, 6);
    }

    [Fact]
    public void Arc_parameters_cover_gap_on_the_nearer_side()
    {
        // Quarter arc from 0 to 90 degrees counterclockwise.
        var c = Curve2.FromArc(new Arc2(new Point2(0, 0), 1, 0, Math.PI / 2));
        Assert.Equal(0.5, c.ParameterOf(new Point2(Math.Cos(Math.PI / 4), Math.Sin(Math.PI / 4))), 12);
        Assert.True(c.ParameterOf(new Point2(-1, 0.01)) > 1);   // just past the end
        Assert.True(c.ParameterOf(new Point2(1, -0.01)) < 0);   // just before the start
        var cw = c.Reversed();
        Assert.Equal(0, cw.ParameterOf(new Point2(0, 1)), 12);
    }

    [Fact]
    public void Tangents_follow_direction_and_between_extracts_sub_curve()
    {
        var arc = Curve2.FromArc(new Arc2(new Point2(0, 0), 2, 0, Math.PI));
        var t0 = arc.TangentAt(0);
        Assert.Equal(0, t0.X, 12);
        Assert.Equal(1, t0.Y, 12);
        var half = arc.Between(0, 0.5);
        Assert.Equal(0, half.End.X, 12);
        Assert.Equal(2, half.End.Y, 12);
        var seg = Curve2.Segment(new Point2(0, 0), new Point2(10, 0)).Between(-0.5, 1);
        Assert.Equal(new Point2(-5, 0), seg.Start);
    }

    [Fact]
    public void Exact_polyline_endpoints_are_kept_for_arcs()
    {
        var a = new Point2(0.1, 0.2);
        var b = new Point2(3.3, 0.7);
        Assert.True(Arc2.TryFromBulge(a, b, 0.4, Tol, out var arc));
        var c = Curve2.FromArc(arc, a, b);
        Assert.Equal(a, c.Start);
        Assert.Equal(b, c.End);
    }
}
