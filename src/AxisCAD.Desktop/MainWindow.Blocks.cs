using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AxisCAD.Commands;
using AxisCAD.Commands.Blocks;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using Microsoft.Win32;

namespace AxisCAD.Desktop;

/// <summary>
/// Blocks from outside the drawing (BLK-01, D-041): another drawing file, or a built-in symbol; and the block editor
/// (BLK-01, D-047): a block's contents edited in a tab of their own and put back with Save.
/// </summary>
public partial class MainWindow : IBlockEditorHost
{
    /// <summary>
    /// BEDIT: opens the block in a tab next to its drawing, or switches to the tab already editing it. The switch waits
    /// until the command engine has finished handling the input that asked for it (switching tabs cancels commands).
    /// </summary>
    public bool EditBlock(BlockId block, out string? reason)
    {
        reason = null;
        var parent = _active!;
        if (parent.Document.State.FindBlock(block) is null)
        {
            reason = "The block no longer exists.";
            return false;
        }

        Dispatcher.BeginInvoke(() => OpenBlockEditor(parent, block), DispatcherPriority.Input);
        return true;
    }

    private void OpenBlockEditor(DocumentSession parent, BlockId block)
    {
        if (!_sessions.Contains(parent) || parent.Document.State.FindBlock(block) is not { } definition)
        {
            SetStatus("The block or its drawing is no longer open.", error: true);
            return;
        }

        if (_sessions.FirstOrDefault(s => ReferenceEquals(s.EditingBlock?.Parent, parent) && s.EditingBlock!.Block == block) is { } open)
        {
            Activate(open);
            return;
        }

        var state = BlockEditor.Open(parent.Document.State, definition);
        var document = new CadDocument(Guid.NewGuid(), state, parent.Document.Tolerance);
        var engine = new CommandEngine(document, _registry, new SelectionSet(), this) { Drafting = _drafting, Clipboard = _clipboard, FileWriter = this };
        var session = new DocumentSession(document, engine, null, _nextDrawingNumber++)
        {
            EditingBlock = new BlockEditing(parent, block) { Baseline = state },
            UntitledName = $"Block {definition.Name}",
        };
        _sessions.Insert(_sessions.IndexOf(parent) + 1, session);
        Activate(session);
        AppendHistory($"Editing block '{definition.Name}' of {parent.Name}. The base point is at 0,0. Save (Ctrl+S) puts the changes back; BCLOSE or closing the tab finishes.");
        SetStatus($"Editing block '{definition.Name}'. Save puts it back into {parent.Name}.");
        Canvas.Focus();
    }

    /// <summary>Puts the block editor's objects back into its drawing as one undo step there.</summary>
    private bool SaveBlock(DocumentSession editor)
    {
        var editing = editor.EditingBlock!;
        if (!_sessions.Contains(editing.Parent))
        {
            SetStatus("The drawing this block belongs to was closed; the changes cannot be put back.", error: true);
            return false;
        }

        if (editor.Document.HasOpenTransaction)
        {
            SetStatus("Finish the active command before saving the block.", error: true);
            return false;
        }

        var edited = editor.Document.State;
        var result = BlockEditor.Save(editing.Parent.Document, editing.Baseline ?? edited, edited, editing.Block);
        if (!result.Success)
        {
            SetStatus(result.Message, error: true);
            MessageBox.Show(this, $"The block was not saved.\n\n{result.Message}", "Save block", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        editing.Baseline = edited;
        editor.Document.MarkSaved();
        AppendHistory(result.Message);
        SetStatus(result.Message);
        RebuildTabs();
        RefreshTitle();
        return true;
    }

    /// <summary>Offers to put a changed block back; false when the user cancels or saving fails.</summary>
    private bool ConfirmBlockChanges(DocumentSession editor)
    {
        if (!editor.Document.IsDirty)
        {
            return true;
        }

        var answer = MessageBox.Show(this, $"Save the changes to block '{editor.Document.State.Blocks.FirstOrDefault(b => b.Id == editor.EditingBlock!.Block)?.Name}' into {editor.EditingBlock!.Parent.Name}?",
            "Block editor", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => SaveBlock(editor),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    /// <summary>BCLOSE: finishes the block editor in the active tab.</summary>
    private void CloseBlockEditor()
    {
        if (_active?.EditingBlock is null)
        {
            SetStatus("No block is being edited in this tab. Use BEDIT to edit one.", error: true);
            return;
        }

        CloseSession(_active);
        Canvas.Focus();
    }

    /// <summary>INSERTFILE: a drawing's model objects become a block named after the file, then INSERT places it.</summary>
    private void InsertDrawingFile()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "AxisCAD drawing (*.axcad)|*.axcad",
            CheckFileExists = true,
            Title = "Insert drawing as a block",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        NativeDrawing loaded;
        try
        {
            loaded = NativeFormat.Load(dialog.FileName);
        }
        catch (Exception ex) when (ex is NativeFormatException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write("insert-file-failed", ex);
            SetStatus($"{Path.GetFileName(dialog.FileName)} could not be read: {ex.Message}", error: true);
            return;
        }

        var name = Path.GetFileNameWithoutExtension(dialog.FileName);
        StartInsert(new IncomingBlock(name, loaded.State, redefineExisting: true));
    }

    private void OnSymbolsButton(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = sender as UIElement, Placement = PlacementMode.Bottom };
        foreach (var symbol in SymbolLibrary.All)
        {
            var item = new MenuItem { Header = symbol.Name, ToolTip = symbol.Description };
            AutomationProperties.SetName(item, $"Symbol {symbol.Name}");
            item.Click += (_, _) => StartInsert(symbol.ToIncoming());
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void StartInsert(IncomingBlock incoming)
    {
        _engine.Run(new InsertCommand(incoming));
        Canvas.Focus();
    }
}
