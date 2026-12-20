using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// Base of all drawing entities. Immutable; edits create new instances with the same <see cref="Id"/>.
/// Geometry is stored in drawing units. Implementations define invariants via <see cref="Validate"/>.
/// </summary>
public abstract record Entity(EntityId Id, LayerId LayerId)
{
    public CadColor Color { get; init; } = CadColor.ByLayer;

    /// <summary>Most transparency an object or layer can have, in percent (D-048).</summary>
    public const int MaxTransparency = 90;

    /// <summary>Transparency in percent, 0 (opaque) to <see cref="MaxTransparency"/>; null takes the layer's (ByLayer, D-048).</summary>
    public int? Transparency { get; init; }

    /// <summary>Checks the properties every object has (run with <see cref="Validate"/>).</summary>
    public string? ValidateCommon() => Transparency is < 0 or > MaxTransparency
        ? $"Transparency must be between 0 and {MaxTransparency} percent."
        : null;

    /// <summary>User-facing type name, e.g. "Line".</summary>
    public abstract string TypeName { get; }

    public abstract Bounds2 Bounds { get; }

    /// <summary>True for construction lines and rays: they have no finite extents (see <see cref="SpatialIndex"/>).</summary>
    public virtual bool IsUnbounded => false;

    /// <summary>Returns an error message describing the violated invariant, or null when valid.</summary>
    public abstract string? Validate(Tolerance tolerance);

    /// <summary>Shortest distance from <paramref name="p"/> to the entity's curve (not its interior).</summary>
    public abstract double DistanceTo(Point2 p);

    /// <summary>Window (enclosing) predicate: the whole entity lies inside the box.</summary>
    public virtual bool IsInside(Bounds2 window) => window.Contains(Bounds);

    /// <summary>Crossing predicate: some part of the entity's curve lies inside or on the box.</summary>
    public abstract bool Crosses(Bounds2 window, Tolerance tolerance);

    /// <summary>Applies an affine transform. Throws <see cref="NotSupportedException"/> when the result cannot be represented exactly.</summary>
    public abstract Entity Transform(Transform2 transform);

    /// <summary>The entity's curve pieces for snapping and editing (none for a point).</summary>
    public abstract IEnumerable<Curve2> Curves();

    /// <summary>What to draw, in model coordinates. Default: the curves in the entity's own colour and layer.</summary>
    public virtual IEnumerable<DisplayPart> Display() => Curves().Select(c => (DisplayPart)new CurvePart(c, Color, LayerId));

    /// <summary>Checks references into the drawing's tables (styles, blocks). Returns an error message or null.</summary>
    public virtual string? ValidateReferences(DrawingState state) => null;

    /// <summary>
    /// This entity with references to other entities renamed through <paramref name="map"/> (used when a copy
    /// duplicates an object together with its sources). References not in the map are kept.
    /// </summary>
    public virtual Entity RemapReferences(IReadOnlyDictionary<EntityId, EntityId> map) => this;

    protected static string? CheckFinite(Point2 p, string what) =>
        p.IsFinite ? null : $"{what} has a non-finite coordinate.";
}

public sealed record LineEntity(EntityId Id, LayerId LayerId, Point2 Start, Point2 End) : Entity(Id, LayerId)
{
    public override string TypeName => "Line";
    public override Bounds2 Bounds => Bounds2.FromPoints(Start, End);
    public double Length => Start.DistanceTo(End);
    public Point2 MidPoint => Point2.Midpoint(Start, End);

    public override string? Validate(Tolerance tolerance) =>
        CheckFinite(Start, "Line start") ?? CheckFinite(End, "Line end")
        ?? (Length <= tolerance.Linear ? "Line has zero length." : null);

    public override double DistanceTo(Point2 p) => Intersections.DistanceToSegment(p, Start, End);

    public override bool Crosses(Bounds2 window, Tolerance tolerance) => Intersections.SegmentIntersectsBounds(Start, End, window);

    public override Entity Transform(Transform2 transform) =>
        this with { Start = transform.Apply(Start), End = transform.Apply(End) };

    public override IEnumerable<Curve2> Curves() => [Curve2.Segment(Start, End)];
}

