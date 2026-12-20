using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// A dash pattern in physical millimetres: a positive element is a dash, a negative one a gap and zero a dot.
/// An empty pattern is continuous.
/// </summary>
public sealed record LinetypePattern(string Name, string Description, ImmutableArray<double> ElementsMm)
{
    public bool IsContinuous => ElementsMm.IsDefaultOrEmpty;

    /// <summary>Length of one repetition in millimetres.</summary>
    public double PeriodMm => IsContinuous ? 0 : ElementsMm.Sum(Math.Abs);

    /// <summary>The pattern elements in drawing units, for <paramref name="unitsPerMm"/> drawing units per millimetre.</summary>
    public double[] Scaled(double unitsPerMm) => [.. ElementsMm.Select(v => v * unitsPerMm)];
}

/// <summary>
/// The built-in linetypes (LAY-02). Patterns are original, defined in millimetres, and scaled into drawing units
/// by the drawing's units and linetype scale. Names are matched case-insensitively; an unknown name is drawn
/// continuous (the name is still kept, so a DXF round trip preserves it).
/// </summary>
public static class Linetypes
{
    public const string ContinuousName = "Continuous";

    /// <summary>Largest accepted linetype scale; the smallest is its reciprocal.</summary>
    public const double MaxScale = 1e6;

    public static LinetypePattern Continuous { get; } = new(ContinuousName, "Solid line", []);

    public static ImmutableArray<LinetypePattern> BuiltIn { get; } =
    [
        Continuous,
        new("Dashed", "Dashed __ __ __", [12, -6]),
        new("Hidden", "Hidden _ _ _ _", [6, -3]),
        new("Center", "Center ____ _ ____", [32, -6, 6, -6]),
        new("Phantom", "Phantom ____ _ _ ____", [32, -6, 6, -6, 6, -6]),
        new("DashDot", "Dash dot __ . __ .", [12, -6, 0, -6]),
        new("Dot", "Dotted . . . .", [0, -6]),
    ];

    /// <summary>The built-in pattern with this name, or null when the name is not built in.</summary>
    public static LinetypePattern? Find(string? name) =>
        name is null ? null : BuiltIn.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The pattern used to draw <paramref name="name"/>: continuous when it is not built in.</summary>
    public static LinetypePattern Resolve(string? name) => Find(name) ?? Continuous;

    /// <summary>Drawing units per pattern millimetre in model space (unitless drawings count as millimetres).</summary>
    public static double ModelUnitsPerMm(LengthUnit units, double linetypeScale) =>
        linetypeScale / (UnitConversion.MillimetersPerUnit(units) ?? 1.0);

    public static string? ValidateScale(double scale) =>
        double.IsFinite(scale) && scale >= 1 / MaxScale && scale <= MaxScale
            ? null
            : $"Linetype scale must be between {1 / MaxScale:G} and {MaxScale:G}.";
}

/// <summary>
/// Splits curves into the dashes and dots of a pattern. The pattern runs on across a chain of connected curves
/// (a polyline's segments), so a dash can turn a corner. Dots come out as zero-length segments.
/// </summary>
public static class LinetypeDasher
{
    private const int EllipseSamples = 128;

    /// <summary>
    /// Appends the dash pieces of <paramref name="chain"/> to <paramref name="output"/>. <paramref name="pattern"/>
    /// is in drawing units (positive dash, negative gap, zero dot). With <paramref name="clip"/>, pieces of
    /// straight segments outside it are skipped (the phase is kept), and curved pieces whose bounds miss it are
    /// skipped. Returns false, with <paramref name="output"/> unchanged, when more than <paramref name="maxPieces"/>
    /// pieces would be produced or the pattern is unusable; the caller then draws the chain continuous.
    /// </summary>
    public static bool TryDash(IReadOnlyList<Curve2> chain, IReadOnlyList<double> pattern, Bounds2? clip, int maxPieces, List<Curve2> output)
    {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(output);
        var n = pattern.Count;
        var starts = new double[n + 1];
        for (var i = 0; i < n; i++)
        {
            var v = pattern[i];
            if (!double.IsFinite(v))
            {
                return false;
            }

            starts[i + 1] = starts[i] + Math.Abs(v);
        }

        var period = starts[n];
        if (n == 0 || !(period > 0))
        {
            return false;
        }

        var before = output.Count;
        var distance = 0.0;
        foreach (var curve in chain)
        {
            var mapper = new LengthMapper(curve);
            var length = mapper.Length;
            if (length > 0 && VisibleRange(curve, length, clip) is var (from, to)
                && !Emit(curve, mapper, from, to, distance, pattern, starts, before + maxPieces, output))
            {
                output.RemoveRange(before, output.Count - before);
                return false;
            }

            distance += length;
        }

        return true;
    }

