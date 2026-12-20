using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-047 through the command engine: TABLE, TABLEDIT, table edits and transforms, and FIND.</summary>
public class TableFindCommandTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.5 }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static TableEntity Table(CadDocument doc) => Assert.Single(doc.State.Entities.Values.OfType<TableEntity>());

    /// <summary>A 3 × 2 table at the origin (columns 30 mm, text 2.5 mm, rows 5.5 mm) with the first row and one cell filled.</summary>
    private static (CommandEngine Engine, CadDocument Doc) WithTable()
    {
        var (e, doc) = Create();
        Type(e, "TB", "3", "2", "0,0", "Item", "Qty", "Note", "Bolt");
        e.Enter();
        Assert.True(e.IsIdle);
        return (e, doc);
    }

    [Fact]
    public void Table_is_placed_and_its_cells_are_typed_in_turn()
    {
        var (_, doc) = WithTable();
        var t = Table(doc);
        Assert.Equal((2, 3), (t.RowCount, t.ColumnCount));
        Assert.Equal(["Item", "Qty", "Note", "Bolt", "", ""], t.Cells);
        Assert.Equal(2.5, t.TextHeight);
        Assert.All(t.ColumnWidths, w => Assert.Equal(30, w));
        Assert.Equal(5.5, t.ActualRowHeights[0], Eps);
        Assert.Equal(new Bounds2(0, -11, 90, 0), t.Bounds);
        Assert.Equal(4, t.CellTexts.Count);
        var qty = t.CellTexts.Single(x => x.Content == "Qty");
        Assert.Equal(new Point2(45, -2.75), qty.Position);
        Assert.Equal((TextHAlign.Center, TextVAlign.Middle), (qty.HAlign, qty.VAlign));
        Assert.Equal(7, t.Curves().Count()); // 3 horizontal and 4 vertical grid lines

        // One undo step for the table and one per typed cell.
        for (var k = 0; k < 4; k++)
        {
            Assert.True(doc.Undo());
        }

        Assert.All(Table(doc).Cells, c => Assert.Equal(string.Empty, c));
        Assert.True(doc.Undo());
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Tabledit_picks_a_cell_and_tall_text_makes_the_row_taller()
    {
        var (e, doc) = WithTable();
        Type(e, "TABLEDIT", "75,-8", "First line\\Psecond line");
        Assert.True(e.IsIdle); // that was the last cell
        var t = Table(doc);
        Assert.Equal("First line\nsecond line", t.Cell(1, 2));
        var two = 2.5 * (1 + (10.0 / 6)) + 3;
        Assert.Equal(two, t.ActualRowHeights[1], Eps);
        Assert.Equal(5.5 + two, t.Height, Eps);

        Type(e, "TABLEDIT", "15,-8", ".");
        Assert.Equal(string.Empty, Table(doc).Cell(1, 0));
        e.SubmitPoint(new Point2(500, 500));
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("not in a cell", StringComparison.Ordinal));
        e.SubmitPoint(new Point2(15, -2));
        Type(e, "Part");
        Assert.Equal("Part", Table(doc).Cell(0, 0));
        e.Enter();
        Assert.True(e.IsIdle);
    }

    [Fact]
    public void Inspector_resizes_the_table_and_sets_column_widths()
    {
        var (_, doc) = WithTable();
        var id = Table(doc).Id;
        Assert.True(PropertyEditor.Apply(doc, [id], "tableRows", "4").Success);
        Assert.Equal(4, Table(doc).RowCount);
        Assert.Equal("Bolt", Table(doc).Cell(1, 0));
        Assert.True(PropertyEditor.Apply(doc, [id], "tableColumns", "2").Success);
        Assert.Equal(["Item", "Qty", "Bolt", "", "", "", "", ""], Table(doc).Cells);
        Assert.True(PropertyEditor.Apply(doc, [id], "columnWidths", "20; 45").Success);
        Assert.Equal([20.0, 45.0], Table(doc).ColumnWidths);
        Assert.True(PropertyEditor.Apply(doc, [id], "columnWidths", "25").Success);
        Assert.Equal([25.0, 25.0], Table(doc).ColumnWidths);
        Assert.False(PropertyEditor.Apply(doc, [id], "columnWidths", "1; 2; 3").Success);
        Assert.False(PropertyEditor.Apply(doc, [id], "columnWidths", "2").Success); // narrower than the margins
        Assert.True(PropertyEditor.Apply(doc, [id], "cellAlign", "left").Success);
        Assert.Equal(TextHAlign.Left, Table(doc).CellAlign);
        Assert.Contains(PropertyEditor.Describe(doc.State, [id]), r => r.Key == "rowHeights" && r.Value.Contains(';', StringComparison.Ordinal));
    }

    [Fact]
    public void A_mirrored_or_rotated_table_covers_the_moved_area_and_stays_readable()
    {
        var (_, doc) = WithTable();
        var t = Table(doc);
        var mirrored = (TableEntity)t.Transform(Transform2.Mirror(new Point2(100, 0), new Point2(100, 10)));
        Assert.Equal(new Bounds2(110, -11, 200, 0), mirrored.Bounds);
        Assert.Equal(new Point2(110, 0), mirrored.Position);
        Assert.Equal(0, mirrored.Rotation, Eps);

        var flipped = (TableEntity)t.Transform(Transform2.Mirror(new Point2(0, -20), new Point2(10, -20)));
        Assert.Equal(new Point2(0, -29), flipped.Position);
        Assert.Equal(new Bounds2(0, -40, 90, -29), flipped.Bounds);

        var turned = (TableEntity)t.Transform(Transform2.Rotation(Math.PI / 2, Point2.Origin).Then(Transform2.Scaling(2, Point2.Origin)));
        Assert.Equal(Math.PI / 2, turned.Rotation, Eps);
        Assert.Equal(5, turned.TextHeight, Eps);
        Assert.Equal(22, turned.Bounds.Width, 1e-6);
        Assert.Equal(180, turned.Bounds.Height, 1e-6);
    }

    [Fact]
    public void Explode_gives_lines_and_text()
    {
        var (e, doc) = WithTable();
        e.Selection.Add([Table(doc).Id]);
        Type(e, "EXPLODE");
        Assert.Equal(7, doc.State.Entities.Values.OfType<LineEntity>().Count());
        Assert.Equal(["Bolt", "Item", "Note", "Qty"], doc.State.Entities.Values.OfType<TextEntity>().Select(x => x.Content).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Find_replaces_in_text_notes_attributes_and_tables_as_one_step()
    {
        var (e, doc) = WithTable();
        var style = doc.State.CurrentTextStyle;
        var attribute = new AttributeDefinitionEntity(EntityId.New(), LayerId.Zero, "PART", new Point2(0, 5), 2.5, 0, style) { DefaultValue = "bolt M8" };
        var block = new BlockDefinition(BlockId.New(), "Tag", Point2.Origin, [attribute]);
        var locked = new Layer(LayerId.New(), "Locked") { IsLocked = true };
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Update(s => BlockEdits.Define(s, block) with { Layers = s.Layers.Add(locked) });
            tx.Add(new InsertEntity(EntityId.New(), LayerId.Zero, tx.Working.FindBlock(block.Id)!, new Point2(0, 50)));
            tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, 20), "Bolts and BOLT", 2.5, 0, style));
            tx.Add(new TextEntity(EntityId.New(), locked.Id, new Point2(0, 30), "Bolt", 2.5, 0, style));
            tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, 40), "bolt", 2.5, 0, style));
            tx.Commit();
        }

        var undoBefore = doc.UndoCount;

        // Whole words, any case: "Bolts" does not match.
        Type(e, "FIND", "W", "bolt");
        Assert.Contains("5 objects", e.Prompt.Message, StringComparison.Ordinal);
        Type(e, "Screw");
        Assert.True(e.IsIdle);
        Assert.Equal(undoBefore + 1, doc.UndoCount);
        var texts = doc.State.Entities.Values.OfType<TextEntity>().Select(t => t.Content).ToList();
        Assert.Contains("Bolts and Screw", texts);
        Assert.Contains("Bolt", texts);   // on the locked layer
        Assert.DoesNotContain("bolt", texts); // would-be-empty is not an issue here: it became "Screw"
        Assert.Equal("Screw", Table(doc).Cell(1, 0));
        Assert.Equal("Screw M8", doc.State.Entities.Values.OfType<InsertEntity>().Single().Attributes.Get("PART"));
        Assert.Contains(e.History, m => m.Text.Contains("1 on locked layers left alone", StringComparison.Ordinal));

        // Match case and select: only the exact word is found.
        Type(e, "FIND", "MC", "Screw");
        e.Enter();
        Assert.Equal(4, e.Selection.Count);

        // Removing the only word of a text would leave it empty, so that text is left alone.
        e.Selection.Clear();
        Type(e, "FIND", "and", "RM");
        Assert.Contains("Bolts  Screw", doc.State.Entities.Values.OfType<TextEntity>().Select(t => t.Content));
        Type(e, "FIND", "Screw", "RM");
        Assert.Contains(e.History, m => m.Text.Contains("result would be empty", StringComparison.Ordinal));
        Type(e, "FIND", "nothing like this");
        Assert.Contains(e.History, m => m.Text.Contains("was not found", StringComparison.Ordinal));
    }
}
