using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using DxfVersion = AxisCAD.IO.Dxf.DxfVersion;

namespace AxisCAD.IO.Tests;

/// <summary>D-049–D-052 in files: regions, gradient fills, attached images and external references in .axcad (schema 12) and DXF.</summary>
public class AttachFormatTests
{
    private static RegionEntity Region()
    {
        var outer = Loop2.TryFromPoints([new Point2(0, 0), new Point2(10, 0), new Point2(10, 10), new Point2(0, 10)], 1e-9, out _)!;
        var hole = Loop2.TryCreate([Curve2.Circle(new Point2(5, 5), 2)], 1e-9, out _)!;
        return new RegionEntity(EntityId.New(), LayerId.Zero, [RegionLoop.From(outer), RegionLoop.From(hole)]);
    }

    private static HatchEntity Gradient() =>
        new(EntityId.New(), LayerId.Zero,
            [HatchGeometry.LoopFrom(new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(30, 0), 4), out _)!],
            new HatchPattern(HatchPatternKind.Gradient, 0.5, 1, 1, Point2.Origin) { Gradient = GradientShape.Cylinder, GradientColor = CadColor.FromRgb(10, 200, 30) })
        {
            IsDetached = true,
            Color = CadColor.FromRgb(200, 0, 0),
        };

    private static ImageEntity Image() =>
        ImageEntity.Place(EntityId.New(), LayerId.Zero, "pictures/site photo.png", new Point2(50, 0), 40, 0.25, 400, 300) with { ShowFrame = false };

    private static DrawingState State(bool external)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using var tx = doc.BeginTransaction("seed");
        tx.Add(Region());
        tx.Add(Gradient());
        tx.Add(Image());
        if (external)
        {
            var block = new BlockDefinition(BlockId.New(), "site", Point2.Origin,
                [new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(3, 0))]) { ExternalPath = "../shared/site.axcad" };
            tx.Update(s => BlockEdits.Define(s, block));
            tx.Add(new InsertEntity(EntityId.New(), LayerId.Zero, tx.Working.FindBlock(block.Id)!, new Point2(0, 50)));
        }

        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void Regions_gradients_and_images_round_trip_in_schema_12()
    {
        var state = State(external: false);
        Assert.Equal(NativeFormat.AttachSchemaVersion, NativeFormat.SchemaVersionFor(state));
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), state);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;
        Assert.True(loaded.ContentEquals(state));

        var region = loaded.Entities.Values.OfType<RegionEntity>().Single();
        Assert.Equal(100 - (Math.PI * 4), region.Area, 1e-9);
        var image = loaded.Entities.Values.OfType<ImageEntity>().Single();
        Assert.Equal("pictures/site photo.png", image.Path);
        Assert.False(image.ShowFrame);
        Assert.Equal(GradientShape.Cylinder, loaded.Entities.Values.OfType<HatchEntity>().Single().Pattern.Gradient);

        // Without any of them a drawing keeps its older version.
        Assert.True(NativeFormat.SchemaVersionFor(new CadDocument(LengthUnit.Millimeter).State) < NativeFormat.AttachSchemaVersion);
    }

    [Fact]
    public void A_gradient_in_an_older_schema_is_refused()
    {
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), State(external: false));
        var text = Encoding.UTF8.GetString(bytes).Replace("\"schemaVersion\": 12", "\"schemaVersion\": 11", StringComparison.Ordinal);
        Assert.Contains("\"schemaVersion\": 11", text, StringComparison.Ordinal);
        Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
    }

    [Fact]
    public void An_external_reference_is_saved_as_its_path_without_contents()
    {
        var state = State(external: true);
        var text = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), state));
        Assert.Contains("../shared/site.axcad", text, StringComparison.Ordinal);

        var loaded = NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))).State;
        var block = loaded.Blocks.Single();
        Assert.True(block.IsExternal);
        Assert.Empty(block.Entities); // contents come from the file when the drawing is opened
        Assert.NotNull(block.ExternalProblem);
        Assert.Single(loaded.Entities.Values.OfType<InsertEntity>());
    }

    [Fact]
    public void Dxf_writes_gradients_images_regions_and_references_and_reads_them_back()
    {
        var state = State(external: true);
        var export = DxfExporter.Prepare(state, "attach.dxf", DxfVersion.R2018);
        Assert.Contains(export.Report.Issues, i => i.Type == "Region" && i.Outcome == DxfOutcome.Degraded);
        Assert.Contains(export.Report.Issues, i => i.Type == "XREF" && i.Outcome == DxfOutcome.Degraded);

        var back = DxfImporter.Import(new MemoryStream(export.Content), "attach.dxf", null, TestContext.Current.CancellationToken).State;
        var hatch = back.Entities.Values.OfType<HatchEntity>().Single(h => h.Pattern.Kind == HatchPatternKind.Gradient);
        Assert.Equal(GradientShape.Cylinder, hatch.Pattern.Gradient);
        Assert.Equal(CadColor.FromRgb(10, 200, 30), hatch.Pattern.GradientColor);
        Assert.Equal(CadColor.FromRgb(200, 0, 0), hatch.Color);

        // The picture's link cannot be written (the DXF library refuses IMAGE): its frame is, and the loss is reported.
        Assert.Contains(export.Report.Issues, i => i.Type == "Image" && i.Outcome == DxfOutcome.Degraded);
        Assert.DoesNotContain(back.Entities.Values, e => e is ImageEntity);
        var original = state.Entities.Values.OfType<ImageEntity>().Single();
        Assert.Contains(back.Entities.Values, e => e is PolylineEntity { IsClosed: true } p && p.Vertices[0].Position.DistanceTo(original.Origin) < 1e-9);

        // The region became its boundary curves: the square's polyline and the circle's two arcs (or a circle).
        Assert.DoesNotContain(back.Entities.Values, e => e is RegionEntity);
        Assert.True(back.Entities.Values.Count(e => e is PolylineEntity or LineEntity or ArcEntity or CircleEntity) >= 2);

        // The external reference was written as an ordinary block.
        Assert.Contains(back.Blocks, b => b.Name == "site" && !b.IsExternal && b.Entities.Length == 1);

        // A second, independent reader accepts the file.
        var other = IxMilia.Dxf.DxfFile.Load(new MemoryStream(export.Content));
        Assert.Contains(other.Entities, e => e is IxMilia.Dxf.Entities.DxfHatch);
    }

    [Fact]
    public void A_dxf_image_from_another_program_becomes_an_attached_image()
    {
        var state = DxfImporter.Import(new MemoryStream(Encoding.UTF8.GetBytes(ImageDxf())), "img.dxf", null, TestContext.Current.CancellationToken).State;
        var placed = Assert.Single(state.Entities.Values.OfType<ImageEntity>());
        Assert.Equal("pictures/plan.png", placed.Path);
        Assert.Equal(200, placed.PixelWidth);
        Assert.Equal(100, placed.PixelHeight);
        Assert.True(placed.Origin.DistanceTo(new Point2(10, 20)) < 1e-9);
        Assert.Equal(100, placed.Width, 1e-9);
        Assert.Equal(50, placed.Height, 1e-9);
    }

    /// <summary>
    /// A DXF with one IMAGE as other programs write it. The DXF library writes the IMAGEDEF but refuses the IMAGE
    /// entity itself, so the entity's group codes are added by hand to the ENTITIES section of a file it wrote.
    /// </summary>
    private static string ImageDxf()
    {
        var doc = new ACadSharp.CadDocument();
        var definition = new ACadSharp.Objects.ImageDefinition("pictures/plan.png") { Size = new CSMath.XY(200, 100) };
        doc.Entities.Add(new ACadSharp.Entities.RasterImage(definition) { Size = new CSMath.XY(200, 100) });
        using var stream = new MemoryStream();
        ACadSharp.IO.DxfWriter.Write(stream, doc, false);
        var lines = Encoding.UTF8.GetString(stream.ToArray()).Split('\n').Select(l => l.TrimEnd('\r')).ToList();

        // The handle of the nearest <type> record before the first <marker> line after <section>.
        string HandleOf(string section, string type, string marker)
        {
            var at = lines.FindIndex(lines.FindIndex(l => l.Trim() == section), l => l.Trim() == marker);
            var record = lines.FindLastIndex(at, l => l.Trim() == type);
            return lines[record + 2].Trim(); // "  5" then the handle
        }

        var imageDef = HandleOf("OBJECTS", "IMAGEDEF", "AcDbRasterImageDef");
        var defClass = lines.FindIndex(lines.FindIndex(l => l.Trim() == "OBJECTS"), l => l.Trim() == "AcDbRasterImageDef");
        lines.InsertRange(defClass + 3, ["  1", "pictures/plan.png"]); // after "90 / 0": the file name the library leaves out
        var modelSpace = HandleOf("BLOCK_RECORD", "BLOCK_RECORD", "*Model_Space");
        var entities = lines.FindIndex(l => l.Trim() == "ENTITIES");
        var end = lines.FindIndex(entities, l => l.Trim() == "ENDSEC");
        string[] image =
        [
            "  0", "IMAGE", "  5", "FFF0", "330", modelSpace, "100", "AcDbEntity", "  8", "0", "100", "AcDbRasterImage",
            " 90", "0", " 10", "10", " 20", "20", " 30", "0", " 11", "0.5", " 21", "0", " 31", "0", " 12", "0", " 22", "0.5", " 32", "0",
            " 13", "200", " 23", "100", "340", imageDef, " 70", "7", "280", "0", "281", "50", "282", "50", "283", "0",
            " 71", "1", " 91", "2", " 14", "-0.5", " 24", "-0.5", " 14", "199.5", " 24", "99.5",
        ];
        lines.InsertRange(end - 1, image); // before the "  0" that precedes ENDSEC
        return string.Join("\r\n", lines);
    }
}
