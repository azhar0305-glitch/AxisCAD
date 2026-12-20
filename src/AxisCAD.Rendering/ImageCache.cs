using System.Runtime.InteropServices;
using AxisCAD.Plotting;
using SkiaSharp;

namespace AxisCAD.Rendering;

/// <summary>How an attached image file was found (D-051).</summary>
public enum ImageStatus
{
    Loaded,
    NotFound,
    Unreadable,
}

/// <summary>
/// Loads attached image files for the canvas and for plots (D-051). A stored path is looked up as given, then
/// relative to <see cref="BaseDirectory"/> (the drawing's folder), then as a bare file name in that folder. Pictures
/// are decoded once and kept until <see cref="Invalidate"/>; screen copies are reduced to at most
/// <see cref="MaxScreenSide"/> pixels on a side, plot copies to <see cref="MaxPlotSide"/>. Failures are remembered so
/// a missing file is not searched for on every frame. Thread-safe.
/// </summary>
public sealed class ImageCache : IDisposable
{
    public const int MaxScreenSide = 4096;

    public const int MaxPlotSide = 8192;

    /// <summary>Files larger than this are not decoded.</summary>
    public const long MaxFileBytes = 256L * 1024 * 1024;

    private readonly object _gate = new();
    private readonly Dictionary<string, (SKImage? Image, ImageStatus Status)> _screen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PlotRaster?> _plot = new(StringComparer.OrdinalIgnoreCase);
    private string? _baseDirectory;

    /// <summary>The folder relative paths are resolved against (the drawing's folder), or null for an unsaved drawing.</summary>
    public string? BaseDirectory
    {
        get
        {
            lock (_gate)
            {
                return _baseDirectory;
            }
        }

        set
        {
            lock (_gate)
            {
                if (!string.Equals(_baseDirectory, value, StringComparison.OrdinalIgnoreCase))
                {
                    _baseDirectory = value;
                    ClearLocked();
                }
            }
        }
    }

    /// <summary>The file a stored path refers to, or null when it cannot be found.</summary>
    public string? Resolve(string storedPath)
    {
        ArgumentNullException.ThrowIfNull(storedPath);
        return ResolvePath(storedPath, BaseDirectory);
    }

