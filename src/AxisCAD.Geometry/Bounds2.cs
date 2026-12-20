namespace AxisCAD.Geometry;

/// <summary>Axis-aligned bounding box in drawing units. <see cref="Empty"/> contains nothing.</summary>
public readonly record struct Bounds2(double MinX, double MinY, double MaxX, double MaxY)
{
    public static Bounds2 Empty { get; } = new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

    public bool IsEmpty => !(MinX <= MaxX && MinY <= MaxY);
    public double Width => IsEmpty ? 0 : MaxX - MinX;
    public double Height => IsEmpty ? 0 : MaxY - MinY;
    public Point2 Center => new(MinX + ((MaxX - MinX) / 2), MinY + ((MaxY - MinY) / 2));
    public Point2 Min => new(MinX, MinY);
    public Point2 Max => new(MaxX, MaxY);

    public static Bounds2 FromPoints(Point2 a, Point2 b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    public static Bounds2 FromCenter(Point2 c, double halfWidth, double halfHeight) =>
        new(c.X - halfWidth, c.Y - halfHeight, c.X + halfWidth, c.Y + halfHeight);

    public Bounds2 Include(Point2 p) => IsEmpty
        ? new(p.X, p.Y, p.X, p.Y)
        : new(Math.Min(MinX, p.X), Math.Min(MinY, p.Y), Math.Max(MaxX, p.X), Math.Max(MaxY, p.Y));

    public Bounds2 Union(Bounds2 other) => IsEmpty ? other : other.IsEmpty ? this
        : new(Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));

    public Bounds2 Inflate(double amount) => IsEmpty ? this : new(MinX - amount, MinY - amount, MaxX + amount, MaxY + amount);

    public bool Contains(Point2 p) => p.X >= MinX && p.X <= MaxX && p.Y >= MinY && p.Y <= MaxY;

    public bool Contains(Bounds2 other) => !IsEmpty && !other.IsEmpty
        && other.MinX >= MinX && other.MaxX <= MaxX && other.MinY >= MinY && other.MaxY <= MaxY;

    public bool Intersects(Bounds2 other) => !IsEmpty && !other.IsEmpty
        && other.MinX <= MaxX && other.MaxX >= MinX && other.MinY <= MaxY && other.MaxY >= MinY;

    /// <summary>Closest point of the (filled) box to <paramref name="p"/>.</summary>
    public Point2 ClosestPoint(Point2 p) => new(Math.Clamp(p.X, MinX, MaxX), Math.Clamp(p.Y, MinY, MaxY));

    public IEnumerable<Point2> Corners()
    {
        yield return new(MinX, MinY);
        yield return new(MaxX, MinY);
        yield return new(MaxX, MaxY);
        yield return new(MinX, MaxY);
    }
}
