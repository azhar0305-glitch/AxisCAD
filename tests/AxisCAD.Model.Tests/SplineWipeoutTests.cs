using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

/// <summary>D-046: spline evaluation and fitting, and wipeout rules.</summary>
public class SplineWipeoutTests
{
    private const double Eps = 1e-9;
    private static readonly Tolerance Tol = Tolerance.Default;

    private static Vector2 Tangent(SplineEntity s, double t, double h = 1e-6) => (s.Evaluate(t + h) - s.Evaluate(t - h)) / (2 * h);

    [Fact]
    public void A_fitted_spline_passes_through_every_point_and_is_smooth_at_them()
    {
        Point2[] fit = [new(0, 0), new(10, 5), new(20, -3), new(35, 4)];
        var s = SplineFit.ThroughPoints(EntityId.New(), LayerId.Zero, fit, closed: false)!;
        Assert.Null(s.Validate(Tol));
        Assert.Equal(3, s.Degree);
        Assert.Equal(fit, s.FitPoints);
        Assert.Equal(fit[0], s.StartPoint);
        Assert.Equal(fit[^1], s.EndPoint);
        Assert.False(s.IsClosed);

        // Each fit point is a knot (u = chord length so far); the curve is there and its tangent is continuous.
        var u = 0.0;
        for (var i = 1; i < fit.Length - 1; i++)
        {
            u += fit[i - 1].DistanceTo(fit[i]);
            Assert.True(s.Evaluate(u).DistanceTo(fit[i]) < 1e-9);
            var before = (s.Evaluate(u) - s.Evaluate(u - 1e-5)) / 1e-5;
            var after = (s.Evaluate(u + 1e-5) - s.Evaluate(u)) / 1e-5;
            Assert.True((before - after).Length < 1e-3 * before.Length);
        }

        // The drawn approximation stays within its tolerance of the curve, and every point lies on it.
        Assert.All(s.Points, p => Assert.True(s.DistanceTo(p) < 1e-9));
        Assert.True(s.Length > fit[0].DistanceTo(fit[^1]));
    }

    [Fact]
    public void A_closed_fitted_spline_ends_where_it_starts_with_no_corner()
    {
        Point2[] fit = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)];
        var s = SplineFit.ThroughPoints(EntityId.New(), LayerId.Zero, fit, closed: true)!;
        Assert.Null(s.Validate(Tol));
        Assert.True(s.IsClosed);
        Assert.Equal(5, s.FitPoints.Length); // the first point repeated at the end
        var start = Tangent(s, s.DomainStart + 1e-5);
        var end = Tangent(s, s.DomainEnd - 1e-5);
        Assert.True((start - end).Length < 1e-3 * start.Length);

        // Three points are enough to close; two are not.
        Assert.NotNull(SplineFit.ThroughPoints(EntityId.New(), LayerId.Zero, [new(0, 0), new(5, 0), new(0, 5)], closed: true));
        Assert.Null(SplineFit.ThroughPoints(EntityId.New(), LayerId.Zero, [new(0, 0), new(5, 0)], closed: true));
    }

    [Fact]
    public void Control_vertex_splines_are_clamped_when_open_and_periodic_when_closed()
    {
        Point2[] cv = [new(0, 0), new(5, 10), new(15, 10), new(20, 0), new(30, 5)];
        var open = SplineFit.FromControlVertices(EntityId.New(), LayerId.Zero, cv, closed: false)!;
        Assert.Null(open.Validate(Tol));
        Assert.Equal(cv[0], open.StartPoint);
        Assert.Equal(cv[^1], open.EndPoint);

        var closed = SplineFit.FromControlVertices(EntityId.New(), LayerId.Zero, cv, closed: true)!;
        Assert.Null(closed.Validate(Tol));
        Assert.True(closed.IsClosed);
        var a = Tangent(closed, closed.DomainStart + 1e-5);
        var b = Tangent(closed, closed.DomainEnd - 1e-5);
        Assert.True((a - b).Length < 1e-3 * a.Length);

        // Two vertices make a straight degree-1 spline.
        var line = SplineFit.FromControlVertices(EntityId.New(), LayerId.Zero, [new(0, 0), new(4, 3)], closed: false)!;
        Assert.Equal(1, line.Degree);
        Assert.Equal(5, line.Length, Eps);
    }

    [Fact]
    public void Weights_make_exact_conics()
    {
        var w = Math.Sqrt(0.5);
        var quarter = new SplineEntity(EntityId.New(), LayerId.Zero, 2, [new(1, 0), new(1, 1), new(0, 1)], [0, 0, 0, 1, 1, 1]) { Weights = [1, w, 1] };
        Assert.Null(quarter.Validate(Tol));
        foreach (var t in new[] { 0, 0.1, 0.33, 0.5, 0.8, 1 })
        {
            Assert.Equal(1, quarter.Evaluate(t).DistanceTo(Point2.Origin), 1e-12);
        }

        Assert.Equal(Math.PI / 2, quarter.Length, 1e-4);
    }

    [Fact]
    public void Transforms_move_control_and_fit_points_and_validation_catches_bad_data()
    {
        var s = SplineFit.ThroughPoints(EntityId.New(), LayerId.Zero, [new(0, 0), new(10, 5), new(20, 0)], closed: false)!;
        var moved = (SplineEntity)s.Transform(Transform2.Translation(new Vector2(3, 4)));
        Assert.Equal(new Point2(3, 4), moved.StartPoint);
        Assert.Equal(new Point2(13, 9), moved.FitPoints[1]);
        Assert.True(((SplineEntity)s.Transform(Transform2.Scaling(2, Point2.Origin))).Length > 1.99 * s.Length);
        Assert.Equal(s, s with { }); // equality compares the arrays' contents
        Assert.NotEqual(s, moved);

        Assert.NotNull((s with { Knots = s.Knots.RemoveAt(0) }).Validate(Tol));
        Assert.NotNull((s with { Degree = 0 }).Validate(Tol));
        Assert.NotNull((s with { Weights = [1, 1] }).Validate(Tol));
        Assert.NotNull((s with { Knots = [.. s.Knots.Reverse()] }).Validate(Tol));
    }

    [Fact]
    public void A_wipeout_masks_its_area_and_draws_its_frame_when_shown()
    {
        var w = new WipeoutEntity(EntityId.New(), LayerId.Zero, [new(0, 0), new(10, 0), new(10, 6), new(0, 6)]);
        Assert.Null(w.Validate(Tol));
        Assert.Equal(60, w.Area, Eps);
        var parts = w.Display().ToList();
        Assert.IsType<MaskPart>(parts[0]);
        Assert.Equal(4, parts.OfType<CurvePart>().Count());
        Assert.Single((w with { ShowFrame = false }).Display());
        Assert.Equal(0, w.DistanceTo(new Point2(5, 0)), Eps);

        Assert.NotNull(new WipeoutEntity(EntityId.New(), LayerId.Zero, [new(0, 0), new(10, 0)]).Validate(Tol));
        Assert.NotNull(new WipeoutEntity(EntityId.New(), LayerId.Zero, [new(0, 0), new(10, 10), new(10, 0), new(0, 10)]).Validate(Tol)); // crosses itself
        Assert.NotNull(new WipeoutEntity(EntityId.New(), LayerId.Zero, [new(0, 0), new(5, 0), new(10, 0)]).Validate(Tol));       // no area
    }
}
