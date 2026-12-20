using AxisCAD.Geometry;

namespace AxisCAD.Commands;

/// <summary>View operations a command may request. Implemented by the desktop canvas; never mutates the model.</summary>
public interface IViewController
{
    void ZoomExtents();

    void ZoomWindow(Point2 corner1, Point2 corner2);

    void ZoomFactor(double factor);

    /// <summary>Moves the view so the drawing appears displaced by <paramref name="delta"/> (drawing units).</summary>
    void Pan(Vector2 delta);

    /// <summary>Restores the previous view; false when there is none.</summary>
    bool ZoomPrevious();
}
