using System.Windows;

namespace AxisCAD.Desktop;

/// <summary>
/// Keeps windows inside the screen at high display scaling (UI-02): at 200 % on a 1920x1080 screen only about
/// 960x490 DIPs are free, less than some windows' designed sizes. Called after InitializeComponent, before the window is
/// shown, so the startup location (centre of owner/screen) is computed from the fitted size.
/// </summary>
public static class WindowFit
{
    /// <summary>Shrinks the window's size and minimum size so the whole window fits the work area.</summary>
    public static void ToWorkArea(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        // SystemParameters.WorkArea is the primary monitor's work area in DIPs; dialogs open over their owner, which on
        // a single-monitor machine is the same screen. On a second monitor Windows still keeps the title bar reachable.
        var area = SystemParameters.WorkArea;
        Fit(window, area.Width, area.Height);
    }

    /// <summary>The pure sizing rule, separated for testing: size and minimum size never exceed the available space.</summary>
    public static (double Width, double Height, double MinWidth, double MinHeight) Fitted(
        double width, double height, double minWidth, double minHeight, double availableWidth, double availableHeight)
    {
        var minW = Math.Min(minWidth, availableWidth);
        var minH = Math.Min(minHeight, availableHeight);
        var w = double.IsNaN(width) ? width : Math.Max(minW, Math.Min(width, availableWidth));
        var h = double.IsNaN(height) ? height : Math.Max(minH, Math.Min(height, availableHeight));
        return (w, h, minW, minH);
    }

    private static void Fit(Window window, double availableWidth, double availableHeight)
    {
        if (availableWidth <= 0 || availableHeight <= 0) return;
        var (w, h, minW, minH) = Fitted(window.Width, window.Height, window.MinWidth, window.MinHeight, availableWidth, availableHeight);
        window.MinWidth = minW;
        window.MinHeight = minH;
        window.Width = w;
        window.Height = h;
    }
}
