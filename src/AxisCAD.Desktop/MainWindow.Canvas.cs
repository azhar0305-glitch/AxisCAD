using System.Globalization;
using System.Windows;
using System.Windows.Input;
using AxisCAD.Commands;
using AxisCAD.Commands.Edit;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Rendering;
using SkiaSharp;
using SkiaSharp.Views.Desktop;

namespace AxisCAD.Desktop;

/// <summary>Canvas: view transform, pointer input, selection rubber band and Skia rendering.</summary>
public partial class MainWindow : IViewController
{
    private const double PickboxDips = 8;
    private const double DragThresholdDips = 4;
    private const int MaxViewHistory = 50;

    /// <summary>Object snap and polar tracking reach, in DIPs (converted to drawing units at the current zoom).</summary>
    private const double ApertureDips = 10;
    private const double GripDips = 8;

    private readonly SceneRenderer _renderer = new();
    private Stack<ViewTransform> _viewHistory = new(); // the active session's
    private ViewTransform _view = ViewTransform.Default(1, 1);
    private bool _viewInitialized;
    private ScreenPoint? _cursorScreen;
    private Point2 _cursorWorld;
    private CursorResolution _cursorResolution = new(default);
    private bool _panning;
    private Point _panLast;
    private ScreenPoint? _windowStart;
    private bool _windowDragged;
    private string? _renderError;

    // ---------------------------------------------------------------- IViewController

    public void ZoomExtents()
    {
        PushView();
        FitSpace();
        AfterViewChange();
    }

    public void ZoomWindow(Point2 corner1, Point2 corner2)
    {
        PushView();
        _view = _view.Fit(Bounds2.FromPoints(corner1, corner2), 0, CommandOverlayHeight);
        AfterViewChange();
    }

    public void ZoomFactor(double factor)
    {
        PushView();
        _view = _view.ZoomAt(new ScreenPoint(_view.Width / 2, _view.Height / 2), factor);
        AfterViewChange();
    }

    public void Pan(Vector2 delta)
    {
        PushView();
        _view = _view with { CenterX = _view.CenterX - delta.X, CenterY = _view.CenterY - delta.Y };
        AfterViewChange();
    }

    public bool ZoomPrevious()
    {
        if (_viewHistory.Count == 0)
        {
            return false;
        }

        _view = _viewHistory.Pop().WithViewport(_view.Width, _view.Height);
        AfterViewChange();
        return true;
    }

    private void PushView()
    {
        _viewHistory.Push(_view);
        if (_viewHistory.Count > MaxViewHistory)
        {
            var keep = _viewHistory.Take(MaxViewHistory).Reverse().ToList();
            _viewHistory.Clear();
            foreach (var v in keep)
            {
                _viewHistory.Push(v);
            }
        }
    }

    private void AfterViewChange()
    {
        UpdateCursorWorld();
        RefreshZoomText();
        InvalidateCanvas();
    }

    /// <summary>Initial framing for an empty drawing, sized to the units (e.g. 1 m in mm, 20 ft in feet).</summary>
    private void FitDefaultArea()
    {
        if (_active?.HomeArea is { } home)
        {
            _view = _view.Fit(home, 0.05, CommandOverlayHeight);
            return;
        }

        var extent = _document.State.Units switch
        {
            LengthUnit.Millimeter => 1000.0,
            LengthUnit.Centimeter => 100.0,
            LengthUnit.Meter => 10.0,
            LengthUnit.Inch => 240.0,
            LengthUnit.Foot => 20.0,
            _ => 100.0,
        };
        _view = _view.Fit(new Bounds2(-extent * 0.1, -extent * 0.1, extent, extent * 0.6), 0.02, CommandOverlayHeight);
    }

    private void OnZoomExtents(object sender, RoutedEventArgs e) => ZoomExtents();

    // ---------------------------------------------------------------- pointer input

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _view = _view.WithViewport(e.NewSize.Width, e.NewSize.Height);
        if (!_viewInitialized && e.NewSize.Width > 1)
        {
            FitSpace();
            _viewInitialized = true;
        }

        RefreshZoomText();
        InvalidateCanvas();
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(Canvas);
        if (_panning)
        {
            _view = _view.Pan(pos.X - _panLast.X, pos.Y - _panLast.Y);
            _panLast = pos;
        }

        _cursorScreen = new ScreenPoint(pos.X, pos.Y);
        if (_windowStart is { } start && !_windowDragged
            && Math.Abs(pos.X - start.X) + Math.Abs(pos.Y - start.Y) > DragThresholdDips)
        {
            _windowDragged = true;
        }

