using System.Windows;
using System.Windows.Threading;
using AxisCAD.Commands;
using AxisCAD.Commands.Inquiry;
using AxisCAD.Model;
using AxisCAD.Rendering;

namespace AxisCAD.Desktop;

/// <summary>
/// The drawing for screen readers (D-057): the canvas lists the objects in view as UI Automation items with plain
/// descriptions, gives a summary as its help text, and lets an item be selected; selection changes are announced.
/// </summary>
public partial class MainWindow : IDrawingReader
{
    /// <summary>Added round each item's extent so flat objects still have a rectangle a screen reader can show.</summary>
    private const double ItemMarginDips = 3;

    private DispatcherTimer? _automationTimer;
    private DrawingState? _automationState;
    private ViewTransform _automationView;

    private void StartDrawingReader()
    {
        Canvas.Reader = this;
        _automationTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
        _automationTimer.Tick += (_, _) =>
        {
            _automationTimer.Stop();
            Canvas.InvalidateAutomation();
        };
    }

    /// <summary>Called on every paint: tells UI Automation about a new drawing state or view, once things settle.</summary>
    private void NoteDrawingShown()
    {
        if (!ReferenceEquals(_automationState, _document.State) || _automationView != _view)
        {
            _automationState = _document.State;
            _automationView = _view;
            ScheduleAutomationRefresh();
        }
    }

    private void ScheduleAutomationRefresh()
    {
        if (_automationTimer is { } timer)
        {
            timer.Stop();
            timer.Start();
        }
    }

    /// <summary>Announces a new selection; an emptied one is announced only when the user clears it (Esc).</summary>
    private void AnnounceSelection()
    {
        if (Selection.Count > 0)
        {
            Announce(ObjectDescriptions.Selection(_document.State, Selection.Items));
        }
    }

    public IReadOnlyList<EntityId> ObjectsInView(int max, out int inView)
    {
        var state = _document.State;
        var visible = _view.VisibleWorld;
        var listed = new List<EntityId>(Math.Min(max, 64));
        inView = 0;
        foreach (var id in state.ActiveOrder)
        {
            if (!state.Entities.TryGetValue(id, out var entity) || state.FindLayer(entity.LayerId) is not { IsDisplayed: true })
            {
                continue;
            }

            var bounds = entity.Bounds;
            if (bounds.IsEmpty || !bounds.Intersects(visible))
            {
                continue;
            }

            inView++;
            if (listed.Count < max)
            {
                listed.Add(id);
            }
        }

        return listed;
    }

    public string? Describe(EntityId id) =>
        _document.State.Entities.TryGetValue(id, out var entity) ? ObjectDescriptions.Describe(_document.State, entity) : null;

    public string Summary()
    {
        var listed = ObjectsInView(DrawingCanvas.MaxListedObjects, out var inView).Count;
        return ObjectDescriptions.Summary(_document.State, inView, listed, Selection.Count)
            + " Each object in view is an item inside the drawing; select one to work on it.";
    }

    public Rect CanvasBounds(EntityId id)
    {
        if (!_document.State.Entities.TryGetValue(id, out var entity) || entity.Bounds is not { IsEmpty: false } b)
        {
            return Rect.Empty;
        }

        var a = _view.WorldToScreen(new Geometry.Point2(b.MinX, b.MinY));
        var c = _view.WorldToScreen(new Geometry.Point2(b.MaxX, b.MaxY));
        var rect = new Rect(new Point(a.X, a.Y), new Point(c.X, c.Y));

        // A horizontal or vertical line (or a point) has no area, and UI Automation treats that as no rectangle at all.
        rect.Inflate(ItemMarginDips, ItemMarginDips);
        return rect;
    }

    public IReadOnlyList<EntityId> Selected => Selection.Items;

    public bool ChangeSelection(EntityId id, SelectionChange change)
    {
        var state = _document.State;
        if (!_engine.IsIdle)
        {
            Announce("Finish or cancel the current command before selecting objects this way.", urgent: true);
            return false;
        }

        if (!state.Entities.TryGetValue(id, out var entity) || !SelectionSet.IsSelectable(state, entity))
        {
            Announce("That object cannot be selected: its layer is locked, hidden or frozen.", urgent: true);
            return false;
        }

        switch (change)
        {
            case SelectionChange.Replace:
                Selection.Clear();
                Selection.Add([id]);
                break;
            case SelectionChange.Add:
                Selection.Add([id]);
                break;
            default:
                Selection.Remove([id]);
                break;
        }

        return true;
    }
}
