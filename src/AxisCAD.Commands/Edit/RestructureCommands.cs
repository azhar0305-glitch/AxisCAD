using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// STRETCH: two corners of a crossing window, then base point and second point. Ends and vertices inside
/// the window move; objects wholly inside move (see <see cref="RestructureGeometry.Stretch"/>). One transaction.
/// </summary>
public sealed class StretchCommand : CadCommand
{
    private Point2? _corner1;
    private Bounds2? _window;
    private IReadOnlyList<Entity> _targets = [];
    private Point2? _base;

    public override string Name => "STRETCH";

    public override Prompt Prompt =>
        _corner1 is not { } c1 ? new Prompt("Specify first corner of crossing window", PromptInput.Point | PromptInput.Pick, [])
        : _window is null ? new Prompt("Specify opposite corner", PromptInput.Point | PromptInput.Pick, [], c1)
        : _base is not { } b ? new Prompt("Specify base point", PromptInput.Point, [])
        : new Prompt("Specify second point", PromptInput.Point, [], b);

    public override void OnPoint(Point2 point)
    {
        if (_corner1 is not { } c1)
        {
            _corner1 = point;
            return;
        }

        if (_window is null)
        {
            var w = Bounds2.FromPoints(c1, point);
            if (w.Width <= Context.Tolerance.Linear || w.Height <= Context.Tolerance.Linear)
            {
                Context.Error("The window has no area.");
                return;
            }

            var state = Context.State;
            _targets = SpatialIndex.For(state).Query(w).Where(e => SelectionSet.IsSelectable(state, e) && e.Crosses(w, Context.Tolerance)).ToList();
            if (_targets.Count == 0)
            {
                Context.Info("No objects cross the window.");
                Finish();
                return;
            }

            _window = w;
            Context.Info($"{_targets.Count} object(s) found.");
            return;
        }

        if (_base is not { } b)
        {
            _base = point;
            return;
        }

        var stretched = Stretched(point - b);
        if (stretched.Count == 0)
        {
            Context.Info("Nothing to stretch: no ends or vertices lie in the window.");
            Finish();
            return;
        }

        if (Context.TryCommit(stretched.Count == 1 ? "Stretch" : $"Stretch {stretched.Count} objects", tx => stretched.ForEach(tx.Replace)))
        {
            Context.Info($"{stretched.Count} object(s) stretched.");
            Finish();
        }
    }

    public override void OnEnter()
    {
        Context.Info("Nothing changed.");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_corner1 is { } c1 && _window is null)
        {
            var w = Bounds2.FromPoints(c1, cursor);
            var c = w.Corners().ToArray();
            for (var i = 0; i < c.Length; i++)
            {
                preview.Guides.Add((c[i], c[(i + 1) % c.Length]));
            }
        }

        if (_base is { } b)
        {
            preview.Entities.AddRange(Stretched(cursor - b).Where(e => e.Validate(Context.Tolerance) is null));
            preview.Guides.Add((b, cursor));
        }
    }

    private List<Entity> Stretched(Vector2 d) =>
        _targets.Select(e => RestructureGeometry.Stretch(e, _window!.Value, d)).OfType<Entity>().ToList();
}

/// <summary>JOIN: select objects, Enter; joins those that meet end to end into one line or polyline.</summary>
public sealed class JoinCommand : SelectionEditCommand
{
    public override string Name => "JOIN";

    protected override Prompt StepPrompt => new("Joining", PromptInput.None, []);

    protected override void OnSelected()
    {
        var result = RestructureGeometry.Join(Sources, Context.Tolerance, out var error);
        if (result is null)
        {
            Context.Error(error!);
            Finish();
            return;
        }

        if (Context.TryCommit("Join", tx =>
            {
                tx.Replace(result.Joined);
                foreach (var id in result.Absorbed)
                {
                    tx.Remove(id);
                }
            }))
        {
            Context.Selection.Clear();
            var skipped = result.Skipped > 0 ? $" {result.Skipped} object(s) could not be joined." : string.Empty;
            Context.Info($"{result.Absorbed.Count + 1} objects joined into one {result.Joined.TypeName.ToLowerInvariant()}.{skipped}");
        }

        Finish();
    }
}

/// <summary>
/// EXPLODE: select polylines, block references or leaders, Enter. A polyline becomes separate lines and arcs; a block reference
/// becomes its contents (one level). Other types are skipped and counted.
/// </summary>
public sealed class ExplodeCommand : SelectionEditCommand
{
    public override string Name => "EXPLODE";

    protected override Prompt StepPrompt => new("Exploding", PromptInput.None, []);

    protected override void OnSelected()
    {
        var parts = Sources.Select(e => (Source: e, Parts: RestructureGeometry.Explode(e))).Where(x => x.Parts is not null).ToList();
        var skipped = Sources.Count - parts.Count;
        if (parts.Count == 0)
        {
            Context.Error("Nothing selected can be exploded (polylines, regions, splines, tables, block references and leaders only).");
            Finish();
            return;
        }

        if (Context.TryCommit("Explode", tx =>
            {
                foreach (var (source, pieces) in parts)
                {
                    tx.Remove(source.Id);
                    foreach (var p in pieces!)
                    {
                        tx.Add(p);
                    }
                }
            }))
        {
            Context.Selection.Clear();
            Context.Info($"{parts.Count} object(s) exploded." + (skipped > 0 ? $" {skipped} could not be exploded." : string.Empty));
        }

        Finish();
    }
}