    /// <summary>Resolves <paramref name="storedPath"/>: as given (absolute), relative to <paramref name="baseDirectory"/>, or by file name there.</summary>
    public static string? ResolvePath(string storedPath, string? baseDirectory)
    {
        ArgumentNullException.ThrowIfNull(storedPath);
        try
        {
            var path = storedPath.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathFullyQualified(path) && File.Exists(path))
            {
                return path;
            }

            if (baseDirectory is null)
            {
                return null;
            }

            if (!Path.IsPathFullyQualified(path))
            {
                var relative = Path.GetFullPath(Path.Combine(baseDirectory, path));
                if (File.Exists(relative))
                {
                    return relative;
                }
            }

            var byName = Path.Combine(baseDirectory, Path.GetFileName(path));
            return File.Exists(byName) ? byName : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The screen copy of an image, or null with the reason in <paramref name="status"/>.</summary>
    public SKImage? Get(string storedPath, out ImageStatus status)
    {
        ArgumentNullException.ThrowIfNull(storedPath);
        lock (_gate)
        {
            if (!_screen.TryGetValue(storedPath, out var entry))
            {
                var file = ResolvePath(storedPath, _baseDirectory);
                if (file is null)
                {
                    entry = (null, ImageStatus.NotFound);
                }
                else
                {
                    using var bitmap = Decode(file, MaxScreenSide);
                    var image = bitmap is null ? null : SKImage.FromBitmap(bitmap);
                    entry = (image, image is null ? ImageStatus.Unreadable : ImageStatus.Loaded);
                }

                _screen[storedPath] = entry;
            }

            status = entry.Status;
            return entry.Image;
        }
    }

    /// <summary>The status of an image without keeping a decoded copy longer than <see cref="Get"/> would.</summary>
    public ImageStatus StatusOf(string storedPath)
    {
        Get(storedPath, out var status);
        return status;
    }

    /// <summary>Pixels for plotting (null when the file is missing or unreadable).</summary>
    public PlotRaster? Raster(string storedPath)
    {
        ArgumentNullException.ThrowIfNull(storedPath);
        lock (_gate)
        {
            if (!_plot.TryGetValue(storedPath, out var raster))
            {
                var file = ResolvePath(storedPath, _baseDirectory);
                using var bitmap = file is null ? null : Decode(file, MaxPlotSide);
                raster = bitmap is null ? null : ToRaster(bitmap);
                _plot[storedPath] = raster;
            }

            return raster;
        }
    }

    /// <summary>Forgets <paramref name="storedPath"/> (or everything) so the file is read again.</summary>
    public void Invalidate(string? storedPath = null)
    {
        lock (_gate)
        {
            if (storedPath is null)
            {
                ClearLocked();
                return;
            }

            if (_screen.Remove(storedPath, out var entry))
            {
                entry.Image?.Dispose();
            }

            _plot.Remove(storedPath);
        }
    }

    /// <summary>The pixel size of an image file, read from its header; null when it is not a readable picture.</summary>
    public static (int Width, int Height)? ProbeSize(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            using var codec = SKCodec.Create(file);
            return codec is null ? null : (codec.Info.Width, codec.Info.Height);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The matrix that maps image pixels (x right, y down, <paramref name="width"/> × <paramref name="height"/>) onto the
    /// parallelogram with the given top-left, top-right and bottom-left corners.
    /// </summary>
    public static SKMatrix PixelMatrix(SKPoint topLeft, SKPoint topRight, SKPoint bottomLeft, int width, int height) => new()
    {
        ScaleX = (topRight.X - topLeft.X) / width,
        SkewX = (bottomLeft.X - topLeft.X) / height,
        TransX = topLeft.X,
        SkewY = (topRight.Y - topLeft.Y) / width,
        ScaleY = (bottomLeft.Y - topLeft.Y) / height,
        TransY = topLeft.Y,
        Persp2 = 1,
    };

    /// <summary>A Skia image of plot pixels (the caller disposes it).</summary>
    public static SKImage? ToSkImage(PlotRaster raster)
    {
        ArgumentNullException.ThrowIfNull(raster);
        var info = new SKImageInfo(raster.Width, raster.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var data = SKData.CreateCopy(raster.Rgba.Span);
        return SKImage.FromPixels(info, data, info.RowBytes);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            ClearLocked();
        }
    }

    private void ClearLocked()
    {
        foreach (var (image, _) in _screen.Values)
        {
            image?.Dispose();
        }

        _screen.Clear();
        _plot.Clear();
    }

    private static SKBitmap? Decode(string file, int maxSide)
    {
        try
        {
            if (new FileInfo(file).Length > MaxFileBytes)
            {
                return null;
            }

            var bitmap = SKBitmap.Decode(file);
            if (bitmap is null || Math.Max(bitmap.Width, bitmap.Height) <= maxSide)
            {
                return bitmap;
            }

            var k = (double)maxSide / Math.Max(bitmap.Width, bitmap.Height);
            var info = new SKImageInfo(Math.Max(1, (int)(bitmap.Width * k)), Math.Max(1, (int)(bitmap.Height * k)), bitmap.ColorType, bitmap.AlphaType);
            var smaller = bitmap.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            bitmap.Dispose();
            return smaller;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static PlotRaster? ToRaster(SKBitmap bitmap)
    {
        // ReadPixels converts to RGBA with straight (unpremultiplied) alpha.
        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bytes = new byte[info.BytesSize];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            using var pixmap = bitmap.PeekPixels();
            return pixmap is not null && pixmap.ReadPixels(info, handle.AddrOfPinnedObject(), info.RowBytes)
                ? new PlotRaster(info.Width, info.Height, bytes)
                : null;
        }
        finally
        {
            handle.Free();
        }
    }
}
