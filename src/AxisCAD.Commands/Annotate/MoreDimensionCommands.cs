using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Annotate;

/// <summary>DIMARC: select an arc, then the location of the dimension arc. The dimension follows the arc.</summary>
public sealed class ArcLengthDimensionCommand : DimensionCommandBase
{
    private ArcEntity? _arc;

    public override string Name => "DIMARC";

    public override Prompt Prompt =>
        AskingText ? TextPrompt
        : _arc is null ? new Prompt("Select an arc", PromptInput.Point | PromptInput.Pick, [])
        : new Prompt("Specify arc length dimension location", PromptInput.Point, [TextOption], _arc.Center);

    public override void OnPoint(Point2 point)
    {
        if (_arc is not null)
        {
            Commit(point);
            return;
        }

        switch (Context.PickEntity(point))
        {
            case ArcEntity a:
                _arc = a;
                return;
            case null:
                Context.Error("No object there.");
                return;
            default:
                Context.Error("Select an arc.");
                return;
        }
    }

    public override void OnOption(string keyword)
    {
        if (_arc is not null && keyword == TextOption.Keyword)
        {
            StartTextOverride();
            return;
        }

        base.OnOption(keyword);
    }

    protected override DimensionEntity? Build(Point2 location) => _arc is { } a
        ? New(DimensionKind.ArcLength, a.StartPoint, a.EndPoint, a.Center, location) with { Ref1 = new DimRef(a.Id, DimFeature.Curve) }
        : null;
}

/// <summary>
/// DIMORDINATE: a feature point, then the end of the leader. The X or Y distance from the drawing origin is shown;
/// which one follows the leader (mostly vertical: X, mostly horizontal: Y) unless an option fixes it.
/// </summary>
public sealed class OrdinateDimensionCommand : DimensionCommandBase
{
    private static readonly PromptOption XOption = new("X", "Xdatum");
    private static readonly PromptOption YOption = new("Y", "Ydatum");
    private Point2? _feature;
    private DimRef? _ref;
    private double? _rotation;

    public override string Name => "DIMORDINATE";

    public override Prompt Prompt =>
        AskingText ? TextPrompt
        : _feature is null ? new Prompt("Specify feature location", PromptInput.Point, [])
        : new Prompt("Specify leader endpoint", PromptInput.Point, [XOption, YOption, TextOption], _feature);

    public override void OnPoint(Point2 point)
    {
        if (_feature is null)
        {
            _feature = point;
            _ref = PointRef(point);
            return;
        }

        if (point.DistanceTo(_feature.Value) <= Context.Tolerance.Linear)
        {
            Context.Error("The leader endpoint must differ from the feature location.");
            return;
        }

        Commit(point);
    }

    public override void OnOption(string keyword)
    {
        if (_feature is not null)
        {
            switch (keyword)
            {
                case "X":
                    _rotation = 0;
                    return;
                case "Y":
                    _rotation = Math.PI / 2;
                    return;
                case "T":
                    StartTextOverride();
                    return;
            }
        }

        base.OnOption(keyword);
    }

    protected override DimensionEntity? Build(Point2 location)
    {
        if (_feature is not { } f || location.DistanceTo(f) <= Context.Tolerance.Linear)
        {
            return null;
        }

        var rotation = _rotation ?? AutomaticRotation(f, location);
        return New(DimensionKind.Ordinate, f, f, Point2.Origin, location) with { Rotation = rotation, Ref1 = _ref };
    }

    /// <summary>A mostly vertical leader measures X; a mostly horizontal one measures Y.</summary>
    public static double AutomaticRotation(Point2 feature, Point2 leaderEnd) =>
        Math.Abs(leaderEnd.X - feature.X) > Math.Abs(leaderEnd.Y - feature.Y) ? Math.PI / 2 : 0;
}

