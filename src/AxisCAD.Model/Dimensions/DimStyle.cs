using System.Globalization;

namespace AxisCAD.Model;

/// <summary>Stable dimension style identifier. The Standard style has a fixed, well-known identifier.</summary>
public readonly record struct DimStyleId(Guid Value)
{
    public static DimStyleId Standard { get; } = new(new Guid("00000000-0000-0000-0000-000000000201"));

    public static DimStyleId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}

public enum ArrowKind
{
    /// <summary>Filled triangle.</summary>
    Closed,

    /// <summary>Short oblique stroke (architectural tick).</summary>
    Tick,
}

/// <summary>
/// Dimension appearance. Sizes are in drawing units before <see cref="Scale"/>; the drawn size is size × scale.
/// <see cref="Precision"/> is decimal places for decimal units, or the fraction denominator 2^Precision for
/// feet-inches. Text is drawn with the built-in stroke font.
/// </summary>
public sealed record DimStyle(DimStyleId Id, string Name)
{
    public const int MaxPrecision = 6;

    public double TextHeight { get; init; } = 2.5;

    public double ArrowSize { get; init; } = 2.5;

    public ArrowKind Arrow { get; init; } = ArrowKind.Closed;

    /// <summary>Gap between the measured point and the start of an extension line.</summary>
    public double ExtensionOffset { get; init; } = 0.625;

    /// <summary>How far extension lines continue past the dimension line.</summary>
    public double ExtensionExtend { get; init; } = 1.25;

    /// <summary>Gap between the dimension line and its text.</summary>
    public double TextGap { get; init; } = 0.625;

    /// <summary>Distance between stacked baseline dimension lines: room for one line of text (before <see cref="Scale"/>).</summary>
    public double BaselineSpacing => TextHeight + (2 * TextGap);

    public int Precision { get; init; } = 2;

    public int AnglePrecision { get; init; }

    public double Scale { get; init; } = 1;

    /// <summary>
    /// Annotative (D-048): the sizes are paper sizes; dimensions in model space are drawn at the drawing's annotation
    /// scale (their <see cref="DimensionEntity.SizeFactor"/>), and follow it when it changes.
    /// </summary>
    public bool Annotative { get; init; }

    /// <summary>Default style sized for the drawing units (matches the default text height).</summary>
    public static DimStyle CreateStandard(LengthUnit units)
    {
        var (size, precision) = units switch
        {
            LengthUnit.Millimeter => (2.5, 0),
            LengthUnit.Centimeter => (0.25, 1),
            LengthUnit.Meter => (0.25, 2),
            LengthUnit.Inch => (6.0, 3),
            LengthUnit.Foot => (0.5, 3),
            _ => (2.5, 2),
        };
        return new DimStyle(DimStyleId.Standard, "Standard")
        {
            TextHeight = size,
            ArrowSize = size,
            ExtensionOffset = size / 4,
            ExtensionExtend = size / 2,
            TextGap = size / 4,
            Precision = precision,
            Arrow = MeasureFormat.IsImperial(units) ? ArrowKind.Tick : ArrowKind.Closed,
        };
    }

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > TextStyle.MaxNameLength || Name.Trim() != Name || Name.Any(char.IsControl))
        {
            return "Dimension style names must be 1–255 printable characters without leading or trailing spaces.";
        }

        if (!Positive(TextHeight) || !Positive(ArrowSize) || !Positive(Scale))
        {
            return "Text height, arrow size and scale must be greater than zero.";
        }

        if (!NonNegative(ExtensionOffset) || !NonNegative(ExtensionExtend) || !NonNegative(TextGap))
        {
            return "Extension offset, extension and text gap must be zero or positive.";
        }

        if (Precision is < 0 or > MaxPrecision || AnglePrecision is < 0 or > 4)
        {
            return $"Precision must be 0–{MaxPrecision} (angles 0–4).";
        }

        return Enum.IsDefined(Arrow) ? null : "Unknown arrow kind.";
    }

    /// <summary>Formats a measured length with this style's precision.</summary>
    public string FormatLength(double value, LengthUnit units) =>
        MeasureFormat.Length(value, units, Precision, 1 << Math.Clamp(Precision, 1, MaxPrecision));

    public string FormatAngle(double radians) => MeasureFormat.Angle(radians, AnglePrecision);

    private static bool Positive(double v) => double.IsFinite(v) && v > 0;

    private static bool NonNegative(double v) => double.IsFinite(v) && v >= 0;
}
