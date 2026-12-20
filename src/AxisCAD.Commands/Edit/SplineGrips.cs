using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// Grip and stretch editing of splines (D-046). A spline made through points is edited by its fit points (the
/// curve is fitted again); otherwise by its control points. A periodic (closed, unclamped) spline repeats its first
/// Degree control points at the end: those copies move together and get one grip.
/// </summary>
public static class SplineGrips
{
    /// <summary>True when the last Degree control points repeat the first (a periodic spline).</summary>
    public static bool IsWrapped(SplineEntity s)
    {
        var n = s.ControlPoints.Length;
        var p = s.Degree;
        if (n <= 2 * p || s.Knots[0] == s.Knots[p])
        {
            return false;
        }

        for (var i = 0; i < p; i++)
        {
            if (s.ControlPoints[i] != s.ControlPoints[n - p + i])
            {
                return false;
            }
        }

        return true;
    }

    public static int UniqueControlCount(SplineEntity s) => s.ControlPoints.Length - (IsWrapped(s) ? s.Degree : 0);

    public static IReadOnlyList<Point2> Grips(SplineEntity s)
    {
        if (!s.FitPoints.IsEmpty)
        {
            var closedFit = s.FitPoints.Length > 2 && s.FitPoints[0] == s.FitPoints[^1];
            return [.. s.FitPoints.Take(s.FitPoints.Length - (closedFit ? 1 : 0))];
        }

        return [.. s.ControlPoints.Take(UniqueControlCount(s))];
    }

    /// <summary>The spline with grip <paramref name="index"/> moved, or null when the result is not a curve.</summary>
    public static SplineEntity? Move(SplineEntity s, int index, Point2 to) =>
        MoveWhere(s, (i, p) => i == index ? to : p);

    /// <summary>The spline with the grip points inside <paramref name="window"/> moved by <paramref name="d"/>; null when none are inside.</summary>
    public static SplineEntity? Stretch(SplineEntity s, Bounds2 window, Vector2 d)
    {
        var any = Grips(s).Any(window.Contains);
        return any ? MoveWhere(s, (_, p) => window.Contains(p) ? p + d : p) : null;
    }

    private static SplineEntity? MoveWhere(SplineEntity s, Func<int, Point2, Point2> move)
    {
        if (!s.FitPoints.IsEmpty)
        {
            var fit = s.FitPoints.Select((p, i) => move(i, p)).ToList();
            var closedFit = s.FitPoints.Length > 2 && s.FitPoints[0] == s.FitPoints[^1];
            if (closedFit)
            {
                fit[^1] = fit[0]; // the closing point is the first grip
            }

            return SplineFit.Refit(s, fit);
        }

        var n = s.ControlPoints.Length;
        var unique = UniqueControlCount(s);
        var moved = s.ControlPoints.Select((p, i) => i < unique ? move(i, p) : p).ToArray();
        for (var i = unique; i < n; i++)
        {
            moved[i] = moved[i - unique]; // periodic copies follow their originals
        }

        return s with { ControlPoints = [.. moved] };
    }
}
