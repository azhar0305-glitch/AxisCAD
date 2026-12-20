using System.Reflection;
using System.Windows;
using System.Windows.Threading;

namespace AxisCAD.Desktop;

public partial class App : Application
{
    /// <summary>Product version (InformationalVersion without build metadata), e.g. 1.0.0-rc.1.</summary>
    public static string AppVersion { get; } =
        (typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown").Split('+')[0];

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        AppLog.Write($"startup version={AppVersion}");
        RunningMarker.Create();
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppLog.Write("exit");
        RunningMarker.Release();
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Write("unhandled", e.Exception);
        var result = MessageBox.Show(
            $"An unexpected error occurred:\n\n{e.Exception.Message}\n\n" +
            "Choose OK to keep working (save your drawing under a new name), or Cancel to close AxisCAD.\n" +
            $"Details were written to {AppLog.Directory}.",
            "AxisCAD error", MessageBoxButton.OKCancel, MessageBoxImage.Error);
        e.Handled = result == MessageBoxResult.OK;
    }
}
