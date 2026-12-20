using System.IO;
using AxisCAD.Commands.Blocks;
using AxisCAD.IO.Native;
using System.Windows;
using AxisCAD.Model;
using Microsoft.Win32;

namespace AxisCAD.Desktop;

public partial class MainWindow : IDrawingFileWriter
{
    /// <summary>WBLOCK (D-064): asks where to save, then writes a new drawing; never over a drawing open in a tab.</summary>
    DrawingFileResult IDrawingFileWriter.Write(DrawingState drawing, string suggestedName)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "AxisCAD drawing (*.axcad)|*.axcad",
            DefaultExt = NativeFormat.FileExtension,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = string.Concat(suggestedName.Split(Path.GetInvalidFileNameChars())),
            Title = "Write objects to a new drawing",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return DrawingFileResult.Cancelled;
        }

        var path = dialog.FileName;
        if (_sessions.FirstOrDefault(s => s.IsSameFile(path)) is { } open)
        {
            return new DrawingFileResult(null, $"{Path.GetFileName(path)} is open in the tab {open.Name}. Choose another name.");
        }

        try
        {
            NativeFormat.Save(path, Guid.NewGuid(), drawing);
            return new DrawingFileResult(Path.GetFileName(path), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Write("wblock-failed", ex);
            return new DrawingFileResult(null, $"{ex.Message} Any existing file was left unchanged.");
        }
    }
}

public partial class MainWindow
{
    private void RegisterRecoverCommand() =>
        _registry.Register(new Commands.CommandDescriptor("RECOVER", [], "Open a damaged drawing, repairing what can be repaired",
            () => new UiActionCommand("RECOVER", RecoverDrawing), Repeatable: false));

    /// <summary>
    /// RECOVER (D-065): reads a damaged .axcad file leniently and opens what could be kept in a new, unsaved tab, after
    /// showing what was skipped or repaired. The damaged file itself is not changed.
    /// </summary>
    private void RecoverDrawing()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "AxisCAD drawing (*.axcad)|*.axcad",
            CheckFileExists = true,
            Title = "Recover a damaged drawing",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var path = dialog.FileName;
        var name = Path.GetFileName(path);
        RecoveredDrawing recovered;
        try
        {
            recovered = NativeFormat.Recover(path);
        }
        catch (Exception ex) when (ex is NativeFormatException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write("recover-failed", ex);
            MessageBox.Show(this, $"{name} could not be recovered.\n\n{ex.Message}\n\nThe file was not changed.", "Recover drawing",
                MessageBoxButton.OK, MessageBoxImage.Error);
            SetStatus($"{name} could not be recovered.", error: true);
            return;
        }

        var state = recovered.Drawing.State;
        var problems = recovered.Problems;
        var heading = problems.Count == 0
            ? $"{name} has no errors: it opens normally."
            : $"{problems.Count} problem{(problems.Count == 1 ? " was" : "s were")} found in {name}. {state.Entities.Count:N0} objects were kept.";
        var text = problems.Count == 0 ? "Nothing needed repair." : string.Join(Environment.NewLine, problems);
        var report = new ReportDialog("Recover drawing", heading, text + Environment.NewLine + Environment.NewLine
            + "The recovered drawing opens in a new tab. Save As stores it; the damaged file is not changed.", "Open drawing") { Owner = this };
        if (report.ShowDialog() != true)
        {
            SetStatus("Recovery cancelled; no drawing was opened.");
            return;
        }

        var session = OpenSession(new CadDocument(Guid.NewGuid(), LoadReferences(state, Path.GetDirectoryName(Path.GetFullPath(path)))), null);
        session.UntitledName = $"{Path.GetFileNameWithoutExtension(path)} (recovered)";
        RebuildTabs();
        RefreshTitle();
        SetStatus($"Recovered {name}: {state.Entities.Count:N0} objects, {problems.Count} problem{(problems.Count == 1 ? "" : "s")} repaired. Save As stores it.");
    }
}