/// <summary>
/// DIMBASELINE and DIMCONTINUE: pick a linear, aligned, angular or ordinate dimension, then give points; each makes
/// a new dimension in its own transaction. Baseline dimensions all start at the base's first extension line and
/// stack outward by the style's baseline spacing; continued dimensions start where the previous one ends and share
/// its dimension line. Each new dimension becomes the base for the next. Enter finishes; S picks another base.
/// </summary>
public sealed class ChainDimensionCommand(bool baseline) : CadCommand
{
    private static readonly PromptOption SelectOption = new("S", "Select");
    private DimensionEntity? _base;
    private int _count;

    public override string Name => baseline ? "DIMBASELINE" : "DIMCONTINUE";

    public override Prompt Prompt => _base is null
        ? new Prompt(baseline ? "Select base dimension" : "Select continued dimension", PromptInput.Point | PromptInput.Pick, [])
        : new Prompt(_base.Kind == DimensionKind.Ordinate ? "Specify feature location or <done>" : "Specify second extension line origin or <done>",
            PromptInput.Point | PromptInput.Enter, [SelectOption], Origin(_base));

    public override void OnPoint(Point2 point)
    {
        if (_base is null)
        {
            switch (Context.PickEntity(point))
            {
                case DimensionEntity { Kind: DimensionKind.Linear or DimensionKind.Aligned or DimensionKind.Angular or DimensionKind.Ordinate } d:
                    _base = d;
                    return;
                case null:
                    Context.Error("No object there.");
                    return;
                default:
                    Context.Error("Select a linear, aligned, angular or ordinate dimension.");
                    return;
            }
        }

        var next = Next(_base, point, baseline, Context.State, Context.Tolerance, out var error);
        if (next is null || (error ??= next.Validate(Context.Tolerance)) is not null)
        {
            Context.Error(error ?? "The dimension cannot be placed there.");
            return;
        }

        if (Context.TryCommit(next.TypeName, tx => tx.Add(next)))
        {
            _base = next;
            _count++;
            Context.Info($"{next.TypeName}: {next.MeasuredText}.");
        }
    }