public sealed record PointEntity(EntityId Id, LayerId LayerId, Point2 Location) : Entity(Id, LayerId)
{
    public override string TypeName => "Point";
    public override Bounds2 Bounds => Bounds2.FromPoints(Location, Location);
    public override string? Validate(Tolerance tolerance) => CheckFinite(Location, "Point");
    public override double DistanceTo(Point2 p) => p.DistanceTo(Location);
    public override bool Crosses(Bounds2 window, Tolerance tolerance) => window.Contains(Location);
    public override Entity Transform(Transform2 transform) => this with { Location = transform.Apply(Location) };

    public override IEnumerable<Curve2> Curves() => [];
}

public sealed record CircleEntity(EntityId Id, LayerId LayerId, Point2 Center, double Radius) : Entity(Id, LayerId)
{
    public override string TypeName => "Circle";
    public override Bounds2 Bounds => Bounds2.FromCenter(Center, Radius, Radius);
    public double Diameter => 2 * Radius;
    public double Circumference => Angles.TwoPi * Radius;
    public double Area => Math.PI * Radius * Radius;

    public override string? Validate(Tolerance tolerance) =>
        CheckFinite(Center, "Circle centre")
        ?? (!double.IsFinite(Radius) ? "Circle radius is not finite."
            : Radius <= tolerance.Linear ? "Circle radius must be greater than zero." : null);

    public override double DistanceTo(Point2 p) => Math.Abs(p.DistanceTo(Center) - Radius);

    public override bool Crosses(Bounds2 window, Tolerance tolerance) =>
        Intersections.CircleCurveIntersectsBounds(Center, Radius, window);

    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out var s))
        {
            throw new NotSupportedException("A circle can only be transformed by uniform scale, rotation, mirror or move.");
        }

        return this with { Center = transform.Apply(Center), Radius = Radius * s };
    }

    public override IEnumerable<Curve2> Curves() => [Curve2.Circle(Center, Radius)];
}

/// <summary>
/// Circular arc, stored counterclockwise: <see cref="StartAngle"/> in [0, 2π) and 0 &lt; <see cref="Sweep"/> &lt; 2π
/// (radians). Use <see cref="Create"/> to normalise any signed-sweep <see cref="Arc2"/>.
/// </summary>
public sealed record ArcEntity(EntityId Id, LayerId LayerId, Point2 Center, double Radius, double StartAngle, double Sweep) : Entity(Id, LayerId)
{
    public override string TypeName => "Arc";

    public Arc2 Arc => new(Center, Radius, StartAngle, Sweep);
    public Point2 StartPoint => Arc.StartPoint;
    public Point2 EndPoint => Arc.EndPoint;
    public Point2 MidPoint => Arc.MidPoint;
    public double EndAngle => Angles.Normalize(StartAngle + Sweep);
    public double Length => Radius * Sweep;

    public static ArcEntity Create(EntityId id, LayerId layer, Arc2 arc)
    {
        var start = arc.Sweep < 0 ? arc.StartAngle + arc.Sweep : arc.StartAngle;
        return new ArcEntity(id, layer, arc.Center, arc.Radius, Angles.Normalize(start), Math.Abs(arc.Sweep));
    }

    public override Bounds2 Bounds => Arc.Bounds;

    public override string? Validate(Tolerance tolerance) =>
        CheckFinite(Center, "Arc centre")
        ?? (!double.IsFinite(Radius) || Radius <= tolerance.Linear ? "Arc radius must be greater than zero."
            : !double.IsFinite(StartAngle) || StartAngle < 0 || StartAngle >= Angles.TwoPi ? "Arc start angle must be in [0, 360) degrees."
            : !double.IsFinite(Sweep) || Sweep * Radius <= tolerance.Linear ? "Arc has zero length."
            : Sweep >= Angles.TwoPi - tolerance.Angular ? "An arc must sweep less than 360 degrees; use a circle."
            : null);

    public override double DistanceTo(Point2 p) => Arc.DistanceTo(p);

    public override bool Crosses(Bounds2 window, Tolerance tolerance) => Intersections.ArcIntersectsBounds(Arc, window, tolerance.Linear);

    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out var s))
        {
            throw new NotSupportedException("An arc can only be transformed by uniform scale, rotation, mirror or move.");
        }

        var center = transform.Apply(Center);
        // A mirror reverses direction, so the transformed end becomes the counterclockwise start.
        var from = transform.IsMirroring ? EndPoint : StartPoint;
        var start = Angles.Normalize((transform.Apply(from) - center).Angle);
        return this with { Center = center, Radius = Radius * s, StartAngle = start };
    }

    public override IEnumerable<Curve2> Curves() => [Curve2.FromArc(Arc)];
}

