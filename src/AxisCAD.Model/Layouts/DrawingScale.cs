using System.Globalization;
namespace AxisCAD.Model;

/// <summary>
/// Drawing scale arithmetic for plots and viewports (docs/DXF_AND_PRINTING.md "Plot model and page geometry"): the model stays 1:1 in its
/// units, and at 1:n a model length L prints as L × mmPerUnit / n millimetres. A scale is carried as paper
/// millimetres per drawing unit.
/// </summary>
public static class DrawingScale
{
    /// <summary>Common architectural and engineering ratios offered in lists (denominators of 1:n).</summary>
    public static IReadOnlyList<double> CommonDenominators { get; } = [1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 12, 16, 24, 48, 96, 192];

    /// <summary>Paper mm per drawing unit for 1:<paramref name="denominator"/>.</summary>
    public static double FromRatio(double denominator, LengthUnit units)
    {
        if (!double.IsFinite(denominator) || denominator <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(denominator), "The scale must be positive.");
        }

        var mm = UnitConversion.MillimetersPerUnit(units)
            ?? throw new InvalidOperationException("A unitless drawing has no physical size: choose what one drawing unit represents before plotting at an exact scale.");
        return mm / denominator;
    }

    /// <summary>n of 1:n for a scale of <paramref name="paperPerUnit"/> mm per drawing unit, or null when unitless.</summary>
    public static double? Denominator(double paperPerUnit, LengthUnit units) =>
        UnitConversion.MillimetersPerUnit(units) is { } mm && paperPerUnit > 0 ? mm / paperPerUnit : null;

    /// <summary>"1:50", "2:1", or "1 unit = 0.02 mm" for unitless drawings.</summary>
    public static string Describe(double paperPerUnit, LengthUnit units)
    {
        if (Denominator(paperPerUnit, units) is not { } n)
        {
            return string.Create(CultureInfo.InvariantCulture, $"1 unit = {paperPerUnit:0.######} mm");
        }

        return n >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"1:{Round(n)}")
            : string.Create(CultureInfo.InvariantCulture, $"{Round(1 / n)}:1");

        static string Round(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 * Math.Max(1, v)
            ? Math.Round(v).ToString("0", CultureInfo.InvariantCulture)
            : v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Parses a scale typed by the user: "1:50", "2:1", "1/50", "50" (meaning 1:50), or an imperial equation such as
    /// 1/4"=1'-0" or 3"=1' (paper length = model length). Returns paper mm per drawing unit.
    /// </summary>
    public static bool TryParse(string? text, LengthUnit units, out double paperPerUnit, out string? error)
    {
        paperPerUnit = 0;
        error = null;
        var t = (text ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (t.Length == 0)
        {
            error = "Enter a scale such as 1:50.";
            return false;
        }

        if (UnitConversion.MillimetersPerUnit(units) is null)
        {
            error = "A unitless drawing has no physical size: choose what one drawing unit represents first.";
            return false;
        }

        double paper, real;
        var eq = t.IndexOf('=', StringComparison.Ordinal);
        if (eq > 0)
        {
            if (!TryImperial(t[..eq], out paper) || !TryImperial(t[(eq + 1)..], out real))
            {
                error = "Write an imperial scale as paper = model lengths with inch (\") or foot (') marks, e.g. 1/4\"=1'-0\".";
                return false;
            }
        }
        else
        {
            var sep = t.IndexOfAny([':', '/']);
            if (sep < 0)
            {
                paper = 1;
                if (!TryNumber(t, out real))
                {
                    error = "Enter a scale such as 1:50.";
                    return false;
                }
            }
            else if (!TryNumber(t[..sep], out paper) || !TryNumber(t[(sep + 1)..], out real))
            {
                error = "Enter a scale such as 1:50.";
                return false;
            }
        }

        if (!(paper > 0) || !(real > 0) || !double.IsFinite(paper / real))
        {
            error = "Both sides of a scale must be positive.";
            return false;
        }

        // paper : real is a pure ratio (1:50 means 1 mm on paper per 50 mm of model).
        paperPerUnit = FromRatio(real / paper, units);
        if (paperPerUnit < ViewportEntity.MinScale || paperPerUnit > ViewportEntity.MaxScale)
        {
            error = "That scale is outside the supported range.";
            return false;
        }

        return true;
    }

    private static bool TryNumber(string s, out double value)
    {
        value = 0;
        var slash = s.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0)
        {
            return double.TryParse(s[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                && double.TryParse(s[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
                && b != 0 && double.IsFinite(value = a / b);
        }

        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    /// <summary>Feet and/or inches, e.g. 1'-6", 1/4", 3', 1'6" → millimetres.</summary>
    private static bool TryImperial(string s, out double mm)
    {
        mm = 0;
        var feet = 0.0;
        var rest = s;
        var tick = s.IndexOf('\'', StringComparison.Ordinal);
        if (tick >= 0)
        {
            if (!TryNumber(s[..tick], out feet))
            {
                return false;
            }

            rest = s[(tick + 1)..].TrimStart('-');
        }

        var inches = 0.0;
        if (rest.Length > 0)
        {
            if (!rest.EndsWith('"') || !TryInches(rest[..^1], out inches))
            {
                return false;
            }
        }
        else if (tick < 0)
        {
            return false;
        }

        mm = (feet * 304.8) + (inches * 25.4);
        return true;
    }

    /// <summary>"6", "1/4", "1-1/2" or "1 1/2" inches.</summary>
    private static bool TryInches(string s, out double inches)
    {
        var dash = s.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && TryNumber(s[..dash], out var whole) && TryNumber(s[(dash + 1)..], out var frac))
        {
            inches = whole + frac;
            return true;
        }

        return TryNumber(s, out inches);
    }
}
