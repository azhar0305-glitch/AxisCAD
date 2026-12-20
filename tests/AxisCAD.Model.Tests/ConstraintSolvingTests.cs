using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

/// <summary>D-054: constraints are kept true by every commit; edited values are held and the rest follows.</summary>
public class ConstraintSolvingTests
{
    private const double Eps = 1e-7;

    private static LineEntity Line(double x0, double y0, double x1, double y1) => new(EntityId.New(), LayerId.Zero, new Point2(x0, y0), new Point2(x1, y1));

    private static GeometryRef Obj(Entity e) => new(e.Id, GeometryPart.Object);

    private static GeometryRef Start(Entity e) => new(e.Id, GeometryPart.Start);

    private static GeometryRef End(Entity e) => new(e.Id, GeometryPart.End);

    private static Constraint C(ConstraintKind kind, params GeometryRef[] refs) => new(ConstraintId.New(), kind, [.. refs]);

    private static Constraint Dim(DrawingState s, ConstraintKind kind, double value, params GeometryRef[] refs) =>
        C(kind, refs) with { Value = value, Name = ConstraintSolving.NextName(s), Location = Point2.Origin };

    private static CadDocument Doc(params Entity[] entities)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using var tx = doc.BeginTransaction("seed");
        foreach (var e in entities)
        {
            tx.Add(e);
        }