/// <summary>
/// Ellipse or elliptical arc, stored counterclockwise with 0 &lt; <see cref="Ratio"/> ≤ 1 (minor/major).
/// <see cref="StartParam"/> and <see cref="Sweep"/> are eccentric angles in radians: a full ellipse has
/// StartParam 0 and Sweep 2π; an arc has StartParam in [0, 2π) and 0 &lt; Sweep &lt; 2π. Use <see cref="Create"/>
/// to normalise any <see cref="Ellipse2"/>.
/// </summary>
public sealed record EllipseEntity(EntityId Id, LayerId LayerId, Point2 Center, Vector2 MajorAxis, double Ratio, double StartParam, double Sweep)
    : Entity(Id, LayerId)
{
    public Ellipse2 Ellipse => new(Center, MajorAxis, Ratio, StartParam, Sweep);

    public bool IsFull => Sweep >= Angles.TwoPi;

    public override string TypeName => IsFull ? "Ellipse" : "Elliptical arc";

    public double MajorRadius => MajorAxis.Length;
    public double MinorRadius => MajorRadius * Ratio;
    public double Rotation => MajorAxis.Angle;
    public Point2 StartPoint => Ellipse.StartPoint;
    public Point2 EndPoint => Ellipse.EndPoint;
    public double Length => Ellipse.Length;

    /// <summary>Enclosed area (full ellipse only).</summary>
    public double? Area => IsFull ? Math.PI * MajorRadius * MinorRadius : null;

    /// <summary>
    /// Normalises any ellipse: the longer axis becomes the major axis (shifting the parameter by −π/2 when the
    /// axes swap), a negative sweep is reversed, and a sweep of a full turn (within 1e-12) becomes the full ellipse.
    /// </summary>
    public static EllipseEntity Create(EntityId id, LayerId layer, Ellipse2 e)
    {
        var major = e.MajorAxis;
        var ratio = e.Ratio;
        var start = e.StartParam;
        if (ratio > 1)
        {
            // New major axis = old minor axis; P(t) = C + M' cos(t − π/2) + m' sin(t − π/2).
            major = e.MinorAxis;
            ratio = 1 / ratio;
            start -= Math.PI / 2;
        }

        var sweep = e.Sweep;
        if (sweep < 0)
        {
            start += sweep;
            sweep = -sweep;
        }

        return sweep >= Angles.TwoPi - 1e-12
            ? new EllipseEntity(id, layer, e.Center, major, ratio, 0, Angles.TwoPi)
            : new EllipseEntity(id, layer, e.Center, major, ratio, Angles.Normalize(start), sweep);
    }

    public override Bounds2 Bounds => Ellipse.Bounds;

    public override string? Validate(Tolerance tolerance) =>
        CheckFinite(Center, "Ellipse centre")
        ?? (!MajorAxis.IsFinite || MajorRadius <= tolerance.Linear ? "Ellipse major radius must be greater than zero."
            : !double.IsFinite(Ratio) || Ratio > 1 || MinorRadius <= tolerance.Linear ? "Ellipse minor radius must be greater than zero and not larger than the major radius."
            : IsFull ? (StartParam == 0 && Sweep == Angles.TwoPi ? null : "A full ellipse must start at parameter 0.")
            : !double.IsFinite(StartParam) || StartParam < 0 || StartParam >= Angles.TwoPi ? "Elliptical arc start must be in [0, 360) degrees."
            : !double.IsFinite(Sweep) || Sweep <= 0 || Length <= tolerance.Linear ? "Elliptical arc has zero length."
            : null);

    public override double DistanceTo(Point2 p) => Ellipse.DistanceTo(p);

    public override bool Crosses(Bounds2 window, Tolerance tolerance)
    {
        // Some part is inside when a point of it is inside, or when it crosses the window's edges.
        if (window.Contains(StartPoint))
        {
            return true;
        }

        var curve = Curve2.FromEllipse(Ellipse);
        var c = window.Corners().ToArray();
        for (var i = 0; i < 4; i++)
        {
            if (CurveIntersections.Intersect(curve, Curve2.Segment(c[i], c[(i + 1) % 4]), tolerance.Linear).Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out _))
        {
            throw new NotSupportedException("An ellipse can only be transformed by uniform scale, rotation, mirror or move.");
        }

        var center = transform.Apply(Center);
        var major = transform.Apply(MajorAxis);
        if (!transform.IsMirroring)
        {
            return this with { Center = center, MajorAxis = major };
        }

        // A mirror maps P(t) to P'(−t): the arc from s through w becomes the arc from −(s+w) through w.
        return IsFull
            ? this with { Center = center, MajorAxis = major }
            : this with { Center = center, MajorAxis = major, StartParam = Angles.Normalize(-(StartParam + Sweep)) };
    }

    public override IEnumerable<Curve2> Curves() => [Curve2.FromEllipse(Ellipse)];
}

