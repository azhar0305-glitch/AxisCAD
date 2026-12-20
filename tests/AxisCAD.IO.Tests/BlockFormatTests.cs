using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>I-01 / M-03 for blocks: nested definitions in any order, references, and rejection of cycles and missing blocks.</summary>
public class BlockFormatTests
{
    private static (DrawingState State, BlockDefinition Chair, BlockDefinition Table) State()
    {
        var doc = new CadDocument(LengthUnit.Meter);
        var chair = new BlockDefinition(BlockId.New(), "Chair", new Point2(0.5, 0),
            [new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(1, 0)) { Color = CadColor.ByBlock },
             new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0.5, 0.5), 0.25)]);
        using (var tx = doc.BeginTransaction("chair"))
        {
            tx.Update(s => BlockEdits.Define(s, chair));
            tx.Commit();
        }

        var table = new BlockDefinition(BlockId.New(), "Table", Point2.Origin,
            [new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(2, 0)),
             new InsertEntity(EntityId.New(), LayerId.Zero, doc.State.FindBlock(chair.Id)!, new Point2(1, -1)) { Rotation = Math.PI, Mirrored = true }]);
        using (var tx = doc.BeginTransaction("table"))
        {
            tx.Update(s => BlockEdits.Define(s, table));
            tx.Add(new InsertEntity(EntityId.New(), LayerId.Zero, tx.Working.FindBlock(table.Id)!, new Point2(10, 10)) { Scale = 2.5, Rotation = 0.25 });
            tx.Commit();
        }

        // Write the container before the block it contains, to exercise out-of-order resolution.
        var state = doc.State with { Blocks = [.. doc.State.Blocks.Reverse()] };
        return (state, chair, table);
    }

    private static DrawingState RoundTrip(DrawingState state) =>
        NativeFormat.Read(new MemoryStream(NativeFormat.Serialize(Guid.NewGuid(), state))).State;

    private static void AssertRejected(string json, string expected)
    {
        var ex = Assert.ThrowsAny<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(json))));
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Nested_blocks_round_trip()
    {
        var (state, _, table) = State();
        Assert.Equal("Table", state.Blocks[0].Name);
        var loaded = RoundTrip(state);
        Assert.True(loaded.ContentEquals(state));
        var insert = loaded.Entities.Values.OfType<InsertEntity>().Single();
        Assert.Same(loaded.FindBlock(table.Id), insert.Block);
        Assert.Equal(state.Entities.Values.Single().Bounds, insert.Bounds);
    }

    [Fact]
    public void A_block_that_contains_itself_is_rejected()
    {
        var (state, chair, table) = State();
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), state));

        // Table's nested reference points at Chair; make it point at Table.
        var reference = $"\"block\": \"{chair.Id}\"";
        Assert.Single(AllIndexes(json, reference));
        AssertRejected(json.Replace(reference, $"\"block\": \"{table.Id}\"", StringComparison.Ordinal), "'Table' contains itself");
    }

    [Fact]
    public void A_reference_to_a_missing_block_is_rejected()
    {
        var (state, chair, _) = State();
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), state));
        AssertRejected(json.Replace($"\"block\": \"{chair.Id}\"", $"\"block\": \"{Guid.NewGuid()}\"", StringComparison.Ordinal), "does not exist");
    }

    [Fact]
    public void Deep_nesting_in_a_file_is_rejected()
    {
        // 70 definitions, each containing a reference to the next: deeper than the limit of 64.
        var ids = Enumerable.Range(0, 70).Select(_ => Guid.NewGuid()).ToList();
        var blocks = string.Join(",", ids.Select((id, k) =>
        {
            var content = k + 1 < ids.Count
                ? $"{{\"type\": \"insert\", \"id\": \"{Guid.NewGuid()}\", \"layer\": \"{LayerId.Zero}\", \"color\": \"byLayer\", \"block\": \"{ids[k + 1]}\", \"position\": [0, 0], \"scale\": 1, \"rotation\": 0, \"mirrored\": false}}"
                : $"{{\"type\": \"line\", \"id\": \"{Guid.NewGuid()}\", \"layer\": \"{LayerId.Zero}\", \"color\": \"byLayer\", \"start\": [0, 0], \"end\": [1, 0]}}";
            return $"{{\"id\": \"{id}\", \"name\": \"B{k}\", \"basePoint\": [0, 0], \"entities\": [{content}]}}";
        }));
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), DrawingState.CreateEmpty(LengthUnit.Meter)))
            .Replace("\"blocks\": []", $"\"blocks\": [{blocks}]", StringComparison.Ordinal);
        AssertRejected(json, "nested more than 64");
    }

    [Fact]
    public void Schema_2_files_without_a_block_table_still_open()
    {
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), DrawingState.CreateEmpty(LengthUnit.Foot)))
            .Replace($"\"schemaVersion\": {NativeFormat.LeaderlessSchemaVersion}", "\"schemaVersion\": 2", StringComparison.Ordinal)
            .Replace("\"blocks\": [],", string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("blocks", json, StringComparison.Ordinal);
        var state = NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(json))).State;
        Assert.Empty(state.Blocks);
        Assert.Equal(LengthUnit.Foot, state.Units);
    }

    private static List<int> AllIndexes(string text, string value)
    {
        var list = new List<int>();
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal))
        {
            list.Add(i);
        }

        return list;
    }
}
