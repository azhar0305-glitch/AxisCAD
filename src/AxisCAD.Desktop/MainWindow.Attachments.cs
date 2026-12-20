using System.IO;
using AxisCAD.Commands;
using AxisCAD.Commands.Blocks;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using AxisCAD.Rendering;
using Microsoft.Win32;

namespace AxisCAD.Desktop;

/// <summary>Attached images and drawings (D-051, D-052): file pickers, loading references, and the image cache.</summary>
public partial class MainWindow : IAttachmentHost
{
    /// <summary>Attached drawings nest at most this deep (a reference inside a reference inside …).</summary>
    private const int MaxReferenceDepth = 8;

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff"];

    private readonly ImageCache _images = new();

    private void RegisterAttachmentCommands()
    {
        _registry.Register(new CommandDescriptor("IMAGEATTACH", ["IAT"], "Attach a picture file (PNG, JPEG, BMP, GIF, WebP)", () => new UiActionCommand("IMAGEATTACH", AttachImage), Repeatable: false));
        _registry.Register(new CommandDescriptor("XATTACH", ["XA"], "Attach another drawing as an external reference", () => new UiActionCommand("XATTACH", AttachDrawing), Repeatable: false));
    }

    /// <summary>The folder relative attachment paths start at: the drawing's own (a block editor uses its parent's).</summary>
    private static string? DrawingFolder(DocumentSession? session)
    {
        var owner = session?.EditingBlock?.Parent ?? session;
        var file = owner?.FilePath ?? owner?.SourcePath;
        return file is null ? null : Path.GetDirectoryName(Path.GetFullPath(file));
    }

    /// <summary>The path stored for an attached file: relative when it is in the drawing's folder or below, else absolute.</summary>
    private static string StoredPath(string file, string? folder)
    {
        var full = Path.GetFullPath(file);
        if (folder is null)
        {
            return full;
        }

        var relative = Path.GetRelativePath(folder, full);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? full : relative;
    }

    // ---------------------------------------------------------------- IAttachmentHost

    public (DrawingState? State, string? Problem) ReadDrawing(string storedPath) =>
        ReadReference(storedPath, DrawingFolder(_active), []);

    public string? ImageProblem(string storedPath)
    {
        _images.BaseDirectory = DrawingFolder(_active);
        return _images.StatusOf(storedPath) switch
        {
            ImageStatus.Loaded => null,
            ImageStatus.NotFound => "not found",
            _ => "not a readable picture",
        };
    }

    public void ReloadImages()
    {
        _images.Invalidate();
        Canvas.InvalidateVisual();
    }

    /// <summary>Loads the drawing's external references (each from its file, relative to <paramref name="folder"/>).</summary>
    private DrawingState LoadReferences(DrawingState state, string? folder)
    {
        if (!state.Blocks.Any(b => b.IsExternal))
        {
            return state;
        }

        var loaded = ExternalReferences.Load(state, stored => ReadReference(stored, folder, []));
        foreach (var block in ExternalReferences.All(loaded).Where(b => b.ExternalProblem is not null))
        {
            AppendHistory($"External reference {block.Name} not loaded: {block.ExternalProblem}");
        }

        return loaded;
    }

    /// <summary>Reads an attached drawing and its own references; a reference that leads back to a drawing being read is refused.</summary>
    private static (DrawingState? State, string? Problem) ReadReference(string storedPath, string? folder, IReadOnlyList<string> reading)
    {
        var file = ImageCache.ResolvePath(storedPath, folder);
        if (file is null)
        {
            return (null, $"{storedPath} was not found.");
        }

        if (reading.Contains(file, StringComparer.OrdinalIgnoreCase) || reading.Count >= MaxReferenceDepth)
        {
            return (null, $"{Path.GetFileName(file)} refers back to itself (directly or through other references).");
        }

        try
        {
            var state = string.Equals(Path.GetExtension(file), ".dxf", StringComparison.OrdinalIgnoreCase)
                ? DxfImporter.Import(file).State
                : NativeFormat.Load(file).State;
            var inner = Path.GetDirectoryName(file);
            return (ExternalReferences.Load(state, s => ReadReference(s, inner, [.. reading, file])), null);
        }
        catch (Exception ex) when (ex is NativeFormatException or DxfImportException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write("reference-read-failed", ex);
            return (null, $"{Path.GetFileName(file)} could not be read: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- commands

    /// <summary>IMAGEATTACH: choose a picture, then place it with its lower-left corner and width.</summary>
    private void AttachImage()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff)|" + string.Join(';', ImageExtensions.Select(e => "*" + e)),
            CheckFileExists = true,
            Title = "Attach image",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (ImageCache.ProbeSize(dialog.FileName) is not { } size)
        {
            SetStatus($"{Path.GetFileName(dialog.FileName)} is not a picture AxisCAD can read.", error: true);
            return;
        }

        var stored = StoredPath(dialog.FileName, DrawingFolder(_active));
        _images.Invalidate(stored);
        _engine.Run(new ImageAttachCommand(stored, size.Width, size.Height));
        Canvas.Focus();
    }

    /// <summary>XATTACH: choose a drawing (.axcad or .dxf); it is placed like INSERT and stays linked to its file.</summary>
    private void AttachDrawing()
    {
        if (_active?.EditingBlock is not null)
        {
            SetStatus("Drawings cannot be attached inside the block editor.", error: true);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Filter = "Drawings (*.axcad;*.dxf)|*.axcad;*.dxf",
            CheckFileExists = true,
            Title = "Attach drawing",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (_active?.FilePath is { } own && string.Equals(Path.GetFullPath(own), Path.GetFullPath(dialog.FileName), StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("A drawing cannot be attached to itself.", error: true);
            return;
        }

        var stored = StoredPath(dialog.FileName, DrawingFolder(_active));
        var (state, problem) = ReadDrawing(stored);
        if (state is null)
        {
            SetStatus(problem ?? "The drawing could not be read.", error: true);
            return;
        }

        var name = Path.GetFileNameWithoutExtension(dialog.FileName);
        _engine.Run(new InsertCommand(new IncomingBlock(name, state, redefineExisting: true) { ExternalPath = stored }));
        Canvas.Focus();
    }
}
