using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

public class UnitConversionTests
{
    [Theory]
    [InlineData(LengthUnit.Millimeter, 1.0)]
    [InlineData(LengthUnit.Centimeter, 10.0)]
    [InlineData(LengthUnit.Meter, 1000.0)]
    [InlineData(LengthUnit.Inch, 25.4)]
    [InlineData(LengthUnit.Foot, 304.8)]
    public void Factors_are_exact_definitions(LengthUnit unit, double mm) =>
        Assert.Equal(mm, UnitConversion.MillimetersPerUnit(unit));

    [Fact]
    public void Twelve_feet_is_3657_6_mm()
    {
        Assert.Equal(3657.6, UnitConversion.Convert(12, LengthUnit.Foot, LengthUnit.Millimeter), 1e-9);
        Assert.Equal(144.0, UnitConversion.Convert(12, LengthUnit.Foot, LengthUnit.Inch), 1e-12);
    }

    [Theory]
    [InlineData(168.0, LengthUnit.Inch, LengthUnit.Foot, 14.0)]
    [InlineData(150.0, LengthUnit.Inch, LengthUnit.Foot, 12.5)]
    [InlineData(14.0, LengthUnit.Foot, LengthUnit.Inch, 168.0)]
    [InlineData(2500.0, LengthUnit.Millimeter, LengthUnit.Meter, 2.5)]
    [InlineData(254.0, LengthUnit.Millimeter, LengthUnit.Inch, 10.0)]
    public void Exact_ratio_conversions_are_bit_exact(double value, LengthUnit from, LengthUnit to, double expected) =>
        Assert.Equal(expected, UnitConversion.Convert(value, from, to));

    [Fact]
    public void Five_metres_is_5000_mm()
    {
        Assert.Equal(5000.0, UnitConversion.Convert(5, LengthUnit.Meter, LengthUnit.Millimeter));
    }

    [Fact]
    public void Unitless_conversion_requires_an_explicit_choice()
    {
        Assert.Null(UnitConversion.MillimetersPerUnit(LengthUnit.Unitless));
        Assert.Throws<InvalidOperationException>(() => UnitConversion.Convert(1, LengthUnit.Unitless, LengthUnit.Meter));
        Assert.Throws<InvalidOperationException>(() => UnitConversion.Convert(1, LengthUnit.Meter, LengthUnit.Unitless));
        Assert.Equal(7.0, UnitConversion.Convert(7, LengthUnit.Unitless, LengthUnit.Unitless));
    }
}
