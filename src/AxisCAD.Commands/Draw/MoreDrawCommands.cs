using System.Collections.Immutable;
using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>
/// SPLINE: points the curve passes through (Fit, default) or control vertices (CV); Close joins it smoothly back
/// to the start; Undo removes the last point; Enter finishes. One transaction (D-046).
/// </summary>
public sealed class SplineCommand : CadCommand
{
    private static readonly PromptOption MethodOption = new("M", "Method");
    private static readonly PromptOption CloseOption = new("C", "Close");
    private static readonly PromptOption UndoOption = new("U", "Undo");
    private static readonly PromptOption[] MethodOptions = [new("F", "Fit"), new("CV", "CV")];
    private readonly List<Point2> _points = [];
    private bool _cv;
    private bool _askMethod;

    public override string Name => "SPLINE";

    public override Prompt Prompt =>
        _askMethod ? new Prompt($"Spline method <{(_cv ? "CV" : "Fit")}>", PromptInput.Enter, MethodOptions)
        : _points.Count == 0 ? new Prompt(_cv ? "Specify first control vertex or [Method]" : "Specify first point or [Method]", PromptInput.Point, [MethodOption])
        : new Prompt(_cv ? "Enter next control vertex" : "Enter next point", PromptInput.Point | PromptInput.Enter,
            _points.Count >= 3 ? [CloseOption, UndoOption] : [UndoOption], _points[^1]);

    public override void OnPoint(Point2 point)
    {
        if (_points.Count > 0 && _points[^1].DistanceTo(point) <= Context.Tolerance.Linear)
        {
            Context.Error("That point repeats the previous one.");
            return;
        }

        _points.Add(point);
    }

    public override void OnOption(string keyword)
    {
        if (_askMethod)
        {
            _cv = keyword == "CV";
            _askMethod = false;
            return;
        }

        switch (keyword)
        {
            case "M" when _points.Count == 0:
                _askMethod = true;
                return;
            case "U" when _points.Count > 0:
                _points.RemoveAt(_points.Count - 1);
                Context.LastPoint = _points.Count > 0 ? _points[^1] : null;
                return;
            case "C" when _points.Count >= 3:
                Commit(closed: true);
                return;
            default:
                base.OnOption(keyword);
                return;
        }
    }

    public override void OnEnter()
    {
        if (_askMethod)
        {
            _askMethod = false;
            return;
        }

        if (_points.Count < 2)
        {
            Context.Info("Nothing created.");
            Finish();
            return;
        }

        Commit(closed: false);
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_points.Count > 0 && Build([.. _points, cursor], closed: false) is { } s && s.Validate(Context.Tolerance) is null)
        {
            preview.Entities.Add(s);
        }
    }

    private SplineEntity? Build(IReadOnlyList<Point2> points, bool closed) => _cv
        ? SplineFit.FromControlVertices(EntityId.New(), Context.State.CurrentLayerId, points, closed)
        : SplineFit.ThroughPoints(EntityId.New(), Context.State.CurrentLayerId, points, closed);

    private void Commit(bool closed)
    {
        var s = Build(_points, closed);
        var error = s is null ? "A spline needs at least two points (three to close)." : s.Validate(Context.Tolerance);
        if (s is null || error is not null)
        {
            Context.Error(error!);
            return;
        }

        if (Context.TryCommit("Spline", tx => tx.Add(s)))
        {
            Finish();
        }
    }
}

/// <summary>
/// DONUT: inside and outside diameters, then centres until Enter. Each donut is a solid-filled ring (a solid hatch
/// with two circular loops; a filled disc when the inside diameter is 0) and its own undo step.
/// </summary>
public sealed class DonutCommand : CadCommand
{
    private enum Step
    {
        Inside,
        Outside,
        Centres,
    }

    private Step _step;
    private double _inside = double.NaN;
    private double _outside = double.NaN;
    private int _count;

    public override string Name => "DONUT";

    private double DefaultInside => Context.Units == LengthUnit.Millimeter ? 5 : 0.5;

    private double DefaultOutside => Context.Units == LengthUnit.Millimeter ? 10 : 1;

