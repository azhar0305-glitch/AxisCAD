using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>ANN-02 through the command engine: DIMLINEAR/ALIGNED/ANGULAR/RADIUS/DIAMETER, DIMSTYLE, inspector, grips.</summary>
public class DimensionCommandTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create(LengthUnit units = LengthUnit.Meter)
    {
        var doc = new CadDocument(units);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.25 }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static T Seed<T>(CadDocument doc, T entity) where T : Entity
    {
        using var tx = doc.BeginTransaction("seed");
        tx.Add(entity);
        tx.Commit();
        return entity;
    }

    private static DimensionEntity Single(CadDocument doc) => Assert.Single(doc.State.Entities.Values.OfType<DimensionEntity>());

    [Fact]
    public void Dimlinear_picks_horizontal_or_vertical_from_the_location()
    {
        var (e, doc) = Create();
        Type(e, "DLI", "0,0", "30,20", "15,-3");
        var h = Single(doc);
        Assert.Equal(0, h.Rotation, Eps);
        Assert.Equal(30, h.Measurement, Eps);
        Assert.False(h.IsAssociative); // free points
        Type(e, "DIMLINEAR", "0,0", "30,20", "35,10");
        var v = doc.State.Entities.Values.OfType<DimensionEntity>().Single(d => d.Id != h.Id);
        Assert.Equal(Math.PI / 2, v.Rotation, Eps);
        Assert.Equal(20, v.Measurement, Eps);
    }

    [Fact]
    public void Dimlinear_on_snapped_endpoints_is_associative_and_follows()
    {
        var (e, doc) = Create();
        var line = Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(6, 0)));
        Type(e, "DLI", "0,0", "6,0", "3,-2");
        var d = Single(doc);
        Assert.True(d.IsAssociative);
        Assert.Equal("6.00", d.DisplayText);
        Type(e, "M");
        e.Selection.Add([line.Id]);
        Type(e, "", "0,0", "@0,5"); // move only the line
        var moved = Single(doc);
        Assert.Equal(new Point2(0, 5), moved.P1);
        Assert.Equal(3, moved.LinePoint.Y, Eps); // the dimension line keeps its offset from the points
        Assert.Equal(6, moved.Measurement, Eps);
    }

    [Fact]
    public void Select_object_option_dimensions_a_polyline_segment()
    {
        var (e, doc) = Create();
        var pl = Seed(doc, new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, 0)), new(new Point2(30, 0)), new(new Point2(30, 20)), new(new Point2(0, 20))], true));
        Type(e, "DAL", "", "30,10", "33,10");
        var d = Single(doc);
        Assert.Equal(20, d.Measurement, Eps);
        Assert.Equal(new DimRef(pl.Id, DimFeature.Vertex, 1), d.Ref1);
        Assert.Equal(new DimRef(pl.Id, DimFeature.Vertex, 2), d.Ref2);
    }

    [Fact]
    public void Text_option_overrides_and_zero_length_is_refused()
    {
        var (e, doc) = Create();
        Type(e, "DLI", "0,0", "6,0", "H", "T", "LOT FRONT <>", "3,-1");
        var d = Single(doc);
        Assert.Equal("LOT FRONT 6.00", d.DisplayText);
        Assert.Equal("LOT FRONT <>", d.Override);
        var count = doc.State.Entities.Count;
        Type(e, "DLI", "0,0", "0,10", "H", "5,5");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind); // a horizontal dimension of a vertical pair measures zero
        Assert.Equal(count, doc.State.Entities.Count);
        e.Cancel();
    }

    [Fact]
    public void Radius_and_diameter_follow_circle_edits()
    {
        var (e, doc) = Create(LengthUnit.Millimeter);
        var c = Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(50, 50), 10));
        Type(e, "DRA", "60,50", "55,55");
        Type(e, "DDI", "40,50", "80,50");
        var dims = doc.State.Entities.Values.OfType<DimensionEntity>().ToList();
        Assert.Contains(dims, d => d.Kind == DimensionKind.Radius && d.MeasuredText == "R10");
        Assert.Contains(dims, d => d.Kind == DimensionKind.Diameter && d.MeasuredText == "⌀20");
        Assert.True(PropertyEditor.Apply(doc, [c.Id], "radius", "12.4").Success);
        dims = [.. doc.State.Entities.Values.OfType<DimensionEntity>()];
        Assert.Contains(dims, d => d.Kind == DimensionKind.Radius && d.MeasuredText == "R12"); // precision 0 in millimetres
        Assert.Contains(dims, d => d.Kind == DimensionKind.Diameter && Math.Abs(d.Measurement - 24.8) < Eps);
    }

    [Fact]
    public void Dimangular_between_two_lines_and_by_vertex()
    {
        var (e, doc) = Create();
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0)));
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 10)));
        Type(e, "DAN", "5,0", "5,5", "6,2");
        var d = Single(doc);
        Assert.Equal(45, Angles.RadiansToDegrees(d.Measurement), 1e-9);
        Assert.Equal("45°", d.DisplayText);
        Assert.True(d.IsAssociative);
        Type(e, "DAN", "", "100,100", "110,100", "100,110", "105,105");
        Assert.Equal(2, doc.State.Entities.Values.OfType<DimensionEntity>().Count());
        Assert.Contains(doc.State.Entities.Values.OfType<DimensionEntity>(), x => !x.IsAssociative && Math.Abs(x.Measurement - (Math.PI / 2)) < 1e-12);
    }

    [Fact]
    public void Dimstyle_changes_update_existing_dimensions()
    {
        var (e, doc) = Create();
        Type(e, "DLI", "0,0", "6,0", "3,-1");
        Type(e, "-D", "P", "3", "T", "0.5", "K", "T", "");
        var d = Single(doc);
        Assert.Equal("6.000", d.DisplayText);
        Assert.Equal(0.5, d.Style.TextHeight, Eps);
        Assert.Equal(ArrowKind.Tick, d.Style.Arrow);
        Type(e, "-D", "P", "9");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        e.Cancel();
        Type(e, "-D", "N", "Site", "S", "2", "");
        Assert.Equal("Site", doc.State.CurrentDimStyle.Name);
        Assert.Equal(1, Single(doc).Style.Scale, Eps); // the existing dimension keeps Standard
    }

    [Fact]
    public void Inspector_and_grips_edit_dimensions()
    {
        var (e, doc) = Create();
        var line = Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(6, 0)));
        Type(e, "DAL", "0,0", "6,0", "3,1");
        var d = Single(doc);
        var rows = PropertyEditor.Describe(doc.State, [d.Id]);
        Assert.Contains(rows, r => r.Key == "Measurement" && r.Value == "6.00");
        Assert.Contains(rows, r => r.Key == "Associative" && r.Value == "Yes");
        Assert.True(PropertyEditor.Apply(doc, [d.Id], "dimText", "<> m").Success);
        Assert.Equal("6.00 m", Single(doc).DisplayText);
        Assert.True(PropertyEditor.Apply(doc, [d.Id], "dimText", "").Success);
        Assert.Null(Single(doc).Override);

        var grip = Edit.Grips.Apply(Single(doc), 2, new Point2(8, 0))!; // moving a definition point releases that end
        using (var tx = doc.BeginTransaction("grip"))
        {
            tx.Replace(grip);
            tx.Commit();
        }

        Assert.Equal(8, Single(doc).Measurement, Eps);
        Assert.Null(Single(doc).Ref2);
        Assert.NotNull(Single(doc).Ref1);

        using (var tx = doc.BeginTransaction("erase line"))
        {
            tx.Remove(line.Id);
            tx.Commit();
        }

        Assert.Contains(PropertyEditor.Describe(doc.State, [d.Id]), r => r.Key == "Associative" && r.Value.StartsWith("Detached", StringComparison.Ordinal));
    }
}