/// <summary>
/// BREAK: pick the object (the pick is the first break point, or choose First to give it separately), then
/// the second point. Typing @ as the second point breaks at the first point without a gap.
/// </summary>
public sealed class BreakCommand : CadCommand
{
    private static readonly PromptOption FirstOption = new("F", "First");
    private Entity? _target;
    private Point2? _first;
    private bool _askFirst;

    public override string Name => "BREAK";

    public override Prompt Prompt =>
        _target is null ? new Prompt("Select object", PromptInput.Point | PromptInput.Pick, [])
        : _askFirst ? new Prompt("Specify first break point", PromptInput.Point, [])
        : new Prompt("Specify second break point (@ for the same point)", PromptInput.Point | PromptInput.Text, [FirstOption], _first);

    public override void OnPoint(Point2 point)
    {
        if (_target is null)
        {
            var e = Context.PickEntity(point);
            if (e is null || !Context.IsEditable(e))
            {
                Context.Error(e is null ? "No object there." : "That object is on a locked layer.");
                return;
            }

            if (CurvePath.From(e) is null)
            {
                Context.Error($"A {e.TypeName.ToLowerInvariant()} cannot be broken.");
                return;
            }

            _target = e;
            _first = point;
            return;
        }

        if (_askFirst)
        {
            _first = point;
            _askFirst = false;
            return;
        }

        Apply(point);
    }

    public override void OnText(string text)
    {
        if (_target is not null && !_askFirst && text.Trim() == "@")
        {
            Apply(_first!.Value);
            return;
        }

        Context.Error("Specify a point, or @ to break at the first point.");
    }

    public override void OnOption(string keyword)
    {
        if (_target is not null && keyword == FirstOption.Keyword)
        {
            _askFirst = true;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnEnter()
    {
        Context.Info("Nothing changed.");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_target is not null && !_askFirst && RestructureGeometry.Break(_target, _first!.Value, cursor, Context.Tolerance, out _) is { } parts)
        {
            preview.Entities.AddRange(parts);
        }
    }

    private void Apply(Point2 second)
    {
        var parts = RestructureGeometry.Break(_target!, _first!.Value, second, Context.Tolerance, out var error);
        if (parts is null)
        {
            Context.Error(error!);
            return;
        }

        if (Context.TryCommit("Break", tx =>
            {
                tx.Replace(parts[0]);
                foreach (var extra in parts.Skip(1))
                {
                    tx.Add(extra);
                }
            }))
        {
            Context.Selection.Reconcile(Context.State);
            Finish();
        }
    }
}

/// <summary>
/// ARRAY: select; Rectangular (rows, columns, row and column spacing; negative spacing goes down/left) or
/// Polar (centre, item count including the original, fill angle; items are rotated). Copies are added in one
/// transaction; the originals stay.
/// </summary>
public sealed class ArrayCommand : SelectionEditCommand
{
    public const int MaxItems = 10_000;
    private const int MaxPreviewCopies = 200;
    private static readonly PromptOption Rectangular = new("R", "Rectangular");
    private static readonly PromptOption Polar = new("P", "Polar");

    private bool? _polar;
    private int? _rows;
    private int? _columns;
    private double? _rowSpacing;
    private Point2? _center;
    private int? _items;

    public override string Name => "ARRAY";

    protected override Prompt StepPrompt
    {
        get
        {
            if (_polar is null)
            {
                return new Prompt("Array type <Rectangular>", PromptInput.Enter, [Rectangular, Polar]);
            }

            if (_polar == false)
            {
                return _rows is null ? Number("Number of rows <1>")
                    : _columns is null ? Number("Number of columns <1>")
                    : _rows > 1 && _rowSpacing is null ? new Prompt("Distance between rows (negative = downward)", PromptInput.Scalar, [])
                    : new Prompt("Distance between columns (negative = leftward)", PromptInput.Scalar, []);
            }

            return _center is null ? new Prompt("Specify centre point of array", PromptInput.Point, [])
                : _items is null ? Number("Number of items, including the original")
                : new Prompt("Angle to fill (+ counterclockwise, - clockwise) <360>", PromptInput.Scalar | PromptInput.Enter, [], null, ScalarKind.Number);
        }
    }

    private static Prompt Number(string message) =>
        new(message, PromptInput.Scalar | (message.EndsWith("<1>", StringComparison.Ordinal) ? PromptInput.Enter : 0), [], null, ScalarKind.Number);

    public override void OnOption(string keyword)
    {
        if (HasSources && _polar is null && (keyword == Rectangular.Keyword || keyword == Polar.Keyword))
        {
            _polar = keyword == Polar.Keyword;
            return;
        }

        base.OnOption(keyword);
    }

