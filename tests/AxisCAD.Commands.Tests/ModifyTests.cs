using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>G-05: TRIM, EXTEND, OFFSET, FILLET, CHAMFER — known coordinates, kept side, radius, atomic failure.</summary>
public class ModifyTests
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

    private static void Close(Point2 expected, Point2 actual)
    {
        Assert.Equal(expected.X, actual.X, Eps);
        Assert.Equal(expected.Y, actual.Y, Eps);
    }

    // ---------------------------------------------------------------- TRIM

    [Fact]
    public void Trim_line_end_at_crossing_boundary()
    {
        var (e, doc) = Create();
        var target = Line(doc, 0, 0, 10, 0);
        Line(doc, 6, -5, 6, 5);
        e.SubmitText("TR");
        e.SubmitText("");          // all objects are boundaries
        e.SubmitPoint(new Point2(8, 0));
        e.SubmitText("");
        var t = (LineEntity)doc.State.Entities[target.Id];
        Assert.Equal(new Point2(0, 0), t.Start);
        Close(new Point2(6, 0), t.End);
        Assert.True(e.IsIdle);
    }

    [Fact]
    public void Trim_middle_splits_into_two_lines_with_original_id_first()
    {
        var (e, doc) = Create();
        var target = Line(doc, 0, 0, 10, 0);
        Line(doc, 3, -5, 3, 5);
        Line(doc, 7, -5, 7, 5);
        e.SubmitText("TRIM");
        e.SubmitText("");
        e.SubmitPoint(new Point2(5, 0));
        var lines = doc.State.Entities.Values.OfType<LineEntity>().Where(l => l.Start.Y == 0 && l.End.Y == 0).ToList();
        Assert.Equal(2, lines.Count);
        var first = (LineEntity)doc.State.Entities[target.Id];
        Close(new Point2(3, 0), first.End);
        Assert.Contains(lines, l => l.Id != target.Id && l.Start.DistanceTo(new Point2(7, 0)) < Eps && l.End == new Point2(10, 0));
    }

    [Fact]
    public void Trim_circle_between_two_crossings_leaves_an_arc()
    {
        var (e, doc) = Create();
        var circle = Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 5));
        Line(doc, -10, 0, 10, 0);
        e.SubmitText("TR");
        e.SubmitText("");
        e.SubmitPoint(new Point2(0, 5)); // remove the top half
        var arc = Assert.IsType<ArcEntity>(doc.State.Entities[circle.Id]);
        Assert.Equal(Math.PI, arc.StartAngle, 9);
        Assert.Equal(Math.PI, arc.Sweep, 9);
        Assert.True(arc.MidPoint.DistanceTo(new Point2(0, -5)) < 1e-9);
    }

    [Fact]
    public void Trim_closed_polyline_with_two_crossings_opens_it()
    {
        var square = new PolylineEntity(EntityId.New(), LayerId.Zero,
        [
            new PolylineVertex(new Point2(0, 0)), new PolylineVertex(new Point2(10, 0)),
            new PolylineVertex(new Point2(10, 10)), new PolylineVertex(new Point2(0, 10)),
        ], true);
        var boundary = Curve2.Segment(new Point2(5, -5), new Point2(5, 15));
        var result = ModifyGeometry.Trim(square, new Point2(10, 5), [boundary], Tolerance.Default, out var error);
        Assert.Null(error);
        var pl = Assert.IsType<PolylineEntity>(Assert.Single(result!.Kept));
        Assert.False(pl.IsClosed);
        Assert.Equal(new Point2(5, 10), pl.Vertices[0].Position);
        Assert.Equal(new Point2(5, 0), pl.Vertices[^1].Position);
        Assert.Equal(20, pl.Length, 9); // (5,10)->(0,10)->(0,0)->(5,0) = 5 + 10 + 5
    }

    [Fact]
    public void Trim_without_crossing_reports_and_changes_nothing()
    {
        var (e, doc) = Create();
        Line(doc, 0, 0, 10, 0);
        Line(doc, 0, 5, 10, 5); // parallel, never crosses
        var before = doc.State;
        e.SubmitText("TR");
        e.SubmitText("");
        e.SubmitPoint(new Point2(5, 0));
        Assert.Same(before, doc.State);
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
    }

    [Fact]
    public void Coincident_boundary_is_not_a_cut()
    {
        var target = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        var overlap = Curve2.Segment(new Point2(2, 0), new Point2(4, 0));
        Assert.Null(ModifyGeometry.Trim(target, new Point2(3, 0), [overlap], Tolerance.Default, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Locked_layer_is_a_boundary_but_cannot_be_trimmed()
    {
        var (e, doc) = Create();
        LayerEdits.Create(doc, "Locked", out var locked);
        var lockedLine = Seed(doc, new LineEntity(EntityId.New(), locked, new Point2(5, -5), new Point2(5, 5)));
        var target = Line(doc, 0, 0, 10, 0);
        LayerEdits.SetLocked(doc, locked, true);
        e.SubmitText("TR");
        e.SubmitText("");
        e.SubmitPoint(new Point2(5, 3)); // pick the locked line
        Assert.Contains("locked", e.History[^1].Text, StringComparison.Ordinal);
        e.SubmitPoint(new Point2(8, 0)); // trim the target against the locked boundary
        Close(new Point2(5, 0), ((LineEntity)doc.State.Entities[target.Id]).End);
        Assert.Equal(lockedLine, doc.State.Entities[lockedLine.Id]);
    }

    [Fact]
    public void Trim_undo_option_reverses_only_the_last_pick()
    {
        var (e, doc) = Create();
        var a = Line(doc, 0, 0, 10, 0);
        var b = Line(doc, 0, 2, 10, 2);
        Line(doc, 5, -5, 5, 5);
        e.SubmitText("TR");
        e.SubmitText("");
        e.SubmitPoint(new Point2(8, 0));
        e.SubmitPoint(new Point2(8, 2));
        e.SubmitText("U");
        Assert.Equal(new Point2(10, 2), ((LineEntity)doc.State.Entities[b.Id]).End);
        Close(new Point2(5, 0), ((LineEntity)doc.State.Entities[a.Id]).End);
    }

    // ---------------------------------------------------------------- EXTEND

    [Fact]
    public void Extend_line_and_arc_to_boundary()
    {
        var (e, doc) = Create();
        var line = Line(doc, 0, 0, 4, 0);
        Line(doc, 10, -20, 10, 20);
        e.SubmitText("EX");
        e.SubmitText("");
        e.SubmitPoint(new Point2(3, 0));
        Assert.Equal(new Point2(10, 0), ((LineEntity)doc.State.Entities[line.Id]).End);

        // Quarter arc radius 10 from 0 to 90 degrees, extended at its start down to y = -5.
        var arc = ArcEntity.Create(EntityId.New(), LayerId.Zero, new Arc2(new Point2(0, 0), 10, 0, Math.PI / 2));
        var boundary = Curve2.Segment(new Point2(-20, -5), new Point2(20, -5));
        var extended = (ArcEntity)ModifyGeometry.Extend(arc, arc.StartPoint, [boundary], Tolerance.Default, out _)!;
        Assert.Equal(-Math.PI / 6, Angles.NormalizeSigned(extended.StartAngle), 9);
        Assert.Equal(Math.PI / 2 + (Math.PI / 6), extended.Sweep, 9);
    }

    [Fact]
    public void Extend_picks_nearer_end_and_rejects_closed_objects()
    {
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(4, 0));
        var walls = new[] { Curve2.Segment(new Point2(-3, -5), new Point2(-3, 5)), Curve2.Segment(new Point2(9, -5), new Point2(9, 5)) };
        var atStart = (LineEntity)ModifyGeometry.Extend(line, new Point2(0.5, 0), walls, Tolerance.Default, out _)!;
        Assert.Equal(new Point2(-3, 0), atStart.Start);
        Assert.Equal(new Point2(4, 0), atStart.End);
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 1);
        Assert.Null(ModifyGeometry.Extend(circle, new Point2(1, 0), walls, Tolerance.Default, out var error));
        Assert.Contains("closed", error, StringComparison.Ordinal);
        Assert.Null(ModifyGeometry.Extend(line, new Point2(3.9, 0), [Curve2.Segment(new Point2(2, -1), new Point2(2, 1))], Tolerance.Default, out _));
    }

    [Fact]
    public void Extend_polyline_last_segment()
    {
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new PolylineVertex(new Point2(0, 0)), new PolylineVertex(new Point2(5, 0)), new PolylineVertex(new Point2(5, 3))], false);
        var r = (PolylineEntity)ModifyGeometry.Extend(pl, new Point2(5, 2.9), [Curve2.Segment(new Point2(-10, 8), new Point2(10, 8))], Tolerance.Default, out _)!;
        Assert.Equal(new Point2(5, 8), r.Vertices[2].Position);
        Assert.Equal(new Point2(5, 0), r.Vertices[1].Position);
    }

    // ---------------------------------------------------------------- OFFSET

    [Fact]
    public void Offset_line_circle_arc_by_side()
    {
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        var up = (LineEntity)ModifyGeometry.Offset(line, 2, new Point2(5, 1), Tolerance.Default, out _)!;
        Assert.Equal(new Point2(0, 2), up.Start);
        Assert.NotEqual(line.Id, up.Id);
        var down = (LineEntity)ModifyGeometry.Offset(line, 2, new Point2(5, -1), Tolerance.Default, out _)!;
        Assert.Equal(new Point2(10, -2), down.End);

        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 5);
        Assert.Equal(3, ((CircleEntity)ModifyGeometry.Offset(circle, 2, new Point2(1, 0), Tolerance.Default, out _)!).Radius);
        Assert.Equal(7, ((CircleEntity)ModifyGeometry.Offset(circle, 2, new Point2(9, 0), Tolerance.Default, out _)!).Radius);
        Assert.Null(ModifyGeometry.Offset(circle, 6, new Point2(1, 0), Tolerance.Default, out var error));
        Assert.Contains("radius", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Offset_closed_rectangle_outward_and_inward_with_mitred_corners()
    {
        var rect = new PolylineEntity(EntityId.New(), LayerId.Zero,
        [
            new PolylineVertex(new Point2(0, 0)), new PolylineVertex(new Point2(12, 0)),
            new PolylineVertex(new Point2(12, 14)), new PolylineVertex(new Point2(0, 14)),
        ], true);
        var outer = (PolylineEntity)ModifyGeometry.Offset(rect, 1, new Point2(-0.5, 7), Tolerance.Default, out _)!;
        Assert.Equal(new Point2(-1, -1), outer.Vertices[0].Position);
        Assert.Equal(new Point2(13, 15), outer.Vertices[2].Position);
        Assert.True(outer.IsClosed);
        var inner = (PolylineEntity)ModifyGeometry.Offset(rect, 1, new Point2(6, 7), Tolerance.Default, out _)!;
        Assert.Equal(10 * 12, inner.SignedArea!.Value, 9);
        Assert.Null(ModifyGeometry.Offset(rect, 8, new Point2(6, 7), Tolerance.Default, out var error)); // collapses
        Assert.NotNull(error);
    }

    [Fact]
    public void Offset_polyline_with_arc_segment_keeps_tangency()
    {
        // Line, semicircle (r = 5) turning left, line back: a "U" lying on its side.
        var u = new PolylineEntity(EntityId.New(), LayerId.Zero,
        [
            new PolylineVertex(new Point2(0, 0)), new PolylineVertex(new Point2(10, 0), 1),
            new PolylineVertex(new Point2(10, 10)), new PolylineVertex(new Point2(0, 10)),
        ], false);
        var outside = (PolylineEntity)ModifyGeometry.Offset(u, 1, new Point2(5, -1), Tolerance.Default, out var error)!;
        Assert.Null(error);
        Assert.Equal(4, outside.Vertices.Length);
        Close(new Point2(0, -1), outside.Vertices[0].Position);
        Close(new Point2(10, -1), outside.Vertices[1].Position);
        Close(new Point2(10, 11), outside.Vertices[2].Position);
        Assert.Equal(1, outside.Vertices[1].Bulge, 9); // still a semicircle, radius 6
    }

    [Fact]
    public void Offset_command_repeats_and_remembers_distance()
    {
        var (e, doc) = Create();
        Line(doc, 0, 0, 10, 0);
        e.SubmitText("O");
        e.SubmitText("2.5");
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(5, 3));
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(5, -3));
        e.SubmitText("");
        Assert.True(e.IsIdle);
        Assert.Equal(3, doc.State.Entities.Count);
        Assert.Equal(2.5, e.Drafting.OffsetDistance);
        e.SubmitText("O");
        e.SubmitText(""); // keep 2.5
        Assert.Contains("Select object", e.Prompt.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- FILLET / CHAMFER

    [Fact]
    public void Fillet_two_lines_with_radius_creates_tangent_arc()
    {
        var (e, doc) = Create();
        var h = Line(doc, 0, 0, 10, 0);
        var v = Line(doc, 12, 2, 12, 10); // does not reach the corner (12,0): will be extended
        e.SubmitText("F");
        e.SubmitText("R");
        e.SubmitText("2");
        e.SubmitPoint(new Point2(3, 0));
        e.SubmitPoint(new Point2(12, 8));
        Assert.True(e.IsIdle);
        var hh = (LineEntity)doc.State.Entities[h.Id];
        var vv = (LineEntity)doc.State.Entities[v.Id];
        Close(new Point2(10, 0), hh.End);
        Close(new Point2(12, 2), vv.Start);
        var arc = doc.State.Entities.Values.OfType<ArcEntity>().Single();
        Close(new Point2(10, 2), arc.Center);
        Assert.Equal(2, arc.Radius, 9);
        Assert.Equal(Math.PI / 2, arc.Sweep, 9);
        Assert.Equal(3, doc.UndoCount); // two seed lines + one fillet transaction
    }

    [Fact]
    public void Fillet_zero_radius_makes_sharp_corner_and_keeps_picked_sides()
    {
        var (e, doc) = Create();
        var h = Line(doc, -5, 0, 10, 0);  // crosses past the corner
        var v = Line(doc, 3, -5, 3, 10);
        e.SubmitText("FILLET");
        e.SubmitPoint(new Point2(8, 0));   // keep the right part
        e.SubmitPoint(new Point2(3, 8));   // keep the upper part
        Assert.Equal(new Point2(3, 0), ((LineEntity)doc.State.Entities[h.Id]).Start);
        Assert.Equal(new Point2(10, 0), ((LineEntity)doc.State.Entities[h.Id]).End);
        Assert.Equal(new Point2(3, 0), ((LineEntity)doc.State.Entities[v.Id]).Start);
        Assert.Equal(2, doc.State.Entities.Count);
    }

    [Fact]
    public void Fillet_rejects_parallel_and_oversized_radius_atomically()
    {
        var (e, doc) = Create();
        Line(doc, 0, 0, 10, 0);
        Line(doc, 0, 5, 10, 5);
        var before = doc.State;
        e.SubmitText("F");
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(5, 5));
        Assert.Same(before, doc.State);
        Assert.Contains("parallel", e.History[^1].Text, StringComparison.Ordinal);

        var (e2, doc2) = Create();
        Line(doc2, 0, 0, 3, 0);
        Line(doc2, 4, 1, 4, 10);
        var before2 = doc2.State;
        e2.SubmitText("F");
        e2.SubmitText("R");
        e2.SubmitText("50");
        e2.SubmitPoint(new Point2(1, 0));
        e2.SubmitPoint(new Point2(4, 5));
        Assert.Same(before2, doc2.State);
        Assert.Contains("too large", e2.History[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Chamfer_two_lines_and_no_trim_mode()
    {
        var (e, doc) = Create();
        var h = Line(doc, 0, 0, 10, 0);
        var v = Line(doc, 10, 0, 10, 10);
        e.SubmitText("CHA");
        e.SubmitText("D");
        e.SubmitText("2");
        e.SubmitText("3");
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(10, 5));
        Close(new Point2(8, 0), ((LineEntity)doc.State.Entities[h.Id]).End);
        Close(new Point2(10, 3), ((LineEntity)doc.State.Entities[v.Id]).Start);
        var bevel = doc.State.Entities.Values.OfType<LineEntity>().Single(l => l.Id != h.Id && l.Id != v.Id);
        Close(new Point2(8, 0), bevel.Start);
        Close(new Point2(10, 3), bevel.End);

        var (e2, doc2) = Create();
        var a = Line(doc2, 0, 0, 10, 0);
        Line(doc2, 10, 0, 10, 10);
        e2.SubmitText("CHA");
        e2.SubmitText("N");
        e2.SubmitText("D");
        e2.SubmitText("1");
        e2.SubmitText("");
        e2.SubmitPoint(new Point2(5, 0));
        e2.SubmitPoint(new Point2(10, 5));
        Assert.Equal(a, doc2.State.Entities[a.Id]); // untouched
        Assert.Equal(3, doc2.State.Entities.Count);
    }

    [Fact]
    public void Fillet_rectangle_polyline_corner()
    {
        var (e, doc) = Create();
        var rect = Seed(doc, new PolylineEntity(EntityId.New(), LayerId.Zero,
        [
            new PolylineVertex(new Point2(0, 0)), new PolylineVertex(new Point2(10, 0)),
            new PolylineVertex(new Point2(10, 10)), new PolylineVertex(new Point2(0, 10)),
        ], true));
        e.SubmitText("F");
        e.SubmitText("R");
        e.SubmitText("2");
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(10, 5));
        var pl = (PolylineEntity)doc.State.Entities[rect.Id];
        Assert.Equal(5, pl.Vertices.Length);
        Close(new Point2(8, 0), pl.Vertices[1].Position);
        Close(new Point2(10, 2), pl.Vertices[2].Position);
        Assert.Equal(Math.Tan(Math.PI / 8), pl.Vertices[1].Bulge, 12);
        Assert.Equal(100 - 4 + Math.PI, pl.SignedArea!.Value, 9); // corner square 2x2 replaced by quarter disc
    }

    [Fact]
    public void Fillet_closing_corner_of_closed_polyline_and_non_adjacent_rejected()
    {
        var (e, doc) = Create();
        var rect = Seed(doc, new PolylineEntity(EntityId.New(), LayerId.Zero,
        [
            new PolylineVertex(new Point2(0, 0)), new PolylineVertex(new Point2(10, 0)),
            new PolylineVertex(new Point2(10, 10)), new PolylineVertex(new Point2(0, 10)),
        ], true));
        e.SubmitText("CHA");
        e.SubmitText("D");
        e.SubmitText("1");
        e.SubmitText("");
        e.SubmitPoint(new Point2(0, 5));   // closing segment (0,10)->(0,0)
        e.SubmitPoint(new Point2(5, 0));   // first segment
        var pl = (PolylineEntity)doc.State.Entities[rect.Id];
        Assert.Equal(5, pl.Vertices.Length);
        Assert.Equal(100 - 0.5, pl.SignedArea!.Value, 9);

        var before = doc.State;
        e.SubmitText("CHA");
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(5, 10)); // opposite sides
        Assert.Same(before, doc.State);
        Assert.Contains("adjacent", e.History[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Fillet_refuses_unsupported_objects()
    {
        var (e, doc) = Create();
        Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 5));
        e.SubmitText("F");
        e.SubmitPoint(new Point2(5, 0));
        Assert.Contains("supports lines", e.History[^1].Text, StringComparison.Ordinal);
    }
}
