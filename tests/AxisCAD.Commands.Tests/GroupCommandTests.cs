using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-066: GROUP, UNGROUP and how groups follow erase and undo.</summary>
public sealed class GroupCommandTests
{
    private static (CommandEngine Engine, CadDocument Doc) Drawing()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()), doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static List<EntityId> Lines(CommandEngine e, CadDocument doc, int count)
    {
        for (var i = 0; i < count; i++)
        {
            Type(e, "LINE", $"0,{i * 10}", $"50,{i * 10}", "");
        }

        return [.. doc.State.DrawOrder];
    }

    [Fact]
    public void Group_names_the_selection_in_one_undo_step_and_refuses_a_repeated_name()
    {
        var (e, doc) = Drawing();
        var ids = Lines(e, doc, 3);
        e.Selection.Add(ids.Take(2));
        Type(e, "GROUP", "");
        var group = Assert.Single(doc.State.Groups);
        Assert.Equal("Group1", group.Name);
        Assert.Equal(ids.Take(2), group.Members);

        e.Selection.Add([ids[2]]);
        Type(e, "G", "group1");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.StartsWith("There is already a group named 'Group1'", StringComparison.Ordinal));
        Type(e, "Doors");
        Assert.Equal(["Group1", "Doors"], doc.State.Groups.Select(g => g.Name));
        Assert.Equal([ids[0], ids[2], ids[1]], Grouping.Expand(doc.State, [ids[0], ids[2]]));

        doc.Undo();
        Assert.Single(doc.State.Groups);
    }

    [Fact]
    public void Erased_members_leave_the_group_and_an_empty_group_goes_with_them()
    {
        var (e, doc) = Drawing();
        var ids = Lines(e, doc, 2);
        e.Selection.Add(ids);
        Type(e, "GROUP", "Pair");
        e.Selection.Add([ids[0]]);
        Type(e, "ERASE");
        Assert.Equal([ids[1]], doc.State.Groups.Single().Members);
        e.Selection.Add([ids[1]]);
        Type(e, "ERASE");
        Assert.Empty(doc.State.Groups);
        doc.Undo();
        doc.Undo();
        Assert.Equal(ids, doc.State.Groups.Single().Members);
    }

    [Fact]
    public void Ungroup_removes_the_groups_of_the_selected_objects_and_keeps_the_objects()
    {
        var (e, doc) = Drawing();
        var ids = Lines(e, doc, 3);
        e.Selection.Add(ids.Take(2));
        Type(e, "GROUP", "A");
        e.Selection.Add(ids.Skip(1));
        Type(e, "GROUP", "B");
        e.Selection.Add([ids[0]]);
        Type(e, "UNGROUP");
        Assert.True(e.IsIdle);
        Assert.Equal("B", doc.State.Groups.Single().Name);
        Assert.Equal(3, doc.State.Entities.Count);

        e.Selection.Add([ids[0]]);
        Type(e, "UNGROUP");
        Assert.Contains(e.History, m => m.Text == "The selected objects are not in a group.");
    }
}
