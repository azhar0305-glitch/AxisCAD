using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// One leader line: its arrow tip first, then any bends. The line ends at the leader's landing point.
/// </summary>
public sealed record LeaderLine(ImmutableArray<Point2> Points)
{
    public const int MaxPoints = 100;

    public Point2 Tip => Points[0];

    public bool Equals(LeaderLine? other) => other is not null && Points.SequenceEqual(other.Points);

    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var p in Points)
        {
            h.Add(p);
        }

        return h.ToHashCode();
    }
}

/// <summary>
/// A leader with a note (D-044, added on request; not in the requirements list): one or more leader lines that meet at <see cref="Landing"/>, a short landing
/// line, and multiline text beside it. <see cref="Rotation"/> is the note's reading direction (radians). The note goes
/// on the side of the landing away from the first leader line, so dragging the landing past the tip flips it. The
/// leader style and the text style are embedded (D-023); the note's height comes from the leader style.
/// </summary>
public sealed record LeaderEntity(EntityId Id, LayerId LayerId, ImmutableArray<LeaderLine> Lines, Point2 Landing, string Content, double Rotation, LeaderStyle Style, TextStyle TextStyle)
    : Entity(Id, LayerId)
{
    public const int MaxLines = 100;

    /// <summary>
    /// Multiplies the style's sizes (arrow, landing, gap, text height): the annotation scale for a leader in an
    /// annotative style (D-048), otherwise 1.
    /// </summary>
    public double SizeFactor { get; init; } = 1;

    /// <summary>The style's sizes as drawn (× <see cref="SizeFactor"/>).</summary>
    public LeaderStyle Sizes => SizeFactor == 1 ? Style : Style.Scaled(SizeFactor);

    private static readonly ConditionalWeakTable<LeaderEntity, LeaderGraphics> GraphicsCache = new();

    public override string TypeName => "Leader";

    public Vector2 Direction => new(Math.Cos(Rotation), Math.Sin(Rotation));

    /// <summary>+1 when the note reads away from the leader lines along <see cref="Direction"/>, −1 when it sits on the other side.</summary>
    public int Side
    {
        get
        {
            var last = Lines[0].Points[^1];
            return (Landing - last).Dot(Direction) < -1e-12 ? -1 : 1;
        }
    }

    /// <summary>The far end of the landing line, where the note is attached.</summary>
    public Point2 LandingEnd => Landing + (Direction * (Side * Sizes.LandingLength));

    /// <summary>The note as a text object (not part of the drawing), or null when the leader has no text.</summary>
    public TextEntity? Note => Content.Length == 0 ? null
        : new TextEntity(Id, LayerId, LandingEnd + (Direction * (Side * Sizes.TextGap)), Content, Sizes.TextHeight, Rotation, TextStyle)
        {
            Color = Color,
            HAlign = Side > 0 ? TextHAlign.Left : TextHAlign.Right,
            VAlign = TextVAlign.Middle,
        };

    internal LeaderGraphics Graphics => GraphicsCache.GetValue(this, static l => LeaderGraphics.Build(l));

    public override Bounds2 Bounds => Graphics.Bounds;

    public override string? Validate(Tolerance tolerance)
    {
        if (CheckFinite(Landing, "Leader landing") is { } e)
        {
            return e;
        }

        if (Lines.IsDefaultOrEmpty || Lines.Length > MaxLines)
        {
            return $"A leader needs 1–{MaxLines} leader lines.";
        }

        foreach (var line in Lines)
        {
            if (line is null || line.Points.IsDefaultOrEmpty || line.Points.Length > LeaderLine.MaxPoints)
            {
                return $"A leader line needs 1–{LeaderLine.MaxPoints} points.";
            }

            if (line.Points.Any(p => !p.IsFinite))
            {
                return "A leader point has a non-finite coordinate.";
            }

            if (line.Tip.DistanceTo(line.Points.Length > 1 ? line.Points[1] : Landing) <= tolerance.Linear)
            {
                return "A leader's arrow tip cannot be at its next point.";
            }
        }

        if (Content.Length > TextEntity.MaxLength)
        {
            return $"Leader text is longer than {TextEntity.MaxLength:N0} characters.";
        }

        if (Content.Any(c => c != '\n' && char.IsControl(c)) || Content.EndsWith('\n') || Content.StartsWith('\n'))
        {
            return "Leader text contains control characters.";
        }

        if (!double.IsFinite(Rotation))
        {
            return "Leader rotation is not finite.";
        }

        if (!double.IsFinite(SizeFactor) || !(SizeFactor > 0))
        {
            return "A leader's size factor must be positive.";
        }

        return Style.Validate() ?? TextStyle.Validate();
    }

    public override string? ValidateReferences(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var table = state.FindLeaderStyle(Style.Id);
        if (table is null)
        {
            return "Leader uses a leader style that does not exist.";
        }

        if (!table.Equals(Style))
        {
            return $"Leader does not match leader style '{table.Name}'.";
        }

        var text = state.FindTextStyle(TextStyle.Id);
        return text is null ? "Leader uses a text style that does not exist."
            : !text.Equals(TextStyle) ? $"Leader does not match text style '{text.Name}'."
            : null;
    }

    public override double DistanceTo(Point2 p) => Graphics.DistanceTo(p);

    public override bool Crosses(Bounds2 window, Tolerance tolerance) => Graphics.Crosses(window, tolerance);

    /// <summary>
    /// Similarity transforms only; sizes come from the style and do not scale (as with dimensions). A mirror keeps
    /// the note readable, like text.
    /// </summary>
    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out _))
        {
            throw new NotSupportedException("A leader can only be transformed by uniform scale, rotation, mirror or move.");
        }

        var d = transform.Apply(Direction);
        if (transform.IsMirroring && (d.X < -1e-12 || (Math.Abs(d.X) <= 1e-12 && d.Y < 0)))
        {
            d = -d;
        }

        return this with
        {
            Lines = [.. Lines.Select(l => new LeaderLine([.. l.Points.Select(transform.Apply)]))],
            Landing = transform.Apply(Landing),
            Rotation = d.Angle,
        };
    }

    /// <summary>The leader lines and the landing, for snapping (endpoint at the tip, nearest, intersections).</summary>
    public override IEnumerable<Curve2> Curves()
    {
        foreach (var line in Lines)
        {
            for (var i = 0; i < line.Points.Length; i++)
            {
                var next = i + 1 < line.Points.Length ? line.Points[i + 1] : Landing;
                if (line.Points[i] != next)
                {
                    yield return Curve2.Segment(line.Points[i], next);
                }
            }
        }

        if (Style.LandingLength > 0)
        {
            yield return Curve2.Segment(Landing, LandingEnd);
        }
    }

    public override IEnumerable<DisplayPart> Display() => Graphics.Parts(Color, LayerId);

    /// <summary>This leader with one more leader line, or with line <paramref name="index"/> removed (never the last).</summary>
    public LeaderEntity WithLine(LeaderLine line) => this with { Lines = Lines.Add(line) };

    public LeaderEntity? WithoutLine(int index) =>
        Lines.Length <= 1 || index < 0 || index >= Lines.Length ? null : this with { Lines = Lines.RemoveAt(index) };

    /// <summary>The leader line nearest to <paramref name="p"/> and its distance.</summary>
    public (int Index, double Distance) NearestLine(Point2 p)
    {
        var best = (Index: -1, Distance: double.PositiveInfinity);
        for (var i = 0; i < Lines.Length; i++)
        {
            var pts = Lines[i].Points;
            for (var k = 0; k < pts.Length; k++)
            {
                var d = Intersections.DistanceToSegment(p, pts[k], k + 1 < pts.Length ? pts[k + 1] : Landing);
                if (d < best.Distance)
                {
                    best = (i, d);
                }
            }
        }

        return best;
    }

    /// <summary>
    /// A leader as separate objects: lines for the leader lines and landing, a solid hatch (or lines) for the arrow,
    /// and its note as text. Colours and the layer are kept.
    /// </summary>
    public IReadOnlyList<Entity> Explode()
    {
        var parts = new List<Entity>();
        void Line(Point2 a, Point2 b)
        {
            if (a.DistanceTo(b) > Tolerance.Default.Linear)
            {
                parts.Add(new LineEntity(EntityId.New(), LayerId, a, b) { Color = Color });
            }
        }

        foreach (var c in Curves())
        {
            Line(c.Start, c.End);
        }

        var size = Sizes.ArrowSize;
        foreach (var line in Lines)
        {
            var next = line.Points.Length > 1 ? line.Points[1] : Landing;
            if (!(line.Tip - next).TryNormalize(0, out var d))
            {
                continue;
            }

            switch (Style.Arrow)
            {
                case LeaderArrow.Closed:
                    {
                        var back = line.Tip - (d * size);
                        var w = d.Perpendicular * (size / 6);
                        parts.Add(new HatchEntity(EntityId.New(), LayerId,
                            [new HatchLoop([new PolylineVertex(line.Tip), new PolylineVertex(back + w), new PolylineVertex(back - w)])], HatchPattern.Solid)
                        { Color = Color });
                        break;
                    }

                case LeaderArrow.Open:
                    {
                        var back = line.Tip - (d * size);
                        var w = d.Perpendicular * (size / 3);
                        Line(back + w, line.Tip);
                        Line(back - w, line.Tip);
                        break;
                    }

                case LeaderArrow.Dot:
                    parts.Add(new HatchEntity(EntityId.New(), LayerId,
                        [HatchLoop.FromCurve(new Ellipse2(line.Tip, new Vector2(size / 4, 0), 1, 0, Angles.TwoPi))], HatchPattern.Solid)
                    { Color = Color });
                    break;
            }
        }

        if (Note is { } note)
        {
            parts.Add(note with { Id = EntityId.New() });
        }

        return parts;
    }

    public bool Equals(LeaderEntity? other) =>
        other is not null && base.Equals(other) && Lines.SequenceEqual(other.Lines) && Landing == other.Landing
        && Content == other.Content && Rotation.Equals(other.Rotation) && Style == other.Style && TextStyle == other.TextStyle
        && SizeFactor.Equals(other.SizeFactor);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Lines.Length, Landing, Content, Rotation, Style);
}

