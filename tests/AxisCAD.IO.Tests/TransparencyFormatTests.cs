using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using DxfVersion = AxisCAD.IO.Dxf.DxfVersion;

namespace AxisCAD.IO.Tests;

/// <summary>D-048: object and layer transparency in .axcad (schema 11) and DXF (code 440; layers as AcCmTransparency extended data).</summary>
public class TransparencyFormatTests
{
    private static (DrawingState State, LayerId Glass) State()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        LayerEdits.Create(doc, "Glass", out var glass);
        Assert.True(LayerEdits.SetTransparency(doc, glass, 60).Success);
        var inner = new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(5, 0));
        var own = new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(0, 5)) { Transparency = 10 };
        var block = new BlockDefinition(BlockId.New(), "Pane", Point2.Origin, [inner, own]);
        using var tx = doc.BeginTransaction("seed");
        tx.Update(s => BlockEdits.Define(s, block));
        tx.Add(new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(10, 0)) { Transparency = 30 });
        tx.Add(new CircleEntity(EntityId.New(), glass, new Point2(20, 0), 3));
        tx.Add(new InsertEntity(EntityId.New(), LayerId.Zero, tx.Working.FindBlock(block.Id)!, new Point2(40, 0)) { Transparency = 50 });
        tx.Commit();
        return (doc.State, glass);
    }

    [Fact]
    public void Transparency_round_trips_in_schema_11_and_drawings_without_it_keep_their_older_version()
    {
        var (state, _) = State();
        Assert.Equal(NativeFormat.TransparencySchemaVersion, NativeFormat.SchemaVersionFor(state));
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), state);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;
        Assert.True(loaded.ContentEquals(state));
        Assert.Equal(60, loaded.Layers.Single(l => l.Name == "Glass").Transparency);
        Assert.Contains(loaded.Entities.Values, e => e is LineEntity { Transparency: 30 });

        var plain = new CadDocument(LengthUnit.Millimeter).State;
        Assert.True(NativeFormat.SchemaVersionFor(plain) < NativeFormat.TransparencySchemaVersion);
        Assert.DoesNotContain("transparency", Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), plain)), StringComparison.Ordinal);

        // Out-of-range values are refused, not clamped.
        var text = Encoding.UTF8.GetString(bytes).Replace("\"transparency\": 30", "\"transparency\": 95", StringComparison.Ordinal);
        Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
    }

    [Fact]
    public void Block_contents_on_layer_0_follow_the_reference_and_others_keep_their_own()
    {
        var (state, _) = State();
        var insert = state.Entities.Values.OfType<InsertEntity>().Single();
        var world = insert.WorldEntities.OfType<LineEntity>().ToList();
        Assert.Equal(50, world.Single(l => l.End.X > 40).Transparency);
        Assert.Equal(10, world.Single(l => l.End.Y > 0).Transparency);
        Assert.All(insert.Display(), p => Assert.NotNull(p.Transparency));
        Assert.Contains(insert.Explode(), e => e.Transparency is null); // exploded contents keep their own (ByLayer)
    }

    [Fact]
    public void Dxf_writes_object_and_layer_transparency_and_reads_them_back()
    {
        var (state, _) = State();
        var export = DxfExporter.Prepare(state, "t.dxf", DxfVersion.R2018);
        var text = Encoding.UTF8.GetString(export.Content);
        Assert.Contains("AcCmTransparency", text, StringComparison.Ordinal);

        var back = DxfImporter.Import(new MemoryStream(export.Content), "t.dxf", null, TestContext.Current.CancellationToken).State;
        Assert.Equal(60, back.Layers.Single(l => l.Name == "Glass").Transparency);
        Assert.Contains(back.Entities.Values, e => e is LineEntity { Transparency: 30 });
        Assert.Contains(back.Entities.Values, e => e is CircleEntity { Transparency: null });
        Assert.Equal(50, back.Entities.Values.OfType<InsertEntity>().Single().Transparency);
        Assert.Contains(back.Blocks.Single(b => b.Name == "Pane").Entities, e => e.Transparency == 10);

        // A second, independent reader accepts the file.
        var other = IxMilia.Dxf.DxfFile.Load(new MemoryStream(export.Content));
        Assert.Contains(other.Layers, l => l.Name == "Glass");
    }
}
