using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-063: COPYCLIP, CUTCLIP, COPYBASE, PASTECLIP and PASTEORIG through a shared clipboard.</summary>
public sealed class ClipboardCommandTests
{
    private readonly MemoryClipboard _clipboard = new();

    private (CommandEngine Engine, CadDocument Doc) Drawing(LengthUnit units = LengthUnit.Millimeter)
    {
        var doc = new CadDocument(units);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { Clipboard = _clipboard }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static List<LineEntity> Lines(CadDocument doc) => [.. doc.State.ModelEntities.OfType<LineEntity>()];

    [Fact]
    public void Copy_and_paste_into_another_drawing_brings_the_layer_and_converts_units_in_one_undo_step()
    {
        var (a, docA) = Drawing();
        Assert.True(LayerEdits.Create(docA, "Walls", out _, makeCurrent: true).Success);
        Type(a, "LINE", "100,100", "300,100", "");
        Type(a, "LINE", "300,100", "300,200", "");
        a.Selection.Add(docA.State.Entities.Keys);
        Type(a, "COPYCLIP");
        Assert.True(a.IsIdle);
        Assert.Equal(2, Lines(docA).Count); // copying changes nothing

        var (b, docB) = Drawing(LengthUnit.Centimeter);
        var undo = docB.UndoCount;
        Type(b, "PASTECLIP", "0,0");
        Assert.True(b.IsIdle);
        Assert.Equal(undo + 1, docB.UndoCount);
        var pasted = Lines(docB);
        Assert.Equal(2, pasted.Count);
        var walls = Assert.Single(docB.State.Layers, l => l.Name == "Walls");
        Assert.All(pasted, l => Assert.Equal(walls.Id, l.LayerId));
        // The lower-left corner (100,100 mm) is the base point; 200 mm is 20 cm.
        Assert.Contains(pasted, l => l.Start.DistanceTo(new Point2(0, 0)) < 1e-9 && l.End.DistanceTo(new Point2(20, 0)) < 1e-9);
        Assert.Contains("2 objects pasted.", b.History.Select(m => m.Text));

        docB.Undo();
        Assert.Empty(docB.State.Entities);
        Assert.DoesNotContain(docB.State.Layers, l => l.Name == "Walls");
    }

    [Fact]
    public void Cut_erases_in_one_step_and_paste_original_puts_objects_back()
    {
        var (e, doc) = Drawing();
        Type(e, "CIRCLE", "50,60", "10");
        Type(e, "LINE", "0,0", "10,0", "");
        e.Selection.Add(doc.State.Entities.Keys);
        Type(e, "CUTCLIP");
        Assert.Empty(doc.State.Entities);
        Assert.Empty(e.Selection.Items);

        Type(e, "PASTEORIG");
        Assert.True(e.IsIdle);
        var circle = Assert.Single(doc.State.Entities.Values.OfType<CircleEntity>());
        Assert.Equal(new Point2(50, 60), circle.Center);
        Assert.Single(Lines(doc));

        doc.Undo(); // the paste
        doc.Undo(); // the cut
        Assert.Equal(2, doc.State.Entities.Count);
    }

    [Fact]
    public void Copy_with_base_point_pastes_relative_to_that_point_and_again_with_new_ids()
    {
        var (e, doc) = Drawing();
        Type(e, "LINE", "10,10", "20,10", "");
        var original = Lines(doc).Single();
        e.Selection.Add([original.Id]);
        Type(e, "COPYBASE", "20,10");
        Type(e, "PASTECLIP", "100,0");
        Type(e, "PASTECLIP", "200,0");
        var copies = Lines(doc).Where(l => l.Id != original.Id).ToList();
        Assert.Equal(2, copies.Count);
        Assert.Contains(copies, l => l.Start == new Point2(90, 0) && l.End == new Point2(100, 0));
        Assert.Contains(copies, l => l.Start == new Point2(190, 0));
        Assert.Equal(3, doc.State.Entities.Keys.Distinct().Count());
    }

    [Fact]
    public void A_block_reference_brings_its_block_and_an_existing_block_of_that_name_wins()
    {
        var (a, docA) = Drawing();
        Type(a, "RECTANG", "0,0", "10,10");
        Type(a, "BLOCK", "Box", "0,0");
        a.Selection.Add(docA.State.Entities.Keys);
        a.Enter();
        Type(a, "INSERT", "Box", "50,50");
        a.Selection.Clear();
        a.Selection.Add(docA.State.Entities.Values.OfType<InsertEntity>().Select(i => i.Id));
        Type(a, "COPYCLIP");

        var copied = docA.State.Entities.Values.OfType<InsertEntity>().Count(); // BLOCK may also have replaced the rectangle

        var (b, docB) = Drawing();
        Type(b, "PASTECLIP", "0,0");
        var inserts = docB.State.Entities.Values.OfType<InsertEntity>().ToList();
        Assert.Equal(copied, inserts.Count);
        Assert.All(inserts, i => Assert.Equal("Box", i.Block.Name));
        Assert.Single(docB.State.Blocks);

        Type(b, "PASTECLIP", "100,0"); // the block now exists: reused, not duplicated
        Assert.Single(docB.State.Blocks);
        Assert.Equal(2 * copied, docB.State.Entities.Values.OfType<InsertEntity>().Count());
    }

    [Fact]
    public void Paste_with_nothing_on_the_clipboard_says_so_and_changes_nothing()
    {
        var (e, doc) = Drawing();
        Type(e, "PASTECLIP");
        Assert.True(e.IsIdle);
        Assert.False(doc.CanUndo);
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("Ctrl+C", StringComparison.Ordinal));

        Type(e, "LINE", "0,0", "10,0", "");
        var noClipboard = new CommandEngine(doc, CommandCatalog.CreateDefault());
        noClipboard.Selection.Add(doc.State.Entities.Keys);
        Type(noClipboard, "COPYCLIP");
        Assert.True(noClipboard.IsIdle);
        Assert.Contains(noClipboard.History, m => m.Kind == CommandMessageKind.Error);
    }
}
