using AxisCAD.Commands.Blocks;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-064 WBLOCK and D-065 AUDIT.</summary>
public sealed class WriteBlockAndAuditTests
{
    private sealed class FakeWriter(DrawingFileResult result) : IDrawingFileWriter
    {
        public DrawingState? Written { get; private set; }
        public string? Suggested { get; private set; }

        public DrawingFileResult Write(DrawingState drawing, string suggestedName)
        {
            Written = drawing;
            Suggested = suggestedName;
            return result;
        }
    }

    private static (CommandEngine Engine, CadDocument Doc, FakeWriter Writer) Drawing(DrawingFileResult? result = null)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var writer = new FakeWriter(result ?? new DrawingFileResult("part.axcad", null));
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { FileWriter = writer }, doc, writer);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    [Fact]
    public void Wblock_writes_the_selection_with_its_layer_relative_to_the_base_point_and_changes_nothing()
    {
        var (e, doc, writer) = Drawing();
        Assert.True(LayerEdits.Create(doc, "Walls", out _, makeCurrent: true).Success);
        Assert.True(LayerEdits.Create(doc, "Unused", out _).Success);
        Type(e, "LINE", "100,100", "150,100", "");
        Type(e, "CIRCLE", "500,500", "5");
        var line = doc.State.ModelEntities.OfType<LineEntity>().Single();
        e.Selection.Add([line.Id]);
        var undo = doc.UndoCount;
        Type(e, "WBLOCK", "100,100");
        Assert.True(e.IsIdle);
        Assert.Equal(undo, doc.UndoCount);
        var written = writer.Written!;
        Assert.Null(written.Validate(Tolerance.Default));
        var copy = written.Entities.Values.OfType<LineEntity>().Single();
        Assert.Equal(new Point2(0, 0), copy.Start);
        Assert.Equal(new Point2(50, 0), copy.End);
        Assert.Contains(written.Layers, l => l.Name == "Walls");
        Assert.DoesNotContain(written.Layers, l => l.Name == "Unused");
        Assert.Contains(e.History, m => m.Text == "Wrote 1 object to part.axcad.");
    }

    [Fact]
    public void Wblock_block_option_writes_the_block_contents_about_its_base_point()
    {
        var (e, doc, writer) = Drawing();
        Type(e, "RECTANG", "10,10", "20,20");
        Type(e, "BLOCK", "Box", "10,10");
        e.Selection.Add(doc.State.ModelEntities.OfType<PolylineEntity>().Select(p => p.Id));
        e.Enter();
        Type(e, "WBLOCK", "B", "box");
        Assert.Equal("Box", writer.Suggested);
        var box = writer.Written!.Entities.Values.OfType<PolylineEntity>().Single();
        Assert.Equal(new Point2(0, 0), box.Vertices[0].Position);

        Type(e, "WBLOCK", "B", "Missing");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text == "There is no block named 'Missing'.");
    }

    [Fact]
    public void Wblock_reports_cancel_errors_and_a_missing_writer()
    {
        var (e, doc, _) = Drawing(DrawingFileResult.Cancelled);
        Type(e, "LINE", "0,0", "10,0", "");
        e.Selection.Add(doc.State.Entities.Keys);
        Type(e, "WBLOCK", "");
        Assert.Contains(e.History, m => m.Text == "Nothing was written.");

        var (failing, doc2, _) = Drawing(new DrawingFileResult(null, "The disk is full."));
        Type(failing, "LINE", "0,0", "10,0", "");
        failing.Selection.Add(doc2.State.Entities.Keys);
        Type(failing, "WBLOCK", "");
        Assert.Contains(failing.History, m => m.Kind == CommandMessageKind.Error && m.Text == "The drawing was not written: The disk is full.");

        var plain = new CommandEngine(new CadDocument(LengthUnit.Millimeter), CommandCatalog.CreateDefault());
        Type(plain, "WBLOCK");
        Assert.True(plain.IsIdle);
        Assert.Contains(plain.History, m => m.Kind == CommandMessageKind.Error && m.Text.StartsWith("Writing a drawing file is not available", StringComparison.Ordinal));
    }

    [Fact]
    public void Audit_reports_a_sound_drawing_and_far_away_objects()
    {
        var (e, doc, _) = Drawing();
        Type(e, "LINE", "0,0", "10,0", "");
        Type(e, "CIRCLE", "1e9,0", "1");
        var undo = doc.UndoCount;
        Type(e, "AUDIT");
        Assert.True(e.IsIdle);
        Assert.Equal(undo, doc.UndoCount);
        Assert.Contains(e.History, m => m.Text.StartsWith("1 object is more than", StringComparison.Ordinal));
        Assert.Contains(e.History, m => m.Text.StartsWith("Checked 2 objects, 1 layer and 0 blocks: no errors found.", StringComparison.Ordinal));
    }

    [Fact]
    public void Audit_uses_the_singular_for_one_object()
    {
        var (e, _, _) = Drawing();
        Type(e, "LINE", "0,0", "10,0", "");
        Type(e, "AUDIT");
        Assert.Contains(e.History, m => m.Text == "Checked 1 object, 1 layer and 0 blocks: no errors found.");
    }
}
