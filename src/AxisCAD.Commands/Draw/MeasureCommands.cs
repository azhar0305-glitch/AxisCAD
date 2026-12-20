using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>Points along a curve by distance from its start: lines, arcs, circles, ellipses and polylines (D-064).</summary>
public sealed class CurveWalker
{
    private readonly List<Curve2> _pieces;
    private readonly double[] _starts;

    private CurveWalker(List<Curve2> pieces, bool closed)
    {
        _pieces = pieces;
        IsClosed = closed;
        _starts = new double[pieces.Count];
        var total = 0.0;
        for (var i = 0; i < pieces.Count; i++)
        {
            _starts[i] = total;
            total += pieces[i].Length;
        }

        Length = total;
    }

    public double Length { get; }

    public bool IsClosed { get; }

    public static CurveWalker? From(Entity entity) => entity switch
    {
        LineEntity or ArcEntity => new CurveWalker([.. entity.Curves()], false),
        CircleEntity => new CurveWalker([.. entity.Curves()], true),
        EllipseEntity el => new CurveWalker([.. entity.Curves()], el.IsFull),
        PolylineEntity { SegmentCount: > 0 } pl => new CurveWalker([.. pl.Curves()], pl.IsClosed),
        _ => null,
    };

    /// <summary>The point at <paramref name="distance"/> along the curve and the direction of travel there (radians).</summary>
    public (Point2 Point, double Angle) At(double distance)
    {
        var i = Array.FindLastIndex(_starts, s => s <= distance);
        i = Math.Clamp(i, 0, _pieces.Count - 1);
        var piece = _pieces[i];
        var local = Math.Clamp(distance - _starts[i], 0, piece.Length);
        double t;
        if (piece.Kind == CurveKind.Ellipse)
        {
            var e = piece.Ellipse;
            t = e.Sweep == 0 ? 0 : (e.ParamAtLength(local) - e.StartParam) / e.Sweep;
        }
        else
        {
            t = piece.Length > 0 ? local / piece.Length : 0;
        }

        return (piece.PointAt(t), piece.TangentAt(t).Angle);
    }
}

/// <summary>
/// DIVIDE and MEASURE (D-064): mark a line, arc, circle, ellipse or polyline with points (or a block) at equal
/// spacing. DIVIDE asks for the number of segments; MEASURE for the segment length, measured from the end nearest
/// the pick. Closed objects start at their start point (0° on a circle). Markers go on the current layer. One undo step.
/// </summary>
public sealed class MeasureCommand(bool divide) : CadCommand
{
    public const int MaxMarkers = 32_767;
    private static readonly PromptOption BlockOption = new("B", "Block");
    private static readonly PromptOption YesOption = new("Y", "Yes");
    private static readonly PromptOption NoOption = new("N", "No");

    private CurveWalker? _walker;
    private bool _fromEnd;
    private BlockDefinition? _block;
    private bool? _align;
    private Step _step = Step.Object;

    private enum Step
    {
        Object,
        Amount,
        BlockName,
        Align,
    }

    public override string Name => divide ? "DIVIDE" : "MEASURE";

    public override Prompt Prompt => _step switch
    {
        Step.Object => new Prompt(divide ? "Select object to divide" : "Select object to measure (the end nearest the pick is the start)", PromptInput.Point, []),
        Step.BlockName => new Prompt("Block name", PromptInput.Text, []),
        Step.Align => new Prompt("Align the block with the object? <Yes>", PromptInput.Enter, [YesOption, NoOption]),
        _ when divide => new Prompt($"Number of segments (2–{MaxMarkers})", PromptInput.Scalar, _block is null ? [BlockOption] : [], Scalar: ScalarKind.Number),
        _ => new Prompt("Segment length", PromptInput.Scalar, _block is null ? [BlockOption] : []),
    };

    public override void OnPoint(Point2 point)
    {
        if (_step != Step.Object)
        {
            base.OnPoint(point);
            return;
        }

        var entity = Context.PickEntity(point);
        if (entity is null || CurveWalker.From(entity) is not { } walker || walker.Length <= Context.Tolerance.Linear)
        {
            Context.Error(entity is null ? "No object there." : $"{entity.TypeName}s cannot be {(divide ? "divided" : "measured")}. Pick a line, arc, circle, ellipse or polyline.");
            return;
        }

        _walker = walker;
        if (!walker.IsClosed && CurvePathDistance(walker, point) > walker.Length / 2)
        {
            _fromEnd = true;
        }

        _step = Step.Amount;
    }

