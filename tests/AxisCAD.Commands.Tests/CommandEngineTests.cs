using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>C-02 and docs/COMMANDS.md state examples: sequences, cancellation, one history entry per command.</summary>
public class CommandEngineTests
{
    private static (CommandEngine Engine, CadDocument Doc) Create(LengthUnit units = LengthUnit.Millimeter)
    {
        var doc = new CadDocument(units);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()), doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static List<LineEntity> Lines(CadDocument doc) => doc.State.OrderedEntities.OfType<LineEntity>().ToList();

    [Fact]
    public void Line_chain_example_from_specification()
    {
        var (e, doc) = Create();
        Type(e, "LINE", "0,0", "@10,0", "@10<90", "");
        var lines = Lines(doc);
        Assert.Equal(2, lines.Count);
        Assert.Equal(10, lines[1].End.X, 1e-9);
        Assert.Equal(10, lines[1].End.Y, 1e-9);
        Assert.True(e.IsIdle);

        // One undo removes both segments.
        Assert.Equal(1, doc.UndoCount);
        Type(e, "U");
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Escape_keeps_the_segments_drawn_as_one_undo_step()
    {
        var (e, doc) = Create();
        Type(e, "L", "0,0", "5,0", "5,5");
        Assert.Empty(doc.State.Entities); // staged, not committed
        Assert.True(e.Cancel());
        Assert.Equal(2, Lines(doc).Count);
        Assert.True(e.IsIdle);
        doc.Undo();
        Assert.Empty(doc.State.Entities);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void Escape_after_only_the_first_point_creates_nothing()
    {
        var (e, doc) = Create();
        Type(e, "L", "0,0");
        Assert.True(e.Cancel());
        Assert.Empty(doc.State.Entities);
        Assert.False(doc.CanUndo);

        Type(e, "PL", "0,0", "10,0", "10,10");
        Assert.True(e.Cancel());
        var pline = Assert.Single(doc.State.Entities.Values.OfType<PolylineEntity>());
        Assert.Equal(3, pline.Vertices.Length);
        Assert.False(pline.IsClosed);
    }

    [Fact]
    public void Invalid_input_reprompts_without_model_change()
    {
        var (e, doc) = Create();
        Type(e, "LINE", "0,0");
        var prompt = e.Prompt;
        Type(e, "@foo,1");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Assert.Equal(prompt.Display, e.Prompt.Display);
        Assert.Equal(prompt.Anchor, e.Prompt.Anchor);
        Assert.Empty(doc.State.Entities);
        Type(e, "@3,4", "");
        Assert.Equal(5, Assert.Single(Lines(doc)).Length, 1e-12);
    }

    [Fact]
    public void Line_close_and_undo_options()
    {
        var (e, doc) = Create();
        Type(e, "line", "0,0", "10,0", "99,99", "u", "10,10");
        Assert.Contains(e.Prompt.Options, o => o.Label == "Close");
        Type(e, "c");
        var lines = Lines(doc);
        Assert.Equal(3, lines.Count);
        Assert.Equal(new Point2(0, 0), lines[2].End);
        Assert.Equal(1, doc.UndoCount);
    }

    [Fact]
    public void Zero_length_segment_is_rejected()
    {
        var (e, doc) = Create();
        Type(e, "LINE", "1,1", "1,1", "");
        Assert.Empty(doc.State.Entities);
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error);
    }

    [Fact]
    public void Idle_enter_repeats_last_drawing_command_but_not_undo()
    {
        var (e, doc) = Create();
        Type(e, "CIRCLE", "0,0", "5");
        Type(e, "");
        Assert.Equal("CIRCLE", e.Active?.Name);
        e.Cancel();
        Type(e, "U", "");
        Assert.Equal("CIRCLE", e.Active?.Name); // UNDO was not recorded as repeatable
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Circle_diameter_option_and_validation()
    {
        var (e, doc) = Create();
        Type(e, "CIRCLE", "100,100", "D", "40");
        var c = Assert.IsType<CircleEntity>(Assert.Single(doc.State.Entities).Value);
        Assert.Equal(20, c.Radius, 1e-12);
        Assert.Equal(new Point2(100, 100), c.Center);

        Type(e, "C", "0,0", "0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Type(e, "-5");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Assert.Single(doc.State.Entities);
        Type(e, "D", "0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        e.Cancel();
        Assert.Single(doc.State.Entities);
    }

    [Fact]
    public void Circle_radius_from_picked_point()
    {
        var (e, doc) = Create();
        Type(e, "C", "0,0");
        e.SubmitPoint(new Point2(3, 4));
        Assert.Equal(5, Assert.IsType<CircleEntity>(Assert.Single(doc.State.Entities).Value).Radius, 1e-12);
    }

    [Fact]
    public void Rectangle_rejects_zero_area_and_builds_closed_ccw_polyline()
    {
        var (e, doc) = Create();
        Type(e, "REC", "0,0", "@10,0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Type(e, "@-10,5");
        var p = Assert.IsType<PolylineEntity>(Assert.Single(doc.State.Entities).Value);
        Assert.True(p.IsClosed);
        Assert.Equal(
            [new Point2(-10, 0), new Point2(0, 0), new Point2(0, 5), new Point2(-10, 5)],
            p.Vertices.Select(v => v.Position).ToArray());
    }

    [Fact]
    public void Polyline_open_and_closed()
    {
        var (e, doc) = Create();
        Type(e, "PL", "0,0", "@10,0", "@0,10", "");
        var open = Assert.IsType<PolylineEntity>(Assert.Single(doc.State.Entities).Value);
        Assert.False(open.IsClosed);
        Assert.Equal(3, open.Vertices.Length);

        Type(e, "PLINE", "20,0", "30,0", "30,10", "Close");
        Assert.Equal(2, doc.State.Entities.Count);
        Assert.True(doc.State.OrderedEntities.OfType<PolylineEntity>().Last().IsClosed);
    }

    [Fact]
    public void Point_command_places_exact_point()
    {
        var (e, doc) = Create();
        Type(e, "PO", "1.25,-3.5");
        Assert.Equal(new Point2(1.25, -3.5), Assert.IsType<PointEntity>(Assert.Single(doc.State.Entities).Value).Location);
    }

    [Fact]
    public void Direct_distance_entry_follows_cursor_direction()
    {
        var (e, doc) = Create();
        Type(e, "LINE", "0,0");
        e.Cursor = new Point2(3, 4);
        Type(e, "10", "");
        var line = Assert.Single(Lines(doc));
        Assert.Equal(6, line.End.X, 1e-12);
        Assert.Equal(8, line.End.Y, 1e-12);
    }

    [Fact]
    public void Direct_distance_without_direction_is_rejected()
    {
        var (e, doc) = Create();
        Type(e, "LINE", "0,0");
        e.Cursor = Point2.Origin;
        Type(e, "10");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        e.Cancel();
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Typed_points_are_not_snapped_but_picked_points_are_used_as_given()
    {
        var (e, doc) = Create();
        Type(e, "PO", "1.234567,7.654321");
        Assert.Equal(new Point2(1.234567, 7.654321), ((PointEntity)doc.State.OrderedEntities.Single()).Location);
    }

    [Fact]
    public void Unknown_command_reports_error()
    {
        var (e, _) = Create();
        Type(e, "TRIMX");
        Assert.True(e.IsIdle);
        Assert.Contains("Unknown command", e.History[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Starting_a_command_ends_the_active_one_keeping_what_it_drew()
    {
        var (e, doc) = Create();
        Type(e, "LINE", "0,0", "5,0");
        Assert.True(e.Start("CIRCLE"));
        Assert.Single(Lines(doc)); // as Esc: the finished segment stays (D-062)
        Type(e, "LINE", "0,0");
        Assert.True(e.Start("CIRCLE"));
        Assert.Single(Lines(doc));
        Assert.Equal("CIRCLE", e.Active!.Name);
    }

    [Fact]
    public void Preview_never_enters_the_document()
    {
        var (e, doc) = Create();
        Type(e, "LINE", "0,0", "5,0");
        var preview = e.BuildPreview(new Point2(5, 5));
        Assert.Equal(2, preview.Entities.Count); // staged segment + rubber band
        Assert.Empty(doc.State.Entities);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Erase_with_preselection_and_undo_restores_same_ids()
    {
        var (e, doc) = Create();
        Type(e, "LINE", "0,0", "10,0", "");
        var id = doc.State.DrawOrder.Single();
        e.Selection.Add([id]);
        Type(e, "E");
        Assert.Empty(doc.State.Entities);
        Assert.Equal(0, e.Selection.Count);
        Type(e, "U");
        Assert.Equal(id, doc.State.DrawOrder.Single());
    }

    [Fact]
    public void Erase_prompts_for_selection_when_none()
    {
        var (e, doc) = Create();
        Type(e, "PO", "1,1");
        Type(e, "ERASE");
        Assert.True(e.Prompt.Has(PromptInput.Selection));
        e.Selection.Add(doc.State.DrawOrder);
        Type(e, "");
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Snap_spacing_is_a_validated_undoable_setting()
    {
        var (e, doc) = Create();
        Type(e, "SNAP", "0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Type(e, "2.5");
        Assert.Equal(2.5, doc.State.SnapSpacing);
        Type(e, "U");
        Assert.Equal(10, doc.State.SnapSpacing);
    }

    [Fact]
    public void Zoom_requests_view_operations_and_never_touches_model()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var view = new RecordingView();
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault(), view: view);
        Type(e, "Z", "E");
        Type(e, "ZOOM", "2");
        Type(e, "ZOOM", "0,0", "10,10");
        Type(e, "ZOOM", "-1");
        Assert.Equal(["extents", "factor 2", "window"], view.Calls);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Pan_moves_the_view_by_the_displacement_without_changing_the_drawing()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var view = new RecordingView();
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault(), view: view);
        Type(e, "PAN", "10,0", "15,5");
        Type(e, "P", "0,0", "@-3,2");
        Type(e, "P", "1,1", "1,1");
        Assert.Equal(["pan 5,5", "pan -3,2"], view.Calls);
        Assert.True(e.IsIdle);
        Assert.False(doc.IsDirty);
    }

    private sealed class RecordingView : IViewController
    {
        public List<string> Calls { get; } = [];
        public void ZoomExtents() => Calls.Add("extents");
        public void ZoomWindow(Point2 corner1, Point2 corner2) => Calls.Add("window");
        public void ZoomFactor(double factor) => Calls.Add($"factor {factor}");
        public bool ZoomPrevious() => false;
        public void Pan(Vector2 delta) => Calls.Add(FormattableString.Invariant($"pan {delta.X},{delta.Y}"));
    }
}
