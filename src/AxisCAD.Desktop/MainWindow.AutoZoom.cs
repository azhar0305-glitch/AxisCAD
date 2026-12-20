using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Rendering;

namespace AxisCAD.Desktop;

/// <summary>
/// Zoom to show new objects (D-062): when a command adds objects that are not wholly in view (a 3600 mm line drawn in
/// a 1 m view, a copy placed off screen), the view zooms out just enough to show them together with what was in view.
/// ZOOM Previous goes back. An option in OPTIONS turns it off.
/// </summary>
public partial class MainWindow
{
    private bool _zoomToNewObjects = true;

    private void ShowNewObjects(DocumentChangedEventArgs e)
    {
        if (!_zoomToNewObjects || e.Kind != DocumentChangeKind.Commit || e.Added.Count == 0 || _view.Width <= 1 || _view.Height <= 1)
        {
            return;
        }

        var added = Bounds2.Empty;
        var state = _document.State;
        foreach (var id in e.Added)
        {
            if (state.Entities.TryGetValue(id, out var entity) && IsFinite(entity.Bounds))
            {
                added = added.Union(entity.Bounds);
            }
        }

        var visible = VisibleAboveCommandLine();
        if (added.IsEmpty || visible.IsEmpty || visible.Contains(added))
        {
            return;
        }

        PushView();
        _view = _view.Fit(visible.Union(added), 0.05, CommandOverlayHeight);
        AfterViewChange();
        SetStatus("Zoomed out to show what was drawn outside the view. ZOOM P goes back; OPTIONS turns this off.");
    }

    /// <summary>The part of the drawing in view, without the strip behind the floating command line.</summary>
    private Bounds2 VisibleAboveCommandLine()
    {
        var bottom = Math.Max(0, _view.Height - CommandOverlayHeight);
        return Bounds2.FromPoints(_view.ScreenToWorld(new ScreenPoint(0, bottom)), _view.ScreenToWorld(new ScreenPoint(_view.Width, 0)));
    }

    private static bool IsFinite(Bounds2 b) =>
        !b.IsEmpty && double.IsFinite(b.MinX) && double.IsFinite(b.MinY) && double.IsFinite(b.MaxX) && double.IsFinite(b.MaxY);
}
