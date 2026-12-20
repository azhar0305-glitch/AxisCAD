using AxisCAD.Geometry;

namespace AxisCAD.Geometry.Tests;

/// <summary>G-01 (segment/circle classification) and G-02 (bulge arcs, bounds, length).</summary>
public class ArcAndIntersectionTests
{
    private const double Eps = 1e-12;
    private static readonly double Tol = Tolerance.Default.Linear;

    [Fact]
    public void Positive_bulge_one_is_counter_clockwise_semicircle()
    {
        Assert.True(Arc2.TryFromBulge(new Point2(0, 0), new Point2(2, 0), 1, Tol, out var arc));
        Assert.Equal(1.0, arc.Center.X, Eps);
        Assert.Equal(0.0, arc.Center.Y, Eps);
        Assert.Equal(1.0, arc.Radius, Eps);
        Assert.Equal(Math.PI, arc.Sweep, Eps);
        // CCW from (0,0) to (2,0) about (1,0) passes below the chord.
        Assert.Equal(-1.0, arc.MidPoint.Y, Eps);
        Assert.Equal(Math.PI, arc.Length, Eps);
        Assert.Equal(2.0, arc.EndPoint.X, 1e-12);
    }

    [Fact]
    public void Quarter_arc_bulge_recovers_centre_and_radius()
    {
        var bulge = Math.Tan(Math.PI / 8); // 90° sweep
        Assert.True(Arc2.TryFromBulge(new Point2(1, 0), new Point2(0, 1), bulge, Tol, out var arc));
        Assert.Equal(0.0, arc.Center.X, 1e-12);
        Assert.Equal(0.0, arc.Center.Y, 1e-12);
        Assert.Equal(1.0, arc.Radius, 1e-12);
        Assert.Equal(Math.PI / 2, arc.Sweep, 1e-12);
    }

    [Fact]
    public void Negative_bulge_is_clockwise_and_large_sweep_places_centre_on_other_side()
    {
        Assert.True(Arc2.TryFromBulge(new Point2(0, 0), new Point2(2, 0), -1, Tol, out var cw));
        Assert.Equal(1.0, cw.MidPoint.Y, Eps); // CW passes above

        // 270° CCW from (1,0) to (0,1) takes the long way round the circle centred at (1,1).
        var bulge270 = Math.Tan(3 * Math.PI / 8);
        Assert.True(Arc2.TryFromBulge(new Point2(1, 0), new Point2(0, 1), bulge270, Tol, out var big));
        Assert.Equal(1.0, big.Radius, 1e-12);
        Assert.Equal(3 * Math.PI / 2, big.Sweep, 1e-12);
        Assert.Equal(1.0, big.Center.X, 1e-12);
        Assert.Equal(1.0, big.Center.Y, 1e-12);
        Assert.Equal(1 + Math.Sqrt(0.5), big.MidPoint.X, 1e-12); // midpoint lies away from the origin
    }

    private static void AssertBounds(Bounds2 expected, Bounds2 actual, double tol = 1e-12)
    {
        Assert.Equal(expected.MinX, actual.MinX, tol);
        Assert.Equal(expected.MinY, actual.MinY, tol);
        Assert.Equal(expected.MaxX, actual.MaxX, tol);
        Assert.Equal(expected.MaxY, actual.MaxY, tol);
    }

    [Fact]
    public void Zero_bulge_or_zero_chord_is_not_an_arc()
    {
        Assert.False(Arc2.TryFromBulge(new Point2(0, 0), new Point2(1, 0), 0, Tol, out _));
        Assert.False(Arc2.TryFromBulge(new Point2(1, 1), new Point2(1, 1), 0.5, Tol, out _));
        Assert.False(Arc2.TryFromBulge(new Point2(0, 0), new Point2(1, 0), double.NaN, Tol, out _));
    }

    [Fact]
    public void Arc_bounds_include_axis_extrema_only_when_swept()
    {
        // Quarter arc from 0° to 90° radius 2 at origin: bounds (0,0)-(2,2).
        var q = new Arc2(Point2.Origin, 2, 0, Math.PI / 2);
        AssertBounds(new Bounds2(0, 0, 2, 2), q.Bounds);
        Assert.Equal([new Point2(2, 0), new Point2(0, 2)], q.AxisExtrema().ToArray()); // exact, no trig error

        // Arc from 45° to 135°: includes top extreme (0,2).
        var top = new Arc2(Point2.Origin, 2, Math.PI / 4, Math.PI / 2);
        Assert.Equal(2.0, top.Bounds.MaxY, Eps);
        Assert.Equal(-Math.Sqrt(2), top.Bounds.MinX, 1e-12);
    }

