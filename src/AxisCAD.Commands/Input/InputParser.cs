using System.Globalization;
using System.Text.RegularExpressions;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Input;

/// <summary>Result of parsing user text: a value or a user-facing error message.</summary>
public readonly record struct ParseResult<T>(bool Success, T Value, string? Error)
{
    public static ParseResult<T> Ok(T value) => new(true, value, null);
    public static ParseResult<T> Fail(string error) => new(false, default!, error);
}

/// <summary>
/// Strict command-line grammar (docs/COMMANDS.md): invariant decimal dot, comma as coordinate separator,
/// <c>x,y</c> absolute, <c>@dx,dy</c> relative, <c>@dist&lt;angle</c> relative polar (degrees CCW from +X),
/// and feet/inch lengths such as <c>12'</c>, <c>12'6"</c>, <c>12' 6-1/2"</c>, <c>6.5"</c> in imperial drawings.
/// NaN, infinity and malformed values are rejected.
/// </summary>
public static partial class InputParser
{
    [GeneratedRegex(@"^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d{1,3})?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();

    // feet part, optional separator, inch part with optional fraction; all anchored.
    [GeneratedRegex(
        @"^(?<sign>[+-])?(?:(?<ft>\d+(?:\.\d+)?)')?(?:\s*-?\s*(?:(?<in>\d+(?:\.\d+)?)(?:(?:\s+|-)(?<num>\d+)/(?<den>\d+))?|(?<num2>\d+)/(?<den2>\d+))"")?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ImperialPattern();

    /// <summary>Plain signed decimal number in invariant culture.</summary>
    public static ParseResult<double> ParseNumber(string? text)
    {
        var t = text?.Trim() ?? string.Empty;
        if (t.Length == 0)
        {
            return ParseResult<double>.Fail("A number is required.");
        }

        if (!NumberPattern().IsMatch(t)
            || !double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
        {
            return ParseResult<double>.Fail($"'{t}' is not a valid number (use a decimal point, e.g. 12.5).");
        }

        return double.IsFinite(v) ? ParseResult<double>.Ok(v) : ParseResult<double>.Fail($"'{t}' is out of range.");
    }

    /// <summary>Length in drawing units. Feet/inch notation is accepted only in inch or foot drawings.</summary>
    public static ParseResult<double> ParseLength(string? text, LengthUnit units)
    {
        var t = text?.Trim() ?? string.Empty;
        if (t.Contains('\'', StringComparison.Ordinal) || t.Contains('"', StringComparison.Ordinal))
        {
            return ParseImperial(t, units);
        }

        return ParseNumber(t);
    }

    public static ParseResult<double> ParseAngleDegrees(string? text)
    {
        var r = ParseNumber(text);
        return r.Success ? ParseResult<double>.Ok(Angles.DegreesToRadians(r.Value)) : r;
    }

    /// <summary>True when the text uses point syntax (contains a comma or '&lt;', or starts with '@').</summary>
    public static bool LooksLikePoint(string? text)
    {
        var t = text?.Trim() ?? string.Empty;
        return t.StartsWith('@') || t.Contains(',', StringComparison.Ordinal) || t.Contains('<', StringComparison.Ordinal);
    }

    /// <param name="lastPoint">Last accepted point of the current command, required for relative input.</param>
    public static ParseResult<Point2> ParsePoint(string? text, LengthUnit units, Point2? lastPoint)
    {
        var t = text?.Trim() ?? string.Empty;
        if (t.Length == 0)
        {
            return ParseResult<Point2>.Fail("A point is required.");
        }

        var relative = t.StartsWith('@');
        if (relative)
        {
            t = t[1..].Trim();
            if (lastPoint is null)
            {
                return ParseResult<Point2>.Fail("No previous point in this command: enter an absolute point first.");
            }
        }

        if (t.Contains('<', StringComparison.Ordinal))
        {
            if (!relative)
            {
                return ParseResult<Point2>.Fail("Polar input must be relative, e.g. @100<45.");
            }

            var parts = t.Split('<');
            if (parts.Length != 2)
            {
                return ParseResult<Point2>.Fail("Polar input needs one distance and one angle, e.g. @100<45.");
            }

            var dist = ParseLength(parts[0], units);
            if (!dist.Success)
            {
                return ParseResult<Point2>.Fail(dist.Error!);
            }

            var angle = ParseAngleDegrees(parts[1]);
            if (!angle.Success)
            {
                return ParseResult<Point2>.Fail(angle.Error!);
            }

            return ParseResult<Point2>.Ok(lastPoint!.Value + Vector2.FromPolar(dist.Value, angle.Value));
        }

        var xy = t.Split(',');
        if (xy.Length != 2)
        {
            return ParseResult<Point2>.Fail(xy.Length > 2
                ? "Too many commas: use a decimal point for fractions and one comma between X and Y."
                : "A point needs X and Y separated by a comma, e.g. 100,200.");
        }

        var x = ParseLength(xy[0], units);
        if (!x.Success)
        {
            return ParseResult<Point2>.Fail(x.Error!);
        }

        var y = ParseLength(xy[1], units);
        if (!y.Success)
        {
            return ParseResult<Point2>.Fail(y.Error!);
        }

        var p = new Point2(x.Value, y.Value);
        return ParseResult<Point2>.Ok(relative ? lastPoint!.Value + p.ToVector() : p);
    }

    private static ParseResult<double> ParseImperial(string t, LengthUnit units)
    {
        if (units is not (LengthUnit.Inch or LengthUnit.Foot))
        {
            return ParseResult<double>.Fail("Feet/inch notation needs a drawing in inches or feet.");
        }

        var m = ImperialPattern().Match(t);
        var hasFeet = m.Groups["ft"].Success;
        var hasInch = m.Groups["in"].Success || m.Groups["num2"].Success;
        if (!m.Success || (!hasFeet && !hasInch))
        {
            return ParseResult<double>.Fail($"'{t}' is not a valid feet/inch length (examples: 12', 12'6\", 12' 6-1/2\", 6.5\").");
        }

        double inches = 0;
        if (hasFeet)
        {
            inches += 12 * double.Parse(m.Groups["ft"].Value, CultureInfo.InvariantCulture);
        }

        double inchPart = 0;
        if (m.Groups["in"].Success)
        {
            inchPart = double.Parse(m.Groups["in"].Value, CultureInfo.InvariantCulture);
        }

        var num = m.Groups["num"].Success ? m.Groups["num"] : m.Groups["num2"];
        var den = m.Groups["den"].Success ? m.Groups["den"] : m.Groups["den2"];
        if (num.Success)
        {
            var n = double.Parse(num.Value, CultureInfo.InvariantCulture);
            var d = double.Parse(den.Value, CultureInfo.InvariantCulture);
            if (d == 0)
            {
                return ParseResult<double>.Fail("Fraction denominator cannot be zero.");
            }

            if (n >= d)
            {
                return ParseResult<double>.Fail("Fraction must be less than one (e.g. 6-1/2\").");
            }

            inchPart += n / d;
        }

        if (hasFeet && inchPart >= 12)
        {
            return ParseResult<double>.Fail("Inches must be less than 12 when feet are given.");
        }

        inches += inchPart;
        if (m.Groups["sign"].Value == "-")
        {
            inches = -inches;
        }

        if (!double.IsFinite(inches))
        {
            return ParseResult<double>.Fail($"'{t}' is out of range.");
        }

        return ParseResult<double>.Ok(UnitConversion.Convert(inches, LengthUnit.Inch, units));
    }
}
