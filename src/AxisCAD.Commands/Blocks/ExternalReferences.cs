using System.Globalization;
using AxisCAD.Model;

namespace AxisCAD.Commands.Blocks;

/// <summary>Reads an attached drawing by its stored path: the drawing (with its own references loaded), or the reason it cannot be read.</summary>
public delegate (DrawingState? State, string? Problem) ExternalReader(string storedPath);

/// <summary>
/// External references (D-052): attached drawings shown as blocks whose contents come from their files. Loading
/// replaces each reference's contents (and its "name$" layers, styles and nested blocks) from the file; a file that
/// cannot be read sets <see cref="BlockDefinition.ExternalProblem"/> and keeps whatever was loaded before (nothing, for
/// a drawing just opened, since references are saved without their contents). BIND turns a
/// reference into an ordinary block of the drawing; DETACH removes it and every reference to it.
/// </summary>
public static class ExternalReferences
{
    /// <summary>The external references in the drawing, by name.</summary>
    public static IReadOnlyList<BlockDefinition> All(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return [.. state.Blocks.Where(b => b.IsExternal).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Loads every external reference (or only <paramref name="name"/>) from its file.</summary>
    public static DrawingState Load(DrawingState state, ExternalReader read, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(read);
        foreach (var block in All(state).Where(b => name is null || string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            string? problem;
            try
            {
                var (source, readProblem) = read(block.ExternalPath!);
                problem = readProblem;
                if (source is not null)
                {
                    var incoming = new IncomingBlock(block.Name, source, redefineExisting: true) { ExternalPath = block.ExternalPath };
                    state = incoming.Merge(state).State;
                    continue;
                }
            }
            catch (TransactionException ex)
            {
                problem = ex.Message;
            }

            var current = state.FindBlock(block.Id)!;
            state = BlockEdits.Define(state, current with { ExternalProblem = problem ?? "The file could not be read." });
        }

        return state;
    }

    /// <summary>A one-line status of each reference, for XREF's list.</summary>
    public static string Describe(BlockDefinition block)
    {
        ArgumentNullException.ThrowIfNull(block);
        var status = block.ExternalProblem is { } p ? "not loaded: " + p
            : string.Create(CultureInfo.InvariantCulture, $"loaded, {block.Entities.Length} object{(block.Entities.Length == 1 ? string.Empty : "s")}");
        return $"{block.Name} ({block.ExternalPath}) {status}";
    }

    /// <summary>The reference made an ordinary block (its current contents are kept and saved), or null with the reason.</summary>
    public static DrawingState? Bind(DrawingState state, string name, out string? error)
    {
        ArgumentNullException.ThrowIfNull(state);
        var block = Find(state, name, out error);
        if (block is null)
        {
            return null;
        }

        if (block.ExternalProblem is not null || block.Entities.IsEmpty)
        {
            error = $"'{block.Name}' is not loaded, so there is nothing to bind. Reload it first.";
            return null;
        }

        return BlockEdits.Define(state, block with { ExternalPath = null, ExternalProblem = null });
    }

    /// <summary>The drawing without the reference and its block references, or null with the reason.</summary>
    public static DrawingState? Detach(DrawingState state, string name, out int removed, out string? error)
    {
        ArgumentNullException.ThrowIfNull(state);
        removed = 0;
        var block = Find(state, name, out error);
        if (block is null)
        {
            return null;
        }

        if (state.Blocks.Any(b => b.Id != block.Id && b.Uses(block.Id)))
        {
            error = $"'{block.Name}' is used inside another block; explode or redefine that block first.";
            return null;
        }

        var ids = state.Entities.Values.Where(e => e is InsertEntity i && i.Block.Id == block.Id).Select(e => e.Id).ToHashSet();
        removed = ids.Count;
        var next = state with
        {
            Entities = state.Entities.RemoveRange(ids),
            DrawOrder = state.DrawOrder.RemoveAll(ids.Contains),
            Layouts = [.. state.Layouts.Select(l => l with { PaperOrder = l.PaperOrder.RemoveAll(ids.Contains) })],
            Blocks = state.Blocks.Remove(block),
        };
        return next;
    }

    private static BlockDefinition? Find(DrawingState state, string name, out string? error)
    {
        var block = BlockEdits.FindByName(state, name);
        error = block is null ? $"No external reference named '{name.Trim()}'."
            : !block.IsExternal ? $"'{block.Name}' is a block of this drawing, not an external reference."
            : null;
        return error is null ? block : null;
    }
}
