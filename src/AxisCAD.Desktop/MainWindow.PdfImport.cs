using System.IO;
using System.Windows;
using AxisCAD.Commands.Blocks;
using AxisCAD.IO.Pdf;
using Microsoft.Win32;

namespace AxisCAD.Desktop;

/// <summary>PDFIMPORT (D-042): one page of a vector PDF placed into the current drawing.</summary>
public partial class MainWindow
{
    private double _pdfScale = 1;
    private bool _pdfAsBlock;

    private async void ImportPdf()
    {
        if (_importCancel is not null)
        {
            SetStatus("An import is already running (Esc cancels it).", error: true);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Filter = "PDF document (*.pdf)|*.pdf",
            CheckFileExists = true,
            Title = "Choose a PDF to import",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var path = Path.GetFullPath(dialog.FileName);
        var name = Path.GetFileName(path);
        using var cancel = new CancellationTokenSource();
        _importCancel = cancel;
        try
        {
            SetStatus($"Reading {name}…");
            var pages = await Task.Run(() => PdfImporter.CountPages(path), cancel.Token);
            var options = new PdfImportDialog(name, pages, _pdfScale, _pdfAsBlock) { Owner = this };
            if (options.ShowDialog() != true)
            {
                SetStatus("PDF import cancelled; nothing was changed.");
                return;
            }

            _pdfScale = options.Scale;
            _pdfAsBlock = options.KeepAsBlock;
            var settings = new PdfImportOptions { Page = options.Page, Scale = options.Scale };
            SetStatus($"Importing page {options.Page} of {name}… (Esc cancels)");
            var result = await Task.Run(() => PdfImporter.Import(path, settings, cancel.Token), cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            AppLog.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"pdf-import page={options.Page}/{pages} scale={options.Scale} total={result.Report.Total} converted={result.Report.Converted} changed={result.Report.DegradedCount} skipped={result.Report.SkippedCount}"));

            if (result.Report.IsLossy || result.Report.Notes.Count > 0)
            {
                var heading = $"{result.Report.Converted} objects from page {options.Page}; {result.Report.DegradedCount} changed and {result.Report.SkippedCount} left out. The PDF file itself is not modified.";
                var report = new ReportDialog("Import PDF", heading, result.Report.ToText("PDF import report"), "Place page", null) { Owner = this };
                if (report.ShowDialog() != true)
                {
                    SetStatus("PDF import cancelled; nothing was changed.");
                    return;
                }
            }

            var blockName = pages > 1 ? $"{Path.GetFileNameWithoutExtension(path)} page {options.Page}" : Path.GetFileNameWithoutExtension(path);
            StartInsert(new IncomingBlock(blockName, result.State, redefineExisting: true) { KeepAsBlock = options.KeepAsBlock });
            SetStatus($"Pick where the lower-left corner of the page goes ({result.Report.Converted} objects; Esc cancels).");
        }
        catch (OperationCanceledException)
        {
            SetStatus("PDF import cancelled; nothing was changed.");
        }
        catch (PdfImportException ex)
        {
            AppLog.Write("pdf-import-failed", ex);
            MessageBox.Show(this, $"{name} could not be imported.\n\n{ex.Message}\n\nThe drawing was not changed.", "Import PDF", MessageBoxButton.OK, MessageBoxImage.Error);
            SetStatus($"Import of {name} failed.", error: true);
        }
        finally
        {
            _importCancel = null;
        }
    }
}
