using ACadSharp;
using ACadSharp.Types.Units;
using AxisCAD.Model;

namespace AxisCAD.IO.Dxf;

/// <summary>Value mappings shared by import and export: units, colours and lineweights.</summary>
internal static class DxfMapping
{
    /// <summary>The registered application name DXF uses for a layer's transparency (extended data, code 1071).</summary>
    public const string LayerTransparencyApp = "AcCmTransparency";

    /// <summary>A DXF object transparency as AxisCAD's: ByLayer (and ByBlock) → null, else the percent clamped to 0–90 (D-048).</summary>
    public static int? ToTransparency(Transparency transparency) =>
        transparency.IsByLayer || transparency.IsByBlock ? null : Math.Clamp((int)transparency.Value, 0, Entity.MaxTransparency);

    public static Transparency FromTransparency(int? percent) =>
        percent is { } p ? new Transparency((short)Math.Clamp(p, 0, Entity.MaxTransparency)) : Transparency.ByLayer;

    /// <summary>A layer's transparency from its AcCmTransparency extended data (0 when absent or unreadable).</summary>
    public static int LayerTransparency(ACadSharp.Tables.Layer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (!layer.ExtendedData.TryGet(LayerTransparencyApp, out var data))
        {
            return 0;
        }

        var value = data.Records.OfType<ACadSharp.XData.ExtendedDataInteger32>().Select(r => (int?)r.Value).FirstOrDefault();
        return value is { } alpha ? ToTransparency(Transparency.FromAlphaValue(alpha)) ?? 0 : 0;
    }

    public static void SetLayerTransparency(ACadSharp.Tables.Layer layer, int percent)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (percent == 0)
        {
            return;
        }

        var alpha = Transparency.ToAlphaValue(FromTransparency(percent));
        layer.ExtendedData.Add(LayerTransparencyApp, new ACadSharp.XData.ExtendedData([new ACadSharp.XData.ExtendedDataInteger32(alpha)]));
    }

    /// <summary>ACI 7 is drawn white on dark and black on light backgrounds: the AxisCAD foreground colour.</summary>
    public const short ForegroundIndex = 7;

    /// <summary>DXF $INSUNITS to drawing units; null when the DXF unit has no AxisCAD equivalent.</summary>
    public static LengthUnit? ToUnits(UnitsType units) => units switch
    {
        UnitsType.Unitless => LengthUnit.Unitless,
        UnitsType.Millimeters => LengthUnit.Millimeter,
        UnitsType.Centimeters => LengthUnit.Centimeter,
        UnitsType.Meters => LengthUnit.Meter,
        UnitsType.Inches => LengthUnit.Inch,
        UnitsType.Feet => LengthUnit.Foot,
        _ => null,
    };

    public static UnitsType FromUnits(LengthUnit units) => units switch
    {
        LengthUnit.Millimeter => UnitsType.Millimeters,
        LengthUnit.Centimeter => UnitsType.Centimeters,
        LengthUnit.Meter => UnitsType.Meters,
        LengthUnit.Inch => UnitsType.Inches,
        LengthUnit.Foot => UnitsType.Feet,
        _ => UnitsType.Unitless,
    };

    /// <summary>Entity colour from DXF. ACI 7 is the foreground colour; other indexes use the standard ACI palette.</summary>
    public static CadColor ToColor(Color c)
    {
        if (c.IsByLayer)
        {
            return CadColor.ByLayer;
        }

        if (c.IsByBlock)
        {
            return CadColor.ByBlock;
        }

        if (!c.IsTrueColor && Math.Abs(c.Index) == ForegroundIndex)
        {
            return CadColor.Foreground;
        }

        return CadColor.FromRgb(c.R, c.G, c.B);
    }

    /// <summary>
    /// Colour for DXF. RGB colours equal to a palette entry are written as that index (readable everywhere);
    /// others as true colour, or — when <paramref name="allowTrueColor"/> is false (R2000) — as the nearest index,
    /// in which case <paramref name="approximated"/> is set.
    /// </summary>
    public static Color FromColor(CadColor c, bool allowTrueColor, out bool approximated)
    {
        approximated = false;
        switch (c.Kind)
        {
            case CadColorKind.ByLayer:
                return Color.ByLayer;
            case CadColorKind.ByBlock:
                return Color.ByBlock;
            case CadColorKind.Foreground:
                return new Color(ForegroundIndex);
        }

        var index = Color.ApproxIndex(c.R, c.G, c.B);
        var candidate = new Color(index);
        if (candidate.R == c.R && candidate.G == c.G && candidate.B == c.B && index != ForegroundIndex)
        {
            return candidate;
        }

        if (allowTrueColor)
        {
            return new Color(c.R, c.G, c.B);
        }

        approximated = true;
        return candidate;
    }

    /// <summary>Layer lineweight in mm, or null for the default weight.</summary>
    public static double? ToLineWeight(LineWeightType w) => (short)w >= 0 ? (short)w / 100.0 : null;

    /// <summary>Nearest standard DXF lineweight; <paramref name="rounded"/> is set when it differs from the value.</summary>
    public static LineWeightType FromLineWeight(double? mm, out bool rounded)
    {
        rounded = false;
        if (mm is not { } value)
        {
            return LineWeightType.Default;
        }

        var hundredths = value * 100;
        var best = Enum.GetValues<LineWeightType>().Where(v => (short)v >= 0).MinBy(v => Math.Abs((short)v - hundredths));
        rounded = Math.Abs((short)best - hundredths) > 1e-9;
        return best;
    }
}
