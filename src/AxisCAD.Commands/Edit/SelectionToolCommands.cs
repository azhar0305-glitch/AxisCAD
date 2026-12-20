using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>The objects the last ERASE removed, and the space (model or a layout) they were in.</summary>
public sealed record ErasedObjects(IReadOnlyList<Entity> Entities, LayoutId? Space);

/// <summary>
/// OOPS (D-064): puts back the objects the last ERASE removed in this drawing, even after other commands, as one
/// undo step. Objects whose layer has since been deleted go to layer 0. Works once per ERASE.
/// </summary>
public sealed class OopsCommand : CadCommand
{
    public override string Name => "OOPS";

    public override Prompt Prompt => Prompt.Idle;

    public override void Start()
    {
        Finish();
        if (Context.LastErased is not { } erased)
        {
            Context.Info("Nothing to restore: OOPS brings back what the last ERASE removed.");
            return;
        }

        var state = Context.State;
        if (erased.Space != state.ActiveLayoutId)
        {
            var where = erased.Space is { } id ? $"layout '{state.FindLayout(id)?.Name ?? "?"}'" : "model space";
            Context.Error($"The erased objects were in {where}; switch there and type OOPS again.");
            return;
        }

        var moved = 0;
        var restored = erased.Entities.Select(e =>
        {
            var entity = state.Entities.ContainsKey(e.Id) ? e with { Id = EntityId.New() } : e;
            if (state.FindLayer(entity.LayerId) is null)
            {
                moved++;
                entity = entity with { LayerId = LayerId.Zero };
            }

            return entity;
        }).ToList();

        var n = restored.Count;
        if (Context.TryCommit(n == 1 ? "Oops" : $"Oops ({n} objects)", tx =>
            {
                foreach (var e in restored)
                {
                    tx.Add(e);
                }
            }))
        {
            Context.LastErased = null;
            Context.Info($"{n} object{(n == 1 ? string.Empty : "s")} restored." + (moved == 0 ? string.Empty : $" {moved} went to layer 0 (their layer was deleted)."));
        }
    }
}

/// <summary>
/// SELECTSIMILAR (D-064): selects every object in the current space like the selected ones: the same kind of object
/// on the same layer, with the same style for text, dimensions and leaders, and the same block for block references.
/// Objects on locked or hidden layers are not selected.
/// </summary>
public sealed class SelectSimilarCommand : SelectionEditCommand
{
    public override string Name => "SELECTSIMILAR";

    protected override Prompt StepPrompt => Prompt.Idle;

    protected override void OnSelected()
    {
        var keys = Sources.Select(Key).ToHashSet();
        var state = Context.State;
        var matches = state.ActiveOrder
            .Select(id => state.Entities[id])
            .Where(e => SelectionSet.IsSelectable(state, e) && keys.Contains(Key(e)))
            .Select(e => e.Id)
            .ToList();
        Context.Selection.Clear();
        Context.Selection.Add(matches);
        Context.Info($"{matches.Count} similar object{(matches.Count == 1 ? string.Empty : "s")} selected.");
        Finish();
    }

    /// <summary>What two objects must share to be similar.</summary>
    public static (Type Kind, LayerId Layer, Guid Style) Key(Entity e) => (e.GetType(), e.LayerId, e switch
    {
        TextEntity t => t.Style.Id.Value,
        DimensionEntity d => d.Style.Id.Value,
        LeaderEntity l => l.Style.Id.Value,
        InsertEntity i => i.Block.Id.Value,
        TableEntity tb => tb.Style.Id.Value,
        _ => Guid.Empty,
    });
}