    public override Prompt Prompt => _step switch
    {
        Step.Inside => new Prompt($"Specify inside diameter of donut <{Context.Formatter.Format(Inside)}>", PromptInput.Scalar | PromptInput.Enter, []),
        Step.Outside => new Prompt($"Specify outside diameter of donut <{Context.Formatter.Format(Outside)}>", PromptInput.Scalar | PromptInput.Enter, []),
        _ => new Prompt("Specify center of donut or <exit>", PromptInput.Point | PromptInput.Enter, []),
    };

    private double Inside => double.IsNaN(_inside) ? DefaultInside : _inside;

    private double Outside => double.IsNaN(_outside) ? Math.Max(DefaultOutside, Inside * 2) : _outside;

    public override void OnScalar(double value)
    {
        switch (_step)
        {
            case Step.Inside when value >= 0:
                _inside = value;
                _step = Step.Outside;
                return;
            case Step.Outside when value > Inside + Context.Tolerance.Linear:
                _outside = value;
                _step = Step.Centres;
                return;
            case Step.Inside:
                Context.Error("The inside diameter cannot be negative.");
                return;
            case Step.Outside:
                Context.Error("The outside diameter must be larger than the inside diameter.");
                return;
            default:
                base.OnScalar(value);
                return;
        }
    }

    public override void OnEnter()
    {
        switch (_step)
        {
            case Step.Inside:
                _step = Step.Outside;
                return;
            case Step.Outside:
                if (!(Outside > Inside + Context.Tolerance.Linear))
                {
                    Context.Error("The outside diameter must be larger than the inside diameter.");
                    return;
                }

                _step = Step.Centres;
                return;
            default:
                Context.Info(_count == 0 ? "Nothing created." : $"{_count} donut{(_count == 1 ? string.Empty : "s")} created.");
                Finish();
                return;
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_step != Step.Centres)
        {
            base.OnPoint(point);
            return;
        }

        var donut = Create(EntityId.New(), Context.State.CurrentLayerId, point, Inside, Outside);
        if (donut.Validate(Context.Tolerance) is { } error)
        {
            Context.Error(error);
            return;
        }

        if (Context.TryCommit("Donut", tx => tx.Add(donut)))
        {
            _count++;
        }
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_step == Step.Centres)
        {
            preview.Entities.Add(Create(EntityId.New(), Context.State.CurrentLayerId, cursor, Inside, Outside));
        }
    }

    /// <summary>A solid ring (or disc when <paramref name="inside"/> is 0) as a solid hatch with circular loops.</summary>
    public static HatchEntity Create(EntityId id, LayerId layer, Point2 centre, double inside, double outside)
    {
        static HatchLoop Circle(Point2 c, double r) =>
            new([new PolylineVertex(c + new Vector2(r, 0), 1), new PolylineVertex(c - new Vector2(r, 0), 1)]);

        ImmutableArray<HatchLoop> loops = inside > 0 ? [Circle(centre, outside / 2), Circle(centre, inside / 2)] : [Circle(centre, outside / 2)];
        return new HatchEntity(id, layer, loops, HatchPattern.Solid);
    }
}

/// <summary>
/// REVCLOUD: a revision cloud — a closed polyline of outward arcs — around a rectangle (default), a polygon, or an
/// existing closed object (which it replaces). Arc length sets the chord of each arc (default: from the size).
/// One transaction.
/// </summary>
public sealed class RevisionCloudCommand : CadCommand
{
    public const int MaxArcs = 5_000;

    /// <summary>Sweep of each cloud arc.</summary>
    public const double ArcSweep = 2 * Math.PI / 3;

    private static readonly PromptOption[] StartOptions = [new("A", "Arc length"), new("O", "Object"), new("R", "Rectangular"), new("P", "Polygonal")];
    private readonly List<Point2> _points = [];
    private double? _chord;
    private bool _polygonal;
    private bool _askChord;
    private bool _askObject;

    public override string Name => "REVCLOUD";

