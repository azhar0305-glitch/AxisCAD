using AxisCAD.Commands.Input;
using AxisCAD.Geometry;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// ROTATE: select; base point; rotation angle (typed degrees or a point), or Reference: reference angle
/// (typed or two points) then new angle. Positive angles are counterclockwise.
/// </summary>
public sealed class RotateCommand : SelectionEditCommand
{
    private static readonly PromptOption ReferenceOption = new("R", "Reference");
    private Point2? _base;
    private bool _reference;
    private Point2? _refFirst;
    private double? _refAngle;

    public override string Name => "ROTATE";

    protected override Prompt StepPrompt
    {
        get
        {
            if (_base is not { } b)
            {
                return new Prompt("Specify base point", PromptInput.Point, []);
            }

            if (!_reference)
            {
                return new Prompt("Specify rotation angle", PromptInput.Point | PromptInput.Scalar, [ReferenceOption], b, ScalarKind.Angle);
            }

            if (_refAngle is null)
            {
                return _refFirst is { } f
                    ? new Prompt("Specify second point of reference", PromptInput.Point, [], f)
                    : new Prompt("Specify reference angle or first point", PromptInput.Point | PromptInput.Scalar, [], null, ScalarKind.Angle);
            }

            return new Prompt("Specify new angle", PromptInput.Point | PromptInput.Scalar, [], b, ScalarKind.Angle);
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_base is not { } b)
        {
            _base = point;
            return;
        }

        if (_reference && _refAngle is null)
        {
            if (_refFirst is not { } f)
            {
                _refFirst = point;
                return;
            }

            if (f.DistanceTo(point) <= Context.Tolerance.Linear)
            {
                Context.Error("The reference points coincide; specify a different second point.");
                return;
            }

            _refAngle = (point - f).Angle;
            return;
        }

        if (b.DistanceTo(point) <= Context.Tolerance.Linear)
        {
            Context.Error("The point coincides with the base point and defines no angle.");
            return;
        }

        Apply((point - b).Angle);
    }

    public override void OnScalar(double value)
    {
        if (!double.IsFinite(value))
        {
            Context.Error("Angle must be a finite number.");
            return;
        }

        if (_reference && _refAngle is null && _refFirst is null)
        {
            _refAngle = value;
            return;
        }

        Apply(value);
    }

    public override void OnOption(string keyword)
    {
        if (_base is not null && !_reference && keyword == ReferenceOption.Keyword)
        {
            _reference = true;
            return;
        }

        base.OnOption(keyword);
    }

    protected override void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
        if (_base is not { } b || (_reference && _refAngle is null))
        {
            if (_refFirst is { } f && _refAngle is null)
            {
                preview.Guides.Add((f, cursor));
            }

            return;
        }

        if (b.DistanceTo(cursor) > Context.Tolerance.Linear)
        {
            AddTransformedPreview(preview, Transform2.Rotation(Sweep((cursor - b).Angle), b));
        }

        preview.Guides.Add((b, cursor));
    }

    public override string? DescribeCursor(Point2 cursor) =>
        _base is { } b && !(_reference && _refAngle is null) && b.DistanceTo(cursor) > Context.Tolerance.Linear
            ? "Rotation " + LengthFormatter.FormatAngle(Angles.Normalize(Sweep((cursor - b).Angle)))
            : null;

    private double Sweep(double target) => target - (_reference ? _refAngle ?? 0 : 0);

    private void Apply(double target)
    {
        if (CommitTransform("Rotate", Transform2.Rotation(Sweep(target), _base!.Value), copy: false))
        {
            Finish();
        }
    }
}

/// <summary>
/// SCALE: select; base point; positive factor (typed, or a point at that distance from the base),
/// or Reference: reference length (typed or two points) then new length.
/// </summary>
public sealed class ScaleCommand : SelectionEditCommand
{
    private static readonly PromptOption ReferenceOption = new("R", "Reference");
    private Point2? _base;
    private bool _reference;
    private Point2? _refFirst;
    private double? _refLength;

    public override string Name => "SCALE";

