using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-048: object snap tracking, typed distances from a tracked point, isometric drafting and isocircles.</summary>
public class TrackingIsometricTests
{
    private const double Aperture = 0.5;
    private static readonly Tolerance Tol = Tolerance.Default;
    private static readonly Prompt PointPrompt = new("Point", PromptInput.Point, []);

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

    private static void Near(Point2 expected, Point2 actual, double tolerance = 1e-9) =>
        Assert.True(expected.DistanceTo(actual) <= tolerance, $"expected {expected}, got {actual}");

    private static DraftingSettings Tracking() => new() { ObjectTracking = true, Modes = ObjectSnapModes.Endpoint };

    private static CursorResolution Resolve(DrawingState state, Point2 at, DraftingSettings settings, SnapMemory memory, long clock, Prompt? prompt = null) =>
        CursorResolver.Resolve(state, at, prompt ?? PointPrompt, settings, Aperture, Tol, memory, clock);

    /// <summary>Rests on <paramref name="at"/> long enough to pick up (or drop) the snap point there.</summary>
    private static void Hover(DrawingState state, Point2 at, DraftingSettings settings, SnapMemory memory, ref long clock, Prompt? prompt = null)
    {
        Resolve(state, at, settings, memory, clock, prompt);
        clock += 300;
        Resolve(state, at, settings, memory, clock, prompt);
        clock += 10;
        Resolve(state, new Point2(1000, 1000), settings, memory, clock, prompt); // move away so the stay ends
        clock += 10;
    }

    [Fact]
    public void Tracking_follows_horizontal_and_vertical_guides_from_points_picked_up_by_hovering()
    {
        var state = State(Line(0, 0, 10, 0), Line(20, 5, 20, 15));
        var settings = Tracking();
        var memory = new SnapMemory();
        long clock = 0;

        // Passing over an end point without stopping picks up nothing.
        Resolve(state, new Point2(10.1, 0), settings, memory, clock);
        Resolve(state, new Point2(15, 0.2), settings, memory, clock + 1000);
        Assert.Empty(memory.Tracked);

        Hover(state, new Point2(10.1, 0), settings, memory, ref clock);
        Assert.Equal([new Point2(10, 0)], memory.Tracked);

        var along = Resolve(state, new Point2(15, 0.2), settings, memory, clock);
        Assert.Equal(new Point2(15, 0), along.Point);
        Assert.Null(along.Snap);
        Assert.True(along.IsObjectTracking);
        Assert.Equal(new Point2(10, 0), along.DistanceFrom);
        Assert.Equal(0, along.TrackingAngle);

        // Off every guide the pointer is free; tracking needs the object snap aid on.
        Assert.False(Resolve(state, new Point2(15, 3), settings, memory, clock).IsObjectTracking);
        settings.ObjectSnap = false;
        Assert.Equal(new Point2(15, 0.2), Resolve(state, new Point2(15, 0.2), settings, memory, clock).Point);
        settings.ObjectSnap = true;

        // Two picked-up points: where their guides cross wins over either guide alone.
        Hover(state, new Point2(20, 15.1), settings, memory, ref clock);
        Assert.Equal(2, memory.Tracked.Count);
        var crossing = Resolve(state, new Point2(19.8, 0.3), settings, memory, clock);
        Assert.Equal(new Point2(20, 0), crossing.Point);
        Assert.Equal(2, crossing.Guides.Count);
        Assert.Null(crossing.DistanceFrom);

        // Resting on a picked-up point again drops it.
        Hover(state, new Point2(10, 0.1), settings, memory, ref clock);
        Assert.Equal([new Point2(20, 15)], memory.Tracked);

        // A new previous point starts afresh.
        Resolve(state, new Point2(15, 3), settings, memory, clock, new Prompt("Next", PromptInput.Point, [], new Point2(0, 0)));
        Assert.Empty(memory.Tracked);
    }

    [Fact]
    public void Tracking_uses_polar_angles_and_crosses_the_polar_guide_from_the_previous_point()
    {
        var state = State(Line(0, 0, 10, 0));
        var settings = Tracking();
        settings.Polar = true;
        settings.PolarIncrementDegrees = 45;
        var memory = new SnapMemory();
        long clock = 0;
        var prompt = new Prompt("Next", PromptInput.Point, [], new Point2(0, 10));

        Hover(state, new Point2(10, 0.1), settings, memory, ref clock, prompt);
        var diagonal = Resolve(state, new Point2(14.1, 3.9), settings, memory, clock, prompt);
        Near(new Point2(14, 4), diagonal.Point);
        Near(new Point2(14, 4), new Point2(10, 0) + Vector2.FromPolar(diagonal.Point.DistanceTo(new Point2(10, 0)), diagonal.TrackingAngle!.Value));

        // The 45° guide from (10, 0) meets the horizontal polar guide from the previous point (0, 10) at (20, 10).
        var crossing = Resolve(state, new Point2(19.8, 10.2), settings, memory, clock, prompt);
        Near(new Point2(20, 10), crossing.Point);
        Assert.Equal(2, crossing.Guides.Count);
    }

