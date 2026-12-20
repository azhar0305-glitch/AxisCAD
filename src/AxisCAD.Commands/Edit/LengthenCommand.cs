using System.Globalization;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// LENGTHEN: picking an object reports its length; after choosing DElta (add or, negative, remove a length),
/// Percent (of the length), Total (new length) or DYnamic (drag the end), each pick changes the end of a line, arc
/// or open polyline nearest the pick, as its own undo step. Enter finishes (D-046).
/// </summary>
public sealed class LengthenCommand : CadCommand
{
    public enum Mode
    {
        None,
        Delta,
        Percent,
        Total,
        Dynamic,
    }

    private static readonly PromptOption[] ModeOptions = [new("DE", "DElta"), new("P", "Percent"), new("T", "Total"), new("DY", "DYnamic")];
    private Mode _mode;
    private Mode _asking;
    private double _value;
    private (Entity Entity, bool AtEnd)? _dragging;

    public override string Name => "LENGTHEN";

    public override Prompt Prompt => _asking switch
    {
        Mode.Delta => new Prompt("Enter delta length (negative shortens)", PromptInput.Scalar, []),
        Mode.Percent => new Prompt("Enter percentage length", PromptInput.Scalar, [], Scalar: ScalarKind.Number),
        Mode.Total => new Prompt("Specify total length", PromptInput.Scalar, []),
        _ when _dragging is not null => new Prompt("Specify new end point", PromptInput.Point, []),
        _ when _mode == Mode.None => new Prompt("Select an object to measure or [DElta/Percent/Total/DYnamic]", PromptInput.Point | PromptInput.Pick | PromptInput.Enter, ModeOptions),
        _ => new Prompt($"Select an object to change ({Describe()}) or [DElta/Percent/Total/DYnamic]", PromptInput.Point | PromptInput.Pick | PromptInput.Enter, ModeOptions),
    };

    private string Describe() => _mode switch
    {
        Mode.Delta => "delta " + Context.Formatter.Format(_value),
        Mode.Percent => string.Create(CultureInfo.InvariantCulture, $"{_value:0.####} %"),
        Mode.Total => "total " + Context.Formatter.Format(_value),
        _ => "dynamic",
    };

    public override void OnOption(string keyword)
    {
        if (_asking != Mode.None || _dragging is not null)
        {
            base.OnOption(keyword);
            return;
        }

        switch (keyword)
        {
            case "DE":
                _asking = Mode.Delta;
                return;
            case "P":
                _asking = Mode.Percent;
                return;
            case "T":
                _asking = Mode.Total;
                return;
            case "DY":
                _mode = Mode.Dynamic;
                return;
            default:
                base.OnOption(keyword);
                return;
        }
    }

    public override void OnScalar(double value)
    {
        switch (_asking)
        {
            case Mode.Delta when value != 0:
            case Mode.Percent when value > 0:
            case Mode.Total when value > Context.Tolerance.Linear:
                (_mode, _value, _asking) = (_asking, value, Mode.None);
                return;
            case Mode.Delta:
                Context.Error("The delta cannot be zero.");
                return;
            case Mode.Percent:
                Context.Error("The percentage must be greater than zero.");
                return;
            case Mode.Total:
                Context.Error("The total length must be greater than zero.");
                return;
            default:
                base.OnScalar(value);
                return;
        }
    }

    public override void OnEnter() => Finish();

