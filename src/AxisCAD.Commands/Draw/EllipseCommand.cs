using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>
/// ELLIPSE: centre, end point of one axis, then the other half-axis as a distance or a point (its distance from
/// the centre). Option Axis: both end points of one axis (the centre is their midpoint), then the other
/// half-axis. Either axis may be the longer one; the stored ellipse always has ratio ≤ 1. Option Isocircle (offered
/// in isometric drafting, D-048): centre, then radius or a point on the circle, drawn on the current isometric plane.
/// </summary>
public sealed class EllipseCommand : CadCommand
{
    private static readonly PromptOption AxisOption = new("A", "Axis end");
    private static readonly PromptOption IsoOption = new("I", "Isocircle");
    private bool _axisMode;
    private bool _isoMode;
    private IsoPlane _plane;
    private Point2? _first;    // centre (centre mode) or first axis end (axis mode)
    private Point2? _center;
    private Vector2? _axis;    // centre → end of the first axis

    public override string Name => "ELLIPSE";

    public override Prompt Prompt
    {
        get
        {
            if (_axis is not null)
            {
                return new Prompt("Specify distance to other axis", PromptInput.Point | PromptInput.Scalar, [], _center);
            }

            if (_isoMode)
            {
                return _center is { } ic
                    ? new Prompt($"Specify radius of isocircle ({Isometric.Describe(_plane).ToLowerInvariant()} plane)", PromptInput.Point | PromptInput.Scalar, [], ic)
                    : new Prompt("Specify centre of isocircle", PromptInput.Point, []);
            }

            if (_axisMode)
            {
                return _first is { } f
                    ? new Prompt("Specify other end point of axis", PromptInput.Point, [], f)
                    : new Prompt("Specify first end point of axis", PromptInput.Point, []);
            }

            return _center is { } c
                ? new Prompt("Specify end point of axis", PromptInput.Point, [], c)
                : new Prompt("Specify centre point", PromptInput.Point, Context.Drafting.Isometric ? [AxisOption, IsoOption] : [AxisOption]);
        }
    }

    public override void OnOption(string keyword)
    {
        if (_center is null && !_axisMode && keyword == AxisOption.Keyword)
        {
            _axisMode = true;
            return;
        }

        if (_center is null && !_axisMode && keyword == IsoOption.Keyword && Context.Drafting.Isometric)
        {
            _isoMode = true;
            _plane = Context.Drafting.IsoPlane;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        if (_isoMode)
        {
            if (_center is not { } ic)
            {
                _center = point;
                return;
            }

            CreateIsocircle(IsoRadius(ic, point));
            return;
        }

        if (_axis is not null)
        {
            Create(_center!.Value.DistanceTo(point));
            return;
        }

        if (_axisMode)
        {
            if (_first is not { } f)
            {
                _first = point;
                return;
            }

            if (f.DistanceTo(point) <= 2 * Context.Tolerance.Linear)
            {
                Context.Error("The axis end points must differ.");
                return;
            }

            _center = Point2.Midpoint(f, point);
            _axis = point - _center.Value;
            return;
        }

        if (_center is not { } c)
        {
            _center = point;
            return;
        }

        if (c.DistanceTo(point) <= Context.Tolerance.Linear)
        {
            Context.Error("The axis end point must differ from the centre.");
            return;
        }

        _axis = point - c;
    }

    public override void OnScalar(double value)
    {
        if (_isoMode && _center is not null)
        {
            CreateIsocircle(value);
            return;
        }

        if (_axis is null)
        {
            base.OnScalar(value);
            return;
        }

        Create(value);
    }

    public override void OnEnter()
    {
        Context.Info("Nothing created.");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_isoMode)
        {
            if (_center is { } ic)
            {
                if (Isocircle(IsoRadius(ic, cursor)) is { } circle)
                {
                    preview.Entities.Add(circle);
                }

                preview.Guides.Add((ic, cursor));
            }

            return;
        }

        if (_axis is { } axis)
        {
            var c = _center!.Value;
            if (Shape(c.DistanceTo(cursor)) is { } e)
            {
                preview.Entities.Add(e);
            }

            preview.Guides.Add((c - axis, c + axis));
            preview.Guides.Add((c, cursor));
        }
        else if (_axisMode && _first is { } f)
        {
            preview.Guides.Add((f, cursor));
        }
        else if (!_axisMode && _center is { } c)
        {
            preview.Guides.Add((c, cursor));
        }
    }

    public override string? DescribeCursor(Point2 cursor) =>
        _isoMode ? (_center is { } ic ? "Radius " + Context.Formatter.Format(IsoRadius(ic, cursor)) : null)
        : _axis is not null ? "Other axis " + Context.Formatter.Format(_center!.Value.DistanceTo(cursor))
        : !_axisMode && _center is { } c ? "Axis " + Context.Formatter.Format(c.DistanceTo(cursor))
        : null;

    private EllipseEntity? Shape(double otherHalfAxis)
    {
        var axis = _axis!.Value;
        var a = axis.Length;
        if (!(otherHalfAxis > Context.Tolerance.Linear) || !double.IsFinite(otherHalfAxis) || !(a > Context.Tolerance.Linear))
        {
            return null;
        }

        return EllipseEntity.Create(EntityId.New(), Context.State.CurrentLayerId, Ellipse2.Full(_center!.Value, axis, otherHalfAxis / a));
    }

    private void Create(double otherHalfAxis)
    {
        if (Shape(otherHalfAxis) is not { } entity)
        {
            Context.Error("The other axis must be greater than zero.");
            return;
        }

        if (Context.TryCommit("Ellipse", tx => tx.Add(entity)))
        {
            Finish();
        }
    }

    /// <summary>
    /// The isocircle radius through a picked point: the r for which the point lies on the isocircle, i.e. the length
    /// of the point's offset written in the plane's axes (so a point picked along an isometric axis gives its distance).
    /// </summary>
    private double IsoRadius(Point2 center, Point2 point)
    {
        var (a1, a2) = Isometric.Axes(_plane);
        var a = Isometric.Direction(a1);
        var b = Isometric.Direction(a2);
        var w = point - center;
        var det = a.Cross(b);
        var x = w.Cross(b) / det;
        var y = a.Cross(w) / det;
        return Math.Sqrt((x * x) + (y * y));
    }

    private EllipseEntity? Isocircle(double radius)
    {
        if (!(radius > Context.Tolerance.Linear) || !double.IsFinite(radius))
        {
            return null;
        }

        var (major, ratio) = Isometric.Circle(_plane, radius);
        return EllipseEntity.Create(EntityId.New(), Context.State.CurrentLayerId, Ellipse2.Full(_center!.Value, major, ratio));
    }

    private void CreateIsocircle(double radius)
    {
        if (Isocircle(radius) is not { } entity)
        {
            Context.Error("The radius must be greater than zero.");
            return;
        }

        if (Context.TryCommit("Isocircle", tx => tx.Add(entity)))
        {
            Finish();
        }
    }
}
