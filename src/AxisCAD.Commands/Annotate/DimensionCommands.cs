using System.Globalization;
using AxisCAD.Commands.Inquiry;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Annotate;

/// <summary>Shared behaviour of the dimension commands: current style, text override, preview and commit.</summary>
public abstract class DimensionCommandBase : CadCommand
{
    protected static readonly PromptOption TextOption = new("T", "Text");

    private bool _askText;

    protected string? Override { get; private set; }

    /// <summary>True while the text override is being entered.</summary>
    protected bool AskingText => _askText;

    protected Prompt TextPrompt => new("Enter dimension text (<> is the measured value, Enter keeps it)", PromptInput.Text | PromptInput.Enter, []);

    /// <summary>The dimension that the given placement point would create, or null when not yet possible.</summary>
    protected abstract DimensionEntity? Build(Point2 location);

    protected DimensionEntity New(DimensionKind kind, Point2 p1, Point2 p2, Point2 p3, Point2 location) =>
        new(EntityId.New(), Context.State.CurrentLayerId, kind, p1, p2, p3, location, Context.State.CurrentDimStyle, Context.Units)
        {
            Override = Override,
            SizeFactor = Context.State.AnnotationFactor(Context.State.CurrentDimStyle.Annotative),
        };

    /// <summary>Associative reference for a point that coincides with an object feature (e.g. an object snap).</summary>
    protected DimRef? PointRef(Point2 p) => Associativity.FindPointFeature(Context.State, p, Context.Tolerance.Linear);

    protected void StartTextOverride() => _askText = true;

    public override void OnText(string text)
    {
        if (!_askText)
        {
            base.OnText(text);
            return;
        }

        var t = text.Trim();
        if (t.Length > DimensionEntity.MaxOverrideLength || t.Any(char.IsControl))
        {
            Context.Error("The text is too long or contains control characters.");
            return;
        }

        Override = t.Length == 0 ? null : t;
        _askText = false;
    }

    public override void OnEnter()
    {
        if (_askText)
        {
            Override = null;
            _askText = false;
            return;
        }

        Context.Info("Nothing created.");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (!_askText && Build(cursor) is { } d && d.Validate(Context.Tolerance) is null)
        {
            preview.Entities.Add(d);
        }
    }

    public override string? DescribeCursor(Point2 cursor) =>
        !_askText && Build(cursor) is { } d && d.Validate(Context.Tolerance) is null ? d.MeasuredText : null;

    protected void Commit(Point2 location)
    {
        var d = Build(location);
        var error = d is null ? "The dimension cannot be placed there (it would measure zero)." : d.Validate(Context.Tolerance);
        if (d is null || error is not null)
        {
            Context.Error(error!);
            return;
        }

        if (Context.TryCommit(d.TypeName, tx => tx.Add(d)))
        {
            Context.Info($"{d.TypeName}: {d.MeasuredText}{(d.IsAssociative ? " (associative)" : string.Empty)}.");
            Finish();
        }
    }
}

/// <summary>
/// DIMLINEAR and DIMALIGNED: two extension line origins (or Enter to select a line or polyline segment), then the
/// dimension line location. Linear picks horizontal or vertical from the location unless an option fixes it.
/// Points that coincide with object features (snaps) make the dimension associative.
/// </summary>
public sealed class LinearDimensionCommand(bool aligned) : DimensionCommandBase
{
    private static readonly PromptOption HorizontalOption = new("H", "Horizontal");
    private static readonly PromptOption VerticalOption = new("V", "Vertical");
    private static readonly PromptOption RotatedOption = new("R", "Rotated");
    private Point2? _p1;
    private Point2? _p2;
    private DimRef? _ref1;
    private DimRef? _ref2;
    private bool _selectObject;
    private bool _askAngle;
    private double? _rotation; // fixed direction; null = automatic

    public override string Name => aligned ? "DIMALIGNED" : "DIMLINEAR";

