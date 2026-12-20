using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>C-05 snap candidates and sorting, input precedence, polar tracking.</summary>
public class SnapTests
{
    private static readonly Tolerance Tol = Tolerance.Default;

    private static DrawingState State(params Entity[] entities)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using var tx = doc.BeginTransaction("seed");
        foreach (var e in entities)
        {
            tx.Add(e);
        }

        tx.Commit();
        return doc.State;
    }

    private static LineEntity Line(double x1, double y1, double x2, double y2) =>
        new(EntityId.New(), LayerId.Zero, new Point2(x1, y1), new Point2(x2, y2));

    [Fact]
    public void Tangent_snap_touches_circles_arcs_and_ellipses_from_the_anchor()
    {
        // From (0,0) to a circle of radius 5 at (10,0): tangent points at 60° from the centre line.
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(10, 0), 5);
        var state = State(circle);
        var expected = new Point2(10 - 2.5, 5 * Math.Sqrt(3) / 2);
        var s = ObjectSnapper.Find(state, new Point2(7.6, 4.2), 0.5, ObjectSnapModes.Tangent, new Point2(0, 0), Tol);
        Assert.Equal(ObjectSnapModes.Tangent, s!.Value.Kind);
        Assert.Equal(expected.X, s.Value.Point.X, 12);
        Assert.Equal(expected.Y, s.Value.Point.Y, 12);
        Assert.Equal(0, (s.Value.Point - new Point2(0, 0)).Dot(s.Value.Point - circle.Center), 9); // radius ⟂ tangent line

        // No anchor, or an anchor inside the circle: no tangent.
        Assert.Null(ObjectSnapper.Find(state, new Point2(7.6, 4.2), 0.5, ObjectSnapModes.Tangent, null, Tol));
        Assert.Null(ObjectSnapper.Find(state, new Point2(7.6, 4.2), 0.5, ObjectSnapModes.Tangent, new Point2(11, 0), Tol));

        // An arc keeps only tangent points on the arc; an ellipse is solved numerically.
        var arc = Curve2.FromArc(new Arc2(new Point2(10, 0), 5, 0, Math.PI));
        Assert.Single(ObjectSnapper.TangentPoints(arc, new Point2(0, 0)));
        var e = Curve2.FromEllipse(Ellipse2.Full(new Point2(0, 0), new Vector2(20, 0), 0.5));
        var from = new Point2(0, 30);
        var touches = ObjectSnapper.TangentPoints(e, from).ToList();
        Assert.Equal(2, touches.Count);
        Assert.All(touches, p => Assert.Equal(0, (p - from).Cross(e.TangentAt(e.ParameterOf(p))), 6));
    }

    [Fact]
    public void Endpoint_snap_returns_exact_endpoint()
    {
        var state = State(Line(0.1, 0.2, 10.3, 7.7));
        var s = ObjectSnapper.Find(state, new Point2(10.25, 7.8), 0.5, DraftingSettings.DefaultModes, null, Tol);
        Assert.Equal(new SnapResult(new Point2(10.3, 7.7), ObjectSnapModes.Endpoint), s);
    }

    [Fact]
    public void Midpoint_centre_quadrant_node()
    {
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(50, 50), 10);
        var state = State(Line(0, 0, 10, 0), circle, new PointEntity(EntityId.New(), LayerId.Zero, new Point2(-20, -20)));
        var all = ObjectSnapModes.All;
        Assert.Equal(ObjectSnapModes.Midpoint, ObjectSnapper.Find(state, new Point2(5.1, 0.1), 0.5, all, null, Tol)!.Value.Kind);
        Assert.Equal(new Point2(50, 50), ObjectSnapper.Find(state, new Point2(50.2, 50.1), 0.5, ObjectSnapModes.Center, null, Tol)!.Value.Point);
        Assert.Equal(new SnapResult(new Point2(50, 60), ObjectSnapModes.Quadrant), ObjectSnapper.Find(state, new Point2(50.1, 59.9), 0.5, all, null, Tol));
        Assert.Equal(ObjectSnapModes.Node, ObjectSnapper.Find(state, new Point2(-20.1, -20), 0.5, all, null, Tol)!.Value.Kind);
    }

    [Fact]
    public void Intersection_snap_on_crossing_lines()
    {
        var state = State(Line(0, 0, 10, 10), Line(0, 10, 10, 0));
        var s = ObjectSnapper.Find(state, new Point2(5.2, 4.9), 0.5, DraftingSettings.DefaultModes, null, Tol);
        Assert.Equal(new SnapResult(new Point2(5, 5), ObjectSnapModes.Intersection), s);
    }

    [Fact]
    public void Nearest_never_hides_a_closer_feature_and_is_last_resort()
    {
        var state = State(Line(0, 0, 10, 0));
        var modes = ObjectSnapModes.Endpoint | ObjectSnapModes.Nearest;
        Assert.Equal(ObjectSnapModes.Endpoint, ObjectSnapper.Find(state, new Point2(0.3, 0.1), 0.5, modes, null, Tol)!.Value.Kind);
        var near = ObjectSnapper.Find(state, new Point2(4, 0.2), 0.5, modes, null, Tol)!.Value;
        Assert.Equal(ObjectSnapModes.Nearest, near.Kind);
        Assert.Equal(new Point2(4, 0), near.Point);
    }

    [Fact]
    public void Perpendicular_from_anchor()
    {
        var state = State(Line(0, 0, 10, 0));
        var s = ObjectSnapper.Find(state, new Point2(3.1, 0.2), 0.5, ObjectSnapModes.Perpendicular, new Point2(3, 8), Tol);
        Assert.Equal(new SnapResult(new Point2(3, 0), ObjectSnapModes.Perpendicular), s);
    }

    [Fact]
    public void Hidden_layers_are_ignored_and_locked_layers_snap()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        LayerEdits.Create(doc, "Hidden", out var hidden);
        LayerEdits.Create(doc, "Locked", out var locked);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(new LineEntity(EntityId.New(), hidden, new Point2(0, 0), new Point2(5, 0)));
            tx.Add(new LineEntity(EntityId.New(), locked, new Point2(100, 0), new Point2(105, 0)));
            tx.Commit();
        }

        LayerEdits.SetVisible(doc, hidden, false);
        LayerEdits.SetLocked(doc, locked, true);
        Assert.Null(ObjectSnapper.Find(doc.State, new Point2(0, 0.1), 0.5, ObjectSnapModes.All, null, Tol));
        Assert.NotNull(ObjectSnapper.Find(doc.State, new Point2(100, 0.1), 0.5, ObjectSnapModes.All, null, Tol));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(10.0)]
    [InlineData(1000.0)]
    public void Same_world_result_at_every_zoom(double pixelsPerUnit)
    {
        // A 10-DIP aperture at different zoom levels: the exact endpoint is returned whenever it is in reach.
        var state = State(Line(0, 0, 10, 0));
        var aperture = 10 / pixelsPerUnit;
        var cursor = new Point2(10 + (aperture / 2), 0);
        var s = ObjectSnapper.Find(state, cursor, aperture, DraftingSettings.DefaultModes, null, Tol);
        Assert.Equal(new Point2(10, 0), s!.Value.Point);
    }

    [Fact]
    public void Resolver_precedence_osnap_over_ortho_over_grid_and_off_when_disabled()
    {
        var state = State(Line(0, 0, 10, 3));
        var settings = new DraftingSettings { Ortho = true, GridSnap = true };
        var prompt = new Prompt("next", PromptInput.Point, [], new Point2(0, 10));

        var snapped = CursorResolver.Resolve(state, new Point2(10.1, 3.1), prompt, settings, 0.5, Tol);
        Assert.Equal(new Point2(10, 3), snapped.Point);
        Assert.NotNull(snapped.Snap);

        settings.ObjectSnap = false;
        var ortho = CursorResolver.Resolve(state, new Point2(10.1, 3.1), prompt, settings, 0.5, Tol);
        Assert.Equal(new Point2(10, 10), ortho.Point); // horizontal from the anchor (0,10), X snapped to the 10 mm grid
    }

    [Fact]
    public void Resolver_does_nothing_without_point_input()
    {
        var state = State(Line(0, 0, 10, 0));
        var r = CursorResolver.Resolve(state, new Point2(0.1, 0.1), Prompt.Idle, new DraftingSettings(), 0.5, Tol);
        Assert.Equal(new Point2(0.1, 0.1), r.Point);
        Assert.Null(r.Snap);
    }

    [Fact]
    public void Polar_tracking_projects_onto_exact_ray_and_releases_outside_aperture()
    {
        var a = new Point2(0, 0);
        var tracked = CursorResolver.Track(new Point2(0.2, 10), a, Math.PI / 4, 0.5);
        Assert.NotNull(tracked);
        Assert.Equal(new Point2(0, 10), tracked!.Value.Point); // exactly vertical
        Assert.Equal(Math.PI / 2, tracked.Value.Angle, 12);
        Assert.Null(CursorResolver.Track(new Point2(3, 10), a, Math.PI / 4, 0.5));
        Assert.Null(CursorResolver.Track(new Point2(0.1, 0.1), a, Math.PI / 4, 0.5)); // too close to the anchor
    }

    [Fact]
    public void Polar_with_grid_snap_rounds_distance_along_the_ray()
    {
        var state = State();
        var settings = new DraftingSettings { Polar = true, GridSnap = true, ObjectSnap = false };
        var prompt = new Prompt("next", PromptInput.Point, [], new Point2(0, 0));
        var r = CursorResolver.Resolve(state, new Point2(0.1, 23.4), prompt, settings, 0.5, Tol);
        Assert.Equal(new Point2(0, 20), r.Point); // snap spacing 10 mm
        Assert.NotNull(r.TrackingAngle);
    }

    [Fact]
    public void Ortho_and_polar_are_mutually_exclusive()
    {
        var s = new DraftingSettings { Ortho = true };
        s.Polar = true;
        Assert.False(s.Ortho);
        s.Ortho = true;
        Assert.False(s.Polar);
        Assert.Throws<ArgumentOutOfRangeException>(() => s.PolarIncrementDegrees = 0);
    }

    [Fact]
    public void Typed_coordinates_are_never_snapped()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(Line(0, 0, 10, 0));
            tx.Commit();
        }

        e.Cursor = new Point2(10, 0); // pointer sitting on an endpoint
        foreach (var s in new[] { "L", "10.2,0.1", "20,0", "" })
        {
            e.SubmitText(s);
        }

        Assert.Contains(doc.State.Entities.Values.OfType<LineEntity>(), l => l.Start == new Point2(10.2, 0.1));
    }

    [Fact]
    public void Osnap_and_polar_commands_change_settings()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        e.SubmitText("-OS");
        e.SubmitText("NEA");
        e.SubmitText("END");
        e.SubmitText("");
        Assert.True((e.Drafting.Modes & ObjectSnapModes.Nearest) != 0);
        Assert.False((e.Drafting.Modes & ObjectSnapModes.Endpoint) != 0);

        e.SubmitText("POLAR");
        e.SubmitText("30");
        Assert.True(e.IsIdle);
        Assert.Equal(30, e.Drafting.PolarIncrementDegrees);
        Assert.True(e.Drafting.Polar);
        e.SubmitText("POLAR");
        e.SubmitText("200");
        Assert.False(e.IsIdle);
        Assert.Equal(30, e.Drafting.PolarIncrementDegrees);
    }
}
