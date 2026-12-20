using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>G-04, C-02, C-03: MOVE/COPY/ROTATE/SCALE/MIRROR through the command engine.</summary>
public class TransformCommandTests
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

    private static LineEntity AddLine(CadDocument doc, double x1, double y1, double x2, double y2, LayerId? layer = null)
    {
        var line = new LineEntity(EntityId.New(), layer ?? LayerId.Zero, new Point2(x1, y1), new Point2(x2, y2));
        using var tx = doc.BeginTransaction("seed");
        tx.Add(line);
        tx.Commit();
        return line;
    }

    private static T Get<T>(CadDocument doc, EntityId id) where T : Entity => (T)doc.State.Entities[id];

    [Fact]
    public void Move_with_preselection_keeps_identifier_and_is_one_undo_step()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 0, 0, 10, 0);
        e.Selection.Add([line.Id]);
        var undoBefore = doc.UndoCount;

        Type(e, "M", "0,0", "@5,5");

        Assert.True(e.IsIdle);
        var moved = Get<LineEntity>(doc, line.Id);
        Assert.Equal(new Point2(5, 5), moved.Start);
        Assert.Equal(new Point2(15, 5), moved.End);
        Assert.Equal(undoBefore + 1, doc.UndoCount);
        Assert.Equal(0, e.Selection.Count);

        Type(e, "U");
        Assert.Equal(line, Get<LineEntity>(doc, line.Id));
    }

    [Fact]
    public void Move_prompts_for_selection_when_nothing_is_preselected()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 0, 0, 10, 0);
        Type(e, "MOVE");
        Assert.True(e.Prompt.Has(PromptInput.Selection));

        e.Selection.Add([line.Id]); // canvas pick
        Type(e, "", "0,0", "0,7");
        Assert.Equal(new Point2(0, 7), Get<LineEntity>(doc, line.Id).Start);
    }

    [Fact]
    public void Move_with_empty_selection_reports_and_changes_nothing()
    {
        var (e, doc) = Create();
        AddLine(doc, 0, 0, 10, 0);
        var before = doc.State;
        Type(e, "MOVE", "");
        Assert.True(e.IsIdle);
        Assert.Same(before, doc.State);
        Assert.Contains(e.History, m => m.Text == "Nothing selected.");
    }

    [Fact]
    public void Move_esc_before_second_point_changes_nothing()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 0, 0, 10, 0);
        e.Selection.Add([line.Id]);
        var before = doc.State;
        Type(e, "MOVE", "0,0");
        Assert.True(e.Cancel());
        Assert.Same(before, doc.State);
    }

    [Fact]
    public void Relative_input_is_measured_from_the_base_point()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 0, 0, 10, 0);
        e.Selection.Add([line.Id]);
        Type(e, "COPY", "2,3", "@10,0", "@0,10", "");

        var copies = doc.State.OrderedEntities.OfType<LineEntity>().Where(l => l.Id != line.Id).ToList();
        Assert.Equal(2, copies.Count);
        Assert.Equal(new Point2(10, 0), copies[0].Start); // base + (10,0) - base
        Assert.Equal(new Point2(0, 10), copies[1].Start); // not chained from the first copy
    }

    [Fact]
    public void Copy_repeats_atomically_with_new_ids_and_undo_option()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 0, 0, 10, 0);
        e.Selection.Add([line.Id]);
        var undoBefore = doc.UndoCount;

        Type(e, "CO", "0,0", "0,10", "0,20", "0,30", "U");
        Assert.Single(doc.State.Entities); // staged only
        Type(e, "");

        Assert.Equal(3, doc.State.Entities.Count);
        Assert.Equal(undoBefore + 1, doc.UndoCount);
        Assert.Equal(3, doc.State.Entities.Keys.Distinct().Count());
        Assert.Equal(line, Get<LineEntity>(doc, line.Id)); // source untouched
        Assert.DoesNotContain(doc.State.OrderedEntities.OfType<LineEntity>(), l => l.Start.Y == 30);
    }

    [Fact]
    public void Copy_escape_discards_all_staged_copies()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 0, 0, 10, 0);
        e.Selection.Add([line.Id]);
        var before = doc.State;
        Type(e, "COPY", "0,0", "0,10", "0,20");
        e.Cancel();
        Assert.Same(before, doc.State);
    }

    [Fact]
    public void Copy_preview_shows_staged_and_cursor_copies()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 0, 0, 10, 0);
        e.Selection.Add([line.Id]);
        Type(e, "COPY", "0,0", "0,10");
        var preview = e.BuildPreview(new Point2(0, 20));
        Assert.Equal(2, preview.Entities.Count);
        Assert.All(preview.Entities, p => Assert.False(doc.State.Entities.ContainsKey(p.Id) && p.Id != line.Id));
    }

    [Fact]
    public void Rotate_90_degrees_is_exact()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 10, 0, 20, 0);
        e.Selection.Add([line.Id]);
        Type(e, "RO", "0,0", "90");
        var r = Get<LineEntity>(doc, line.Id);
        Assert.Equal(new Point2(0, 10), r.Start);
        Assert.Equal(new Point2(0, 20), r.End);
    }

    [Fact]
    public void Rotate_by_reference_aligns_to_new_angle()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 0, 0, 10, 10); // at 45 degrees
        e.Selection.Add([line.Id]);
        Type(e, "ROTATE", "0,0", "R", "0,0", "10,10", "90");
        var r = Get<LineEntity>(doc, line.Id);
        Assert.Equal(0, r.End.X, 1e-9);
        Assert.Equal(Math.Sqrt(200), r.End.Y, 1e-9);
    }

    [Fact]
    public void Rotate_by_picked_point_uses_its_direction()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 1, 0, 2, 0);
        e.Selection.Add([line.Id]);
        Type(e, "ROTATE", "0,0");
        e.SubmitPoint(new Point2(-5, 0));
        var r = Get<LineEntity>(doc, line.Id);
        Assert.Equal(new Point2(-1, 0), r.Start);
    }

    [Fact]
    public void Scale_factor_and_reference()
    {
        var (e, doc) = Create();
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(10, 0), 5);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(circle);
            tx.Commit();
        }

        e.Selection.Add([circle.Id]);
        Type(e, "SC", "0,0", "2");
        var c = Get<CircleEntity>(doc, circle.Id);
        Assert.Equal(new Point2(20, 0), c.Center);
        Assert.Equal(10, c.Radius);

        e.Selection.Add([circle.Id]);
        Type(e, "SCALE", "0,0", "R", "20", "5"); // reference 20 -> new 5 = factor 0.25
        c = Get<CircleEntity>(doc, circle.Id);
        Assert.Equal(new Point2(5, 0), c.Center);
        Assert.Equal(2.5, c.Radius);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    public void Scale_rejects_non_positive_factor(string factor)
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 0, 0, 10, 0);
        e.Selection.Add([line.Id]);
        var before = doc.State;
        Type(e, "SCALE", "0,0", factor);
        Assert.False(e.IsIdle);
        Assert.Same(before, doc.State);
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
    }

    [Fact]
    public void Mirror_default_keeps_source_and_flips_bulge()
    {
        var (e, doc) = Create();
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new PolylineVertex(new Point2(1, 0), 1), new PolylineVertex(new Point2(3, 0))], false);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(pl);
            tx.Commit();
        }

        e.Selection.Add([pl.Id]);
        Type(e, "MI", "0,0", "0,10", "");

        Assert.Equal(2, doc.State.Entities.Count);
        var mirrored = doc.State.OrderedEntities.OfType<PolylineEntity>().Single(p => p.Id != pl.Id);
        Assert.Equal(new Point2(-1, 0), mirrored.Vertices[0].Position);
        Assert.Equal(-1, mirrored.Vertices[0].Bulge);
        Assert.Equal(pl, Get<PolylineEntity>(doc, pl.Id));
    }

    [Fact]
    public void Mirror_with_erase_replaces_source()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 1, 1, 3, 1);
        e.Selection.Add([line.Id]);
        Type(e, "MIRROR", "0,0", "10,0", "Y");
        Assert.Single(doc.State.Entities);
        Assert.Equal(new Point2(1, -1), Get<LineEntity>(doc, line.Id).Start);
    }

    [Fact]
    public void Locked_layer_objects_are_not_taken_into_the_selection()
    {
        var (e, doc) = Create();
        var lockedId = LayerId.New();
        using (var tx = doc.BeginTransaction("layer"))
        {
            tx.Update(s => s with { Layers = s.Layers.Add(new Layer(lockedId, "Locked") { IsLocked = true }) });
            tx.Commit();
        }

        var line = AddLine(doc, 0, 0, 1, 0, lockedId);
        e.Selection.Add([line.Id]);
        var before = doc.State;
        Type(e, "MOVE");
        Assert.True(e.Prompt.Has(PromptInput.Selection)); // preselection was not eligible
        Type(e, "");
        Assert.Same(before, doc.State);
    }

    [Fact]
    public void Composition_of_rotate_scale_mirror_then_undo_restores_exactly()
    {
        var (e, doc) = Create();
        var line = AddLine(doc, 1.25, 2.5, 7.75, -3.5);
        var original = doc.State;
        foreach (var script in new[] { new[] { "RO", "1,1", "37.5" }, ["SC", "2,-1", "1.75"], ["MI", "0,0", "3,4", "Y"], ["M", "0,0", "@-2.5,9"] })
        {
            e.Selection.Add([line.Id]);
            Type(e, script);
            Assert.True(e.IsIdle);
        }

        Assert.Equal(5, doc.UndoCount); // seed + 4 edits
        for (var i = 0; i < 4; i++)
        {
            doc.Undo();
        }

        Assert.True(doc.State.ContentEquals(original));
    }

    [Fact]
    public void Large_selection_preview_falls_back_to_outline()
    {
        var (e, doc) = Create();
        using (var tx = doc.BeginTransaction("seed"))
        {
            for (var i = 0; i < Edit.SelectionEditCommand.MaxPreviewEntities + 1; i++)
            {
                tx.Add(new PointEntity(EntityId.New(), LayerId.Zero, new Point2(i, 0)));
            }

            tx.Commit();
        }

        e.Selection.Add(doc.State.DrawOrder);
        Type(e, "MOVE", "0,0");
        var preview = e.BuildPreview(new Point2(0, 5));
        Assert.Empty(preview.Entities);
        Assert.Equal(5, preview.Guides.Count); // 4 outline edges + rubber band
    }

    [Fact]
    public void Exact_quarter_turn_sincos()
    {
        Assert.Equal((1.0, 0.0), Transform2.ExactSinCos(Math.PI / 2));
        Assert.Equal((0.0, -1.0), Transform2.ExactSinCos(-Math.PI));
        Assert.Equal((-1.0, 0.0), Transform2.ExactSinCos(-Math.PI / 2));
        var (s, c) = Transform2.ExactSinCos(0.3);
        Assert.Equal(Math.Sin(0.3), s);
        Assert.Equal(Math.Cos(0.3), c);
    }
}