    public override void OnOption(string keyword)
    {
        if (_step == Step.Amount && keyword == BlockOption.Keyword && _block is null)
        {
            _step = Step.BlockName;
            return;
        }

        if (_step == Step.Align && (keyword == YesOption.Keyword || keyword == NoOption.Keyword))
        {
            _align = keyword == YesOption.Keyword;
            _step = Step.Amount;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnEnter()
    {
        if (_step == Step.Align)
        {
            _align = true;
            _step = Step.Amount;
            return;
        }

        base.OnEnter();
    }

    public override void OnText(string text)
    {
        if (_step != Step.BlockName)
        {
            base.OnText(text);
            return;
        }

        if (BlockEdits.FindByName(Context.State, text) is not { } block)
        {
            Context.Error($"There is no block named '{text.Trim()}'.");
            return;
        }

        _block = block;
        _step = Step.Align;
    }

    public override void OnScalar(double value)
    {
        if (_step != Step.Amount || _walker is null)
        {
            base.OnScalar(value);
            return;
        }

        var distances = new List<double>();
        var length = _walker.Length;
        var tol = Context.Tolerance.Linear;
        if (divide)
        {
            if (value != Math.Floor(value) || value < 2 || value > MaxMarkers)
            {
                Context.Error($"Enter a whole number of segments from 2 to {MaxMarkers}.");
                return;
            }

            var n = (int)value;
            for (var i = _walker.IsClosed ? 0 : 1; i < n; i++)
            {
                distances.Add(length * i / n);
            }
        }
        else
        {
            if (!(value > tol) || !double.IsFinite(value))
            {
                Context.Error("The segment length must be greater than zero.");
                return;
            }

            if (length / value > MaxMarkers + 1)
            {
                Context.Error($"That length would place more than {MaxMarkers} markers. Enter a longer segment length.");
                return;
            }

            for (var d = value; d < length - tol; d += value)
            {
                distances.Add(d);
            }

            if (distances.Count == 0)
            {
                Context.Error($"The object is only {Context.Formatter.Format(length)} long: shorter than one segment.");
                return;
            }
        }

        var state = Context.State;
        var markers = distances.Select(d =>
        {
            var (p, angle) = _walker.At(_fromEnd ? length - d : d);
            if (_fromEnd)
            {
                angle += Math.PI;
            }

            return _block is { } block
                ? (Entity)new InsertEntity(EntityId.New(), state.CurrentLayerId, state.FindBlock(block.Id) ?? block, p) { Rotation = _align == false ? 0 : Angles.Normalize(angle) }
                : new PointEntity(EntityId.New(), state.CurrentLayerId, p);
        }).ToList();

        var what = _block is null ? "point" : "block";
        if (Context.TryCommit($"{(divide ? "Divide" : "Measure")} ({markers.Count} {what}s)", tx =>
            {
                foreach (var m in markers)
                {
                    tx.Add(m);
                }
            }))
        {
            Context.Info($"{markers.Count} {what}{(markers.Count == 1 ? string.Empty : "s")} placed" +
                (divide ? "." : $" every {Context.Formatter.Format(value)} from the end nearest the pick; {Context.Formatter.Format(length - distances[^1])} left over at the other end."));
        }

        Finish();
    }

    /// <summary>Distance along the curve of the point on it nearest <paramref name="p"/> (sampled; only decides which end is nearer).</summary>
    private static double CurvePathDistance(CurveWalker walker, Point2 p)
    {
        const int samples = 256;
        var best = 0.0;
        var bestDistance = double.MaxValue;
        for (var i = 0; i <= samples; i++)
        {
            var d = walker.Length * i / samples;
            var gap = walker.At(d).Point.DistanceTo(p);
            if (gap < bestDistance)
            {
                bestDistance = gap;
                best = d;
            }
        }

        return best;
    }
}
