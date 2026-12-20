using System.Globalization;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Properties;

/// <summary>How a style dialog shows and edits one field (D-061).</summary>
public enum StyleFieldKind
{
    /// <summary>A text box.</summary>
    Text,

    /// <summary>A drop-down list of <see cref="StyleField{TStyle}.Choices"/>.</summary>
    Choice,

    /// <summary>A check box: the value is "true" or "false".</summary>
    Check,
}

/// <summary>
/// One editable setting of a style: its label, how it is shown, and how typed text is turned back into the style.
/// <see cref="Set"/> returns the updated style, or an error message for the user. A field with a <see cref="Group"/>
/// starts a new column headed by it.
/// </summary>
public sealed record StyleField<TStyle>(
    string Label,
    StyleFieldKind Kind,
    Func<TStyle, string> Get,
    Func<TStyle, string, (TStyle? Style, string? Error)> Set,
    IReadOnlyList<string>? Choices = null,
    string? Help = null,
    Func<TStyle, bool>? IsReadOnly = null,
    string? Group = null)
    where TStyle : class;

/// <summary>
/// The working copy a style dialog edits (D-061): the styles, which is current, and which is selected. Nothing reaches
/// the drawing until the dialog commits the table with <see cref="StyleTableEdits"/>, as one undo step.
/// </summary>
public sealed class StyleTableDraft<TStyle, TId>
    where TStyle : class
    where TId : struct
{
    private readonly List<TStyle> _styles;
    private readonly Func<TStyle, TId> _idOf;
    private readonly Func<TStyle, string> _nameOf;
    private readonly Func<TStyle, string, TStyle> _copyAs;

    /// <param name="copyAs">A copy of a style with a new id and the given name.</param>
    public StyleTableDraft(IEnumerable<TStyle> styles, TId current, Func<TStyle, TId> idOf, Func<TStyle, string> nameOf, Func<TStyle, string, TStyle> copyAs)
    {
        ArgumentNullException.ThrowIfNull(styles);
        _styles = [.. styles];
        _idOf = idOf ?? throw new ArgumentNullException(nameof(idOf));
        _nameOf = nameOf ?? throw new ArgumentNullException(nameof(nameOf));
        _copyAs = copyAs ?? throw new ArgumentNullException(nameof(copyAs));
        Current = current;
        Selected = Math.Max(0, _styles.FindIndex(s => EqualityComparer<TId>.Default.Equals(_idOf(s), current)));
    }

    public IReadOnlyList<TStyle> Styles => _styles;

    public TId Current { get; private set; }

    public int Selected { get; set; }

    public TStyle SelectedStyle => _styles[Selected];

    public bool IsCurrent(TStyle style) => EqualityComparer<TId>.Default.Equals(_idOf(style), Current);

    /// <summary>The name shown in the list: "(current)" marks the current style.</summary>
    public string ListName(TStyle style) => IsCurrent(style) ? $"{_nameOf(style)} (current)" : _nameOf(style);

    /// <summary>Adds a copy of the selected style under a free name such as "Standard copy 2", and selects it.</summary>
    public TStyle AddCopyOfSelected()
    {
        var baseName = _nameOf(SelectedStyle) + " copy";
        var name = baseName;
        for (var n = 2; _styles.Any(s => string.Equals(_nameOf(s), name, StringComparison.OrdinalIgnoreCase)); n++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{baseName} {n}");
        }

        var copy = _copyAs(SelectedStyle, name);
        _styles.Add(copy);
        Selected = _styles.Count - 1;
        return copy;
    }

    public void MakeSelectedCurrent() => Current = _idOf(SelectedStyle);

    /// <summary>Applies typed text to a field of the selected style. Returns an error message, or null when accepted.</summary>
    public string? Set(StyleField<TStyle> field, string text)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.IsReadOnly?.Invoke(SelectedStyle) == true)
        {
            return $"{field.Label} cannot be changed for this style.";
        }

        var (style, error) = field.Set(SelectedStyle, text ?? string.Empty);
        if (style is null)
        {
            return error ?? $"{field.Label}: the value is not valid.";
        }

        _styles[Selected] = style;
        return null;
    }
}

