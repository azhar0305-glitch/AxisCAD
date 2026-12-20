using System.Collections.Immutable;
using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Blocks;

/// <summary>The outcome of writing a drawing file: the file name saved, an error, or neither when the person cancelled.</summary>
public sealed record DrawingFileResult(string? SavedAs, string? Error)
{
    public static DrawingFileResult Cancelled { get; } = new(null, null);
}

/// <summary>Asks where to save a new drawing and writes it (a Save dialog in the app, D-064).</summary>
public interface IDrawingFileWriter
{
    DrawingFileResult Write(DrawingState drawing, string suggestedName);
}

/// <summary>
/// WBLOCK (D-064): writes selected objects, or a block's contents, to a new drawing file. The base point becomes the
/// new drawing's origin, so the file inserts with INSERTFILE where it was picked. Only the layers, styles and blocks
/// the objects use go with them. Nothing in the open drawing changes, so there is no undo step.
/// </summary>
public sealed class WriteBlockCommand : CadCommand
{
    private enum Stage { Select, Name, BasePoint }

    private Stage _stage;
    private List<EntityId> _picked = [];

    public override string Name => "WBLOCK";

    public override Prompt Prompt => _stage switch
    {
        Stage.Name => new Prompt("Name of the block to write", PromptInput.Text, []),
        Stage.BasePoint => new Prompt("Base point (becomes the new drawing's origin), or Enter for 0,0", PromptInput.Point | PromptInput.Enter, []),
        _ => new Prompt("Select objects to write to a new drawing, Enter when done, or", PromptInput.Selection | PromptInput.Enter, [new PromptOption("B", "Block")]),
    };

    public override void Start()
    {
        if (Context.FileWriter is null)
        {
            Context.Error("Writing a drawing file is not available here.");
            Finish();
            return;
        }

        if (Context.Selection.Count > 0)
        {
            TakeSelection();
        }
    }

    public override void OnOption(string keyword)
    {
        if (_stage == Stage.Select && keyword == "B")
        {
            _stage = Stage.Name;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnEnter()
    {
        switch (_stage)
        {
            case Stage.Select when !TakeSelection():
                Context.Info("Nothing selected.");
                Finish();
                break;
            case Stage.BasePoint:
                WriteSelection(Point2.Origin);
                break;
            case Stage.Name:
                Context.Info("Nothing was written.");
                Finish();
                break;
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_stage == Stage.BasePoint)
        {
            WriteSelection(point);
            return;
        }

        base.OnPoint(point);
    }

    public override void OnText(string text)
    {
        if (_stage != Stage.Name)
        {
            base.OnText(text);
            return;
        }

        var name = text.Trim();
        var state = Context.State;
        var block = state.Blocks.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
        if (block is null)
        {
            Context.Error($"There is no block named '{name}'.");
            return;
        }

        if (block.IsExternal)
        {
            Context.Error($"'{block.Name}' is an external reference: its file already exists ({block.ExternalPath}).");
            return;
        }

        // The block's contents become the objects of a drawing of their own, the block's base point at the origin.
        var contents = state with
        {
            Entities = block.Entities.ToImmutableDictionary(e => e.Id),
            DrawOrder = [.. block.Entities.Select(e => e.Id)],
            Layouts = [],
            ActiveLayoutId = null,
            Constraints = [],
        };
        Write(ClipboardContent.Capture(contents, contents.DrawOrder, block.BasePoint, out _), block.Name);
    }

    private bool TakeSelection()
    {
        var state = Context.State;
        _picked = [.. Context.Selection.Items.Where(id => state.Entities.TryGetValue(id, out var e) && SelectionSet.IsSelectable(state, e))];
        if (_picked.Count == 0)
        {
            return false;
        }

        Context.Info(_picked.Count == 1 ? "1 object selected." : $"{_picked.Count} objects selected.");
        _stage = Stage.BasePoint;
        return true;
    }

    private void WriteSelection(Point2 basePoint)
    {
        var content = ClipboardContent.Capture(Context.State, _picked, basePoint, out var skipped);
        if (skipped > 0)
        {
            Context.Info(skipped == 1 ? "A viewport was left out: it belongs to its layout." : $"{skipped} viewports were left out: they belong to their layout.");
        }

        Write(content, "Objects");
    }

    private void Write(ClipboardContent? content, string suggestedName)
    {
        if (content is null)
        {
            Context.Error("There is nothing to write.");
            Finish();
            return;
        }

        var result = Context.FileWriter!.Write(content.Objects, suggestedName);
        if (result.Error is { } error)
        {
            Context.Error($"The drawing was not written: {error}");
        }
        else if (result.SavedAs is { } saved)
        {
            var count = content.Count;
            Context.Info($"Wrote {count} object{(count == 1 ? "" : "s")} to {saved}.");
        }
        else
        {
            Context.Info("Nothing was written.");
        }

        Finish();
    }
}
