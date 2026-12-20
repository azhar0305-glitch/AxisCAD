namespace AxisCAD.Model;

/// <summary>Drawing (model) length units. The model is always 1:1 in these units.</summary>
public enum LengthUnit
{
    Unitless = 0,
    Millimeter = 1,
    Centimeter = 2,
    Meter = 3,
    Inch = 4,
    Foot = 5,
}

/// <summary>Exact unit factors (PROJECT_REQUIREMENTS NFR-01: 1 in = 25.4 mm, 1 ft = 304.8 mm).</summary>
public static class UnitConversion
{
    /// <summary>Millimetres per one unit, or null for <see cref="LengthUnit.Unitless"/> (no physical size).</summary>
    public static double? MillimetersPerUnit(LengthUnit unit) => unit switch
    {
        LengthUnit.Millimeter => 1.0,
        LengthUnit.Centimeter => 10.0,
        LengthUnit.Meter => 1000.0,
        LengthUnit.Inch => 25.4,
        LengthUnit.Foot => 304.8,
        LengthUnit.Unitless => null,
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unknown length unit."),
    };

    /// <summary>
    /// Converts a length between physical units. Unitless conversions are rejected: the caller must choose an interpretation.
    /// The factor is reduced as an exact integer ratio first, so e.g. inch→foot is exactly ÷12 and 168 in → 14 ft exactly.
    /// </summary>
    public static double Convert(double value, LengthUnit from, LengthUnit to)
    {
        if (from == to)
        {
            return value;
        }

        var (fn, fd) = ExactMillimeters(from)
            ?? throw new InvalidOperationException("Cannot convert from unitless: choose a physical unit first.");
        var (tn, td) = ExactMillimeters(to)
            ?? throw new InvalidOperationException("Cannot convert to unitless: choose a physical unit first.");

        // value × (fn/fd) / (tn/td) = value × (fn·td) / (fd·tn), reduced.
        var num = fn * td;
        var den = fd * tn;
        var g = (long)System.Numerics.BigInteger.GreatestCommonDivisor(num, den);
        num /= g;
        den /= g;
        return num == 1 ? value / den : den == 1 ? value * num : value * num / den;
    }

    /// <summary>Millimetres per unit as an exact fraction (numerator, denominator).</summary>
    private static (long Num, long Den)? ExactMillimeters(LengthUnit unit) => unit switch
    {
        LengthUnit.Millimeter => (1, 1),
        LengthUnit.Centimeter => (10, 1),
        LengthUnit.Meter => (1000, 1),
        LengthUnit.Inch => (127, 5),    // 25.4
        LengthUnit.Foot => (1524, 5),   // 304.8
        LengthUnit.Unitless => null,
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unknown length unit."),
    };

    public static string Abbreviation(LengthUnit unit) => unit switch
    {
        LengthUnit.Millimeter => "mm",
        LengthUnit.Centimeter => "cm",
        LengthUnit.Meter => "m",
        LengthUnit.Inch => "in",
        LengthUnit.Foot => "ft",
        LengthUnit.Unitless => "units",
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unknown length unit."),
    };
}