/// <summary>Polyline vertex. Bulge = tan(sweep/4) of the arc to the next vertex; 0 = straight.</summary>
public readonly record struct PolylineVertex(Point2 Position, double Bulge = 0);

/// <summary>One segment of a polyline: straight when <see cref="Arc"/> is null.</summary>
public readonly record struct PolylineSegment(Point2 Start, Point2 End, Arc2? Arc);

public sealed record PolylineEntity : Entity
{
    public const double MaxBulge = 1e4;

    public PolylineEntity(EntityId id, LayerId layerId, ImmutableArray<PolylineVertex> vertices, bool isClosed)
        : base(id, layerId)
    {
        Vertices = vertices.IsDefault ? [] : vertices;
        IsClosed = isClosed;
    }

    public ImmutableArray<PolylineVertex> Vertices { get; init; }
    public bool IsClosed { get; init; }

    public override string TypeName => "Polyline";
    public int SegmentCount => Vertices.Length < 2 ? 0 : IsClosed ? Vertices.Length : Vertices.Length - 1;

    public IEnumerable<PolylineSegment> Segments(Tolerance tolerance)
    {
        for (var i = 0; i < SegmentCount; i++)
        {
            var a = Vertices[i];
            var b = Vertices[(i + 1) % Vertices.Length];
            yield return Arc2.TryFromBulge(a.Position, b.Position, a.Bulge, tolerance.Linear, out var arc)
                ? new PolylineSegment(a.Position, b.Position, arc)
                : new PolylineSegment(a.Position, b.Position, null);
        }
    }

    public double Length => Segments(Tolerance.Default).Sum(s => s.Arc?.Length ?? s.Start.DistanceTo(s.End));

    /// <summary>
    /// Signed enclosed area of a closed polyline (positive counterclockwise), including arc segments:
    /// shoelace over the vertices plus r²/2·(θ − sin θ) per arc with signed sweep θ. Null when open.
    /// Self-intersecting outlines give the algebraic (winding-weighted) area.
    /// </summary>
    public double? SignedArea
    {
        get
        {
            if (!IsClosed || Vertices.Length < 2)
            {
                return null;
            }

            var sum = 0.0;
            var origin = Vertices[0].Position; // relative coordinates keep large drawings accurate
            foreach (var s in Segments(Tolerance.Default))
            {
                var a = s.Start - origin;
                var b = s.End - origin;
                sum += (a.X * b.Y) - (b.X * a.Y);
                if (s.Arc is { } arc)
                {
                    sum += arc.Radius * arc.Radius * (arc.Sweep - Math.Sin(arc.Sweep));
                }
            }

            return sum / 2;
        }
    }

    /// <summary>
    /// Area centroid of a closed polyline, arcs included (the geometric-centre snap, D-043): triangles fanned from the
    /// first vertex plus each arc's circular segment, whose centroid lies on the arc's mid radius at
    /// 4r·sin³(θ/2) / (3(θ − sin θ)) from the centre. Null when open or without area.
    /// </summary>
    public Point2? Centroid
    {
        get
        {
            if (!IsClosed || Vertices.Length < 2)
            {
                return null;
            }

            var origin = Vertices[0].Position;
            double area = 0, mx = 0, my = 0;
            foreach (var s in Segments(Tolerance.Default))
            {
                var a = s.Start - origin;
                var b = s.End - origin;
                var triangle = ((a.X * b.Y) - (b.X * a.Y)) / 2;
                area += triangle;
                mx += triangle * (a.X + b.X) / 3;
                my += triangle * (a.Y + b.Y) / 3;
                if (s.Arc is { } arc)
                {
                    var theta = Math.Abs(arc.Sweep);
                    var segment = arc.Radius * arc.Radius * (arc.Sweep - Math.Sin(arc.Sweep)) / 2; // signed like the sweep
                    var distance = 4 * arc.Radius * Math.Pow(Math.Sin(theta / 2), 3) / (3 * (theta - Math.Sin(theta)));
                    var mid = arc.StartAngle + (arc.Sweep / 2);
                    var cx = arc.Center.X - origin.X + (distance * Math.Cos(mid));
                    var cy = arc.Center.Y - origin.Y + (distance * Math.Sin(mid));
                    area += segment;
                    mx += segment * cx;
                    my += segment * cy;
                }
            }

            var scale = Bounds.IsEmpty ? 0 : Math.Max(Bounds.Width, Bounds.Height);
            return Math.Abs(area) <= 1e-12 * scale * scale ? null : new Point2(origin.X + (mx / area), origin.Y + (my / area));
        }
    }

