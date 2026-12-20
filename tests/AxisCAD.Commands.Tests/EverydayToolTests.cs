using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-064: SCALETEXT, TXT2MTXT, OOPS, SELECTSIMILAR and the layer tools (LAYISO, LAYUNISO, LAYOFF, LAYFRZ, LAYON, LAYTHW, LAYMRG).</summary>
public sealed class EverydayToolTests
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

    private static LayerId Layer(CadDocument doc, string name, bool current = true)
    {
        Assert.True(LayerEdits.Create(doc, name, out var id, makeCurrent: current).Success);
        return id;
    }

    private static List<TextEntity> Texts(CadDocument doc) => [.. doc.State.Entities.Values.OfType<TextEntity>()];

    [Fact]
    public void Scaletext_sets_a_height_or_a_factor_keeping_insertion_points_in_one_undo_step()
    {
        var (e, doc) = Drawing();
        Type(e, "TEXT", "0,0", "2.5", "0", "First", "");
        Type(e, "TEXT", "0,-10", "5", "0", "Second", "");
        Type(e, "LINE", "0,0", "10,0", "");
        e.Selection.Add(doc.State.Entities.Keys);
        var undo = doc.UndoCount;
        Type(e, "SCALETEXT", "S", "2");
        Assert.True(e.IsIdle);
        Assert.Equal(undo + 1, doc.UndoCount);
        Assert.Equal([5.0, 10.0], Texts(doc).Select(t => t.Height).Order());
        Assert.Contains(Texts(doc), t => t.Position == new Point2(0, -10));

        e.Selection.Add(doc.State.Entities.Keys);
        Type(e, "SCALETEXT", "3.5");
        Assert.All(Texts(doc), t => Assert.Equal(3.5, t.Height));

        Type(e, "SCALETEXT"); // nothing selected yet: asks for objects; a line alone has no text
        e.Selection.Add(doc.State.Entities.Values.OfType<LineEntity>().Select(l => l.Id));
        e.Enter();
        Assert.True(e.IsIdle);
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.StartsWith("No text", StringComparison.Ordinal));
    }

    [Fact]
    public void Txt2mtxt_joins_texts_top_to_bottom_at_the_top_text()
    {
        var (e, doc) = Drawing();
        Type(e, "TEXT", "0,-20", "2.5", "0", "third", "");
        Type(e, "TEXT", "0,0", "2.5", "0", "first", "");
        Type(e, "TEXT", "0,-10", "2.5", "0", "second", "");
        e.Selection.Add(doc.State.Entities.Keys);
        Type(e, "TXT2MTXT");
        var joined = Assert.Single(Texts(doc));
        Assert.Equal("first\nsecond\nthird", joined.Content);
        Assert.True(joined.IsMultiline);
        Assert.Equal(new Point2(0, 0), joined.Position);
        doc.Undo();
        Assert.Equal(3, Texts(doc).Count);
    }

    [Fact]
    public void Oops_restores_the_last_erase_after_other_commands_once()
    {
        var (e, doc) = Drawing();
        Type(e, "CIRCLE", "0,0", "5");
        Type(e, "LINE", "0,0", "10,0", "");
        var circle = doc.State.Entities.Values.OfType<CircleEntity>().Single();
        e.Selection.Add([circle.Id]);
        Type(e, "ERASE");
        Type(e, "LINE", "20,0", "30,0", "");
        Type(e, "OOPS");
        Assert.Equal(circle, doc.State.Entities.Values.OfType<CircleEntity>().Single());
        Assert.Equal(3, doc.State.Entities.Count);
        Type(e, "OOPS");
        Assert.Equal(3, doc.State.Entities.Count);
        Assert.Contains(e.History, m => m.Text.StartsWith("Nothing to restore", StringComparison.Ordinal));
    }

    [Fact]
    public void Selectsimilar_matches_kind_and_layer()
    {
        var (e, doc) = Drawing();
        Type(e, "LINE", "0,0", "10,0", "");
        Type(e, "LINE", "0,5", "10,5", "");
        Type(e, "CIRCLE", "0,0", "3");
        Layer(doc, "Other");
        Type(e, "LINE", "0,9", "10,9", "");
        var first = doc.State.ModelEntities.OfType<LineEntity>().First();
        e.Selection.Add([first.Id]);
        Type(e, "SELECTSIMILAR");
        Assert.Equal(2, e.Selection.Count);
        Assert.All(e.Selection.Items, id => Assert.IsType<LineEntity>(doc.State.Entities[id]));
        Assert.All(e.Selection.Items, id => Assert.Equal(LayerId.Zero, doc.State.Entities[id].LayerId));
    }

    [Fact]
    public void Layiso_and_layuniso_turn_other_layers_off_and_back_on()
    {
        var (e, doc) = Drawing();
        var walls = Layer(doc, "Walls");
        Type(e, "LINE", "0,0", "10,0", "");
        var doors = Layer(doc, "Doors");
        Type(e, "CIRCLE", "0,0", "3");
        var hidden = Layer(doc, "Hidden", current: false);
        Assert.True(LayerEdits.SetVisible(doc, hidden, false).Success);

        e.Selection.Add(doc.State.ModelEntities.OfType<LineEntity>().Select(l => l.Id));
        Type(e, "LAYISO");
        Assert.True(doc.State.FindLayer(walls)!.IsVisible);
        Assert.False(doc.State.FindLayer(doors)!.IsVisible);
        Assert.False(doc.State.FindLayer(LayerId.Zero)!.IsVisible);
        Assert.Equal(walls, doc.State.CurrentLayerId); // Doors was current and is now off

        Type(e, "LAYUNISO");
        Assert.True(doc.State.FindLayer(doors)!.IsVisible);
        Assert.True(doc.State.FindLayer(LayerId.Zero)!.IsVisible);
        Assert.False(doc.State.FindLayer(hidden)!.IsVisible); // it was off before LAYISO
        Assert.Equal(doors, doc.State.CurrentLayerId);
    }

    [Fact]
    public void Layoff_layfrz_layon_laythw()
    {
        var (e, doc) = Drawing();
        var walls = Layer(doc, "Walls");
        Type(e, "LINE", "0,0", "10,0", "");
        Layer(doc, "Notes");
        Type(e, "CIRCLE", "0,0", "3");
        e.Selection.Add(doc.State.Entities.Keys);
        Type(e, "LAYFRZ");
        Assert.True(doc.State.FindLayer(walls)!.IsFrozen);
        Assert.False(doc.State.CurrentLayer.IsFrozen); // the current layer is never frozen
        Type(e, "LAYTHW");
        Assert.DoesNotContain(doc.State.Layers, l => l.IsFrozen);

        e.Selection.Add(doc.State.Entities.Keys);
        Type(e, "LAYOFF");
        Assert.False(doc.State.FindLayer(walls)!.IsVisible);
        Assert.False(doc.State.CurrentLayer.IsVisible);
        Type(e, "LAYON");
        Assert.All(doc.State.Layers, l => Assert.True(l.IsVisible));
    }

    [Fact]
    public void Laymrg_moves_objects_including_block_contents_and_deletes_the_merged_layers()
    {
        var (e, doc) = Drawing();
        var oldWalls = Layer(doc, "OldWalls");
        Type(e, "LINE", "0,0", "10,0", "");
        Type(e, "RECTANG", "20,0", "30,10");
        Type(e, "BLOCK", "Box", "20,0");
        e.Selection.Add(doc.State.ModelEntities.OfType<PolylineEntity>().Select(p => p.Id));
        e.Enter();
        var walls = Layer(doc, "Walls");
        Type(e, "LINE", "0,20", "10,20", "");
        var oldLine = doc.State.ModelEntities.OfType<LineEntity>().First(l => l.LayerId == oldWalls);
        e.Selection.Add([oldLine.Id]);
        var undo = doc.UndoCount;
        Type(e, "LAYMRG", "walls");
        Assert.True(e.IsIdle);
        Assert.Equal(undo + 1, doc.UndoCount);
        Assert.Null(doc.State.FindLayer(oldWalls));
        Assert.All(doc.State.Entities.Values, x => Assert.NotEqual(oldWalls, x.LayerId));
        Assert.All(doc.State.Blocks.Single().Entities, x => Assert.Equal(walls, x.LayerId));
        doc.Undo();
        Assert.NotNull(doc.State.FindLayer(oldWalls));
    }
}
