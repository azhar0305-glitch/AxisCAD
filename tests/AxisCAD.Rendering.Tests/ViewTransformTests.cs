using AxisCAD.Geometry;
using AxisCAD.Rendering;

namespace AxisCAD.Rendering.Tests;

/// <summary>V-01: world/view inverse, wheel anchor, pan and fit at several scales and offsets.</summary>
public class ViewTransformTests
{
    public static TheoryData<double, double, double> Views => new()
    {
        { 0, 0, 1 },
        { 1234.5, -987.25, 0.001 },
        { -5e6, 7e6, 250 },
        { 1e7, 1e7, 1e4 },
    };

    [Theory]
    [MemberData(nameof(Views))]
    public void World_screen_round_trip(double cx, double cy, double scale)
    {
        var v = new ViewTransform(cx, cy, scale, 831, 607);
        var p = new Point2(cx + (100 / scale), cy - (37.5 / scale));
        var s = v.WorldToScreen(p);
        // Representing p near |c| costs up to one ulp of |c| in world units, i.e. ulp·scale in DIPs.
        var ulp = Math.BitIncrement(Math.Max(Math.Abs(cx), Math.Abs(cy))) - Math.Max(Math.Abs(cx), Math.Abs(cy));
        var dipTol = 1e-9 + (2 * ulp * scale);
        Assert.Equal((831 / 2.0) + 100, s.X, dipTol);
        Assert.Equal((607 / 2.0) + 37.5, s.Y, dipTol);
        Assert.True(dipTol < 0.001, "screen error must stay far below one DIP");
        var back = v.ScreenToWorld(s);
        Assert.Equal(p.X, back.X, 2 * ulp + 1e-12);
        Assert.Equal(p.Y, back.Y, 2 * ulp + 1e-12);
    }

    [Fact]
    public void Screen_y_axis_points_down()
    {
        var v = new ViewTransform(0, 0, 2, 100, 100);
        Assert.Equal(new ScreenPoint(50, 50), v.WorldToScreen(Point2.Origin));
        Assert.Equal(new ScreenPoint(70, 30), v.WorldToScreen(new Point2(10, 10)));
    }

    [Theory]
    [InlineData(1.25)]
    [InlineData(0.8)]
    [InlineData(10)]
    public void Zoom_keeps_world_point_under_cursor_fixed(double factor)
    {
        var v = new ViewTransform(100, 50, 3, 800, 600);
        var anchor = new ScreenPoint(123.4, 456.7);
        var before = v.ScreenToWorld(anchor);
        var z = v.ZoomAt(anchor, factor);
        var after = z.ScreenToWorld(anchor);
        Assert.Equal(before.X, after.X, 1e-9);
        Assert.Equal(before.Y, after.Y, 1e-9);
        Assert.Equal(3 * factor, z.Scale, 1e-12);
    }

    [Fact]
    public void Zoom_scale_is_clamped_and_rejects_invalid_factors()
    {
        var v = new ViewTransform(0, 0, 1, 100, 100);
        Assert.Equal(ViewTransform.MaxScale, v.ZoomAt(new ScreenPoint(0, 0), 1e20).Scale);
        Assert.Equal(v, v.ZoomAt(new ScreenPoint(0, 0), double.NaN));
        Assert.Equal(v, v.ZoomAt(new ScreenPoint(0, 0), -2));
    }

    [Fact]
    public void Pan_moves_content_with_pointer()
    {
        var v = new ViewTransform(0, 0, 2, 100, 100);
        var p = new Point2(5, 5);
        var s0 = v.WorldToScreen(p);
        var s1 = v.Pan(10, -4).WorldToScreen(p);
        Assert.Equal(s0.X + 10, s1.X, 1e-12);
        Assert.Equal(s0.Y - 4, s1.Y, 1e-12);
    }

    [Fact]
    public void Fit_frames_bounds_with_margin()
    {
        var v = new ViewTransform(0, 0, 1, 1000, 500).Fit(new Bounds2(0, 0, 144, 168), 0.05);
        Assert.Equal(new Point2(72, 84), v.Center);
        Assert.Equal(450.0 / 168, v.Scale, 1e-12); // height-limited
        var visible = v.VisibleWorld;
        Assert.True(visible.Contains(new Bounds2(0, 0, 144, 168)));
    }

    [Fact]
    public void Fit_with_bottom_inset_keeps_the_bounds_above_it()
    {
        // A 1000 x 500 canvas whose bottom 100 DIPs are covered (the floating command line).
        var bounds = new Bounds2(0, 0, 144, 168);
        var v = new ViewTransform(0, 0, 1, 1000, 500).Fit(bounds, 0.05, bottomInsetDips: 100);
        Assert.Equal(400 * 0.9 / 168, v.Scale, 1e-12);
        var bottom = v.WorldToScreen(new Point2(72, 0)).Y;
        var top = v.WorldToScreen(new Point2(72, 168)).Y;
        Assert.Equal(400 * 0.05, top, 1e-9);           // the margin above
        Assert.Equal(400 - (400 * 0.05), bottom, 1e-9); // and above the covered strip
        Assert.Equal(500, v.WorldToScreen(new Point2(72, 84)).X, 1e-9); // centred across

        // Never more than 60 % of the height is given up, and nonsense insets are ignored.
        Assert.Equal(200 * 0.9 / 168, new ViewTransform(0, 0, 1, 1000, 500).Fit(bounds, 0.05, 1e6).Scale, 1e-12);
        Assert.Equal(new ViewTransform(0, 0, 1, 1000, 500).Fit(bounds, 0.05), new ViewTransform(0, 0, 1, 1000, 500).Fit(bounds, 0.05, double.NaN));
    }

    [Fact]
    public void Fit_of_single_point_keeps_scale_and_empty_bounds_are_ignored()
    {
        var v = new ViewTransform(0, 0, 7, 100, 100);
        Assert.Equal(7, v.Fit(new Bounds2(3, 3, 3, 3)).Scale);
        Assert.Equal(new Point2(3, 3), v.Fit(new Bounds2(3, 3, 3, 3)).Center);
        Assert.Equal(v, v.Fit(Bounds2.Empty));
    }

    [Theory]
    [InlineData(1.0, 5.0)]
    [InlineData(2.0, 10.0)]
    [InlineData(5.0, 10.0)]
    [InlineData(0.2, 1.0)]
    [InlineData(50.0, 100.0)]
    public void Major_grid_is_a_multiple_of_minor(double minor, double major)
    {
        Assert.Equal(major, GridSpacing.MajorFor(minor), major * 1e-12);
    }
}
