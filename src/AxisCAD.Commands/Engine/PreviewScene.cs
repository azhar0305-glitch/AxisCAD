using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands;

/// <summary>
/// Transient preview geometry produced by the active command. Never enters the document, history,
/// spatial index or files.
/// </summary>
public sealed class PreviewScene
{
    public static PreviewScene Empty { get; } = new();

    public List<Entity> Entities { get; } = [];

    /// <summary>Construction/rubber-band guides drawn dashed.</summary>
    public List<(Point2 From, Point2 To)> Guides { get; } = [];

    public bool IsEmpty => Entities.Count == 0 && Guides.Count == 0;
}
