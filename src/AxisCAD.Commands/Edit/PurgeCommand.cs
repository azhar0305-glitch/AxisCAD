using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>What PURGE can remove: named records nothing uses (D-064).</summary>
public sealed record Unused(
    IReadOnlyList<Layer> Layers,
    IReadOnlyList<TextStyle> TextStyles,
    IReadOnlyList<DimStyle> DimStyles,
    IReadOnlyList<LeaderStyle> LeaderStyles,
    IReadOnlyList<BlockDefinition> Blocks)
{
    public int Count => Layers.Count + TextStyles.Count + DimStyles.Count + LeaderStyles.Count + Blocks.Count;

    /// <summary>
    /// Records no object uses, in any space or inside a block that stays. Layer 0, the Standard styles and the current
    /// layer and styles are always kept. A block used only inside unused blocks is unused too, and so is a layer or
    /// style used only inside unused blocks.
    /// </summary>
    public static Unused Find(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var keptBlocks = new Dictionary<BlockId, BlockDefinition>();
        void Keep(BlockDefinition b)
        {
            if (keptBlocks.TryAdd(b.Id, b))
            {
                foreach (var inner in b.Entities.OfType<InsertEntity>())
                {
                    Keep(state.FindBlock(inner.Block.Id) ?? inner.Block);
                }
            }
        }

        foreach (var insert in state.Entities.Values.OfType<InsertEntity>())
        {
            Keep(state.FindBlock(insert.Block.Id) ?? insert.Block);
        }

        var all = state.Entities.Values.Concat(keptBlocks.Values.SelectMany(b => b.Entities)).ToList();
        var layers = all.Select(e => e.LayerId).ToHashSet();
        var text = new HashSet<TextStyleId>();
        var dims = new HashSet<DimStyleId>();
        var leaders = new HashSet<LeaderStyleId>();
        foreach (var e in all)
        {
            switch (e)
            {
                case TextEntity t: text.Add(t.Style.Id); break;
                case AttributeDefinitionEntity a: text.Add(a.Style.Id); break;
                case TableEntity tb: text.Add(tb.Style.Id); break;
                case DimensionEntity d: dims.Add(d.Style.Id); break;
                case LeaderEntity l:
                    leaders.Add(l.Style.Id);
                    text.Add(l.TextStyle.Id);
                    break;
            }
        }

        return new Unused(
            [.. state.Layers.Where(l => l.Id != LayerId.Zero && l.Id != state.CurrentLayerId && !layers.Contains(l.Id))],
            [.. state.TextStyles.Where(s => s.Id != TextStyleId.Standard && s.Id != state.CurrentTextStyleId && !text.Contains(s.Id))],
            [.. state.DimStyles.Where(s => s.Id != DimStyleId.Standard && s.Id != state.CurrentDimStyleId && !dims.Contains(s.Id))],
            [.. state.LeaderStyles.Where(s => s.Id != LeaderStyleId.Standard && s.Id != state.CurrentLeaderStyleId && !leaders.Contains(s.Id))],
            [.. state.Blocks.Where(b => !keptBlocks.ContainsKey(b.Id))]);
    }
}

/// <summary>
/// PURGE (D-064): removes layers, text styles, dimension styles, leader styles and blocks that nothing uses, all of
/// them or one kind, and lists what went. One undo step.
/// </summary>
public sealed class PurgeCommand : CadCommand
{
    private static readonly PromptOption All = new("A", "All");
    private static readonly PromptOption Layers = new("LA", "LAyers");
    private static readonly PromptOption TextStyles = new("T", "Text styles");
    private static readonly PromptOption DimStyles = new("D", "Dimension styles");
    private static readonly PromptOption LeaderStyles = new("LE", "LEader styles");
    private static readonly PromptOption Blocks = new("B", "Blocks");

    public override string Name => "PURGE";

    public override Prompt Prompt => new($"Remove unused [{Unused.Find(Context.State).Count} found] <All>", PromptInput.Enter, [All, Layers, TextStyles, DimStyles, LeaderStyles, Blocks]);

    public override void OnEnter() => Run(All.Keyword);

    public override void OnOption(string keyword) => Run(keyword);

    private void Run(string keyword)
    {
        Finish();
        var unused = Unused.Find(Context.State);
        var all = keyword == All.Keyword;
        var removed = new Unused(
            all || keyword == Layers.Keyword ? unused.Layers : [],
            all || keyword == TextStyles.Keyword ? unused.TextStyles : [],
            all || keyword == DimStyles.Keyword ? unused.DimStyles : [],
            all || keyword == LeaderStyles.Keyword ? unused.LeaderStyles : [],
            all || keyword == Blocks.Keyword ? unused.Blocks : []);
        if (removed.Count == 0)
        {
            Context.Info("Nothing to purge: everything is in use.");
            return;
        }

        var layerIds = removed.Layers.Select(l => l.Id).ToHashSet();
        var textIds = removed.TextStyles.Select(s => s.Id).ToHashSet();
        var dimIds = removed.DimStyles.Select(s => s.Id).ToHashSet();
        var leaderIds = removed.LeaderStyles.Select(s => s.Id).ToHashSet();
        var blockIds = removed.Blocks.Select(b => b.Id).ToHashSet();
        if (Context.TryCommit($"Purge ({removed.Count})", tx => tx.Update(s => s with
            {
                Layers = s.Layers.RemoveAll(l => layerIds.Contains(l.Id)),
                TextStyles = s.TextStyles.RemoveAll(x => textIds.Contains(x.Id)),
                DimStyles = s.DimStyles.RemoveAll(x => dimIds.Contains(x.Id)),
                LeaderStyles = s.LeaderStyles.RemoveAll(x => leaderIds.Contains(x.Id)),
                Blocks = s.Blocks.RemoveAll(b => blockIds.Contains(b.Id)),
            })))
        {
            var parts = new List<string>();
            Add(parts, "layer", removed.Layers.Select(l => l.Name));
            Add(parts, "text style", removed.TextStyles.Select(s => s.Name));
            Add(parts, "dimension style", removed.DimStyles.Select(s => s.Name));
            Add(parts, "leader style", removed.LeaderStyles.Select(s => s.Name));
            Add(parts, "block", removed.Blocks.Select(b => b.Name));
            Context.Info("Purged " + string.Join("; ", parts) + ".");
        }
    }

    private static void Add(List<string> parts, string noun, IEnumerable<string> names)
    {
        var list = names.ToList();
        if (list.Count > 0)
        {
            parts.Add($"{list.Count} {noun}{(list.Count == 1 ? string.Empty : "s")} ({string.Join(", ", list.Take(10))}{(list.Count > 10 ? ", …" : string.Empty)})");
        }
    }
}