    public override Bounds2 Bounds
    {
        get
        {
            var b = Bounds2.Empty;
            foreach (var s in Segments(Tolerance.Default))
            {
                // Use the exact stored vertices; only interior arc extrema come from trigonometry.
                b = b.Include(s.Start).Include(s.End);
                if (s.Arc is { } arc)
                {
                    foreach (var p in arc.AxisExtrema())
                    {
                        b = b.Include(p);
                    }
                }
            }

            return Vertices.Length == 1 ? b.Include(Vertices[0].Position) : b;
        }
    }

    public override string? Validate(Tolerance tolerance)
    {
        if (Vertices.Length < 2)
        {
            return "A polyline needs at least two vertices.";
        }

        for (var i = 0; i < Vertices.Length; i++)
        {
            var v = Vertices[i];
            if (!v.Position.IsFinite)
            {
                return $"Polyline vertex {i + 1} has a non-finite coordinate.";
            }

            if (!double.IsFinite(v.Bulge) || Math.Abs(v.Bulge) > MaxBulge)
            {
                return $"Polyline vertex {i + 1} has an invalid bulge.";
            }
        }

        for (var i = 0; i < SegmentCount; i++)
        {
            var a = Vertices[i].Position;
            var b = Vertices[(i + 1) % Vertices.Length].Position;
            if (a.DistanceTo(b) <= tolerance.Linear)
            {
                return IsClosed && i == Vertices.Length - 1
                    ? "Closed polyline repeats its first vertex; use the closed flag instead."
                    : $"Polyline vertices {i + 1} and {i + 2} coincide (zero-length segment).";
            }
        }

        if (IsClosed && Vertices.Length == 2 && Vertices.All(v => v.Bulge == 0))
        {
            return "A closed polyline with two vertices must have an arc segment.";
        }

        return null;
    }

    public override double DistanceTo(Point2 p)
    {
        var best = double.PositiveInfinity;
        foreach (var s in Segments(Tolerance.Default))
        {
            var d = s.Arc is { } arc ? arc.DistanceTo(p) : Intersections.DistanceToSegment(p, s.Start, s.End);
            best = Math.Min(best, d);
        }

        return best;
    }

    public override bool Crosses(Bounds2 window, Tolerance tolerance) =>
        Segments(tolerance).Any(s => s.Arc is { } arc
            ? Intersections.ArcIntersectsBounds(arc, window, tolerance.Linear)
            : Intersections.SegmentIntersectsBounds(s.Start, s.End, window));

    public override Entity Transform(Transform2 transform)
    {
        var hasArcs = Vertices.Any(v => v.Bulge != 0);
        if (hasArcs && !transform.TryGetUniformScale(1e-12, out _))
        {
            throw new NotSupportedException("A polyline with arc segments can only be transformed by uniform scale, rotation, mirror or move.");
        }

        var flip = transform.IsMirroring ? -1 : 1;
        var vs = Vertices.Select(v => new PolylineVertex(transform.Apply(v.Position), v.Bulge * flip)).ToImmutableArray();
        return this with { Vertices = vs };
    }

    public override IEnumerable<Curve2> Curves() =>
        Segments(Tolerance.Default).Select(s => s.Arc is { } arc ? Curve2.FromArc(arc, s.Start, s.End) : Curve2.Segment(s.Start, s.End));

    public bool Equals(PolylineEntity? other) =>
        other is not null && base.Equals(other) && IsClosed == other.IsClosed && Vertices.SequenceEqual(other.Vertices);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(base.GetHashCode());
        h.Add(IsClosed);
        foreach (var v in Vertices)
        {
            h.Add(v);
        }

        return h.ToHashCode();
    }
}