    protected override void OnStepEnter()
    {
        if (_polar is null)
        {
            _polar = false;
        }
        else if (_polar == false && _rows is null)
        {
            _rows = 1;
        }
        else if (_polar == false && _columns is null)
        {
            SetColumns(1);
        }
        else if (_polar == true && _items is not null)
        {
            Polar360(360);
        }
        else
        {
            base.OnStepEnter();
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_polar == true && _center is null)
        {
            _center = point;
            return;
        }

        base.OnPoint(point);
    }

    public override void OnScalar(double value)
    {
        if (_polar == false)
        {
            if (_rows is null)
            {
                if (Count(value) is { } r)
                {
                    _rows = r;
                }

                return;
            }

            if (_columns is null)
            {
                if (Count(value) is { } c)
                {
                    SetColumns(c);
                }

                return;
            }

            if (Math.Abs(value) <= Context.Tolerance.Linear || !double.IsFinite(value))
            {
                Context.Error("The spacing must not be zero.");
                return;
            }

            if (_rows > 1 && _rowSpacing is null)
            {
                _rowSpacing = value;
                if (_columns == 1)
                {
                    ApplyRectangular(0);
                }

                return;
            }

            ApplyRectangular(value);
            return;
        }

        if (_polar == true && _center is not null)
        {
            if (_items is null)
            {
                if (Count(value) is { } n)
                {
                    if (n < 2)
                    {
                        Context.Error("A polar array needs at least 2 items.");
                        return;
                    }

                    _items = n;
                }

                return;
            }

            Polar360(value);
            return;
        }

        base.OnScalar(value);
    }

    private void SetColumns(int columns)
    {
        _columns = columns;
        if (_rows == 1 && columns == 1)
        {
            Context.Error("One row and one column make no copies.");
            _columns = null;
            return;
        }

        if ((long)_rows!.Value * columns > MaxItems)
        {
            Context.Error($"An array is limited to {MaxItems:N0} items.");
            _columns = null;
            return;
        }

        if (_rows == 1)
        {
            _rowSpacing = 0; // not asked
        }
    }

    private int? Count(double value)
    {
        if (value != Math.Floor(value) || value < 1 || value > MaxItems)
        {
            Context.Error($"Enter a whole number from 1 to {MaxItems:N0}.");
            return null;
        }

        return (int)value;
    }

    private IReadOnlyList<Transform2> RectangularTransforms(double columnSpacing)
    {
        var list = new List<Transform2>();
        for (var r = 0; r < _rows; r++)
        {
            for (var c = 0; c < _columns; c++)
            {
                if (r != 0 || c != 0)
                {
                    list.Add(Transform2.Translation(new Vector2(c * columnSpacing, r * (_rowSpacing ?? 0))));
                }
            }
        }

        return list;
    }

    private IReadOnlyList<Transform2> PolarTransforms(double fillDegrees)
    {
        var n = _items!.Value;
        var full = Math.Abs(Math.Abs(fillDegrees) - 360) < 1e-9;
        var step = Angles.DegreesToRadians(fillDegrees) / (full ? n : n - 1);
        return Enumerable.Range(1, n - 1).Select(i => Transform2.Rotation(step * i, _center!.Value)).ToList();
    }

    private void ApplyRectangular(double columnSpacing)
    {
        if (CommitTransforms("Array", RectangularTransforms(columnSpacing), copy: true))
        {
            Finish();
        }
    }

    private void Polar360(double fillDegrees)
    {
        if (!(Math.Abs(fillDegrees) > 1e-9) || Math.Abs(fillDegrees) > 360 || !double.IsFinite(fillDegrees))
        {
            Context.Error("The fill angle must be non-zero and at most 360 degrees.");
            return;
        }

        if (CommitTransforms("Array", PolarTransforms(fillDegrees), copy: true))
        {
            Finish();
        }
    }

    protected override void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
        // Preview the column spacing by cursor distance along X from the first source's bounds centre.
        if (_polar == false && _columns is not null && (_rows == 1 || _rowSpacing is not null))
        {
            var origin = Sources[0].Bounds.Center;
            var spacing = cursor.X - origin.X;
            if (Math.Abs(spacing) > Context.Tolerance.Linear)
            {
                foreach (var t in RectangularTransforms(spacing).Take(MaxPreviewCopies))
                {
                    AddTransformedPreview(preview, t);
                }
            }
        }
        else if (_polar == true && _items is not null)
        {
            foreach (var t in PolarTransforms(360).Take(MaxPreviewCopies))
            {
                AddTransformedPreview(preview, t);
            }
        }
    }

    public override string? DescribeCursor(Point2 cursor) =>
        _polar == false && _columns is not null && (_rows == 1 || _rowSpacing is not null)
            ? "Column spacing " + Context.Formatter.Format(cursor.X - Sources[0].Bounds.Center.X)
            : _polar == true && _items is { } n ? "Items " + n.ToString(CultureInfo.InvariantCulture) : null;
}
