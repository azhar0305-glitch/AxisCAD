using AxisCAD.Geometry;

namespace AxisCAD.Commands.Input;

/// <summary>
/// Pointer constraints applied to picked (not typed) points: ORTHO and grid snap.
/// Explicit typed coordinates are never passed through here (input precedence, docs/COMMANDS.md).
/// </summary>
public static class PointerAssist
{
    public static Point2 Apply(Point2 raw, Point2? anchor, bool ortho, bool gridSnap, double snapSpacing) =>
        Apply(raw, anchor, ortho, gridSnap, snapSpacing, null);

    /// <param name="iso">The isometric plane when isometric drafting is on (D-048): ORTHO follows its axes and grid snap uses the isometric grid.</param>
    public static Point2 Apply(Point2 raw, Point2? anchor, bool ortho, bool gridSnap, double snapSpacing, IsoPlane? iso)
    {
        if (iso is { } plane)
        {
            var spacing = gridSnap && snapSpacing > 0 ? snapSpacing : 0;
            if (ortho && anchor is { } origin)
            {
                return Isometric.Constrain(raw, origin, plane, spacing);
            }

            return spacing > 0 ? Isometric.SnapToLattice(raw, spacing) : raw;
        }

        var p = raw;
        if (ortho && anchor is { } a)
        {
            var d = raw - a;
            var horizontal = Math.Abs(d.X) >= Math.Abs(d.Y);
            p = horizontal ? new Point2(raw.X, a.Y) : new Point2(a.X, raw.Y);
            if (gridSnap && snapSpacing > 0)
            {
                // Snap only the free coordinate so the constraint is kept.
                p = horizontal ? p with { X = Snap(p.X, snapSpacing) } : p with { Y = Snap(p.Y, snapSpacing) };
            }

            return p;
        }

        return gridSnap && snapSpacing > 0 ? new Point2(Snap(p.X, snapSpacing), Snap(p.Y, snapSpacing)) : p;
    }

    public static double Snap(double value, double spacing) => Math.Round(value / spacing, MidpointRounding.AwayFromZero) * spacing;
}
