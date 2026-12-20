using System.Text;
using System.Text.Json.Nodes;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>D-066: groups are saved in schema 14; drawings without groups keep their older schema.</summary>
public sealed class GroupFormatTests
{
    [Fact]
    public void Groups_round_trip_in_schema_14_and_only_drawings_with_groups_need_it()
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        var a = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        var b = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(5, 5), 2);
        state = state with { Entities = state.Entities.Add(a.Id, a).Add(b.Id, b), DrawOrder = [a.Id, b.Id] };
        Assert.True(NativeFormat.SchemaVersionFor(state) < NativeFormat.GroupSchemaVersion);

        var grouped = state with { Groups = [new Group(GroupId.New(), "Desk", [b.Id, a.Id])] };
        Assert.Equal(NativeFormat.GroupSchemaVersion, NativeFormat.SchemaVersionFor(grouped));
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), grouped);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;
        Assert.True(grouped.ContentEquals(loaded));

        var text = Encoding.UTF8.GetString(bytes);
        var old = text.Replace($"\"schemaVersion\": {NativeFormat.GroupSchemaVersion}", "\"schemaVersion\": 13", StringComparison.Ordinal);
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(old))));
        Assert.Contains("groups need schema version 14", ex.Message, StringComparison.Ordinal);

        var node = JsonNode.Parse(text)!;
        node["groups"]![0]!["members"]![0] = EntityId.New().ToString();
        var ex2 = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(node.ToJsonString()))));
        Assert.Contains("missing or repeated object", ex2.Message, StringComparison.Ordinal);
    }
}
