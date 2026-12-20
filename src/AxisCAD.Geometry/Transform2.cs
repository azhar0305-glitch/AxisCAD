namespace AxisCAD.Geometry;

/// <summary>
/// Immutable 2D affine transform: x' = M11·x + M12·y + Dx, y' = M21·x + M22·y + Dy.
/// </summary>
public readonly record struct Transform2(double M11, double M12, double M21, double M22, double Dx, double Dy)
{
    public static Transform2 Identity { get; } = new(1, 0, 0, 1, 0, 0);

    public double Determinant => (M11 * M22) - (M12 * M21);

    /// <summary>True when the transform reverses orientation (mirror).</summary>
    public bool IsMirroring => Determinant < 0;

    public static Transform2 Translation(Vector2 d) => new(1, 0, 0, 1, d.X, d.Y);

    public static Transform2 Rotation(double angleRadians, Point2 about)
    {
        var (s, c) = ExactSinCos(angleRadians);
        return new(c, -s, s, c, about.X - (c * about.X) + (s * about.Y), about.Y - (s * about.X) - (c * about.Y));
    }

    /// <summary>
    /// Sine and cosine with exact values at multiples of 90°, so quarter-turn rotations of exact
    /// coordinates stay exact (cos 90° is 6e-17 in floating point otherwise).
    /// </summary>
    public static (double Sin, double Cos) ExactSinCos(double angleRadians)
    {
        var quarters = angleRadians / (Math.PI / 2);
        var nearest = Math.Round(quarters);
        if (Math.Abs(quarters - nearest) <= 1e-13 && Math.Abs(nearest) < 1e9)
        {
            return (((long)nearest % 4 + 4) % 4) switch
            {
                0 => (0.0, 1.0),
                1 => (1.0, 0.0),
                2 => (0.0, -1.0),
                _ => (-1.0, 0.0),
            };
        }

        return Math.SinCos(angleRadians);
    }

    public static Transform2 Scaling(double factor, Point2 about) =>
        new(factor, 0, 0, factor, about.X - (factor * about.X), about.Y - (factor * about.Y));

    /// <summary>Reflection across the infinite line through <paramref name="a"/> and <paramref name="b"/>.</summary>
    public static Transform2 Mirror(Point2 a, Point2 b)
    {
        var d = b - a;
        var len2 = d.LengthSquared;
        if (!(len2 > 0) || !double.IsFinite(len2))
        {
            throw new ArgumentException("Mirror axis points must be distinct and finite.");
        }

        var m11 = ((d.X * d.X) - (d.Y * d.Y)) / len2;
        var m12 = 2 * d.X * d.Y / len2;
        var m22 = -m11;
        return new(m11, m12, m12, m22, a.X - (m11 * a.X) - (m12 * a.Y), a.Y - (m12 * a.X) - (m22 * a.Y));
    }

    public Point2 Apply(Point2 p) => new((M11 * p.X) + (M12 * p.Y) + Dx, (M21 * p.X) + (M22 * p.Y) + Dy);

    public Vector2 Apply(Vector2 v) => new((M11 * v.X) + (M12 * v.Y), (M21 * v.X) + (M22 * v.Y));

    /// <summary>Returns the transform that applies <c>this</c> first, then <paramref name="next"/>.</summary>
    public Transform2 Then(Transform2 next) => new(
        (next.M11 * M11) + (next.M12 * M21),
        (next.M11 * M12) + (next.M12 * M22),
        (next.M21 * M11) + (next.M22 * M21),
        (next.M21 * M12) + (next.M22 * M22),
        (next.M11 * Dx) + (next.M12 * Dy) + next.Dx,
        (next.M21 * Dx) + (next.M22 * Dy) + next.Dy);

    public bool TryInvert(out Transform2 inverse)
    {
        var det = Determinant;
        if (!double.IsFinite(det) || Math.Abs(det) < 1e-300)
        {
            inverse = Identity;
            return false;
        }

        var i11 = M22 / det;
        var i12 = -M12 / det;
        var i21 = -M21 / det;
        var i22 = M11 / det;
        inverse = new(i11, i12, i21, i22, -((i11 * Dx) + (i12 * Dy)), -((i21 * Dx) + (i22 * Dy)));
        return true;
    }

    /// <summary>
    /// If the linear part is a uniform scale combined with rotation and/or reflection, returns the scale factor.
    /// Circles and arcs can only be transformed exactly by such similarity transforms.
    /// </summary>
    public bool TryGetUniformScale(double relativeTolerance, out double scale)
    {
        var sx = double.Hypot(M11, M21);
        var sy = double.Hypot(M12, M22);
        var dot = (M11 * M12) + (M21 * M22);
        scale = sx;
        if (!(sx > 0) || !(sy > 0))
        {
            return false;
        }

        return Math.Abs(sx - sy) <= relativeTolerance * Math.Max(sx, sy)
            && Math.Abs(dot) <= relativeTolerance * sx * sy;
    }
}
