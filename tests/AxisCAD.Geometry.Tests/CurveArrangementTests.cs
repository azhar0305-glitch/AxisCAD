namespace AxisCAD.Geometry.Tests;

/// <summary>Faces of crossing curves (BOUNDARY, HATCH internal point) and area operations (UNION, SUBTRACT, INTERSECT), D-049.</summary>
public class CurveArrangementTests
{
    private const double Tol = 1e-7;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Curve2 S(double x0, double y0, double x1, double y1) => Curve2.Segment(new Point2(x0, y0), new Point2(x1, y1));

    private static Loop2 Rect(double x0, double y0, double x1, double y1) =>
        Loop2.TryFromPoints([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)], Tol, out _)!;

    private static Loop2 Circle(double x, double y, double r) => Loop2.TryCreate([Curve2.Circle(new Point2(x, y), r)], Tol, out _)!;

    private static double Area(IReadOnlyList<Loop2> loops) => loops.Sum(l => l.SignedArea);

    [Fact]
    public void Four_overlapping_lines_enclose_the_middle_square()
    {
        // A "#" of four lines that run past each other: only the middle square is closed.
        var a = CurveArrangement.Build([S(-5, 0, 15, 0), S(-5, 10, 15, 10), S(0, -5, 0, 15), S(10, -5, 10, 15)], Tol, cancellationToken: Ct);
        var face = Assert.IsType<ArrangementFace>(a.FaceAt(new Point2(4, 6)));
        Assert.Equal(100, face.Area, 1e-9);
        Assert.Empty(face.Holes);
        Assert.Equal(4, face.Outer.Pieces.Count);
        Assert.Null(a.FaceAt(new Point2(20, 20)));   // outside everything
        Assert.Null(a.FaceAt(new Point2(-3, 4)));    // between loose ends: not enclosed
        Assert.Null(a.FaceAt(new Point2(0, 5)));     // on a boundary
    }

    [Fact]
    public void A_line_across_a_circle_splits_it_into_two_faces()
    {
        var a = CurveArrangement.Build([Curve2.Circle(Point2.Origin, 10), S(-20, 0, 20, 0)], Tol, cancellationToken: Ct);
        Assert.Equal(2, a.Faces.Count);
        var top = a.FaceAt(new Point2(1, 5))!;
        Assert.Equal(Math.PI * 50, top.Area, 1e-6);
        Assert.Equal(2, top.Outer.Pieces.Count); // half circle and diameter
    }

    [Fact]
    public void An_island_inside_a_face_is_a_hole_and_a_bridge_to_it_is_ignored()
    {
        var curves = new List<Curve2>
        {
            S(0, 0, 20, 0), S(20, 0, 20, 20), S(20, 20, 0, 20), S(0, 20, 0, 0),
            Curve2.Circle(new Point2(10, 10), 3),
            S(0, 10, 7, 10), // a bridge from the outer square to the circle
        };
        var a = CurveArrangement.Build(curves, Tol, cancellationToken: Ct);
        var ring = a.FaceAt(new Point2(2, 2))!;
        Assert.Equal(400 - (Math.PI * 9), ring.Area, 1e-6);
        Assert.Single(ring.Holes);
        Assert.Equal(Math.PI * 9, a.FaceAt(new Point2(10, 10))!.Area, 1e-6);
    }

    [Fact]
    public void Union_subtract_and_intersect_of_two_squares()
    {
        IReadOnlyList<Loop2> a = [Rect(0, 0, 10, 10)];
        IReadOnlyList<Loop2> b = [Rect(5, 5, 15, 15)];
        var union = CurveArrangement.Combine([a, b], AreaOperation.Union, Tol, cancellationToken: Ct);
        Assert.Single(union);
        Assert.Equal(175, Area(union), 1e-9);
        var minus = CurveArrangement.Combine([a, b], AreaOperation.Subtract, Tol, cancellationToken: Ct);
        Assert.Equal(75, Area(minus), 1e-9);
        Assert.Equal(6, Assert.Single(minus).Pieces.Count); // an L shape
        var both = CurveArrangement.Combine([a, b], AreaOperation.Intersect, Tol, cancellationToken: Ct);
        Assert.Equal(25, Area(both), 1e-9);
        Assert.Empty(CurveArrangement.Combine([a, [Rect(20, 20, 30, 30)]], AreaOperation.Intersect, Tol, cancellationToken: Ct));
    }

    [Fact]
    public void Subtracting_a_circle_inside_leaves_a_hole_and_shared_edges_merge()
    {
        var holed = CurveArrangement.Combine([[Rect(0, 0, 10, 10)], [Circle(5, 5, 2)]], AreaOperation.Subtract, Tol, cancellationToken: Ct);
        Assert.Equal(2, holed.Count);
        Assert.Equal(100 - (Math.PI * 4), Area(holed), 1e-6);
        Assert.Contains(holed, l => l.SignedArea < 0); // the hole runs clockwise

        // Two squares sharing an edge merge into one rectangle without the shared edge.
        var merged = CurveArrangement.Combine([[Rect(0, 0, 10, 10)], [Rect(10, 0, 20, 10)]], AreaOperation.Union, Tol, cancellationToken: Ct);
        Assert.Single(merged);
        Assert.Equal(200, Area(merged), 1e-9);
        Assert.Equal(6, merged[0].Pieces.Count); // the long sides stay split where the squares met
    }

    [Fact]
    public void Arcs_and_ellipses_stay_exact()
    {
        var lens = CurveArrangement.Combine([[Circle(0, 0, 10)], [Circle(10, 0, 10)]], AreaOperation.Intersect, Tol, cancellationToken: Ct);
        var expected = 2 * ((100 * Math.PI / 3) - (Math.Sqrt(3) / 4 * 100)); // two circular segments of 120°
        Assert.Equal(expected, Area(lens), 1e-6);

        var ellipse = Loop2.TryCreate([Curve2.FromEllipse(Ellipse2.Full(Point2.Origin, new Vector2(10, 0), 0.5))], Tol, out _)!;
        var half = CurveArrangement.Combine([[ellipse], [Rect(0, -10, 20, 10)]], AreaOperation.Intersect, Tol, cancellationToken: Ct);
        Assert.Equal(Math.PI * 10 * 5 / 2, Area(half), 1e-6);
    }

    [Fact]
    public void Interior_point_avoids_islands()
    {
        var face = new ArrangementFace(Rect(0, 0, 10, 10), [Rect(2, 2, 8, 8)]);
        var p = CurveArrangement.InteriorPoint(face)!.Value;
        Assert.True(Rect(0, 0, 10, 10).Contains(p));
        Assert.False(Rect(2, 2, 8, 8).Contains(p));
    }

    [Fact]
    public void Too_many_pieces_are_refused()
    {
        var many = Enumerable.Range(0, 30).Select(i => S(i, 0, i, 10)).ToList();
        Assert.Throws<InvalidOperationException>(() => CurveArrangement.Build(many, Tol, maxEdges: 20, cancellationToken: Ct));
    }
}
