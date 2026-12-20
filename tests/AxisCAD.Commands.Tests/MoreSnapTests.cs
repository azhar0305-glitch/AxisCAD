using System.Collections.Immutable;
using AxisCAD.Commands.Edit;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-043: Insertion, Geometric centre, Apparent intersection, Extension and Parallel snaps, and the snap memory.</summary>
public class MoreSnapTests
{
    private const double Eps = 1e-9;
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

    private static PolylineEntity Closed(params (double X, double Y, double Bulge)[] v) =>
        new(EntityId.New(), LayerId.Zero, [.. v.Select(p => new PolylineVertex(new Point2(p.X, p.Y), p.Bulge))], isClosed: true);

    private static void Near(Point2 expected, Point2 actual, double tolerance = 1e-9) =>
        Assert.True(expected.DistanceTo(actual) <= tolerance, $"expected {expected}, got {actual}");

    /// <summary>Hovers <paramref name="at"/> long enough for the memory to pick up what is under it.</summary>
    private static void Hover(DrawingState state, SnapMemory memory, Point2 at, Point2? anchor, ObjectSnapModes modes, ref long clock)
    {
        ObjectSnapper.Find(state, at, 0.5, modes, anchor, Tol, memory, clock);
        clock += 300;
        ObjectSnapper.Find(state, at, 0.5, modes, anchor, Tol, memory, clock);
        clock += 10;
    }

    [Fact]
    public void Insertion_snaps_to_text_and_block_reference_positions_and_is_separate_from_node()
    {
        var text = new TextEntity(EntityId.New(), LayerId.Zero, new Point2(5, 5), "Room", 2, 0, TextStyle.CreateStandard());
        var state = State(text, new PointEntity(EntityId.New(), LayerId.Zero, new Point2(20, 20)));

        Assert.Equal(new SnapResult(new Point2(5, 5), ObjectSnapModes.Insertion), ObjectSnapper.Find(state, new Point2(5.2, 5.1), 0.5, ObjectSnapModes.Insertion, null, Tol));
        Assert.Null(ObjectSnapper.Find(state, new Point2(5.2, 5.1), 0.5, ObjectSnapModes.Node, null, Tol));
        Assert.Null(ObjectSnapper.Find(state, new Point2(20.1, 20), 0.5, ObjectSnapModes.Insertion, null, Tol));
        Assert.Equal(ObjectSnapModes.Node, ObjectSnapper.Find(state, new Point2(20.1, 20), 0.5, ObjectSnapModes.Node, null, Tol)!.Value.Kind);
        Assert.True(DraftingSettings.DefaultModes.HasFlag(ObjectSnapModes.Insertion));
    }

    [Fact]
    public void Geometric_centre_is_the_area_centroid_including_arcs()
    {
        // 10 × 4 rectangle: centre (5, 2).
        Assert.Equal(new Point2(5, 2), Closed((0, 0, 0), (10, 0, 0), (10, 4, 0), (0, 4, 0)).Centroid!.Value);

        // A unit square with a half disc of radius 0.5 on its right side: centroid x = (0.5·1 + (1 + 2/(3π))·π/8) / (1 + π/8).
        var lobe = Closed((0, 0, 0), (1, 0, 1), (1, 1, 0), (0, 1, 0));
        var halfDisc = Math.PI / 8;
        var expectedX = ((0.5 * 1) + ((1 + (2 / (3 * Math.PI))) * halfDisc)) / (1 + halfDisc);
        Near(new Point2(expectedX, 0.5), lobe.Centroid!.Value, 1e-12);
        Assert.Equal(1 + halfDisc, Math.Abs(lobe.SignedArea!.Value), 12);

        // Clockwise gives the same point; open polylines have none.
        Near(new Point2(5, 2), Closed((0, 4, 0), (10, 4, 0), (10, 0, 0), (0, 0, 0)).Centroid!.Value);
        Assert.Null(new PolylineEntity(EntityId.New(), LayerId.Zero, [new(new Point2(0, 0)), new(new Point2(1, 0)), new(new Point2(1, 1))], false).Centroid);

        var state = State(Closed((0, 0, 0), (10, 0, 0), (10, 4, 0), (0, 4, 0)));
        Assert.Equal(new SnapResult(new Point2(5, 2), ObjectSnapModes.GeometricCenter), ObjectSnapper.Find(state, new Point2(5.3, 2.2), 0.5, ObjectSnapModes.GeometricCenter, null, Tol));
    }