    [Fact]
    public void Arc_closest_point_uses_endpoint_outside_sweep()
    {
        var arc = new Arc2(Point2.Origin, 1, 0, Math.PI / 2);
        Assert.Equal(1.0, arc.DistanceTo(new Point2(2, 0)), Eps);
        Assert.Equal(Math.Sqrt(2), arc.DistanceTo(new Point2(0, -1)), 1e-12); // nearest is (1,0)
    }

    [Theory]
    [InlineData(-5, 0, 5, 0, 2)]  // secant through centre
    [InlineData(-5, 1, 5, 1, 1)]  // tangent at (0,1)
    [InlineData(-5, 2, 5, 2, 0)]  // miss
    [InlineData(0, 0, 0.5, 0, 0)] // entirely inside circle, no crossing
    public void Segment_circle_classification(double ax, double ay, double bx, double by, int expected)
    {
        var hits = Intersections.SegmentCircle(new Point2(ax, ay), new Point2(bx, by), Point2.Origin, 1, Tol);
        Assert.Equal(expected, hits.Count);
        foreach (var t in hits)
        {
            Assert.True(double.IsFinite(t));
        }
    }

    [Fact]
    public void Zero_length_segment_has_no_circle_intersection_and_no_division_by_zero()
    {
        Assert.Empty(Intersections.SegmentCircle(new Point2(1, 0), new Point2(1, 0), Point2.Origin, 1, Tol));
        Assert.Equal(new Point2(3, 3), Intersections.ClosestPointOnSegment(new Point2(9, 9), new Point2(3, 3), new Point2(3, 3)));
    }

    [Theory]
    [InlineData(-1, 5, 11, 5, true)]   // crosses box horizontally
    [InlineData(2, 2, 3, 3, true)]     // fully inside
    [InlineData(-5, -5, -1, -1, false)]
    [InlineData(-1, 11, 11, 11, false)] // parallel just above top edge
    [InlineData(-1, 10, 11, 10, true)]  // along top edge
    public void Segment_box_predicate(double ax, double ay, double bx, double by, bool expected) =>
        Assert.Equal(expected, Intersections.SegmentIntersectsBounds(new Point2(ax, ay), new Point2(bx, by), new Bounds2(0, 0, 10, 10)));

    [Fact]
    public void Circle_curve_box_predicate_distinguishes_inside_disc_from_curve()
    {
        var c = new Point2(0, 0);
        Assert.True(Intersections.CircleCurveIntersectsBounds(c, 5, new Bounds2(-10, -10, 10, 10)));  // circle inside box
        Assert.False(Intersections.CircleCurveIntersectsBounds(c, 5, new Bounds2(-1, -1, 1, 1)));     // box inside disc
        Assert.True(Intersections.CircleCurveIntersectsBounds(c, 5, new Bounds2(4, -1, 6, 1)));       // box straddles curve
        Assert.False(Intersections.CircleCurveIntersectsBounds(c, 5, new Bounds2(6, 6, 7, 7)));       // outside
    }

    [Fact]
    public void Arc_box_predicate_respects_sweep()
    {
        var upper = new Arc2(Point2.Origin, 5, 0, Math.PI); // upper half
        Assert.True(Intersections.ArcIntersectsBounds(upper, new Bounds2(-1, 4, 1, 6), Tol));
        Assert.False(Intersections.ArcIntersectsBounds(upper, new Bounds2(-1, -6, 1, -4), Tol));
    }

    [Fact]
    public void Bounds_union_include_and_empty_semantics()
    {
        var b = Bounds2.Empty;
        Assert.True(b.IsEmpty);
        b = b.Include(new Point2(1, 2)).Include(new Point2(-3, 5));
        Assert.Equal(new Bounds2(-3, 2, 1, 5), b);
        Assert.Equal(b, b.Union(Bounds2.Empty));
        Assert.False(Bounds2.Empty.Intersects(b));
        Assert.True(new Bounds2(0, 0, 10, 10).Contains(new Bounds2(1, 1, 2, 2)));
    }

    [Fact]
    public void Large_coordinates_keep_local_precision()
    {
        // G-03: a 1 mm segment far from the origin still measures 1 mm.
        var a = new Point2(1e9, 1e9);
        var b = new Point2(1e9 + 1, 1e9);
        Assert.Equal(1.0, a.DistanceTo(b), 1e-6);
        Assert.Equal(0.5, Intersections.DistanceToSegment(new Point2(1e9 + 0.5, 1e9 + 0.5), a, b), 1e-6);
    }
}