/// <summary>The drawn pieces of one leader in model coordinates, built once per immutable leader.</summary>
internal sealed class LeaderGraphics
{
    private readonly List<Point2[]> _strokes = [];
    private readonly List<Loop2> _fills = [];

    public Bounds2 Bounds { get; private set; } = Bounds2.Empty;

    public TextEntity? Note { get; private set; }

    public static LeaderGraphics Build(LeaderEntity leader)
    {
        var g = new LeaderGraphics();
        foreach (var line in leader.Lines)
        {
            g._strokes.Add([.. line.Points, leader.Landing]);
            var next = line.Points.Length > 1 ? line.Points[1] : leader.Landing;
            g.Arrow(line.Tip, line.Tip - next, leader.Sizes);
        }

        if (leader.Style.LandingLength > 0)
        {
            g._strokes.Add([leader.Landing, leader.LandingEnd]);
        }

        g.Note = leader.Note;
        var b = Bounds2.Empty;
        foreach (var p in g._strokes.SelectMany(s => s))
        {
            b = b.Include(p);
        }

        foreach (var f in g._fills)
        {
            b = b.Union(f.Bounds);
        }

        g.Bounds = g.Note is { } n ? b.Union(n.Bounds) : b;
        return g;
    }

    public IEnumerable<DisplayPart> Parts(CadColor color, LayerId layer)
    {
        foreach (var s in _strokes)
        {
            yield return new StrokePart(s, false, color, layer);
        }

        foreach (var f in _fills)
        {
            yield return new FillPart([f], color, layer);
        }

        if (Note is { } note)
        {
            foreach (var part in note.Display())
            {
                yield return part;
            }
        }
    }

