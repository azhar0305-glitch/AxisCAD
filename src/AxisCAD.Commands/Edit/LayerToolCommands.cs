using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>Which layers LAYISO turned off, and the current layer before, so LAYUNISO can undo just that (D-064).</summary>
public sealed record LayerIsolation(IReadOnlyList<LayerId> TurnedOff, LayerId PreviousCurrent);

/// <summary>Shared by the layer tools that act on the layers of picked objects.</summary>
public static class LayerTools
{
    /// <summary>The layers of <paramref name="entities"/>, in the order first met.</summary>
    public static List<LayerId> LayersOf(IEnumerable<Entity> entities) => [.. entities.Select(e => e.LayerId).Distinct()];

    public static string Names(DrawingState state, IEnumerable<LayerId> ids) =>
        string.Join(", ", ids.Select(id => $"'{state.FindLayer(id)?.Name ?? "?"}'"));

    /// <summary>Every layer changed by <paramref name="change"/> where <paramref name="which"/> holds, as one transaction.</summary>
    public static bool Change(CommandContext context, string description, Func<Layer, bool> which, Func<Layer, Layer> change) =>
        context.TryCommit(description, tx => tx.Update(s => s with
        {
            Layers = [.. s.Layers.Select(l => which(l) ? change(l) : l)],
        }));
}

/// <summary>
/// LAYISO: keeps only the layers of the selected objects on; every other layer is turned off. When the current layer
/// is turned off, the first selected object's layer becomes current. LAYUNISO turns the same layers back on.
/// </summary>
public sealed class LayerIsolateCommand : SelectionEditCommand
{
    public override string Name => "LAYISO";

    protected override Prompt StepPrompt => Prompt.Idle;

    protected override void OnSelected()
    {
        Finish();
        var state = Context.State;
        var keep = LayerTools.LayersOf(Sources);
        var off = state.Layers.Where(l => l.IsVisible && !keep.Contains(l.Id)).Select(l => l.Id).ToList();
        var previous = state.CurrentLayerId;
        var current = keep.Contains(previous) ? previous : keep[0];
        if (off.Count == 0 && current == previous)
        {
            Context.Info($"Only {LayerTools.Names(state, keep)} {(keep.Count == 1 ? "is" : "are")} on already.");
            return;
        }

        if (Context.TryCommit("Isolate layers", tx => tx.Update(s => s with
            {
                CurrentLayerId = current,
                Layers = [.. s.Layers.Select(l => off.Contains(l.Id) ? l with { IsVisible = false } : keep.Contains(l.Id) ? l with { IsVisible = true } : l)],
            })))
        {
            Context.Selection.Clear();
            Context.LayerIsolation = new LayerIsolation(off, previous);
            Context.Info($"Isolated {LayerTools.Names(state, keep)}: {off.Count} other layer{(off.Count == 1 ? " is" : "s are")} off. LAYUNISO turns {(off.Count == 1 ? "it" : "them")} back on.");
        }
    }
}

/// <summary>LAYUNISO: turns back on the layers the last LAYISO turned off (layers changed since are left as they are).</summary>
public sealed class LayerUnisolateCommand : CadCommand
{
    public override string Name => "LAYUNISO";

    public override Prompt Prompt => Prompt.Idle;

    public override void Start()
    {
        Finish();
        if (Context.LayerIsolation is not { } iso)
        {
            Context.Info("No layers are isolated: LAYUNISO undoes the last LAYISO.");
            return;
        }

        var state = Context.State;
        var back = iso.TurnedOff.Where(id => state.FindLayer(id) is { IsVisible: false }).ToHashSet();
        var current = state.FindLayer(iso.PreviousCurrent) is { IsFrozen: false } ? iso.PreviousCurrent : state.CurrentLayerId;
        if (Context.TryCommit("Unisolate layers", tx => tx.Update(s => s with
            {
                CurrentLayerId = current,
                Layers = [.. s.Layers.Select(l => back.Contains(l.Id) ? l with { IsVisible = true } : l)],
            })))
        {
            Context.LayerIsolation = null;
            Context.Info($"{back.Count} layer{(back.Count == 1 ? string.Empty : "s")} turned back on.");
        }
    }
}

/// <summary>
/// LAYOFF and LAYFRZ: turn off (or freeze) the layers of the selected objects, as one undo step. The current layer
/// cannot be frozen; turning it off is allowed but said, because new objects would not show.
/// </summary>
public sealed class LayerOffFreezeCommand(bool freeze) : SelectionEditCommand
{
    public override string Name => freeze ? "LAYFRZ" : "LAYOFF";

    protected override Prompt StepPrompt => Prompt.Idle;

