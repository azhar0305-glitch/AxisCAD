using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

public class FormatterAndAssistTests
{
    [Theory]
    [InlineData(150.5, "12'-6 1/2\"")]
    [InlineData(144, "12'-0\"")]
    [InlineData(6.25, "0'-6 1/4\"")]
    [InlineData(11.99999, "1'-0\"")]   // rounding carries into feet
    [InlineData(-30, "-2'-6\"")]
    [InlineData(0, "0'-0\"")]
    public void Architectural_display_in_inch_drawings(double inches, string expected) =>
        Assert.Equal(expected, LengthFormatter.For(LengthUnit.Inch).Format(inches));

    [Fact]
    public void Architectural_display_in_feet_drawings() =>
        Assert.Equal("12'-6\"", LengthFormatter.For(LengthUnit.Foot).Format(12.5));

    [Fact]
    public void Decimal_display_is_invariant_and_does_not_change_value()
    {
        var f = LengthFormatter.For(LengthUnit.Millimeter);
        Assert.Equal("1234.57", f.Format(1234.5678));
        Assert.Equal("—", f.Format(double.NaN));
        Assert.Equal("90.00°", LengthFormatter.FormatAngle(Math.PI / 2));
        Assert.Equal("270.00°", LengthFormatter.FormatAngle(-Math.PI / 2));
    }

    [Fact]
    public void Ortho_constrains_to_dominant_axis_from_anchor()
    {
        // docs/COMMANDS.md: pointer near (8,2) after (0,0) gives (8,0).
        Assert.Equal(new Point2(8, 0), PointerAssist.Apply(new Point2(8, 2), Point2.Origin, ortho: true, gridSnap: false, 1));
        Assert.Equal(new Point2(0, 9), PointerAssist.Apply(new Point2(2, 9), Point2.Origin, ortho: true, gridSnap: false, 1));
        // Without an anchor ortho has no effect.
        Assert.Equal(new Point2(8, 2), PointerAssist.Apply(new Point2(8, 2), null, ortho: true, gridSnap: false, 1));
    }

    [Fact]
    public void Grid_snap_rounds_to_increment_and_keeps_ortho_constraint()
    {
        Assert.Equal(new Point2(10, 20), PointerAssist.Apply(new Point2(12.4, 17.6), null, ortho: false, gridSnap: true, 5));
        Assert.Equal(new Point2(10, 3), PointerAssist.Apply(new Point2(11.9, 4.2), new Point2(0, 3), ortho: true, gridSnap: true, 5));
    }
}
