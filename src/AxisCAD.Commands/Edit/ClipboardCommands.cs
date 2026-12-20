using System.Collections.Immutable;
using AxisCAD.Commands.Blocks;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>Objects on the clipboard (D-063): a small drawing of their own, placed relative to <see cref="BasePoint"/>.</summary>
/// <param name="Objects">The objects moved so the base point is at the origin, with the layers, styles and blocks they use.</param>
/// <param name="BasePoint">Where the origin of <paramref name="Objects"/> was in the source drawing (PASTEORIG puts it back there).</param>
public sealed record ClipboardContent(DrawingState Objects, Point2 BasePoint)
{
    public int Count => Objects.DrawOrder.Count;

    /// <summary>
    /// Captures objects of the active space. Viewports are left out (they belong to their layout); constraints are not
    /// copied, and links from a dimension or hatch to an object that is not copied are dropped when pasting.
    /// </summary>
    public static ClipboardContent? Capture(DrawingState state, IEnumerable<EntityId> ids, Point2? basePoint, out int skipped)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(ids);
        var wanted = ids.ToHashSet();
        var picked = state.ActiveOrder.Where(wanted.Contains).Select(id => state.Entities[id]).ToList();
        skipped = picked.RemoveAll(e => e is ViewportEntity);
        if (picked.Count == 0)
        {
            return null;
        }

        var bounds = Bounds2.Empty;
        foreach (var e in picked)
        {
            bounds = bounds.Union(e.Bounds);
        }

        var origin = basePoint ?? bounds.Min;
        var move = Transform2.Translation(Point2.Origin - origin);
        var entities = picked.Select(e => e.Transform(move)).ToList();

        var uses = new Uses();
        foreach (var e in entities)
        {
            uses.Add(e);
        }

        var empty = DrawingState.CreateEmpty(state.ActiveUnits);
        var objects = empty with
        {
            Layers = [.. state.Layers.Where(l => l.Id == LayerId.Zero || uses.Layers.Contains(l.Id))],
            TextStyles = [.. Merge(empty.TextStyles, state.TextStyles.Where(s => uses.TextStyles.Contains(s.Id)), s => s.Id)],
            DimStyles = [.. Merge(empty.DimStyles, state.DimStyles.Where(s => uses.DimStyles.Contains(s.Id)), s => s.Id)],
            LeaderStyles = [.. Merge(empty.LeaderStyles, state.LeaderStyles.Where(s => uses.LeaderStyles.Contains(s.Id)), s => s.Id)],
            Blocks = [.. uses.Blocks.Values.OrderBy(b => b.Depth)],
            Entities = entities.ToImmutableDictionary(e => e.Id),
            DrawOrder = [.. entities.Select(e => e.Id)],
            LinetypeScale = state.LinetypeScale,
            AnnotationScale = state.IsPaperSpace ? 1 : state.AnnotationScale,
        };
        return new ClipboardContent(objects, origin);
    }

    /// <summary>The source's own records replace the empty drawing's defaults with the same id (Standard).</summary>
    private static IEnumerable<T> Merge<T, TId>(IEnumerable<T> defaults, IEnumerable<T> used, Func<T, TId> id)
    {
        var list = used.ToList();
        var ids = list.Select(id).ToHashSet();
        return defaults.Where(d => !ids.Contains(id(d))).Concat(list);
    }

    /// <summary>The layers, styles and blocks objects use, including those inside the blocks they use.</summary>
    private sealed class Uses
    {
        public HashSet<LayerId> Layers { get; } = [];
        public HashSet<TextStyleId> TextStyles { get; } = [];
        public HashSet<DimStyleId> DimStyles { get; } = [];
        public HashSet<LeaderStyleId> LeaderStyles { get; } = [];
        public Dictionary<BlockId, BlockDefinition> Blocks { get; } = [];

        public void Add(Entity e)
        {
            Layers.Add(e.LayerId);
            switch (e)
            {
                case TextEntity t:
                    TextStyles.Add(t.Style.Id);
                    break;
                case AttributeDefinitionEntity a:
                    TextStyles.Add(a.Style.Id);
                    break;
                case TableEntity tb:
                    TextStyles.Add(tb.Style.Id);
                    break;
                case DimensionEntity d:
                    DimStyles.Add(d.Style.Id);
                    break;
                case LeaderEntity l:
                    LeaderStyles.Add(l.Style.Id);
                    TextStyles.Add(l.TextStyle.Id);
                    break;
                case InsertEntity i when Blocks.TryAdd(i.Block.Id, i.Block):
                    foreach (var inner in i.Block.Entities)
                    {
                        Add(inner);
                    }

                    break;
            }
        }
    }
}

/// <summary>Where copied objects are kept between commands and drawings: the Windows clipboard in the app (D-063).</summary>
public interface IObjectClipboard
{
    /// <summary>Stores the content; returns an error message, or null when stored.</summary>
    string? Put(ClipboardContent content);

    /// <summary>The objects on the clipboard, or null with a reason (empty, other content, unreadable).</summary>
    ClipboardContent? Get(out string? problem);
}

/// <summary>A clipboard inside one process (tests; and a fallback when the system clipboard is unavailable).</summary>
public sealed class MemoryClipboard : IObjectClipboard
{
    private ClipboardContent? _content;

    public string? Put(ClipboardContent content)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        return null;
    }

    public ClipboardContent? Get(out string? problem)
    {
        problem = _content is null ? "The clipboard has no AxisCAD objects. Copy some with Ctrl+C first." : null;
        return _content;
    }
}

