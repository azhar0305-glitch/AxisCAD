using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AxisCAD.Desktop;

/// <summary>
/// F6 and Shift+F6 move keyboard focus between the window's areas, top to bottom (D-056), and the area's name is
/// announced. Hidden areas (a collapsed toolbar, a closed properties panel) are skipped.
/// </summary>
public partial class MainWindow
{
    private (string Name, FrameworkElement Area)[] FocusAreas =>
    [
        ("Quick access and toolbar tabs", TopBar),
        ("Toolbar", RibbonBody),
        ("Open drawings", TabStrip),
        ("Drawing", Canvas),
        ("Command line", CommandPanel),
        ("Properties", PropertiesPanel),
        ("Layers", LayersPanel),
        ("Model and layouts", LayoutTabs),
        ("Status bar", StatusBar),
    ];

    /// <summary>Moves focus to the next (or previous) area that can take it. Returns false when none can.</summary>
    private bool FocusNextArea(bool backwards)
    {
        var areas = FocusAreas;
        var current = CurrentAreaIndex(areas);
        for (var step = 1; step <= areas.Length; step++)
        {
            var index = ((current + (backwards ? -step : step)) % areas.Length + areas.Length) % areas.Length;
            if (AreaTarget(areas[index].Area) is { } target && target.Focus())
            {
                Announce(areas[index].Name);
                return true;
            }
        }

        return false;
    }

    /// <summary>The area holding keyboard focus; the drawing when focus is elsewhere (a splitter, nothing).</summary>
    private int CurrentAreaIndex((string Name, FrameworkElement Area)[] areas)
    {
        if (Keyboard.FocusedElement is DependencyObject focused)
        {
            for (var i = 0; i < areas.Length; i++)
            {
                if (ReferenceEquals(areas[i].Area, focused) || areas[i].Area.IsAncestorOf(focused))
                {
                    return i;
                }
            }
        }

        return Array.FindIndex(areas, a => ReferenceEquals(a.Area, Canvas));
    }

    /// <summary>Where focus lands in an area: the command line's input, the highlighted layer, or the first Tab stop.</summary>
    private UIElement? AreaTarget(FrameworkElement area)
    {
        if (!area.IsVisible)
        {
            return null;
        }

        if (ReferenceEquals(area, CommandPanel))
        {
            return CommandInput;
        }

        if (ReferenceEquals(area, LayersPanel) && LayerList.SelectedItem is ListBoxItem { IsVisible: true } layer)
        {
            return layer;
        }

        // Drawing and layout tabs: the open one, whose name ends in ", active".
        return ActiveTab(area) ?? FirstTabStop(area);
    }

    private static UIElement? ActiveTab(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button { IsVisible: true } tab && AutomationProperties.GetName(tab).EndsWith(", active", StringComparison.Ordinal))
            {
                return tab;
            }

            if (ActiveTab(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The first visible, enabled Tab stop in visual order.</summary>
    internal static UIElement? FirstTabStop(DependencyObject root)
    {
        if (root is UIElement element)
        {
            if (!element.IsVisible)
            {
                return null;
            }

            if (IsStop(element))
            {
                return element;
            }
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FirstTabStop(VisualTreeHelper.GetChild(root, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static bool IsStop(UIElement element) =>
        element.Focusable && element.IsEnabled && KeyboardNavigation.GetIsTabStop(element);
}
