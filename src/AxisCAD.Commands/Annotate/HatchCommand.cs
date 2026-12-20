using System.Collections.Immutable;
using System.Globalization;
using AxisCAD.Commands.Draw;
using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Annotate;

/// <summary>
/// HATCH (ANN-03): fills a region bounded by closed objects (circles, full ellipses, closed polylines). Boundaries are
/// chosen by selecting the objects, or by picking internal points: the smallest closed object around the point is the
/// outer boundary and every closed object inside it becomes an island. The hatch is associative and follows its
/// boundary objects. Options set the pattern (solid, lines, cross), angle, spacing and origin.
/// </summary>
public sealed class HatchCommand(bool gradient = false) : CadCommand
{
    private static readonly PromptOption InternalOption = new("I", "Internal point");
    private static readonly PromptOption SelectOption = new("O", "Objects");
    private static readonly PromptOption PatternOption = new("P", "Pattern");
    private static readonly PromptOption AngleOption = new("A", "Angle");
    private static readonly PromptOption SpacingOption = new("S", "Spacing");
    private static readonly PromptOption OriginOption = new("G", "oriGin");
    private static readonly PromptOption SolidOption = new("S", "Solid");
    private static readonly PromptOption LinesOption = new("L", "Lines");
    private static readonly PromptOption CrossOption = new("C", "Cross");
    private static readonly PromptOption GradientOption = new("GR", "GRadient");
    private static readonly PromptOption LinearOption = new("L", "Linear");
    private static readonly PromptOption CylinderOption = new("C", "Cylinder");
    private static readonly PromptOption RadialOption = new("R", "Radial");

    private readonly List<EntityId> _picked = [];
    private readonly List<(HatchLoop Loop, Loop2 Shape)> _computed = [];
    private CurveArrangement? _arrangement;
    private Step _step = Step.Objects;
    private Step _back = Step.Objects;
    private HatchPattern _pattern = HatchPattern.Solid;

    private enum Step
    {
        Objects,
        Internal,
        Pattern,
        Angle,
        Spacing,
        Origin,
        Shape,
        EndColor,
    }

    public override string Name => gradient ? "GRADIENT" : "HATCH";

    public override Prompt Prompt => _step switch
    {
        Step.Objects => new Prompt($"Select boundary objects, Enter to hatch ({Describe()})", PromptInput.Selection | PromptInput.Enter,
            [InternalOption, PatternOption, AngleOption, SpacingOption, OriginOption]),
        Step.Internal => new Prompt(
            _picked.Count + _computed.Count == 0 ? $"Pick an internal point ({Describe()})" : $"Pick another internal point, Enter to hatch ({_picked.Count + _computed.Count} boundaries)",
            PromptInput.Point | PromptInput.Pick | PromptInput.Enter, [SelectOption, PatternOption, AngleOption, SpacingOption, OriginOption]),
        Step.Pattern => new Prompt($"Pattern <{_pattern.Describe()}>", PromptInput.Enter, [SolidOption, LinesOption, CrossOption, GradientOption]),
        Step.Shape => new Prompt($"Gradient shape <{HatchPattern.DescribeShape(_pattern.Gradient)}>", PromptInput.Enter, [LinearOption, CylinderOption, RadialOption]),
        Step.EndColor => new Prompt($"Second gradient colour (#RRGGBB or R,G,B) <{PropertyEditor.DisplayColor(_pattern.GradientColor)}>", PromptInput.Text | PromptInput.Enter, []),
        Step.Angle => new Prompt($"{(_pattern.Kind == HatchPatternKind.Gradient ? "Gradient" : "Pattern")} angle <{Degrees(_pattern.Angle)}>", PromptInput.Scalar | PromptInput.Enter, [], Scalar: ScalarKind.Angle),
        Step.Spacing => new Prompt($"Line spacing <{Context.Formatter.Format(_pattern.Spacing)}>", PromptInput.Scalar | PromptInput.Enter, []),
        _ => new Prompt("Pattern origin point", PromptInput.Point | PromptInput.Enter, []),
    };

    public override void Start()
    {
        _pattern = Context.Drafting.Hatch ?? new HatchPattern(HatchPatternKind.Lines, Math.PI / 4, DefaultSpacing(Context.Units), 1, Point2.Origin);
        if (gradient && _pattern.Kind != HatchPatternKind.Gradient)
        {
            _pattern = _pattern with { Kind = HatchPatternKind.Gradient, Angle = 0 };
        }
    }

