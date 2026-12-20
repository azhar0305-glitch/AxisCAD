namespace AxisCAD.Rendering;

/// <summary>Adaptive grid spacing using a 1/2/5 × 10ⁿ progression (docs/ARCHITECTURE.md §4).</summary>
public static class GridSpacing
{
    /// <summary>
    /// Smallest spacing (drawing units) from the 1-2-5 series whose on-screen size is at least
    /// <paramref name="minimumDips"/> at <paramref name="dipsPerUnit"/>.
    /// </summary>
    public static double Choose(double dipsPerUnit, double minimumDips)
    {
        if (!(dipsPerUnit > 0) || !double.IsFinite(dipsPerUnit))
        {
            throw new ArgumentOutOfRangeException(nameof(dipsPerUnit), "Scale must be positive and finite.");
        }

        if (!(minimumDips > 0) || !double.IsFinite(minimumDips))
        {
            throw new ArgumentOutOfRangeException(nameof(minimumDips), "Minimum spacing must be positive and finite.");
        }

        var minUnits = minimumDips / dipsPerUnit;
        var exponent = Math.Floor(Math.Log10(minUnits));
        var decade = Math.Pow(10, exponent);
        foreach (var m in (ReadOnlySpan<double>)[1.0, 2.0, 5.0, 10.0])
        {
            var candidate = m * decade;
            // Guard against log10 rounding putting us one step low.
            if (candidate * dipsPerUnit >= minimumDips * (1 - 1e-12))
            {
                return candidate;
            }
        }

        return 10 * decade;
    }

    /// <summary>Major line spacing for a 1-2-5 minor spacing: 1→5, 2→10, 5→10 (always a multiple of minor).</summary>
    public static double MajorFor(double minor)
    {
        var mantissa = Math.Round(minor / Math.Pow(10, Math.Floor(Math.Log10(minor))));
        return mantissa >= 5 ? minor * 2 : minor * 5;
    }
}
