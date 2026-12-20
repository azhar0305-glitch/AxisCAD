using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>
/// PLINE: one polyline entity. Line mode adds straight segments; Arc mode adds arcs tangent to the
/// previous segment (the first segment, having no predecessor, starts tangent to +X). Close in Arc mode
/// closes with a tangent arc. Undo removes the last vertex and its segment.
/// </summary>
public sealed class PolylineCommand : VertexChainCommand
{
    private static readonly PromptOption ArcOption = new("A", "Arc");
    private static readonly PromptOption LineOption = new("L", "Line");

    /// <summary>Bulge of the segment from Points[i] to Points[i + 1].</summary>
    private readonly List<double> _bulges = [];
    private bool _arcMode;

    public override string Name => "PLINE";

    public override Prompt Prompt
    {
        get
        {
            var p = base.Prompt;
            if (Points.Count == 0)
            {
                return p;
            }

            return p with
            {
                Message = _arcMode ? "Specify end point of arc" : p.Message,
                Options = [_arcMode ? LineOption : ArcOption, .. p.Options],
            };
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (Points.Count > 0)
        {
            var bulge = 0.0;
            if (_arcMode && !TryTangentBulge(Points[^1], point, out bulge))
            {
                Context.Error("That point lies straight behind the current direction; an arc cannot reach it. Specify another point.");
                return;
            }

            var before = Points.Count;
            base.OnPoint(point);
            if (Points.Count > before)
            {
                _bulges.Add(bulge);
            }

            return;
        }

        base.OnPoint(point);
    }

    public override void OnOption(string keyword)
    {
        if (Points.Count > 0 && keyword == ArcOption.Keyword)
        {
            _arcMode = true;
            return;
        }

        if (Points.Count > 0 && keyword == LineOption.Keyword)
        {
            _arcMode = false;
            return;
        }

        base.OnOption(keyword);
        while (_bulges.Count > Math.Max(0, Points.Count - 1))
        {
            _bulges.RemoveAt(_bulges.Count - 1); // Undo removed a vertex
        }
    }

    public override void OnCancel()
    {
        base.OnCancel();
        _bulges.Clear();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        var pts = Points.ToList();
        var bulges = _bulges.ToList();
        if (pts.Count > 0 && pts[^1].DistanceTo(cursor) > Context.Tolerance.Linear)
        {
            var b = 0.0;
            if (!_arcMode || TryTangentBulge(pts[^1], cursor, out b))
            {
                pts.Add(cursor);
                bulges.Add(b);
            }
        }

        if (pts.Count >= 2)
        {
            preview.Entities.Add(Build(default, pts, bulges, closingBulge: 0, closed: false));
        }
    }

    protected override bool CommitChain(bool closed)
    {
        var closing = 0.0;
        if (closed && _arcMode && !TryTangentBulge(Points[^1], Points[0], out closing))
        {
            Context.Error("A tangent arc cannot close this polyline. Switch to Line mode to close it.");
            return false;
        }

        var entity = Build(EntityId.New(), Points, _bulges, closing, closed);
        return Context.TryCommit("Polyline", tx => tx.Add(entity));
    }

    /// <summary>Direction at the end of the staged chain: along the last segment (rotated for arcs), else +X.</summary>
    private Vector2 EndTangent()
    {
        if (Points.Count < 2)
        {
            return Vector2.UnitX;
        }

        var chord = Points[^1] - Points[^2];
        var sweep = 4 * Math.Atan(_bulges[^1]);
        return chord.TryNormalize(0, out var u) ? u.Rotate(sweep / 2) : Vector2.UnitX;
    }

    /// <summary>Bulge of the arc from <paramref name="from"/> to <paramref name="to"/> tangent to <see cref="EndTangent"/>.</summary>
    private bool TryTangentBulge(Point2 from, Point2 to, out double bulge)
    {
        var t = EndTangent();
        var chord = to - from;
        var phi = Math.Atan2(t.Cross(chord), t.Dot(chord)); // signed angle tangent → chord
        bulge = Math.Tan(phi / 2);                           // sweep = 2φ, bulge = tan(sweep/4)
        if (Math.Abs(bulge) < 1e-12)
        {
            bulge = 0;
        }

        return Math.Abs(bulge) <= PolylineEntity.MaxBulge && double.IsFinite(bulge);
    }

    private PolylineEntity Build(EntityId id, IReadOnlyList<Point2> points, IReadOnlyList<double> bulges, double closingBulge, bool closed)
    {
        var vertices = points.Select((p, i) => new PolylineVertex(p, i < bulges.Count ? bulges[i] : closed ? closingBulge : 0));
        return new PolylineEntity(id, Context.State.CurrentLayerId, vertices.ToImmutableArray(), closed);
    }
}
