using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace AxisCAD.Desktop.Tests;

/// <summary>
/// A status-bar toggle keeps its width when turned on or off. Otherwise, on a window just wide enough (150 % display
/// scaling), toggling could re-wrap the status bar and change the canvas height (display scaling check, 2026-12-19).
/// </summary>
public sealed class StatusToggleWidthTests
{
    [Theory]
    [InlineData("GRID F7")]
    [InlineData("LWT")]
    [InlineData("ISO Top")]
    public void Width_is_the_same_on_and_off(string label) => RunSta(() =>
    {
        var theme = (ResourceDictionary)Application.LoadComponent(new Uri("/AxisCAD;component/Themes/Controls.xaml", UriKind.Relative));
        var style = (Style)theme["StatusToggle"];

        Assert.Equal(MeasuredWidth(style, label, false), MeasuredWidth(style, label, true), 3);
    });

    private static double MeasuredWidth(Style style, string label, bool isChecked)
    {
        var toggle = new ToggleButton { Style = style, Content = label, IsChecked = isChecked };
        toggle.ApplyTemplate();
        toggle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return toggle.DesiredSize.Width;
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Throw(error);
        }
    }
}
