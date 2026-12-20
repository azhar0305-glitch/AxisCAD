using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>PEDIT and polyline vertex grips (add, remove, bend).</summary>
public class PolylineEditTests
{
    private static readonly Tolerance Tol = Tolerance.Default;

    private static PolylineEntity Square(bool closed = false) => new(EntityId.New(), LayerId.Zero,
        [new PolylineVertex(new Point2(0, 0)), new PolylineVertex(new Point2(10, 0)), new PolylineVertex(new Point2(10, 10)), new PolylineVertex(new Point2(0, 10))], closed);

    private static (CadDocument Doc, CommandEngine Engine, PolylineEntity Pl) Setup(PolylineEntity pl)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(pl);
            tx.Commit();
        }

        return (doc, new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.5 }, pl);
    }

    [Fact]
    public void Inserting_on_an_arc_segment_splits_it_into_two_arcs_on_the_same_circle()
    {
        // Semicircle from (0,0) to (10,0), bulge 1 (sweep 180°, clockwise below? sign per convention).
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero, [new PolylineVertex(new Point2(0, 0), 1), new PolylineVertex(new Point2(10, 0))], false);
        var arc = pl.Curves().Single();
        var mid = arc.MidPoint;
        var split = PolylineEdits.InsertVertex(pl, 0, mid + ((mid - new Point2(5, 0)) * 0.1), Tol)!; // radially outside the midpoint
        Assert.Equal(3, split.Vertices.Length);
        Assert.Equal(mid.X, split.Vertices[1].Position.X, 9);
        Assert.Equal(mid.Y, split.Vertices[1].Position.Y, 9);
        Assert.Equal(0, arc.DistanceTo(PolylineEdits.InsertVertex(pl, 0, new Point2(1, -1), Tol)!.Vertices[1].Position), 9);
        Assert.Equal(Math.Tan(Math.PI / 8), Math.Abs(split.Vertices[0].Bulge), 12);
        Assert.Equal(split.Vertices[0].Bulge, split.Vertices[1].Bulge, 12);
        Assert.Equal(pl.Length, split.Length, 9); // same curve
    }

    [Fact]
    public void Removing_a_vertex_joins_its_neighbours_straight_and_keeps_at_least_two()
    {
        var pl = Square();
        var removed = PolylineEdits.RemoveVertex(pl, 1, Tol)!;
        Assert.Equal([new Point2(0, 0), new Point2(10, 10), new Point2(0, 10)], removed.Vertices.Select(v => v.Position));
        var two = PolylineEdits.RemoveVertex(removed, 2, Tol)!;
        Assert.Null(PolylineEdits.RemoveVertex(two, 0, Tol));
    }

    [Fact]
    public void Pedit_closes_inserts_deletes_and_straightens_each_as_one_undo_step()
    {
        var (doc, e, pl) = Setup(Square());
        foreach (var input in new[] { "PE", "5,0", "C", "I", "5,0.1", "D", "10,10", "" })
        {
            e.SubmitText(input);
        }

        var result = Assert.IsType<PolylineEntity>(doc.State.Entities[pl.Id]);
        Assert.True(result.IsClosed);
        Assert.Equal([new Point2(0, 0), new Point2(5, 0), new Point2(10, 0), new Point2(0, 10)], result.Vertices.Select(v => v.Position));
        Assert.True(e.IsIdle);

        Assert.True(doc.Undo()); // delete
        Assert.True(doc.Undo()); // insert
        Assert.Equal(4, ((PolylineEntity)doc.State.Entities[pl.Id]).Vertices.Length);
        Assert.True(doc.Undo()); // close
        Assert.False(((PolylineEntity)doc.State.Entities[pl.Id]).IsClosed);
    }

    [Fact]
    public void Pedit_rejects_other_objects_and_reports_impossible_edits()
    {
        var (doc, e, pl) = Setup(new PolylineEntity(EntityId.New(), LayerId.Zero, [new PolylineVertex(new Point2(0, 0)), new PolylineVertex(new Point2(10, 0))], false));
        var before = doc.State;
        e.SubmitText("PEDIT");
        e.SubmitText("50,50");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("not a polyline", StringComparison.Ordinal));
        e.SubmitText("5,0");
        e.SubmitText("C");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("cannot be closed", StringComparison.Ordinal));
        e.SubmitText("D");
        e.SubmitText("0,0");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("cannot be deleted", StringComparison.Ordinal));
        Assert.Same(before, doc.State);
    }

    [Fact]
    public void Midpoint_grip_adds_a_vertex_and_vertex_grip_offers_remove()
    {
        var (doc, e, pl) = Setup(Square());
        var grips = Grips.For(pl);
        Assert.Equal(4 + 3, grips.Count); // vertices, then segment midpoints
        Assert.Equal(new Point2(5, 0), grips[4]);

        var added = Assert.IsType<PolylineEntity>(Grips.Apply(pl, 4, new Point2(5, -3)));
        Assert.Equal(new Point2(5, -3), added.Vertices[1].Position);
        Assert.Equal(5, added.Vertices.Length);

        e.Selection.Add([pl.Id]);
        e.Run(new GripEditCommand([new GripRef(pl.Id, 2, new Point2(10, 10))]));
        Assert.Contains(e.Prompt.Options, o => o.Label == "Remove vertex");
        e.SubmitText("RV");
        Assert.Equal(3, ((PolylineEntity)doc.State.Entities[pl.Id]).Vertices.Length);
        Assert.True(e.IsIdle);
    }

    [Fact]
    public void Arc_segment_midpoint_grip_bends_the_arc_through_the_new_point()
    {
        var square = Square();
        var pl = square with { Vertices = square.Vertices.SetItem(0, square.Vertices[0] with { Bulge = 0.2 }) };
        var bent = Assert.IsType<PolylineEntity>(Grips.Apply(pl, 4, new Point2(5, -5)));
        Assert.Equal(4, bent.Vertices.Length);
        var arc = bent.Curves().First();
        Assert.Equal(CurveKind.Arc, arc.Kind);
        Assert.Equal(0, arc.DistanceTo(new Point2(5, -5)), 9);
        var again = Assert.IsType<PolylineEntity>(Grips.Apply(bent, 4, new Point2(5, 0)));
        Assert.Equal(0, again.Vertices[0].Bulge); // back to straight when collinear
    }
}