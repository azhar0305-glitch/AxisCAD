namespace AxisCAD.Desktop.Tests;

/// <summary>UI-02: windows never ask for more space than the work area leaves at high display scaling.</summary>
public sealed class WindowFitTests
{
    [Fact]
    public void Plot_dialog_fits_1080p_at_200_percent()
    {
        // 1920x1080 at 200 % leaves about 960 x 492 DIPs above a 48 DIP taskbar.
        var (w, h, minW, minH) = WindowFit.Fitted(1000, 700, 780, 420, 960, 492);
        Assert.Equal((960d, 492d, 780d, 420d), (w, h, minW, minH));
    }

    [Fact]
    public void Minimum_size_is_lowered_when_even_it_does_not_fit()
    {
        var (w, h, minW, minH) = WindowFit.Fitted(1280, 800, 800, 420, 700, 400);
        Assert.Equal((700d, 400d, 700d, 400d), (w, h, minW, minH));
    }

    [Fact]
    public void Windows_that_fit_keep_their_designed_size()
    {
        Assert.Equal((640d, 460d, 420d, 300d), WindowFit.Fitted(640, 460, 420, 300, 1229, 653));
    }

    [Fact]
    public void Content_sized_windows_stay_content_sized()
    {
        var (w, h, _, _) = WindowFit.Fitted(double.NaN, double.NaN, 0, 0, 960, 492);
        Assert.True(double.IsNaN(w) && double.IsNaN(h));
    }
}