/// <summary>The fields and samples of the dimension, text and leader style dialogs (D-061).</summary>
public static class StyleDialogFields
{
    public static IReadOnlyList<StyleField<DimStyle>> Dimension(LengthFormatter f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return
        [
            NameField<DimStyle>(d => d.Name, (d, n) => d with { Name = n }, d => d.Id == DimStyleId.Standard),
            Length<DimStyle>("Text height", f, d => d.TextHeight, (d, v) => d with { TextHeight = v }, positive: true),
            Length<DimStyle>("Arrow size", f, d => d.ArrowSize, (d, v) => d with { ArrowSize = v }, positive: true),
            Choice<DimStyle, ArrowKind>("Arrow kind", d => d.Arrow, (d, v) => d with { Arrow = v }),
            Length<DimStyle>("Extension line offset", f, d => d.ExtensionOffset, (d, v) => d with { ExtensionOffset = v }, positive: false,
                help: "Gap between the measured point and the start of each extension line."),
            Length<DimStyle>("Extension beyond dimension line", f, d => d.ExtensionExtend, (d, v) => d with { ExtensionExtend = v }, positive: false),
            Length<DimStyle>("Text gap", f, d => d.TextGap, (d, v) => d with { TextGap = v }, positive: false,
                help: "Gap between the dimension line and its text."),
            Whole<DimStyle>("Decimal places", 0, DimStyle.MaxPrecision, d => d.Precision, (d, v) => d with { Precision = v }),
            Number<DimStyle>("Overall scale", d => d.Scale, (d, v) => d with { Scale = v },
                help: "Multiplies text, arrows and gaps; use the scale you will print at, for example 50 for 1:50."),
            Check<DimStyle>("Annotative (sizes are on paper)", d => d.Annotative, (d, v) => d with { Annotative = v },
                help: "Sizes become paper sizes, drawn at the drawing's annotation scale."),
        ];
    }

    public static IReadOnlyList<StyleField<TextStyle>> Text(LengthFormatter f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return
        [
            NameField<TextStyle>(t => t.Name, (t, n) => t with { Name = n }, t => t.Id == TextStyleId.Standard),
            Length<TextStyle>("Height", f, t => t.Height, (t, v) => t with { Height = v }, positive: false,
                help: "0 asks for the height each time text is placed."),
            Number<TextStyle>("Width factor", t => t.WidthFactor, (t, v) => t with { WidthFactor = v },
                help: "1 is normal; below 1 is narrower, above 1 wider (0.01 to 100)."),
            new StyleField<TextStyle>("Slant angle (degrees)", StyleFieldKind.Text,
                t => Angles.RadiansToDegrees(t.ObliqueAngle).ToString("0.##", CultureInfo.InvariantCulture),
                (t, text) =>
                {
                    var r = InputParser.ParseNumber(text);
                    return !r.Success ? (null, r.Error)
                        : Math.Abs(r.Value) > TextStyle.MaxObliqueDegrees ? (null, "Slant angle must be between -85 and 85 degrees.")
                        : (t with { ObliqueAngle = Angles.DegreesToRadians(r.Value) }, null);
                },
                Help: "Positive leans right; -85 to 85."),
            Check<TextStyle>("Annotative (height is on paper)", t => t.Annotative, (t, v) => t with { Annotative = v }),
        ];
    }

    public static IReadOnlyList<StyleField<LeaderStyle>> Leader(LengthFormatter f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return
        [
            NameField<LeaderStyle>(l => l.Name, (l, n) => l with { Name = n }, l => l.Id == LeaderStyleId.Standard),
            Choice<LeaderStyle, LeaderArrow>("Arrow kind", l => l.Arrow, (l, v) => l with { Arrow = v }),
            Length<LeaderStyle>("Arrow size", f, l => l.ArrowSize, (l, v) => l with { ArrowSize = v }, positive: true),
            Length<LeaderStyle>("Text height", f, l => l.TextHeight, (l, v) => l with { TextHeight = v }, positive: true),
            Length<LeaderStyle>("Landing length", f, l => l.LandingLength, (l, v) => l with { LandingLength = v }, positive: false,
                help: "The short horizontal line before the note; 0 draws none."),
            Length<LeaderStyle>("Text gap", f, l => l.TextGap, (l, v) => l with { TextGap = v }, positive: false),
            Check<LeaderStyle>("Annotative (sizes are on paper)", l => l.Annotative, (l, v) => l with { Annotative = v }),
        ];
    }

