using System.Globalization;

namespace AxisCAD.Geometry;

/// <summary>An immutable 2D displacement in drawing units. Distinct from <see cref="Point2"/>.</summary>
public readonly record struct Vector2(double X, double Y)
{
    public static Vector2 Zero => new(0, 0);
    public static Vector2 UnitX => new(1, 0);
    public static Vector2 UnitY => new(0, 1);

    public double Length => double.Hypot(X, Y);
    public double LengthSquared => (X * X) + (Y * Y);
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);

    /// <summary>Angle from +X, counter-clockwise, in radians in (-π, π].</summary>
    public double Angle => Math.Atan2(Y, X);

    public static Vector2 FromPolar(double length, double angleRadians) =>
        new(length * Math.Cos(angleRadians), length * Math.Sin(angleRadians));

    public double Dot(Vector2 other) => (X * other.X) + (Y * other.Y);

    /// <summary>2D cross product (z of the 3D cross). Positive when <paramref name="other"/> is counter-clockwise.</summary>
    public double Cross(Vector2 other) => (X * other.Y) - (Y * other.X);

    /// <summary>Left-hand perpendicular (rotated +90°).</summary>
    public Vector2 Perpendicular => new(-Y, X);

    public Vector2 Rotate(double angleRadians)
    {
        var (s, c) = Math.SinCos(angleRadians);
        return new((X * c) - (Y * s), (X * s) + (Y * c));
    }

    /// <summary>Returns the unit vector, or false if the length is not above <paramref name="tolerance"/>.</summary>
    public bool TryNormalize(double tolerance, out Vector2 unit)
    {
        var len = Length;
        if (!double.IsFinite(len) || len <= tolerance)
        {
            unit = Zero;
            return false;
        }

        unit = new(X / len, Y / len);
        return true;
    }

    public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vector2 operator -(Vector2 v) => new(-v.X, -v.Y);
    public static Vector2 operator *(Vector2 v, double s) => new(v.X * s, v.Y * s);
    public static Vector2 operator *(double s, Vector2 v) => new(v.X * s, v.Y * s);
    public static Vector2 operator /(Vector2 v, double s) => new(v.X / s, v.Y / s);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"<{X}, {Y}>");
}
