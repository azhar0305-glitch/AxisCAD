using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using AxisCAD.Model;
using SkiaSharp.Views.WPF;

namespace AxisCAD.Desktop;

/// <summary>What the drawing shows, for UI Automation (D-057). The window provides it; the canvas only asks.</summary>
public interface IDrawingReader
{
    /// <summary>Objects in view, in draw order, at most <paramref name="max"/>; <paramref name="inView"/> counts them all.</summary>
    IReadOnlyList<EntityId> ObjectsInView(int max, out int inView);

    /// <summary>The object's description, or null when it no longer exists.</summary>
    string? Describe(EntityId id);

    /// <summary>The drawing summary given as the canvas's help text.</summary>
    string Summary();

    /// <summary>The object's extent on the canvas, in canvas DIPs (empty when it has none or no longer exists).</summary>
    Rect CanvasBounds(EntityId id);

    IReadOnlyList<EntityId> Selected { get; }

    /// <summary>Changes the selection as a click would; false (with a message) when that is not possible now.</summary>
    bool ChangeSelection(EntityId id, SelectionChange change);
}

public enum SelectionChange
{
    Replace,
    Add,
    Remove,
}

/// <summary>
/// The Skia drawing surface. Its UI Automation peer lets assistive technology find and focus the canvas (SKElement alone
/// has none), gives a summary of the drawing as help text, and lists the objects in view as selectable items (D-057).
/// </summary>
public sealed class DrawingCanvas : SKElement
{
    /// <summary>Items listed at once; more objects in view are counted in the summary. Keeps UI Automation responsive.</summary>
    public const int MaxListedObjects = 300;

    public IDrawingReader? Reader { get; set; }

    protected override AutomationPeer OnCreateAutomationPeer() => new DrawingCanvasAutomationPeer(this);

    /// <summary>Tells UI Automation clients that the objects, the view or the selection changed.</summary>
    public void InvalidateAutomation() => (UIElementAutomationPeer.FromElement(this) as DrawingCanvasAutomationPeer)?.Refresh();

    private sealed class DrawingCanvasAutomationPeer(DrawingCanvas owner) : FrameworkElementAutomationPeer(owner), ISelectionProvider
    {
        private Dictionary<EntityId, ObjectAutomationPeer> _objects = [];

        private IDrawingReader? Reader => owner.Reader;

        public void Refresh()
        {
            InvalidatePeer();
            if (ListenerExists(AutomationEvents.StructureChanged))
            {
                ResetChildrenCache();
            }
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

        protected override string GetClassNameCore() => nameof(DrawingCanvas);

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;

        protected override string GetHelpTextCore() => Reader?.Summary() ?? base.GetHelpTextCore();

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Selection && Reader is not null ? this : base.GetPattern(patternInterface);

        protected override List<AutomationPeer>? GetChildrenCore()
        {
            if (Reader is not { } reader)
            {
                return null;
            }

            var ids = reader.ObjectsInView(MaxListedObjects, out _);
            var next = new Dictionary<EntityId, ObjectAutomationPeer>(ids.Count);
            foreach (var id in ids)
            {
                // The same peer for the same object while it stays listed, so clients keep a stable element.
                next[id] = _objects.TryGetValue(id, out var peer) ? peer : new ObjectAutomationPeer(this, id);
            }

            _objects = next;
            return ids.Count == 0 ? null : [.. ids.Select(id => (AutomationPeer)next[id])];
        }

        internal IDrawingReader? ReaderForItems => Reader;

        internal DrawingCanvas Surface => owner;

        internal IRawElementProviderSimple Provider => ProviderFromPeer(this);

        // ---- ISelectionProvider
        public bool CanSelectMultiple => true;

        public bool IsSelectionRequired => false;

        public IRawElementProviderSimple[] GetSelection() =>
            Reader is { } reader
                ? [.. reader.Selected.Where(_objects.ContainsKey).Select(id => ProviderFromPeer(_objects[id]))]
                : [];
    }

    /// <summary>One object in view: its description as the name, its extent on screen, and selection.</summary>
    private sealed class ObjectAutomationPeer(DrawingCanvasAutomationPeer canvas, EntityId id) : AutomationPeer, ISelectionItemProvider
    {
        private IDrawingReader? Reader => canvas.ReaderForItems;

        protected override string GetNameCore() => Reader?.Describe(id) ?? "Removed object";

        protected override string GetAutomationIdCore() => "Object " + id;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

        protected override string GetLocalizedControlTypeCore() => "drawing object";

        protected override string GetClassNameCore() => "DrawingObject";

        protected override Rect GetBoundingRectangleCore()
        {
            var owner = canvas.Surface;
            if (Reader is not { } reader || PresentationSource.FromVisual(owner) is null || reader.CanvasBounds(id) is not { IsEmpty: false } r)
            {
                return Rect.Empty;
            }

            r.Intersect(new Rect(0, 0, owner.ActualWidth, owner.ActualHeight));
            if (r.IsEmpty)
            {
                return Rect.Empty;
            }

            return new Rect(owner.PointToScreen(r.TopLeft), owner.PointToScreen(r.BottomRight));
        }

        protected override bool IsOffscreenCore() => GetBoundingRectangleCore().IsEmpty;

        protected override Point GetClickablePointCore()
        {
            var r = GetBoundingRectangleCore();
            return r.IsEmpty ? new Point(double.NaN, double.NaN) : new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2));
        }

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.SelectionItem ? this : null;

        protected override List<AutomationPeer>? GetChildrenCore() => null;

        protected override string GetAcceleratorKeyCore() => string.Empty;

        protected override string GetAccessKeyCore() => string.Empty;

        protected override string GetHelpTextCore() => "Select it to work on it; the properties panel shows all its values.";

        protected override string GetItemStatusCore() => string.Empty;

        protected override string GetItemTypeCore() => string.Empty;

        protected override AutomationPeer? GetLabeledByCore() => null;

        protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;

        protected override bool HasKeyboardFocusCore() => false;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;

        protected override bool IsEnabledCore() => true;

        protected override bool IsKeyboardFocusableCore() => false;

        protected override bool IsPasswordCore() => false;

        protected override bool IsRequiredForFormCore() => false;

        protected override void SetFocusCore()
        {
        }

        // ---- ISelectionItemProvider
        public bool IsSelected => Reader?.Selected.Contains(id) == true;

        public IRawElementProviderSimple SelectionContainer => canvas.Provider;

        public void Select() => Change(SelectionChange.Replace);

        public void AddToSelection() => Change(SelectionChange.Add);

        public void RemoveFromSelection() => Change(SelectionChange.Remove);

        private void Change(SelectionChange change)
        {
            if (Reader is not { } reader || !reader.ChangeSelection(id, change))
            {
                throw new InvalidOperationException("This object cannot be selected now.");
            }
        }
    }
}
