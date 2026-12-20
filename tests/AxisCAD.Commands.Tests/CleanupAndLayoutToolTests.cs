using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-064: PURGE, DIVIDE, MEASURE, ALIGN and OVERKILL.</summary>
public sealed class CleanupAndLayoutToolTests
{
    private static (CommandEngine Engine, CadDocument Doc) Drawing()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()), doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static List<Point2> Points(CadDocument doc) => [.. doc.State.ModelEntities.OfType<PointEntity>().Select(p => p.Location)];

    private static void Near(Point2 expected, Point2 actual) => Assert.True(expected.DistanceTo(actual) < 1e-9, $"expected {expected}, got {actual}");

    [Fact]
    public void Purge_removes_unused_layers_styles_and_nested_blocks_in_one_step_and_keeps_used_ones()
    {
        var (e, doc) = Drawing();
        Assert.True(LayerEdits.Create(doc, "Empty", out _).Success);
        Assert.True(LayerEdits.Create(doc, "Walls", out _, makeCurrent: true).Success);
        Type(e, "LINE", "0,0", "10,0", "");
        Type(e, "-STYLE", "N", "Notes", "");
        Type(e, "-STYLE", "C", "Standard", "");
        Type(e, "RECTANG", "0,0", "5,5");
        Type(e, "BLOCK", "Inner", "0,0");
        e.Selection.Add(doc.State.ModelEntities.OfType<PolylineEntity>().Select(p => p.Id));
        e.Enter();
        foreach (var insert in doc.State.ModelEntities.OfType<InsertEntity>().ToList())
        {
            Assert.True(doc.State.Entities.ContainsKey(insert.Id));
        }

        // Outer holds Inner; then every reference to Outer is erased, so both are unused.
        e.Selection.Add(doc.State.ModelEntities.OfType<InsertEntity>().Select(i => i.Id));
        Type(e, "BLOCK", "Outer", "0,0");
        e.Enter();
        e.Selection.Add(doc.State.ModelEntities.OfType<InsertEntity>().Select(i => i.Id));
        Type(e, "ERASE");
        Assert.Equal(2, doc.State.Blocks.Count);

        var unused = Unused.Find(doc.State);
        Assert.Contains(unused.Layers, l => l.Name == "Empty");
        Assert.DoesNotContain(unused.Layers, l => l.Name == "Walls");
        var undo = doc.UndoCount;
        Type(e, "PURGE", "");
        Assert.True(e.IsIdle);
        Assert.Equal(undo + 1, doc.UndoCount);
        Assert.Null(LayerEdits.FindByName(doc.State, "Empty"));
        Assert.NotNull(LayerEdits.FindByName(doc.State, "Walls"));
        Assert.DoesNotContain(doc.State.TextStyles, s => s.Name == "Notes");
        Assert.Empty(doc.State.Blocks);
        Type(e, "PURGE", "B");
        Assert.Contains(e.History, m => m.Text.StartsWith("Nothing to purge", StringComparison.Ordinal));
    }

    [Fact]
    public void Divide_places_points_or_aligned_blocks_at_equal_spacing()
    {
        var (e, doc) = Drawing();
        Type(e, "LINE", "0,0", "100,0", "");
        Type(e, "DIVIDE", "50,0", "4");
        Assert.True(e.IsIdle);
        var pts = Points(doc).OrderBy(p => p.X).ToList();
        Assert.Equal(3, pts.Count);
        Near(new Point2(25, 0), pts[0]);
        Near(new Point2(75, 0), pts[2]);

        Type(e, "CIRCLE", "0,200", "10");
        Type(e, "DIVIDE", "10,200", "4");
        Assert.Equal(7, Points(doc).Count); // a closed object gets one marker per segment, starting at 0°
        Assert.Contains(Points(doc), p => p.DistanceTo(new Point2(10, 200)) < 1e-9);

        Type(e, "RECTANG", "-1,-1", "1,1");
        Type(e, "BLOCK", "Tick", "0,0");
        e.Selection.Add(doc.State.ModelEntities.OfType<PolylineEntity>().Select(p => p.Id));
        e.Enter();
        Type(e, "LINE", "0,50", "0,150", "");
        Type(e, "DIVIDE", "0,100", "B", "Tick", "Y", "2");
        var tick = doc.State.ModelEntities.OfType<InsertEntity>().Single(i => i.Position.DistanceTo(new Point2(0, 100)) < 1e-9);
        Assert.Equal(Math.PI / 2, tick.Rotation, 1e-9);
    }

    [Fact]
    public void Measure_starts_at_the_end_nearest_the_pick_and_reports_the_remainder()
    {
        var (e, doc) = Drawing();
        Type(e, "LINE", "0,0", "100,0", "");
        Type(e, "MEASURE", "95,0", "30");
        var xs = Points(doc).Select(p => p.X).Order().ToList();
        Assert.Equal(3, xs.Count);
        Assert.Equal(10, xs[0], 9);
        Assert.Equal(70, xs[2], 9);
        Assert.Contains(e.History, m => m.Text.Contains("10.00 left over", StringComparison.Ordinal));

        Type(e, "MEASURE", "5,0", "200");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("shorter than one segment", StringComparison.Ordinal));
    }

    [Fact]
    public void Align_moves_turns_and_optionally_scales()
    {
        var (e, doc) = Drawing();
        Type(e, "LINE", "0,0", "10,0", "");
        var line = doc.State.ModelEntities.OfType<LineEntity>().Single();
        e.Selection.Add([line.Id]);
        Type(e, "ALIGN", "0,0", "100,100", "10,0", "100,120", "N");
        var aligned = doc.State.ModelEntities.OfType<LineEntity>().Single();
        Near(new Point2(100, 100), aligned.Start);
        Near(new Point2(100, 110), aligned.End);

        e.Selection.Add([aligned.Id]);
        Type(e, "ALIGN", "100,100", "0,0", "100,110", "30,0", "Y");
        aligned = doc.State.ModelEntities.OfType<LineEntity>().Single();
        Near(new Point2(0, 0), aligned.Start);
        Near(new Point2(30, 0), aligned.End);

        e.Selection.Add([aligned.Id]);
        Type(e, "ALIGN", "0,0", "5,5", ""); // move only
        Near(new Point2(5, 5), doc.State.ModelEntities.OfType<LineEntity>().Single().Start);
    }

    [Fact]
    public void Overkill_removes_duplicates_and_merges_overlapping_lines_but_not_touching_ones()
    {
        var (e, doc) = Drawing();
        Type(e, "LINE", "0,0", "10,0", "");
        Type(e, "LINE", "10,0", "0,0", "");    // duplicate, reversed
        Type(e, "LINE", "5,0", "20,0", "");    // overlaps: merged into 0..20
        Type(e, "LINE", "20,0", "30,0", "");   // touches end to end: kept
        Type(e, "CIRCLE", "50,50", "5");
        Type(e, "CIRCLE", "50,50", "5");       // duplicate
        Type(e, "LINE", "0,1", "10,1", "");    // parallel, not on the same line: kept
        var first = doc.State.ModelEntities.OfType<LineEntity>().First();
        e.Selection.Add(doc.State.Entities.Keys);
        var undo = doc.UndoCount;
        Type(e, "OVERKILL");
        Assert.Equal(undo + 1, doc.UndoCount);
        var lines = doc.State.ModelEntities.OfType<LineEntity>().ToList();
        Assert.Equal(3, lines.Count);
        var merged = lines.Single(l => l.Id == first.Id);
        Near(new Point2(0, 0), merged.Start);
        Near(new Point2(20, 0), merged.End);
        Assert.Single(doc.State.ModelEntities.OfType<CircleEntity>());
        Assert.Contains(e.History, m => m.Text == "2 duplicates removed; 1 overlapping line merged.");
    }
}