    public override Prompt Prompt
    {
        get
        {
            if (AskingText)
            {
                return TextPrompt;
            }

            if (_askAngle)
            {
                return new Prompt("Specify angle of dimension line", PromptInput.Scalar, [], Scalar: ScalarKind.Angle);
            }

            if (_selectObject)
            {
                return new Prompt("Select a line or polyline segment to dimension", PromptInput.Point | PromptInput.Pick, []);
            }

            if (_p1 is null)
            {
                return new Prompt("Specify first extension line origin or <select object>", PromptInput.Point | PromptInput.Enter, []);
            }

            if (_p2 is null)
            {
                return new Prompt("Specify second extension line origin", PromptInput.Point, [], _p1);
            }

            return new Prompt("Specify dimension line location", PromptInput.Point,
                aligned ? [TextOption] : [HorizontalOption, VerticalOption, RotatedOption, TextOption]);
        }
    }

    public override void OnEnter()
    {
        if (_p1 is null && !_selectObject && !AskingText)
        {
            _selectObject = true;
            return;
        }

        base.OnEnter();
    }

    public override void OnOption(string keyword)
    {
        if (_p2 is not null)
        {
            switch (keyword)
            {
                case "T":
                    StartTextOverride();
                    return;
                case "H" when !aligned:
                    _rotation = 0;
                    return;
                case "V" when !aligned:
                    _rotation = Math.PI / 2;
                    return;
                case "R" when !aligned:
                    _askAngle = true;
                    return;
            }
        }

        base.OnOption(keyword);
    }

    public override void OnScalar(double value)
    {
        if (_askAngle)
        {
            _rotation = value;
            _askAngle = false;
            return;
        }

        base.OnScalar(value);
    }

    public override void OnPoint(Point2 point)
    {
        if (_selectObject)
        {
            var e = Context.PickEntity(point);
            if (e is null || Measure.StraightSegmentNear(e, point, Context.Tolerance) is not { } seg)
            {
                Context.Error(e is null ? "No object there." : "Select a line or a straight polyline segment.");
                return;
            }

            _p1 = seg.Start;
            _p2 = seg.End;
            (_ref1, _ref2) = e is PolylineEntity pl
                ? (new DimRef(e.Id, DimFeature.Vertex, seg.Index), new DimRef(e.Id, DimFeature.Vertex, (seg.Index + 1) % pl.Vertices.Length))
                : (new DimRef(e.Id, DimFeature.Start), new DimRef(e.Id, DimFeature.End));
            _selectObject = false;
            return;
        }

        if (_p1 is null)
        {
            _p1 = point;
            _ref1 = PointRef(point);
            return;
        }

        if (_p2 is null)
        {
            if (point.DistanceTo(_p1.Value) <= Context.Tolerance.Linear)
            {
                Context.Error("The second origin must differ from the first.");
                return;
            }

            _p2 = point;
            _ref2 = PointRef(point);
            return;
        }

        Commit(point);
    }

    protected override DimensionEntity? Build(Point2 location)
    {
        if (_p1 is not { } a || _p2 is not { } b)
        {
            return null;
        }

        var d = New(aligned ? DimensionKind.Aligned : DimensionKind.Linear, a, b, a, location) with { Ref1 = _ref1, Ref2 = _ref2 };
        if (aligned)
        {
            return d;
        }

        var rotation = _rotation ?? AutomaticRotation(a, b, location);
        var measured = d with { Rotation = rotation };
        return measured.Measurement > Context.Tolerance.Linear ? measured : null;
    }

    /// <summary>Vertical when the location is beside the points (outside their x-span more than their y-span), else horizontal.</summary>
    private static double AutomaticRotation(Point2 a, Point2 b, Point2 location)
    {
        var mid = Point2.Midpoint(a, b);
        var beyondX = Math.Abs(location.X - mid.X) - (Math.Abs(b.X - a.X) / 2);
        var beyondY = Math.Abs(location.Y - mid.Y) - (Math.Abs(b.Y - a.Y) / 2);
        if (Math.Abs(b.X - a.X) <= 1e-12)
        {
            return Math.PI / 2;
        }

        if (Math.Abs(b.Y - a.Y) <= 1e-12)
        {
            return 0;
        }

        return beyondX > beyondY ? Math.PI / 2 : 0;
    }
}

