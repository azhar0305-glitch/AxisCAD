using System.Threading;

namespace AxisCAD.Desktop;

/// <summary>
/// A named mutex that exists while AxisCAD runs, so the installer and uninstaller can see that it is open and ask the
/// user to close it first (installer/AxisCAD.iss AppMutex, D-059). Windows locks the files of a running program, and
/// an uninstall that went ahead anyway would leave them behind.
/// </summary>
public static class RunningMarker
{
    /// <summary>The mutex name; installer/AxisCAD.iss names the same one in AppMutex. Case-sensitive.</summary>
    public const string Name = "AxisCAD.Running";

    private static Mutex? mutex;

    /// <summary>Creates the marker for this process. Several AxisCAD windows may run at once; each holds a handle.</summary>
    public static void Create() => mutex ??= new Mutex(initiallyOwned: false, Name);

    /// <summary>Closes this process's handle; the mutex disappears when the last AxisCAD process closes its handle.</summary>
    public static void Release()
    {
        mutex?.Dispose();
        mutex = null;
    }
}
