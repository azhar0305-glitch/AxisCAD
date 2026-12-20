using System.Globalization;

namespace AxisCAD.Model;

/// <summary>Stable leader style identifier. The Standard style has a fixed, well-known identifier.</summary>
public readonly record struct LeaderStyleId(Guid Value)
{
    public static LeaderStyleId Standard { get; } = new(new Guid("00000000-0000-0000-0000-000000000301"));

    public static LeaderStyleId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>The mark drawn at a leader's tip.</summary>
public enum LeaderArrow
{
    /// <summary>Filled triangle.</summary>
    Closed,

    /// <summary>Two strokes forming an open V.</summary>
    Open,

    /// <summary>Filled dot.</summary>
    Dot,

    /// <summary>No mark: the line simply ends.</summary>
    None,
}

/// <summary>
/// Leader appearance (D-044). Sizes are in drawing units. The note uses the leader's own text style for its font
/// shape (width factor, slant) and this style's <see cref="TextHeight"/> for its size.
/// </summary>
public sealed record LeaderStyle(LeaderStyleId Id, string Name)
{
    public LeaderArrow Arrow { get; init; } = LeaderArrow.Closed;

    public double ArrowSize { get; init; } = 2.5;

    /// <summary>
    /// Annotative (D-048): the sizes are paper sizes; leaders in model space are drawn at the drawing's annotation
    /// scale (their <see cref="LeaderEntity.SizeFactor"/>), and follow it when it changes.
    /// </summary>
    public bool Annotative { get; init; }

    public double TextHeight { get; init; } = 2.5;

    /// <summary>Length of the short horizontal line between the leader lines and the note; 0 draws none.</summary>
    public double LandingLength { get; init; } = 5;

    /// <summary>Gap between the end of the landing and the note.</summary>
    public double TextGap { get; init; } = 0.625;

    /// <summary>Default style sized for the drawing units, like the default dimension style.</summary>
    public static LeaderStyle CreateStandard(LengthUnit units)
    {
        var size = units switch
        {
            LengthUnit.Millimeter => 2.5,
            LengthUnit.Centimeter => 0.25,
            LengthUnit.Meter => 0.25,
            LengthUnit.Inch => 6.0,
            LengthUnit.Foot => 0.5,
            _ => 2.5,
        };
        return new LeaderStyle(LeaderStyleId.Standard, "Standard")
        {
            ArrowSize = size,
            TextHeight = size,
            LandingLength = size * 2,
            TextGap = size / 4,
        };
    }

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > TextStyle.MaxNameLength || Name.Trim() != Name || Name.Any(char.IsControl))
        {
            return "Leader style names must be 1–255 printable characters without leading or trailing spaces.";
        }

        if (!Positive(ArrowSize) || !Positive(TextHeight))
        {
            return "Arrow size and text height must be greater than zero.";
        }

        if (!NonNegative(LandingLength) || !NonNegative(TextGap))
        {
            return "Landing length and text gap must be zero or positive.";
        }

        return Enum.IsDefined(Arrow) ? null : "Unknown leader arrow.";
    }

    /// <summary>This style with every size multiplied by <paramref name="factor"/> (unit changes).</summary>
    public LeaderStyle Scaled(double factor) => this with
    {
        ArrowSize = ArrowSize * factor,
        TextHeight = TextHeight * factor,
        LandingLength = LandingLength * factor,
        TextGap = TextGap * factor,
    };

    private static bool Positive(double v) => double.IsFinite(v) && v > 0;

    private static bool NonNegative(double v) => double.IsFinite(v) && v >= 0;
}