    public override void OnOption(string keyword)
    {
        if (keyword == SelectOption.Keyword && _base is not null)
        {
            _base = null;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnEnter()
    {
        Context.Info(_count == 0 ? "Nothing created." : $"{_count} dimension{(_count == 1 ? string.Empty : "s")} created.");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_base is not null && Next(_base, cursor, baseline, Context.State, Context.Tolerance, out _) is { } d && d.Validate(Context.Tolerance) is null)
        {
            preview.Entities.Add(d);
        }
    }

    public override string? DescribeCursor(Point2 cursor) =>
        _base is not null && Next(_base, cursor, baseline, Context.State, Context.Tolerance, out _) is { } d && d.Validate(Context.Tolerance) is null
            ? d.MeasuredText
            : null;

    private Point2 Origin(DimensionEntity d) => d.Kind switch
    {
        DimensionKind.Ordinate => d.P1,
        DimensionKind.Angular => d.P3,
        _ => baseline ? d.P1 : d.P2,
    };

    /// <summary>The dimension that <paramref name="point"/> adds after <paramref name="b"/>, or null with an error.</summary>
    public static DimensionEntity? Next(DimensionEntity b, Point2 point, bool baseline, DrawingState state, Tolerance tolerance, out string? error)
    {
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(state);
        error = null;
        var spacing = b.Style.BaselineSpacing * b.Style.Scale * b.SizeFactor;
        var pointRef = Associativity.FindPointFeature(state, point, tolerance.Linear);
        var fresh = b with { Id = EntityId.New(), Override = null, IsDetached = false, Ref1 = null, Ref2 = null, LayerId = state.CurrentLayerId };
        switch (b.Kind)
        {
            case DimensionKind.Linear:
            case DimensionKind.Aligned:
                {
                    var u = b.Kind == DimensionKind.Linear ? b.Direction : (b.P2 - b.P1).TryNormalize(0, out var w) ? w : Vector2.UnitX;
                    var n = u.Perpendicular;
                    var origin = baseline ? b.P1 : b.P2;
                    var side = (b.LinePoint - origin).Dot(n) >= 0 ? 1.0 : -1.0;
                    var line = baseline ? b.LinePoint + (n * (side * spacing)) : b.LinePoint;
                    var d = fresh with
                    {
                        Kind = DimensionKind.Linear,
                        Rotation = u.Angle,
                        P1 = origin,
                        P2 = point,
                        P3 = origin,
                        LinePoint = line,
                        Ref1 = baseline ? b.Ref1 : b.Ref2,
                        Ref2 = pointRef,
                    };
                    if (d.Measurement <= tolerance.Linear)
                    {
                        error = "The point is level with the dimension's start; it would measure zero.";
                        return null;
                    }

                    return d;
                }

            case DimensionKind.Angular:
                {
                    var v = b.P3;
                    var (_, _, startRay, endRay) = b.AngularSector();
                    var from = baseline ? startRay : endRay;
                    var to = point - v;
                    if (to.Length <= tolerance.Linear)
                    {
                        error = "The point must differ from the vertex.";
                        return null;
                    }

                    var sweep = Angles.Normalize(to.Angle - from.Angle);
                    if (sweep <= tolerance.Angular || sweep >= Math.PI - tolerance.Angular)
                    {
                        error = "The new angle must be more than 0° and less than 180°, counterclockwise from the base dimension.";
                        return null;
                    }

                    var radius = b.LinePoint.DistanceTo(v) + (baseline ? spacing : 0);
                    var mid = from.Angle + (sweep / 2);
                    return fresh with
                    {
                        P1 = v + from,
                        P2 = point,
                        LinePoint = v + (new Vector2(Math.Cos(mid), Math.Sin(mid)) * radius),
                    };
                }

            case DimensionKind.Ordinate:
                {
                    var n = b.Direction.Perpendicular;
                    return fresh with
                    {
                        P1 = point,
                        P2 = point,
                        LinePoint = point + (n * (b.LinePoint - point).Dot(n)),
                        Ref1 = pointRef,
                    };
                }

            default:
                error = "Select a linear, aligned, angular or ordinate dimension.";
                return null;
        }
    }
}

/// <summary>
/// QDIM: select objects, then the dimension line position. Their end points, vertices and centres are dimensioned
/// in one step, horizontally or vertically (from where the position lies beside them), as a continuous chain
/// (default), a baseline stack or ordinates from the drawing origin. One transaction.
/// </summary>
public sealed class QuickDimensionCommand : SelectionEditCommand
{
    public const int MaxPoints = 500;

    public enum Mode
    {
        Continuous,
        Baseline,
        Ordinate,
    }

    private static readonly PromptOption[] ModeOptions = [new("C", "Continuous"), new("B", "Baseline"), new("O", "Ordinate")];
    private Mode _mode;

    public override string Name => "QDIM";

    protected override Prompt StepPrompt => new($"Specify dimension line position ({_mode})", PromptInput.Point, ModeOptions);

    public override void OnOption(string keyword)
    {
        if (!HasSources)
        {
            base.OnOption(keyword);
            return;
        }

        _mode = keyword switch
        {
            "B" => Mode.Baseline,
            "O" => Mode.Ordinate,
            _ => Mode.Continuous,
        };
    }

    public override void OnPoint(Point2 point)
    {
        if (!HasSources)
        {
            base.OnPoint(point);
            return;
        }

        var dims = Build(Sources, point, _mode, Context.State, Context.Tolerance, out var error);
        if (dims is null)
        {
            Context.Error(error!);
            return;
        }

        if (Context.TryCommit("Quick dimension", tx =>
            {
                foreach (var d in dims)
                {
                    tx.Add(d);
                }
            }))
        {
            Context.Info($"{dims.Count} dimension{(dims.Count == 1 ? string.Empty : "s")} created.");
            Finish();
        }
    }

    protected override void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
        if (Build(Sources, cursor, _mode, Context.State, Context.Tolerance, out _) is { } dims)
        {
            preview.Entities.AddRange(dims);
        }
    }

