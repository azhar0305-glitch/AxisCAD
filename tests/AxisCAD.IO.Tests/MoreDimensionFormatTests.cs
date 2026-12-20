using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using DxfVersion = AxisCAD.IO.Dxf.DxfVersion;

namespace AxisCAD.IO.Tests;

/// <summary>D-045: arc length and ordinate dimensions in .axcad (schema 8) and DXF.</summary>
public class MoreDimensionFormatTests
{
    private static DrawingState State()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var arc = new ArcEntity(EntityId.New(), LayerId.Zero, new Point2(5, 5), 10, 0.25, 2);
        var style = doc.State.CurrentDimStyle;
        using var tx = doc.BeginTransaction("seed");
        tx.Add(arc);
        tx.Add(new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.ArcLength, arc.StartPoint, arc.EndPoint, arc.Center,
            arc.MidPoint + ((arc.MidPoint - arc.Center) * 0.4), style, LengthUnit.Millimeter) { Ref1 = new DimRef(arc.Id, DimFeature.Curve) });
        tx.Add(new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Ordinate, new Point2(30, 20), new Point2(30, 20), Point2.Origin,
            new Point2(30, 45), style, LengthUnit.Millimeter));
        tx.Add(new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Ordinate, new Point2(30, 20), new Point2(30, 20), Point2.Origin,
            new Point2(60, 20), style, LengthUnit.Millimeter) { Rotation = Math.PI / 2 });
        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void They_round_trip_in_schema_8_and_a_schema_7_file_cannot_hold_them()
    {
        var state = State();
        Assert.Equal(NativeFormat.MoreDimensionsSchemaVersion, NativeFormat.SchemaVersionFor(state));
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), state);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;
        Assert.True(loaded.ContentEquals(state));

        var text = Encoding.UTF8.GetString(bytes).Replace("\"schemaVersion\": 8", "\"schemaVersion\": 7", StringComparison.Ordinal);
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
        Assert.Contains("unknown dimension kind 'arcLength'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dxf_export_and_import_keep_them_as_arc_length_and_ordinate_dimensions()
    {
        var state = State();
        var export = DxfExporter.Prepare(state, "d.dxf", DxfVersion.R2018);
        var back = DxfImporter.Import(new MemoryStream(export.Content), "d.dxf", null, TestContext.Current.CancellationToken).State;
        var dims = back.Entities.Values.OfType<DimensionEntity>().ToList();
        var arc = Assert.Single(dims, d => d.Kind == DimensionKind.ArcLength);
        Assert.Equal(20, arc.Measurement, 1e-6); // radius 10, sweep 2 rad
        var ords = dims.Where(d => d.Kind == DimensionKind.Ordinate).OrderBy(d => d.Measurement).ToList();
        Assert.Equal(2, ords.Count);
        Assert.Equal(20, ords[0].Measurement, 1e-9);
        Assert.Equal(30, ords[1].Measurement, 1e-9);
        Assert.Equal(new Point2(60, 20), ords[0].LinePoint);

        // A second, independent DXF reader sees the ordinates (it has no arc length dimension type).
        var other = IxMilia.Dxf.DxfFile.Load(new MemoryStream(export.Content));
        var ixOrds = other.Entities.OfType<IxMilia.Dxf.Entities.DxfOrdinateDimension>().ToList();
        Assert.Equal(2, ixOrds.Count);
        Assert.Contains(ixOrds, o => o.DefinitionPoint2.X == 30 && o.DefinitionPoint2.Y == 20 && o.DefinitionPoint3.Y == 45);
    }
}