    protected override void OnSelected()
    {
        Finish();
        var state = Context.State;
        var layers = LayerTools.LayersOf(Sources);
        var note = string.Empty;
        if (freeze && layers.Remove(state.CurrentLayerId))
        {
            note = $" The current layer '{state.CurrentLayer.Name}' cannot be frozen and stays as it is.";
        }
        else if (!freeze && layers.Contains(state.CurrentLayerId))
        {
            note = $" '{state.CurrentLayer.Name}' is the current layer: new objects on it will not show until it is on again.";
        }

        if (layers.Count == 0)
        {
            Context.Info(note.Trim());
            return;
        }

        var set = layers.ToHashSet();
        if (LayerTools.Change(Context, freeze ? "Freeze layers" : "Turn layers off", l => set.Contains(l.Id),
            l => freeze ? l with { IsFrozen = true } : l with { IsVisible = false }))
        {
            Context.Selection.Clear();
            Context.Info($"{(freeze ? "Frozen" : "Turned off")}: {LayerTools.Names(state, layers)}.{note}");
        }
    }
}

/// <summary>LAYON turns every layer on; LAYTHW thaws every layer. One undo step.</summary>
public sealed class LayerAllOnThawCommand(bool thaw) : CadCommand
{
    public override string Name => thaw ? "LAYTHW" : "LAYON";

    public override Prompt Prompt => Prompt.Idle;

    public override void Start()
    {
        Finish();
        var count = Context.State.Layers.Count(l => thaw ? l.IsFrozen : !l.IsVisible);
        if (count == 0)
        {
            Context.Info(thaw ? "No layer is frozen." : "Every layer is on already.");
            return;
        }

        if (LayerTools.Change(Context, thaw ? "Thaw all layers" : "Turn all layers on", l => thaw ? l.IsFrozen : !l.IsVisible,
            l => thaw ? l with { IsFrozen = false } : l with { IsVisible = true }))
        {
            Context.Info($"{count} layer{(count == 1 ? string.Empty : "s")} {(thaw ? "thawed" : "turned on")}.");
        }
    }
}

/// <summary>
/// LAYMRG (D-064): select objects on the layers to merge, then the target layer (pick an object on it, or type its
/// name). Every object on those layers, in all spaces and inside blocks, moves to the target layer and the merged
/// layers are deleted. Layer 0 is never deleted. One undo step.
/// </summary>
public sealed class LayerMergeCommand : SelectionEditCommand
{
    public override string Name => "LAYMRG";

    protected override Prompt StepPrompt => new("Pick an object on the target layer, or type its name", PromptInput.Point | PromptInput.Text, []);

    public override void OnPoint(Point2 point)
    {
        if (!HasSources)
        {
            base.OnPoint(point);
            return;
        }

        if (Context.PickEntity(point) is not { } target)
        {
            Context.Error("No object there. Pick an object on the target layer, or type the layer's name.");
            return;
        }

        Merge(target.LayerId);
    }

    public override void OnText(string text)
    {
        if (!HasSources)
        {
            base.OnText(text);
            return;
        }

        if (LayerEdits.FindByName(Context.State, text) is not { } layer)
        {
            Context.Error($"There is no layer named '{text.Trim()}'.");
            return;
        }

        Merge(layer.Id);
    }

    private void Merge(LayerId target)
    {
        var state = Context.State;
        var merged = LayerTools.LayersOf(Sources).Where(id => id != target).ToHashSet();
        if (merged.Count == 0)
        {
            Context.Error("The selected objects are all on the target layer already. Pick an object on another layer.");
            return;
        }

        var names = LayerTools.Names(state, merged);
        var targetName = state.FindLayer(target)!.Name;
        var moved = state.Entities.Values.Count(e => merged.Contains(e.LayerId));
        var ok = Context.TryCommit($"Merge layers into {targetName}", tx =>
        {
            tx.Update(s =>
            {
                Entity Move(Entity e) => merged.Contains(e.LayerId) ? e with { LayerId = target } : e;
                var entities = s.Entities.ToBuilder();
                foreach (var e in s.Entities.Values.Where(e => merged.Contains(e.LayerId)))
                {
                    entities[e.Id] = Move(e);
                }

                var next = s with { Entities = entities.ToImmutable() };
                foreach (var block in s.Blocks.Where(b => b.Entities.Any(e => merged.Contains(e.LayerId))))
                {
                    next = BlockEdits.Define(next, block with { Entities = [.. block.Entities.Select(Move)] });
                }

                return next with
                {
                    CurrentLayerId = merged.Contains(s.CurrentLayerId) ? target : s.CurrentLayerId,
                    Layers = s.Layers.RemoveAll(l => merged.Contains(l.Id) && l.Id != LayerId.Zero),
                };
            });
        });
        if (ok)
        {
            Context.Selection.Clear();
            Context.Info($"Merged {names} into '{targetName}': {moved} object{(moved == 1 ? string.Empty : "s")} moved." +
                (merged.Contains(LayerId.Zero) ? " Layer 0 is kept (it cannot be deleted)." : string.Empty));
        }

        Finish();
    }
}