    public override Prompt Prompt
    {
        get
        {
            if (_askChord)
            {
                return new Prompt("Specify arc chord length (Enter: automatic)", PromptInput.Scalar | PromptInput.Enter, []);
            }

            if (_askObject)
            {
                return new Prompt("Select a closed polyline, circle, ellipse or spline", PromptInput.Point | PromptInput.Pick, []);
            }

            if (_points.Count == 0)
            {
                return new Prompt(_polygonal ? "Specify start point or [Arc length/Object/Rectangular/Polygonal]" : "Specify first corner point or [Arc length/Object/Rectangular/Polygonal]",
                    PromptInput.Point, StartOptions);
            }

            return _polygonal
                ? new Prompt("Specify next point (Enter closes the cloud)", PromptInput.Point | PromptInput.Enter, [], _points[^1])
                : new Prompt("Specify opposite corner", PromptInput.Point, [], _points[0]);
        }
    }

    public override void OnOption(string keyword)
    {
        if (_points.Count > 0 || _askChord || _askObject)
        {
            base.OnOption(keyword);
            return;
        }

        switch (keyword)
        {
            case "A":
                _askChord = true;
                return;
            case "O":
                _askObject = true;
                return;
            case "P":
                _polygonal = true;
                return;
            default:
                _polygonal = false;
                return;
        }
    }

    public override void OnScalar(double value)
    {
        if (!_askChord)
        {
            base.OnScalar(value);
            return;
        }

        if (!(value > Context.Tolerance.Linear))
        {
            Context.Error("The arc length must be greater than zero.");
            return;
        }

        _chord = value;
        _askChord = false;
    }

    public override void OnEnter()
    {
        if (_askChord)
        {
            _chord = null;
            _askChord = false;
            return;
        }

        if (_polygonal && _points.Count >= 3)
        {
            Commit(_points, replace: null);
            return;
        }

        if (_points.Count > 0 && _polygonal)
        {
            Context.Error("A polygonal cloud needs at least three points.");
            return;
        }

        Context.Info("Nothing created.");
        Finish();
    }

    public override void OnPoint(Point2 point)
    {
        if (_askObject)
        {
            var e = Context.PickEntity(point);
            if (e is null || OutlineOf(e) is not { } outline)
            {
                Context.Error(e is null ? "No object there." : "Select a closed polyline, circle, ellipse or spline.");
                return;
            }

            Commit(outline, replace: e);
            return;
        }

        if (_points.Count > 0 && _points[^1].DistanceTo(point) <= Context.Tolerance.Linear)
        {
            Context.Error("That point repeats the previous one.");
            return;
        }

        _points.Add(point);
        if (!_polygonal && _points.Count == 2)
        {
            var (a, b) = (_points[0], _points[1]);
            Commit([a, new Point2(b.X, a.Y), b, new Point2(a.X, b.Y)], replace: null);
            _points.RemoveAt(1);
        }
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_points.Count == 0)
        {
            return;
        }

