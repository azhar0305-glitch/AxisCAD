namespace AxisCAD.Geometry;

/// <summary>
/// Deterministic tolerance policy (docs/ARCHITECTURE.md §2). Linear values are in drawing units,
/// angular values in radians. Comparisons are absolute up to a magnitude where the relative term dominates.
/// </summary>
public sealed record Tolerance
{
    public static Tolerance Default { get; } = new(1e-7, 1e-12, 1e-10);

    public Tolerance(double linear, double relative, double angular)
    {
        if (!(linear > 0) || !double.IsFinite(linear))
        {
            throw new ArgumentOutOfRangeException(nameof(linear), "Linear tolerance must be a positive finite number.");
        }

        if (!(relative >= 0) || !double.IsFinite(relative))
        {
            throw new ArgumentOutOfRangeException(nameof(relative), "Relative tolerance must be a non-negative finite number.");
        }

        if (!(angular > 0) || !double.IsFinite(angular))
        {
            throw new ArgumentOutOfRangeException(nameof(angular), "Angular tolerance must be a positive finite number.");
        }

        Linear = linear;
        Relative = relative;
        Angular = angular;
    }

    public double Linear { get; }
    public double Relative { get; }
    public double Angular { get; }

    /// <summary>Effective linear tolerance at the given operation magnitude.</summary>
    public double LinearAt(double magnitude) => Math.Max(Linear, Relative * Math.Abs(magnitude));

    public bool AreEqual(double a, double b) => Math.Abs(a - b) <= LinearAt(Math.Max(Math.Abs(a), Math.Abs(b)));

    public bool IsZero(double value) => Math.Abs(value) <= Linear;

    public bool AreEqual(Point2 a, Point2 b) =>
        a.DistanceTo(b) <= LinearAt(Math.Max(Math.Max(Math.Abs(a.X), Math.Abs(a.Y)), Math.Max(Math.Abs(b.X), Math.Abs(b.Y))));

    public bool AnglesEqual(double a, double b) => Math.Abs(Angles.NormalizeSigned(a - b)) <= Angular;
}