    /// <summary>Default line spacing per drawing unit (about 2.5 mm on paper at common scales).</summary>
    public static double DefaultSpacing(LengthUnit units) => units switch
    {
        LengthUnit.Centimeter => 0.25,
        LengthUnit.Meter => 0.25,
        LengthUnit.Inch => 6,
        LengthUnit.Foot => 0.5,
        _ => 2.5,
    };

    public override void OnOption(string keyword)
    {
        switch (_step)
        {
            case Step.Objects or Step.Internal:
                if (keyword == InternalOption.Keyword && _step == Step.Objects)
                {
                    _step = Step.Internal;
                    return;
                }

                if (keyword == SelectOption.Keyword && _step == Step.Internal)
                {
                    _picked.Clear();
                    _computed.Clear();
                    _step = Step.Objects;
                    return;
                }

                var next = keyword switch
                {
                    "P" => Step.Pattern,
                    "A" => Step.Angle,
                    "S" => Step.Spacing,
                    "G" => Step.Origin,
                    _ => (Step?)null,
                };
                if (next is { } n)
                {
                    _back = _step;
                    _step = n;
                    return;
                }

                break;
            case Step.Pattern:
                var kind = keyword switch
                {
                    "S" => HatchPatternKind.Solid,
                    "L" => HatchPatternKind.Lines,
                    "C" => HatchPatternKind.Cross,
                    _ => (HatchPatternKind?)null,
                };
                if (kind is { } k)
                {
                    SetPattern(_pattern with { Kind = k });
                    return;
                }

                if (keyword == GradientOption.Keyword)
                {
                    _pattern = _pattern with { Kind = HatchPatternKind.Gradient };
                    _step = Step.Shape;
                    return;
                }

                break;
            case Step.Shape:
                var shape = keyword switch
                {
                    "L" => GradientShape.Linear,
                    "C" => GradientShape.Cylinder,
                    "R" => GradientShape.Radial,
                    _ => (GradientShape?)null,
                };
                if (shape is { } sh)
                {
                    _pattern = _pattern with { Gradient = sh };
                    _step = Step.EndColor;
                    return;
                }

                break;
        }

        base.OnOption(keyword);
    }

    public override void OnScalar(double value)
    {
        switch (_step)
        {
            case Step.Angle:
                SetPattern(_pattern with { Angle = Angles.Normalize(value) });
                return;
            case Step.Spacing:
                if (!(value > 0) || !double.IsFinite(value))
                {
                    Context.Error("The spacing must be greater than zero.");
                    return;
                }

                SetPattern(_pattern with { Spacing = value });
                return;
            default:
                base.OnScalar(value);
                return;
        }
    }

    public override void OnPoint(Point2 point)
    {
        switch (_step)
        {
            case Step.Origin:
                SetPattern(_pattern with { Origin = point });
                return;
            case Step.Internal:
                PickInternal(point);
                return;
            default:
                base.OnPoint(point);
                return;
        }
    }

    public override void OnEnter()
    {
        switch (_step)
        {
            case Step.Objects:
                CommitSelection();
                return;
            case Step.Internal:
                if (_picked.Count + _computed.Count == 0)
                {
                    Context.Info("Nothing hatched.");
                    Finish();
                    return;
                }

                Commit(_picked);
                return;
            case Step.Shape:
                _step = Step.EndColor; // keep the shape
                return;
            case Step.EndColor:
                SetPattern(_pattern); // keep the colour
                return;
            default:
                _step = _back; // keep the current value
                return;
        }
    }

    public override void OnText(string text)
    {
        if (_step != Step.EndColor)
        {
            base.OnText(text);
            return;
        }

        if (!PropertyEditor.TryParseColor(text, out var color) || color.Kind != CadColorKind.Rgb)
        {
            Context.Error("Enter a colour as #RRGGBB or R,G,B (for example 255,255,255).");
            return;
        }

        SetPattern(_pattern with { GradientColor = color });
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_step != Step.Internal)
        {
            return;
        }

        foreach (var id in _picked)
        {
            if (Context.State.Entities.TryGetValue(id, out var e))
            {
                preview.Entities.Add(e);
            }
        }