    /// <summary>A one-line sample of what a dimension in this style shows, for the dialog.</summary>
    public static string DimensionSample(DimStyle style, LengthUnit units)
    {
        ArgumentNullException.ThrowIfNull(style);
        return $"A dimension of 1234.5678 reads {style.FormatLength(1234.5678, units)}; text is drawn {(style.TextHeight * style.Scale).ToString("0.###", CultureInfo.InvariantCulture)} high{(style.Annotative ? " × the annotation scale" : string.Empty)}.";
    }

    /// <summary>
    /// A length for editing: decimal drawings show up to six decimals whatever the display precision (2.50 → 2.5,
    /// 0.625 stays 0.625), so a value is never shown rounded; feet and inches use fractions down to 1/256.
    /// </summary>
    public static string Exact(LengthFormatter f, double value)
    {
        ArgumentNullException.ThrowIfNull(f);
        return f.Style == LengthDisplayStyle.Architectural
            ? (f with { FractionDenominator = 256 }).Format(value)
            : value.ToString("0.######", CultureInfo.InvariantCulture);
    }

    private static StyleField<TStyle> NameField<TStyle>(Func<TStyle, string> get, Func<TStyle, string, TStyle> set, Func<TStyle, bool> isStandard)
        where TStyle : class =>
        new("Name", StyleFieldKind.Text, get,
            (s, text) => text.Trim().Length == 0 ? (null, "Type a name.") : (set(s, text.Trim()), null),
            Help: "The Standard style keeps its name.",
            IsReadOnly: isStandard);

    private static StyleField<TStyle> Length<TStyle>(string label, LengthFormatter f, Func<TStyle, double> get, Func<TStyle, double, TStyle> set, bool positive, string? help = null)
        where TStyle : class =>
        new(label, StyleFieldKind.Text, s => Exact(f, get(s)),
            (s, text) =>
            {
                var r = InputParser.ParseLength(text, f.Units);
                return !r.Success ? (null, $"{label}: {r.Error}")
                    : positive && !(r.Value > 0) ? (null, $"{label} must be greater than zero.")
                    : !(r.Value >= 0) ? (null, $"{label} must be zero or more.")
                    : (set(s, r.Value), null);
            },
            Help: help);

    private static StyleField<TStyle> Number<TStyle>(string label, Func<TStyle, double> get, Func<TStyle, double, TStyle> set, string? help = null)
        where TStyle : class =>
        new(label, StyleFieldKind.Text, s => get(s).ToString("0.####", CultureInfo.InvariantCulture),
            (s, text) =>
            {
                var r = InputParser.ParseNumber(text);
                return !r.Success ? (null, $"{label}: {r.Error}")
                    : !(r.Value > 0) ? (null, $"{label} must be greater than zero.")
                    : (set(s, r.Value), null);
            },
            Help: help);

    private static StyleField<TStyle> Whole<TStyle>(string label, int min, int max, Func<TStyle, int> get, Func<TStyle, int, TStyle> set)
        where TStyle : class =>
        new(label, StyleFieldKind.Text, s => get(s).ToString(CultureInfo.InvariantCulture),
            (s, text) =>
            {
                var r = InputParser.ParseNumber(text);
                return !r.Success || r.Value != Math.Floor(r.Value) || r.Value < min || r.Value > max
                    ? (null, string.Create(CultureInfo.InvariantCulture, $"{label} must be a whole number from {min} to {max}."))
                    : (set(s, (int)r.Value), null);
            },
            Help: string.Create(CultureInfo.InvariantCulture, $"{min} to {max}."));

    private static StyleField<TStyle> Choice<TStyle, TEnum>(string label, Func<TStyle, TEnum> get, Func<TStyle, TEnum, TStyle> set)
        where TStyle : class
        where TEnum : struct, Enum =>
        new(label, StyleFieldKind.Choice, s => get(s).ToString(),
            (s, text) => Enum.TryParse<TEnum>(text, ignoreCase: true, out var v) && Enum.IsDefined(v) ? (set(s, v), null) : (null, $"{label}: choose one of the listed kinds."),
            Choices: Enum.GetNames<TEnum>());

    private static StyleField<TStyle> Check<TStyle>(string label, Func<TStyle, bool> get, Func<TStyle, bool, TStyle> set, string? help = null)
        where TStyle : class =>
        new(label, StyleFieldKind.Check, s => get(s) ? "true" : "false",
            (s, text) => bool.TryParse(text, out var v) ? (set(s, v), null) : (null, $"{label}: expected true or false."),
            Help: help);
}