        UpdateCursorWorld();
        InvalidateCanvas();
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        Canvas.Focus();
        var pos = e.GetPosition(Canvas);
        _cursorScreen = new ScreenPoint(pos.X, pos.Y);
        UpdateCursorWorld();

        if (e.ChangedButton == MouseButton.Middle)
        {
            if (e.ClickCount == 2)
            {
                ZoomExtents();
            }
            else
            {
                _panning = true;
                _panLast = pos;
                Canvas.CaptureMouse();
            }

            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        var prompt = _engine.Prompt;
        if (_engine.IsIdle && Selection.Count > 0 && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            var grips = Grips.ForSelection(_document.State, Selection.Items);
            var hit = Grips.HitTest(grips, _view.ScreenToWorld(_cursorScreen.Value), _view.DipsToWorld((GripDips / 2) + 1), _document.Tolerance.Linear);
            if (hit.Count > 0)
            {
                _engine.Run(new GripEditCommand(hit));
                e.Handled = true;
                return;
            }
        }

        if (!_engine.IsIdle && prompt.Has(PromptInput.Point) && !prompt.Has(PromptInput.Selection))
        {
            _engine.SubmitPoint(_cursorWorld);
        }
        else if (_engine.IsIdle || prompt.Has(PromptInput.Selection))
        {
            _windowStart = _cursorScreen;
            _windowDragged = false;
            Canvas.CaptureMouse();
        }

        e.Handled = true;
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(Canvas);
        if (e.ChangedButton == MouseButton.Middle && _panning)
        {
            _panning = false;
            Canvas.ReleaseMouseCapture();
            RefreshZoomText();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left || _windowStart is not { } start)
        {
            return;
        }

        _windowStart = null;
        Canvas.ReleaseMouseCapture();
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var state = _document.State;
        if (_windowDragged)
        {
            var a = _view.ScreenToWorld(start);
            var b = _view.ScreenToWorld(new ScreenPoint(pos.X, pos.Y));
            var crossing = pos.X < start.X; // right-to-left
            var ids = WithGroups(state, SelectionSet.WindowSelect(state, Bounds2.FromPoints(a, b), crossing, _document.Tolerance));
            if (shift)
            {
                Selection.Remove(ids);
            }
            else
            {
                Selection.Add(ids);
            }
        }
        else
        {
            var world = _view.ScreenToWorld(start);
            var hit = SelectionSet.HitTest(state, world, _view.DipsToWorld(PickboxDips / 2));
            if (hit is not null)
            {
                if (shift)
                {
                    Selection.Remove(WithGroups(state, [hit.Id]));
                }
                else
                {
                    Selection.Add(WithGroups(state, [hit.Id]));
                }
            }
            else if (!shift)
            {
                Selection.Clear();
            }
        }

        _windowDragged = false;
        InvalidateCanvas();
        e.Handled = true;
    }

    private bool CancelWindowSelection()
    {
        if (_windowStart is null)
        {
            return false;
        }

        _windowStart = null;
        _windowDragged = false;
        Canvas.ReleaseMouseCapture();
        InvalidateCanvas();
        return true;
    }