/// <summary>DIMRADIUS and DIMDIAMETER: select a circle or arc, then the text/leader location.</summary>
public sealed class RadialDimensionCommand(bool diameter) : DimensionCommandBase
{
    private Entity? _curve;
    private Point2 _center;
    private double _radius;

    public override string Name => diameter ? "DIMDIAMETER" : "DIMRADIUS";

    public override Prompt Prompt =>
        AskingText ? TextPrompt
        : _curve is null ? new Prompt("Select an arc or circle", PromptInput.Point | PromptInput.Pick, [])
        : new Prompt("Specify dimension line location", PromptInput.Point, [TextOption], _center);

    public override void OnPoint(Point2 point)
    {
        if (_curve is not null)
        {
            Commit(point);
            return;
        }

        switch (Context.PickEntity(point))
        {
            case CircleEntity c:
                (_curve, _center, _radius) = (c, c.Center, c.Radius);
                return;
            case ArcEntity a:
                (_curve, _center, _radius) = (a, a.Center, a.Radius);
                return;
            case null:
                Context.Error("No object there.");
                return;
            default:
                Context.Error("Select an arc or a circle.");
                return;
        }
    }

    public override void OnOption(string keyword)
    {
        if (_curve is not null && keyword == TextOption.Keyword)
        {
            StartTextOverride();
            return;
        }

        base.OnOption(keyword);
    }

    protected override DimensionEntity? Build(Point2 location)
    {
        if (_curve is null)
        {
            return null;
        }

        var dir = (location - _center).TryNormalize(0, out var u) ? u : Vector2.UnitX;
        return New(diameter ? DimensionKind.Diameter : DimensionKind.Radius, _center + (dir * _radius), _center + (dir * _radius), _center, location)
            with { Ref1 = new DimRef(_curve.Id, DimFeature.Curve) };
    }
}

/// <summary>
/// DIMANGULAR: two lines (or straight polyline segments), then the arc location, which also chooses which of the
/// four angles is measured. Enter instead of the first line: vertex and two points (not associative).
/// </summary>
public sealed class AngularDimensionCommand : DimensionCommandBase
{
    private (Point2 A, Point2 B, DimRef Ref, Point2 Pick)? _line1;
    private (Point2 A, Point2 B, DimRef Ref, Point2 Pick)? _line2;
    private bool _vertexMode;
    private Point2? _vertex;
    private Point2? _first;
    private Point2? _second;

    public override string Name => "DIMANGULAR";

    public override Prompt Prompt
    {
        get
        {
            if (AskingText)
            {
                return TextPrompt;
            }

            if (_vertexMode)
            {
                return _vertex is null ? new Prompt("Specify angle vertex", PromptInput.Point, [])
                    : _first is null ? new Prompt("Specify first angle end point", PromptInput.Point, [], _vertex)
                    : _second is null ? new Prompt("Specify second angle end point", PromptInput.Point, [], _vertex)
                    : new Prompt("Specify dimension arc location", PromptInput.Point, [TextOption], _vertex);
            }

            return _line1 is null ? new Prompt("Select first line or <specify vertex>", PromptInput.Point | PromptInput.Pick | PromptInput.Enter, [])
                : _line2 is null ? new Prompt("Select second line", PromptInput.Point | PromptInput.Pick, [])
                : new Prompt("Specify dimension arc location", PromptInput.Point, [TextOption]);
        }
    }

    public override void OnEnter()
    {
        if (_line1 is null && !_vertexMode && !AskingText)
        {
            _vertexMode = true;
            return;
        }

        base.OnEnter();
    }

