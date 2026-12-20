using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>I-01 (round trip, schema version), I-02 (safe save), I-04 (invalid/hostile input).</summary>
public sealed class NativeFormatTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AxisCAD.IO.Tests", Guid.NewGuid().ToString("N"));

    public NativeFormatTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>A drawing using every persisted feature; without construction lines it is also valid for schema 4 and older.</summary>
    internal static DrawingState SampleState(bool constructionLines = true)
    {
        var walls = new Layer(LayerId.New(), "Walls") { Color = CadColor.FromRgb(0xF2, 0xB3, 0x5D), LineWeightMm = 0.5 };
        var hidden = new Layer(LayerId.New(), "Notes") { IsVisible = false, IsLocked = true, IsPlottable = false, Linetype = "Dashed" };
        var entities = new Entity[]
        {
            new LineEntity(EntityId.New(), walls.Id, new Point2(0.1 + 0.2, -1e-300), new Point2(1e15, 123456.789012345)),
            new PointEntity(EntityId.New(), LayerId.Zero, new Point2(-0.0, 5)) { Color = CadColor.FromRgb(1, 2, 3) },
            new CircleEntity(EntityId.New(), hidden.Id, new Point2(Math.PI, Math.E), 1.0 / 3.0) { Color = CadColor.ByBlock },
            new PolylineEntity(EntityId.New(), LayerId.Zero,
                [new PolylineVertex(new Point2(0, 0), Math.Tan(Math.PI / 8)), new PolylineVertex(new Point2(10, 0)), new PolylineVertex(new Point2(10, 10), -0.25)],
                isClosed: true),
            new ConstructionLineEntity(EntityId.New(), walls.Id, new Point2(1.5, -2), Vector2.FromPolar(1, 0.3), IsRay: false),
            new ConstructionLineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Vector2(0, -1), IsRay: true),
        };
        if (!constructionLines)
        {
            entities = [.. entities.Where(e => e is not ConstructionLineEntity)];
        }

        return DrawingState.CreateEmpty(LengthUnit.Foot) with
        {
            Layers = [Layer.CreateZero(), walls, hidden],
            Entities = entities.ToImmutableDictionary(e => e.Id),
            DrawOrder = entities.Select(e => e.Id).ToImmutableList(),
            CurrentLayerId = walls.Id,
            SnapSpacing = 0.25,
            LinetypeScale = 2.5,
            Precision = new DisplayPrecision(DecimalPlaces: 3, FractionDenominator: 32),
        };
    }

    [Fact]
    public void Construction_lines_in_an_older_schema_file_are_refused()
    {
        var text = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), SampleState()))
            .Replace($"\"schemaVersion\": {NativeFormat.LeaderlessSchemaVersion}", "\"schemaVersion\": 4", StringComparison.Ordinal);
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
        Assert.Contains("xline", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Schema_4_files_without_a_linetype_scale_read_with_scale_1()
    {
        var text = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), SampleState(constructionLines: false)))
            .Replace($"\"schemaVersion\": {NativeFormat.LeaderlessSchemaVersion}", "\"schemaVersion\": 4", StringComparison.Ordinal)
            .Replace("\"linetypeScale\": 2.5,", string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("linetypeScale", text, StringComparison.Ordinal);
        var loaded = NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)));
        Assert.Equal(1.0, loaded.State.LinetypeScale);
        Assert.Equal("Dashed", loaded.State.Layers[2].Linetype);
    }

    [Fact]
    public void Schema_5_files_read_with_the_default_precision_and_bad_values_are_refused()
    {
        var text = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), SampleState()));
        Assert.Contains("\"decimalPlaces\": 3", text, StringComparison.Ordinal);
        var old = text.Replace($"\"schemaVersion\": {NativeFormat.LeaderlessSchemaVersion}", "\"schemaVersion\": 5", StringComparison.Ordinal);
        Assert.Equal(DisplayPrecision.Default, NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(old))).State.Precision);

        var bad = text.Replace("\"fractionDenominator\": 32", "\"fractionDenominator\": 12", StringComparison.Ordinal);
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(bad))));
        Assert.Contains("smallest fraction", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Round_trip_preserves_every_value_bit_for_bit()
    {
        var state = SampleState();
        var id = Guid.NewGuid();
        var bytes = NativeFormat.Serialize(id, state);
        var loaded = NativeFormat.Read(new MemoryStream(bytes));
        Assert.Equal(id, loaded.DocumentId);
        Assert.True(state.ContentEquals(loaded.State));
        Assert.Equal(state.DrawOrder, loaded.State.DrawOrder);
    }

    [Fact]
    public void Serialization_is_deterministic_and_culture_invariant()
    {
        var state = SampleState();
        var id = Guid.NewGuid();
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var a = NativeFormat.Serialize(id, state);
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var b = NativeFormat.Serialize(id, state);
            Assert.Equal(a, b);
            var text = Encoding.UTF8.GetString(b);
            Assert.Contains("\"snapSpacing\": 0.25", text, StringComparison.Ordinal);
            Assert.Contains("\"format\": \"AxisCAD\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("$type", text, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Save_and_load_file_with_backup_of_previous_version()
    {
        var path = Path.Combine(_dir, "room.axcad");
        var id = Guid.NewGuid();
        var state = SampleState();
        NativeFormat.Save(path, id, state);
        NativeFormat.Save(path, id, state with { SnapSpacing = 1 });
        Assert.True(File.Exists(path + ".bak"));
        Assert.Equal(0.25, NativeFormat.Load(path + ".bak").State.SnapSpacing);
        Assert.Equal(1, NativeFormat.Load(path).State.SnapSpacing);
    }

    [Fact]
    public void Newer_schema_is_refused_and_file_is_untouched()
    {
        var path = Path.Combine(_dir, "future.axcad");
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), SampleState()))
            .Replace($"\"schemaVersion\": {NativeFormat.LeaderlessSchemaVersion}", "\"schemaVersion\": 99", StringComparison.Ordinal);
        File.WriteAllText(path, json);
        var before = File.ReadAllBytes(path);
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Load(path));
        Assert.Contains("newer", ex.Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    public static TheoryData<string, string> Hostile => new()
    {
        { "", "not valid" },
        { "{", "not valid" },
        { "[]", "not an AxisCAD" },
        { "{\"format\":\"Other\"}", "not an AxisCAD" },
        { "{\"format\":\"AxisCAD\",\"schemaVersion\":0}", "version" },
        { "{\"format\":\"AxisCAD\",\"schemaVersion\":\"1\"}", "schemaVersion" },
        { "{\"format\":\"AxisCAD\",\"schemaVersion\":1, /*c*/ \"x\":1}", "not valid" },
        { new string('[', 200), "not valid" },
    };

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Malformed_files_fail_with_readable_errors(string content, string fragment)
    {
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(content))));
        Assert.Contains(fragment, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"radius\": 0.3333333333333333", "\"radius\": 1e400", "finite")]
    [InlineData("\"radius\": 0.3333333333333333", "\"radius\": 0", "radius")]
    [InlineData("\"type\": \"circle\"", "\"type\": \"spline\"", "unknown entity type")]
    [InlineData("\"units\": \"foot\"", "\"units\": \"furlong\"", "unknown units")]
    [InlineData("\"name\": \"Walls\"", "\"name\": \"walls\\u0000\"", "control")]
    [InlineData("\"name\": \"Notes\"", "\"name\": \"WALLS\"", "Duplicate layer")]
    public void Invalid_content_is_rejected(string find, string replace, string fragment)
    {
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), SampleState()));
        Assert.Contains(find, json, StringComparison.Ordinal);
        json = json.Replace(find, replace, StringComparison.Ordinal);
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(json))));
        Assert.Contains(fragment, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Duplicate_entity_ids_and_dangling_layers_are_rejected()
    {
        var state = SampleState();
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), state));
        var ids = state.DrawOrder.Select(i => i.ToString()).ToArray();
        var dup = json.Replace(ids[1], ids[0], StringComparison.Ordinal);
        Assert.Contains("repeats an identifier", Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(dup)))).Message, StringComparison.Ordinal);

        var wallsId = state.Layers[1].Id.ToString();
        var firstLayerRef = json.IndexOf($"\"layer\": \"{wallsId}\"", StringComparison.Ordinal);
        var dangling = string.Concat(json.AsSpan(0, firstLayerRef), $"\"layer\": \"{Guid.NewGuid():D}\"", json.AsSpan(firstLayerRef + $"\"layer\": \"{wallsId}\"".Length));
        Assert.Contains("layer that does not exist", Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(dangling)))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_file_is_reported()
    {
        Assert.Throws<NativeFormatException>(() => NativeFormat.Load(Path.Combine(_dir, "nope.axcad")));
    }

    [Fact]
    public void Document_round_trip_through_file_reopens_identically()
    {
        // Gate: "reopen native" — a document edited through transactions is saved and reopened.
        var doc = new CadDocument(LengthUnit.Inch);
        using (var tx = doc.BeginTransaction("Room"))
        {
            tx.Add(new PolylineEntity(EntityId.New(), LayerId.Zero,
                [new(new Point2(0, 0)), new(new Point2(144, 0)), new(new Point2(144, 168)), new(new Point2(0, 168))], true));
            tx.Commit();
        }

        var path = Path.Combine(_dir, "room12x14.axcad");
        NativeFormat.Save(path, doc.DocumentId, doc.State);
        var reopened = NativeFormat.Load(path);
        var doc2 = new CadDocument(reopened.DocumentId, reopened.State);
        Assert.Equal(doc.DocumentId, doc2.DocumentId);
        Assert.True(doc.State.ContentEquals(doc2.State));
        Assert.False(doc2.IsDirty);
    }
}