        IReadOnlyList<Point2> outline = _polygonal
            ? [.. _points, cursor]
            : [_points[0], new Point2(cursor.X, _points[0].Y), cursor, new Point2(_points[0].X, cursor.Y)];
        if (Cloud(EntityId.New(), Context.State.CurrentLayerId, outline, _chord, Context.Tolerance) is { } cloud)
        {
            preview.Entities.Add(cloud);
        }
    }

    private void Commit(IReadOnlyList<Point2> outline, Entity? replace)
    {
        var cloud = Cloud(replace?.Id ?? EntityId.New(), replace?.LayerId ?? Context.State.CurrentLayerId, outline, _chord, Context.Tolerance);
        var error = cloud is null ? "The outline is too small for a cloud, or would need too many arcs." : cloud.Validate(Context.Tolerance);
        if (cloud is null || error is not null)
        {
            Context.Error(error!);
            return;
        }

        if (replace is not null)
        {
            cloud = cloud with { Color = replace.Color };
        }

        if (Context.TryCommit("Revision cloud", tx =>
            {
                if (replace is null)
                {
                    tx.Add(cloud);
                }
                else
                {
                    tx.Replace(cloud);
                }
            }))
        {
            Context.Info($"Revision cloud: {cloud.Vertices.Length} arcs.");
            Finish();
        }
    }

    /// <summary>The corners (or a fine approximation) of a closed object, or null.</summary>
    public static IReadOnlyList<Point2>? OutlineOf(Entity e)
    {
        const int Steps = 72;
        switch (e)
        {
            case CircleEntity c:
                return [.. Enumerable.Range(0, Steps).Select(i => c.Center + (new Vector2(Math.Cos(Angles.TwoPi * i / Steps), Math.Sin(Angles.TwoPi * i / Steps)) * c.Radius))];
            case EllipseEntity { IsFull: true } el:
                return [.. Enumerable.Range(0, Steps).Select(i => el.Ellipse.PointAtParam(Angles.TwoPi * i / Steps))];
            case PolylineEntity { IsClosed: true } pl:
                {
                    var pts = new List<Point2>();
                    foreach (var c in pl.Curves())
                    {
                        if (c.Kind == CurveKind.Arc)
                        {
                            var n = Math.Max(2, (int)Math.Ceiling(Math.Abs(c.Arc.Sweep) / (Math.PI / 18)));
                            pts.AddRange(Enumerable.Range(0, n).Select(i => c.Arc.PointAt(c.Arc.StartAngle + (c.Arc.Sweep * i / n))));
                        }
                        else
                        {
                            pts.Add(c.Start);
                        }
                    }

                    return pts;
                }

            case SplineEntity { IsClosed: true } s:
                return [.. s.Points.Take(s.Points.Count - 1)];
            default:
                return null;
        }
    }

    /// <summary>
    /// A closed polyline of arcs bulging outward along <paramref name="outline"/> (closed polygon), each edge split into
    /// equal chords near <paramref name="chord"/> (automatic: about a twelfth of the outline's diagonal).
    /// </summary>
    public static PolylineEntity? Cloud(EntityId id, LayerId layer, IReadOnlyList<Point2> outline, double? chord, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(outline);
        var pts = new List<Point2>();
        foreach (var p in outline)
        {
            if (pts.Count == 0 || pts[^1].DistanceTo(p) > tolerance.Linear)
            {
                pts.Add(p);
            }
        }

        if (pts.Count > 1 && pts[0].DistanceTo(pts[^1]) <= tolerance.Linear)
        {
            pts.RemoveAt(pts.Count - 1);
        }

        if (pts.Count < 3)
        {
            return null;
        }

        var box = pts.Aggregate(Bounds2.Empty, (b, p) => b.Include(p));
        var size = Math.Sqrt((box.Width * box.Width) + (box.Height * box.Height));
        var step = chord ?? (size / 12);
        if (!(step > tolerance.Linear))
        {
            return null;
        }

        // Signed area: counterclockwise outlines bulge with a positive bulge (to the right of travel, i.e. outward).
        var area = 0.0;
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        if (Math.Abs(area) <= tolerance.Linear * tolerance.Linear)
        {
            return null;
        }

        var bulge = Math.Tan(ArcSweep / 4) * Math.Sign(area);
        var vertices = new List<PolylineVertex>();
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            var n = Math.Max(1, (int)Math.Round(a.DistanceTo(b) / step));
            if (vertices.Count + n > MaxArcs)
            {
                return null;
            }

            for (var k = 0; k < n; k++)
            {
                vertices.Add(new PolylineVertex(a + ((b - a) * ((double)k / n)), bulge));
            }
        }

        return new PolylineEntity(id, layer, [.. vertices], isClosed: true);
    }
}

/// <summary>
/// WIPEOUT: corners of a straight-sided area that hides what is behind it (Enter closes it), or Polyline to turn a
/// closed straight polyline into one, or Frames to show or hide the frames of all wipeouts. One transaction (D-046).
/// </summary>
public sealed class WipeoutCommand : CadCommand
{
    private static readonly PromptOption[] StartOptions = [new("F", "Frames"), new("P", "Polyline")];
    private static readonly PromptOption[] FrameOptions = [new("ON", "On"), new("OFF", "Off")];
    private static readonly PromptOption[] YesNo = [new("Y", "Yes"), new("N", "No")];
    private readonly List<Point2> _points = [];
    private bool _askFrames;
    private bool _askPolyline;
    private PolylineEntity? _source;

