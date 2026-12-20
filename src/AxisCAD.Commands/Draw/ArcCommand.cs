using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>
/// ARC: three points (start, second, end), or Centre then start then end. With a centre the arc runs
/// counterclockwise from start to end unless the Clockwise option is chosen; the end point only sets the
/// end angle. Collinear points and zero radius are rejected.
/// </summary>
public sealed class ArcCommand : CadCommand
{
    private static readonly PromptOption CenterOption = new("C", "Centre");
    private static readonly PromptOption ClockwiseOption = new("CW", "Clockwise");
    private static readonly PromptOption CounterOption = new("CCW", "Counterclockwise");
    private Point2? _start;
    private Point2? _second;
    private Point2? _center;
    private bool _centerMode;
    private bool _clockwise;

    public override string Name => "ARC";

    public override Prompt Prompt
    {
        get
        {
            if (_centerMode)
            {
                if (_center is not { } c)
                {
                    return new Prompt("Specify centre point", PromptInput.Point, []);
                }

                return _start is not { } s
                    ? new Prompt("Specify start point", PromptInput.Point, [], c)
                    : new Prompt(_clockwise ? "Specify end point (clockwise)" : "Specify end point (counterclockwise)",
                        PromptInput.Point, [_clockwise ? CounterOption : ClockwiseOption], c);
            }

            if (_start is not { } p)
            {
                return new Prompt("Specify start point", PromptInput.Point, [CenterOption]);
            }

            return _second is not { } q
                ? new Prompt("Specify second point", PromptInput.Point, [], p)
                : new Prompt("Specify end point", PromptInput.Point, [], q);
        }
    }

    public override void OnOption(string keyword)
    {
        if (!_centerMode && _start is null && keyword == CenterOption.Keyword)
        {
            _centerMode = true;
            return;
        }

        if (_centerMode && _start is not null && (keyword == ClockwiseOption.Keyword || keyword == CounterOption.Keyword))
        {
            _clockwise = keyword == ClockwiseOption.Keyword;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        var tol = Context.Tolerance.Linear;
        if (_centerMode)
        {
            if (_center is null)
            {
                _center = point;
            }
            else if (_start is null)
            {
                if (_center.Value.DistanceTo(point) <= tol)
                {
                    Context.Error("The start point must not be the centre (zero radius).");
                    return;
                }

                _start = point;
            }
            else
            {
                Commit(CenterArc(point));
            }

            return;
        }

        if (_start is null)
        {
            _start = point;
        }
        else if (_second is null)
        {
            if (_start.Value.DistanceTo(point) <= tol)
            {
                Context.Error("The second point repeats the start point.");
                return;
            }

            _second = point;
        }
        else
        {
            Commit(ThreePointArc(point));
        }
    }

    public override void OnEnter()
    {
        Context.Info("Nothing created.");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        var arc = _centerMode ? (_start is not null ? CenterArc(cursor) : null) : (_second is not null ? ThreePointArc(cursor) : null);
        if (arc is { } a)
        {
            preview.Entities.Add(ArcEntity.Create(default, Context.State.CurrentLayerId, a));
        }

        if (_centerMode && _center is { } c)
        {
            preview.Guides.Add((c, _start ?? cursor));
            if (_start is not null)
            {
                preview.Guides.Add((c, cursor));
            }
        }
        else if (_start is { } s && _second is null)
        {
            preview.Guides.Add((s, cursor));
        }
    }

    public override string? DescribeCursor(Point2 cursor)
    {
        if (_centerMode && _center is { } c)
        {
            return _start is { } s
                ? "Radius " + Context.Formatter.Format(c.DistanceTo(s)) + "   End angle " + LengthFormatter.FormatAngle((cursor - c).Angle)
                : "Radius " + Context.Formatter.Format(c.DistanceTo(cursor));
        }

        return _second is not null && ThreePointArc(cursor) is { } a
            ? "Radius " + Context.Formatter.Format(a.Radius)
            : null;
    }

    private Arc2? ThreePointArc(Point2 end) =>
        Arc2.TryFromThreePoints(_start!.Value, _second!.Value, end, Context.Tolerance.Linear, out var arc) ? arc : null;

    private Arc2? CenterArc(Point2 endDirection)
    {
        var c = _center!.Value;
        var s = _start!.Value;
        if (c.DistanceTo(endDirection) <= Context.Tolerance.Linear)
        {
            return null;
        }

        var a0 = (s - c).Angle;
        var ccw = Angles.Normalize((endDirection - c).Angle - a0);
        if (ccw <= Context.Tolerance.Angular)
        {
            return null; // end coincides with start direction
        }

        var sweep = _clockwise ? ccw - Angles.TwoPi : ccw;
        return new Arc2(c, c.DistanceTo(s), a0, sweep);
    }

    private void Commit(Arc2? arc)
    {
        if (arc is not { } a)
        {
            Context.Error(_centerMode
                ? "The end point must define an angle different from the start."
                : "The three points are collinear or coincide; they do not define an arc.");
            return;
        }

        var entity = ArcEntity.Create(EntityId.New(), Context.State.CurrentLayerId, a);
        if (Context.TryCommit("Arc", tx => tx.Add(entity)))
        {
            Finish();
        }
    }
}
