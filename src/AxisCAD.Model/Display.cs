using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// One drawable piece of an entity in model coordinates, with the colour and layer that apply to it (for block
/// inserts these are already resolved for layer 0 and ByBlock). Renderers and plotters draw these; they are
/// never persisted.
/// </summary>
public abstract record DisplayPart(CadColor Color, LayerId Layer)
{
    /// <summary>The transparency of the object inside a block the part comes from, when it has its own (D-048); null: the drawn object's.</summary>
    public int? Transparency { get; init; }
}

/// <summary>An open or closed polyline stroke.</summary>
public sealed record StrokePart(IReadOnlyList<Point2> Points, bool Closed, CadColor Color, LayerId Layer) : DisplayPart(Color, Layer);

/// <summary>
/// A curve primitive stroke, drawn in its layer's linetype unless <paramref name="IgnoreLinetype"/> (dimension
/// graphics are always continuous). Consecutive connected parts of one entity continue the dash pattern.
/// </summary>
public sealed record CurvePart(Curve2 Curve, CadColor Color, LayerId Layer, bool IgnoreLinetype = false) : DisplayPart(Color, Layer);

/// <summary>A filled region: the loops are combined even-odd, so inner loops are holes.</summary>
public sealed record FillPart(IReadOnlyList<Loop2> Loops, CadColor Color, LayerId Layer) : DisplayPart(Color, Layer)
{
    /// <summary>When set, the fill blends from <see cref="DisplayPart.Color"/> to the gradient's end colour (D-050).</summary>
    public FillGradient? Gradient { get; init; }
}

/// <summary>How a gradient fill blends.</summary>
public enum GradientShape
{
    /// <summary>From the start colour at <see cref="FillGradient.From"/> to the end colour at <see cref="FillGradient.To"/>.</summary>
    Linear,

    /// <summary>The start colour at both ends, the end colour along the middle, like light on a cylinder.</summary>
    Cylinder,

    /// <summary>The end colour at <see cref="FillGradient.From"/> (the centre) out to the start colour at the radius |To − From|.</summary>
    Radial,
}

/// <summary>A gradient's shape, end colour and axis in model coordinates.</summary>
public sealed record FillGradient(GradientShape Shape, CadColor EndColor, Point2 From, Point2 To);

/// <summary>
/// An attached image (D-051) drawn into the parallelogram with lower-left corner <paramref name="Origin"/>, bottom edge
/// <paramref name="U"/> and left edge <paramref name="V"/>. <paramref name="Path"/> is the path stored in the drawing;
/// renderers resolve and load it themselves.
/// </summary>
public sealed record ImagePart(string Path, Point2 Origin, Vector2 U, Vector2 V, LayerId Layer) : DisplayPart(CadColor.ByLayer, Layer);

/// <summary>A point marker.</summary>
public sealed record PointPart(Point2 Location, CadColor Color, LayerId Layer) : DisplayPart(Color, Layer);

/// <summary>An area that hides what was drawn before it: filled with the background on screen and paper white in plots (wipeouts).</summary>
public sealed record MaskPart(Loop2 Loop, LayerId Layer) : DisplayPart(CadColor.ByLayer, Layer);
