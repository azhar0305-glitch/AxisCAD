using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Annotate;

/// <summary>
/// DIMBREAK (D-067): breaks the extension and dimension lines of the selected dimensions where other visible objects
/// cross them (Auto, the default), or removes their breaks (Remove). One undo step. Other dimensions and text do not
/// cause breaks; breaks are fixed points, so run DIMBREAK again after moving or stretching what crosses a dimension.
/// </summary>
public sealed class DimBreakCommand : SelectionEditCommand
{
    private List<DimensionEntity> _dimensions = [];

    public override string Name => "DIMBREAK";

    protected override Prompt StepPrompt =>
        new("Break where other objects cross, or", PromptInput.Enter, [new PromptOption("A", "Auto"), new PromptOption("R", "Remove")]);

    protected override void OnSelected()
    {
        _dimensions = [.. Sources.OfType<DimensionEntity>()];
        if (_dimensions.Count == 0)
        {
            Context.Error("No dimensions were selected.");
            Finish();
        }
    }

    protected override void OnStepEnter() => OnOption("A");

    public override void OnOption(string keyword)
    {
        switch (keyword)
        {
            case "A":
                BreakAtCrossings();
                break;
            case "R":
                RemoveBreaks();
                break;
            default:
                base.OnOption(keyword);
                return;
        }

        Finish();
    }

    private void BreakAtCrossings()
    {
        var state = Context.State;
        var tolerance = Context.Tolerance.Linear;
        var changes = new List<DimensionEntity>();
        var crossings = 0;
        foreach (var dim in _dimensions)
        {
            var points = Crossings(state, dim, tolerance);
            var breaks = points.Count == 0 ? null : new DimBreaks([.. points.Take(DimBreaks.MaxPoints)]);
            if (!Equals(breaks, dim.Breaks))
            {
                changes.Add(dim with { Breaks = breaks });
            }

            crossings += Math.Min(points.Count, DimBreaks.MaxPoints);
        }

        if (crossings == 0 && changes.Count == 0)
        {
            Context.Info("No other objects cross the selected dimensions.");
            return;
        }

        if (changes.Count == 0)
        {
            Context.Info("The dimensions are already broken where objects cross them.");
            return;
        }

        if (Commit("Break dimensions", changes))
        {
            Context.Info($"Broke {Plural(changes.Count, "dimension")} at {Plural(crossings, "crossing")}.");
        }
    }

    private void RemoveBreaks()
    {
        var changes = _dimensions.Where(d => d.Breaks is not null).Select(d => d with { Breaks = null }).ToList();
        if (changes.Count == 0)
        {
            Context.Info("The selected dimensions have no breaks.");
            return;
        }

        if (Commit("Remove dimension breaks", changes))
        {
            Context.Info($"Removed the breaks from {Plural(changes.Count, "dimension")}.");
        }
    }

    private bool Commit(string description, List<DimensionEntity> changes)
    {
        var ok = Context.TryCommit(description, tx =>
        {
            foreach (var d in changes)
            {
                tx.Replace(d);
            }
        });
        if (ok)
        {
            Context.Selection.Clear();
        }

        return ok;
    }

    /// <summary>Where visible objects in the active space cross the dimension's lines (not at a line's ends).</summary>
    public static IReadOnlyList<Point2> Crossings(DrawingState state, DimensionEntity dim, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(dim);
        var lines = dim.BreakableLines.Where(l => l.Start.DistanceTo(l.End) > tolerance).ToList();
        var area = dim.Bounds;
        var found = new List<Point2>();
        foreach (var other in state.OrderedEntities)
        {
            if (other.Id == dim.Id || other is DimensionEntity or TextEntity || !other.Bounds.Intersects(area)
                || state.FindLayer(other.LayerId) is not { IsDisplayed: true })
            {
                continue;
            }

            foreach (var curve in other.Curves())
            {
                foreach (var (start, end) in lines)
                {
                    foreach (var p in CurveIntersections.Intersect(Curve2.Segment(start, end), curve, tolerance))
                    {
                        if (p.DistanceTo(start) > tolerance && p.DistanceTo(end) > tolerance && !found.Any(f => f.DistanceTo(p) <= tolerance))
                        {
                            found.Add(p);
                        }
                    }
                }
            }
        }

        return found;
    }

    private static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";
}
