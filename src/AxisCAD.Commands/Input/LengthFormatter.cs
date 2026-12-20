using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Input;

public enum LengthDisplayStyle
{
    Decimal,
    Architectural,
}

/// <summary>Display-only rounding of lengths; stored geometry is never rounded (DOC-02).</summary>
public sealed record LengthFormatter(LengthUnit Units, LengthDisplayStyle Style, int DecimalPrecision = 4, int FractionDenominator = 16)
{
    public static LengthFormatter For(LengthUnit units) => new(
        units,
        units is LengthUnit.Inch or LengthUnit.Foot ? LengthDisplayStyle.Architectural : LengthDisplayStyle.Decimal,
        units switch
        {
            LengthUnit.Millimeter => 2,
            LengthUnit.Meter => 4,
            _ => 4,
        });

    /// <summary>
    /// The formatter for lengths in <paramref name="units"/> in this drawing: the drawing's display precision applies
    /// to its model units; other units (paper millimetres on a layout) keep their defaults.
    /// </summary>
    public static LengthFormatter For(DrawingState state, LengthUnit units)
    {
        ArgumentNullException.ThrowIfNull(state);
        var f = For(units);
        return units == state.Units ? f.With(state.Precision) : f;
    }

    /// <summary>The formatter for the active space of the drawing (model units, or paper millimetres on a layout).</summary>
    public static LengthFormatter For(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return For(state, state.ActiveUnits);
    }

    /// <summary>Applies a display precision; null values keep this formatter's defaults.</summary>
    public LengthFormatter With(DisplayPrecision precision)
    {
        ArgumentNullException.ThrowIfNull(precision);
        return this with
        {
            DecimalPrecision = precision.DecimalPlaces ?? DecimalPrecision,
            FractionDenominator = precision.FractionDenominator ?? FractionDenominator,
        };
    }

    /// <summary>The precision this formatter shows, in words ("2 decimal places", "1/16 inch").</summary>
    public string DescribePrecision() =>
        Style == LengthDisplayStyle.Architectural && MeasureFormat.IsImperial(Units)
            ? (FractionDenominator == 1 ? "whole inches" : string.Create(CultureInfo.InvariantCulture, $"1/{FractionDenominator} inch"))
            : string.Create(CultureInfo.InvariantCulture, $"{DecimalPrecision} decimal place{(DecimalPrecision == 1 ? "" : "s")}");

    public string Format(double value)
    {
        if (!double.IsFinite(value))
        {
            return "—";
        }

        return Style == LengthDisplayStyle.Architectural && MeasureFormat.IsImperial(Units)
            ? MeasureFormat.Architectural(UnitConversion.Convert(value, Units, LengthUnit.Inch), FractionDenominator)
            : value.ToString("F" + Math.Clamp(DecimalPrecision, 0, 10).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    public string FormatPoint(Point2 p) => $"{Format(p.X)}, {Format(p.Y)}";

    /// <summary>Area in square drawing units; imperial drawings also show square feet.</summary>
    public string FormatArea(double area)
    {
        if (!double.IsFinite(area))
        {
            return "—";
        }

        var c = CultureInfo.InvariantCulture;
        return Units switch
        {
            LengthUnit.Foot => string.Create(c, $"{area:F2} sq ft"),
            LengthUnit.Inch => string.Create(c, $"{area:F2} sq in ({area / 144:F2} sq ft)"),
            LengthUnit.Unitless => area.ToString("F" + DecimalPrecision.ToString(c), c),
            _ => area.ToString("F" + DecimalPrecision.ToString(c), c) + " " + UnitConversion.Abbreviation(Units) + "²",
        };
    }

    public static string FormatAngle(double radians, int precision = 2) =>
        Angles.RadiansToDegrees(Angles.Normalize(radians)).ToString("F" + precision.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) + "°";
}
