using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Blocks;

/// <summary>
/// A block that comes from outside the drawing: another drawing file or a built-in symbol (BLK-01, D-041).
/// <see cref="Merge"/> turns the source's model objects into a block definition of the target drawing:
/// <list type="bullet">
/// <item>the source is converted to the target's units first (a physical rescale; with a unitless side, one unit
/// stays one unit);</item>
/// <item>layers, text styles and dimension styles are matched by name, and missing ones are added as copies;</item>
/// <item>blocks nested in the source reuse a target block of the same name, or are added;</item>
/// <item>the source origin becomes the base point; associative links are dropped as in BLOCK.</item>
/// </list>
/// The target's own records always win, so importing never changes existing layers or styles. When the target
/// already has a block with this name it is redefined (a file insert) or reused as it is (a library symbol).
/// </summary>
public sealed class IncomingBlock
{
    private readonly DrawingState _source;

    public IncomingBlock(string name, DrawingState source, bool redefineExisting)
    {
        ArgumentNullException.ThrowIfNull(source);
        Name = (name ?? string.Empty).Trim();
        _source = source;
        RedefineExisting = redefineExisting;
    }

    /// <summary>The block name (the file name, or the symbol name).</summary>
    public string Name { get; }

    /// <summary>True to replace a target block of the same name; false to insert the existing one unchanged.</summary>
    public bool RedefineExisting { get; }

    /// <summary>
    /// False to place the contents as separate objects (an imported PDF page): <see cref="Merge"/> then adds only the
    /// layers, styles and nested blocks they need, and returns a definition that is not added to the block table.
    /// </summary>
    public bool KeepAsBlock { get; init; } = true;

    /// <summary>
    /// For an external reference (D-052): the file path stored in the definition. The layers, styles and nested blocks
    /// it brings are named "<see cref="Name"/>$original name" so they stay apart from the drawing's own, and are
    /// updated from the file on every reload.
    /// </summary>
    public string? ExternalPath { get; init; }

    /// <summary>A reason the block cannot be imported into any drawing, or null.</summary>
    public string? Problem
    {
        get
        {
            if (BlockDefinition.ValidateName(Name) is { } nameError)
            {
                return nameError;
            }

            var count = _source.DrawOrder.Count;
            if (count == 0)
            {
                return $"'{Name}' has no objects in model space.";
            }

            if (count > BlockDefinition.MaxEntities)
            {
                return $"'{Name}' has more than {BlockDefinition.MaxEntities:N0} objects; a block can hold at most that many.";
            }

            return KeepAsBlock && ExternalPath is null && BlockEdits.FindByName(_source, Name) is not null
                ? $"'{Name}' contains a block with its own name; rename that block or the file first."
                : null;
        }
    }

    /// <summary>
    /// The target with the definition (and anything it needs) added, and the definition itself. Throws
    /// <see cref="TransactionException"/> when the import is impossible; the target is not changed.
    /// </summary>
    public (DrawingState State, BlockDefinition Definition) Merge(DrawingState target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (Problem is { } problem)
        {
            throw new TransactionException(problem);
        }

        var existing = KeepAsBlock ? BlockEdits.FindByName(target, Name) : null;
        if (existing is not null && ExternalPath is not null && !existing.IsExternal)
        {
            throw new TransactionException($"The drawing already has a block named '{Name}'; rename that block or the file before attaching it.");
        }

        if (existing is not null && !RedefineExisting)
        {
            return (target, existing);
        }

        var source = InUnits(_source, target.Units);
        var map = new Mapper(target, ExternalPath is null ? null : Name + "$");

        foreach (var layer in source.Layers)
        {
            map.Layer(layer);
        }

        foreach (var style in source.TextStyles)
        {
            map.TextStyle(style);
        }

        foreach (var style in source.DimStyles)
        {
            map.DimStyle(style);
        }

        foreach (var style in source.LeaderStyles)
        {
            map.LeaderStyle(style);
        }

        // Empty blocks are references the source could not load: they and their inserts are left out.
        foreach (var block in source.Blocks.Where(b => !b.Entities.IsEmpty).OrderBy(b => b.Depth))
        {
            map.Block(block);
        }

        if (existing is not null && map.ReusedBlocks.Any(b => b.Uses(existing.Id)))
        {
            throw new TransactionException($"'{Name}' uses a block that itself contains '{existing.Name}', so it cannot replace it.");
        }

        var id = existing?.Id ?? BlockId.New();
        var contents = source.ModelEntities.Where(Usable).Select(map.Entity).ToList();
        var definition = BlockEdits.FromEntities(id, Name, Point2.Origin, contents) with { ExternalPath = ExternalPath };
        if (!KeepAsBlock)
        {
            return (BlockEdits.Relink(map.State), definition);
        }

        var state = BlockEdits.Define(map.State, definition);
        return (state, state.FindBlock(id)!);
    }

