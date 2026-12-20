using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>
/// Milestone 3 gate fixtures (docs/TESTING.md): an imperial two-bedroom plan and a 30 m × 20 m metric subdivision,
/// both drawn here through the command engine with the M1–M3 tools. Each is checked against hand-computed values,
/// round-tripped through the native format, and compared with the committed file in fixtures/. Set
/// AXISCAD_WRITE_FIXTURES=1 to regenerate the committed files after an intended change.
/// </summary>
public class FixtureTests
{
    private const string ResidentialFile = "two-bedroom-plan.axcad";
    private const string SubdivisionFile = "subdivision-30x20m.axcad";

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
            Assert.DoesNotContain(e.History.TakeLast(3), m => m.Kind == CommandMessageKind.Error);
        }
    }

    private static CommandEngine Engine(LengthUnit units) =>
        new(new CadDocument(units), CommandCatalog.CreateDefault()) { PickRadius = 0.5 };

    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ two-bedroom plan (inches)

    /// <summary>
    /// 36'×28' house with 6" exterior walls (solid hatch), two 12'×12' bedrooms, an 8'×8' bath with a 12" tile
    /// (cross) hatch, a living/kitchen space, room labels, overall associative dimensions, a Door block placed three
    /// times and a BedroomSet block that nests a Bed block, placed twice.
    /// </summary>
    private static CadDocument BuildResidential()
    {
        var e = Engine(LengthUnit.Inch);
        Type(e, "RECTANG", "0,0", "432,336");          // exterior face
        Type(e, "RECTANG", "6,6", "426,330");          // interior face
        Type(e, "RECTANG", "6,6", "150,150");          // bedroom 1
        Type(e, "RECTANG", "154,6", "298,150");        // bedroom 2
        Type(e, "RECTANG", "302,6", "398,102");        // bath
        Type(e, "RECTANG", "6,154", "426,330");        // living / kitchen

        var ids = e.Document.State.DrawOrder;
        e.Selection.Add([ids[0], ids[1]]);
        Type(e, "H", "P", "S", "");                   // wall hatch between the two faces
        e.Selection.Add([ids[4]]);
        Type(e, "H", "P", "C", "A", "0", "S", "12", ""); // bath floor tiles

        // Door at bedroom 1 (hinge 114,150, swinging into the room), made into a block and placed twice more.
        var d = 36 * Math.Sqrt(0.5);
        Type(e, "LINE", "114,150", "114,114", "");
        Type(e, "ARC", "78,150", $"{F(114 - d)},{F(150 - d)}", "114,114");
        var door = e.Document.State.DrawOrder.TakeLast(2).ToList();
        Type(e, "B", "Door", "114,150");
        e.Selection.Add(door);
        Type(e, "");
        Type(e, "I", "Door", "262,150");
        Type(e, "I", "Door", "362,102");

        // Bed (queen 60"×80" with pillow line), then BedroomSet = Bed + nightstand, placed in both bedrooms.
        Type(e, "RECTANG", "20,20", "80,100");
        Type(e, "LINE", "20,90", "80,90", "");
        var bed = e.Document.State.DrawOrder.TakeLast(2).ToList();
        Type(e, "B", "Bed", "20,20");
        e.Selection.Add(bed);
        Type(e, "");
        var bedInsert = e.Document.State.DrawOrder[^1];
        Type(e, "RECTANG", "84,20", "102,38");
        var nightstand = e.Document.State.DrawOrder[^1];
        Type(e, "B", "BedroomSet", "20,20");
        e.Selection.Add([bedInsert, nightstand]);
        Type(e, "");
        Type(e, "I", "BedroomSet", "168,20");

        Type(e, "TEXT", "24,120", "6", "", "BEDROOM 1", "");
        Type(e, "TEXT", "172,120", "6", "", "BEDROOM 2", "");
        Type(e, "TEXT", "320,60", "6", "", "BATH", "");
        Type(e, "TEXT", "24,300", "6", "", "LIVING / KITCHEN", "");

        Type(e, "DLI", "0,0", "432,0", "216,-36");
        Type(e, "DLI", "432,0", "432,336", "468,168");
        return e.Document;
    }

    private static void AssertResidential(DrawingState s)
    {
        Assert.Null(s.Validate(Tolerance.Default));
        Assert.Equal(LengthUnit.Inch, s.Units);

        // Model polygons in square inches: bath 8'×8', two 12'×12' bedrooms (144 sq ft each), living/kitchen 35'×14'8",
        // interior face 35'×27', exterior face 36'×28'. The bed and nightstand rectangles live inside block definitions.
        var areas = s.Entities.Values.OfType<PolylineEntity>().Where(p => p.IsClosed).Select(p => Math.Round(Math.Abs(p.SignedArea!.Value), 6)).Order().ToList();
        Assert.Equal([9216, 20736, 20736, 73920, 136080, 145152], areas);
        Assert.Equal([4800, 324], s.Blocks.Single(b => b.Name == "BedroomSet").Entities.OfType<InsertEntity>().Single().Block.Entities
            .OfType<PolylineEntity>().Select(p => Math.Abs(p.SignedArea!.Value))
            .Concat(s.Blocks.Single(b => b.Name == "BedroomSet").Entities.OfType<PolylineEntity>().Select(p => Math.Abs(p.SignedArea!.Value))));

        var hatches = s.Entities.Values.OfType<HatchEntity>().ToList();
        Assert.Equal(2, hatches.Count);
        Assert.Equal(9072, hatches.Single(h => h.Pattern.Kind == HatchPatternKind.Solid).Area, 1e-6);   // 63 sq ft of wall
        var tiles = hatches.Single(h => h.Pattern.Kind == HatchPatternKind.Cross);
        Assert.Equal(9216, tiles.Area, 1e-6);                                                            // 8'×8' bath
        Assert.Equal(12, tiles.Pattern.EffectiveSpacing, 1e-12);
        Assert.All(hatches, h => Assert.True(h.IsAssociative));

        var blocks = s.Blocks.ToDictionary(b => b.Name);
        Assert.Equal(["Bed", "BedroomSet", "Door"], blocks.Keys.Order());
        Assert.Equal(1, blocks["BedroomSet"].Depth);
        Assert.Same(blocks["Bed"], blocks["BedroomSet"].Entities.OfType<InsertEntity>().Single().Block);
        var inserts = s.Entities.Values.OfType<InsertEntity>().ToList();
        Assert.Equal(3, inserts.Count(i => i.Block.Name == "Door"));
        Assert.Equal(2, inserts.Count(i => i.Block.Name == "BedroomSet"));
        var second = inserts.Single(i => i.Block.Name == "BedroomSet" && i.Position == new Point2(168, 20));
        Assert.Equal(new Bounds2(168, 20, 250, 100), second.Bounds);                                     // inside bedroom 2

        var dims = s.Entities.Values.OfType<DimensionEntity>().OrderBy(x => x.Rotation).ToList();
        Assert.Equal(2, dims.Count);
        Assert.Equal(432, dims[0].Measurement, 1e-9);
        Assert.Equal("36'-0\"", dims[0].DisplayText);
        Assert.Equal(336, dims[1].Measurement, 1e-9);
        Assert.Equal("28'-0\"", dims[1].DisplayText);
        Assert.All(dims, x => Assert.True(x.IsAssociative));

        Assert.Equal(["BATH", "BEDROOM 1", "BEDROOM 2", "LIVING / KITCHEN"], s.Entities.Values.OfType<TextEntity>().Select(t => t.Content).Order(StringComparer.Ordinal));
    }

    // ------------------------------------------------------------------ subdivision (metres)

    /// <summary>
    /// 30 m × 20 m property divided into ten 6 m × 10 m plots (two rows of five, made with ARRAY), labelled P1–P10,
    /// with associative frontage and depth dimensions and plot P10 hatched as a reserve (lines at 45°, 0.5 m).
    /// </summary>
    private static CadDocument BuildSubdivision()
    {
        var e = Engine(LengthUnit.Meter);
        Type(e, "RECTANG", "0,0", "30,20");
        Type(e, "RECTANG", "0,0", "6,10");
        e.Selection.Add([e.Document.State.DrawOrder[^1]]);
        Type(e, "ARRAY", "", "2", "5", "10", "6");
        for (var k = 0; k < 10; k++)
        {
            var (x, y) = (6 * (k % 5), 10 * (k / 5));
            Type(e, "TEXT", $"{x + 2.5},{y + 4.75}", "0.5", "", $"P{k + 1}", "");
        }

        Type(e, "DLI", "0,0", "30,0", "15,-3");
        Type(e, "DLI", "0,0", "0,20", "-3,10");
        Type(e, "DLI", "0,20", "6,20", "3,22");
        Type(e, "H", "P", "L", "A", "45", "S", "0.5", "I", "27,15", "");
        return e.Document;
    }

    private static void AssertSubdivision(DrawingState s)
    {
        Assert.Null(s.Validate(Tolerance.Default));
        Assert.Equal(LengthUnit.Meter, s.Units);

        var closed = s.Entities.Values.OfType<PolylineEntity>().Where(p => p.IsClosed).ToList();
        var boundary = Assert.Single(closed, p => Math.Abs(Math.Abs(p.SignedArea!.Value) - 600) < 1e-9);
        var plots = closed.Where(p => !ReferenceEquals(p, boundary)).ToList();
        Assert.Equal(10, plots.Count);
        Assert.All(plots, p => Assert.Equal(60, Math.Abs(p.SignedArea!.Value), 1e-9));
        Assert.Equal(600, plots.Sum(p => Math.Abs(p.SignedArea!.Value)), 1e-9);
        var cells = plots.Select(p => (X: (int)Math.Round(p.Bounds.MinX), Y: (int)Math.Round(p.Bounds.MinY))).Order().ToList();
        var expectedCells = Enumerable.Range(0, 10).Select(k => (X: 6 * (k % 5), Y: 10 * (k / 5))).Order().ToList();
        Assert.Equal(expectedCells, cells);                                                    // the plots tile the property exactly
        Assert.All(plots, p => Assert.True(boundary.Bounds.Contains(p.Bounds)));

        var labels = s.Entities.Values.OfType<TextEntity>().ToList();
        Assert.Equal(10, labels.Count);
        foreach (var t in labels)
        {
            var k = int.Parse(t.Content[1..], CultureInfo.InvariantCulture) - 1;
            var cell = new Bounds2(6 * (k % 5), 10 * (k / 5), (6 * (k % 5)) + 6, (10 * (k / 5)) + 10);
            Assert.True(cell.Contains(t.Bounds), $"{t.Content} lies inside its plot");
        }

        var dims = s.Entities.Values.OfType<DimensionEntity>().Select(d => d.DisplayText).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["20.00", "30.00", "6.00"], dims);
        Assert.All(s.Entities.Values.OfType<DimensionEntity>(), d => Assert.True(d.IsAssociative));

        var reserve = Assert.Single(s.Entities.Values.OfType<HatchEntity>());
        Assert.Equal(60, reserve.Area, 1e-9);
        Assert.Equal(new Bounds2(24, 10, 30, 20), reserve.Bounds);
        Assert.True(reserve.IsAssociative);
        Assert.Equal(Math.PI / 4, reserve.Pattern.Angle, 1e-12);
    }

    // ------------------------------------------------------------------ tests

    [Fact]
    public void Residential_plan_built_with_commands_meets_its_expected_values_and_round_trips()
    {
        var doc = BuildResidential();
        AssertResidential(doc.State);
        AssertResidential(RoundTrip(doc));
        WriteIfRequested(doc, ResidentialFile);
    }

    [Fact]
    public void Subdivision_built_with_commands_meets_its_expected_values_and_round_trips()
    {
        var doc = BuildSubdivision();
        AssertSubdivision(doc.State);
        AssertSubdivision(RoundTrip(doc));
        WriteIfRequested(doc, SubdivisionFile);

        // AREA reports the same plot area the fixture states.
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.5 };
        e.SubmitText("AREA");
        e.SubmitText("O");
        e.SubmitText("3,0");
        Assert.Contains(e.History, m => m.Text.Contains("Area = " + AxisCAD.Commands.Input.LengthFormatter.For(LengthUnit.Meter).FormatArea(60), StringComparison.Ordinal));
    }

    [Fact]
    public void Committed_fixture_files_open_and_meet_their_expected_values()
    {
        AssertResidential(NativeFormat.Load(FixturePath(ResidentialFile)).State);
        AssertSubdivision(NativeFormat.Load(FixturePath(SubdivisionFile)).State);
    }

    private static DrawingState RoundTrip(CadDocument doc)
    {
        var loaded = NativeFormat.Read(new MemoryStream(NativeFormat.Serialize(doc.DocumentId, doc.State))).State;
        Assert.True(loaded.ContentEquals(doc.State));
        return loaded;
    }

    private static void WriteIfRequested(CadDocument doc, string name)
    {
        if (Environment.GetEnvironmentVariable("AXISCAD_WRITE_FIXTURES") == "1")
        {
            NativeFormat.Save(FixturePath(name), doc.DocumentId, doc.State);
        }
    }

    private static string FixturePath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AxisCAD.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "fixtures", name);
    }
}
