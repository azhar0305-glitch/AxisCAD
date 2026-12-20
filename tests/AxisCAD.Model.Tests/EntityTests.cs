using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

public class EntityTests
{
    private static readonly Tolerance Tol = Tolerance.Default;
    private static readonly LayerId L0 = LayerId.Zero;

    private static PolylineEntity Poly(bool closed, params (double X, double Y, double B)[] v) =>
        new(EntityId.New(), L0, v.Select(p => new PolylineVertex(new Point2(p.X, p.Y), p.B)).ToImmutableArray(), closed);

    [Fact]
    public void Invariants_reject_degenerate_and_non_finite_geometry()
    {
        Assert.NotNull(new LineEntity(EntityId.New(), L0, new Point2(1, 1), new Point2(1, 1)).Validate(Tol));
        Assert.NotNull(new LineEntity(EntityId.New(), L0, new Point2(double.NaN, 1), new Point2(1, 1)).Validate(Tol));
        Assert.NotNull(new CircleEntity(EntityId.New(), L0, Point2.Origin, 0).Validate(Tol));
        Assert.NotNull(new CircleEntity(EntityId.New(), L0, Point2.Origin, -2).Validate(Tol));
        Assert.NotNull(new CircleEntity(EntityId.New(), L0, Point2.Origin, double.PositiveInfinity).Validate(Tol));
        Assert.NotNull(new PointEntity(EntityId.New(), L0, new Point2(0, double.NegativeInfinity)).Validate(Tol));
        Assert.Null(new LineEntity(EntityId.New(), L0, Point2.Origin, new Point2(3, 4)).Validate(Tol));
    }

    [Fact]
    public void Polyline_invariants()
    {
        Assert.NotNull(Poly(false, (0, 0, 0)).Validate(Tol));                              // one vertex
        Assert.NotNull(Poly(false, (0, 0, 0), (0, 0, 0), (1, 0, 0)).Validate(Tol));        // repeated vertex
        Assert.NotNull(Poly(true, (0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 0, 0)).Validate(Tol)); // closure repeated
        Assert.NotNull(Poly(true, (0, 0, 0), (1, 0, 0)).Validate(Tol));                   // closed 2-vertex straight
        Assert.Null(Poly(true, (0, 0, 1), (2, 0, 1)).Validate(Tol));                       // closed 2-vertex circle
        Assert.NotNull(Poly(false, (0, 0, double.NaN), (1, 0, 0)).Validate(Tol));
        Assert.Null(Poly(true, (0, 0, 0), (4, 0, 0), (4, 3, 0)).Validate(Tol));
    }

    [Fact]
    public void Polyline_length_and_bounds_include_bulge_arcs()
    {
        // Open: (0,0)→(2,0) as CCW semicircle (below), then straight to (2,3).
        var p = Poly(false, (0, 0, 1), (2, 0, 0), (2, 3, 0));
        Assert.Equal(Math.PI + 3, p.Length, 1e-12);
        var b = p.Bounds;
        Assert.Equal(0, b.MinX);   // stored vertices are used exactly
        Assert.Equal(2, b.MaxX);
        Assert.Equal(3, b.MaxY);
        Assert.Equal(-1, b.MinY, 1e-15); // arc extremum: centre from bulge carries ~1 ulp
    }

    [Fact]
    public void Polyline_has_value_equality()
    {
        var a = Poly(true, (0, 0, 0), (1, 0, 0.5), (1, 1, 0));
        var b = a with { Vertices = [.. a.Vertices] };
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, a with { IsClosed = false });
    }

    [Fact]
    public void Window_and_crossing_predicates_use_exact_curves()
    {
        var circle = new CircleEntity(EntityId.New(), L0, Point2.Origin, 10);
        var inside = new Bounds2(-2, -2, 2, 2);         // inside the disc, touches no curve
        Assert.False(circle.Crosses(inside, Tol));
        Assert.False(circle.IsInside(inside));
        Assert.True(circle.Crosses(new Bounds2(9, -1, 11, 1), Tol));
        Assert.True(circle.IsInside(new Bounds2(-10, -10, 10, 10)));

        var line = new LineEntity(EntityId.New(), L0, new Point2(0, 0), new Point2(10, 10));
        // Bounding boxes overlap but the diagonal misses the corner box: crossing must be false.
        Assert.False(line.Crosses(new Bounds2(8, 0, 10, 2), Tol));
    }

    [Fact]
    public void Transforms_preserve_type_and_reject_inexact_results()
    {
        var c = new CircleEntity(EntityId.New(), L0, new Point2(1, 0), 2);
        var scaled = (CircleEntity)c.Transform(Transform2.Scaling(3, Point2.Origin));
        Assert.Equal(new Point2(3, 0), scaled.Center);
        Assert.Equal(6.0, scaled.Radius, 1e-12);
        Assert.Equal(c.Id, scaled.Id);
        Assert.Throws<NotSupportedException>(() => c.Transform(new Transform2(2, 0, 0, 1, 0, 0)));

        var p = Poly(false, (0, 0, 0.5), (1, 0, 0));
        var mirrored = (PolylineEntity)p.Transform(Transform2.Mirror(Point2.Origin, new Point2(1, 0)));
        Assert.Equal(-0.5, mirrored.Vertices[0].Bulge);
    }

    [Theory]
    [InlineData("Walls", null)]
    [InlineData("", "empty")]
    [InlineData(" Walls", "spaces")]
    [InlineData("A/B", "'/'")]
    [InlineData("Tab\tName", "control")]
    public void Layer_name_rules(string name, string? errorFragment)
    {
        var error = Layer.ValidateName(name);
        if (errorFragment is null)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.NotNull(error);
            Assert.Contains(errorFragment, error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Layer_zero_cannot_be_renamed() =>
        Assert.NotNull((Layer.CreateZero() with { Name = "Base" }).Validate());
}
