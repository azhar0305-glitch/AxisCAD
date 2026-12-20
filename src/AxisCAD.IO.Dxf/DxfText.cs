using System.Globalization;
using System.Text;

namespace AxisCAD.IO.Dxf;

/// <summary>
/// Decoding and encoding of DXF text content: %% special characters (TEXT and MTEXT) and MTEXT inline
/// formatting. Formatting AxisCAD cannot show (fonts, colours, stacking, underline…) is removed and reported.
/// </summary>
internal static class DxfText
{
    /// <summary>Replaces \U+XXXX escapes (how DXF writers store characters outside the file's code page).</summary>
    public static string DecodeUnicode(string text)
    {
        if (!text.Contains("\\U+", StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 7 <= text.Length
                && (text[i + 1] == 'U' || text[i + 1] == 'u') && text[i + 2] == '+'
                && int.TryParse(text.AsSpan(i + 3, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            {
                sb.Append((char)code);
                i += 6;
            }
            else
            {
                sb.Append(text[i]);
            }
        }

        return sb.ToString();
    }

    /// <summary>Replaces %%d, %%p, %%c, %%% and %%nnn; %%u/%%o (underline/overline toggles) are dropped.</summary>
    public static string DecodeSpecial(string text, out bool dropped)
    {
        dropped = false;
        text = DecodeUnicode(text);
        if (!text.Contains("%%", StringComparison.Ordinal))
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '%' || i + 2 >= text.Length || text[i + 1] != '%')
            {
                sb.Append(text[i]);
                continue;
            }

            var c = char.ToLowerInvariant(text[i + 2]);
            switch (c)
            {
                case 'd':
                    sb.Append('°');
                    i += 2;
                    break;
                case 'p':
                    sb.Append('±');
                    i += 2;
                    break;
                case 'c':
                    sb.Append('⌀');
                    i += 2;
                    break;
                case '%':
                    sb.Append('%');
                    i += 2;
                    break;
                case 'u':
                case 'o':
                    dropped = true;
                    i += 2;
                    break;
                default:
                    var n = 0;
                    while (n < 3 && i + 2 + n < text.Length && char.IsAsciiDigit(text[i + 2 + n]))
                    {
                        n++;
                    }

                    if (n == 3 && int.TryParse(text.AsSpan(i + 2, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var code) && code > 31)
                    {
                        sb.Append((char)code);
                        i += 4;
                    }
                    else
                    {
                        sb.Append('%');
                    }

                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// MTEXT content to plain text with '\n' line breaks. Sets <paramref name="formattingRemoved"/> when inline
    /// formatting (font, height, colour, stacking, underline…) was dropped.
    /// </summary>
    public static string DecodeMText(string value, out bool formattingRemoved)
    {
        formattingRemoved = false;
        value = DecodeUnicode(value);
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch == '{' || ch == '}')
            {
                continue; // grouping only
            }

            if (ch == '^' && i + 1 < value.Length && value[i + 1] is 'J' or 'I')
            {
                sb.Append(value[i + 1] == 'J' ? '\n' : ' ');
                i++;
                continue;
            }

            if (ch != '\\' || i + 1 >= value.Length)
            {
                sb.Append(ch);
                continue;
            }

            var code = value[i + 1];
            i++;
            switch (code)
            {
                case 'P':
                    sb.Append('\n');
                    break;
                case '~':
                    sb.Append(' ');
                    break;
                case '\\':
                case '{':
                case '}':
                    sb.Append(code);
                    break;
                case 'L':
                case 'l':
                case 'O':
                case 'o':
                case 'K':
                case 'k':
                    formattingRemoved = true; // underline, overline, strike-through toggles
                    break;
                case 'S':
                    // Stacked text "\Snum^den;" (also / and #): shown inline as num/den.
                    var end = value.IndexOf(';', i + 1);
                    if (end < 0)
                    {
                        end = value.Length;
                    }

                    var stacked = value[(i + 1)..end];
                    sb.Append(stacked.Replace('^', '/').Replace('#', '/'));
                    formattingRemoved = true;
                    i = end;
                    break;
                case 'f':
                case 'F':
                case 'H':
                case 'W':
                case 'Q':
                case 'T':
                case 'A':
                case 'C':
                case 'c':
                case 'p':
                    // Parameterised codes run to the next ';'.
                    var stop = value.IndexOf(';', i + 1);
                    i = stop < 0 ? value.Length : stop;
                    formattingRemoved = true;
                    break;
                default:
                    sb.Append('\\').Append(code);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>Plain text (lines separated by '\n') as MTEXT content: line breaks become \P and backslashes and braces are escaped.</summary>
    public static string EncodeMText(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '\n':
                    sb.Append("\\P");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '{':
                    sb.Append("\\{");
                    break;
                case '}':
                    sb.Append("\\}");
                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>Single-line TEXT content: a literal "%%" is escaped so readers do not take it for a code.</summary>
    public static string EncodeText(string text) => text.Replace("%%", "%%%%%%", StringComparison.Ordinal);
}
