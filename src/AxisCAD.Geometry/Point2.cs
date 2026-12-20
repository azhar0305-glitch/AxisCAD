using System.Globalization;

namespace AxisCAD.Geometry;

/// <summary>An immutable 2D position in drawing (model) units. World X right, Y up.</summary>
public readonly record struct Point2(double X, double Y)
{
    public static Point2 Origin => new(0, 0);

    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);

    public double DistanceTo(Point2 other) => double.Hypot(other.X - X, other.Y - Y);

    public bool AlmostEquals(Point2 other, double tolerance) => DistanceTo(other) <= tolerance;

    public static Point2 Midpoint(Point2 a, Point2 b) => new(a.X + ((b.X - a.X) / 2), a.Y + ((b.Y - a.Y) / 2));

    public static Point2 Lerp(Point2 a, Point2 b, double t) => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));

    public Vector2 ToVector() => new(X, Y);

    public static Vector2 operator -(Point2 a, Point2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Point2 operator +(Point2 p, Vector2 v) => new(p.X + v.X, p.Y + v.Y);
    public static Point2 operator -(Point2 p, Vector2 v) => new(p.X - v.X, p.Y - v.Y);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"({X}, {Y})");
}