    /// <summary>Emits pieces between lengths <paramref name="from"/> and <paramref name="to"/> along the curve.</summary>
    private static bool Emit(Curve2 curve, LengthMapper mapper, double from, double to, double distance, IReadOnlyList<double> pattern, double[] starts, int limit, List<Curve2> output)
    {
        var n = pattern.Count;
        var period = starts[n];
        var phase = (distance + from) % period;
        var k = 0;
        while (k < n - 1 && phase >= starts[k + 1])
        {
            k++;
        }

        var remaining = starts[k + 1] - phase;
        var s = from;
        var tiny = period * 1e-9;
        while (s < to - tiny || (pattern[k] == 0 && s <= to))
        {
            var element = pattern[k];
            var step = Math.Min(remaining, to - s);
            if (element > 0 && step > tiny)
            {
                output.Add(mapper.Piece(s, s + step));
            }
            else if (element == 0)
            {
                var p = mapper.PointAt(s);
                output.Add(Curve2.Segment(p, p));
            }

            if (output.Count > limit)
            {
                return false;
            }

            s += step;
            remaining -= step;
            if (remaining <= tiny)
            {
                k = (k + 1) % n;
                remaining = Math.Abs(pattern[k]);
            }
            else
            {
                break; // the curve ended inside this element
            }
        }

        return true;
    }

    /// <summary>The part of the curve to dash, by length; null when nothing of it is visible.</summary>
    private static (double From, double To)? VisibleRange(Curve2 curve, double length, Bounds2? clip)
    {
        if (clip is not { } box)
        {
            return (0, length);
        }

        if (curve.Kind != CurveKind.Segment)
        {
            return curve.Bounds.Intersects(box) ? (0, length) : null;
        }

        // Liang–Barsky on the segment.
        double t0 = 0, t1 = 1;
        var d = curve.End - curve.Start;
        if (!Clip(-d.X, curve.Start.X - box.MinX, ref t0, ref t1) || !Clip(d.X, box.MaxX - curve.Start.X, ref t0, ref t1)
            || !Clip(-d.Y, curve.Start.Y - box.MinY, ref t0, ref t1) || !Clip(d.Y, box.MaxY - curve.Start.Y, ref t0, ref t1))
        {
            return null;
        }

        return (t0 * length, t1 * length);
    }

    private static bool Clip(double p, double q, ref double t0, ref double t1)
    {
        if (p == 0)
        {
            return q >= 0;
        }

        var r = q / p;
        if (p < 0)
        {
            if (r > t1)
            {
                return false;
            }

            t0 = Math.Max(t0, r);
        }
        else
        {
            if (r < t0)
            {
                return false;
            }

            t1 = Math.Min(t1, r);
        }

        return true;
    }

    /// <summary>Maps arc length to the curve parameter: exactly for lines, arcs and circles, by a table for ellipses.</summary>
    private readonly struct LengthMapper
    {
        private readonly Curve2 _curve;
        private readonly double[]? _table;

        public LengthMapper(Curve2 curve)
        {
            _curve = curve;
            if (curve.Kind != CurveKind.Ellipse)
            {
                Length = curve.Length;
                return;
            }

            var e = curve.Ellipse;
            _table = new double[EllipseSamples + 1];
            for (var i = 1; i <= EllipseSamples; i++)
            {
                var a = e.StartParam + (e.Sweep * (i - 1) / EllipseSamples);
                var b = e.StartParam + (e.Sweep * i / EllipseSamples);
                _table[i] = _table[i - 1] + e.LengthBetween(a, b);
            }

            Length = _table[EllipseSamples];
        }

        public double Length { get; }

        public Curve2 Piece(double s0, double s1) => _curve.Between(T(s0), T(s1));

        public Point2 PointAt(double s) => _curve.PointAt(T(s));

        private double T(double s)
        {
            if (Length <= 0)
            {
                return 0;
            }

            if (_table is null)
            {
                return Math.Clamp(s / Length, 0, 1);
            }

            var i = Array.BinarySearch(_table, s);
            if (i >= 0)
            {
                return (double)i / EllipseSamples;
            }

            i = Math.Clamp(~i, 1, EllipseSamples);
            var span = _table[i] - _table[i - 1];
            var f = span > 0 ? (s - _table[i - 1]) / span : 0;
            var u = (i - 1 + Math.Clamp(f, 0, 1)) / EllipseSamples;

            // One Newton step on the exact length from the sample start refines the linear estimate.
            var e = _curve.Ellipse;
            var u0 = (double)(i - 1) / EllipseSamples;
            var p = e.StartParam + (e.Sweep * u);
            var actual = _table[i - 1] + e.LengthBetween(e.StartParam + (e.Sweep * u0), p);
            var speed = e.DerivativeAt(p).Length * Math.Abs(e.Sweep);
            return speed > 0 ? Math.Clamp(u + ((s - actual) / speed), 0, 1) : u;
        }
    }
}