    [Fact]
    public void Apparent_intersection_finds_where_lines_and_circles_would_meet()
    {
        // Two lines stopping short of a corner at (10, 10).
        var state = State(Line(0, 10, 9, 10), Line(10, 0, 10, 9));
        var memory = new SnapMemory();
        long clock = 0;
        const ObjectSnapModes modes = ObjectSnapModes.ApparentIntersection;
        Hover(state, memory, new Point2(5, 10), null, modes, ref clock);
        Hover(state, memory, new Point2(10, 5), null, modes, ref clock);
        Assert.Equal(2, memory.Acquired.Count);

        var s = ObjectSnapper.Find(state, new Point2(10.2, 10.1), 0.5, modes, null, Tol, memory, clock);
        Assert.Equal(new SnapResult(new Point2(10, 10), ObjectSnapModes.ApparentIntersection), s);

        // Without memory, curves near the pointer still count; parallels never meet.
        Assert.Empty(ObjectSnapper.ExtendedIntersections(Curve2.Segment(new Point2(0, 0), new Point2(1, 0)), Curve2.Segment(new Point2(0, 1), new Point2(1, 1))));
        var lineAndCircle = ObjectSnapper.ExtendedIntersections(
            Curve2.Segment(new Point2(-1, 0), new Point2(0, 0)),
            Curve2.FromArc(new Arc2(new Point2(10, 0), 2, Math.PI / 2, Math.PI / 4))).ToList();
        Assert.Equal(2, lineAndCircle.Count);
        Assert.Contains(lineAndCircle, p => p.DistanceTo(new Point2(8, 0)) < Eps);
        Assert.Contains(lineAndCircle, p => p.DistanceTo(new Point2(12, 0)) < Eps);

        // A real intersection keeps its own, preferred kind.
        var crossing = State(Line(0, 0, 10, 10), Line(0, 10, 10, 0));
        Assert.Equal(ObjectSnapModes.Intersection, ObjectSnapper.Find(crossing, new Point2(5.1, 5), 0.5, modes | ObjectSnapModes.Intersection, null, Tol, new SnapMemory(), 0)!.Value.Kind);
    }

    [Fact]
    public void Extension_follows_a_picked_up_line_beyond_its_end_with_a_guide()
    {
        var state = State(Line(0, 0, 10, 0));
        var memory = new SnapMemory();
        long clock = 0;

        // Passing over the line without stopping picks up nothing.
        ObjectSnapper.Find(state, new Point2(5, 0.1), 0.5, ObjectSnapModes.Extension, null, Tol, memory, clock);
        Assert.Empty(memory.Acquired);
        Assert.Null(ObjectSnapper.Find(state, new Point2(15, 0.2), 0.5, ObjectSnapModes.Extension, null, Tol, memory, clock + 1000));

        Hover(state, memory, new Point2(9, 0.1), null, ObjectSnapModes.Extension, ref clock);
        var s = ObjectSnapper.Find(state, new Point2(15, 0.2), 0.5, ObjectSnapModes.Extension, null, Tol, memory, clock);
        Assert.Equal(new SnapResult(new Point2(15, 0), ObjectSnapModes.Extension, new Point2(10, 0)), s);

        // Behind the start too, but not alongside the line itself or too far off it.
        Assert.Equal(new Point2(-4, 0), ObjectSnapper.Find(state, new Point2(-4, -0.3), 0.5, ObjectSnapModes.Extension, null, Tol, memory, clock)!.Value.Point);
        Assert.Null(ObjectSnapper.Find(state, new Point2(15, 2), 0.5, ObjectSnapModes.Extension, null, Tol, memory, clock));

        // Real features nearby win over the guide.
        var withPoint = State(Line(0, 0, 10, 0), new PointEntity(EntityId.New(), LayerId.Zero, new Point2(15, 0.3)));
        var m2 = new SnapMemory();
        long c2 = 0;
        Hover(withPoint, m2, new Point2(9, 0.1), null, ObjectSnapModes.Extension | ObjectSnapModes.Node, ref c2);
        Assert.Equal(ObjectSnapModes.Node, ObjectSnapper.Find(withPoint, new Point2(15, 0.2), 0.5, ObjectSnapModes.Extension | ObjectSnapModes.Node, null, Tol, m2, c2)!.Value.Kind);

        // An arc extends along its circle.
        var arc = Curve2.FromArc(new Arc2(Point2.Origin, 5, 0, Math.PI / 2));
        var (p, from) = Assert.Single(ObjectSnapper.ExtensionPoints(arc, new Point2(-5.2, 0.1)));
        Assert.Equal(5, p.DistanceTo(Point2.Origin), 12);
        Assert.Null(from);
    }

