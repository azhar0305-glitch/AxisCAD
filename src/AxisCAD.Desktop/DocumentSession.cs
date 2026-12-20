using System.IO;
using AxisCAD.Commands;
using AxisCAD.Model;
using AxisCAD.Rendering;

namespace AxisCAD.Desktop;

/// <summary>
/// One open drawing tab (DOC-01, UI-04): its document and undo history, its own command engine (active command,
/// selection, command context), file path, viewport, view history and console text. Only the active session is
/// connected to the window; inactive sessions receive no input.
/// </summary>
internal sealed class DocumentSession
{
    public DocumentSession(CadDocument document, CommandEngine engine, string? filePath, int number)
    {
        Document = document;
        Engine = engine;
        FilePath = filePath;
        Number = number;
    }

    public CadDocument Document { get; }

    /// <summary>Set when this tab is the block editor for a block of another tab's drawing (D-047).</summary>
    public BlockEditing? EditingBlock { get; init; }

    public CommandEngine Engine { get; }

    public string? FilePath { get; set; }

    /// <summary>Sequence number used for the name of an unsaved drawing ("Drawing3").</summary>
    public int Number { get; }

    public ViewTransform View { get; set; } = ViewTransform.Default(1, 1);

    public Stack<ViewTransform> ViewHistory { get; } = new();

    public bool ViewInitialized { get; set; }

    /// <summary>The area an empty drawing first shows: the sheet chosen in NEW (D-062), or null for the default.</summary>
    public Geometry.Bounds2? HomeArea { get; set; }

    /// <summary>The space <see cref="View"/> shows (null = model space).</summary>
    public LayoutId? ViewSpace { get; set; }

    /// <summary>Last view of each other space (Guid.Empty = model space), restored when its tab is chosen again.</summary>
    public Dictionary<Guid, ViewTransform> SpaceViews { get; } = [];

    /// <summary>Model-space plot settings while the drawing is open (layouts keep theirs in the file).</summary>
    internal Plotting.ModelPlotOptions ModelPlot { get; set; } = Plotting.ModelPlotOptions.Default;

    /// <summary>Console history text while the tab is inactive.</summary>
    public string History { get; set; } = string.Empty;

    /// <summary>Name of a drawing that has no native file yet but came from somewhere (imported DXF, recovery).</summary>
    public string? UntitledName { get; set; }

    /// <summary>The DXF file this drawing was imported from; export never replaces it without an explicit warning.</summary>
    public string? SourcePath { get; set; }

    /// <summary>Document revision last written to the recovery store (null: none yet).</summary>
    public long? AutosavedRevision { get; set; }

    public string Name => FilePath is not null ? Path.GetFileNameWithoutExtension(FilePath) : UntitledName ?? $"Drawing{Number}";

    /// <summary>A new drawing nobody has touched: opening or creating another drawing may replace it.</summary>
    public bool IsPristine => FilePath is null && UntitledName is null && !Document.IsDirty && !Document.CanUndo && Document.State.Entities.IsEmpty;

    public bool IsSameFile(string path) =>
        FilePath is not null && string.Equals(Path.GetFullPath(FilePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A block editor tab's link to its drawing: the block being edited and the state the editor last matched in the
/// drawing (opened or last saved), against which added or changed layers and styles are found.
/// </summary>
internal sealed class BlockEditing(DocumentSession parent, BlockId block)
{
    public DocumentSession Parent { get; } = parent;

    public BlockId Block { get; } = block;

    public DrawingState? Baseline { get; set; }
}
