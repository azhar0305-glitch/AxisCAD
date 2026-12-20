namespace AxisCAD.Geometry;

/// <summary>Angle helpers. Internal angles are radians; command input uses degrees.</summary>
public static class Angles
{
    public const double TwoPi = 2 * Math.PI;

    public static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180.0);

    public static double RadiansToDegrees(double radians) => radians * (180.0 / Math.PI);

    /// <summary>Normalizes to [0, 2π).</summary>
    public static double Normalize(double radians)
    {
        var r = Math.IEEERemainder(radians, TwoPi);
        if (r < 0)
        {
            r += TwoPi;
        }

        return r >= TwoPi ? 0 : r;
    }

    /// <summary>Normalizes to (-π, π].</summary>
    public static double NormalizeSigned(double radians)
    {
        var r = Normalize(radians);
        return r > Math.PI ? r - TwoPi : r;
    }
}
