using System.Collections.Immutable;
using System.Globalization;
using AxisCAD.Model;

namespace AxisCAD.Plotting;

/// <summary>How drawing colours become ink.</summary>
public enum PlotColorMode
{
    /// <summary>Colours as drawn; the foreground colour prints black.</summary>
    Color,

    /// <summary>Each colour becomes the grey of its luminance.</summary>
    Grayscale,

    /// <summary>Everything prints black.</summary>
    Monochrome,
}

/// <summary>An output colour (8-bit sRGB).</summary>
public readonly record struct PlotColor(byte R, byte G, byte B)
{
    public static PlotColor Black { get; } = new(0, 0, 0);
    public static PlotColor White { get; } = new(255, 255, 255);

    /// <summary>Relative luminance with the sRGB/Rec. 709 weights, as a grey level 0–255.</summary>
    public byte Luminance => (byte)Math.Round((0.2126 * R) + (0.7152 * G) + (0.0722 * B), MidpointRounding.AwayFromZero);

    public string ToHex() => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");

    public static bool TryParseHex(string? text, out PlotColor color)
    {
        color = default;
        if (!CadColor.TryParseHex(text, out var c))
        {
            return false;
        }

        color = new PlotColor(c.R, c.G, c.B);
        return true;
    }

    public override string ToString() => ToHex();
}

/// <summary>
/// One pen-table row: objects whose resolved colour is <see cref="Source"/> ("#RRGGBB", or "foreground" for the
/// default drawing colour) print with <see cref="Output"/> and/or <see cref="WeightMm"/> instead.
/// </summary>
public sealed record PenOverride(string Source, PlotColor? Output, double? WeightMm)
{
    public const string ForegroundKey = "foreground";

    public string? Validate()
    {
        if (Source != ForegroundKey && !CadColor.TryParseHex(Source, out _))
        {
            return $"'{Source}' is not a colour (#RRGGBB) or 'foreground'.";
        }

        if (WeightMm is { } w && (!double.IsFinite(w) || w < 0 || w > PlotProfile.MaxLineweightMm))
        {
            return $"A pen weight must be between 0 and {PlotProfile.MaxLineweightMm:0} mm.";
        }

        return Output is null && WeightMm is null ? $"The row for {Source} changes nothing." : null;
    }
}

/// <summary>
/// A plot style profile (PRT-03), stored as its own JSON format (<see cref="PlotProfileStore"/>). It is an
/// original pen-table workflow; it does not read or write other applications' plot style files.
/// Lineweights are physical millimetres on paper, independent of the plot scale. A weight of 0 is a hairline:
/// the thinnest line the output device draws.
/// </summary>
public sealed record PlotProfile(string Name, PlotColorMode Mode)
{
    public const double MaxLineweightMm = 10;
    public const double StandardLineweightMm = 0.25;
    public const int MaxPens = 256;

    /// <summary>When false, every line prints at <see cref="DefaultLineweightMm"/> regardless of layer lineweights.</summary>
    public bool PrintLineweights { get; init; } = true;

    /// <summary>Weight of lines whose layer sets none (and of all lines when lineweights are off).</summary>
    public double DefaultLineweightMm { get; init; } = StandardLineweightMm;

    public ImmutableArray<PenOverride> Pens { get; init; } = [];

    /// <summary>Built-in profiles cannot be edited or deleted.</summary>
    public bool IsBuiltIn { get; init; }

    public static PlotProfile ColorProfile { get; } = new("Color", PlotColorMode.Color) { IsBuiltIn = true };
    public static PlotProfile GrayscaleProfile { get; } = new("Grayscale", PlotColorMode.Grayscale) { IsBuiltIn = true };
    public static PlotProfile MonochromeProfile { get; } = new("Monochrome", PlotColorMode.Monochrome) { IsBuiltIn = true };

    public static ImmutableArray<PlotProfile> BuiltIn { get; } = [ColorProfile, GrayscaleProfile, MonochromeProfile];

    public static string? ValidateName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "A profile name cannot be empty."
        : name.Length > 64 ? "A profile name cannot be longer than 64 characters."
        : name != name.Trim() ? "A profile name cannot start or end with spaces."
        : name.Any(c => char.IsControl(c) || Path.GetInvalidFileNameChars().Contains(c)) ? "A profile name cannot contain characters that are not allowed in file names."
        : null;

    public string? Validate()
    {
        if (ValidateName(Name) is { } nameError)
        {
            return nameError;
        }

        if (!Enum.IsDefined(Mode))
        {
            return "Unknown colour mode.";
        }

        if (!double.IsFinite(DefaultLineweightMm) || DefaultLineweightMm < 0 || DefaultLineweightMm > MaxLineweightMm)
        {
            return $"The default lineweight must be between 0 and {MaxLineweightMm:0} mm.";
        }

        if (Pens.Length > MaxPens)
        {
            return $"A profile can have at most {MaxPens} pen rows.";
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pen in Pens)
        {
            if (pen.Validate() is { } penError)
            {
                return penError;
            }

            if (!seen.Add(pen.Source))
            {
                return $"The pen table lists {pen.Source} twice.";
            }
        }

        return null;
    }

    /// <summary>
    /// Ink and weight for an object. <paramref name="color"/> is already resolved through ByLayer/ByBlock to an
    /// explicit or foreground colour; <paramref name="layerWeightMm"/> is the layer's lineweight (null = default).
    /// The pen table applies first, then the colour mode.
    /// </summary>
    public (PlotColor Color, double WeightMm) Resolve(CadColor color, double? layerWeightMm)
    {
        var source = color.Kind == CadColorKind.Rgb ? color.ToHex() : PenOverride.ForegroundKey;
        var ink = color.Kind == CadColorKind.Rgb ? new PlotColor(color.R, color.G, color.B) : PlotColor.Black;
        var weight = PrintLineweights ? layerWeightMm ?? DefaultLineweightMm : DefaultLineweightMm;
        foreach (var pen in Pens)
        {
            if (string.Equals(pen.Source, source, StringComparison.OrdinalIgnoreCase))
            {
                ink = pen.Output ?? ink;
                weight = pen.WeightMm ?? weight;
                break;
            }
        }

        ink = Mode switch
        {
            PlotColorMode.Grayscale => new PlotColor(ink.Luminance, ink.Luminance, ink.Luminance),
            PlotColorMode.Monochrome => PlotColor.Black,
            _ => ink,
        };
        return (ink, weight);
    }

    public bool Equals(PlotProfile? other) =>
        other is not null && Name == other.Name && Mode == other.Mode && PrintLineweights == other.PrintLineweights
        && DefaultLineweightMm.Equals(other.DefaultLineweightMm) && IsBuiltIn == other.IsBuiltIn && Pens.SequenceEqual(other.Pens);

    public override int GetHashCode() => HashCode.Combine(Name, Mode, PrintLineweights, DefaultLineweightMm, Pens.Length);
}
