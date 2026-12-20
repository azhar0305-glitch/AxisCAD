using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// An attached raster image (D-051): a picture file shown in the drawing but not stored in it. The drawing keeps the
/// file's path, the image's place as a parallelogram (lower-left corner <see cref="Origin"/>, bottom edge
/// <see cref="U"/>, left edge <see cref="V"/>) and its pixel size at attach time. The frame is drawn and plotted when
/// <see cref="ShowFrame"/> is true; the image is picked by its frame.
/// </summary>
public sealed record ImageEntity : Entity
{
    public const int MaxPathLength = 1024;

    public const int MaxPixels = 100_000;

    public ImageEntity(EntityId id, LayerId layerId, string path, Point2 origin, Vector2 u, Vector2 v, int pixelWidth, int pixelHeight)
        : base(id, layerId)
    {
        Path = path;
        Origin = origin;
        U = u;
        V = v;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
    }

    /// <summary>The image file as attached: an absolute path, or relative to the drawing's folder.</summary>
    public string Path { get; init; }

    public Point2 Origin { get; init; }

    public Vector2 U { get; init; }

    public Vector2 V { get; init; }

    public int PixelWidth { get; init; }

    public int PixelHeight { get; init; }

    public bool ShowFrame { get; init; } = true;

    public override string TypeName => "Image";

    /// <summary>The file name without folders, for lists and messages.</summary>
    public string FileName => System.IO.Path.GetFileName(Path.Replace('\\', '/').Replace('/', System.IO.Path.DirectorySeparatorChar));

    public double Width => U.Length;

    public double Height => V.Length;

    public Point2[] Corners => [Origin, Origin + U, Origin + U + V, Origin + V];

    public override Bounds2 Bounds => Corners.Aggregate(Bounds2.Empty, (b, p) => b.Include(p));

    /// <summary>Places an image of <paramref name="pixelWidth"/> × <paramref name="pixelHeight"/> pixels at a width and rotation, keeping its proportions.</summary>
    public static ImageEntity Place(EntityId id, LayerId layer, string path, Point2 origin, double width, double rotation, int pixelWidth, int pixelHeight)
    {
        var u = Vector2.FromPolar(width, rotation);
        var v = u.Perpendicular * ((double)pixelHeight / pixelWidth);
        return new ImageEntity(id, layer, path, origin, u, v, pixelWidth, pixelHeight);
    }

    public override string? Validate(Tolerance tolerance)
    {
        if (string.IsNullOrWhiteSpace(Path) || Path.Length > MaxPathLength || Path.Any(char.IsControl))
        {
            return "An image needs a file path of at most 1024 characters.";
        }

        if (PixelWidth is < 1 or > MaxPixels || PixelHeight is < 1 or > MaxPixels)
        {
            return $"An image's pixel size must be 1–{MaxPixels} on each side.";
        }

        if (CheckFinite(Origin, "Image corner") is { } e)
        {
            return e;
        }

        if (!U.IsFinite || !V.IsFinite || !(U.Length > tolerance.Linear) || !(V.Length > tolerance.Linear)
            || !(Math.Abs(U.Cross(V)) > tolerance.Linear * (U.Length + V.Length)))
        {
            return "An image must have a width and a height.";
        }

        return null;
    }

    public override double DistanceTo(Point2 p) => Curves().Min(c => c.DistanceTo(p));

    public override bool Crosses(Bounds2 window, Tolerance tolerance) =>
        Curves().Any(c => Intersections.SegmentIntersectsBounds(c.Start, c.End, window));

    public override Entity Transform(Transform2 transform) =>
        this with { Origin = transform.Apply(Origin), U = transform.Apply(U), V = transform.Apply(V) };

    public override IEnumerable<Curve2> Curves()
    {
        var c = Corners;
        for (var i = 0; i < 4; i++)
        {
            yield return Curve2.Segment(c[i], c[(i + 1) % 4]);
        }
    }

    public override IEnumerable<DisplayPart> Display()
    {
        yield return new ImagePart(Path, Origin, U, V, LayerId);
        if (ShowFrame)
        {
            foreach (var c in Curves())
            {
                yield return new CurvePart(c, Color, LayerId);
            }
        }
    }
}
