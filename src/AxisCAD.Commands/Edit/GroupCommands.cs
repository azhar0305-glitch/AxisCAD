using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>GROUP (D-066): names the selected objects as a group, so picking one picks them all.</summary>
public sealed class GroupCommand : SelectionEditCommand
{
    public override string Name => "GROUP";

    protected override Prompt StepPrompt => new($"Group name, or Enter for {Grouping.NextName(Context.State)}", PromptInput.Text | PromptInput.Enter, []);

    protected override void OnStepEnter() => Create(Grouping.NextName(Context.State));

    public override void OnText(string text)
    {
        if (!HasSources)
        {
            base.OnText(text);
            return;
        }

        var name = text.Trim();
        if (name.Length == 0)
        {
            OnStepEnter();
            return;
        }

        if (Grouping.ValidateName(name) is { } error)
        {
            Context.Error(error);
            return;
        }

        if (Grouping.Find(Context.State, name) is { } existing)
        {
            Context.Error($"There is already a group named '{existing.Name}'. Type another name.");
            return;
        }

        Create(name);
    }

    private void Create(string name)
    {
        var members = Sources.Select(e => e.Id).ToList();
        var group = new Group(GroupId.New(), name, [.. members]);
        if (Context.TryCommit($"Group {name}", tx => tx.Update(s => s with { Groups = s.Groups.Add(group) })))
        {
            Context.Selection.Clear();
            Context.Info($"Group '{name}' made of {members.Count} object{(members.Count == 1 ? "" : "s")}.");
        }

        Finish();
    }
}

/// <summary>UNGROUP (D-066): removes every group that a selected object belongs to; the objects stay.</summary>
public sealed class UngroupCommand : SelectionEditCommand
{
    public override string Name => "UNGROUP";

    protected override Prompt StepPrompt => Prompt.Idle;

    protected override void OnSelected()
    {
        var groups = Grouping.Containing(Context.State, Sources.Select(e => e.Id));
        if (groups.Count == 0)
        {
            Context.Info("The selected objects are not in a group.");
            Finish();
            return;
        }

        var ids = groups.Select(g => g.Id).ToHashSet();
        var description = groups.Count == 1 ? $"Ungroup {groups[0].Name}" : $"Ungroup {groups.Count} groups";
        if (Context.TryCommit(description, tx => tx.Update(s => s with { Groups = s.Groups.RemoveAll(g => ids.Contains(g.Id)) })))
        {
            Context.Info(groups.Count == 1 ? $"Group '{groups[0].Name}' removed; its objects stay." : $"{groups.Count} groups removed; their objects stay.");
        }

        Finish();
    }
}
