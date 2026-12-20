using System.Globalization;

namespace AxisCAD.Model;

/// <summary>
/// How lengths in model units are shown (DOC-02, NFR-01): decimal places for metric and unitless drawings, the
/// smallest fraction of an inch for feet and inches. Display only: stored geometry is never rounded. Null values
/// mean "the default for the units". Saved with the drawing (schema 6).
/// </summary>
public sealed record DisplayPrecision(int? DecimalPlaces = null, int? FractionDenominator = null)
{
    public const int MaxDecimalPlaces = 8;
    public const int MaxFractionDenominator = 256;

    public static DisplayPrecision Default { get; } = new();

    public static bool IsValidDecimalPlaces(int places) => places is >= 0 and <= MaxDecimalPlaces;

    /// <summary>1, 2, 4 … 256: whole inches down to 1/256 inch.</summary>
    public static bool IsValidFractionDenominator(int denominator) =>
        denominator is >= 1 and <= MaxFractionDenominator && (denominator & (denominator - 1)) == 0;

    public static string DecimalPlacesRule => string.Create(CultureInfo.InvariantCulture, $"Decimal places must be a whole number from 0 to {MaxDecimalPlaces}.");

    public static string FractionRule => string.Create(CultureInfo.InvariantCulture, $"The smallest fraction must be 1/1, 1/2, 1/4 … 1/{MaxFractionDenominator} of an inch.");

    /// <summary>Returns an error message, or null when both values are absent or valid.</summary>
    public string? Validate()
    {
        if (DecimalPlaces is { } places && !IsValidDecimalPlaces(places))
        {
            return DecimalPlacesRule;
        }

        return FractionDenominator is { } d && !IsValidFractionDenominator(d) ? FractionRule : null;
    }
}
