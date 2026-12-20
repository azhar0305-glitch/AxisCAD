namespace AxisCAD.Geometry.Tests;

/// <summary>Closed boundaries: exact area for segments, arcs and ellipse arcs; perimeter; self-intersection.</summary>
public class Loop2Tests
{
    private const double Tol = 1e-7;

    private static Loop2 Points(params (double X, double Y)[] pts) =>
        Loop2.TryFromPoints([.. pts.Select(p => new Point2(p.X, p.Y))], Tol, out _)!;

    [Fact]
    public void Rectangle_area_sign_and_perimeter()
    {
        var ccw = Points((0, 0), (30, 0), (30, 20), (0, 20));
        Assert.Equal(600, ccw.SignedArea, 1e-9);
        Assert.Equal(100, ccw.Perimeter, 1e-9);
        var cw = Points((0, 0), (0, 20), (30, 20), (30, 0));
        Assert.Equal(-600, cw.SignedArea, 1e-9);
        Assert.Null(ccw.FindSelfIntersection(Tol));
    }

    [Fact]
    public void Far_from_origin_area_stays_exact()
    {
        var l = Points((1e7, 1e7), (1e7 + 6, 1e7), (1e7 + 6, 1e7 + 10), (1e7, 1e7 + 10));
        Assert.Equal(60, l.Area, 1e-6);
    }

    [Fact]
    public void Circle_and_ellipse_areas()
    {
        var c = Loop2.TryCreate([Curve2.Circle(new Point2(3, 4), 2)], Tol, out _)!;
        Assert.Equal(Math.PI * 4, c.SignedArea, 1e-12);
        Assert.Equal(Math.PI * 4, c.Perimeter, 1e-12);
        var e = Loop2.TryCreate([Curve2.FromEllipse(Ellipse2.Full(new Point2(-7, 2), new Vector2(3, 4), 0.4))], Tol, out _)!;
        Assert.Equal(Math.PI * 5 * 2, e.SignedArea, 1e-9);
    }

    [Fact]
    public void Half_disc_from_segment_and_arc_in_either_direction()
    {
        // Diameter from (-1,0) to (1,0), then the upper semicircle back: area π/2.
        var arc = new Arc2(Point2.Origin, 1, 0, Math.PI);
        var loop = Loop2.TryCreate([Curve2.Segment(new Point2(-1, 0), new Point2(1, 0)), Curve2.FromArc(arc, new Point2(1, 0), new Point2(-1, 0))], Tol, out _)!;
        Assert.Equal(Math.PI / 2, loop.SignedArea, 1e-12);
        var reversed = Loop2.TryCreate([.. loop.Pieces.Reverse().Select(p => p.Reversed())], Tol, out _)!;
        Assert.Equal(-Math.PI / 2, reversed.SignedArea, 1e-12);
    }

    [Fact]
    public void Half_ellipse_area()
    {
        var half = Curve2.FromEllipse(new Ellipse2(new Point2(10, 10), new Vector2(5, 0), 0.6, 0, Math.PI));
        var loop = Loop2.TryCreate([half, Curve2.Segment(half.End, half.Start)], Tol, out _)!;
        Assert.Equal(Math.PI * 5 * 3 / 2, loop.SignedArea, 1e-9);
    }

    [Fact]
    public void Open_chains_and_lone_open_pieces_are_refused()
    {
        Assert.Null(Loop2.TryCreate([Curve2.Segment(Point2.Origin, new Point2(1, 0))], Tol, out var e1));
        Assert.NotNull(e1);
        Assert.Null(Loop2.TryCreate([Curve2.Segment(Point2.Origin, new Point2(1, 0)), Curve2.Segment(new Point2(1, 0), new Point2(1, 1))], Tol, out _));
        Assert.Null(Loop2.TryFromPoints([Point2.Origin, new Point2(1, 0), new Point2(1, 0)], Tol, out _));
    }

    [Fact]
    public void Bow_tie_crosses_itself()
    {
        var bow = Points((0, 0), (2, 2), (2, 0), (0, 2));
        var x = bow.FindSelfIntersection(Tol);
        Assert.NotNull(x);
        Assert.Equal(1, x.Value.X, 1e-9);
        Assert.Equal(1, x.Value.Y, 1e-9);
    }

    [Fact]
    public void Touching_vertex_and_doubling_back_are_self_intersections()
    {
        // A vertex touching a non-adjacent edge.
        Assert.NotNull(Points((0, 0), (4, 0), (4, 4), (2, 0), (0, 4)).FindSelfIntersection(Tol));
        // An edge that runs back along its neighbour (collinear overlap).
        Assert.NotNull(Points((0, 0), (4, 0), (2, 0), (2, 3)).FindSelfIntersection(Tol));
    }

    [Fact]
    public void Large_simple_polygon_is_checked_quickly()
    {
        // 20,000-gon approximating a circle: simple; the sweep keeps the check near-linear.
        var n = 20_000;
        var pts = Enumerable.Range(0, n).Select(i => Point2.Origin + Vector2.FromPolar(100, Angles.TwoPi * i / n)).ToArray();
        var loop = Loop2.TryFromPoints(pts, Tol, out _)!;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(loop.FindSelfIntersection(Tol));
        Assert.True(sw.ElapsedMilliseconds < 5000, $"took {sw.ElapsedMilliseconds} ms");
        Assert.Equal(Math.PI * 100 * 100, loop.Area, 1);
    }
}