    public override void OnOption(string keyword)
    {
        if (keyword == TextOption.Keyword && (_line2 is not null || _second is not null))
        {
            StartTextOverride();
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        if (_vertexMode)
        {
            if (_vertex is null)
            {
                _vertex = point;
            }
            else if (point.DistanceTo(_vertex.Value) <= Context.Tolerance.Linear)
            {
                Context.Error("The point must differ from the vertex.");
            }
            else if (_first is null)
            {
                _first = point;
            }
            else if (_second is null)
            {
                _second = point;
            }
            else
            {
                Commit(point);
            }

            return;
        }

        if (_line1 is not null && _line2 is not null)
        {
            Commit(point);
            return;
        }

        var e = Context.PickEntity(point);
        if (e is null || Measure.StraightSegmentNear(e, point, Context.Tolerance) is not { } seg)
        {
            Context.Error(e is null ? "No object there." : "Select a line or a straight polyline segment.");
            return;
        }

        var line = (seg.Start, seg.End, new DimRef(e.Id, DimFeature.Segment, seg.Index), point);
        if (_line1 is null)
        {
            _line1 = line;
            return;
        }

        if (CurveIntersections.LineLine(_line1.Value.A, _line1.Value.B - _line1.Value.A, seg.Start, seg.End - seg.Start, Context.Tolerance.Linear, out _)
            != LineRelation.Intersecting)
        {
            Context.Error("The lines are parallel; there is no angle to dimension.");
            return;
        }

        _line2 = line;
    }

    protected override DimensionEntity? Build(Point2 location)
    {
        if (_vertexMode)
        {
            return _vertex is { } v && _first is { } a && _second is { } b
                ? New(DimensionKind.Angular, a, b, v, location)
                : null;
        }

        if (_line1 is not { } l1 || _line2 is not { } l2)
        {
            return null;
        }

        var u1 = l1.B - l1.A;
        if (CurveIntersections.LineLine(l1.A, u1, l2.A, l2.B - l2.A, Context.Tolerance.Linear, out var t) != LineRelation.Intersecting)
        {
            return null;
        }

        var vertex = l1.A + (u1 * t);
        return New(DimensionKind.Angular, OnRay(l1, vertex), OnRay(l2, vertex), vertex, location) with { Ref1 = l1.Ref, Ref2 = l2.Ref };
    }

    /// <summary>A point on the line away from the vertex, on the side of the pick (else toward the farther end).</summary>
    private Point2 OnRay((Point2 A, Point2 B, DimRef Ref, Point2 Pick) line, Point2 vertex)
    {
        var dir = (line.B - line.A) / line.A.DistanceTo(line.B);
        var along = (line.Pick - vertex).Dot(dir);
        if (Math.Abs(along) > Context.Tolerance.Linear)
        {
            return vertex + (dir * along);
        }

        return line.A.DistanceTo(vertex) > line.B.DistanceTo(vertex) ? line.A : line.B;
    }
}

/// <summary>
/// DIMSTYLE: list, create, choose and modify dimension styles. Modifying a style updates every dimension that uses it,
/// one transaction per change. Enter finishes.
/// </summary>
public sealed class DimStyleCommand : CadCommand
{
    private enum Step
    {
        Menu,
        New,
        Current,
        Rename,
        TextHeight,
        ArrowSize,
        Arrow,
        Precision,
        Scale,
    }

    private static readonly PromptOption[] MenuOptions =
    [
        new("N", "New"), new("C", "Current"), new("R", "Rename"), new("T", "Text height"), new("A", "Arrow size"),
        new("K", "Arrow kind"), new("P", "Precision"), new("S", "Scale"), new("AN", "Annotative"), new("L", "List"),
    ];

    private static readonly PromptOption[] ArrowOptions = [new("C", "Closed"), new("T", "Tick")];

    private Step _step;

    public override string Name => "-DIMSTYLE";