    public double DistanceTo(Point2 p)
    {
        var best = double.PositiveInfinity;
        foreach (var s in _strokes)
        {
            for (var i = 1; i < s.Length; i++)
            {
                best = Math.Min(best, Intersections.DistanceToSegment(p, s[i - 1], s[i]));
            }
        }

        foreach (var f in _fills)
        {
            best = Math.Min(best, f.Bounds.Contains(p) ? 0 : f.Pieces.Min(c => c.DistanceTo(p)));
        }

        return Note is { } n ? Math.Min(best, n.DistanceTo(p)) : best;
    }

    public bool Crosses(Bounds2 window, Tolerance tolerance)
    {
        foreach (var s in _strokes)
        {
            for (var i = 1; i < s.Length; i++)
            {
                if (Intersections.SegmentIntersectsBounds(s[i - 1], s[i], window))
                {
                    return true;
                }
            }
        }

        return Note is { } n && n.Crosses(window, tolerance);
    }

    private void Arrow(Point2 tip, Vector2 direction, LeaderStyle style)
    {
        if (!direction.TryNormalize(0, out var d))
        {
            return;
        }

        var size = style.ArrowSize;
        switch (style.Arrow)
        {
            case LeaderArrow.Closed:
                {
                    var back = tip - (d * size);
                    var w = d.Perpendicular * (size / 6);
                    if (Loop2.TryFromPoints([tip, back + w, back - w], 1e-12, out _) is { } loop)
                    {
                        _fills.Add(loop);
                    }

                    break;
                }

            case LeaderArrow.Open:
                {
                    var back = tip - (d * size);
                    var w = d.Perpendicular * (size / 3);
                    _strokes.Add([back + w, tip, back - w]);
                    break;
                }

            case LeaderArrow.Dot:
                {
                    const int Sides = 24;
                    var r = size / 4;
                    var pts = new Point2[Sides];
                    for (var i = 0; i < Sides; i++)
                    {
                        var a = Angles.TwoPi * i / Sides;
                        pts[i] = tip + new Vector2(r * Math.Cos(a), r * Math.Sin(a));
                    }

                    if (Loop2.TryFromPoints(pts, 1e-12, out _) is { } loop)
                    {
                        _fills.Add(loop);
                    }

                    break;
                }
        }
    }
}
