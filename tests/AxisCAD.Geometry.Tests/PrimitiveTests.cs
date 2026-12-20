using AxisCAD.Geometry;

namespace AxisCAD.Geometry.Tests;

public class PrimitiveTests
{
    private const double Eps = 1e-12;

    [Fact]
    public void Point_minus_point_is_displacement_and_adds_back()
    {
        var a = new Point2(10, 20);
        var b = new Point2(13, 24);
        var d = b - a;
        Assert.Equal(new Vector2(3, 4), d);
        Assert.Equal(5.0, d.Length, Eps);
        Assert.Equal(b, a + d);
    }

    [Fact]
    public void Distance_is_stable_for_large_magnitudes()
    {
        // Hypot avoids overflow of x²+y² for very large components.
        var a = new Point2(0, 0);
        var b = new Point2(3e200, 4e200);
        Assert.Equal(5e200, a.DistanceTo(b), 1e188);
    }

    [Fact]
    public void Cross_sign_follows_counter_clockwise_convention()
    {
        Assert.True(Vector2.UnitX.Cross(Vector2.UnitY) > 0);
        Assert.True(Vector2.UnitY.Cross(Vector2.UnitX) < 0);
        Assert.Equal(0.0, new Vector2(2, 2).Cross(new Vector2(4, 4)));
    }

    [Fact]
    public void Rotate_quarter_turn_counter_clockwise()
    {
        var r = new Vector2(1, 0).Rotate(Math.PI / 2);
        Assert.Equal(0.0, r.X, Eps);
        Assert.Equal(1.0, r.Y, Eps);
    }

    [Fact]
    public void Normalize_rejects_zero_and_non_finite_vectors()
    {
        Assert.False(Vector2.Zero.TryNormalize(1e-12, out _));
        Assert.False(new Vector2(double.NaN, 1).TryNormalize(1e-12, out _));
        Assert.True(new Vector2(0, 5).TryNormalize(1e-12, out var u));
        Assert.Equal(Vector2.UnitY, u);
    }

    [Fact]
    public void Polar_construction_matches_angle_and_length()
    {
        var v = Vector2.FromPolar(10, Angles.DegreesToRadians(90));
        Assert.Equal(0.0, v.X, 1e-12);
        Assert.Equal(10.0, v.Y, 1e-12);
    }

    [Fact]
    public void IsFinite_detects_nan_and_infinity()
    {
        Assert.True(new Point2(1, 2).IsFinite);
        Assert.False(new Point2(double.NaN, 2).IsFinite);
        Assert.False(new Point2(1, double.PositiveInfinity).IsFinite);
    }

    [Fact]
    public void ToString_uses_invariant_culture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("(1.5, -2.25)", new Point2(1.5, -2.25).ToString());
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }
}
