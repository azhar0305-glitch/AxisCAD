using System.Globalization;

namespace AxisCAD.Model;

public enum CadColorKind
{
    /// <summary>Use the layer's colour.</summary>
    ByLayer = 0,

    /// <summary>Use the colour of the containing block insert (resolved once blocks exist).</summary>
    ByBlock = 1,

    /// <summary>Contrasting foreground: light on a dark canvas, dark on a light canvas or paper.</summary>
    Foreground = 2,

    /// <summary>Explicit 24-bit colour.</summary>
    Rgb = 3,
}

/// <summary>Entity or layer colour. Only <see cref="CadColorKind.Rgb"/> uses the R/G/B components.</summary>
public readonly record struct CadColor(CadColorKind Kind, byte R = 0, byte G = 0, byte B = 0)
{
    public static CadColor ByLayer { get; } = new(CadColorKind.ByLayer);
    public static CadColor ByBlock { get; } = new(CadColorKind.ByBlock);
    public static CadColor Foreground { get; } = new(CadColorKind.Foreground);

    public static CadColor FromRgb(byte r, byte g, byte b) => new(CadColorKind.Rgb, r, g, b);

    public string ToHex() => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");

    public static bool TryParseHex(string? text, out CadColor color)
    {
        color = default;
        if (text is null || text.Length != 7 || text[0] != '#'
            || !uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v))
        {
            return false;
        }

        color = FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public override string ToString() => Kind == CadColorKind.Rgb ? ToHex() : Kind.ToString();
}