    [Fact]
    public void Parallel_draws_from_the_previous_point_along_a_picked_up_line()
    {
        var state = State(Line(0, 0, 10, 5));
        var anchor = new Point2(0, 20);
        var memory = new SnapMemory();
        long clock = 0;
        Hover(state, memory, new Point2(4, 2.05), anchor, ObjectSnapModes.Parallel, ref clock);

        var s = ObjectSnapper.Find(state, new Point2(20, 30.3), 0.5, ObjectSnapModes.Parallel, anchor, Tol, memory, clock)!.Value;
        Assert.Equal(ObjectSnapModes.Parallel, s.Kind);
        Assert.Equal(anchor, s.GuideFrom);
        Assert.Equal(0, (s.Point - anchor).Cross(new Vector2(10, 5)), 9); // exactly parallel

        // The resolver hands the guide to the view as a tracking ray from the previous point.
        var settings = new DraftingSettings { ObjectSnap = true, Modes = ObjectSnapModes.Parallel };
        var prompt = new Prompt("Next point", PromptInput.Point, []) { Anchor = anchor };
        var resolved = CursorResolver.Resolve(state, new Point2(20, 30.3), prompt, settings, 0.5, Tol, memory, clock);
        Assert.Equal(anchor, resolved.TrackingOrigin);

        // A new previous point forgets the picked-up line.
        ObjectSnapper.Find(state, new Point2(50, 50), 0.5, ObjectSnapModes.Parallel, new Point2(1, 1), Tol, memory, clock);
        Assert.Empty(memory.Acquired);
    }

    [Fact]
    public void The_memory_keeps_the_six_most_recent_curves()
    {
        var lines = Enumerable.Range(0, 8).Select(i => Line(0, i * 10, 5, i * 10)).ToArray();
        var state = State(lines);
        var memory = new SnapMemory();
        long clock = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            Hover(state, memory, new Point2(2.5, (i * 10) + 0.1), null, ObjectSnapModes.Extension, ref clock);
        }

        Assert.Equal(SnapMemory.MaxAcquired, memory.Acquired.Count);
        Assert.Equal(new Point2(0, 70), memory.Acquired[^1].Start);
        Assert.DoesNotContain(memory.Acquired, c => c.Start == new Point2(0, 0));
        memory.Clear();
        Assert.Empty(memory.Acquired);
    }

    [Fact]
    public void Osnap_command_and_saved_names_know_the_new_modes()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        e.Context.Drafting.Modes = ObjectSnapModes.None;
        e.SubmitText("-OSNAP");
        foreach (var k in new[] { "INS", "GCE", "APP", "EXT", "PAR" })
        {
            e.SubmitText(k);
        }

        e.Enter();
        Assert.Equal(ObjectSnapModes.Insertion | ObjectSnapModes.GeometricCenter | ObjectSnapModes.ApparentIntersection | ObjectSnapModes.Extension | ObjectSnapModes.Parallel,
            e.Context.Drafting.Modes);
        Assert.Contains("Apparent intersection", OsnapCommand.Describe(e.Context.Drafting.Modes), StringComparison.Ordinal);

        // A list saved before these modes existed keeps text and block points snapping (they were Node then).
        Assert.Equal(ObjectSnapModes.Endpoint | ObjectSnapModes.Node | ObjectSnapModes.Insertion, DraftingSettings.ParseModes(["Endpoint", "Node", "Bogus"]));
        Assert.Equal(ObjectSnapModes.Node | ObjectSnapModes.Extension, DraftingSettings.ParseModes(["Node", "Extension"]));
        Assert.Equal(ObjectSnapModes.Endpoint, DraftingSettings.ParseModes(ImmutableArray.Create("Endpoint")));
    }
}
