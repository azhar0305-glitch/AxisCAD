using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>G-05: STRETCH, JOIN, ARRAY, BREAK, EXPLODE — known coordinates, identifiers, one undo step each.</summary>
public class RestructureTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.25 };
        return (e, doc);
    }

    private static T Seed<T>(CadDocument doc, T entity) where T : Entity
    {
        using var tx = doc.BeginTransaction("seed");
        tx.Add(entity);
        tx.Commit();
        return entity;
    }

    private static LineEntity Line(CadDocument doc, double x1, double y1, double x2, double y2) =>
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(x1, y1), new Point2(x2, y2)));

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static void Close(Point2 expected, Point2 actual)
    {
        Assert.Equal(expected.X, actual.X, Eps);
        Assert.Equal(expected.Y, actual.Y, Eps);
    }

    private static PolylineEntity Rect(CadDocument doc, double w, double h) =>
        Seed(doc, new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, 0)), new(new Point2(w, 0)), new(new Point2(w, h)), new(new Point2(0, h))], true));

    // ---------------------------------------------------------------- STRETCH

    [Fact]
    public void Stretch_moves_only_vertices_inside_the_window()
    {
        var (e, doc) = Create();
        var rect = Rect(doc, 10, 5);
        var inside = Line(doc, 11, 1, 12, 1);
        var away = Line(doc, 50, 50, 60, 50);
        var undo = doc.UndoCount;
        Type(e, "S", "8,-1", "15,6", "0,0", "@5,0");
        Assert.True(e.IsIdle);
        var r = (PolylineEntity)doc.State.Entities[rect.Id];
        Assert.Equal(new Point2(0, 0), r.Vertices[0].Position);
        Assert.Equal(new Point2(15, 0), r.Vertices[1].Position);
        Assert.Equal(new Point2(15, 5), r.Vertices[2].Position);
        Assert.Equal(new Point2(0, 5), r.Vertices[3].Position);
        Assert.Equal(new Point2(16, 1), ((LineEntity)doc.State.Entities[inside.Id]).Start); // wholly inside: moved
        Assert.Equal(away, doc.State.Entities[away.Id]);
        Assert.Equal(undo + 1, doc.UndoCount);
    }

    [Fact]
    public void Stretch_line_end_and_arc_rule()
    {
        var l = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        var w = Bounds2.FromPoints(new Point2(9, -1), new Point2(11, 1));
        var s = (LineEntity)RestructureGeometry.Stretch(l, w, new Vector2(0, 3))!;
        Assert.Equal(new Point2(0, 0), s.Start);
        Assert.Equal(new Point2(10, 3), s.End);

        var arc = ArcEntity.Create(EntityId.New(), LayerId.Zero, new Arc2(new Point2(0, 0), 5, 0, Math.PI));
        Assert.Null(RestructureGeometry.Stretch(arc, w, new Vector2(1, 0))); // partially inside: unchanged
    }

    [Fact]
    public void Stretch_window_without_area_is_refused()
    {
        var (e, doc) = Create();
        Line(doc, 0, 0, 10, 0);
        Type(e, "STRETCH", "1,1", "1,5");
        Assert.False(e.IsIdle);
        Assert.Contains("no area", e.History[^1].Text, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- JOIN

    [Fact]
    public void Join_collinear_lines_into_one_line_keeping_first_id()
    {
        var (e, doc) = Create();
        var a = Line(doc, 0, 0, 5, 0);
        var b = Line(doc, 8, 0, 4, 0); // overlapping, reversed
        e.Selection.Add([a.Id, b.Id]);
        Type(e, "J");
        Assert.True(e.IsIdle);
        var joined = (LineEntity)doc.State.Entities[a.Id];
        Assert.Equal(new Point2(0, 0), joined.Start);
        Assert.Equal(new Point2(8, 0), joined.End);
        Assert.False(doc.State.Entities.ContainsKey(b.Id));
        Type(e, "U");
        Assert.True(doc.State.Entities.ContainsKey(b.Id));
    }

    [Fact]
    public void Join_chain_of_lines_and_arc_into_closed_polyline()
    {
        var (_, doc) = Create();
        var a = Line(doc, 0, 0, 10, 0);
        var b = Line(doc, 10, 0, 10, 10);
        var arc = ArcEntity.Create(EntityId.New(), LayerId.Zero, new Arc2(new Point2(5, 10), 5, 0, Math.PI)); // (10,10)->(0,10)
        var c = Line(doc, 0, 0, 0, 10); // reversed relative to the chain
        var result = RestructureGeometry.Join([a, b, arc, c], Tolerance.Default, out var error);
        Assert.Null(error);
        var pl = Assert.IsType<PolylineEntity>(result!.Joined);
        Assert.Equal(a.Id, pl.Id);
        Assert.True(pl.IsClosed);
        Assert.Equal(4, pl.Vertices.Length);
        Assert.Equal(3, result.Absorbed.Count);
        Assert.Contains(pl.Vertices, v => Math.Abs(Math.Abs(v.Bulge) - 1) < 1e-12); // half circle bulge
        var area = pl.SignedArea!.Value;
        Assert.Equal(100 + Math.PI * 25 / 2, Math.Abs(area), 1e-9);
    }

    [Fact]
    public void Join_refuses_objects_that_do_not_touch()
    {
        var a = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(1, 0));
        var b = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(5, 5), new Point2(6, 7));
        Assert.Null(RestructureGeometry.Join([a, b], Tolerance.Default, out var error));
        Assert.NotNull(error);
    }

    // ---------------------------------------------------------------- ARRAY

    [Fact]
    public void Rectangular_array_creates_rows_times_columns_minus_one_copies_in_one_step()
    {
        var (e, doc) = Create();
        var c = Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 1));
        e.Selection.Add([c.Id]);
        var undo = doc.UndoCount;
        Type(e, "AR", "R", "2", "3", "10", "-5");
        Assert.True(e.IsIdle);
        var centers = doc.State.Entities.Values.OfType<CircleEntity>().Select(x => x.Center).ToHashSet();
        Assert.Equal(6, centers.Count);
        Assert.Contains(new Point2(-10, 10), centers);
        Assert.Contains(new Point2(-5, 0), centers);
        Assert.Equal(undo + 1, doc.UndoCount);
    }

    [Fact]
    public void Polar_array_full_circle_rotates_items()
    {
        var (e, doc) = Create();
        var l = Line(doc, 10, 0, 12, 0);
        e.Selection.Add([l.Id]);
        Type(e, "ARRAY", "P", "0,0", "4", "");
        var lines = doc.State.Entities.Values.OfType<LineEntity>().ToList();
        Assert.Equal(4, lines.Count);
        Assert.Contains(lines, x => x.Start.DistanceTo(new Point2(0, 10)) < Eps && x.End.DistanceTo(new Point2(0, 12)) < Eps);
        Assert.Contains(lines, x => x.Start.DistanceTo(new Point2(0, -10)) < Eps);
    }

    [Fact]
    public void Polar_array_partial_fill_spreads_items_inclusive()
    {
        var (e, doc) = Create();
        var p = Seed(doc, new PointEntity(EntityId.New(), LayerId.Zero, new Point2(10, 0)));
        e.Selection.Add([p.Id]);
        Type(e, "AR", "P", "0,0", "3", "90");
        var pts = doc.State.Entities.Values.OfType<PointEntity>().Select(x => x.Location).ToList();
        Assert.Equal(3, pts.Count);
        Assert.Contains(pts, x => x.DistanceTo(new Point2(0, 10)) < Eps);
        Assert.Contains(pts, x => x.DistanceTo(new Point2(10 * Math.Cos(Math.PI / 4), 10 * Math.Sin(Math.PI / 4))) < Eps);
    }

    [Fact]
    public void Array_rejects_bad_counts_and_limits()
    {
        var (e, doc) = Create();
        var l = Line(doc, 0, 0, 1, 0);
        e.Selection.Add([l.Id]);
        Type(e, "AR", "R", "2.5");
        Assert.Single(doc.State.Entities);
        Type(e, "200", "200"); // 40 000 > limit
        Assert.False(e.IsIdle);
        Assert.Contains("limited", e.History[^1].Text, StringComparison.Ordinal);
        Type(e, "1", "0"); // zero row spacing
        Assert.Contains("zero", e.History[^1].Text, StringComparison.Ordinal);
        e.Cancel();
        Assert.Single(doc.State.Entities);
    }

    // ---------------------------------------------------------------- BREAK

    [Fact]
    public void Break_line_between_two_points_leaves_two_pieces()
    {
        var (e, doc) = Create();
        var l = Line(doc, 0, 0, 10, 0);
        var undo = doc.UndoCount;
        e.SubmitText("BR");
        e.SubmitPoint(new Point2(3, 0.1));
        e.SubmitPoint(new Point2(6, -0.1));
        Assert.True(e.IsIdle);
        var lines = doc.State.Entities.Values.OfType<LineEntity>().ToList();
        Assert.Equal(2, lines.Count);
        var first = (LineEntity)doc.State.Entities[l.Id];
        Close(new Point2(3, 0), first.End);
        Assert.Contains(lines, x => x.Id != l.Id && x.Start.DistanceTo(new Point2(6, 0)) < Eps);
        Assert.Equal(undo + 1, doc.UndoCount);
    }

    [Fact]
    public void Break_at_same_point_splits_without_gap()
    {
        var (e, doc) = Create();
        Line(doc, 0, 0, 10, 0);
        e.SubmitText("BREAK");
        e.SubmitPoint(new Point2(4, 0));
        e.SubmitText("@");
        Assert.Equal(2, doc.State.Entities.Count);
    }

    [Fact]
    public void Break_with_first_option_and_circle_becomes_arc()
    {
        var (e, doc) = Create();
        var c = Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 5));
        e.SubmitText("BR");
        e.SubmitPoint(new Point2(0, -5));
        e.SubmitText("F");
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(0, 5)); // remove the CCW quarter from (5,0) to (0,5)
        var arc = Assert.IsType<ArcEntity>(doc.State.Entities[c.Id]);
        Close(new Point2(0, 5), arc.StartPoint);
        Close(new Point2(5, 0), arc.EndPoint);
        Assert.Equal(1.5 * Math.PI, arc.Sweep, 1e-9);
    }

    [Fact]
    public void Break_refuses_points_and_end_breaks()
    {
        var (e, doc) = Create();
        Seed(doc, new PointEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0)));
        Line(doc, 10, 0, 20, 0);
        e.SubmitText("BR");
        e.SubmitPoint(new Point2(0, 0));
        Assert.Contains("cannot be broken", e.History[^1].Text, StringComparison.Ordinal);
        e.SubmitPoint(new Point2(10, 0));
        e.SubmitText("@");
        Assert.Contains("changes nothing", e.History[^1].Text, StringComparison.Ordinal);
        e.Cancel();
        Assert.Equal(2, doc.State.Entities.Count);
    }

    // ---------------------------------------------------------------- EXPLODE

    [Fact]
    public void Explode_polyline_into_lines_and_arcs_keeping_layer_and_colour()
    {
        var (e, doc) = Create();
        var pl = Seed(doc, new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, 0)), new(new Point2(10, 0), 1), new(new Point2(10, 10))], false)
        { Color = CadColor.FromRgb(255, 0, 0) });
        var other = Line(doc, 50, 0, 60, 0);
        e.Selection.Add([pl.Id, other.Id]);
        Type(e, "X");
        Assert.True(e.IsIdle);
        Assert.False(doc.State.Entities.ContainsKey(pl.Id));
        Assert.Single(doc.State.Entities.Values.OfType<ArcEntity>());
        var parts = doc.State.Entities.Values.Where(x => x.Id != other.Id).ToList();
        Assert.Equal(2, parts.Count);
        Assert.All(parts, p => Assert.Equal(CadColor.FromRgb(255, 0, 0), p.Color));
        var arc = parts.OfType<ArcEntity>().Single();
        Close(new Point2(10, 0), arc.StartPoint);
        Close(new Point2(10, 10), arc.EndPoint);
        Assert.Contains("1 could not", e.History[^1].Text, StringComparison.Ordinal);
        Type(e, "U");
        Assert.True(doc.State.Entities.ContainsKey(pl.Id));
        Assert.Equal(2, doc.State.Entities.Count);
    }
}
