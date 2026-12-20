using System.Globalization;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// Display formatting of measured values, shared by the command line, inspector and dimension text.
/// Inch and foot drawings use feet-inches with fractions; other units use decimals. Display rounding never
/// changes stored geometry (DOC-02).
/// </summary>
public static class MeasureFormat
{
    public static bool IsImperial(LengthUnit units) => units is LengthUnit.Inch or LengthUnit.Foot;

    /// <param name="decimals">Decimal places (0–10) for decimal units.</param>
    /// <param name="denominator">Fraction denominator (2–64, power of two) for feet-inches.</param>
    public static string Length(double value, LengthUnit units, int decimals, int denominator)
    {
        if (!double.IsFinite(value))
        {
            return "—";
        }

        return IsImperial(units)
            ? Architectural(UnitConversion.Convert(value, units, LengthUnit.Inch), denominator)
            : value.ToString("F" + Math.Clamp(decimals, 0, 10).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    /// <summary>Angle in degrees with the given decimal places, e.g. "45.00°".</summary>
    public static string Angle(double radians, int decimals) =>
        Angles.RadiansToDegrees(radians).ToString("F" + Math.Clamp(decimals, 0, 8).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) + "°";

    /// <summary>Feet-inches with fractional inches, e.g. 12'-6 1/2".</summary>
    public static string Architectural(double inches, int denominator)
    {
        var den = DisplayPrecision.IsValidFractionDenominator(denominator) ? denominator : 16; // 1 (whole inches) to 1/256
        var negative = inches < 0;
        var totalUnits = (long)Math.Round(Math.Abs(inches) * den, MidpointRounding.AwayFromZero);
        var feet = totalUnits / (12L * den);
        var rem = totalUnits % (12L * den);
        var wholeIn = rem / den;
        var frac = rem % den;
        var fracText = string.Empty;
        if (frac != 0)
        {
            long n = frac, d = den;
            while (n % 2 == 0)
            {
                n /= 2;
                d /= 2;
            }

            fracText = string.Create(CultureInfo.InvariantCulture, $" {n}/{d}");
        }

        var sign = negative && totalUnits != 0 ? "-" : string.Empty;
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{feet}'-{wholeIn}{fracText}\"");
    }
}
