using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>BLK-01 through the command engine: BLOCK, INSERT, redefine, EXPLODE, edits, inspector and unit rescale.</summary>
public class BlockCommandTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create(LengthUnit units = LengthUnit.Meter)
    {
        var doc = new CadDocument(units);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.25 }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static LineEntity Seed(CadDocument doc, double x0, double y0, double x1, double y1)
    {
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(x0, y0), new Point2(x1, y1));
        using var tx = doc.BeginTransaction("seed");
        tx.Add(line);
        tx.Commit();
        return line;
    }

    private static List<InsertEntity> Inserts(CadDocument doc) => [.. doc.State.Entities.Values.OfType<InsertEntity>()];

    /// <summary>A 1 m × 0.5 m "Chair" outline (two lines) defined at base 10,10 and replaced by a reference.</summary>
    private static (CommandEngine Engine, CadDocument Doc) WithChair()
    {
        var (e, doc) = Create();
        var a = Seed(doc, 10, 10, 11, 10);
        var b = Seed(doc, 10, 10, 10, 10.5);
        Type(e, "B", "Chair", "10,10");
        e.Selection.Add([a.Id, b.Id]);
        Type(e, "");
        return (e, doc);
    }

    [Fact]
    public void Block_turns_objects_into_a_definition_and_one_reference()
    {
        var (e, doc) = WithChair();
        var def = Assert.Single(doc.State.Blocks);
        Assert.Equal("Chair", def.Name);
        Assert.Equal(2, def.Entities.Length);
        Assert.Contains(def.Entities, x => x is LineEntity l && l.Start == Point2.Origin && l.End == new Point2(1, 0));
        var insert = Assert.Single(doc.State.Entities.Values);
        Assert.Equal(new Point2(10, 10), ((InsertEntity)insert).Position);
        Assert.Equal(new Bounds2(10, 10, 11, 10.5), insert.Bounds);
        Assert.True(e.IsIdle);

        Assert.True(doc.Undo());
        Assert.Empty(doc.State.Blocks);
        Assert.Equal(2, doc.State.Entities.Values.OfType<LineEntity>().Count());
    }

    [Fact]
    public void Insert_with_scale_and_rotation_and_name_listing()
    {
        var (e, doc) = WithChair();
        Type(e, "I", "?");
        Assert.Contains(e.History, m => m.Text == "Blocks: Chair");
        Type(e, "Table");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("no block named 'Table'", StringComparison.Ordinal));
        Type(e, "chair", "S", "2", "R", "90", "0,0");
        var placed = Inserts(doc).Single(i => i.Position == Point2.Origin);
        Assert.Equal(2, placed.Scale);
        Assert.Equal(Math.PI / 2, placed.Rotation, Eps);
        Assert.Equal(-1, placed.Bounds.MinX, Eps);
        Assert.Equal(2, placed.Bounds.MaxY, Eps);

        // Enter takes the last block name.
        Type(e, "INSERT", "", "5,0");
        Assert.Equal(3, Inserts(doc).Count);
        Assert.Contains(Inserts(doc), i => i.Position == new Point2(5, 0) && i.Scale == 1);
    }

    [Fact]
    public void Insert_without_blocks_reports_and_ends()
    {
        var (e, _) = Create();
        Type(e, "I");
        Assert.True(e.IsIdle);
        Assert.Contains(e.History, m => m.Text.Contains("no blocks", StringComparison.Ordinal));
    }

    [Fact]
    public void Explode_then_redefine_updates_every_reference()
    {
        var (e, doc) = WithChair();
        Type(e, "I", "Chair", "20,0");
        Type(e, "I", "Chair", "30,0");
        var first = Inserts(doc).Single(i => i.Position == new Point2(10, 10));

        Type(e, "X");
        e.Selection.Add([first.Id]);
        Type(e, "");
        var parts = doc.State.Entities.Values.OfType<LineEntity>().ToList();
        Assert.Equal(2, parts.Count);
        Assert.Equal(2, Inserts(doc).Count);

        // Add a back rest and redefine.
        var back = Seed(doc, 10, 10.5, 11, 10.5);
        Type(e, "B", "Chair", "Y", "10,10");
        e.Selection.Add([.. parts.Select(p => p.Id), back.Id]);
        Type(e, "");
        Assert.Contains(e.History, m => m.Text.Contains("redefined with 3 objects; 2 existing references updated", StringComparison.Ordinal));
        Assert.Single(doc.State.Blocks);
        Assert.All(Inserts(doc), i => Assert.Equal(3, i.Block.Entities.Length));
        Assert.Equal(3, Inserts(doc).Count);
        Assert.Null(doc.State.Validate(Tolerance.Default));
    }

    [Fact]
    public void A_block_cannot_be_redefined_to_contain_itself()
    {
        var (e, doc) = WithChair();
        var chair = Inserts(doc).Single();
        Type(e, "B", "Chair", "Y", "0,0");
        e.Selection.Add([chair.Id]);
        Type(e, "");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("cannot contain itself", StringComparison.Ordinal));
        Assert.Same(chair, doc.State.Entities[chair.Id]);

        // Nesting into a new block is fine.
        Type(e, "B", "Set", "10,10");
        e.Selection.Add([chair.Id]);
        Type(e, "");
        Assert.Equal(2, doc.State.Blocks.Count);
        Assert.Equal(1, Inserts(doc).Single().Block.Depth);
    }

    [Fact]
    public void Answering_no_to_redefine_changes_nothing()
    {
        var (e, doc) = WithChair();
        var before = doc.State;
        Type(e, "B", "CHAIR", "N");
        Assert.True(e.IsIdle);
        Assert.Same(before, doc.State);
    }

    [Fact]
    public void Mirror_rotate_and_inspector_edit_a_reference()
    {
        var (e, doc) = WithChair();
        var chair = Inserts(doc).Single();
        Type(e, "MI");
        e.Selection.Add([chair.Id]);
        Type(e, "", "0,0", "0,1", "Y"); // mirror about the Y axis and erase the source
        var m = Inserts(doc).Single();
        Assert.True(m.Mirrored);
        Assert.Equal(-11, m.Bounds.MinX, Eps);

        var rows = PropertyEditor.Describe(doc.State, [m.Id]);
        Assert.Contains(rows, r => r.Key == "blockName" && r.Value == "Chair");
        Assert.True(PropertyEditor.Apply(doc, [m.Id], "blockScale", "3").Success);
        Assert.False(PropertyEditor.Apply(doc, [m.Id], "blockScale", "-1").Success);
        Assert.False(PropertyEditor.Apply(doc, [m.Id], "blockName", "Nope").Success);
        Assert.Equal(3, Inserts(doc).Single().Scale);
    }

    [Fact]
    public void Unit_rescale_scales_definitions_not_reference_factors()
    {
        var (_, doc) = WithChair();
        UnitChange.Apply(doc, LengthUnit.Millimeter, rescale: true);
        var insert = Inserts(doc).Single();
        Assert.Equal(1, insert.Scale);
        Assert.Equal(new Point2(10_000, 10_000), insert.Position);
        Assert.Equal(1000, insert.Bounds.Width, 1e-6);
        Assert.Contains(doc.State.Blocks[0].Entities, x => x is LineEntity l && Math.Abs(l.Length - 1000) < 1e-6);
        Assert.Null(doc.State.Validate(Tolerance.Default));
    }

    [Fact]
    public void Object_snap_offers_the_insertion_point_and_block_geometry()
    {
        var (e, doc) = WithChair();
        var insert = Inserts(doc).Single();
        Assert.Contains(insert.Curves(), c => c.End == new Point2(11, 10));
        Assert.Equal([insert.Position], AxisCAD.Commands.Edit.Grips.For(insert));
    }
}
