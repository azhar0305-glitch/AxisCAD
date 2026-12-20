using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using DxfVersion = AxisCAD.IO.Dxf.DxfVersion;

namespace AxisCAD.IO.Tests;

/// <summary>D-054 in files: parametric constraints are stored in .axcad schema 13 and reported as not written to DXF.</summary>
public class ConstraintFormatTests
{
    private static DrawingState State()
    {
        var a = new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(10, 0));
        var b = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(10, 0), new Point2(10, 8));
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(30, 0), 4);
        var poly = new PolylineEntity(EntityId.New(), LayerId.Zero, [new PolylineVertex(new Point2(0, 20)), new PolylineVertex(new Point2(10, 20)), new PolylineVertex(new Point2(10, 30))], false);
        var doc = new CadDocument(LengthUnit.Millimeter);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(a);
            tx.Add(b);
            tx.Add(circle);
            tx.Add(poly);
            tx.Commit();
        }

        using (var tx = doc.BeginTransaction("constrain"))
        {
            tx.Update(s => s with
            {
                Constraints = s.Constraints.AddRange(
                [
                    new Constraint(ConstraintId.New(), ConstraintKind.Coincident, [new GeometryRef(a.Id, GeometryPart.End), new GeometryRef(b.Id, GeometryPart.Start)]),
                    new Constraint(ConstraintId.New(), ConstraintKind.Horizontal, [new GeometryRef(a.Id, GeometryPart.Object)]),
                    new Constraint(ConstraintId.New(), ConstraintKind.Fix, [new GeometryRef(a.Id, GeometryPart.Start)]) { Values = [0, 0] },
                    new Constraint(ConstraintId.New(), ConstraintKind.Horizontal, [new GeometryRef(poly.Id, GeometryPart.Segment, 0)]),
                    new Constraint(ConstraintId.New(), ConstraintKind.Distance, [new GeometryRef(a.Id, GeometryPart.Start), new GeometryRef(a.Id, GeometryPart.End)])
                    {
                        Name = "width", Value = 10, Location = new Point2(5, -3),
                    },
                    new Constraint(ConstraintId.New(), ConstraintKind.Radius, [new GeometryRef(circle.Id, GeometryPart.Object)])
                    {
                        Name = "d1", Value = 4, Location = new Point2(36, 0),
                    },
                    new Constraint(ConstraintId.New(), ConstraintKind.HorizontalDistance, [new GeometryRef(b.Id, GeometryPart.End), new GeometryRef(circle.Id, GeometryPart.Center)])
                    {
                        Name = "d2", Value = 20, Location = new Point2(20, 10),
                    },
                ]),
            });
            tx.Commit();
        }

        return doc.State;
    }

    [Fact]
    public void Constraints_round_trip_in_schema_13()
    {
        var state = State();
        Assert.Equal(7, state.Constraints.Count);
        Assert.Equal(NativeFormat.ConstraintSchemaVersion, NativeFormat.SchemaVersionFor(state));
        var bytes = NativeFormat.Serialize(Guid.NewGuid(), state);
        var loaded = NativeFormat.Read(new MemoryStream(bytes)).State;
        Assert.True(loaded.ContentEquals(state));
        var width = loaded.Constraints.Single(c => c.Name == "width");
        Assert.Equal(10, width.Value);
        Assert.Equal(new Point2(5, -3), width.Location);
        Assert.Equal(0, loaded.Constraints.Single(c => c.Kind == ConstraintKind.Horizontal && c.Refs[0].Part == GeometryPart.Segment).Refs[0].Index);
        Assert.True(NativeFormat.SchemaVersionFor(new CadDocument(LengthUnit.Millimeter).State) < NativeFormat.ConstraintSchemaVersion);
    }

    [Fact]
    public void Constraints_in_an_older_schema_are_refused()
    {
        var text = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), State()))
            .Replace("\"schemaVersion\": 13", "\"schemaVersion\": 12", StringComparison.Ordinal);
        Assert.Contains("\"schemaVersion\": 12", text, StringComparison.Ordinal);
        Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
    }

    [Theory]
    [InlineData("\"kind\": \"horizontal\"", "\"kind\": \"sideways\"")]
    [InlineData("\"part\": \"segment\"", "\"part\": \"corner\"")]
    [InlineData("\"name\": \"width\"", "\"name\": \"d1\"")] // duplicate name
    [InlineData("\"name\": \"width\"", "\"name\": \"9w\"")] // bad name
    public void Damaged_constraints_are_refused(string from, string to)
    {
        var text = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), State()));
        Assert.Contains(from, text, StringComparison.Ordinal);
        text = ReplaceFirst(text, from, to);
        Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
    }

    [Fact]
    public void A_constraint_naming_a_missing_object_is_refused()
    {
        var state = State();
        var id = state.Constraints[0].Refs[0].Entity.Value.ToString();
        var text = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), state));
        var at = text.IndexOf("\"constraints\"", StringComparison.Ordinal);
        Assert.True(at > 0);
        text = string.Concat(text.AsSpan(0, at), text[at..].Replace(id, Guid.NewGuid().ToString(), StringComparison.Ordinal));
        Assert.Throws<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(text))));
    }

    [Fact]
    public void Dxf_reports_that_constraints_are_not_written()
    {
        var export = DxfExporter.Prepare(State(), "c.dxf", DxfVersion.R2018);
        Assert.Contains(export.Report.Issues, i => i.Type == "Constraints" && i.Outcome == DxfOutcome.Degraded);
        var back = DxfImporter.Import(new MemoryStream(export.Content), "c.dxf", null, TestContext.Current.CancellationToken).State;
        Assert.Equal(4, back.Entities.Count);
    }

    private static string ReplaceFirst(string text, string from, string to)
    {
        var i = text.IndexOf(from, StringComparison.Ordinal);
        return string.Concat(text.AsSpan(0, i), to, text.AsSpan(i + from.Length));
    }
}