    /// <summary>The points of an object that quick dimensioning measures to.</summary>
    public static IEnumerable<Point2> FeaturePoints(Entity e) => e switch
    {
        LineEntity l => [l.Start, l.End],
        PolylineEntity pl => pl.Vertices.Select(v => v.Position),
        ArcEntity a => [a.StartPoint, a.EndPoint, a.Center],
        CircleEntity c => [c.Center],
        EllipseEntity el => [el.Center],
        PointEntity p => [p.Location],
        _ => [],
    };

    /// <summary>The dimensions for the selection placed at <paramref name="position"/>, or null with an error.</summary>
    public static List<DimensionEntity>? Build(IReadOnlyList<Entity> sources, Point2 position, Mode mode, DrawingState state, Tolerance tolerance, out string? error)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(state);
        error = null;
        var points = sources.SelectMany(FeaturePoints).Take(MaxPoints + 1).ToList();
        if (points.Count > MaxPoints)
        {
            error = $"Too many points to dimension (more than {MaxPoints}).";
            return null;
        }

        if (points.Count < (mode == Mode.Ordinate ? 1 : 2))
        {
            error = "Select lines, polylines, arcs, circles or points with at least two points to dimension.";
            return null;
        }

        var box = Bounds2.Empty;
        foreach (var p in points)
        {
            box = box.Include(p);
        }

        // Beside the points left or right (more than above or below): vertical dimensions; else horizontal.
        var beyondX = Math.Max(box.MinX - position.X, position.X - box.MaxX);
        var beyondY = Math.Max(box.MinY - position.Y, position.Y - box.MaxY);
        var vertical = beyondX > beyondY;
        var u = vertical ? Vector2.UnitY : Vector2.UnitX;
        var n = u.Perpendicular;

        // One point per distinct position along the measured direction.
        var ordered = new List<Point2>();
        foreach (var p in points.OrderBy(p => (p - Point2.Origin).Dot(u)))
        {
            if (ordered.Count == 0 || (p - ordered[^1]).Dot(u) > tolerance.Linear)
            {
                ordered.Add(p);
            }
        }

        if (ordered.Count < (mode == Mode.Ordinate ? 1 : 2))
        {
            error = "The points are all level; there is nothing to dimension in that direction.";
            return null;
        }

        var style = state.CurrentDimStyle;
        var layer = state.CurrentLayerId;
        DimRef? Ref(Point2 p) => Associativity.FindPointFeature(state, p, tolerance.Linear);
        DimensionEntity New(DimensionKind kind, Point2 a, Point2 b, Point2 c, Point2 line) =>
            new(EntityId.New(), layer, kind, a, b, c, line, style, state.ActiveUnits) { Rotation = u.Angle, SizeFactor = state.AnnotationFactor(style.Annotative) };

        var result = new List<DimensionEntity>();
        switch (mode)
        {
            case Mode.Continuous:
                for (var i = 1; i < ordered.Count; i++)
                {
                    result.Add(New(DimensionKind.Linear, ordered[i - 1], ordered[i], ordered[i - 1], position) with { Ref1 = Ref(ordered[i - 1]), Ref2 = Ref(ordered[i]) });
                }

                break;
            case Mode.Baseline:
                {
                    var away = (position - box.Center).Dot(n) >= 0 ? n : -n;
                    var spacing = style.BaselineSpacing * style.Scale;
                    for (var i = 1; i < ordered.Count; i++)
                    {
                        result.Add(New(DimensionKind.Linear, ordered[0], ordered[i], ordered[0], position + (away * (spacing * (i - 1))))
                            with { Ref1 = Ref(ordered[0]), Ref2 = Ref(ordered[i]) });
                    }

                    break;
                }

            default:
                foreach (var p in ordered)
                {
                    result.Add(New(DimensionKind.Ordinate, p, p, Point2.Origin, p + (n * (position - p).Dot(n))) with { Ref1 = Ref(p) });
                }

                break;
        }

        if (result.FirstOrDefault(d => d.Validate(tolerance) is not null) is { } bad)
        {
            error = bad.Validate(tolerance);
            return null;
        }

        return result;
    }
}
