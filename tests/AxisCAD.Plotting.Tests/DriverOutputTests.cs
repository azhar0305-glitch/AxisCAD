using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;

namespace AxisCAD.Plotting.Tests;

/// <summary>
/// P-01/P-02 through a real Windows print driver. scripts/ui-scenario.ps1 prints its 1:48 layout (A3 landscape)
/// to the "Microsoft Print to PDF" queue and then runs this test with AXISCAD_DRIVER_PDF set to the driver's
/// output file; without that variable the test is skipped. It checks that the driver kept the page size and did not
/// scale the plot: the room's 12 ft wall must measure 76.2 mm and its 13 ft offset wall 82.55 mm.
/// </summary>
public sealed class DriverOutputTests
{
    private const double MmPerPoint = 25.4 / 72;

    [Fact]
    public void Driver_output_keeps_page_size_and_scale()
    {
        var path = Environment.GetEnvironmentVariable("AXISCAD_DRIVER_PDF");
        Assert.SkipWhen(string.IsNullOrEmpty(path), "Set AXISCAD_DRIVER_PDF to a PDF printed by the UI scenario through a Windows print driver.");

        using var document = PdfDocument.Open(File.ReadAllBytes(path!));
        Assert.Equal(1, document.NumberOfPages);
        var page = document.GetPage(1);
        Assert.Equal(420, page.Width * MmPerPoint, 0.5);
        Assert.Equal(297, page.Height * MmPerPoint, 0.5);

        var horizontal = page.Paths
            .Where(p => p.IsStroked && !p.IsClipping)
            .SelectMany(p => p.SelectMany(s => s.Commands))
            .OfType<PdfSubpath.Line>()
            .Where(l => Math.Abs(l.From.Y - l.To.Y) * MmPerPoint < 0.01)
            .Select(l => Math.Abs(l.To.X - l.From.X) * MmPerPoint)
            .ToList();
        Assert.Contains(horizontal, len => Math.Abs(len - 76.2) < 0.1);
        Assert.Contains(horizontal, len => Math.Abs(len - 82.55) < 0.1);
    }
}