    private static bool Usable(Entity e) => e is not InsertEntity { Block.Entities.IsEmpty: true };

    internal static DrawingState InUnits(DrawingState source, LengthUnit units)
    {
        if (source.Units == units)
        {
            return source;
        }

        var document = new CadDocument(Guid.NewGuid(), source);
        UnitChange.Apply(document, units, UnitChange.CanRescale(source.Units, units));
        return document.State;
    }

    /// <summary>Source table records to target ones, adding what the target lacks.</summary>
    private sealed class Mapper(DrawingState target, string? prefix)
    {
        private readonly Dictionary<LayerId, LayerId> _layers = [];
        private readonly Dictionary<TextStyleId, TextStyle> _textStyles = [];
        private readonly Dictionary<DimStyleId, DimStyle> _dimStyles = [];
        private readonly Dictionary<LeaderStyleId, LeaderStyle> _leaderStyles = [];
        private readonly Dictionary<BlockId, BlockDefinition> _blocks = [];

        public DrawingState State { get; private set; } = target;

        public List<BlockDefinition> ReusedBlocks { get; } = [];

        public void Layer(Layer layer)
        {
            var name = Named(layer.Name);
            var match = layer.Id == LayerId.Zero
                ? State.FindLayer(LayerId.Zero)
                : State.Layers.FirstOrDefault(l => SameName(l.Name, name));
            if (match is null)
            {
                match = layer with { Id = LayerId.New(), Name = name };
                State = State with { Layers = State.Layers.Add(match) };
            }

            _layers[layer.Id] = match.Id;
        }

        public void TextStyle(TextStyle style)
        {
            var match = State.TextStyles.FirstOrDefault(s => SameName(s.Name, Named(style.Name)));
            if (match is null)
            {
                match = style with { Id = TextStyleId.New(), Name = Named(style.Name) };
                State = State with { TextStyles = State.TextStyles.Add(match) };
            }

            _textStyles[style.Id] = match;
        }

        public void DimStyle(DimStyle style)
        {
            var match = State.DimStyles.FirstOrDefault(s => SameName(s.Name, Named(style.Name)));
            if (match is null)
            {
                match = style with { Id = DimStyleId.New(), Name = Named(style.Name) };
                State = State with { DimStyles = State.DimStyles.Add(match) };
            }

            _dimStyles[style.Id] = match;
        }

        public void LeaderStyle(LeaderStyle style)
        {
            var match = State.LeaderStyles.FirstOrDefault(s => SameName(s.Name, Named(style.Name)));
            if (match is null)
            {
                match = style with { Id = LeaderStyleId.New(), Name = Named(style.Name) };
                State = State with { LeaderStyles = State.LeaderStyles.Add(match) };
            }

            _leaderStyles[style.Id] = match;
        }

        /// <summary>Call in order of nesting depth, so the blocks a definition uses are mapped before it.</summary>
        public void Block(BlockDefinition block)
        {
            var name = Named(block.Name);
            var match = BlockEdits.FindByName(State, name);
            if (match is not null && prefix is null)
            {
                ReusedBlocks.Add(match);
                _blocks[block.Id] = match;
                return;
            }

            // A reference's own nested blocks are refreshed from the file on every reload.
            var added = block with { Id = match?.Id ?? BlockId.New(), Name = name, Entities = [.. block.Entities.Where(Usable).Select(Entity)], ExternalPath = null, ExternalProblem = null };
            State = BlockEdits.Define(State, added);
            _blocks[block.Id] = State.FindBlock(added.Id)!;
        }

        public Entity Entity(Entity e)
        {
            var mapped = e with { LayerId = _layers.GetValueOrDefault(e.LayerId, LayerId.Zero) };
            return mapped switch
            {
                TextEntity t => t with { Style = _textStyles.GetValueOrDefault(t.Style.Id, t.Style) },
                AttributeDefinitionEntity a => a with { Style = _textStyles.GetValueOrDefault(a.Style.Id, a.Style) },
                TableEntity tb => tb with { Style = _textStyles.GetValueOrDefault(tb.Style.Id, tb.Style) },
                DimensionEntity d => d with { Style = _dimStyles.GetValueOrDefault(d.Style.Id, d.Style), Units = State.Units },
                LeaderEntity l => l with
                {
                    Style = _leaderStyles.GetValueOrDefault(l.Style.Id, l.Style),
                    TextStyle = _textStyles.GetValueOrDefault(l.TextStyle.Id, l.TextStyle),
                },
                InsertEntity i => i with { Block = _blocks.GetValueOrDefault(i.Block.Id, i.Block) },
                _ => mapped,
            };
        }

        private string Named(string name) => prefix + name;

        private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