/// <summary>
/// COPYCLIP (Ctrl+C), CUTCLIP (Ctrl+X) and COPYBASE (Ctrl+Shift+C): selected objects to the clipboard. CUTCLIP erases
/// them in one undo step; COPYBASE asks for the base point (the others use the lower-left corner of the objects).
/// </summary>
public sealed class CopyClipCommand(CopyClipCommand.Kind kind) : SelectionEditCommand
{
    public enum Kind
    {
        Copy,
        Cut,
        CopyWithBasePoint,
    }

    public override string Name => kind switch
    {
        Kind.Cut => "CUTCLIP",
        Kind.CopyWithBasePoint => "COPYBASE",
        _ => "COPYCLIP",
    };

    protected override Prompt StepPrompt => new("Specify base point", PromptInput.Point, []);

    protected override void OnSelected()
    {
        if (kind != Kind.CopyWithBasePoint)
        {
            Store(null);
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (!HasSources)
        {
            base.OnPoint(point);
            return;
        }

        Store(point);
    }

    private void Store(Point2? basePoint)
    {
        if (Context.Clipboard is not { } clipboard)
        {
            Context.Error("The clipboard is not available here.");
            Finish();
            return;
        }

        var content = ClipboardContent.Capture(Context.State, Sources.Select(e => e.Id), basePoint, out var skipped);
        var note = skipped == 0 ? string.Empty : $" {skipped} viewport{(skipped == 1 ? " was" : "s were")} left out.";
        if (content is null)
        {
            Context.Error("Nothing to copy: viewports cannot be copied to the clipboard." + note);
            Finish();
            return;
        }

        if (clipboard.Put(content) is { } error)
        {
            Context.Error(error);
            Finish();
            return;
        }

        var n = content.Count;
        var objects = $"{n} object{(n == 1 ? string.Empty : "s")}";
        if (kind == Kind.Cut)
        {
            var ids = content.Objects.DrawOrder.ToHashSet();
            if (Context.TryCommit(n == 1 ? "Cut" : $"Cut {n} objects", tx =>
                {
                    foreach (var e in Sources.Where(e => ids.Contains(e.Id)))
                    {
                        tx.Remove(e.Id);
                    }
                }))
            {
                Context.Selection.Clear();
                Context.Info($"{objects} cut to the clipboard.{note}");
            }
        }
        else
        {
            Context.Info($"{objects} copied to the clipboard.{note}");
        }

        Finish();
    }
}

/// <summary>
/// PASTECLIP (Ctrl+V) places the clipboard's objects at a point; PASTEORIG puts them where they were copied from.
/// Layers, styles and blocks are matched by name and added when missing (the drawing's own always win); objects are
/// converted to this drawing's units. One undo step.
/// </summary>
public sealed class PasteCommand(bool original) : CadCommand
{
    private const string SourceName = "Clipboard";
    private ClipboardContent? _content;
    private IncomingBlock? _incoming;
    private BlockDefinition? _preview;

    public override string Name => original ? "PASTEORIG" : "PASTECLIP";

    public override Prompt Prompt => new("Specify insertion point", PromptInput.Point, []);

    public override void Start()
    {
        if (Context.Clipboard is not { } clipboard)
        {
            Context.Error("The clipboard is not available here.");
            Finish();
            return;
        }

        _content = clipboard.Get(out var problem);
        if (_content is null || _content.Count == 0)
        {
            Context.Error(problem ?? "The clipboard has no AxisCAD objects.");
            Finish();
            return;
        }

        // Paper space is in millimetres whatever the drawing's units: convert to the space being pasted into.
        var target = Context.State.ActiveUnits;
        var objects = IncomingBlock.InUnits(_content.Objects, target) with { Units = Context.State.Units };
        _incoming = new IncomingBlock(SourceName, objects, redefineExisting: true) { KeepAsBlock = false };
        try
        {
            _preview = _incoming.Merge(Context.State).Definition;
        }
        catch (TransactionException ex)
        {
            Context.Error(ex.Message);
            Finish();
            return;
        }

        if (original)
        {
            var at = _content.Objects.Units == target ? _content.BasePoint : Convert(_content.BasePoint, _content.Objects.Units, target);
            Place(at);
        }
    }

    public override void OnPoint(Point2 point) => Place(point);

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_preview is null)
        {
            return;
        }

        if (_preview.Entities.Length > SelectionEditCommand.MaxPreviewEntities)
        {
            var box = Bounds2.Empty;
            foreach (var e in _preview.Entities)
            {
                box = box.Union(e.Bounds);
            }

            var c = box.Corners().Select(p => p + (cursor - Point2.Origin)).ToArray();
            for (var i = 0; i < c.Length; i++)
            {
                preview.Guides.Add((c[i], c[(i + 1) % c.Length]));
            }

            return;
        }

        var move = Transform2.Translation(cursor - Point2.Origin);
        foreach (var e in _preview.Entities)
        {
            preview.Entities.Add(e.Transform(move));
        }
    }

    private void Place(Point2 point)
    {
        var count = 0;
        var move = Transform2.Translation(point - Point2.Origin);
        var ok = Context.TryCommit(_content!.Count == 1 ? "Paste" : $"Paste {_content.Count} objects", tx =>
        {
            var (state, definition) = _incoming!.Merge(tx.Working);
            if (!ReferenceEquals(state, tx.Working))
            {
                tx.Update(_ => state);
            }

            foreach (var e in definition.Entities)
            {
                tx.Add(e.Transform(move) with { Id = EntityId.New() });
                count++;
            }

            tx.Update(BlockEdits.Relink);
        });
        if (ok)
        {
            Context.Info($"{count} object{(count == 1 ? string.Empty : "s")} pasted.");
        }

        Finish();
    }

    private static Point2 Convert(Point2 p, LengthUnit from, LengthUnit to) =>
        UnitChange.CanRescale(from, to) ? new Point2(UnitConversion.Convert(p.X, from, to), UnitConversion.Convert(p.Y, from, to)) : p;
}
