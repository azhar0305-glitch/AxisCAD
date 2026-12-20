using System.IO;
using System.Linq;
using System.Threading;
using AxisCAD.Desktop;

namespace AxisCAD.Desktop.Tests;

/// <summary>The installer's AppMutex and the app's running marker must name the same mutex (D-059).</summary>
public sealed class RunningMarkerTests
{
    [Fact]
    public void Marker_exists_while_created()
    {
        RunningMarker.Create();
        try
        {
            Assert.True(Mutex.TryOpenExisting(RunningMarker.Name, out var seen));
            seen!.Dispose();
        }
        finally
        {
            RunningMarker.Release();
        }
    }

    [Fact]
    public void Installer_checks_the_same_mutex_name()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AxisCAD.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var line = File.ReadLines(Path.Combine(root.FullName, "installer", "AxisCAD.iss"))
            .Single(l => l.StartsWith("AppMutex=", StringComparison.Ordinal));
        Assert.Equal("AppMutex=" + RunningMarker.Name, line.Trim());
    }
}
