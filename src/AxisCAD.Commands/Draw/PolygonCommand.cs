using System.Collections.Immutable;
using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>
/// POLYGON: number of sides (3–1024), centre, Inscribed (vertices on the circle, default) or Circumscribed
/// (edge midpoints on the circle), then radius. A picked radius point sets the orientation (a vertex, or an
/// edge midpoint when circumscribed, lies on it); a typed radius puts one edge horizontal at the bottom.
/// Creates one closed polyline, counterclockwise.
/// </summary>
public sealed class PolygonCommand : CadCommand
{
    public const int MaxSides = 1024;
    private static readonly PromptOption Inscribed = new("I", "Inscribed");
    private static readonly PromptOption Circumscribed = new("C", "Circumscribed");
    private int _sides = 4;
    private bool _sidesSet;
    private Point2? _center;
    private bool? _inscribed;

    public override string Name => "POLYGON";

    public override Prompt Prompt =>
        !_sidesSet ? new Prompt($"Enter number of sides <{_sides.ToString(CultureInfo.InvariantCulture)}>", PromptInput.Scalar | PromptInput.Enter, [], null, ScalarKind.Number)
        : _center is not { } c ? new Prompt("Specify centre of polygon", PromptInput.Point, [])
        : _inscribed is null ? new Prompt("Vertices on the circle or edges touching it <Inscribed>", PromptInput.Enter, [Inscribed, Circumscribed])
        : new Prompt("Specify radius of circle", PromptInput.Point | PromptInput.Scalar, [], c);

    public override void OnScalar(double value)
    {
        if (!_sidesSet)
        {
            if (value != Math.Floor(value) || value < 3 || value > MaxSides)
            {
                Context.Error($"Number of sides must be a whole number from 3 to {MaxSides}.");
                return;
            }

            _sides = (int)value;
            _sidesSet = true;
            return;
        }

        if (_inscribed is not null)
        {
            Create(value, null);
            return;
        }

        base.OnScalar(value);
    }

    public override void OnEnter()
    {
        if (!_sidesSet)
        {
            _sidesSet = true;
            return;
        }

        if (_center is not null && _inscribed is null)
        {
            _inscribed = true;
            return;
        }

        Context.Info("Nothing created.");
        Finish();
    }

    public override void OnOption(string keyword)
    {
        if (_center is not null && _inscribed is null && (keyword == Inscribed.Keyword || keyword == Circumscribed.Keyword))
        {
            _inscribed = keyword == Inscribed.Keyword;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        if (_center is null)
        {
            _center = point;
            return;
        }

        if (_inscribed is not null)
        {
            var d = point - _center.Value;
            Create(d.Length, d.Angle);
            return;
        }

        base.OnPoint(point);
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_center is { } c && _inscribed is not null)
        {
            var d = cursor - c;
            if (d.Length > Context.Tolerance.Linear)
            {
                preview.Entities.Add(Build(default, d.Length, d.Angle));
            }

            preview.Guides.Add((c, cursor));
        }
    }

    public override string? DescribeCursor(Point2 cursor) =>
        _center is { } c && _inscribed is not null ? "Radius " + Context.Formatter.Format(c.DistanceTo(cursor)) : null;

    /// <summary>Polygon vertices. <paramref name="direction"/>: angle of the radius point, or null for a horizontal bottom edge.</summary>
    public static IReadOnlyList<Point2> Vertices(Point2 center, int sides, double radius, bool inscribed, double? direction)
    {
        var step = Angles.TwoPi / sides;
        var circumradius = inscribed ? radius : radius / Math.Cos(Math.PI / sides);
        double first;
        if (direction is { } dir)
        {
            first = inscribed ? dir : dir - (step / 2); // circumscribed: the point is an edge midpoint
        }
        else
        {
            first = (-Math.PI / 2) - (step / 2); // bottom edge horizontal
        }

        var result = new Point2[sides];
        for (var i = 0; i < sides; i++)
        {
            var (s, c) = Transform2.ExactSinCos(first + (i * step));
            result[i] = new Point2(center.X + (circumradius * c), center.Y + (circumradius * s));
        }

        return result;
    }

    private PolylineEntity Build(EntityId id, double radius, double? direction) => new(
        id,
        Context.State.CurrentLayerId,
        Vertices(_center!.Value, _sides, radius, _inscribed ?? true, direction).Select(p => new PolylineVertex(p)).ToImmutableArray(),
        true);

    private void Create(double radius, double? direction)
    {
        if (!(radius > Context.Tolerance.Linear) || !double.IsFinite(radius))
        {
            Context.Error("Radius must be greater than zero.");
            return;
        }

        var entity = Build(EntityId.New(), radius, direction);
        if (Context.TryCommit("Polygon", tx => tx.Add(entity)))
        {
            Finish();
        }
    }
}
