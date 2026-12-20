using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AxisCAD.IO.Dxf;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using Microsoft.Win32;

namespace AxisCAD.Desktop;

/// <summary>
/// DXF import/export (IO-02) and autosave/recovery (NFR-03). Imports run on a worker and open as new drawings after
/// the user accepts the report; exports show their report before anything is written; autosave copies dirty
/// drawings to the recovery store, never to the user's files.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan DefaultAutosave = TimeSpan.FromMinutes(5);
    private RecoveryStore? _recovery;
    private DispatcherTimer? _autosaveTimer;
    private TimeSpan _autosaveInterval = DefaultAutosave;
    private string _recoveryRoot = RecoveryStore.DefaultRoot;
    private CancellationTokenSource? _importCancel;
    private bool _autosaving;

    private void RegisterInterchangeCommands()
    {
        _registry.Register(new Commands.CommandDescriptor("IMPORT", ["DXFIN"], "Open a DXF file as a new drawing", () => new UiActionCommand("IMPORT", ImportDxfDialog), Repeatable: false));
        _registry.Register(new Commands.CommandDescriptor("PDFIMPORT", ["PDFIN"], "Place one page of a vector PDF in the drawing", () => new UiActionCommand("PDFIMPORT", ImportPdf), Repeatable: false));
        _registry.Register(new Commands.CommandDescriptor("EXPORT", ["DXFOUT"], "Write the drawing as a DXF file", () => new UiActionCommand("EXPORT", ExportDxf), Repeatable: false));
        _registry.Register(new Commands.CommandDescriptor("AUTOSAVE", [], "Set the autosave interval", () => new UiActionCommand("AUTOSAVE", AskAutosaveInterval), Repeatable: false));
    }

    private void SetStatus(string text, bool error = false)
    {
        Announce(text, error);
        StatusMessage.Text = text;
        StatusMessage.Foreground = (Brush)FindResource(error ? "ErrorBrush" : "TextBrush");
    }

    /// <summary>Counts only: the log never records drawing content (names, text).</summary>
    private static string LogLine(string name, DxfReport r) => string.Create(CultureInfo.InvariantCulture,
        $"{name} {r.Version} total={r.Total} converted={r.Converted} degraded={r.DegradedCount} skipped={r.SkippedCount}");

    private static bool IsDxf(string path) => string.Equals(Path.GetExtension(path), ".dxf", StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- import

    private void ImportDxfDialog()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "DXF drawing (*.dxf)|*.dxf",
            CheckFileExists = true,
            Title = "Import DXF",
        };
        if (dialog.ShowDialog(this) == true)
        {
            ImportDxf(dialog.FileName);
        }
    }

    private async void ImportDxf(string path)
    {
        if (_importCancel is not null)
        {
            SetStatus("An import is already running (Esc cancels it).", error: true);
            return;
        }

        var full = Path.GetFullPath(path);
        if (_sessions.FirstOrDefault(s => s.SourcePath is not null && string.Equals(s.SourcePath, full, StringComparison.OrdinalIgnoreCase)) is { } open)
        {
            Activate(open);
            SetStatus($"{Path.GetFileName(path)} is already open as {open.Name}.");
            return;
        }

        var name = Path.GetFileName(path);
        LengthUnit? units = null;
        using var cancel = new CancellationTokenSource();
        _importCancel = cancel;
        try
        {
            while (true)
            {
                SetStatus($"Importing {name}… (Esc cancels; a file being parsed finishes first)");
                var options = new DxfImportOptions { Units = units };
                var result = await Task.Run(() => DxfImporter.Import(full, options, cancel.Token), cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                AppLog.Write(LogLine("dxf-import", result.Report));

                if (result.Report.IsLossy || result.UnitsUncertain)
                {
                    var heading = result.Report.IsLossy
                        ? $"{result.Report.Converted} of {result.Report.Total} objects converted; {result.Report.SkippedCount} skipped and {result.Report.DegradedCount} changed. The DXF file itself is not modified."
                        : $"{result.Report.Converted} objects converted. The file declares no usable units.";
                    var report = new ReportDialog("Import DXF", heading, result.Report.ToText("DXF import report"), "Open drawing",
                        result.UnitsUncertain || units is not null ? result.State.Units : null) { Owner = this };
                    if (report.ShowDialog() != true)
                    {
                        SetStatus("Import cancelled; no drawing was opened.");
                        return;
                    }

                    if (report.ChosenUnits is { } chosen && chosen != result.State.Units)
                    {
                        units = chosen; // convert again with the chosen interpretation (styles depend on units)
                        continue;
                    }
                }

                var session = OpenSession(new CadDocument(Guid.NewGuid(), LoadReferences(result.State, Path.GetDirectoryName(full))), null);
                session.UntitledName = Path.GetFileNameWithoutExtension(path);
                session.SourcePath = full;
                RememberRecent(full);
                RebuildTabs();
                RefreshTitle();
                SetStatus($"Imported {name}: {result.Report.Converted} objects ({result.Report.SkippedCount} skipped). Save As stores it as an AxisCAD drawing.");
                return;
            }
        }
        catch (OperationCanceledException)
        {
            SetStatus("Import cancelled; no drawing was opened.");
        }
        catch (DxfImportException ex)
        {
            AppLog.Write("dxf-import-failed", ex);
            MessageBox.Show(this, $"{name} could not be imported.\n\n{ex.Message}\n\nNo drawing was opened or changed.", "Import DXF", MessageBoxButton.OK, MessageBoxImage.Error);
            SetStatus($"Import of {name} failed.", error: true);
        }
        finally
        {
            _importCancel = null;
        }
    }

    /// <summary>Esc during an import requests cancellation. Returns true when an import was running.</summary>
    private bool CancelImport()
    {
        if (_importCancel is not { } cancel)
        {
            return false;
        }

        cancel.Cancel();
        SetStatus("Cancelling the import…");
        return true;
    }

    // ---------------------------------------------------------------- export

    private async void ExportDxf()
    {
        var session = _active!;
        var dialog = new SaveFileDialog
        {
            Filter = "DXF R2018 (*.dxf)|*.dxf|DXF R2000 (*.dxf)|*.dxf",
            DefaultExt = ".dxf",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = session.Name,
            Title = "Export DXF",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var path = Path.GetFullPath(dialog.FileName);
        if (session.SourcePath is { } source && string.Equals(source, path, StringComparison.OrdinalIgnoreCase))
        {
            var replace = MessageBox.Show(this,
                $"{Path.GetFileName(path)} is the DXF file this drawing was imported from.\n\nReplacing it loses everything AxisCAD could not import. Replace the original file?",
                "Export DXF", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (replace != MessageBoxResult.Yes)
            {
                return;
            }
        }

        var version = dialog.FilterIndex == 2 ? DxfVersion.R2000 : DxfVersion.R2018;
        var state = _document.State;
        DxfExport export;
        try
        {
            SetStatus($"Preparing {Path.GetFileName(path)}…");
            export = await Task.Run(() => DxfExporter.Prepare(state, Path.GetFileName(path), version));
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Write("dxf-export-failed", ex);
            MessageBox.Show(this, $"The DXF file could not be prepared.\n\n{ex.Message}\n\nNothing was written.", "Export DXF", MessageBoxButton.OK, MessageBoxImage.Error);
            SetStatus("Export failed; nothing was written.", error: true);
            return;
        }

        var text = export.Report.ToText("DXF export report");
        if (export.Report.IsLossy || export.Report.Warnings.Count > 0)
        {
            var heading = export.Report.IsLossy
                ? $"{export.Report.DegradedCount} object(s) change and {export.Report.SkippedCount} cannot be written in DXF. Write the file anyway?"
                : "The drawing converts completely. Notes:";
            if (new ReportDialog("Export DXF", heading, text, "Write DXF") { Owner = this }.ShowDialog() != true)
            {
                SetStatus("Export cancelled; nothing was written.");
                return;
            }
        }

        try
        {
            DxfExporter.Commit(path, export);
            AppLog.Write(LogLine("dxf-export", export.Report));
            SetStatus($"Exported {Path.GetFileName(path)} ({export.Report.Converted} objects, {export.Report.Version}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("dxf-export-failed", ex);
            MessageBox.Show(this, $"The DXF file was not written.\n\n{ex.Message}\n\nAny existing file was left unchanged.", "Export DXF", MessageBoxButton.OK, MessageBoxImage.Error);
            SetStatus("Export failed; any existing file is unchanged.", error: true);
        }
    }

    // ---------------------------------------------------------------- autosave and recovery

    /// <summary>
    /// Starts the recovery session and timer. Command line: --autosave-seconds=N or --autosave-minutes=N sets the
    /// interval (0 = off); --recovery-dir=PATH uses another recovery folder (scripted tests).
    /// </summary>
    private void InitializeRecovery()
    {
        foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
        {
            if (TryOption(arg, "--autosave-seconds=", out var s))
            {
                _autosaveInterval = TimeSpan.FromSeconds(s);
            }
            else if (TryOption(arg, "--autosave-minutes=", out var m))
            {
                _autosaveInterval = TimeSpan.FromMinutes(m);
            }
            else if (arg.StartsWith("--recovery-dir=", StringComparison.OrdinalIgnoreCase) && arg.Length > "--recovery-dir=".Length)
            {
                _recoveryRoot = Path.GetFullPath(arg["--recovery-dir=".Length..].Trim('"'));
            }
        }

        try
        {
            _recovery = new RecoveryStore(_recoveryRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("recovery-unavailable", ex);
            _recovery = null;
        }

        _autosaveTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        _autosaveTimer.Tick += OnAutosaveTick;
        ApplyAutosaveInterval();
        Closed += (_, _) =>
        {
            _autosaveTimer.Stop();
            _recovery?.Dispose(); // clean exit: this session's recovery copies are removed
        };
    }

    private static bool TryOption(string arg, string prefix, out double value)
    {
        value = 0;
        return arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && double.TryParse(arg.AsSpan(prefix.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && value >= 0 && value <= 24 * 60 * 60;
    }

    private void ApplyAutosaveInterval()
    {
        _autosaveTimer!.Stop();
        if (_recovery is not null && _autosaveInterval > TimeSpan.Zero)
        {
            _autosaveTimer.Interval = _autosaveInterval;
            _autosaveTimer.Start();
        }
    }

    private void AskAutosaveInterval()
    {
        if (_recovery is null)
        {
            MessageBox.Show(this, "Autosave is unavailable: the recovery folder could not be created. See the log for details.", "Autosave", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var current = _autosaveInterval.TotalMinutes.ToString("0.##", CultureInfo.InvariantCulture);
        var dialog = new TextInputDialog("Autosave", "Autosave interval in minutes", current,
            $"Changed drawings are copied to {_recoveryRoot} at this interval. 0 turns autosave off.",
            ["1", "2", "5", "10", "15", "0"],
            v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && m >= 0 && m <= 1440 ? null : "Enter minutes from 0 to 1440.")
        { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _autosaveInterval = TimeSpan.FromMinutes(double.Parse(dialog.Value, CultureInfo.InvariantCulture));
            ApplyAutosaveInterval();
            _preferences = _preferences with { AutosaveMinutes = _autosaveInterval.TotalMinutes };
            SavePreferences();
            SetStatus(_autosaveInterval > TimeSpan.Zero ? $"Autosave every {dialog.Value} min." : "Autosave off.");
        }
    }

    private async void OnAutosaveTick(object? sender, EventArgs e)
    {
        if (_recovery is not { } store || _autosaving)
        {
            return;
        }

        // Drawings that became clean again (saved or undone to the saved state) need no copy.
        foreach (var clean in _sessions.Where(s => !s.Document.IsDirty && s.AutosavedRevision is not null))
        {
            DiscardRecovery(clean);
        }

        var pending = _sessions
            .Where(s => s.EditingBlock is null && s.Document.IsDirty && s.AutosavedRevision != s.Document.Revision && !s.Document.HasOpenTransaction)
            .Select(s => (Session: s, s.Document.Revision, s.Document.State, s.Document.DocumentId, s.Name, s.FilePath))
            .ToList();
        if (pending.Count == 0)
        {
            return;
        }

        _autosaving = true;
        try
        {
            await Task.Run(() =>
            {
                foreach (var p in pending)
                {
                    store.Save(p.DocumentId, p.Name, p.FilePath, p.State);
                }
            });
            foreach (var p in pending)
            {
                p.Session.AutosavedRevision = p.Revision;
            }

            SetStatus($"Autosaved {pending.Count} drawing(s) for recovery at {DateTime.Now:t}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            AppLog.Write("autosave-failed", ex);
            SetStatus($"Autosave failed: {ex.Message}", error: true);
        }
        finally
        {
            _autosaving = false;
        }
    }

    private void DiscardRecovery(DocumentSession session)
    {
        try
        {
            _recovery?.Discard(session.Document.DocumentId);
        }
        catch (ObjectDisposedException)
        {
            // shutting down
        }

        session.AutosavedRevision = null;
    }

    /// <summary>Startup: offers drawings left by a session that ended abruptly (scenario F).</summary>
    private void OfferRecovery()
    {
        IReadOnlyList<RecoveryEntry> entries;
        try
        {
            entries = RecoveryStore.FindOrphans(_recoveryRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("recovery-scan-failed", ex);
            return;
        }

        if (entries.Count == 0)
        {
            return;
        }

        var dialog = new RecoveryDialog(entries) { Owner = this };
        dialog.ShowDialog();
        switch (dialog.Choice)
        {
            case RecoveryChoice.Recover:
                foreach (var entry in dialog.Selected)
                {
                    Recover(entry);
                }

                break;
            case RecoveryChoice.Discard:
                foreach (var entry in dialog.Selected)
                {
                    RecoveryStore.Delete(entry);
                }

                SetStatus($"Discarded {dialog.Selected.Count} recovery copy(ies).");
                break;
            default:
                SetStatus($"{entries.Count} recovery copy(ies) kept; they are offered again at the next start.");
                break;
        }
    }

    private void Recover(RecoveryEntry entry)
    {
        try
        {
            var loaded = RecoveryStore.Load(entry);
            var document = new CadDocument(Guid.NewGuid(), loaded.State);
            document.MarkModified();
            var session = OpenSession(document, null);
            session.UntitledName = $"{entry.Name} (recovered)";

            // Keep it recoverable under this session before removing the old copy.
            _recovery?.Save(document.DocumentId, session.Name, null, document.State);
            session.AutosavedRevision = document.Revision;
            RecoveryStore.Delete(entry);
            RebuildTabs();
            RefreshTitle();
            SetStatus($"Recovered {entry.Name}. Save it to keep it; the original file{(entry.OriginalPath is null ? string.Empty : $" {entry.OriginalPath}")} was not changed.");
        }
        catch (Exception ex) when (ex is NativeFormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Write("recovery-failed", ex);
            MessageBox.Show(this, $"{entry.Name} could not be recovered.\n\n{ex.Message}\n\nThe recovery copy was kept.", "Recover drawings", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
