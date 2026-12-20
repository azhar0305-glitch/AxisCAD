using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>I-01 for text styles and text (schema 2), and migration of schema 1 files.</summary>
public class TextFormatTests
{
    private static DrawingState State()
    {
        var doc = new CadDocument(LengthUnit.Meter);
        Assert.True(TextStyleEdits.Create(doc, "Labels", doc.State.CurrentTextStyle with { WidthFactor = 0.8, ObliqueAngle = 0.2 }, out var id).Success);
        var style = doc.State.FindTextStyle(id)!;
        using var tx = doc.BeginTransaction("seed");
        tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, new Point2(3, 5), "PLOT 1\n60.00 m² — Ø 12", 0.5, 0.25, style)
        {
            HAlign = TextHAlign.Center,
            VAlign = TextVAlign.Middle,
            WrapWidth = 6,
        });
        tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, new Point2(-1, 2), "Note \"quoted\" \\ back", 0.25, 0, doc.State.FindTextStyle(TextStyleId.Standard)!)
        {
            HAlign = TextHAlign.Right,
            VAlign = TextVAlign.Bottom,
        });
        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void Text_and_styles_round_trip_exactly()
    {
        var state = State();
        var loaded = NativeFormat.Read(new MemoryStream(NativeFormat.Serialize(Guid.NewGuid(), state))).State;
        Assert.True(loaded.ContentEquals(state));
        Assert.Equal(2, loaded.TextStyles.Count);
        Assert.Equal("Labels", loaded.CurrentTextStyle.Name);
        var texts = loaded.Entities.Values.OfType<TextEntity>().ToList();
        Assert.Contains(texts, t => t.Content == "PLOT 1\n60.00 m² — Ø 12" && t.Style.WidthFactor == 0.8 && t.WrapWidth == 6);
    }

    [Fact]
    public void Schema_1_files_open_with_the_default_style()
    {
        const string v1 = """
            {"format":"AxisCAD","schemaVersion":1,"documentId":"6f1c9c1e-0000-4000-8000-000000000001","units":"meter",
             "settings":{"currentLayer":"00000000-0000-0000-0000-000000000001","snapSpacing":1},
             "layers":[{"id":"00000000-0000-0000-0000-000000000001","name":"0","color":"foreground","visible":true,"frozen":false,"locked":false,"plot":true,"linetype":"Continuous"}],
             "entities":[{"type":"line","id":"6f1c9c1e-0000-4000-8000-000000000002","layer":"00000000-0000-0000-0000-000000000001","color":"byLayer","start":[0,0],"end":[1,0]}]}
            """;
        var state = NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(v1))).State;
        Assert.Single(state.Entities);
        Assert.Equal("Standard", Assert.Single(state.TextStyles).Name);
        Assert.Equal(TextStyleId.Standard, state.CurrentTextStyleId);
    }

    [Theory]
    [InlineData("\"style\": \"", "\"style\": \"0d0d0d0d-0000-4000-8000-00000000000")] // unknown style id
    [InlineData("\"hAlign\": \"center\"", "\"hAlign\": \"justified\"")]
    [InlineData("\"font\": \"AxisCAD Simplex\"", "\"font\": \"Arial\"")]
    [InlineData("\"height\": 0.5", "\"height\": -0.5")]
    public void Invalid_text_is_rejected(string find, string replace)
    {
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), State()));
        Assert.Contains(find, json, StringComparison.Ordinal);
        var index = json.IndexOf(find, StringComparison.Ordinal);
        var tampered = json[..index] + replace + json[(index + find.Length)..];
        Assert.ThrowsAny<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(tampered))));
    }
}