    public override void OnPoint(Point2 point)
    {
        if (_dragging is { } d)
        {
            Apply(Dynamic(d.Entity, d.AtEnd, point, Context.Tolerance, out var err), err);
            _dragging = null;
            return;
        }

        var e = Context.PickEntity(point);
        if (e is null)
        {
            Context.Error("No object there.");
            return;
        }

        if (_mode == Mode.None)
        {
            Context.Info(Measure(e) is { } length
                ? $"Current length: {Context.Formatter.Format(length)}{(e is ArcEntity a ? $", included angle: {LengthFormatter.FormatAngle(a.Sweep)}" : string.Empty)}"
                : $"A {e.TypeName.ToLowerInvariant()} has no length to change.");
            return;
        }

        var atEnd = NearerEnd(e, point);
        if (_mode == Mode.Dynamic)
        {
            if (Measure(e) is null)
            {
                Context.Error("Select a line, arc or open polyline.");
                return;
            }

            _dragging = (e, atEnd);
            return;
        }

        var current = Measure(e);
        if (current is not { } len)
        {
            Context.Error("Select a line, arc or open polyline.");
            return;
        }

        var target = _mode switch
        {
            Mode.Delta => len + _value,
            Mode.Percent => len * _value / 100,
            _ => _value,
        };
        Apply(ToLength(e, atEnd, target, Context.Tolerance, out var error), error);
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_dragging is { } d && Dynamic(d.Entity, d.AtEnd, cursor, Context.Tolerance, out _) is { } e)
        {
            preview.Entities.Add(e);
        }
    }

    private void Apply(Entity? changed, string? error)
    {
        if (changed is null)
        {
            Context.Error(error ?? "The object cannot be changed that way.");
            return;
        }

        if (!Context.IsEditable(changed))
        {
            Context.Error("The object is on a locked layer.");
            return;
        }

        if (Context.TryCommit("Lengthen", tx => tx.Replace(changed)))
        {
            Context.Info($"New length: {Context.Formatter.Format(Measure(changed) ?? 0)}");
        }
    }

    /// <summary>The length LENGTHEN works on, or null for objects it cannot change.</summary>
    public static double? Measure(Entity e) => e switch
    {
        LineEntity l => l.Length,
        ArcEntity a => a.Length,
        PolylineEntity { IsClosed: false } pl when pl.SegmentCount > 0 => pl.Length,
        _ => null,
    };

    /// <summary>True when the pick is nearer the end than the start.</summary>
    public static bool NearerEnd(Entity e, Point2 pick) => e switch
    {
        LineEntity l => pick.DistanceTo(l.End) < pick.DistanceTo(l.Start),
        ArcEntity a => pick.DistanceTo(a.EndPoint) < pick.DistanceTo(a.StartPoint),
        PolylineEntity pl when pl.Vertices.Length > 0 => pick.DistanceTo(pl.Vertices[^1].Position) < pick.DistanceTo(pl.Vertices[0].Position),
        _ => true,
    };

    /// <summary>The object with the chosen end moved so its length becomes <paramref name="length"/>, or null with an error.</summary>
    public static Entity? ToLength(Entity e, bool atEnd, double length, Tolerance tolerance, out string? error)
    {
        error = null;
        if (!(length > tolerance.Linear))
        {
            error = "That would leave no length.";
            return null;
        }

        switch (e)
        {
            case LineEntity l:
                {
                    var u = (l.End - l.Start) / l.Length;
                    return atEnd ? l with { End = l.Start + (u * length) } : l with { Start = l.End - (u * length) };
                }

            case ArcEntity a:
                {
                    var sweep = length / a.Radius;
                    if (sweep >= Angles.TwoPi - tolerance.Angular)
                    {
                        error = "An arc cannot be lengthened to a full circle or more.";
                        return null;
                    }

                    return atEnd ? a with { Sweep = sweep } : a with { StartAngle = Angles.Normalize(a.StartAngle + a.Sweep - sweep), Sweep = sweep };
                }

            case PolylineEntity { IsClosed: false } pl when pl.SegmentCount > 0:
                return PolylineToLength(pl, atEnd, length - pl.Length, tolerance, out error);
            default:
                error = "Select a line, arc or open polyline.";
                return null;
        }
    }

    /// <summary>The end segment of an open polyline changed by <paramref name="delta"/> (an arc keeps its radius).</summary>
    private static PolylineEntity? PolylineToLength(PolylineEntity pl, bool atEnd, double delta, Tolerance tolerance, out string? error)
    {
        error = null;
        var v = pl.Vertices;
        var n = v.Length;
        var (iFrom, iTo) = atEnd ? (n - 2, n - 1) : (1, 0); // segment from the fixed vertex to the moving one
        var fixedV = v[iFrom].Position;
        var movingV = v[iTo].Position;
        var bulge = atEnd ? v[n - 2].Bulge : v[0].Bulge;
        if (bulge == 0)
        {
            var len = fixedV.DistanceTo(movingV);
            var next = len + delta;
            if (!(next > tolerance.Linear))
            {
                error = "That would shorten the end segment to nothing.";
                return null;
            }

            var moved = fixedV + ((movingV - fixedV) / len * next);
            return pl with { Vertices = v.SetItem(iTo, v[iTo] with { Position = moved }) };
        }

        // Arc end segment: keep its centre and radius; change its sweep.
        var startV = atEnd ? fixedV : movingV;
        var endV = atEnd ? movingV : fixedV;
        if (!Arc2.TryFromBulge(startV, endV, bulge, tolerance.Linear, out var arc))
        {
            error = "The end segment cannot be lengthened.";
            return null;
        }

        var newSweep = Math.Sign(arc.Sweep) * ((Math.Abs(arc.Sweep) * arc.Radius) + delta) / arc.Radius;
        if (!(Math.Abs(newSweep) * arc.Radius > tolerance.Linear) || Math.Abs(newSweep) >= Angles.TwoPi - tolerance.Angular)
        {
            error = "The end arc cannot take that length.";
            return null;
        }

        var newBulge = Math.Tan(newSweep / 4);
        if (atEnd)
        {
            var end = arc.PointAt(arc.StartAngle + newSweep);
            return pl with { Vertices = v.SetItem(n - 2, v[n - 2] with { Bulge = newBulge }).SetItem(n - 1, v[n - 1] with { Position = end }) };
        }

        var start = arc.PointAt(arc.EndAngle - newSweep);
        return pl with { Vertices = v.SetItem(0, new PolylineVertex(start, newBulge)) };
    }

    /// <summary>DYnamic: the chosen end moved to where <paramref name="to"/> lies along the object's line or circle.</summary>
    public static Entity? Dynamic(Entity e, bool atEnd, Point2 to, Tolerance tolerance, out string? error)
    {
        error = null;
        switch (e)
        {
            case LineEntity l:
                {
                    var u = (l.End - l.Start) / l.Length;
                    var length = atEnd ? (to - l.Start).Dot(u) : (l.End - to).Dot(u);
                    return ToLength(e, atEnd, length, tolerance, out error);
                }

            case ArcEntity a:
                {
                    var angle = (to - a.Center).Angle;
                    var sweep = atEnd ? Angles.Normalize(angle - a.StartAngle) : Angles.Normalize(a.StartAngle + a.Sweep - angle);
                    return ToLength(e, atEnd, sweep * a.Radius, tolerance, out error);
                }

            default:
                error = "DYnamic works on lines and arcs.";
                return null;
        }
    }
}