        foreach (var (loop, _) in _computed)
        {
            preview.Entities.Add(loop.Ellipse is { } el
                ? new EllipseEntity(EntityId.New(), Context.State.CurrentLayerId, el.Center, el.MajorAxis, el.Ratio, 0, Angles.TwoPi)
                : new PolylineEntity(EntityId.New(), Context.State.CurrentLayerId, loop.Vertices, isClosed: true));
        }
    }

    private void SetPattern(HatchPattern pattern)
    {
        _pattern = pattern;
        Context.Drafting.Hatch = pattern;
        _step = _back;
    }

    private string Describe() => _pattern.Kind == HatchPatternKind.Solid
        ? "Solid"
        : _pattern.Kind == HatchPatternKind.Gradient
        ? $"{_pattern.Describe()} {Degrees(_pattern.Angle)}° to {PropertyEditor.DisplayColor(_pattern.GradientColor)}"
        : $"{_pattern.Describe()} {Degrees(_pattern.Angle)}°, spacing {Context.Formatter.Format(_pattern.EffectiveSpacing)}";

    private static string Degrees(double radians) =>
        Angles.RadiansToDegrees(radians).ToString("0.##", CultureInfo.InvariantCulture);

    private void CommitSelection()
    {
        var state = Context.State;
        var ids = Context.Selection.Items
            .Where(id => state.Entities.TryGetValue(id, out var e) && SelectionSet.IsSelectable(state, e))
            .ToList();
        if (ids.Count == 0)
        {
            Context.Info("Nothing selected. Nothing hatched.");
            Finish();
            return;
        }

        foreach (var id in ids)
        {
            if (HatchGeometry.LoopFrom(state.Entities[id], out var error) is null)
            {
                Context.Error(error + " Nothing hatched.");
                Finish();
                return;
            }
        }

        Commit(ids);
    }

    /// <summary>
    /// The area around the point among all displayed objects (D-049). When it is exactly the inside of one closed object
    /// (less the closed objects inside it), the hatch keeps following those objects; otherwise it takes the area's
    /// outline and does not follow later edits.
    /// </summary>
    private void PickInternal(Point2 point)
    {
        string? arrangeError = null;
        _arrangement ??= BoundarySet.Arrange(Context.State, Context.Tolerance, out arrangeError);
        if (_arrangement is null)
        {
            Context.Error(arrangeError ?? "The boundary search failed.");
            return;
        }

        if (_arrangement.FaceAt(point) is not { } face)
        {
            Context.Error("No closed boundary around that point.");
            return;
        }

        var found = FindRegion(Context.State, point, Context.Tolerance, _picked);
        if (found.Error is null && SameArea(found.Ids, face))
        {
            var added = found.Ids.Where(id => !_picked.Contains(id)).ToList();
            _picked.AddRange(added);
            Context.Info(added.Count == 1 ? "1 boundary found." : $"{added.Count} boundaries found ({added.Count - 1} island{(added.Count == 2 ? string.Empty : "s")}).");
            return;
        }

        if (found.Error == AlreadyPicked || _computed.Any(c => Math.Abs(c.Shape.Area - face.Outer.Area) <= Context.Tolerance.Linear * face.Outer.Perimeter && c.Shape.Bounds == face.Outer.Bounds))
        {
            Context.Error(AlreadyPicked);
            return;
        }

        var loops = new List<(HatchLoop, Loop2)>();
        foreach (var l in face.Loops)
        {
            if (l.Pieces is [{ Kind: CurveKind.Ellipse, IsClosed: true } whole])
            {
                loops.Add((HatchLoop.FromCurve(Ellipse2.Full(whole.Ellipse.Center, whole.Ellipse.MajorAxis, whole.Ellipse.Ratio)), l));
                continue;
            }

            if (CurveOps.PolylineVertices(l) is not { } vertices)
            {
                Context.Error("That area is bounded by part of an ellipse, which a hatch boundary cannot follow yet. Outline it with BOUNDARY as a region, or pick another area.");
                return;
            }

            loops.Add((new HatchLoop([.. vertices.Select(v => new PolylineVertex(v.Position, v.Bulge))]), l));
        }

        _computed.AddRange(loops);
        Context.Info(loops.Count == 1 ? "1 boundary found." : $"{loops.Count} boundaries found ({loops.Count - 1} island{(loops.Count == 2 ? string.Empty : "s")}).");
    }

    private const string AlreadyPicked = "That area is already part of this hatch.";

    /// <summary>True when the closed objects found enclose the same area as the face (nothing else crosses them).</summary>
    private bool SameArea(IReadOnlyList<EntityId> ids, ArrangementFace face)
    {
        var state = Context.State;
        var loops = ids.Select(id => HatchGeometry.LoopFrom(state.Entities[id], out _))
            .Select(l => l is null ? null : Loop2.TryCreate(l.Pieces(), Context.Tolerance.Linear, out _))
            .ToList();
        if (loops.Any(l => l is null))
        {
            return false;
        }

        // Islands directly inside the outer boundary (not inside another island) bound the face.
        var islands = loops.Skip(1).ToList();
        var direct = islands.Where(i => !islands.Any(o => !ReferenceEquals(o, i) && o!.Contains(i!.Pieces[0].Start))).ToList();
        var area = loops[0]!.Area - direct.Sum(i => i!.Area);
        var slack = Context.Tolerance.Linear * (face.Outer.Perimeter + face.Holes.Sum(h => h.Perimeter)) * 4;
        return Math.Abs(area - face.Area) <= slack && direct.Count == face.Holes.Count;
    }

    /// <summary>
    /// The boundary around <paramref name="point"/>: the smallest closed object containing it, plus every closed object
    /// lying inside that one (islands). Objects in <paramref name="exclude"/> are already used and are skipped as outer
    /// boundaries.
    /// </summary>
    public static (IReadOnlyList<EntityId> Ids, string? Error) FindRegion(DrawingState state, Point2 point, Tolerance tolerance, IReadOnlyCollection<EntityId>? exclude = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var candidates = new List<(Entity Entity, Loop2 Loop)>();
        foreach (var e in state.Entities.Values)
        {
            if (!SelectionSet.IsSelectable(state, e) || e is HatchEntity || HatchGeometry.LoopFrom(e, out _) is not { } hl)
            {
                continue;
            }

            if (Loop2.TryCreate(hl.Pieces(), tolerance.Linear, out _) is { } loop && loop.FindSelfIntersection(tolerance.Linear) is null)
            {
                candidates.Add((e, loop));
            }
        }

        (Entity Entity, Loop2 Loop)? outer = null;
        foreach (var c in candidates)
        {
            if (c.Loop.Bounds.Contains(point) && HatchGeometry.Crossings(c.Loop, point) % 2 == 1 && (outer is null || c.Loop.Area < outer.Value.Loop.Area))
            {
                outer = c;
            }
        }

        if (outer is not { } o)
        {
            return ([], "No closed boundary around that point. Boundaries must be circles, ellipses or closed polylines.");
        }

        if (exclude is not null && exclude.Contains(o.Entity.Id))
        {
            return ([], AlreadyPicked);
        }

        var ids = new List<EntityId> { o.Entity.Id };
        foreach (var c in candidates)
        {
            if (ReferenceEquals(c.Entity, o.Entity) || !o.Loop.Bounds.Contains(c.Loop.Bounds))
            {
                continue;
            }

            var probe = c.Loop.Pieces[0].Start;
            if (HatchGeometry.Crossings(o.Loop, probe) % 2 == 1 && c.Loop.Area < o.Loop.Area)
            {
                ids.Add(c.Entity.Id);
            }
        }

        return (ids, null);
    }

    private void Commit(IReadOnlyList<EntityId> ids)
    {
        var state = Context.State;
        var loops = ids.Select(id => HatchGeometry.LoopFrom(state.Entities[id], out _)!).Concat(_computed.Select(c => c.Loop)).ToImmutableArray();

        // Outlines found among crossing objects are not single objects the hatch could follow.
        var hatch = new HatchEntity(EntityId.New(), state.CurrentLayerId, loops, _pattern) { Boundaries = _computed.Count == 0 ? [.. ids] : [] };
        if (hatch.Validate(Context.Tolerance) is { } error)
        {
            Context.Error(error + " Nothing hatched.");
            Finish();
            return;
        }

        if (Context.TryCommit("Hatch", tx => tx.Add(hatch)))
        {
            Context.Selection.Clear();
            Context.Info($"Hatch created: {_pattern.Describe()}, area {Context.Formatter.FormatArea(hatch.Area)}.");
        }

        Finish();
    }
}
