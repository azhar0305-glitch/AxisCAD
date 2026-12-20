using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>C-04 grips: positions, hit testing, coincident grips, transactions and locked layers.</summary>
public class GripTests
{
    private static (CommandEngine Engine, CadDocument Doc) Create()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()), doc);
    }

    private static void Seed(CadDocument doc, params Entity[] entities)
    {
        using var tx = doc.BeginTransaction("seed");
        foreach (var e in entities)
        {
            tx.Add(e);
        }

        tx.Commit();
    }

    [Fact]
    public void Line_endpoint_grip_stretches_and_midpoint_grip_moves()
    {
        var (e, doc) = Create();
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        Seed(doc, line);
        e.Selection.Add([line.Id]);

        var grips = Grips.ForSelection(doc.State, e.Selection.Items);
        Assert.Equal(3, grips.Count);
        var hit = Grips.HitTest(grips, new Point2(10.2, 0.1), 0.5, 1e-9);
        e.Run(new GripEditCommand(hit));
        e.SubmitText("@0,5"); // relative to the grip
        Assert.Equal(new Point2(10, 5), ((LineEntity)doc.State.Entities[line.Id]).End);
        Assert.Equal(1, e.Selection.Count); // selection kept

        hit = Grips.HitTest(Grips.ForSelection(doc.State, e.Selection.Items), new Point2(5, 2.5), 0.5, 1e-9);
        e.Run(new GripEditCommand(hit));
        e.SubmitPoint(new Point2(5, 12.5));
        var moved = (LineEntity)doc.State.Entities[line.Id];
        Assert.Equal(new Point2(0, 10), moved.Start);
        Assert.Equal(new Point2(10, 15), moved.End);
    }

    [Fact]
    public void Circle_quadrant_grip_changes_radius()
    {
        var c = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 5);
        Assert.Equal(new CircleEntity(c.Id, c.LayerId, c.Center, 8), Grips.Apply(c, 2, new Point2(0, 8)));
        Assert.Equal(new Point2(1, 1), ((CircleEntity)Grips.Apply(c, 0, new Point2(1, 1))!).Center);
    }

    [Fact]
    public void Coincident_grips_of_two_lines_move_together_in_one_transaction()
    {
        var (e, doc) = Create();
        var a = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        var b = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(10, 0), new Point2(10, 10));
        Seed(doc, a, b);
        e.Selection.Add([a.Id, b.Id]);
        var undo = doc.UndoCount;
        var hit = Grips.HitTest(Grips.ForSelection(doc.State, e.Selection.Items), new Point2(10, 0), 0.5, 1e-9);
        Assert.Equal(2, hit.Count);
        e.Run(new GripEditCommand(hit));
        e.SubmitText("12,-2");
        Assert.Equal(new Point2(12, -2), ((LineEntity)doc.State.Entities[a.Id]).End);
        Assert.Equal(new Point2(12, -2), ((LineEntity)doc.State.Entities[b.Id]).Start);
        Assert.Equal(undo + 1, doc.UndoCount);
    }

    [Fact]
    public void Polyline_vertex_grip_keeps_bulges_and_ids()
    {
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new PolylineVertex(new Point2(0, 0), 0.5), new PolylineVertex(new Point2(10, 0)), new PolylineVertex(new Point2(10, 10))], false);
        var edited = (PolylineEntity)Grips.Apply(pl, 1, new Point2(12, 0))!;
        Assert.Equal(pl.Id, edited.Id);
        Assert.Equal(0.5, edited.Vertices[0].Bulge);
        Assert.Equal(new Point2(12, 0), edited.Vertices[1].Position);
    }

    [Fact]
    public void Invalid_grip_result_is_rejected_and_escape_changes_nothing()
    {
        var (e, doc) = Create();
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        Seed(doc, line);
        e.Selection.Add([line.Id]);
        var before = doc.State;
        var hit = Grips.HitTest(Grips.ForSelection(doc.State, e.Selection.Items), new Point2(10, 0), 0.5, 1e-9);
        e.Run(new GripEditCommand(hit));
        e.SubmitText("0,0"); // would make a zero-length line
        Assert.Same(before, doc.State);
        Assert.False(e.IsIdle);
        Assert.Empty(e.BuildPreview(new Point2(0, 0)).Entities); // invalid preview is not shown
        e.Cancel();
        Assert.Same(before, doc.State);
    }

    [Fact]
    public void No_grips_on_locked_layers_or_for_large_selections()
    {
        var (e, doc) = Create();
        LayerEdits.Create(doc, "L", out var locked);
        var line = new LineEntity(EntityId.New(), locked, new Point2(0, 0), new Point2(10, 0));
        Seed(doc, line);
        LayerEdits.SetLocked(doc, locked, true);
        Assert.Empty(Grips.ForSelection(doc.State, [line.Id]));

        var many = Enumerable.Range(0, Grips.MaxGripObjects + 1).Select(_ => EntityId.New()).ToList();
        Assert.Empty(Grips.ForSelection(doc.State, many));
    }

    [Fact]
    public void Grip_command_is_not_repeated_by_enter()
    {
        var (e, doc) = Create();
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        Seed(doc, line);
        e.SubmitText("ZOOM");
        e.SubmitText("E");
        e.Selection.Add([line.Id]);
        e.Run(new GripEditCommand(Grips.HitTest(Grips.ForSelection(doc.State, e.Selection.Items), new Point2(0, 0), 0.5, 1e-9)));
        e.SubmitText("1,1");
        Assert.Equal("ZOOM", e.LastCommandName);
    }
}
