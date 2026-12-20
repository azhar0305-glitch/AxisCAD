using System.Text;
using System.Text.Json.Nodes;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>Schema 4: layouts, page setups, viewports and paper-space objects (I-01).</summary>
public sealed class LayoutFormatTests
{
    internal static DrawingState WithLayouts()
    {
        var s = NativeFormatTests.SampleState();
        var sheet = LayoutId.New();
        var detail = LayoutId.New();
        var vp = new ViewportEntity(EntityId.New(), LayerId.Zero, new Point2(148.5, 105), 200.25, 120, new Point2(1.0 / 3.0, -7), 304.8 / 48) { IsLocked = true };
        var frame = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new PolylineVertex(new Point2(10, 10)), new PolylineVertex(new Point2(287, 10)), new PolylineVertex(new Point2(287, 200)), new PolylineVertex(new Point2(10, 200))], true);
        var title = new TextEntity(EntityId.New(), LayerId.Zero, new Point2(20, 20), "Ground floor — 1:48", 3.5, 0, s.CurrentTextStyle);
        var dim = new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Linear, new Point2(10, 5), new Point2(287, 5), default, new Point2(100, 2), s.CurrentDimStyle, LengthUnit.Millimeter);
        var vp2 = new ViewportEntity(EntityId.New(), LayerId.Zero, new Point2(100, 150), 50, 50, Point2.Origin, 0.5);
        var paper = new Entity[] { vp, frame, title, dim, vp2 };
        return s with
        {
            Entities = s.Entities.AddRange(paper.Select(e => KeyValuePair.Create(e.Id, e))),
            Layouts =
            [
                new Layout(sheet, "Sheet A3", new PageSetup(PaperSize.A3, PaperOrientation.Landscape, new PaperMargins(10, 12.5, 7, 5), "Office mono"), [vp.Id, frame.Id, title.Id, dim.Id]),
                new Layout(detail, "Detail", new PageSetup(PaperSize.Custom(300, 150.5), PaperOrientation.Portrait, PaperMargins.Uniform(0), "Color"), [vp2.Id]),
            ],
            ActiveLayoutId = sheet,
        };
    }

    [Fact]
    public void Layouts_round_trip_exactly()
    {
        var state = WithLayouts();
        Assert.Null(state.Validate(Tolerance.Default));
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), state);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;

        Assert.True(state.ContentEquals(loaded));
        Assert.Equal(state.ActiveLayoutId, loaded.ActiveLayoutId);
        Assert.Equal(state.Layouts, loaded.Layouts);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains($"\"schemaVersion\": {NativeFormat.LeaderlessSchemaVersion}", text, StringComparison.Ordinal);
        Assert.Contains("\"type\": \"viewport\"", text, StringComparison.Ordinal);
        Assert.Equal(NativeFormat.Serialize(Guid.Empty, loaded), NativeFormat.Serialize(Guid.Empty, state));
    }

    [Fact]
    public void Schema_3_files_open_with_model_space_only()
    {
        var state = NativeFormatTests.SampleState(constructionLines: false);
        var json = JsonNode.Parse(NativeFormat.Serialize(Guid.NewGuid(), state))!.AsObject();
        json["schemaVersion"] = 3;
        json.Remove("layouts");
        var loaded = NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(json.ToJsonString()))).State;
        Assert.Empty(loaded.Layouts);
        Assert.Null(loaded.ActiveLayoutId);
        Assert.True((state with { LinetypeScale = 1, Precision = DisplayPrecision.Default }).ContentEquals(loaded)); // schemas 5 and 6 added linetype scale and precision
    }

    public static TheoryData<string, string> Damaged => new()
    {
        { "viewport-in-model", "only be placed on a layout" },
        { "duplicate-across-spaces", "repeats an identifier" },
        { "bad-orientation", "orientation" },
        { "bad-margins", "marginsMm" },
        { "missing-active", "active layout" },
        { "duplicate-name", "Duplicate layout" },
        { "huge-paper", "between 10 and 5000 mm" },
    };

    [Theory]
    [MemberData(nameof(Damaged))]
    public void Damaged_layouts_are_refused_with_a_reason(string damage, string expected)
    {
        var json = JsonNode.Parse(NativeFormat.Serialize(Guid.NewGuid(), WithLayouts()))!.AsObject();
        var layouts = json["layouts"]!.AsArray();
        var first = layouts[0]!.AsObject();
        var paper = first["entities"]!.AsArray();
        switch (damage)
        {
            case "viewport-in-model":
                json["entities"]!.AsArray().Add(paper[0]!.DeepClone());
                paper.RemoveAt(0);
                break;
            case "duplicate-across-spaces":
                paper.Add(json["entities"]!.AsArray()[0]!.DeepClone());
                break;
            case "bad-orientation":
                first["page"]!["orientation"] = "sideways";
                break;
            case "bad-margins":
                first["page"]!["marginsMm"] = new JsonArray(1, 2, 3);
                break;
            case "missing-active":
                json["settings"]!["activeLayout"] = Guid.NewGuid().ToString("D");
                break;
            case "duplicate-name":
                layouts[1]!["name"] = "SHEET a3";
                break;
            case "huge-paper":
                first["page"]!["paperHeightMm"] = 9000;
                break;
        }

        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(json.ToJsonString()))));
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dxf_export_writes_model_space_and_lists_every_paper_object_as_skipped()
    {
        var state = WithLayouts();
        var export = DxfExporter.Prepare(state, "sheet.dxf", DxfVersion.R2018);
        var report = export.Report;
        Assert.Equal(state.DrawOrder.Count + 5, report.Total);
        Assert.Equal(state.DrawOrder.Count, report.Converted);
        Assert.Equal(5, report.SkippedCount);
        Assert.All(report.Issues.Where(i => i.Outcome == DxfOutcome.Skipped), i => Assert.Contains("layouts are not exported", i.Reason, StringComparison.Ordinal));
        Assert.Contains(report.Warnings, w => w.Contains("2 layout(s)", StringComparison.Ordinal));
        Assert.True(report.IsLossy);
    }
}
