using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;

namespace AxisCAD.Desktop;

/// <summary>
/// AxisCAD objects on the Windows clipboard (D-063), so they can be pasted into another drawing or another AxisCAD
/// window. The data is an AxisCAD-only format: a first line "AxisCAD.Objects 1 baseX baseY" (invariant culture)
/// followed by the objects as an .axcad document, read back with the same checks as opening a file.
/// </summary>
internal sealed class WindowsObjectClipboard : IObjectClipboard
{
    public const string Format = "AxisCAD.Objects.1";
    private const string Header = "AxisCAD.Objects 1";

    public string? Put(ClipboardContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            var drawing = NativeFormat.Serialize(Guid.NewGuid(), content.Objects);
            var head = string.Create(CultureInfo.InvariantCulture, $"{Header} {content.BasePoint.X:R} {content.BasePoint.Y:R}\n");
            var data = new DataObject();
            data.SetData(Format, head + Encoding.UTF8.GetString(drawing));
            Clipboard.SetDataObject(data, copy: true);
            return null;
        }
        catch (ExternalException)
        {
            return "The clipboard is in use by another program; try again.";
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Write("clipboard-copy-failed", ex);
            return "The objects could not be copied: " + ex.Message;
        }
    }

    public ClipboardContent? Get(out string? problem)
    {
        problem = null;
        string? text;
        try
        {
            text = Clipboard.ContainsData(Format) ? Clipboard.GetData(Format) as string : null;
        }
        catch (ExternalException)
        {
            problem = "The clipboard is in use by another program; try again.";
            return null;
        }

        if (text is null)
        {
            problem = "The clipboard has no AxisCAD objects. Select objects and press Ctrl+C first.";
            return null;
        }

        var newline = text.IndexOf('\n', StringComparison.Ordinal);
        var parts = newline < 0 ? [] : text[..newline].Split(' ');
        if (parts.Length != 4 || parts[0] + " " + parts[1] != Header
            || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            || !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            || !double.IsFinite(x) || !double.IsFinite(y))
        {
            problem = "The clipboard's AxisCAD objects are damaged and cannot be pasted.";
            return null;
        }

        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text[(newline + 1)..]));
            return new ClipboardContent(NativeFormat.Read(stream).State, new Point2(x, y));
        }
        catch (NativeFormatException ex)
        {
            problem = "The clipboard's AxisCAD objects cannot be pasted: " + ex.Message;
            return null;
        }
    }
}
