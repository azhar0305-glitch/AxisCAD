using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using DxfVersion = AxisCAD.IO.Dxf.DxfVersion;

namespace AxisCAD.IO.Tests;

/// <summary>D-046: splines and wipeouts in .axcad (schema 9) and DXF.</summary>
public class SplineWipeoutFormatTests
{
    private static DrawingState State()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using var tx = doc.BeginTransaction("seed");
        tx.Add(SplineFit.ThroughPoints(EntityId.New(), LayerId.Zero, [new(0, 0), new(10, 5), new(20, -3), new(35, 4)], closed: false)!);
        tx.Add(SplineFit.FromControlVertices(EntityId.New(), LayerId.Zero, [new(0, 20), new(10, 30), new(20, 20), new(30, 30)], closed: true)!);
        var w = Math.Sqrt(0.5);
        tx.Add(new SplineEntity(EntityId.New(), LayerId.Zero, 2, [new(51, 0), new(51, 1), new(50, 1)], [0, 0, 0, 1, 1, 1]) { Weights = [1, w, 1] });
        tx.Add(new WipeoutEntity(EntityId.New(), LayerId.Zero, [new(0, 40), new(10, 40), new(10, 46), new(0, 46)]) { ShowFrame = false });
        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void They_round_trip_in_schema_9_and_a_schema_8_file_cannot_hold_them()
    {
        var state = State();
        Assert.Equal(NativeFormat.SplineSchemaVersion, NativeFormat.SchemaVersionFor(state));
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), state);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;
        Assert.True(loaded.ContentEquals(state));
        Assert.Equal(4, loaded.Entities.Values.OfType<SplineEntity>().Single(s => !s.FitPoints.IsEmpty).FitPoints.Length);

        var text = Encoding.UTF8.GetString(bytes).Replace("\"schemaVersion\": 9", "\"schemaVersion\": 8", StringComparison.Ordinal);
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
        Assert.Contains("unknown entity type", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dxf_keeps_splines_exactly_and_writes_wipeouts_as_their_outline()
    {
        var state = State();
        var export = DxfExporter.Prepare(state, "s.dxf", DxfVersion.R2018);
        Assert.Contains(export.Report.Issues, i => i.Type == "Wipeout" && i.Reason.Contains("masking is not written", StringComparison.Ordinal));
        var back = DxfImporter.Import(new MemoryStream(export.Content), "s.dxf", null, TestContext.Current.CancellationToken).State;
        var splines = back.Entities.Values.OfType<SplineEntity>().ToList();
        Assert.Equal(3, splines.Count);
        foreach (var original in state.Entities.Values.OfType<SplineEntity>())
        {
            var match = splines.Single(s => s.Degree == original.Degree && s.ControlPoints.SequenceEqual(original.ControlPoints));
            Assert.Equal(original.Knots, match.Knots);
            Assert.Equal(original.Weights, match.Weights);
            Assert.True(match.Evaluate((match.DomainStart + match.DomainEnd) / 3).DistanceTo(original.Evaluate((original.DomainStart + original.DomainEnd) / 3)) < 1e-9);
        }

        Assert.Single(back.Entities.Values.OfType<PolylineEntity>(), p => p.IsClosed && p.Vertices.Length == 4);

        // A second, independent DXF reader sees three splines with the same control point counts.
        var other = IxMilia.Dxf.DxfFile.Load(new MemoryStream(export.Content));
        var ix = other.Entities.OfType<IxMilia.Dxf.Entities.DxfSpline>().ToList();
        Assert.Equal(3, ix.Count);
        Assert.Contains(ix, s => s.DegreeOfCurve == 3 && s.ControlPoints.Count == 10);
    }
}