        tx.Commit();
        return doc;
    }

    private static void Add(CadDocument doc, params Constraint[] constraints)
    {
        using var tx = doc.BeginTransaction("constrain");
        tx.Update(s => s with { Constraints = s.Constraints.AddRange(constraints) });
        tx.Commit();
    }

    private static T Get<T>(CadDocument doc, Entity e) where T : Entity => (T)doc.State.Entities[e.Id];

    private static void Near(Point2 expected, Point2 actual) => Assert.True(expected.DistanceTo(actual) < Eps, $"expected {expected}, got {actual}");

    [Fact]
    public void Adding_a_constraint_moves_the_second_object_to_the_first()
    {
        var a = Line(0, 0, 10, 0);
        var b = Line(10.5, 1, 20, 5);
        var doc = Doc(a, b);
        Add(doc, C(ConstraintKind.Coincident, End(a), Start(b)));
        Near(new Point2(10, 0), Get<LineEntity>(doc, a).End); // the first object stays
        Near(new Point2(10, 0), Get<LineEntity>(doc, b).Start);
        Near(new Point2(20, 5), Get<LineEntity>(doc, b).End);  // only the referenced end moved
        Assert.True(doc.Undo());
        Near(new Point2(10.5, 1), Get<LineEntity>(doc, b).Start); // one undo step
        Assert.Empty(doc.State.Constraints);
    }

    [Fact]
    public void Moving_one_object_drags_connected_ends_along()
    {
        var a = Line(0, 0, 10, 0);
        var b = Line(10, 0, 10, 10);
        var doc = Doc(a, b);
        Add(doc, C(ConstraintKind.Coincident, End(a), Start(b)), C(ConstraintKind.Horizontal, Obj(a)));
        using (var tx = doc.BeginTransaction("move"))
        {
            tx.Replace(Get<LineEntity>(doc, a).Transform(Transform2.Translation(new Vector2(5, 3))));
            tx.Commit();
        }

        Near(new Point2(15, 3), Get<LineEntity>(doc, a).End);
        Near(new Point2(15, 3), Get<LineEntity>(doc, b).Start);
        Near(new Point2(10, 10), Get<LineEntity>(doc, b).End);
        Assert.True(doc.Undo());
        Near(new Point2(10, 0), Get<LineEntity>(doc, b).Start);
    }

    [Fact]
    public void A_grip_on_a_horizontal_line_moves_its_other_end_up_too()
    {
        var a = Line(0, 0, 10, 0);
        var doc = Doc(a);
        Add(doc, C(ConstraintKind.Horizontal, Obj(a)));
        using (var tx = doc.BeginTransaction("grip"))
        {
            tx.Replace(Get<LineEntity>(doc, a) with { End = new Point2(12, 4) });
            tx.Commit();
        }

        Near(new Point2(12, 4), Get<LineEntity>(doc, a).End); // where it was put
        Near(new Point2(0, 4), Get<LineEntity>(doc, a).Start);
    }

    [Fact]
    public void A_rectangle_of_four_lines_stays_a_rectangle_when_a_dimension_changes()
    {
        Entity[] l = [Line(0, 0, 10, 0), Line(10, 0, 10, 5), Line(10, 5, 0, 5), Line(0, 5, 0, 0)];
        var doc = Doc(l);
        var constraints = new List<Constraint>
        {
            C(ConstraintKind.Fix, Start(l[0])) with { Values = [0, 0] },
            C(ConstraintKind.Horizontal, Obj(l[0])),
            C(ConstraintKind.Horizontal, Obj(l[2])),
            C(ConstraintKind.Vertical, Obj(l[1])),
            C(ConstraintKind.Vertical, Obj(l[3])),
        };
        for (var i = 0; i < 4; i++)
        {
            constraints.Add(C(ConstraintKind.Coincident, End(l[i]), Start(l[(i + 1) % 4])));
        }

        Add(doc, [.. constraints]);
        var width = Dim(doc.State, ConstraintKind.Distance, 10, Start(l[0]), End(l[0]));
        Add(doc, width);
        Assert.Equal(1, ConstraintSolving.FreedomAround(doc.State, l[0].Id)); // the height is still free

        using (var tx = doc.BeginTransaction("Change d1"))
        {
            tx.Update(s => s with { Constraints = s.Constraints.Replace(width, width with { Value = 25 }) });
            tx.Commit();
        }

        Near(new Point2(0, 0), Get<LineEntity>(doc, l[0]).Start);
        Near(new Point2(25, 0), Get<LineEntity>(doc, l[0]).End);
        Near(new Point2(25, 5), Get<LineEntity>(doc, l[2]).Start);
        Near(new Point2(0, 5), Get<LineEntity>(doc, l[3]).Start);
    }

    [Fact]
    public void Tangent_concentric_equal_and_radius()
    {
        var line = Line(-10, 6, 10, 6);
        var c1 = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 5);
        var c2 = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(1, 1), 2);
        var arc = new ArcEntity(EntityId.New(), LayerId.Zero, new Point2(30, 0), 3, 0, Math.PI);
        var doc = Doc(line, c1, c2, arc);
        Add(doc, C(ConstraintKind.Horizontal, Obj(line)), C(ConstraintKind.Tangent, Obj(line), Obj(c1)) with { Sense = -1 });
        // The line, named first, stays; the circle meets it (by moving and growing as little as possible).
        Assert.Equal(6, Get<LineEntity>(doc, line).Start.Y, 7);
        Assert.Equal(Get<CircleEntity>(doc, c1).Radius, Math.Abs(6 - Get<CircleEntity>(doc, c1).Center.Y), 7);

        Add(doc, C(ConstraintKind.Concentric, Obj(c1), Obj(c2)), C(ConstraintKind.Equal, Obj(c1), Obj(arc)));
        Near(Get<CircleEntity>(doc, c1).Center, Get<CircleEntity>(doc, c2).Center);
        Assert.Equal(Get<CircleEntity>(doc, c1).Radius, Get<ArcEntity>(doc, arc).Radius, 7);

        var radius = Dim(doc.State, ConstraintKind.Radius, 8, Obj(c1));
        Add(doc, radius);
        Assert.Equal(8, Get<CircleEntity>(doc, c1).Radius, 7);
        Assert.Equal(8, Get<ArcEntity>(doc, arc).Radius, 7); // equal follows
        Assert.Equal(8, Math.Abs(Get<LineEntity>(doc, line).Start.Y - Get<CircleEntity>(doc, c1).Center.Y), 7); // still tangent
    }

    [Fact]
    public void Parallel_perpendicular_collinear_angle_and_point_on_object()
    {
        var a = Line(0, 0, 10, 0);
        var b = Line(0, 5, 10, 7);
        var c = Line(20, 1, 30, 9);
        var d = Line(40, 0.5, 50, 0.2);
        var p = new PointEntity(EntityId.New(), LayerId.Zero, new Point2(3, 2));
        var doc = Doc(a, b, c, d, p);
        Add(doc, C(ConstraintKind.Parallel, Obj(a), Obj(b)), C(ConstraintKind.Perpendicular, Obj(a), Obj(c)),
            C(ConstraintKind.Collinear, Obj(a), Obj(d)), C(ConstraintKind.PointOnObject, new GeometryRef(p.Id, GeometryPart.Location), Obj(b)));
        var lb = Get<LineEntity>(doc, b);
        var lc = Get<LineEntity>(doc, c);
        var ld = Get<LineEntity>(doc, d);
        Assert.Equal(lb.Start.Y, lb.End.Y, 7);
        Assert.Equal(lc.Start.X, lc.End.X, 7);
        Assert.Equal(0, ld.Start.Y, 7);
        Assert.Equal(0, ld.End.Y, 7);
        Assert.Equal(lb.Start.Y, Get<PointEntity>(doc, p).Location.Y, 7);

        var e = Line(0, 0, 5, 1);
        using (var tx = doc.BeginTransaction("add"))
        {
            tx.Add(e);
            tx.Commit();
        }

        Add(doc, Dim(doc.State, ConstraintKind.Angle, Math.PI / 6, Obj(a), Obj(e)));
        var le = Get<LineEntity>(doc, e);
        Assert.Equal(Math.PI / 6, Math.Atan2(le.End.Y - le.Start.Y, le.End.X - le.Start.X), 7);
    }

    [Fact]
    public void A_fixed_object_refuses_to_move_and_a_conflict_changes_nothing()
    {
        var a = Line(0, 0, 10, 0);
        var doc = Doc(a);
        Add(doc, C(ConstraintKind.Fix, Start(a)) with { Values = [0, 0] }, C(ConstraintKind.Fix, End(a)) with { Values = [10, 0] });
        using (var tx = doc.BeginTransaction("move"))
        {
            tx.Replace(Get<LineEntity>(doc, a).Transform(Transform2.Translation(new Vector2(1, 1))));
            var ex = Assert.Throws<TransactionException>(tx.Commit);
            Assert.Contains("hold these objects", ex.Message, StringComparison.Ordinal);
        }

        Near(new Point2(0, 0), Get<LineEntity>(doc, a).Start);
        Assert.False(doc.HasOpenTransaction);

        // A length that contradicts the two fixed ends cannot be added.
        using (var tx = doc.BeginTransaction("d1"))
        {
            tx.Update(s => s with { Constraints = s.Constraints.Add(Dim(s, ConstraintKind.Distance, 20, Start(a), End(a))) });
            var ex = Assert.Throws<TransactionException>(tx.Commit);
            Assert.Contains("cannot all be met", ex.Message, StringComparison.Ordinal);
        }

        Assert.Equal(2, doc.State.Constraints.Count);
    }

    [Fact]
    public void A_redundant_constraint_is_found_and_erasing_an_object_drops_its_constraints()
    {
        var a = Line(0, 0, 10, 0);
        var b = Line(0, 5, 10, 5);
        var doc = Doc(a, b);
        Add(doc, C(ConstraintKind.Horizontal, Obj(a)), C(ConstraintKind.Horizontal, Obj(b)));
        var parallel = C(ConstraintKind.Parallel, Obj(a), Obj(b));
        var with = doc.State with { Constraints = doc.State.Constraints.Add(parallel) };
        Assert.NotNull(ConstraintSolving.CheckRedundant(with, parallel));
        var distance = Dim(doc.State, ConstraintKind.Distance, 10, Start(a), End(a));
        Assert.Null(ConstraintSolving.CheckRedundant(doc.State with { Constraints = doc.State.Constraints.Add(distance) }, distance));

        using (var tx = doc.BeginTransaction("erase"))
        {
            tx.Remove(a.Id);
            tx.Commit();
        }

        var left = Assert.Single(doc.State.Constraints);
        Assert.Equal(b.Id, left.Refs[0].Entity);
    }

    [Fact]
    public void Polyline_vertices_and_segments_and_arc_ends_can_be_constrained()
    {
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero, [new(new Point2(0, 0)), new(new Point2(10, 1)), new(new Point2(12, 8))], false);
        var arc = new ArcEntity(EntityId.New(), LayerId.Zero, new Point2(20, 0), 4, 0, Math.PI / 2);
        var doc = Doc(pl, arc);
        Add(doc, C(ConstraintKind.Horizontal, new GeometryRef(pl.Id, GeometryPart.Segment, 0)),
            C(ConstraintKind.Coincident, new GeometryRef(pl.Id, GeometryPart.Vertex, 2), Start(arc)));
        var p = Get<PolylineEntity>(doc, pl);
        Assert.Equal(p.Vertices[0].Position.Y, p.Vertices[1].Position.Y, 7);
        Near(p.Vertices[2].Position, Get<ArcEntity>(doc, arc).Arc.StartPoint);
        Assert.Null(doc.State.Validate(Tolerance.Default));

        // A constraint on a vertex that no longer exists is dropped.
        using (var tx = doc.BeginTransaction("shorten"))
        {
            tx.Replace(p with { Vertices = p.Vertices.RemoveAt(2) });
            tx.Commit();
        }

        Assert.Single(doc.State.Constraints);
    }

    [Fact]
    public void Validation_refuses_bad_constraints()
    {
        var a = Line(0, 0, 10, 0);
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 3);
        var s = Doc(a, circle).State;
        Assert.NotNull((s with { Constraints = [C(ConstraintKind.Parallel, Obj(a), Obj(circle))] }).Validate(Tolerance.Default));
        Assert.NotNull((s with { Constraints = [C(ConstraintKind.Coincident, End(a), new GeometryRef(EntityId.New(), GeometryPart.Start))] }).Validate(Tolerance.Default));
        Assert.NotNull((s with { Constraints = [C(ConstraintKind.Radius, Obj(circle)) with { Value = 3, Name = "1bad", Location = Point2.Origin }] }).Validate(Tolerance.Default));
        var d1 = C(ConstraintKind.Radius, Obj(circle)) with { Value = 3, Name = "d1", Location = Point2.Origin };
        Assert.Null((s with { Constraints = [d1] }).Validate(Tolerance.Default));
        Assert.NotNull((s with { Constraints = [d1, d1 with { Id = ConstraintId.New() }] }).Validate(Tolerance.Default)); // same name twice
    }
}