    private void OnCanvasMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var pos = e.GetPosition(Canvas);
        _view = _view.ZoomAt(new ScreenPoint(pos.X, pos.Y), Math.Pow(1.2, e.Delta / 120.0));
        _cursorScreen = new ScreenPoint(pos.X, pos.Y);
        AfterViewChange();
        e.Handled = true;
    }

    private void OnCanvasMouseLeave(object sender, MouseEventArgs e)
    {
        if (!_panning && _windowStart is null)
        {
            _cursorScreen = null;
            CoordinateText.Text = string.Empty;
            RefreshDynamicInput();
            InvalidateCanvas();
        }
    }

    /// <summary>Maps the pointer to drawing units and applies ORTHO/snap when a point is being requested.</summary>
    /// <summary>The canvas theme, with the user's crosshair colour if one is set (D-060).</summary>
    private RenderTheme CanvasTheme()
    {
        var theme = _dark ? RenderTheme.Dark : RenderTheme.Light;
        return _drafting.CrosshairColor is { } c ? theme with { Crosshair = new SKColor(c.R, c.G, c.B) } : theme;
    }

    private void UpdateCursorWorld()
    {
        if (_cursorScreen is not { } s)
        {
            return;
        }

        var raw = _view.ScreenToWorld(s);
        _engine.PickRadius = _view.DipsToWorld(PickboxDips / 2);
        var prompt = _engine.IsIdle ? Prompt.Idle : _engine.Prompt;
        if (!prompt.Has(PromptInput.Point) || prompt.Has(PromptInput.Pick))
        {
            _snapMemory.Clear(); // picked-up curves and tracked points belong to the point being asked for
        }
        _cursorResolution = CursorResolver.Resolve(_document.State, raw, prompt, _drafting, _view.DipsToWorld(ApertureDips), _document.Tolerance,
            _snapMemory, Environment.TickCount64);
        _cursorWorld = _cursorResolution.Point;
        _engine.Cursor = _cursorWorld;
        _engine.DistanceOrigin = _cursorResolution.DistanceFrom;

        var f = LengthFormatter.For(_document.State);
        CoordinateText.Text = $"X {f.Format(_cursorWorld.X)}   Y {f.Format(_cursorWorld.Y)}";
        var aid = _cursorResolution switch
        {
            { Snap: { } snap } => snap.Label + "   ",
            { IsObjectTracking: true, Guides.Count: > 1 } => "Tracking crossing   ",
            { IsObjectTracking: true, TrackingAngle: { } angle } => $"Tracking {LengthFormatter.FormatAngle(angle, 0)}   ",
            { TrackingAngle: { } angle } => $"Polar {LengthFormatter.FormatAngle(angle, 0)}   ",
            _ => string.Empty,
        };
        CursorInfoText.Text = aid + (_engine.DescribeCursor(_cursorWorld) ?? string.Empty);
        RefreshDynamicInput();
    }

    /// <summary>
    /// Dynamic input (D-048): beside the pointer, the prompt and either what is being typed on the command line or,
    /// for a point, its distance and angle from the point it is measured from (else its coordinates). Display only:
    /// typing still goes to the command line, so both always show the same input.
    /// </summary>
    private void RefreshDynamicInput()
    {
        var typed = CommandInput.Text;
        if (!_drafting.DynamicInput || _cursorScreen is not { } s || _panning || _windowStart is not null || (_engine.IsIdle && typed.Length == 0))
        {
            DynamicInputPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var prompt = _engine.Prompt;
        DynamicPromptText.Text = _engine.IsIdle ? "Command" : prompt.Display.TrimEnd(':');
        var f = LengthFormatter.For(_document.State);
        string value;
        if (typed.Length > 0)
        {
            value = typed;
        }
        else if (prompt.Has(PromptInput.Point) && !prompt.Has(PromptInput.Pick) && (_cursorResolution.DistanceFrom ?? prompt.Anchor) is { } from)
        {
            var d = _cursorWorld - from;
            value = d.Length > 0 ? $"{f.Format(d.Length)}  <  {LengthFormatter.FormatAngle(d.Angle)}" : f.Format(0);
        }
        else if (prompt.Has(PromptInput.Point) && !prompt.Has(PromptInput.Pick))
        {
            value = $"{f.Format(_cursorWorld.X)}, {f.Format(_cursorWorld.Y)}";
        }
        else
        {
            value = string.Empty;
        }

        DynamicValueText.Text = value;
        DynamicValueText.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DynamicInputPanel.Visibility = Visibility.Visible;

        // Below-right of the pointer, flipped to stay inside the drawing area.
        const double Gap = 18;
        DynamicInputPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = DynamicInputPanel.DesiredSize;
        var x = s.X + Gap + size.Width > Canvas.ActualWidth ? s.X - Gap - size.Width : s.X + Gap;
        var y = s.Y + Gap + size.Height > Canvas.ActualHeight ? s.Y - Gap - size.Height : s.Y + Gap;
        DynamicInputOffset.X = Math.Max(0, x);
        DynamicInputOffset.Y = Math.Max(0, y);
    }

    private static SnapMarkerShape MarkerShape(ObjectSnapModes kind) => kind switch
    {
        ObjectSnapModes.Endpoint => SnapMarkerShape.Square,
        ObjectSnapModes.Midpoint => SnapMarkerShape.Triangle,
        ObjectSnapModes.Center => SnapMarkerShape.Circle,
        ObjectSnapModes.Quadrant => SnapMarkerShape.Diamond,
        ObjectSnapModes.Intersection => SnapMarkerShape.Cross,
        ObjectSnapModes.Perpendicular => SnapMarkerShape.Perpendicular,
        ObjectSnapModes.Nearest => SnapMarkerShape.Hourglass,
        ObjectSnapModes.Tangent => SnapMarkerShape.CircleTangent,
        ObjectSnapModes.Insertion => SnapMarkerShape.Insertion,
        ObjectSnapModes.GeometricCenter => SnapMarkerShape.SquareDot,
        ObjectSnapModes.ApparentIntersection => SnapMarkerShape.SquareCross,
        ObjectSnapModes.Extension => SnapMarkerShape.Extension,
        ObjectSnapModes.Parallel => SnapMarkerShape.Parallel,
        _ => SnapMarkerShape.CircleCross,
    };

    private void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        // Right-click never completes geometry by itself; Enter is an explicit menu choice.
        MenuEnter.IsEnabled = !_engine.IsIdle;
        MenuCancel.IsEnabled = !_engine.IsIdle;
        MenuUndo.IsEnabled = _document.CanUndo;
        MenuRedo.IsEnabled = _document.CanRedo;
        MenuErase.IsEnabled = Selection.Count > 0;
    }

    private void OnMenuEnter(object sender, RoutedEventArgs e) => _engine.Enter();

    private void OnMenuCancel(object sender, RoutedEventArgs e) => _engine.Cancel();

    // ---------------------------------------------------------------- rendering

    private void InvalidateCanvas() => Canvas.InvalidateVisual();

    private void RefreshZoomText()
    {
        var unit = UnitConversion.Abbreviation(_document.State.ActiveUnits);
        ZoomText.Text = string.Create(CultureInfo.InvariantCulture, $"{_view.Scale:G4} DIP/{unit}");
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var width = Canvas.ActualWidth;
        var height = Canvas.ActualHeight;
        if (width < 1 || height < 1)
        {
            return;
        }

        if (Math.Abs(_view.Width - width) > 0.5 || Math.Abs(_view.Height - height) > 0.5)
        {
            _view = _view.WithViewport(width, height);
        }

        NoteDrawingShown();
        try
        {
            var preview = _cursorScreen is not null ? _engine.BuildPreview(_cursorWorld) : PreviewScene.Empty;
            var prompt = _engine.Prompt;
            SelectionWindow? window = _windowStart is { } ws && _windowDragged && _cursorScreen is { } cs
                ? new SelectionWindow(ws, cs, cs.X < ws.X)
                : null;
            var grips = _engine.IsIdle || _engine.Active is GripEditCommand
                ? Grips.ForSelection(_document.State, Selection.Items).Select(g => g.Position).Distinct().ToList()
                : [];
            int? hotGrip = _engine.Active is GripEditCommand grip ? grips.IndexOf(grip.HotPoint) : null;
            var frame = new RenderFrame
            {
                View = _view,
                DpiScale = (float)(e.Info.Width / width), // actual pixel surface vs DIP size
                State = _document.State,
                Theme = CanvasTheme(),
                Selected = Selection.Items.ToHashSet(),
                PreviewEntities = preview.Entities,
                PreviewGuides = preview.Guides,
                Cursor = _cursorScreen is not null ? _view.WorldToScreen(_cursorWorld) : null,
                CrosshairSizePercent = _drafting.CrosshairSizePercent,
                ShowAxisIcon = _drafting.ShowAxisIcon,
                ShowPickbox = _engine.IsIdle || prompt.Has(PromptInput.Selection) || prompt.Has(PromptInput.Pick),
                PickboxDips = PickboxDips,
                ShowGrid = _drafting.Grid,
                ShowLineweights = _showLineweights,
                ShowConstraints = _drafting.ShowConstraints,
                FormatConstraintValue = (value, angle) => angle ? LengthFormatter.FormatAngle(value, 2) : LengthFormatter.For(_document.State).Format(value),
                Grips = grips,
                HotGrip = hotGrip is >= 0 ? hotGrip : null,
                GripDips = GripDips,
                Window = window,
                Snap = _cursorScreen is not null && _cursorResolution.Snap is { } snap ? new SnapMarker(snap.Point, MarkerShape(snap.Kind)) : null,
                TrackingRays = _cursorScreen is null ? []
                    : _cursorResolution.Guides.Count > 0 ? _cursorResolution.Guides
                    : _cursorResolution.TrackingOrigin is { } origin ? [(origin, _cursorWorld)] : [],
                TrackedPoints = _drafting.ObjectTracking ? _snapMemory.Tracked.ToList() : [],
                IsometricAxes = _drafting.ActiveIsoPlane is { } plane ? Isometric.Axes(plane) : null,
            };
            _images.BaseDirectory = DrawingFolder(_active);
            _renderer.Images ??= _images;
            _renderer.Render(e.Surface.Canvas, frame);
            _renderError = null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // Report once per distinct failure instead of crashing the UI thread mid-render.
            if (_renderError != ex.Message)
            {
                _renderError = ex.Message;
                AppLog.Write("render-failed", ex);
                StatusMessage.Text = "Drawing could not be displayed: " + ex.Message;
            }
        }
    }
}
