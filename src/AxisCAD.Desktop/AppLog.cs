using System.Globalization;
using System.IO;
using System.Text;

namespace AxisCAD.Desktop;

/// <summary>
/// Local diagnostic log in %LOCALAPPDATA%\AxisCAD\logs (1 MB, one rotated copy). Never sent anywhere.
/// Records event names, exception types and messages only — no drawing content or file contents.
/// </summary>
internal static class AppLog
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();

    public static string Directory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AxisCAD", "logs");

    public static void Write(string eventName, Exception? ex = null)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                var path = Path.Combine(Directory, "axiscad.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Move(path, Path.Combine(Directory, "axiscad.1.log"), overwrite: true);
                }

                var line = new StringBuilder()
                    .Append(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))
                    .Append(' ').Append(eventName);
                if (ex is not null)
                {
                    line.Append(' ').Append(ex.GetType().FullName).Append(": ").Append(ex.Message.ReplaceLineEndings(" "));
                }

                File.AppendAllText(path, line.AppendLine().ToString(), Encoding.UTF8);
            }
        }
        catch (IOException)
        {
            // Logging must never take the application down.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }
    }
}
