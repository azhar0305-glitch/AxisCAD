using AxisCAD.Commands.Blocks;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-047: the block editor's model logic (open as a drawing, edit with ordinary commands, merge back).</summary>
public class BlockEditorTests
{
    /// <summary>A drawing with a two-line "Chair" block used by two references, one nested in a "Pair" block.</summary>
    private static (CadDocument Doc, BlockDefinition Chair) Drawing()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var chair = new BlockDefinition(BlockId.New(), "Chair", Point2.Origin,
        [
            new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(10, 0)),
            new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(0, 10)),
        ]);
        using var tx = doc.BeginTransaction("seed");
        tx.Update(s => BlockEdits.Define(s, chair));
        var c = tx.Working.FindBlock(chair.Id)!;
        var pair = new BlockDefinition(BlockId.New(), "Pair", Point2.Origin, [new InsertEntity(EntityId.New(), LayerId.Zero, c, new Point2(20, 0))]);
        tx.Update(s => BlockEdits.Define(s, pair));
        tx.Add(new InsertEntity(EntityId.New(), LayerId.Zero, c, new Point2(100, 100)));
        tx.Add(new InsertEntity(EntityId.New(), LayerId.Zero, tx.Working.FindBlock(pair.Id)!, new Point2(200, 0)));
        tx.Commit();
        return (doc, chair);
    }

    [Fact]
    public void Edited_contents_go_back_as_one_undo_step_and_every_reference_follows()
    {
        var (doc, chair) = Drawing();
        var baseline = BlockEditor.Open(doc.State, chair);
        var editor = new CadDocument(Guid.NewGuid(), baseline);
        Assert.Equal(2, editor.State.Entities.Count);
        Assert.Empty(editor.State.Layouts);

        // Ordinary commands work in the editor: draw a circle on a new layer and erase one line.
        using (var tx = editor.BeginTransaction("layer"))
        {
            var layer = new Layer(LayerId.New(), "Seat");
            tx.Update(s => s with { Layers = s.Layers.Add(layer), CurrentLayerId = layer.Id });
            tx.Commit();
        }

        var engine = new CommandEngine(editor, CommandCatalog.CreateDefault()) { PickRadius = 0.5 };
        engine.SubmitText("C");
        engine.SubmitText("5,5");
        engine.SubmitText("2");
        engine.Selection.Add([editor.State.Entities.Values.OfType<LineEntity>().Single(l => l.End == new Point2(0, 10)).Id]);
        engine.SubmitText("ERASE");
        Assert.True(engine.IsIdle);

        var undo = doc.UndoCount;
        var result = BlockEditor.Save(doc, baseline, editor.State, chair.Id);
        Assert.True(result.Success, result.Message);
        Assert.Contains("2 references show", result.Message, StringComparison.Ordinal);
        Assert.Equal(undo + 1, doc.UndoCount);
        Assert.Equal("Edit block Chair", doc.UndoDescription);

        var saved = doc.State.FindBlock(chair.Id)!;
        Assert.Equal(2, saved.Entities.Length);
        var seat = Assert.Single(doc.State.Layers, l => l.Name == "Seat");
        Assert.Contains(saved.Entities, e => e is CircleEntity c && c.LayerId == seat.Id);
        var direct = doc.State.Entities.Values.OfType<InsertEntity>().Single(i => i.Block.Id == chair.Id);
        Assert.Contains(direct.WorldEntities, e => e is CircleEntity { Center: var p } && p == new Point2(105, 105));
        var nested = doc.State.Entities.Values.OfType<InsertEntity>().Single(i => i.Block.Name == "Pair");
        Assert.Contains(nested.Block.Entities.OfType<InsertEntity>().Single().WorldEntities, e => e is CircleEntity);

        Assert.True(doc.Undo());
        Assert.Equal(2, doc.State.FindBlock(chair.Id)!.Entities.OfType<LineEntity>().Count());
        Assert.DoesNotContain(doc.State.Layers, l => l.Name == "Seat");
    }

    [Fact]
    public void Changed_styles_restyle_the_drawing_and_deleted_tables_are_kept()
    {
        var (doc, chair) = Drawing();
        var style = doc.State.CurrentTextStyle;
        using (var tx = doc.BeginTransaction("text"))
        {
            tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, -20), "Outside", 2.5, 0, style));
            tx.Commit();
        }

        var baseline = BlockEditor.Open(doc.State, chair);
        var wider = style with { WidthFactor = 1.5 };
        var edited = TextStyleEdits.Apply(baseline, wider) with { Blocks = baseline.Blocks.RemoveAll(b => b.Name == "Pair") };
        var merged = BlockEditor.Merge(doc.State, baseline, edited, chair.Id);
        Assert.Equal(1.5, merged.Entities.Values.OfType<TextEntity>().Single().Style.WidthFactor);
        Assert.Contains(merged.Blocks, b => b.Name == "Pair"); // deleting it in the editor does not delete it in the drawing
    }

    /// <summary>A host that switches drawings at once, as a tab switch does: the engine's command is cancelled mid-input.</summary>
    private sealed class SwitchingHost : IViewController, IBlockEditorHost
    {
        public CommandEngine? Engine { get; set; }

        public List<BlockId> Opened { get; } = [];

        public bool EditBlock(BlockId block, out string? reason)
        {
            reason = null;
            Opened.Add(block);
            Engine!.Cancel();
            return true;
        }

        public void ZoomExtents()
        {
        }

        public void ZoomWindow(Point2 corner1, Point2 corner2)
        {
        }

        public void ZoomFactor(double factor)
        {
        }

        public void Pan(Vector2 delta)
        {
        }

        public bool ZoomPrevious() => false;
    }

    [Fact]
    public void Bedit_asks_the_host_and_survives_being_cancelled_by_it()
    {
        var (doc, chair) = Drawing();
        var host = new SwitchingHost();
        var engine = new CommandEngine(doc, CommandCatalog.CreateDefault(), new SelectionSet(), host);
        host.Engine = engine;
        engine.SubmitText("BEDIT");
        engine.SubmitText("?");
        Assert.Contains(engine.History, m => m.Text == "Blocks: Chair, Pair");
        engine.SubmitText("chair");
        Assert.Equal([chair.Id], host.Opened);
        Assert.True(engine.IsIdle);

        engine.Selection.Add([doc.State.Entities.Values.OfType<InsertEntity>().Single(i => i.Block.Name == "Pair").Id]);
        engine.SubmitText("BE");
        engine.Enter();
        Assert.Equal(2, host.Opened.Count);
    }

    [Fact]
    public void Saving_is_refused_with_a_reason()
    {
        var (doc, chair) = Drawing();
        var baseline = BlockEditor.Open(doc.State, chair);

        var empty = baseline with { Entities = baseline.Entities.Clear(), DrawOrder = [] };
        Assert.Contains("at least one object", BlockEditor.Save(doc, baseline, empty, chair.Id).Message, StringComparison.Ordinal);

        var self = new InsertEntity(EntityId.New(), LayerId.Zero, baseline.Blocks.Single(b => b.Name == "Pair"), Point2.Origin);
        var cyclic = baseline with { Entities = baseline.Entities.Add(self.Id, self), DrawOrder = baseline.DrawOrder.Add(self.Id) };
        Assert.Contains("cannot contain itself", BlockEditor.Save(doc, baseline, cyclic, chair.Id).Message, StringComparison.Ordinal);

        var feet = baseline with { Units = LengthUnit.Foot };
        Assert.Contains("other units", BlockEditor.Save(doc, baseline, feet, chair.Id).Message, StringComparison.Ordinal);

        using (var tx = doc.BeginTransaction("purge"))
        {
            foreach (var e in doc.State.Entities.Keys.ToList())
            {
                tx.Remove(e);
            }

            tx.Update(s => s with { Blocks = [] });
            tx.Commit();
        }

        Assert.Contains("no longer exists", BlockEditor.Save(doc, baseline, baseline, chair.Id).Message, StringComparison.Ordinal);
    }
}
