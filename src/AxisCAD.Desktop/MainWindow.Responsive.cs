using System.Windows;

namespace AxisCAD.Desktop;

/// <summary>
/// UI-02 layout for small windows. The toolbar scrolls sideways when the window is narrower than its groups, and the
/// drawing tabs have their own scrolling row, so nothing is cut off. On short windows the floating command line shows
/// fewer history lines, leaving the space to the drawing.
/// </summary>
public partial class MainWindow
{
    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        HistoryBox.Height = e.NewSize.Height < 600 ? 34 : 52;
        UpdateRibbonForHeight(e.NewSize.Height);
    }
}
