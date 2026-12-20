using System.Collections.Immutable;
using AxisCAD.Model;

namespace AxisCAD.Commands.Blocks;

/// <summary>Implemented by the desktop: opens a block of the active drawing in its own editing tab (D-047).</summary>
public interface IBlockEditorHost
{
    /// <summary>Opens (or switches to) the editor for <paramref name="block"/>; false with a reason when it cannot.</summary>
    bool EditBlock(BlockId block, out string? reason);
}

/// <summary>
/// The block editor's model logic (BLK-01, D-047). A block is edited as a drawing of its own: the definition's objects in
/// block coordinates, with the parent drawing's layers, styles and blocks. Saving puts the objects back as the
/// definition and carries over the layers, styles and other blocks that were added or changed while editing; every
/// reference then shows the new contents. The parent changes in one undo step.
/// </summary>
public static class BlockEditor
{
    /// <summary>The state edited for <paramref name="block"/>: its objects as model space of a copy of <paramref name="parent"/>.</summary>
    public static DrawingState Open(DrawingState parent, BlockDefinition block)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(block);
        return parent with
        {
            Entities = block.Entities.ToImmutableDictionary(e => e.Id),
            DrawOrder = [.. block.Entities.Select(e => e.Id)],
            Layouts = [],
            ActiveLayoutId = null,
        };
    }

    /// <summary>
    /// <paramref name="parent"/> with the block <paramref name="id"/> replaced by the model objects of
    /// <paramref name="edited"/>. Layers, styles and other blocks that differ from <paramref name="baseline"/> (the state
    /// the editor was opened with) are added or updated; ones deleted while editing are kept. Throws
    /// <see cref="TransactionException"/> with a reason the user can act on.
    /// </summary>
    public static DrawingState Merge(DrawingState parent, DrawingState baseline, DrawingState edited, BlockId id)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(edited);
        var current = parent.FindBlock(id) ?? throw new TransactionException("The block no longer exists in the drawing, so the changes cannot be put back.");
        if (edited.Units != parent.Units)
        {
            throw new TransactionException("The block was edited in other units than its drawing; change the units back before saving it.");
        }

        var contents = edited.ModelEntities.Select(BlockEdits.Detach).ToImmutableArray();
        if (contents.IsEmpty)
        {
            throw new TransactionException("A block needs at least one object. Undo the deletions, or erase its references in the drawing instead.");
        }

        if (contents.OfType<InsertEntity>().FirstOrDefault(i => i.Block.Uses(id)) is { } self)
        {
            throw new TransactionException($"A block cannot contain itself: the editor holds a reference to '{self.Block.Name}', which uses '{current.Name}'.");
        }

        var state = parent;

        // Layers are referenced by id, so the edited version simply replaces the drawing's.
        foreach (var layer in edited.Layers.Where(l => !Equals(baseline.FindLayer(l.Id), l)))
        {
            var index = state.Layers.FindIndex(l => l.Id == layer.Id);
            state = state with { Layers = index < 0 ? state.Layers.Add(layer) : state.Layers.SetItem(index, layer) };
        }

        // Styles are embedded in the objects that use them: a changed style restyles them all.
        foreach (var style in edited.TextStyles.Where(s => !Equals(baseline.FindTextStyle(s.Id), s)))
        {
            state = state.FindTextStyle(style.Id) is null ? state with { TextStyles = state.TextStyles.Add(style) } : TextStyleEdits.Apply(state, style);
        }

        foreach (var style in edited.DimStyles.Where(s => !Equals(baseline.FindDimStyle(s.Id), s)))
        {
            state = state.FindDimStyle(style.Id) is null ? state with { DimStyles = state.DimStyles.Add(style) } : DimStyleEdits.Apply(state, style);
        }

        foreach (var style in edited.LeaderStyles.Where(s => !Equals(baseline.FindLeaderStyle(s.Id), s)))
        {
            state = state.FindLeaderStyle(style.Id) is null ? state with { LeaderStyles = state.LeaderStyles.Add(style) } : LeaderStyleEdits.Apply(state, style);
        }

        foreach (var block in edited.Blocks.Where(b => b.Id != id && !Equals(baseline.FindBlock(b.Id), b)))
        {
            state = BlockEdits.Define(state, block);
        }

        return BlockEdits.Define(state, current with { Entities = contents });
    }

    /// <summary>Merges as one undo step "Edit block NAME" in <paramref name="parent"/>.</summary>
    public static EditResult Save(CadDocument parent, DrawingState baseline, DrawingState edited, BlockId id)
    {
        ArgumentNullException.ThrowIfNull(parent);
        var name = parent.State.FindBlock(id)?.Name ?? "?";
        try
        {
            using var tx = parent.BeginTransaction($"Edit block {name}");
            tx.Update(s => Merge(s, baseline, edited, id));
            tx.Commit();
            var uses = BlockEdits.CountUses(parent.State, id);
            return EditResult.Ok($"Block '{name}' saved; {uses} reference{(uses == 1 ? " shows" : "s show")} the new contents.");
        }
        catch (TransactionException ex)
        {
            return EditResult.Fail(ex.Message);
        }
    }
}

/// <summary>BEDIT (BLK-01, D-047): block name (the selected reference's block by default), then the editor opens in a tab.</summary>
public sealed class BlockEditCommand : CadCommand
{
    public override string Name => "BEDIT";

    private string? SelectedBlock =>
        Context.Selection.Count == 1 && Context.State.Entities.GetValueOrDefault(Context.Selection.Items[0]) is InsertEntity i ? i.Block.Name : null;

    public override Prompt Prompt => new(SelectedBlock is { } name ? $"Block to edit (? to list) <{name}>" : "Block to edit (? to list)",
        PromptInput.Text | PromptInput.Enter, []);

    public override void Start()
    {
        if (Context.State.Blocks.IsEmpty)
        {
            Context.Error("This drawing has no blocks. Create one with BLOCK.");
            Finish();
        }
        else if (Context.View is not IBlockEditorHost)
        {
            Context.Error("The block editor is not available here.");
            Finish();
        }
    }

    public override void OnText(string text)
    {
        if (text.Trim() == "?")
        {
            Context.Info("Blocks: " + string.Join(", ", Context.State.Blocks.Select(b => b.Name).Order(StringComparer.OrdinalIgnoreCase)));
            return;
        }

        Open(text);
    }

    public override void OnEnter()
    {
        if (SelectedBlock is { } name)
        {
            Open(name);
            return;
        }

        Finish();
    }

    private void Open(string name)
    {
        if (BlockEdits.FindByName(Context.State, name) is not { } block)
        {
            Context.Error($"There is no block named '{name.Trim()}'. Type ? to list the blocks.");
            return;
        }

        if (block.IsExternal)
        {
            Context.Error($"'{block.Name}' is an external reference: edit its own drawing, then reload it with XREF (or BIND it first).");
            return;
        }

        Finish();
        if (Context.View is IBlockEditorHost host && !host.EditBlock(block.Id, out var reason))
        {
            Context.Error(reason ?? "The block editor could not be opened.");
        }
    }
}