    protected override Prompt StepPrompt
    {
        get
        {
            if (_base is not { } b)
            {
                return new Prompt("Specify base point", PromptInput.Point, []);
            }

            if (!_reference)
            {
                return new Prompt("Specify scale factor", PromptInput.Point | PromptInput.Scalar, [ReferenceOption], b, ScalarKind.Number);
            }

            if (_refLength is null)
            {
                return _refFirst is { } f
                    ? new Prompt("Specify second point of reference", PromptInput.Point, [], f)
                    : new Prompt("Specify reference length or first point", PromptInput.Point | PromptInput.Scalar, [], null, ScalarKind.Length);
            }

            return new Prompt("Specify new length", PromptInput.Point | PromptInput.Scalar, [], b, ScalarKind.Length);
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_base is not { } b)
        {
            _base = point;
            return;
        }

        if (_reference && _refLength is null)
        {
            if (_refFirst is not { } f)
            {
                _refFirst = point;
                return;
            }

            SetReference(f.DistanceTo(point));
            return;
        }

        Apply(b.DistanceTo(point));
    }

    public override void OnScalar(double value)
    {
        if (_reference && _refLength is null && _refFirst is null)
        {
            SetReference(value);
            return;
        }

        Apply(value);
    }

    public override void OnOption(string keyword)
    {
        if (_base is not null && !_reference && keyword == ReferenceOption.Keyword)
        {
            _reference = true;
            return;
        }

        base.OnOption(keyword);
    }

    protected override void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
        if (_base is not { } b || (_reference && _refLength is null))
        {
            if (_refFirst is { } f && _refLength is null)
            {
                preview.Guides.Add((f, cursor));
            }

            return;
        }

        var factor = Factor(b.DistanceTo(cursor));
        if (factor > 1e-9 && double.IsFinite(factor))
        {
            AddTransformedPreview(preview, Transform2.Scaling(factor, b));
        }

        preview.Guides.Add((b, cursor));
    }

    public override string? DescribeCursor(Point2 cursor) =>
        _base is { } b && !(_reference && _refLength is null)
            ? "Factor " + Factor(b.DistanceTo(cursor)).ToString("G6", System.Globalization.CultureInfo.InvariantCulture)
            : null;

    private double Factor(double value) => _reference ? value / _refLength!.Value : value;

    private void SetReference(double length)
    {
        if (!(length > Context.Tolerance.Linear) || !double.IsFinite(length))
        {
            Context.Error("Reference length must be greater than zero.");
            return;
        }

        _refLength = length;
    }

    private void Apply(double value)
    {
        var factor = Factor(value);
        if (!(factor > 0) || !double.IsFinite(factor) || !(value > Context.Tolerance.Linear))
        {
            Context.Error(_reference ? "New length must be greater than zero." : "Scale factor must be greater than zero.");
            return;
        }

        if (CommitTransform("Scale", Transform2.Scaling(factor, _base!.Value), copy: false))
        {
            Finish();
        }
    }
}

/// <summary>MIRROR: select; two points on the mirror line; erase source objects? (default No).</summary>
public sealed class MirrorCommand : SelectionEditCommand
{
    private static readonly PromptOption Yes = new("Y", "Yes");
    private static readonly PromptOption No = new("N", "No");
    private Point2? _first;
    private Point2? _second;

    public override string Name => "MIRROR";

    protected override Prompt StepPrompt => _first is not { } a
        ? new Prompt("Specify first point of mirror line", PromptInput.Point, [])
        : _second is null
            ? new Prompt("Specify second point of mirror line", PromptInput.Point, [], a)
            : new Prompt("Erase source objects? <No>", PromptInput.Enter, [Yes, No]);

    public override void OnPoint(Point2 point)
    {
        if (_first is not { } a)
        {
            _first = point;
            return;
        }

        if (_second is null)
        {
            if (a.DistanceTo(point) <= Context.Tolerance.Linear)
            {
                Context.Error("The mirror line needs two distinct points.");
                return;
            }

            _second = point;
            return;
        }

        base.OnPoint(point);
    }

    public override void OnOption(string keyword)
    {
        if (_second is not null && (keyword == Yes.Keyword || keyword == No.Keyword))
        {
            Apply(eraseSource: keyword == Yes.Keyword);
            return;
        }

        base.OnOption(keyword);
    }

    protected override void OnStepEnter()
    {
        if (_second is null)
        {
            base.OnStepEnter();
            return;
        }

        Apply(eraseSource: false);
    }

    protected override void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
        if (_first is not { } a)
        {
            return;
        }

        var b = _second ?? cursor;
        if (a.DistanceTo(b) > Context.Tolerance.Linear)
        {
            AddTransformedPreview(preview, Transform2.Mirror(a, b));
            preview.Guides.Add((a, b));
        }
    }

    private void Apply(bool eraseSource)
    {
        if (CommitTransform("Mirror", Transform2.Mirror(_first!.Value, _second!.Value), copy: !eraseSource))
        {
            Finish();
        }
    }
}
