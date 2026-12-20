using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using DxfVersion = AxisCAD.IO.Dxf.DxfVersion;

namespace AxisCAD.IO.Tests;

/// <summary>D-047: block attributes and tables in .axcad (schema 10) and DXF (ATTDEF in the block, ATTRIB on each reference; tables as lines and text).</summary>
public class AttributeFormatTests
{
    private static DrawingState State()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var style = doc.State.CurrentTextStyle;
        var number = new AttributeDefinitionEntity(EntityId.New(), LayerId.Zero, "ROOM_NO", new Point2(0, 5), 2.5, 0, style)
        {
            PromptText = "Room number",
            DefaultValue = "101",
            HAlign = TextHAlign.Center,
            VAlign = TextVAlign.Middle,
        };
        var area = new AttributeDefinitionEntity(EntityId.New(), LayerId.Zero, "AREA", new Point2(0, 10), 2.5, 0, style) { Invisible = true };
        var line = new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(10, 0));
        var block = new BlockDefinition(BlockId.New(), "Room", Point2.Origin, [line, number, area]);
        using var tx = doc.BeginTransaction("seed");
        tx.Update(s => BlockEdits.Define(s, block));
        var def = tx.Working.FindBlock(block.Id)!;
        tx.Add(new InsertEntity(EntityId.New(), LayerId.Zero, def, new Point2(100, 0))
        {
            Rotation = Math.PI / 2,
            Scale = 2,
            Attributes = AttributeValues.Empty.With("ROOM_NO", "B-205").With("AREA", "14 m²"),
        });
        tx.Add(new InsertEntity(EntityId.New(), LayerId.Zero, def, new Point2(200, 0)));
        tx.Add(number with { Id = EntityId.New(), Position = new Point2(0, 50) });
        var table = TableEntity.Create(EntityId.New(), LayerId.Zero, new Point2(0, 100), 2, 2, 30, 2.5, style)
            .WithCell(0, 0, "Item").WithCell(0, 1, "Qty").WithCell(1, 0, "Bolt\nM8") with { Rotation = 0.25, CellAlign = TextHAlign.Right };
        tx.Add(table);
        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void Attributes_round_trip_in_schema_10_and_a_schema_9_file_cannot_hold_them()
    {
        var state = State();
        Assert.Equal(NativeFormat.AttributeSchemaVersion, NativeFormat.SchemaVersionFor(state));
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), state);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;
        Assert.True(loaded.ContentEquals(state));
        var insert = loaded.Entities.Values.OfType<InsertEntity>().Single(i => i.Position == new Point2(100, 0));
        Assert.Equal("14 m²", insert.Attributes.Get("area"));
        Assert.True(loaded.Blocks.Single().Attributes[1].Invisible);
        var table = loaded.Entities.Values.OfType<TableEntity>().Single();
        Assert.Equal("Bolt\nM8", table.Cell(1, 0));
        Assert.Equal(TextHAlign.Right, table.CellAlign);

        var text = Encoding.UTF8.GetString(bytes).Replace("\"schemaVersion\": 10", "\"schemaVersion\": 9", StringComparison.Ordinal);
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
        Assert.Contains("unknown entity type", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dxf_writes_definitions_and_values_and_reads_them_back()
    {
        var state = State();
        var export = DxfExporter.Prepare(state, "a.dxf", DxfVersion.R2018);
        Assert.DoesNotContain(export.Report.Issues, i => i.Type.Contains("Attribute", StringComparison.Ordinal));
        Assert.Contains(export.Report.Issues, i => i.Type == "Table" && i.Reason.Contains("lines and text", StringComparison.Ordinal));
        var result = DxfImporter.Import(new MemoryStream(export.Content), "a.dxf", null, TestContext.Current.CancellationToken);
        var back = result.State;
        Assert.DoesNotContain(result.Report.Issues, i => i.Reason.Contains("attribute", StringComparison.OrdinalIgnoreCase));

        var block = back.Blocks.Single(b => b.Name == "Room");
        Assert.Equal(["ROOM_NO", "AREA"], block.Attributes.Select(a => a.Tag));
        Assert.Equal("Room number", block.Attributes[0].PromptText);
        Assert.Equal("101", block.Attributes[0].DefaultValue);
        Assert.Equal((TextHAlign.Center, TextVAlign.Middle), (block.Attributes[0].HAlign, block.Attributes[0].VAlign));
        Assert.True(block.Attributes[1].Invisible);

        var rotated = back.Entities.Values.OfType<InsertEntity>().Single(i => i.Position.DistanceTo(new Point2(100, 0)) < 1e-9);
        Assert.Equal("B-205", rotated.Attributes.Get("ROOM_NO"));
        Assert.Equal("14 m²", rotated.Attributes.Get("AREA"));
        var shown = rotated.WorldEntities.OfType<TextEntity>().Single();
        Assert.Equal("B-205", shown.Content);
        Assert.True(shown.Position.DistanceTo(new Point2(90, 0)) < 1e-9);
        Assert.Equal("101", back.Entities.Values.OfType<InsertEntity>().Single(i => i.Position.X > 150).ValueOf(block.Attributes[0]));
        Assert.Single(back.Entities.Values.OfType<AttributeDefinitionEntity>()); // the loose one in the model
        Assert.Equal(6, back.Entities.Values.OfType<LineEntity>().Count()); // the 2 × 2 table's grid (the block line is in the block)
        Assert.Contains(back.Entities.Values.OfType<TextEntity>(), t => t.Content == "Bolt\nM8" && Math.Abs(t.Rotation - 0.25) < 1e-9);

        // A second, independent DXF reader sees the definitions in the block and the values on the references.
        var other = IxMilia.Dxf.DxfFile.Load(new MemoryStream(export.Content));
        var room = other.Blocks.Single(b => b.Name == "Room");
        Assert.Equal(2, room.Entities.OfType<IxMilia.Dxf.Entities.DxfAttributeDefinition>().Count());
        var ixInsert = other.Entities.OfType<IxMilia.Dxf.Entities.DxfInsert>().Single(i => Math.Abs(i.Location.X - 100) < 1e-9);
        Assert.Contains(ixInsert.Attributes, a => a.AttributeTag == "ROOM_NO" && a.Value == "B-205");
        Assert.Equal(2, ixInsert.Attributes.Count);
    }
}