    public override Prompt Prompt
    {
        get
        {
            var s = Context.State.CurrentDimStyle;
            var f = Context.Formatter;
            return _step switch
            {
                Step.New => new Prompt("Enter name for new dimension style", PromptInput.Text, []),
                Step.Current => new Prompt("Enter dimension style name to make current", PromptInput.Text, []),
                Step.Rename => new Prompt($"Enter new name for '{s.Name}'", PromptInput.Text, []),
                Step.TextHeight => new Prompt($"Specify text height <{f.Format(s.TextHeight)}>", PromptInput.Scalar, []),
                Step.ArrowSize => new Prompt($"Specify arrow size <{f.Format(s.ArrowSize)}>", PromptInput.Scalar, []),
                Step.Arrow => new Prompt($"Arrow kind <{s.Arrow}>", PromptInput.None, ArrowOptions),
                Step.Precision => new Prompt($"Specify precision, 0–{DimStyle.MaxPrecision} <{s.Precision}>", PromptInput.Scalar, [], Scalar: ScalarKind.Number),
                Step.Scale => new Prompt($"Specify overall scale <{s.Scale.ToString("0.####", CultureInfo.InvariantCulture)}>", PromptInput.Scalar, [], Scalar: ScalarKind.Number),
                _ => new Prompt($"Dimension style '{s.Name}' ({Describe(s)})", PromptInput.Enter, MenuOptions),
            };
        }
    }

    public override void OnOption(string keyword)
    {
        var s = Context.State.CurrentDimStyle;
        if (_step == Step.Arrow)
        {
            Report(DimStyleEdits.Modify(Context.Document, s with { Arrow = keyword == "T" ? ArrowKind.Tick : ArrowKind.Closed }));
            return;
        }

        if (_step != Step.Menu)
        {
            base.OnOption(keyword);
            return;
        }

        if (keyword == "AN")
        {
            var current = Context.State.CurrentDimStyle;
            Report(DimStyleEdits.Modify(Context.Document, current with { Annotative = !current.Annotative }));
            return;
        }

        if (keyword == "L")
        {
            foreach (var d in Context.State.DimStyles)
            {
                Context.Info($"{d.Name}{(d.Id == Context.State.CurrentDimStyleId ? " (current)" : string.Empty)}: {Describe(d)}");
            }

            return;
        }

        _step = keyword switch
        {
            "N" => Step.New,
            "C" => Step.Current,
            "R" => Step.Rename,
            "T" => Step.TextHeight,
            "A" => Step.ArrowSize,
            "K" => Step.Arrow,
            "P" => Step.Precision,
            _ => Step.Scale,
        };
    }

    public override void OnText(string text)
    {
        var current = Context.State.CurrentDimStyle;
        EditResult result;
        switch (_step)
        {
            case Step.New:
                result = DimStyleEdits.Create(Context.Document, text, current, out _);
                break;
            case Step.Current:
                result = DimStyleEdits.FindByName(Context.State, text) is { } style
                    ? DimStyleEdits.SetCurrent(Context.Document, style.Id)
                    : EditResult.Fail($"There is no dimension style named '{text.Trim()}'.");
                break;
            case Step.Rename:
                result = current.Id == DimStyleId.Standard
                    ? EditResult.Fail("The Standard dimension style cannot be renamed.")
                    : DimStyleEdits.Modify(Context.Document, current with { Name = text.Trim() });
                break;
            default:
                base.OnText(text);
                return;
        }

        Report(result);
    }

    public override void OnScalar(double value)
    {
        var s = Context.State.CurrentDimStyle;
        var result = _step switch
        {
            Step.TextHeight => DimStyleEdits.Modify(Context.Document, s with { TextHeight = value }),
            Step.ArrowSize => DimStyleEdits.Modify(Context.Document, s with { ArrowSize = value }),
            Step.Precision when value == Math.Floor(value) => DimStyleEdits.Modify(Context.Document, s with { Precision = (int)Math.Clamp(value, -1, 99) }),
            Step.Precision => EditResult.Fail("Precision must be a whole number."),
            Step.Scale => DimStyleEdits.Modify(Context.Document, s with { Scale = value }),
            _ => EditResult.Fail("A value is not expected here."),
        };
        Report(result);
    }

    public override void OnEnter()
    {
        if (_step != Step.Menu)
        {
            _step = Step.Menu;
            return;
        }

        Finish();
    }

    private void Report(EditResult result)
    {
        if (result.Success)
        {
            Context.Info(result.Message);
            _step = Step.Menu;
        }
        else
        {
            Context.Error(result.Message);
        }
    }

    private string Describe(DimStyle s)
    {
        var f = Context.Formatter;
        return string.Create(CultureInfo.InvariantCulture,
            $"text {f.Format(s.TextHeight)}, arrows {s.Arrow} {f.Format(s.ArrowSize)}, precision {s.Precision}, scale {s.Scale:0.####}{(s.Annotative ? ", annotative (paper sizes)" : string.Empty)}, sample {s.FormatLength(1234.5678, Context.Units)}");
    }
}
