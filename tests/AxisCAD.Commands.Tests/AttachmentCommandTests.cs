using System.Collections.Immutable;
using AxisCAD.Commands.Blocks;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-051/D-052 through the command engine: attached drawings (XATTACH's insert, XREF reload, bind, detach) and images (IMAGEATTACH, IMAGE).</summary>
public class AttachmentCommandTests
{
    private const double Eps = 1e-9;

    /// <summary>Stands in for the desktop: "files" are drawings and image names held in memory.</summary>
    private sealed class FakeHost : IViewController, IAttachmentHost
    {
        public Dictionary<string, DrawingState> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> Pictures { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int Reloads { get; private set; }

        public (DrawingState? State, string? Problem) ReadDrawing(string storedPath) =>
            Files.TryGetValue(storedPath, out var s) ? (s, null) : (null, $"{storedPath} was not found.");

        public string? ImageProblem(string storedPath) => Pictures.Contains(storedPath) ? null : "not found";

        public void ReloadImages() => Reloads++;

        public void ZoomExtents()
        {
        }

        public void ZoomWindow(Point2 corner1, Point2 corner2)
        {
        }

        public void ZoomFactor(double factor)
        {
        }

        public void Pan(Vector2 delta)
        {
        }

        public bool ZoomPrevious() => false;
    }

    private static (CommandEngine Engine, CadDocument Doc, FakeHost Host) Create(LengthUnit units = LengthUnit.Millimeter)
    {
        var doc = new CadDocument(units);
        var host = new FakeHost();
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.25, View = host }, doc, host);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    /// <summary>A site drawing: a wall line on layer "Walls" and a tree circle on layer 0.</summary>
    private static DrawingState Site(double wallLength)
    {
        var walls = new Layer(LayerId.New(), "Walls");
        var empty = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        Entity[] entities =
        [
            new LineEntity(EntityId.New(), walls.Id, Point2.Origin, new Point2(wallLength, 0)),
            new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(5, 5), 1),
        ];
        return empty with
        {
            Layers = empty.Layers.Add(walls),
            Entities = entities.ToImmutableDictionary(x => x.Id, x => x),
            DrawOrder = [.. entities.Select(x => x.Id)],
        };
    }

    private static void Attach(CommandEngine e, string name, DrawingState source, string path, Point2 at)
    {
        e.Run(new InsertCommand(new IncomingBlock(name, source, redefineExisting: false) { ExternalPath = path }));
        e.SubmitPoint(at);
    }

    [Fact]
    public void An_attached_drawing_is_an_external_block_with_dependent_layers()
    {
        var (e, doc, host) = Create();
        host.Files["site.axcad"] = Site(10);
        Attach(e, "site", host.Files["site.axcad"], "site.axcad", new Point2(100, 0));

        var block = Assert.Single(ExternalReferences.All(doc.State));
        Assert.Equal("site.axcad", block.ExternalPath);
        Assert.Null(block.ExternalProblem);
        Assert.Equal(2, block.Entities.Length);
        Assert.Contains(doc.State.Layers, l => l.Name == "site$Walls");
        var insert = Assert.Single(doc.State.Entities.Values.OfType<InsertEntity>());
        Assert.Equal(new Point2(100, 0), insert.Position);
    }

    [Fact]
    public void Reload_picks_up_changes_and_reports_missing_files()
    {
        var (e, doc, host) = Create();
        host.Files["site.axcad"] = Site(10);
        Attach(e, "site", host.Files["site.axcad"], "site.axcad", Point2.Origin);

        host.Files["site.axcad"] = Site(25); // the file changed on disk
        Type(e, "XREF", "R");
        var line = Assert.Single(ExternalReferences.All(doc.State)[0].Entities.OfType<LineEntity>());
        Assert.Equal(25, line.Length, Eps);
        Assert.Equal(new Bounds2(0, 0, 25, 6), doc.State.Entities.Values.Single().Bounds);

        host.Files.Clear(); // the file is gone
        Type(e, "XREF", "R");
        var block = ExternalReferences.All(doc.State)[0];
        Assert.NotNull(block.ExternalProblem);
        Assert.Contains(e.History, m => m.Text.Contains("could not be loaded", StringComparison.Ordinal));

        // Reloading is one undo step.
        Assert.True(doc.Undo());
        Assert.Null(ExternalReferences.All(doc.State)[0].ExternalProblem);
    }

    [Fact]
    public void Bind_makes_an_ordinary_block_and_detach_removes_every_reference()
    {
        var (e, doc, host) = Create();
        host.Files["site.axcad"] = Site(10);
        Attach(e, "site", host.Files["site.axcad"], "site.axcad", Point2.Origin);
        Attach(e, "site", host.Files["site.axcad"], "site.axcad", new Point2(50, 0)); // the same reference again

        Assert.Equal(2, doc.State.Entities.Values.OfType<InsertEntity>().Count());
        Assert.Single(doc.State.Blocks);

        Type(e, "XREF", "B", "site");
        Assert.Empty(ExternalReferences.All(doc.State));
        Assert.False(doc.State.Blocks[0].IsExternal);
        Assert.Equal(2, doc.State.Blocks[0].Entities.Length);
        Assert.True(doc.Undo());

        Type(e, "XREF", "D", "nothing");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("No external reference", StringComparison.Ordinal));
        Type(e, "site");
        Assert.Empty(doc.State.Blocks);
        Assert.Empty(doc.State.Entities);
        Assert.True(doc.Undo());
        Assert.Equal(2, doc.State.Entities.Count);
    }

    [Fact]
    public void Load_marks_a_missing_reference_and_bind_refuses_it()
    {
        var (e, doc, host) = Create();
        host.Files["site.axcad"] = Site(10);
        Attach(e, "site", host.Files["site.axcad"], "site.axcad", Point2.Origin);
        var state = ExternalReferences.Load(doc.State, _ => (null, "gone"));
        var block = Assert.Single(ExternalReferences.All(state));
        Assert.Equal("gone", block.ExternalProblem);
        Assert.Null(ExternalReferences.Bind(state, "site", out var error));
        Assert.Contains("not loaded", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Block_editor_refuses_an_external_reference()
    {
        var (e, doc, host) = Create();
        host.Files["site.axcad"] = Site(10);
        Attach(e, "site", host.Files["site.axcad"], "site.axcad", Point2.Origin);
        Type(e, "BEDIT", "site");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error);
        Assert.True(ExternalReferences.All(doc.State)[0].IsExternal);
    }

    [Fact]
    public void Image_attach_places_a_picture_at_96_dpi_or_a_typed_width()
    {
        var (e, doc, _) = Create(LengthUnit.Millimeter);
        e.Run(new ImageAttachCommand("photos/plan.png", 960, 480));
        e.SubmitPoint(new Point2(10, 20));
        Type(e, "");
        var image = Assert.Single(doc.State.Entities.Values.OfType<ImageEntity>());
        Assert.Equal(254, image.Width, 1e-9); // 960 px at 96 per inch is 10 inches
        Assert.Equal(127, image.Height, 1e-9);
        Assert.Equal("plan.png", image.FileName);
        Assert.True(doc.Undo());

        e.Run(new ImageAttachCommand("photos/plan.png", 960, 480));
        e.SubmitPoint(Point2.Origin);
        e.SubmitPoint(new Point2(0, 100)); // second point: width 100, turned 90°
        image = Assert.Single(doc.State.Entities.Values.OfType<ImageEntity>());
        Assert.Equal(100, image.Width, 1e-9);
        Assert.Equal(50, image.Height, 1e-9);
        Assert.True(image.Corners[2].DistanceTo(new Point2(-50, 100)) < 1e-9);
    }

    [Fact]
    public void Image_lists_detaches_and_hides_frames()
    {
        var (e, doc, host) = Create();
        host.Pictures.Add("a.png");
        e.Run(new ImageAttachCommand("a.png", 10, 10));
        e.SubmitPoint(Point2.Origin);
        Type(e, "5");
        e.Run(new ImageAttachCommand("b.png", 10, 10));
        e.SubmitPoint(new Point2(20, 0));
        Type(e, "5");

        Type(e, "IMAGE", "L");
        Assert.Contains(e.History, m => m.Text.Contains("a.png", StringComparison.Ordinal) && m.Text.Contains("found", StringComparison.Ordinal));
        Assert.Contains(e.History, m => m.Text.Contains("b.png", StringComparison.Ordinal) && m.Text.Contains("not found", StringComparison.Ordinal));

        Type(e, "IMAGE", "F", "OFF");
        Assert.All(doc.State.Entities.Values.OfType<ImageEntity>(), i => Assert.False(i.ShowFrame));
        var image = doc.State.Entities.Values.OfType<ImageEntity>().First();
        Assert.Single(image.Display()); // the picture only, no frame lines

        Type(e, "IMAGE", "R");
        Assert.Equal(1, host.Reloads);

        Type(e, "IMAGE", "D", "b.png");
        Assert.Single(doc.State.Entities.Values.OfType<ImageEntity>());
    }

    [Fact]
    public void Image_grips_move_and_resize_keeping_proportions()
    {
        var image = ImageEntity.Place(EntityId.New(), LayerId.Zero, "a.png", Point2.Origin, 20, 0, 200, 100);
        Assert.Equal([Point2.Origin, new Point2(20, 10)], Edit.Grips.For(image));
        var moved = (ImageEntity)Edit.Grips.Apply(image, 0, new Point2(5, 5))!;
        Assert.Equal(new Point2(5, 5), moved.Origin);
        var bigger = (ImageEntity)Edit.Grips.Apply(image, 1, new Point2(40, 20))!;
        Assert.Equal(40, bigger.Width, Eps);
        Assert.Equal(20, bigger.Height, Eps);
    }
}
