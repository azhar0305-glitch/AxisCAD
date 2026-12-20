using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-045 through the command engine: DIMARC, DIMORDINATE, DIMBASELINE, DIMCONTINUE, QDIM and MLEADERALIGN.</summary>
public class MoreDimensionCommandTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create(params Entity[] seed)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        if (seed.Length > 0)
        {
            using var tx = doc.BeginTransaction("seed");
            foreach (var s in seed)
            {
                tx.Add(s);
            }

            tx.Commit();
        }

        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.5 }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static List<DimensionEntity> Dims(CadDocument doc) => [.. doc.State.Entities.Values.OfType<DimensionEntity>()];

    [Fact]
    public void Dimarc_dimensions_an_arc_and_follows_it()
    {
        var arc = new ArcEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 10, 0, Math.PI / 2);
        var (e, doc) = Create(arc);
        Type(e, "DAR", "0,0"); // no object at the centre
        Assert.False(e.IsIdle);
        Type(e, "10,0", "10,10");
        var d = Assert.Single(Dims(doc));
        Assert.Equal(DimensionKind.ArcLength, d.Kind);
        Assert.Equal(5 * Math.PI, d.Measurement, Eps);
        Assert.True(d.IsAssociative);
        Assert.True(e.IsIdle);
        Type(e, "U");
        Assert.Empty(Dims(doc));
    }

    [Fact]
    public void Dimordinate_measures_x_for_a_vertical_leader_and_y_for_a_horizontal_one()
    {
        var (e, doc) = Create();
        Type(e, "DOR", "30,20", "32,40");
        Type(e, "DIMORDINATE", "30,20", "50,21");
        Type(e, "DOR", "30,20", "Y", "31,40"); // fixed to Y although the leader is vertical
        var dims = Dims(doc).OrderBy(d => d.LinePoint.X).ThenBy(d => d.LinePoint.Y).ToList();
        Assert.Equal(3, dims.Count);
        Assert.All(dims, d => Assert.Equal(DimensionKind.Ordinate, d.Kind));
        Assert.Equal(20, dims[0].Measurement, Eps); // 31,40 with Y
        Assert.Equal(30, dims[1].Measurement, Eps); // 32,40
        Assert.Equal(20, dims[2].Measurement, Eps); // 50,21
    }

    [Fact]
    public void Dimbaseline_stacks_dimensions_from_the_first_extension_line()
    {
        var (e, doc) = Create();
        Type(e, "DLI", "0,0", "10,0", "5,-5");
        Type(e, "DBA", "5,-5", "20,0", "30,0");
        e.Enter();
        var dims = Dims(doc).OrderBy(d => d.Measurement).ToList();
        Assert.Equal([10, 20, 30], dims.Select(d => Math.Round(d.Measurement, 9)));
        Assert.All(dims, d => Assert.Equal(new Point2(0, 0), d.P1));
        var spacing = doc.State.CurrentDimStyle.BaselineSpacing;
        Assert.Equal(-5 - spacing, dims[1].LinePoint.Y, Eps);
        Assert.Equal(-5 - (2 * spacing), dims[2].LinePoint.Y, Eps);
        Assert.True(e.IsIdle);

        Type(e, "U"); // each dimension is its own undo step
        Assert.Equal(2, Dims(doc).Count);
    }

    [Fact]
    public void Dimcontinue_chains_dimensions_on_one_line_and_refuses_a_zero_length()
    {
        var (e, doc) = Create();
        Type(e, "DLI", "0,0", "10,0", "5,-5");
        Type(e, "DCO", "5,-5", "20,0", "20,3", "35,0");
        e.Enter();
        var dims = Dims(doc).OrderBy(d => d.P1.X).ToList();
        Assert.Equal(3, dims.Count);
        Assert.Equal(new Point2(10, 0), dims[1].P1);
        Assert.Equal(10, dims[1].Measurement, Eps);
        Assert.Equal(new Point2(20, 0), dims[2].P1);
        Assert.Equal(15, dims[2].Measurement, Eps);
        Assert.All(dims, d => Assert.Equal(-5, d.LinePoint.Y, Eps));
    }

    [Fact]
    public void Dimcontinue_from_an_angular_dimension_goes_on_counterclockwise()
    {
        var (e, doc) = Create();
        Type(e, "DAN");
        e.Enter();
        Type(e, "0,0", "10,0", "0,10", "5,5");
        var first = Assert.Single(Dims(doc));
        Assert.Equal(Math.PI / 2, first.Measurement, Eps);
        Type(e, "DCO", "5,5", "-10,0");
        e.Enter();
        var next = Dims(doc).Single(d => d.Id != first.Id);
        Assert.Equal(DimensionKind.Angular, next.Kind);
        Assert.Equal(Math.PI / 2, next.Measurement, Eps);
        Assert.Equal(first.LinePoint.DistanceTo(Point2.Origin), next.LinePoint.DistanceTo(Point2.Origin), Eps);
    }

    [Fact]
    public void Qdim_dimensions_selected_objects_as_a_chain_a_baseline_stack_or_ordinates()
    {
        var a = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        var b = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(10, 0), new Point2(10, 5));
        var c = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(10, 5), new Point2(25, 5));
        var (e, doc) = Create(a, b, c);

        e.Selection.Add([a.Id, b.Id, c.Id]);
        Type(e, "QDIM", "5,20");
        var chain = Dims(doc).OrderBy(d => d.P1.X).ToList();
        Assert.Equal([10, 15], chain.Select(d => Math.Round(d.Measurement, 9)));
        Assert.All(chain, d => Assert.Equal(0, d.Rotation, Eps));
        Assert.All(chain, d => Assert.True(d.IsAssociative));
        Type(e, "U");
        Assert.Empty(Dims(doc)); // one undo step

        e.Selection.Add([a.Id, b.Id, c.Id]);
        Type(e, "QDIM", "B", "40,2"); // beside: vertical dimensions
        var stack = Dims(doc).OrderBy(d => d.Measurement).ToList();
        Assert.Single(stack);
        Assert.Equal(5, stack[0].Measurement, Eps);
        Assert.Equal(Math.PI / 2, stack[0].Rotation, Eps);
        Type(e, "U");

        e.Selection.Add([a.Id, b.Id, c.Id]);
        Type(e, "QDIM", "O", "5,-10");
        var ords = Dims(doc);
        Assert.Equal(3, ords.Count);
        Assert.All(ords, d => Assert.Equal(DimensionKind.Ordinate, d.Kind));
        Assert.Equal([0, 10, 25], ords.Select(d => Math.Round(d.Measurement, 9)).Order());
    }

    [Fact]
    public void Mleaderalign_lines_up_landings_and_keeps_arrow_tips()
    {
        var (e, doc) = Create();
        Type(e, "MLD", "0,0", "20,10", "A");
        Type(e, "MLD", "0,-10", "26,-5", "B");
        Type(e, "MLD", "0,-20", "17,-20", "C");
        var leaders = doc.State.Entities.Values.OfType<LeaderEntity>().ToList();
        var reference = leaders.Single(l => l.Content == "A");
        e.Selection.Add([.. leaders.Select(l => l.Id)]);
        Type(e, "MLEADERALIGN", "20,10", "20,50");
        var after = doc.State.Entities.Values.OfType<LeaderEntity>().ToList();
        Assert.All(after, l => Assert.Equal(20, l.Landing.X, Eps));
        Assert.Equal(new Point2(0, -10), after.Single(l => l.Content == "B").Lines[0].Tip);
        Assert.Equal(-5, after.Single(l => l.Content == "B").Landing.Y, Eps);
        Type(e, "U");
        Assert.Equal(26, doc.State.Entities.Values.OfType<LeaderEntity>().Single(l => l.Content == "B").Landing.X, Eps);
        Assert.Equal(reference, doc.State.Entities[reference.Id]);
    }
}
