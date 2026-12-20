using System.Globalization;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>Stable text style identifier. The Standard style has a fixed, well-known identifier.</summary>
public readonly record struct TextStyleId(Guid Value)
{
    public static TextStyleId Standard { get; } = new(new Guid("00000000-0000-0000-0000-000000000101"));

    public static TextStyleId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>
/// Named text appearance. The font is always the built-in <see cref="StrokeFont"/> (D-022).
/// <see cref="Height"/> 0 means "ask for the height when placing text"; a positive value is fixed.
/// </summary>
public sealed record TextStyle(TextStyleId Id, string Name)
{
    public const int MaxNameLength = 255;
    public const double MaxObliqueDegrees = 85;

    public string FontName { get; init; } = StrokeFont.Name;

    public double Height { get; init; }

    public double WidthFactor { get; init; } = 1;

    /// <summary>
    /// Annotative (D-048): a fixed <see cref="Height"/> is the height on paper, and new text in model space is drawn at
    /// that height × the drawing's annotation scale. Changing the annotation scale resizes text in this style.
    /// </summary>
    public bool Annotative { get; init; }

    /// <summary>Slant of the characters in radians (positive leans right).</summary>
    public double ObliqueAngle { get; init; }

    public static TextStyle CreateStandard() => new(TextStyleId.Standard, "Standard");

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > MaxNameLength || Name.Trim() != Name || Name.Any(char.IsControl))
        {
            return "Text style names must be 1–255 printable characters without leading or trailing spaces.";
        }

        if (FontName != StrokeFont.Name)
        {
            return $"Font '{FontName}' is not available; only {StrokeFont.Name} is supported.";
        }

        if (!double.IsFinite(Height) || Height < 0)
        {
            return "Text style height must be zero (variable) or positive.";
        }

        if (!double.IsFinite(WidthFactor) || WidthFactor < 0.01 || WidthFactor > 100)
        {
            return "Width factor must be between 0.01 and 100.";
        }

        if (!double.IsFinite(ObliqueAngle) || Math.Abs(ObliqueAngle) > Angles.DegreesToRadians(MaxObliqueDegrees))
        {
            return "Oblique angle must be between -85° and 85°.";
        }

        return null;
    }
}
