using System.Globalization;
using System.Text;

namespace AxisCAD.IO.Dxf;

/// <summary>
/// The true colours of gradient hatches, read from the file text (D-050). A gradient colour is written twice, as an
/// index colour (group 63) and as a true colour (group 421); the DXF library keeps only the index colour, which is
/// often a placeholder, so the true colours are picked up here by the hatch's handle. ASCII DXF only: in a binary file
/// the index colours are used.
/// </summary>
internal static class DxfGradientColors
{
    /// <summary>For each gradient hatch with true colours, its handle and the colours as 0xRRGGBB in file order.</summary>
    public static IReadOnlyDictionary<ulong, IReadOnlyList<int>> Scan(byte[] bytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var result = new Dictionary<ulong, IReadOnlyList<int>>();
        if (bytes.Length > 22 && Encoding.ASCII.GetString(bytes, 0, 22).StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal))
        {
            return result;
        }

        using var reader = new StreamReader(new MemoryStream(bytes, writable: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var inHatch = false;
        var inGradient = false;
        ulong? handle = null;
        List<int>? colors = null;
        var pairs = 0;
        while (reader.ReadLine() is { } codeLine && reader.ReadLine() is { } value)
        {
            if (++pairs % 65536 == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!int.TryParse(codeLine.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
            {
                break; // not ASCII DXF after all: the library's colours are kept
            }

            switch (code)
            {
                case 0:
                    Keep();
                    inHatch = value.Trim() == "HATCH";
                    inGradient = false;
                    handle = null;
                    colors = null;
                    break;
                case 5 when inHatch && handle is null:
                    if (ulong.TryParse(value.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h))
                    {
                        handle = h;
                    }

                    break;
                case 450 when inHatch:
                    inGradient = value.Trim() != "0";
                    break;
                case 421 when inHatch && inGradient:
                    if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rgb))
                    {
                        (colors ??= []).Add(rgb & 0xFFFFFF);
                    }

                    break;
            }
        }

        Keep();
        return result;

        void Keep()
        {
            if (handle is { } id && colors is { Count: > 0 })
            {
                result[id] = colors;
            }
        }
    }
}
