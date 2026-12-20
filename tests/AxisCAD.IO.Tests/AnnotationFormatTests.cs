using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using DxfVersion = AxisCAD.IO.Dxf.DxfVersion;

namespace AxisCAD.IO.Tests;

/// <summary>D-048: the annotation scale, annotative styles and size factors in .axcad (schema 11) and what DXF reports.</summary>
public class AnnotationFormatTests
{
    private static DrawingState State()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var s = doc.State;
        var text = s.CurrentTextStyle with { Height = 2.5, Annotative = true };
        var dim = s.CurrentDimStyle with { Annotative = true };
        var leader = s.CurrentLeaderStyle with { Annotative = true };
        using var tx = doc.BeginTransaction("seed");
        tx.Update(st => LeaderStyleEdits.Apply(DimStyleEdits.Apply(TextStyleEdits.Apply(st, text), dim), leader) with { AnnotationScale = 50 });
        tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, Point2.Origin, "ROOM", 125, 0, text));
        tx.Add(new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Aligned, Point2.Origin, new Point2(3000, 0), Point2.Origin, new Point2(1500, -500), dim, LengthUnit.Millimeter)
        {
            SizeFactor = 50,
        });
        tx.Add(new LeaderEntity(EntityId.New(), LayerId.Zero, [new LeaderLine([Point2.Origin])], new Point2(1000, 500), "BEAM", 0, leader, text) { SizeFactor = 50 });
        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void The_scale_styles_and_size_factors_round_trip_in_schema_11()
    {
        var state = State();
        Assert.Equal(NativeFormat.TransparencySchemaVersion, NativeFormat.SchemaVersionFor(state));
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), state);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;
        Assert.True(loaded.ContentEquals(state));
        Assert.Equal(50, loaded.AnnotationScale);
        Assert.True(loaded.CurrentTextStyle.Annotative && loaded.CurrentDimStyle.Annotative && loaded.CurrentLeaderStyle.Annotative);
        Assert.Equal(50, loaded.Entities.Values.OfType<DimensionEntity>().Single().SizeFactor);
        Assert.Equal(50, loaded.Entities.Values.OfType<LeaderEntity>().Single().SizeFactor);

        // A bad scale in the file is refused.
        var text = Encoding.UTF8.GetString(bytes).Replace("\"annotationScale\": 50", "\"annotationScale\": -1", StringComparison.Ordinal);
        Assert.ThrowsAny<Exception>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
    }

    [Fact]
    public void Dxf_keeps_the_drawn_sizes_and_reports_what_it_cannot_mark()
    {
        var export = DxfExporter.Prepare(State(), "a.dxf", DxfVersion.R2018);
        Assert.Contains(export.Report.Issues, i => i.Type == "STYLE" && i.Reason.Contains("annotative", StringComparison.Ordinal));
        Assert.Contains(export.Report.Issues, i => i.Reason.Contains("annotation scale", StringComparison.Ordinal));
        var back = DxfImporter.Import(new MemoryStream(export.Content), "a.dxf", null, TestContext.Current.CancellationToken).State;
        Assert.Contains(back.Entities.Values, e => e is TextEntity { Content: "ROOM", Height: 125 });
        Assert.Contains(back.Entities.Values, e => e is TextEntity { Content: "BEAM" } t && Math.Abs(t.Height - 125) < 1e-9); // the leader note at 50 × 2.5
    }
}
