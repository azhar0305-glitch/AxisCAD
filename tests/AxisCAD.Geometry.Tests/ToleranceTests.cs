using AxisCAD.Geometry;

namespace AxisCAD.Geometry.Tests;

public class ToleranceTests
{
    [Fact]
    public void Default_policy_matches_architecture_baseline()
    {
        var t = Tolerance.Default;
        Assert.Equal(1e-7, t.Linear);
        Assert.Equal(1e-12, t.Relative);
        Assert.Equal(1e-10, t.Angular);
    }

    [Theory]
    [InlineData(1.0, 1.0 + 5e-8, true)]
    [InlineData(1.0, 1.0 + 2e-7, false)]
    [InlineData(0.0, 9e-8, true)]
    public void Absolute_comparison_near_origin(double a, double b, bool equal) =>
        Assert.Equal(equal, Tolerance.Default.AreEqual(a, b));

    [Fact]
    public void Relative_term_dominates_for_large_coordinates()
    {
        // At 1e9 units the relative tolerance (1e-3) exceeds the absolute 1e-7.
        Assert.True(Tolerance.Default.AreEqual(1e9, 1e9 + 5e-4));
        Assert.False(Tolerance.Default.AreEqual(1e9, 1e9 + 5e-3));
    }

    [Fact]
    public void Angles_compare_across_wraparound()
    {
        Assert.True(Tolerance.Default.AnglesEqual(0, Angles.TwoPi));
        Assert.True(Tolerance.Default.AnglesEqual(-Math.PI, Math.PI));
        Assert.False(Tolerance.Default.AnglesEqual(0, 1e-6));
    }

    [Theory]
    [InlineData(0, 1e-12, 1e-10)]
    [InlineData(double.NaN, 1e-12, 1e-10)]
    [InlineData(1e-7, -1, 1e-10)]
    [InlineData(1e-7, 1e-12, double.PositiveInfinity)]
    public void Invalid_policies_are_rejected(double linear, double relative, double angular) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Tolerance(linear, relative, angular));

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(-Math.PI / 2, 3 * Math.PI / 2)]
    [InlineData(5 * Math.PI, Math.PI)]
    [InlineData(2 * Math.PI, 0.0)]
    public void Normalize_returns_zero_to_two_pi(double input, double expected) =>
        Assert.Equal(expected, Angles.Normalize(input), 1e-12);
}
