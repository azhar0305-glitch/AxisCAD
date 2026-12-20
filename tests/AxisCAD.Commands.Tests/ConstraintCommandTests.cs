using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-054 through the command engine: GC*, DIMCONSTRAINT, PARAMETERS, DELCONSTRAINT, AUTOCONSTRAIN, CONSTRAINTBAR.</summary>
public class ConstraintCommandTests
{
    private const double Eps = 1e-6;

    private static (CommandEngine Engine, CadDocument Doc) Create()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.25 }, doc);
    }

    private static T Seed<T>(CadDocument doc, T entity) where T : Entity
    {
        using var tx = doc.BeginTransaction("seed");
        tx.Add(entity);
        tx.Commit();
        return entity;
    }

    private static LineEntity Line(double x0, double y0, double x1, double y1) => new(EntityId.New(), LayerId.Zero, new Point2(x0, y0), new Point2(x1, y1));

    private static T Get<T>(CadDocument doc, Entity e) where T : Entity => (T)doc.State.Entities[e.Id];

    private static void Near(Point2 expected, Point2 actual) => Assert.True(expected.DistanceTo(actual) < Eps, $"expected {expected}, got {actual}");

    private static string LastMessage(CommandEngine e) => e.History[^1].Text;

    private static bool HasError(CommandEngine e) => e.History.Any(m => m.Kind == CommandMessageKind.Error);

    [Fact]
    public void Horizontal_and_coincident_by_picking()
    {
        var (e, doc) = Create();
        var a = Seed(doc, Line(0, 0, 10, 1));
        var b = Seed(doc, Line(10.4, 0.6, 12, 8));

        e.SubmitText("GCHORIZONTAL");
        e.SubmitPoint(new Point2(5, 0.5));
        Assert.True(e.IsIdle);
        var la = Get<LineEntity>(doc, a);
        Assert.Equal(la.Start.Y, la.End.Y, 9);
        Assert.Contains("degrees of freedom", LastMessage(e), StringComparison.Ordinal);

        // The nearest ends are used; the first object picked stays.
        e.SubmitText("GCCOINCIDENT");
        e.SubmitPoint(new Point2(9.5, Get<LineEntity>(doc, a).End.Y));
        e.SubmitPoint(new Point2(10.45, 0.9));
        Assert.True(e.IsIdle);
        Near(Get<LineEntity>(doc, a).End, Get<LineEntity>(doc, b).Start);
        Assert.Equal(2, doc.State.Constraints.Count);
        Assert.False(HasError(e));

        // Saying the same thing twice over-constrains: refused, nothing changes.
        var before = doc.State;
        e.SubmitText("GCHORIZONTAL");
        e.SubmitPoint(new Point2(5, Get<LineEntity>(doc, a).Start.Y));
        Assert.True(HasError(e));
        Assert.Contains("over-constrain", e.History.Last(m => m.Kind == CommandMessageKind.Error).Text, StringComparison.Ordinal);
        Assert.Same(before, doc.State);
    }

    [Fact]
    public void The_geomconstraint_menu_and_point_on_object()
    {
        var (e, doc) = Create();
        var a = Seed(doc, Line(0, 0, 10, 0));
        var b = Seed(doc, Line(0, 5, 10, 7));
        var circle = Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(30, 0), 4));
        var c = Seed(doc, Line(40, 0, 45, 3));

        e.SubmitText("GC");
        e.SubmitText("PA");
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(5, 6));
        Assert.True(e.IsIdle);
        var lb = Get<LineEntity>(doc, b);
        Assert.Equal(0, (lb.End - lb.Start).Cross(new Vector2(1, 0)) / lb.Length, 7);
        Near(new Point2(0, 0), Get<LineEntity>(doc, a).Start); // the first line stays

        // Coincident, Object: the start of c on the circle.
        e.SubmitText("GCCOINCIDENT");
        e.SubmitPoint(new Point2(40.1, 0.06));
        e.SubmitText("O");
        e.SubmitPoint(new Point2(34, 0));
        Assert.True(e.IsIdle);
        var moved = Get<CircleEntity>(doc, circle);
        Assert.Equal(moved.Radius, Get<LineEntity>(doc, c).Start.DistanceTo(moved.Center), 6);
        Near(new Point2(40, 0), Get<LineEntity>(doc, c).Start); // the first pick stays; the circle meets it
        Assert.Contains(doc.State.Constraints, k => k.Kind == ConstraintKind.PointOnObject);

        // A point is refused where a line is wanted.
        e.SubmitText("GCPERPENDICULAR");
        e.SubmitPoint(new Point2(34, 0));
        Assert.True(HasError(e));
        Assert.False(e.IsIdle);
        Assert.True(e.Cancel());
    }

    [Fact]
    public void Dimensional_constraints_and_parameters()
    {
        var (e, doc) = Create();
        var a = Seed(doc, Line(0, 0, 10, 0));
        var circle = Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(30, 0), 4));

        e.SubmitText("GCFIX");
        e.SubmitPoint(new Point2(0.1, 0));
        e.SubmitText("DCALIGNED");
        e.SubmitPoint(new Point2(0.1, 0));
        e.SubmitPoint(new Point2(9.9, 0));
        e.SubmitPoint(new Point2(5, -3));
        Assert.Contains("d1 = 10", e.Prompt.Message, StringComparison.Ordinal);
        e.SubmitText("25");
        Assert.True(e.IsIdle);
        Assert.Equal(25, Get<LineEntity>(doc, a).Length, 6);
        Near(Point2.Origin, Get<LineEntity>(doc, a).Start); // fixed

        // Enter keeps the measured radius.
        e.SubmitText("DCRADIUS");
        e.SubmitPoint(new Point2(34, 0));
        e.SubmitPoint(new Point2(36, 2));
        e.Enter();
        var radius = doc.State.Constraints.Single(k => k.Kind == ConstraintKind.Radius);
        Assert.Equal("d2", radius.Name);
        Assert.Equal(4, radius.Value, 9);

        // PARAMETERS lists, sets and renames.
        e.SubmitText("PAR");
        Assert.Contains(e.History, m => m.Text.Contains("d1 = 25", StringComparison.Ordinal));
        e.SubmitText("d1=30");
        Assert.Equal(30, Get<LineEntity>(doc, a).Length, 6);
        e.SubmitText("d2=6");
        Assert.Equal(6, Get<CircleEntity>(doc, circle).Radius, 6);
        e.SubmitText("d2=-1");
        Assert.True(HasError(e));
        e.SubmitText("R");
        e.SubmitText("d1");
        e.SubmitText("width");
        Assert.Contains(doc.State.Constraints, k => k.Name == "width");
        e.SubmitText("width=12");
        Assert.Equal(12, Get<LineEntity>(doc, a).Length, 6);
        e.Enter();
        Assert.True(e.IsIdle);

        // One undo step per change.
        Assert.True(doc.Undo());
        Assert.Equal(30, Get<LineEntity>(doc, a).Length, 6);
    }

    [Fact]
    public void An_angle_constraint_turns_the_second_line()
    {
        var (e, doc) = Create();
        var a = Seed(doc, Line(0, 0, 10, 0));
        var b = Seed(doc, Line(0, 0, 10, 4));
        e.SubmitText("DCON");
        e.SubmitText("AN");
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(5, 2));
        e.SubmitPoint(new Point2(8, 8));
        e.SubmitText("90");
        Assert.True(e.IsIdle);
        Assert.False(HasError(e));
        var la = Get<LineEntity>(doc, a);
        var lb = Get<LineEntity>(doc, b);
        Assert.Equal(0, (la.End - la.Start).Dot(lb.End - lb.Start) / (la.Length * lb.Length), 7);
        Assert.Equal(Math.PI / 2, doc.State.Constraints.Single().Value, 9);
    }

    [Fact]
    public void Delconstraint_removes_the_constraints_of_the_selection()
    {
        var (e, doc) = Create();
        var a = Seed(doc, Line(0, 0, 10, 1));
        var b = Seed(doc, Line(20, 0, 30, 1));
        e.SubmitText("GCHORIZONTAL");
        e.SubmitPoint(new Point2(5, 0.5));
        e.SubmitText("GCHORIZONTAL");
        e.SubmitPoint(new Point2(25, 0.5));
        Assert.Equal(2, doc.State.Constraints.Count);

        e.Selection.Add([a.Id]);
        e.SubmitText("DELCONSTRAINT");
        Assert.True(e.IsIdle);
        Assert.Single(doc.State.Constraints);
        Assert.Equal(b.Id, doc.State.Constraints[0].Refs[0].Entity);
        Near(Get<LineEntity>(doc, a).Start, new Point2(0, Get<LineEntity>(doc, a).Start.Y)); // objects stay put

        e.Selection.Clear();
        e.SubmitText("DELCONSTRAINT");
        e.SubmitText("A");
        Assert.Empty(doc.State.Constraints);
    }

    [Fact]
    public void Autoconstrain_finds_the_constraints_a_rectangle_meets()
    {
        var (e, doc) = Create();
        var lines = new[] { Line(0, 0, 10, 0), Line(10, 0, 10, 5), Line(10, 5, 0, 5), Line(0, 5, 0, 0) }.Select(l => Seed(doc, l)).ToList();
        var circle = Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(5, 8), 3)); // touches the top edge
        e.Selection.Add([.. lines.Select(l => l.Id), circle.Id]);
        e.SubmitText("AUTOCONSTRAIN");
        Assert.True(e.IsIdle);
        Assert.Equal(4, doc.State.Constraints.Count(k => k.Kind == ConstraintKind.Coincident));
        Assert.Equal(2, doc.State.Constraints.Count(k => k.Kind == ConstraintKind.Horizontal));
        Assert.Equal(2, doc.State.Constraints.Count(k => k.Kind == ConstraintKind.Vertical));
        Assert.Single(doc.State.Constraints, k => k.Kind == ConstraintKind.Tangent);

        // A second run adds nothing.
        var count = doc.State.Constraints.Count;
        e.Selection.Add([.. lines.Select(l => l.Id)]);
        e.SubmitText("AUTOCONSTRAIN");
        Assert.Equal(count, doc.State.Constraints.Count);

        // The rectangle keeps its shape when a corner is dragged with a grip-like edit.
        using (var tx = doc.BeginTransaction("move corner"))
        {
            tx.Replace(Get<LineEntity>(doc, lines[1]) with { End = new Point2(14, 7) });
            tx.Commit();
        }

        var top = Get<LineEntity>(doc, lines[2]);
        Assert.Equal(top.Start.Y, top.End.Y, 6);
        Near(Get<LineEntity>(doc, lines[1]).End, top.Start);

        // The inspector shows the constraints of an object.
        var rows = PropertyEditor.Describe(doc.State, [lines[0].Id]);
        Assert.Contains(rows, r => r.Label == "Constraint" && r.Value.StartsWith("Horizontal", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Label == "Constraint" && r.Value.StartsWith("Coincident (with 1 other object)", StringComparison.Ordinal));
    }

    [Fact]
    public void Constraintbar_shows_and_hides_the_markers()
    {
        var (e, _) = Create();
        Assert.True(e.Drafting.ShowConstraints);
        e.SubmitText("CONSTRAINTBAR");
        e.SubmitText("H");
        Assert.False(e.Drafting.ShowConstraints);
        e.SubmitText("CBAR");
        e.Enter();
        Assert.True(e.Drafting.ShowConstraints);
    }

    [Fact]
    public void Objects_on_locked_layers_are_refused()
    {
        var (e, doc) = Create();
        var a = Seed(doc, Line(0, 0, 10, 1));
        var b = Seed(doc, Line(10, 1, 12, 8));
        LayerEdits.SetLocked(doc, LayerId.Zero, true);

        e.SubmitText("GCHORIZONTAL");
        e.SubmitPoint(new Point2(5, 0.5));
        Assert.True(HasError(e)); // a locked object cannot be picked
        Assert.Empty(doc.State.Constraints);
        Assert.Equal(1, Get<LineEntity>(doc, a).End.Y, 9);
        Assert.NotNull(Get<LineEntity>(doc, b));
    }
}
