using AxisCAD.Commands.Edit;
using AxisCAD.Commands.Input;
using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>ELLIPSE command and ellipse support in transforms, TRIM/EXTEND/BREAK, OFFSET, snaps, grips and inspector.</summary>
public class EllipseCommandTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.25 }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static T Seed<T>(CadDocument doc, T entity) where T : Entity
    {
        using var tx = doc.BeginTransaction("seed");
        tx.Add(entity);
        tx.Commit();
        return entity;
    }

    private static EllipseEntity Ellipse(CadDocument doc, double a = 5, double ratio = 0.6) =>
        Seed(doc, EllipseEntity.Create(EntityId.New(), LayerId.Zero, Ellipse2.Full(Point2.Origin, new Vector2(a, 0), ratio)));

    private static void Close(Point2 expected, Point2 actual, double eps = Eps)
    {
        Assert.Equal(expected.X, actual.X, eps);
        Assert.Equal(expected.Y, actual.Y, eps);
    }

    [Fact]
    public void Ellipse_from_centre_axis_end_and_distance_is_one_step()
    {
        var (e, doc) = Create();
        var undo = doc.UndoCount;
        Type(e, "EL", "10,20", "@0,8", "3");
        Assert.True(e.IsIdle);
        var el = Assert.Single(doc.State.Entities.Values.OfType<EllipseEntity>());
        Close(new Point2(10, 20), el.Center);
        Assert.Equal(8, el.MajorRadius, Eps);
        Assert.Equal(3, el.MinorRadius, Eps);
        Assert.Equal(Math.PI / 2, el.Rotation, Eps);
        Assert.True(el.IsFull);
        Assert.Equal(undo + 1, doc.UndoCount);
    }

    [Fact]
    public void Axis_option_and_longer_other_axis_swap_into_major()
    {
        var (e, doc) = Create();
        Type(e, "ELLIPSE", "A", "0,0", "4,0", "0,5"); // axis 4 long, other half-axis 5 from centre (2,0)
        var el = Assert.Single(doc.State.Entities.Values.OfType<EllipseEntity>());
        Close(new Point2(2, 0), el.Center);
        Assert.Equal(Math.Sqrt(29), el.MajorRadius, Eps); // distance from (2,0) to (0,5)
        Assert.Equal(2, el.MinorRadius, Eps);
        Assert.True(el.Ratio <= 1);
        Assert.Null(el.Validate(Tolerance.Default));
    }

    [Fact]
    public void Ellipse_rejects_degenerate_input()
    {
        var (e, doc) = Create();
        Type(e, "EL", "0,0", "0,0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Type(e, "5,0", "0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        e.Cancel();
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Create_normalises_ratio_and_direction_without_moving_points()
    {
        var raw = new Ellipse2(new Point2(1, 2), new Vector2(0, 2), 2.5, 0.3, -1.2); // minor longer, clockwise
        var el = EllipseEntity.Create(EntityId.New(), LayerId.Zero, raw);
        Assert.True(el.Ratio <= 1 && el.Sweep > 0);
        Assert.Null(el.Validate(Tolerance.Default));
        // Same end points (reversed because the sweep flipped) and same shape.
        Close(raw.StartPoint, el.EndPoint);
        Close(raw.EndPoint, el.StartPoint);
        Assert.Equal(raw.Length, el.Length, 1e-9);
    }

    [Fact]
    public void Rotate_scale_and_mirror_keep_points_on_the_transformed_curve()
    {
        var arc = EllipseEntity.Create(EntityId.New(), LayerId.Zero, new Ellipse2(new Point2(3, 1), new Vector2(4, 1), 0.5, 0.4, 2.0));
        foreach (var t in new[]
        {
            Transform2.Rotation(0.7, new Point2(-2, 5)),
            Transform2.Scaling(2.5, new Point2(1, 1)),
            Transform2.Mirror(new Point2(0, 0), new Point2(1, 2)),
        })
        {
            var moved = (EllipseEntity)arc.Transform(t);
            Assert.Null(moved.Validate(Tolerance.Default));
            var ends = new[] { t.Apply(arc.StartPoint), t.Apply(arc.EndPoint) };
            Assert.Contains(ends, p => p.DistanceTo(moved.StartPoint) < 1e-9);
            Assert.Contains(ends, p => p.DistanceTo(moved.EndPoint) < 1e-9);
            var mid = t.Apply(arc.Ellipse.PointAtParam(arc.StartParam + (arc.Sweep / 2)));
            Assert.True(moved.DistanceTo(mid) < 1e-9);
        }
    }

    [Fact]
    public void Trim_full_ellipse_with_line_leaves_elliptical_arc_keeping_id()
    {
        var (e, doc) = Create();
        var el = Ellipse(doc);
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(-10, 0), new Point2(10, 0)));
        e.SubmitText("TR");
        e.SubmitText("");
        e.SubmitPoint(new Point2(0, 3)); // remove the upper half
        e.SubmitText("");
        var arc = Assert.IsType<EllipseEntity>(doc.State.Entities[el.Id]);
        Assert.False(arc.IsFull);
        Assert.Equal(Math.PI, arc.Sweep, 1e-9);
        Assert.True(arc.DistanceTo(new Point2(0, -3)) < 1e-9);
        Assert.True(arc.DistanceTo(new Point2(0, 3)) > 1);
    }

    [Fact]
    public void Break_and_extend_elliptical_arc()
    {
        var (e, doc) = Create();
        var el = Ellipse(doc);
        e.SubmitText("BR");
        e.SubmitPoint(new Point2(5, 0));
        e.SubmitPoint(new Point2(0, 3)); // remove the first quadrant
        var arc = Assert.IsType<EllipseEntity>(doc.State.Entities[el.Id]);
        Assert.Equal(1.5 * Math.PI, arc.Sweep, 1e-9);

        // Extend the end at (5,0) is impossible (closed gap is the removed quadrant): extend to a line at y = 2.4.
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 2.4), new Point2(10, 2.4)));
        e.SubmitText("EX");
        e.SubmitText("");
        e.SubmitPoint(new Point2(5, -0.01)); // near the end at (5,0)
        e.SubmitText("");
        var extended = Assert.IsType<EllipseEntity>(doc.State.Entities[el.Id]);
        Assert.True(extended.Sweep > arc.Sweep);
        var ends = new[] { extended.StartPoint, extended.EndPoint };
        Assert.Contains(ends, p => p.DistanceTo(new Point2(3, 2.4)) < 1e-9);
    }

    [Fact]
    public void Offset_of_ellipse_is_refused_and_changes_nothing()
    {
        var (_, doc) = Create();
        var el = Ellipse(doc);
        Assert.Null(ModifyGeometry.Offset(el, 1, new Point2(10, 0), Tolerance.Default, out var error));
        Assert.Contains("not an ellipse", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Snaps_find_centre_axis_ends_intersection_and_perpendicular()
    {
        var (_, doc) = Create();
        Ellipse(doc);
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(3, -10), new Point2(3, 10)));
        var all = ObjectSnapModes.All;
        var s = doc.State;
        var tol = Tolerance.Default;
        Assert.Equal(ObjectSnapModes.Center, ObjectSnapper.Find(s, new Point2(0.1, 0.1), 0.5, all, null, tol)!.Value.Kind);
        var q = ObjectSnapper.Find(s, new Point2(-4.9, 0.1), 0.5, all, null, tol)!.Value;
        Assert.Equal(ObjectSnapModes.Quadrant, q.Kind);
        Close(new Point2(-5, 0), q.Point);
        var x = ObjectSnapper.Find(s, new Point2(3.1, 2.3), 0.5, all, null, tol)!.Value;
        Assert.Equal(ObjectSnapModes.Intersection, x.Kind);
        Close(new Point2(3, 2.4), x.Point);
        var per = ObjectSnapper.Find(s, new Point2(0.2, -2.9), 0.5, ObjectSnapModes.Perpendicular, new Point2(0, -10), tol)!.Value;
        Close(new Point2(0, -3), per.Point);
    }

    [Fact]
    public void Grips_move_centre_and_change_axes()
    {
        var el = EllipseEntity.Create(EntityId.New(), LayerId.Zero, Ellipse2.Full(Point2.Origin, new Vector2(5, 0), 0.6));
        var grips = Grips.For(el);
        Assert.Equal(5, grips.Count);
        Close(new Point2(0, 3), grips[2]);
        var moved = (EllipseEntity)Grips.Apply(el, 0, new Point2(1, 1))!;
        Close(new Point2(1, 1), moved.Center);
        var minor = (EllipseEntity)Grips.Apply(el, 2, new Point2(0, 7))!; // minor 7 > major 5 → axes swap
        Assert.Equal(7, minor.MajorRadius, Eps);
        Assert.Equal(5, minor.MinorRadius, Eps);
        Assert.Equal(Math.PI / 2, minor.Rotation, Eps);
        Assert.Null(Grips.Apply(el, 2, Point2.Origin));
    }

    [Fact]
    public void Inspector_edits_radii_and_rotation_as_one_step()
    {
        var (_, doc) = Create();
        var el = Ellipse(doc);
        var rows = PropertyEditor.Describe(doc.State, [el.Id]);
        Assert.Contains(rows, r => r.Label == "Area");
        Assert.True(PropertyEditor.Apply(doc, [el.Id], "minorRadius", "2").Success);
        Assert.Equal(2, ((EllipseEntity)doc.State.Entities[el.Id]).MinorRadius, Eps);
        Assert.True(PropertyEditor.Apply(doc, [el.Id], "rotation", "90").Success);
        var rotated = (EllipseEntity)doc.State.Entities[el.Id];
        Close(new Point2(0, 5), rotated.Center + rotated.MajorAxis);
        Assert.False(PropertyEditor.Apply(doc, [el.Id], "majorRadius", "0").Success);
        doc.Undo(); // undoes only the rotation
        Assert.Equal(0, ((EllipseEntity)doc.State.Entities[el.Id]).Rotation, Eps);
        Assert.Equal(2, ((EllipseEntity)doc.State.Entities[el.Id]).MinorRadius, Eps);
    }

    [Fact]
    public void Window_selection_and_pick_use_the_curve()
    {
        var (_, doc) = Create();
        var el = Ellipse(doc);
        Assert.Same(el, SelectionSet.HitTest(doc.State, new Point2(0, 3.1), 0.2));
        Assert.Null(SelectionSet.HitTest(doc.State, new Point2(4, 2.9), 0.2)); // inside the bounds, away from the curve
        Assert.Empty(SelectionSet.WindowSelect(doc.State, new Bounds2(-1, -1, 1, 1), crossing: true, Tolerance.Default));
        Assert.Single(SelectionSet.WindowSelect(doc.State, new Bounds2(4.5, -1, 6, 1), crossing: true, Tolerance.Default));
        Assert.Single(SelectionSet.WindowSelect(doc.State, new Bounds2(-6, -4, 6, 4), crossing: false, Tolerance.Default));
    }
}
