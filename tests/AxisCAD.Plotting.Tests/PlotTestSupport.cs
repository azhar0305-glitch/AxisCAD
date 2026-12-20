using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;

namespace AxisCAD.Plotting.Tests;

/// <summary>Records every call so tests can check exact paper geometry.</summary>
internal sealed class RecordingTarget : IPlotTarget
{
    public sealed record StrokeCall(IReadOnlyList<PlotFigure> Figures, PlotColor Color, double Width, Bounds2 Clip);

    public sealed record FillCall(IReadOnlyList<PlotFigure> Figures, PlotColor Color, Bounds2 Clip);

    private readonly Stack<Bounds2> _clips = new();

    public List<(double W, double H)> Pages { get; } = [];
    public List<StrokeCall> Strokes { get; } = [];
    public List<FillCall> Fills { get; } = [];
    public List<Bounds2> ClipsPushed { get; } = [];

    public Bounds2 CurrentClip => _clips.Aggregate(new Bounds2(double.NegativeInfinity, double.NegativeInfinity, double.PositiveInfinity, double.PositiveInfinity),
        (a, b) => new Bounds2(Math.Max(a.MinX, b.MinX), Math.Max(a.MinY, b.MinY), Math.Min(a.MaxX, b.MaxX), Math.Min(a.MaxY, b.MaxY)));

    public void BeginPage(double widthMm, double heightMm) => Pages.Add((widthMm, heightMm));

    public void PushClip(Bounds2 clipMm)
    {
        ClipsPushed.Add(clipMm);
        _clips.Push(clipMm);
    }

    public void PopClip() => _clips.Pop();

    public void Stroke(IReadOnlyList<PlotFigure> figures, PlotColor color, double widthMm) => Strokes.Add(new StrokeCall(figures, color, widthMm, CurrentClip));

    public void Fill(IReadOnlyList<PlotFigure> figures, PlotColor color) => Fills.Add(new FillCall(figures, color, CurrentClip));

    public void EndPage()
    {
        Assert.Empty(_clips);
    }

    public IEnumerable<PlotFigure> AllFigures => Strokes.SelectMany(s => s.Figures);
}

internal static class Fixtures
{
    public static readonly LayerId Walls = new(new Guid("11111111-0000-0000-0000-000000000001"));
    public static readonly LayerId NoPlot = new(new Guid("11111111-0000-0000-0000-000000000002"));
    public static readonly LayerId Hidden = new(new Guid("11111111-0000-0000-0000-000000000003"));
    public static readonly LayerId Frozen = new(new Guid("11111111-0000-0000-0000-000000000004"));

    public static DrawingState Empty(LengthUnit units) => DrawingState.CreateEmpty(units) with
    {
        Layers =
        [
            Layer.CreateZero(),
            new Layer(Walls, "Walls") { Color = CadColor.FromRgb(200, 30, 30), LineWeightMm = 0.5 },
            new Layer(NoPlot, "Notes") { IsPlottable = false },
            new Layer(Hidden, "Hidden") { IsVisible = false },
            new Layer(Frozen, "Frozen") { IsFrozen = true },
        ],
    };

    /// <summary>A state with the given model entities.</summary>
    public static DrawingState With(DrawingState s, params Entity[] entities) => s with
    {
        Entities = s.Entities.AddRange(entities.Select(e => new KeyValuePair<EntityId, Entity>(e.Id, e))),
        DrawOrder = s.DrawOrder.AddRange(entities.Select(e => e.Id)),
    };

    public static LineEntity Line(double x1, double y1, double x2, double y2, LayerId? layer = null) =>
        new(EntityId.New(), layer ?? LayerId.Zero, new Point2(x1, y1), new Point2(x2, y2));

    /// <summary>Adds a layout with paper entities (and makes nothing active).</summary>
    public static DrawingState WithLayout(DrawingState s, string name, PageSetup page, params Entity[] paper)
    {
        var layout = new Layout(LayoutId.New(), name, page, [.. paper.Select(e => e.Id)]);
        return s with
        {
            Layouts = s.Layouts.Add(layout),
            Entities = s.Entities.AddRange(paper.Select(e => new KeyValuePair<EntityId, Entity>(e.Id, e))),
        };
    }

    public static PageSetup A4Landscape { get; } = new(PaperSize.A4, PaperOrientation.Landscape, PaperMargins.Uniform(10), "Color");

    public static PlotSettings ModelPlot(PageSetup page, double? paperPerUnit) => new() { Page = page, Area = PlotArea.Extents, PaperPerUnit = paperPerUnit };

    /// <summary>Length of a figure made of straight segments.</summary>
    public static double PolyLength(PlotFigure f)
    {
        var len = 0.0;
        var p = f.Start;
        foreach (var s in f.Segments)
        {
            len += p.DistanceTo(s.End);
            p = s.End;
        }

        return len;
    }

    public static void Valid(DrawingState s) => Assert.Null(s.Validate(Tolerance.Default));

    public static ImmutableArray<T> Arr<T>(params T[] items) => [.. items];
}
