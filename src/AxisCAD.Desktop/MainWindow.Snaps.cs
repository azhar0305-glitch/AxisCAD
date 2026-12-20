using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AxisCAD.Commands.Input;
using WpfPath = System.Windows.Shapes.Path;

namespace AxisCAD.Desktop;

/// <summary>
/// The object snap checklist on the OSNAP status button (D-043): right-click, Shift+F10 or the menu key opens it. Each
/// entry shows the marker drawn on the canvas for that snap, and its tick always matches the running modes.
/// </summary>
public partial class MainWindow
{
    private readonly SnapMemory _snapMemory = new();

    /// <summary>Menu order, with an icon in the style of the on-canvas marker (16 × 16 stroke paths).</summary>
    private static readonly (ObjectSnapModes Mode, string Label, string Icon)[] SnapMenuEntries =
    [
        (ObjectSnapModes.Endpoint, "Endpoint", "M3,3 H13 V13 H3 Z"),
        (ObjectSnapModes.Midpoint, "Midpoint", "M8,2 L14,13 H2 Z"),
        (ObjectSnapModes.Center, "Centre", "M2,8 A6,6 0 1 0 14,8 A6,6 0 1 0 2,8"),
        (ObjectSnapModes.GeometricCenter, "Geometric centre", "M3,3 H13 V13 H3 Z M7,8 H9"),
        (ObjectSnapModes.Node, "Node", "M3,3 L13,13 M3,13 L13,3 M2,8 A6,6 0 1 0 14,8 A6,6 0 1 0 2,8"),
        (ObjectSnapModes.Quadrant, "Quadrant", "M8,2 L14,8 L8,14 L2,8 Z"),
        (ObjectSnapModes.Intersection, "Intersection", "M3,3 L13,13 M3,13 L13,3"),
        (ObjectSnapModes.Extension, "Extension", "M1,8 H7 M10,8 H11 M13,8 H14"),
        (ObjectSnapModes.Insertion, "Insertion", "M2,2 H10 V10 H2 Z M6,6 H14 V14 H6 Z"),
        (ObjectSnapModes.Perpendicular, "Perpendicular", "M2,14 H14 M2,14 V2 M2,8 H8 V14"),
        (ObjectSnapModes.Tangent, "Tangent", "M3,10 A5,5 0 1 0 13,10 A5,5 0 1 0 3,10 M1,4 H15"),
        (ObjectSnapModes.Nearest, "Nearest", "M2,2 H14 L2,14 H14 Z"),
        (ObjectSnapModes.ApparentIntersection, "Apparent intersection", "M2,2 H14 V14 H2 Z M5,5 L11,11 M5,11 L11,5"),
        (ObjectSnapModes.Parallel, "Parallel", "M2,11 L8,2 M8,14 L14,5"),
    ];

    private void BuildSnapMenu()
    {
        var menu = new ContextMenu();
        AutomationProperties.SetName(menu, "Object snap modes");
        foreach (var (mode, label, icon) in SnapMenuEntries)
        {
            var item = new MenuItem
            {
                Header = label,
                IsCheckable = true,
                StaysOpenOnClick = true,
                Tag = mode,
                Icon = SnapIcon(icon),
            };
            AutomationProperties.SetName(item, $"Snap {label}");
            item.Click += (_, _) => SetSnapMode(mode, item.IsChecked);
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var all = new MenuItem { Header = "Turn all on" };
        all.Click += (_, _) => SetAllSnapModes(ObjectSnapModes.All);
        var none = new MenuItem { Header = "Turn all off" };
        none.Click += (_, _) => SetAllSnapModes(ObjectSnapModes.None);
        menu.Items.Add(all);
        menu.Items.Add(none);
        menu.Opened += (_, _) => SyncSnapMenu(menu);
        OsnapToggle.ContextMenu = menu;
    }

    private static WpfPath SnapIcon(string data)
    {
        var path = new WpfPath
        {
            Data = System.Windows.Media.Geometry.Parse(data),
            StrokeThickness = 1.3,
            Width = 16,
            Height = 16,
            Stretch = Stretch.None,
            StrokeLineJoin = PenLineJoin.Round,
            SnapsToDevicePixels = false,
        };
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextBrush");
        return path;
    }

    private void SyncSnapMenu(ContextMenu menu)
    {
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag is ObjectSnapModes mode)
            {
                item.IsChecked = (_drafting.Modes & mode) != 0;
            }
        }
    }

    private void SetSnapMode(ObjectSnapModes mode, bool on)
    {
        _drafting.Modes = on ? _drafting.Modes | mode : _drafting.Modes & ~mode;
        if (on)
        {
            _drafting.ObjectSnap = true; // choosing a snap means snapping is wanted
        }

        SetStatus($"Object snap modes: {Commands.Edit.OsnapCommand.Describe(_drafting.Modes)}.");
    }

    private void SetAllSnapModes(ObjectSnapModes modes)
    {
        _drafting.Modes = modes;
        if (modes != ObjectSnapModes.None)
        {
            _drafting.ObjectSnap = true;
        }

        if (OsnapToggle.ContextMenu is { } menu)
        {
            SyncSnapMenu(menu);
        }

        SetStatus($"Object snap modes: {Commands.Edit.OsnapCommand.Describe(_drafting.Modes)}.");
    }
}
