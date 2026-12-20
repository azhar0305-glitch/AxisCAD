using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>ERASE: removes the preselection, or prompts for a selection confirmed with Enter.</summary>
public sealed class EraseCommand : CadCommand
{
    public override string Name => "ERASE";

    public override Prompt Prompt => new("Select objects, Enter to erase", PromptInput.Selection | PromptInput.Enter, []);

    public override void Start()
    {
        if (Context.Selection.Count > 0)
        {
            EraseSelection();
        }
    }

    public override void OnEnter() => EraseSelection();

    private void EraseSelection()
    {
        var state = Context.State;
        var ids = Context.Selection.Items
            .Where(id => state.Entities.TryGetValue(id, out var e) && SelectionSet.IsSelectable(state, e))
            .ToList();
        if (ids.Count == 0)
        {
            Context.Info("Nothing selected.");
            Finish();
            return;
        }

        var erased = ids.Select(id => state.Entities[id]).ToList();
        var space = state.ActiveLayoutId;
        if (Context.TryCommit(ids.Count == 1 ? "Erase" : $"Erase {ids.Count} objects", tx =>
            {
                foreach (var id in ids)
                {
                    tx.Remove(id);
                }
            }))
        {
            Context.Selection.Clear();
            Context.LastErased = new ErasedObjects(erased, space);
            Context.Info(ids.Count == 1 ? "1 object erased." : $"{ids.Count} objects erased.");
        }

        Finish();
    }
}
