using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// A rectangular window on a layout that shows model space at an exact scale (PRT-02). It lives only in paper
/// space; it refers to the model and never copies its geometry. <see cref="Center"/>, <see cref="Width"/> and
/// <see cref="Height"/> are paper millimetres. <see cref="Scale"/> is paper millimetres per drawing unit, so a
/// model length L appears as L × Scale mm (1:50 in a millimetre drawing is 0.02). <see cref="ViewCenter"/> is the
/// model point shown at the viewport's centre. A locked viewport keeps its view: its scale and view centre cannot
/// change, though the frame can still be moved.
/// </summary>
public sealed record ViewportEntity(EntityId Id, LayerId LayerId, Point2 Center, double Width, double Height, Point2 ViewCenter, double Scale)
    : Entity(Id, LayerId)
{
    public const double MinScale = 1e-9;
    public const double MaxScale = 1e9;
    public const double MaxSideMm = PaperSize.MaxSideMm;

    public bool IsLocked { get; init; }

    public override string TypeName => "Viewport";

    public override Bounds2 Bounds => Bounds2.FromCenter(Center, Width / 2, Height / 2);

    /// <summary>The model area visible through the viewport.</summary>
    public Bounds2 ModelBounds => Bounds2.FromCenter(ViewCenter, Width / 2 / Scale, Height / 2 / Scale);

    /// <summary>Model → paper: p ↦ Center + (p − ViewCenter) × Scale.</summary>
    public Transform2 ModelToPaper => new(Scale, 0, 0, Scale, Center.X - (ViewCenter.X * Scale), Center.Y - (ViewCenter.Y * Scale));

    public Point2 PaperToModel(Point2 paper) => new(ViewCenter.X + ((paper.X - Center.X) / Scale), ViewCenter.Y + ((paper.Y - Center.Y) / Scale));

    /// <summary>Same viewport showing <paramref name="modelBounds"/> centred, at the largest scale that fits it.</summary>
    public ViewportEntity FitTo(Bounds2 modelBounds)
    {
        if (modelBounds.IsEmpty)
        {
            return this;
        }

        var sx = modelBounds.Width > 0 ? Width / modelBounds.Width : double.PositiveInfinity;
        var sy = modelBounds.Height > 0 ? Height / modelBounds.Height : double.PositiveInfinity;
        var s = Math.Min(sx, sy);
        return this with { ViewCenter = modelBounds.Center, Scale = double.IsFinite(s) ? Math.Clamp(s, MinScale, MaxScale) : Scale };
    }

    public override string? Validate(Tolerance tolerance) =>
        CheckFinite(Center, "Viewport centre") ?? CheckFinite(ViewCenter, "Viewport view centre")
        ?? (!double.IsFinite(Width) || !double.IsFinite(Height) || Width <= tolerance.Linear || Height <= tolerance.Linear
                ? "A viewport must have a positive width and height."
            : Width > MaxSideMm || Height > MaxSideMm ? $"A viewport side cannot exceed {MaxSideMm:0} mm."
            : !double.IsFinite(Scale) || Scale < MinScale || Scale > MaxScale ? "The viewport scale must be a positive number."
            : null);

    public override double DistanceTo(Point2 p) => Edges().Min(e => Intersections.DistanceToSegment(p, e.A, e.B));

    public override bool Crosses(Bounds2 window, Tolerance tolerance) => Edges().Any(e => Intersections.SegmentIntersectsBounds(e.A, e.B, window));

    /// <summary>Moves and uniform scales only: a scaled frame shows more or less of the model at the same view scale.</summary>
    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out var s) || transform.IsMirroring || Math.Abs(transform.M12) > 1e-12 * s || Math.Abs(transform.M21) > 1e-12 * s)
        {
            throw new NotSupportedException("A viewport can only be moved or scaled; it cannot be rotated or mirrored.");
        }

        return this with { Center = transform.Apply(Center), Width = Width * s, Height = Height * s };
    }

    public override IEnumerable<Curve2> Curves() => Edges().Select(e => Curve2.Segment(e.A, e.B));

    public override IEnumerable<DisplayPart> Display() => [new StrokePart([.. Bounds.Corners()], true, Color, LayerId)];

    private IEnumerable<(Point2 A, Point2 B)> Edges()
    {
        var c = Bounds.Corners().ToArray();
        for (var i = 0; i < 4; i++)
        {
            yield return (c[i], c[(i + 1) % 4]);
        }
    }
}
