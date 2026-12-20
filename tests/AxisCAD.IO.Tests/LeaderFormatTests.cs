using System.Text;
using ACadSharp.IO;
using ACadSharp.Objects;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using CSMath;
using IxMilia.Dxf;
using IxMilia.Dxf.Entities;
using DxfVersion = AxisCAD.IO.Dxf.DxfVersion;

namespace AxisCAD.IO.Tests;

/// <summary>D-044: leaders and leader styles in the native file (schema 7) and through DXF.</summary>
public class LeaderFormatTests
{
    private const double Eps = 1e-9;

    private static DrawingState WithLeader()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        Assert.True(LeaderStyleEdits.Create(doc, "Detail", doc.State.CurrentLeaderStyle with { Arrow = LeaderArrow.Dot, LandingLength = 0 }, out _).Success);
        using var tx = doc.BeginTransaction("seed");
        tx.Add(new LeaderEntity(EntityId.New(), LayerId.Zero,
            [new LeaderLine([new Point2(0, 0), new Point2(5, 8)]), new LeaderLine([new Point2(30, 0)])],
            new Point2(20, 10), "BEAM B1\nSEE 4", 0, doc.State.CurrentLeaderStyle, doc.State.CurrentTextStyle) { Color = CadColor.FromRgb(200, 10, 10) });
        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void Leaders_and_leader_styles_round_trip_in_schema_7()
    {
        var state = WithLeader();
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), state);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"schemaVersion\": 7", text, StringComparison.Ordinal);
        Assert.Contains("\"type\": \"leader\"", text, StringComparison.Ordinal);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;
        Assert.True(loaded.ContentEquals(state));
        Assert.Equal("Detail", loaded.CurrentLeaderStyle.Name);
        Assert.Equal(LeaderArrow.Dot, Assert.Single(loaded.Entities.Values.OfType<LeaderEntity>()).Style.Arrow);
    }

    [Fact]
    public void Drawings_without_leaders_stay_at_schema_6_and_a_6_file_cannot_hold_leaders()
    {
        var plain = new CadDocument(LengthUnit.Millimeter).State;
        Assert.Equal(NativeFormat.LeaderlessSchemaVersion, NativeFormat.SchemaVersionFor(plain));
        var text = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), plain));
        Assert.Contains("\"schemaVersion\": 6", text, StringComparison.Ordinal);
        Assert.DoesNotContain("leaderStyles", text, StringComparison.Ordinal);
        Assert.Equal(LeaderStyle.CreateStandard(LengthUnit.Millimeter), NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))).State.CurrentLeaderStyle);

        // A changed leader style alone also needs schema 7.
        var doc = new CadDocument(LengthUnit.Millimeter);
        Assert.True(LeaderStyleEdits.Modify(doc, doc.State.CurrentLeaderStyle with { TextHeight = 3 }).Success);
        Assert.Equal(NativeFormat.LeaderSchemaVersion, NativeFormat.SchemaVersionFor(doc.State));

        // A leader in a file that claims schema 6 is rejected rather than half read.
        var leaderText = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), WithLeader()))
            .Replace("\"schemaVersion\": 7", "\"schemaVersion\": 6", StringComparison.Ordinal);
        var ex = Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(leaderText))));
        Assert.Contains("unknown entity type 'leader'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dxf_export_writes_a_leader_as_lines_arrow_and_text_and_says_so()
    {
        var state = WithLeader();
        var export = DxfExporter.Prepare(state, "l.dxf", DxfVersion.R2018);
        Assert.Contains(export.Report.Issues, i => i.Type == "Leader" && i.Reason.Contains("not a DXF leader object", StringComparison.Ordinal));
        var back = DxfImporter.Import(new MemoryStream(export.Content), "l.dxf", null, TestContext.Current.CancellationToken).State;
        Assert.Empty(back.Entities.Values.OfType<LeaderEntity>());
        Assert.Equal(3, back.Entities.Values.OfType<LineEntity>().Count()); // two segments of the bent line, the straight one (no landing)
        Assert.Equal(2, back.Entities.Values.OfType<HatchEntity>().Count()); // a dot at each tip
        Assert.Equal("BEAM B1\nSEE 4", Assert.Single(back.Entities.Values.OfType<TextEntity>()).Content);
    }

    [Fact]
    public void Dxf_classic_leader_comes_in_as_a_leader_without_its_note()
    {
        var file = new DxfFile();
        file.Header.Version = DxfAcadVersion.R2000;
        file.Header.DefaultDrawingUnits = DxfUnits.Millimeters;
        var leader = new DxfLeader([new DxfPoint(0, 0, 0), new DxfPoint(10, 10, 0), new DxfPoint(14, 10, 0)]) { UseArrowheads = true };
        file.Entities.Add(leader);
        using var ms = new MemoryStream();
        file.Save(ms);
        var result = DxfImporter.Import(new MemoryStream(ms.ToArray()), "c.dxf", null, TestContext.Current.CancellationToken);
        var l = Assert.Single(result.State.Entities.Values.OfType<LeaderEntity>());
        Assert.Equal(new Point2(0, 0), l.Lines[0].Tip);
        Assert.Equal(new Point2(10, 10), l.Lines[0].Points[1]);
        Assert.Equal(new Point2(14, 10), l.Landing);
        Assert.Equal(string.Empty, l.Content);
        Assert.Equal(LeaderArrow.Closed, l.Style.Arrow);
        Assert.Null(result.State.Validate(Tolerance.Default));
    }

    [Fact]
    public void Dxf_multileader_comes_in_with_its_note_lines_and_sizes()
    {
        var doc = new ACadSharp.CadDocument();
        var ml = new ACadSharp.Entities.MultiLeader
        {
            ContentType = LeaderContentType.MText,
            EnableLanding = true,
            EnableDogleg = true,
        };
        var cd = ml.ContextData;
        cd.HasTextContents = true;
        cd.TextLabel = "FIRST\\PSECOND";
        cd.TextHeight = 3;
        cd.ArrowheadSize = 2;
        cd.LandingGap = 0.5;
        cd.TextNormal = XYZ.AxisZ;
        var root = new MultiLeaderObjectContextData.LeaderRoot
        {
            ConnectionPoint = new XYZ(20, 10, 0),
            Direction = XYZ.AxisX,
            LandingDistance = 4,
        };
        var line = new MultiLeaderObjectContextData.LeaderLine();
        line.Points.Add(new XYZ(0, 0, 0));
        root.Lines.Add(line);
        cd.LeaderRoots.Add(root);
        doc.Entities.Add(ml);
        using var ms = new MemoryStream();
        using (var writer = new DxfWriter(ms, doc, false))
        {
            writer.Write();
        }

        var result = DxfImporter.Import(new MemoryStream(ms.ToArray()), "m.dxf", null, TestContext.Current.CancellationToken);
        var l = Assert.Single(result.State.Entities.Values.OfType<LeaderEntity>());
        Assert.Equal("FIRST\nSECOND", l.Content);
        Assert.Equal(new Point2(0, 0), Assert.Single(l.Lines).Tip);
        Assert.Equal(new Point2(20, 10), l.Landing);
        Assert.Equal(3, l.Style.TextHeight, Eps);
        Assert.Equal(2, l.Style.ArrowSize, Eps);
        Assert.Equal(4, l.Style.LandingLength, Eps);
        Assert.Equal(0.5, l.Style.TextGap, Eps);
        Assert.Null(result.State.Validate(Tolerance.Default));
    }
}
