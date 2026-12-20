using System.Runtime.CompilerServices;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// Single- or multi-line text drawn with the built-in stroke font. <see cref="Position"/> is the alignment
/// point, <see cref="Height"/> the cap height in drawing units, <see cref="Rotation"/> the reading direction in
/// radians. Lines are separated by '\n'; a positive <see cref="WrapWidth"/> also wraps words at that width
/// (multiline text). The style record is embedded by reference (D-023).
/// </summary>
public sealed record TextEntity(EntityId Id, LayerId LayerId, Point2 Position, string Content, double Height, double Rotation, TextStyle Style)
    : Entity(Id, LayerId)
{
    public const int MaxLength = 32_768;

    private static readonly ConditionalWeakTable<TextEntity, TextLayout> LayoutCache = new();

    public TextHAlign HAlign { get; init; }

    public TextVAlign VAlign { get; init; }

    public double WrapWidth { get; init; }

    public bool IsMultiline => WrapWidth > 0 || Content.Contains('\n', StringComparison.Ordinal);

    public override string TypeName => IsMultiline ? "Multiline text" : "Text";

    /// <summary>Layout in local coordinates (insertion at the origin, reading along +X). Cached per instance.</summary>
    public TextLayout Layout => LayoutCache.GetValue(this, static t =>
        TextLayout.Create(t.Content, t.Height, t.Style.WidthFactor, t.Style.ObliqueAngle, t.WrapWidth, t.HAlign, t.VAlign));

    public Vector2 Direction => new(Math.Cos(Rotation), Math.Sin(Rotation));

    /// <summary>The alignment frame's corners in model coordinates (counterclockwise from bottom left).</summary>
    public Point2[] FrameCorners => Corners(Layout.Box);

    public override Bounds2 Bounds
    {
        get
        {
            var local = Layout.Box;
            foreach (var stroke in Layout.Strokes)
            {
                foreach (var p in stroke)
                {
                    local = local.Include(p);
                }
            }

            return Corners(local).Aggregate(Bounds2.Empty, (b, p) => b.Include(p));
        }
    }

    /// <summary>Normalises line endings and trims trailing line breaks, so equal-looking text compares equal.</summary>
    public static string NormalizeContent(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd('\n');
    }

    public Point2 ToWorld(Point2 local)
    {
        var d = Direction;
        return Position + (d * local.X) + (d.Perpendicular * local.Y);
    }

    public Point2 ToLocal(Point2 world)
    {
        var d = Direction;
        var v = world - Position;
        return new Point2(v.Dot(d), v.Dot(d.Perpendicular));
    }

    public override string? Validate(Tolerance tolerance)
    {
        if (CheckFinite(Position, "Text position") is { } e)
        {
            return e;
        }

        if (string.IsNullOrEmpty(Content) || Content.Trim().Length == 0)
        {
            return "Text cannot be empty.";
        }

        if (Content.Length > MaxLength)
        {
            return $"Text is longer than {MaxLength:N0} characters.";
        }

        if (Content.Any(c => c != '\n' && char.IsControl(c)) || Content.EndsWith('\n'))
        {
            return "Text contains control characters.";
        }

        if (!double.IsFinite(Height) || Height <= tolerance.Linear)
        {
            return "Text height must be greater than zero.";
        }

        if (!double.IsFinite(Rotation))
        {
            return "Text rotation is not finite.";
        }

        if (!double.IsFinite(WrapWidth) || WrapWidth < 0)
        {
            return "Text width must be zero (no wrapping) or positive.";
        }

        if (!Enum.IsDefined(HAlign) || !Enum.IsDefined(VAlign))
        {
            return "Unknown text alignment.";
        }

        return Style.Validate();
    }

    public override string? ValidateReferences(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var table = state.FindTextStyle(Style.Id);
        return table is null ? "Text uses a text style that does not exist."
            : !table.Equals(Style) ? $"Text does not match text style '{table.Name}'."
            : null;
    }

    public override double DistanceTo(Point2 p)
    {
        var local = ToLocal(p);
        var box = Layout.Box;
        return box.Contains(local) ? 0 : local.DistanceTo(box.ClosestPoint(local));
    }

    public override bool IsInside(Bounds2 window) => window.Contains(Bounds);

    public override bool Crosses(Bounds2 window, Tolerance tolerance)
    {
        var c = FrameCorners;
        for (var i = 0; i < 4; i++)
        {
            if (Intersections.SegmentIntersectsBounds(c[i], c[(i + 1) % 4], window))
            {
                return true;
            }
        }

        // The window may lie entirely inside the text frame.
        return Layout.Box.Contains(ToLocal(window.Center));
    }

    /// <summary>
    /// Similarity transforms only. A mirror moves the alignment point and keeps the text readable: the reading
    /// direction is the mirrored one, reversed when it would point leftward (text is never drawn mirrored).
    /// </summary>
    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out var s))
        {
            throw new NotSupportedException("Text can only be transformed by uniform scale, rotation, mirror or move.");
        }

        var d = transform.Apply(Direction);
        if (transform.IsMirroring && (d.X < -1e-12 || (Math.Abs(d.X) <= 1e-12 && d.Y < 0)))
        {
            d = -d;
        }

        return this with
        {
            Position = transform.Apply(Position),
            Rotation = d.Angle,
            Height = Height * s,
            WrapWidth = WrapWidth * s,
        };
    }

    public override IEnumerable<Curve2> Curves() => [];

    public override IEnumerable<DisplayPart> Display()
    {
        foreach (var stroke in Layout.Strokes)
        {
            var pts = new Point2[stroke.Length];
            for (var i = 0; i < pts.Length; i++)
            {
                pts[i] = ToWorld(stroke[i]);
            }

            yield return new StrokePart(pts, false, Color, LayerId);
        }
    }

    private Point2[] Corners(Bounds2 local) =>
    [
        ToWorld(new Point2(local.MinX, local.MinY)),
        ToWorld(new Point2(local.MaxX, local.MinY)),
        ToWorld(new Point2(local.MaxX, local.MaxY)),
        ToWorld(new Point2(local.MinX, local.MaxY)),
    ];
}