    [Fact]
    public void A_typed_distance_runs_along_the_tracking_guide_from_the_tracked_point()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var engine = new CommandEngine(doc, CommandCatalog.CreateDefault());
        engine.Start("LINE");
        engine.Cursor = new Point2(15, 0);
        engine.DistanceOrigin = new Point2(10, 0);
        engine.SubmitText("3");
        engine.DistanceOrigin = null;
        engine.SubmitText("@0,4");
        engine.Enter();

        var line = Assert.Single(doc.State.Entities.Values.OfType<LineEntity>());
        Assert.Equal(new Point2(13, 0), line.Start);
        Assert.Equal(new Point2(13, 4), line.End);
    }

    [Fact]
    public void Isometric_ortho_and_grid_snap_follow_the_current_plane()
    {
        var cos30 = Math.Sqrt(3) / 2;

        // Top plane: ORTHO picks the 30° axis nearest the pointer; grid snap rounds the distance along it.
        Near(new Point2(10 * cos30, 5), PointerAssist.Apply(new Point2(10, 3), Point2.Origin, ortho: true, gridSnap: true, 1, IsoPlane.Top));
        Near(new Point2(-4 * cos30, 2), PointerAssist.Apply(new Point2(-3.5, 2.2), Point2.Origin, ortho: true, gridSnap: true, 1, IsoPlane.Top));

        // Left plane has the vertical axis; the top plane does not.
        Near(new Point2(0, 6), PointerAssist.Apply(new Point2(0.4, 6), Point2.Origin, ortho: true, gridSnap: false, 1, IsoPlane.Left));
        Assert.NotEqual(0, PointerAssist.Apply(new Point2(0.4, 6), Point2.Origin, ortho: true, gridSnap: false, 1, IsoPlane.Top).X, 6);

        // Without ORTHO, grid snap goes to the isometric lattice.
        Near(new Point2(cos30, 0.5), PointerAssist.Apply(new Point2(0.9, 0.1), null, ortho: false, gridSnap: true, 1, IsoPlane.Right));
        Near(new Point2(0, 1), PointerAssist.Apply(new Point2(0.1, 0.9), null, ortho: false, gridSnap: true, 1, IsoPlane.Right));
        Near(new Point2(0.1, 0.9), PointerAssist.Apply(new Point2(0.1, 0.9), null, ortho: false, gridSnap: false, 1, IsoPlane.Right));

        // The resolver applies it when isometric drafting is on.
        var settings = new DraftingSettings { ObjectSnap = false, Ortho = true, Isometric = true, IsoPlane = IsoPlane.Right };
        var state = State();
        var r = CursorResolver.Resolve(state, new Point2(0.3, 5), new Prompt("Next", PromptInput.Point, [], Point2.Origin), settings, Aperture, Tol);
        Near(new Point2(0, r.Point.Y), r.Point);
    }

    [Fact]
    public void Isodraft_sets_the_plane_and_ellipse_draws_isocircles_on_it()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var engine = new CommandEngine(doc, CommandCatalog.CreateDefault());

        // Isocircle is offered only in isometric drafting.
        engine.Start("ELLIPSE");
        Assert.DoesNotContain(engine.Prompt.Options, o => o.Keyword == "I");
        engine.Cancel();

        engine.Start("ISODRAFT");
        engine.SubmitText("T");
        Assert.True(engine.Drafting.Isometric);
        Assert.Equal(IsoPlane.Top, engine.Drafting.IsoPlane);

        engine.Start("ELLIPSE");
        engine.SubmitText("I");
        engine.SubmitText("0,0");
        engine.SubmitText("2");
        var top = Assert.Single(doc.State.Entities.Values.OfType<EllipseEntity>());
        Assert.Equal(Math.Sqrt(1.5) * 2, top.MajorRadius, 9);
        Assert.Equal(Math.Sqrt(1.0 / 3), top.Ratio, 9);
        Assert.Equal(0, Math.Abs(Math.Sin(top.Rotation)), 9); // major axis horizontal
        foreach (var degrees in new[] { 30.0, 150, 210, 330 })
        {
            Assert.True(top.DistanceTo(Point2.Origin + Vector2.FromPolar(2, Angles.DegreesToRadians(degrees))) < 1e-9);
        }

        // Left plane, radius from a point picked along the vertical axis.
        engine.Start("ISO");
        engine.SubmitText("L");
        engine.Start("ELLIPSE");
        engine.SubmitText("I");
        engine.SubmitText("10,0");
        engine.SubmitText("10,3");
        var left = doc.State.Entities.Values.OfType<EllipseEntity>().Single(e => e.Center == new Point2(10, 0));
        Assert.True(left.DistanceTo(new Point2(10, 3)) < 1e-9);
        Assert.True(left.DistanceTo(new Point2(10, 0) + Vector2.FromPolar(3, Angles.DegreesToRadians(150))) < 1e-9);
        Assert.Equal("Isocircle", doc.UndoDescription);

        engine.Start("ISODRAFT");
        engine.SubmitText("O");
        Assert.False(engine.Drafting.Isometric);
    }
}
