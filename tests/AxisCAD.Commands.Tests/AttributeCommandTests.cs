using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-047 through the command engine: ATTDEF, BLOCK with attributes, INSERT asking for values, ATTEDIT, inspector, explode.</summary>
public class AttributeCommandTests
{
    private static (CommandEngine Engine, CadDocument Doc) Create()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(10, 0)));
            tx.Commit();
        }

        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.5 }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    /// <summary>A "Room" block: a line, a visible ROOM_NO attribute (default 101) and an invisible AREA attribute.</summary>
    private static (CommandEngine Engine, CadDocument Doc) WithRoomBlock()
    {
        var (e, doc) = Create();
        Type(e, "ATTDEF", "room_no", "Room number", "101", "0,5", "2.5", "");
        Type(e, "ATT", "I", "AREA", "", "", "0,10", "", "");
        Assert.Equal(2, doc.State.Entities.Values.OfType<AttributeDefinitionEntity>().Count());
        Type(e, "BLOCK", "Room", "0,0");
        e.Selection.Add(doc.State.Entities.Keys);
        e.Enter();
        Assert.True(e.IsIdle);
        return (e, doc);
    }

    private static List<string> Shown(InsertEntity i) => [.. i.WorldEntities.OfType<TextEntity>().Select(t => t.Content)];

    [Fact]
    public void Attribute_definitions_become_part_of_a_block_and_show_their_defaults()
    {
        var (_, doc) = WithRoomBlock();
        var block = Assert.Single(doc.State.Blocks);
        Assert.Equal(["ROOM_NO", "AREA"], block.Attributes.Select(a => a.Tag));
        var room = block.Attributes[0];
        Assert.Equal("Room number", room.PromptText);
        Assert.Equal("101", room.DefaultValue);
        Assert.Equal(2.5, room.Height);
        Assert.True(block.Attributes[1].Invisible);
        Assert.Equal("AREA", block.Attributes[1].Question);

        var insert = Assert.Single(doc.State.Entities.Values.OfType<InsertEntity>());
        Assert.Equal(["101"], Shown(insert));
        Assert.Contains(insert.WorldEntities, w => w is TextEntity { Position: var p } && p == new Point2(0, 5));
    }

    [Fact]
    public void Insert_asks_for_each_value_and_takes_the_default_on_enter()
    {
        var (e, doc) = WithRoomBlock();
        Type(e, "INSERT", "Room", "S", "2", "50,0");
        Assert.Contains("Room number <101>", e.Prompt.Message, StringComparison.Ordinal);
        Type(e, "205");
        Assert.Contains("AREA", e.Prompt.Message, StringComparison.Ordinal);
        Type(e, "12.5 m²");
        Assert.True(e.IsIdle);

        var placed = doc.State.Entities.Values.OfType<InsertEntity>().Single(i => i.Position == new Point2(50, 0));
        Assert.Equal("205", placed.Attributes.Get("room_no"));
        Assert.Equal("12.5 m²", placed.Attributes.Get("AREA"));
        Assert.Equal(["205"], Shown(placed)); // AREA is invisible
        var label = placed.WorldEntities.OfType<TextEntity>().Single();
        Assert.Equal(new Point2(50, 10), label.Position);
        Assert.Equal(5, label.Height, 1e-9);

        Type(e, "I", "Room", "80,0", "", "");
        var second = doc.State.Entities.Values.OfType<InsertEntity>().Single(i => i.Position == new Point2(80, 0));
        Assert.Equal("101", second.Attributes.Get("ROOM_NO"));

        Assert.True(doc.Undo());
        Assert.True(doc.Undo());
        Assert.Single(doc.State.Entities.Values.OfType<InsertEntity>());
    }

    [Fact]
    public void Attedit_and_the_inspector_change_values_as_one_undo_step()
    {
        var (e, doc) = WithRoomBlock();
        var insert = Assert.Single(doc.State.Entities.Values.OfType<InsertEntity>());
        Type(e, "ATTEDIT", "0,0", "B-12", "");
        Assert.True(e.IsIdle);
        insert = (InsertEntity)doc.State.Entities[insert.Id];
        Assert.Equal(["B-12"], Shown(insert));
        Assert.Equal("Edit attributes of Room", doc.UndoDescription);

        var rows = PropertyEditor.Describe(doc.State, [insert.Id]);
        Assert.Contains(rows, r => r.Key == "attr:ROOM_NO" && r.Value == "B-12" && r.Kind == PropertyKind.Text);
        Assert.Contains(rows, r => r.Key == "attr:AREA" && r.Label == "AREA (invisible)");
        Assert.True(PropertyEditor.Apply(doc, [insert.Id], "attr:ROOM_NO", "").Success);
        Assert.Empty(Shown((InsertEntity)doc.State.Entities[insert.Id]));
        Assert.False(PropertyEditor.Apply(doc, [insert.Id], "attr:ROOM_NO", new string('x', 3000)).Success);

        Assert.True(doc.Undo());
        Assert.True(doc.Undo());
        Assert.Equal(["101"], Shown((InsertEntity)doc.State.Entities[insert.Id]));
    }

    [Fact]
    public void Explode_turns_attributes_into_text_with_the_values()
    {
        var (e, doc) = WithRoomBlock();
        var insert = Assert.Single(doc.State.Entities.Values.OfType<InsertEntity>());
        Assert.True(PropertyEditor.Apply(doc, [insert.Id], "attr:ROOM_NO", "7A").Success);
        e.Selection.Add([insert.Id]);
        Type(e, "EXPLODE");
        var text = Assert.Single(doc.State.Entities.Values.OfType<TextEntity>());
        Assert.Equal("7A", text.Content);
        Assert.Single(doc.State.Entities.Values.OfType<LineEntity>());
        Assert.Empty(doc.State.Entities.Values.OfType<AttributeDefinitionEntity>());
    }

    [Fact]
    public void Redefining_a_block_keeps_values_by_tag()
    {
        var (e, doc) = WithRoomBlock();
        var insert = Assert.Single(doc.State.Entities.Values.OfType<InsertEntity>());
        Assert.True(PropertyEditor.Apply(doc, [insert.Id], "attr:ROOM_NO", "305").Success);

        // A new definition with the attribute moved up and a new OWNER attribute.
        Type(e, "ATTDEF", "ROOM_NO", "", "", "0,20", "", "");
        Type(e, "ATTDEF", "OWNER", "", "Nobody", "0,30", "", "");
        var parts = doc.State.Entities.Values.Where(x => x is AttributeDefinitionEntity).Select(x => x.Id).ToList();
        Type(e, "BLOCK", "Room", "Y", "0,0");
        e.Selection.Add(parts);
        e.Enter();

        var updated = (InsertEntity)doc.State.Entities[insert.Id];
        Assert.Equal(["305", "Nobody"], Shown(updated));
        Assert.Contains(updated.WorldEntities, w => w is TextEntity { Content: "305", Position: var p } && p == new Point2(0, 20));
    }

    [Fact]
    public void Attribute_definitions_are_checked()
    {
        var (e, doc) = Create();
        Type(e, "ATTDEF", "two words");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("without spaces", StringComparison.Ordinal));
        e.Cancel();

        var style = doc.State.CurrentTextStyle;
        var a = new AttributeDefinitionEntity(EntityId.New(), LayerId.Zero, "TAG", Point2.Origin, 1, 0, style);
        var b = a with { Id = EntityId.New(), Position = new Point2(0, 5) };
        var block = new BlockDefinition(BlockId.New(), "Twice", Point2.Origin, [a, b]);
        Assert.Contains("two attributes tagged TAG", block.Validate(doc.Tolerance), StringComparison.Ordinal);
        Assert.NotNull((a with { Tag = "tag" }).Validate(doc.Tolerance));

        Assert.Equal(AttributeValues.From([new("a", "1"), new("B", "2")]), AttributeValues.Empty.With("B", "2").With("A", "1"));
        Assert.NotEqual(AttributeValues.Empty.With("A", "1"), AttributeValues.Empty.With("A", "2"));
    }
}
