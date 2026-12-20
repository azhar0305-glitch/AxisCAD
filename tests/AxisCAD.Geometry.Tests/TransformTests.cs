using AxisCAD.Geometry;

namespace AxisCAD.Geometry.Tests;

/// <summary>G-04: move/rotate/scale/mirror composition, orientation and inverses.</summary>
public class TransformTests
{
    private const double Eps = 1e-12;

    private static void AssertPoint(Point2 expected, Point2 actual, double eps = Eps)
    {
        Assert.Equal(expected.X, actual.X, eps);
        Assert.Equal(expected.Y, actual.Y, eps);
    }

    [Fact]
    public void Rotation_about_point_quarter_turn()
    {
        var t = Transform2.Rotation(Math.PI / 2, new Point2(10, 10));
        AssertPoint(new Point2(10, 15), t.Apply(new Point2(15, 10)));
        Assert.Equal(1.0, t.Determinant, Eps);
        Assert.False(t.IsMirroring);
    }

    [Fact]
    public void Scaling_about_base_point()
    {
        var t = Transform2.Scaling(2.5, new Point2(1, 1));
        AssertPoint(new Point2(1, 1), t.Apply(new Point2(1, 1)));
        AssertPoint(new Point2(6, 3.5), t.Apply(new Point2(3, 2)));
        Assert.True(t.TryGetUniformScale(1e-12, out var s));
        Assert.Equal(2.5, s, Eps);
    }

    [Fact]
    public void Mirror_across_diagonal_swaps_coordinates_and_reverses_orientation()
    {
        var t = Transform2.Mirror(new Point2(0, 0), new Point2(5, 5));
        AssertPoint(new Point2(2, 7), t.Apply(new Point2(7, 2)));
        Assert.True(t.IsMirroring);
        Assert.Equal(-1.0, t.Determinant, Eps);
        Assert.True(t.TryGetUniformScale(1e-12, out var s));
        Assert.Equal(1.0, s, Eps);
    }

    [Fact]
    public void Mirror_with_coincident_axis_points_is_rejected() =>
        Assert.Throws<ArgumentException>(() => Transform2.Mirror(new Point2(1, 1), new Point2(1, 1)));

    [Fact]
    public void Composition_applies_left_then_right()
    {
        var move = Transform2.Translation(new Vector2(10, 0));
        var rot = Transform2.Rotation(Math.PI / 2, Point2.Origin);
        var p = new Point2(1, 0);
        AssertPoint(rot.Apply(move.Apply(p)), move.Then(rot).Apply(p));
        AssertPoint(new Point2(0, 11), move.Then(rot).Apply(p));
    }

    [Fact]
    public void Inverse_round_trips_including_mirror()
    {
        var t = Transform2.Rotation(0.3, new Point2(4, -2))
            .Then(Transform2.Scaling(3, new Point2(1, 1)))
            .Then(Transform2.Mirror(new Point2(0, 1), new Point2(2, 5)));
        Assert.True(t.TryInvert(out var inv));
        var p = new Point2(123.456, -78.9);
        AssertPoint(p, inv.Apply(t.Apply(p)), 1e-9);
    }

    [Fact]
    public void Non_uniform_scale_is_detected()
    {
        var t = new Transform2(2, 0, 0, 3, 0, 0);
        Assert.False(t.TryGetUniformScale(1e-12, out _));
        Assert.False(new Transform2(0, 0, 0, 0, 0, 0).TryInvert(out _));
    }
}
