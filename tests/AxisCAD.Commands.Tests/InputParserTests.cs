using System.Globalization;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>C-01: absolute/relative/polar and imperial parser; strict syntax; no culture drift.</summary>
public class InputParserTests
{
    private static readonly Point2 Last = new(10, 20);

    [Theory]
    [InlineData("100,200", 100, 200)]
    [InlineData(" -1.5 , 2e3 ", -1.5, 2000)]
    [InlineData(".5,0.", 0.5, 0)]
    [InlineData("@5,-5", 15, 15)]
    [InlineData("@ 0,0", 10, 20)]
    public void Cartesian_points(string text, double x, double y)
    {
        var r = InputParser.ParsePoint(text, LengthUnit.Millimeter, Last);
        Assert.True(r.Success, r.Error);
        Assert.Equal(x, r.Value.X, 1e-12);
        Assert.Equal(y, r.Value.Y, 1e-12);
    }

    [Fact]
    public void Relative_polar_is_counter_clockwise_degrees_from_plus_x()
    {
        var r = InputParser.ParsePoint("@100<90", LengthUnit.Millimeter, Point2.Origin);
        Assert.True(r.Success);
        Assert.Equal(0, r.Value.X, 1e-12);
        Assert.Equal(100, r.Value.Y, 1e-12);

        var r2 = InputParser.ParsePoint("@10<-45", LengthUnit.Millimeter, Point2.Origin);
        Assert.Equal(Math.Sqrt(50), r2.Value.X, 1e-12);
        Assert.Equal(-Math.Sqrt(50), r2.Value.Y, 1e-12);
    }

    [Theory]
    [InlineData("@foo,1")]
    [InlineData("1,2,3")]
    [InlineData("1;2")]
    [InlineData("NaN,1")]
    [InlineData("Infinity,0")]
    [InlineData("1e400,0")]
    [InlineData("1,")]
    [InlineData(",1")]
    [InlineData("100<45")]      // absolute polar not part of grammar
    [InlineData("@1<2<3")]
    [InlineData("1 000,2")]
    [InlineData("0x10,1")]
    public void Malformed_points_are_rejected_with_a_message(string text)
    {
        var r = InputParser.ParsePoint(text, LengthUnit.Millimeter, Last);
        Assert.False(r.Success);
        Assert.False(string.IsNullOrWhiteSpace(r.Error));
    }

    [Fact]
    public void Relative_input_without_a_previous_point_is_rejected()
    {
        var r = InputParser.ParsePoint("@1,1", LengthUnit.Millimeter, null);
        Assert.False(r.Success);
        Assert.Contains("absolute", r.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Parsing_ignores_current_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var r = InputParser.ParsePoint("1.5,2.25", LengthUnit.Millimeter, null);
            Assert.True(r.Success);
            Assert.Equal(new Point2(1.5, 2.25), r.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("12'", 144)]
    [InlineData("12'6\"", 150)]
    [InlineData("12' 6\"", 150)]
    [InlineData("12'-6\"", 150)]
    [InlineData("12' 6-1/2\"", 150.5)]
    [InlineData("12'-6 1/2\"", 150.5)]
    [InlineData("12' 6.5\"", 150.5)]
    [InlineData("6.5\"", 6.5)]
    [InlineData("3/4\"", 0.75)]
    [InlineData("-2'", -24)]
    [InlineData("1.5'", 18)]
    [InlineData("14", 14)]
    public void Imperial_lengths_in_inch_drawing(string text, double inches)
    {
        var r = InputParser.ParseLength(text, LengthUnit.Inch);
        Assert.True(r.Success, r.Error);
        Assert.Equal(inches, r.Value, 1e-12);
    }

    [Fact]
    public void Imperial_lengths_convert_exactly_to_feet_drawings()
    {
        var r = InputParser.ParseLength("12' 6\"", LengthUnit.Foot);
        Assert.True(r.Success);
        Assert.Equal(12.5, r.Value, 1e-12);
    }

    [Theory]
    [InlineData("12'6")]         // inches without mark
    [InlineData("6-1/0\"")]      // zero denominator
    [InlineData("6-3/2\"")]      // improper fraction
    [InlineData("12' 13\"")]     // inches ≥ 12 with feet
    [InlineData("12''")]
    [InlineData("\"")]
    [InlineData("'")]
    public void Malformed_imperial_lengths_are_rejected(string text) =>
        Assert.False(InputParser.ParseLength(text, LengthUnit.Inch).Success);

    [Fact]
    public void Feet_inch_notation_is_refused_in_metric_drawings()
    {
        var r = InputParser.ParseLength("12'", LengthUnit.Millimeter);
        Assert.False(r.Success);
        Assert.Contains("inches or feet", r.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Imperial_coordinate_pairs()
    {
        var r = InputParser.ParsePoint("@12',14'", LengthUnit.Inch, Point2.Origin);
        Assert.True(r.Success);
        Assert.Equal(new Point2(144, 168), r.Value);
    }
}