    public override string Name => "WIPEOUT";

    public override Prompt Prompt =>
        _askFrames ? new Prompt("Show wipeout frames?", PromptInput.None, FrameOptions)
        : _source is not null ? new Prompt("Erase the polyline? <No>", PromptInput.Enter, YesNo)
        : _askPolyline ? new Prompt("Select a closed polyline with straight sides", PromptInput.Point | PromptInput.Pick, [])
        : _points.Count == 0 ? new Prompt("Specify first point or [Frames/Polyline]", PromptInput.Point, StartOptions)
        : new Prompt("Specify next point (Enter closes the wipeout)", PromptInput.Point | PromptInput.Enter, [], _points[^1]);

    public override void OnOption(string keyword)
    {
        if (_askFrames)
        {
            SetFrames(keyword == "ON");
            return;
        }

        if (_source is not null)
        {
            CommitPolyline(erase: keyword == "Y");
            return;
        }

        if (_points.Count == 0 && !_askPolyline)
        {
            switch (keyword)
            {
                case "F":
                    _askFrames = true;
                    return;
                case "P":
                    _askPolyline = true;
                    return;
            }
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        if (_askPolyline)
        {
            switch (Context.PickEntity(point))
            {
                case PolylineEntity { IsClosed: true } pl when pl.Vertices.All(v => v.Bulge == 0):
                    _source = pl;
                    return;
                case PolylineEntity:
                    Context.Error("Select a closed polyline with straight sides only.");
                    return;
                default:
                    Context.Error("Select a closed polyline.");
                    return;
            }
        }

        if (_points.Count > 0 && _points[^1].DistanceTo(point) <= Context.Tolerance.Linear)
        {
            Context.Error("That point repeats the previous one.");
            return;
        }

        _points.Add(point);
    }

    public override void OnEnter()
    {
        if (_source is not null)
        {
            CommitPolyline(erase: false);
            return;
        }

        if (_points.Count == 0)
        {
            Context.Info("Nothing created.");
            Finish();
            return;
        }

        Commit(new WipeoutEntity(EntityId.New(), Context.State.CurrentLayerId, [.. _points]), null);
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_points.Count >= 2 && !_askPolyline && !_askFrames)
        {
            var w = new WipeoutEntity(EntityId.New(), Context.State.CurrentLayerId, [.. _points, cursor]);
            if (w.Validate(Context.Tolerance) is null)
            {
                preview.Entities.Add(w);
            }
        }
    }

    private void CommitPolyline(bool erase)
    {
        var pl = _source!;
        Commit(new WipeoutEntity(EntityId.New(), pl.LayerId, [.. pl.Vertices.Select(v => v.Position)]), erase ? pl.Id : null);
    }

    private void Commit(WipeoutEntity w, EntityId? erase)
    {
        if (w.Validate(Context.Tolerance) is { } error)
        {
            Context.Error(error);
            return;
        }

        if (Context.TryCommit("Wipeout", tx =>
            {
                if (erase is { } id)
                {
                    tx.Remove(id);
                }

                tx.Add(w);
            }))
        {
            Finish();
        }
    }

    private void SetFrames(bool show)
    {
        var all = Context.State.Entities.Values.OfType<WipeoutEntity>().Where(w => w.ShowFrame != show && Context.IsEditable(w)).ToList();
        if (all.Count == 0)
        {
            Context.Info(show ? "Every wipeout already shows its frame." : "No wipeout shows a frame.");
            Finish();
            return;
        }

        if (Context.TryCommit(show ? "Show wipeout frames" : "Hide wipeout frames", tx =>
            {
                foreach (var w in all)
                {
                    tx.Replace(w with { ShowFrame = show });
                }
            }))
        {
            Context.Info(string.Create(CultureInfo.InvariantCulture, $"{all.Count} wipeout frame{(all.Count == 1 ? string.Empty : "s")} {(show ? "shown" : "hidden")}."));
            Finish();
        }
    }
}
