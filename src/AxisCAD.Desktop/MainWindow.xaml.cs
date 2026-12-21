using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AxisCAD.Commands;
using AxisCAD.Commands.Input;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using AxisCAD.Rendering;
using Microsoft.Win32;

namespace AxisCAD.Desktop;

/// <summary>
/// Shell window: owns the open document sessions (one tab each: document, command engine, selection, viewport) and
/// the panels, which always show the active session. Canvas input and rendering live in MainWindow.Canvas.cs.
/// </summary>
public partial class MainWindow : Window
{
    private const int MaxHistoryLines = 200;
    private readonly CommandRegistry _registry;
    private readonly DraftingSettings _drafting = new();
    private readonly WindowsObjectClipboard _clipboard = new();
    private readonly List<DocumentSession> _sessions = [];
    private DocumentSession? _active;
    private int _nextDrawingNumber = 1;
    private CadDocument _document = null!;
    private CommandEngine _engine = null!;
    private bool _dark = true;
    private bool _suppressUnitsEvent;

    public MainWindow()
    {
        InitializeComponent();
        StartAnnouncements();
        StartDrawingReader();
        StartLayerPanelFit();
        Closed += (_, _) => StopAnnouncements();
        WindowFit.ToWorkArea(this);
        _registry = CommandCatalog.CreateDefault();
        RegisterShellCommands();
        RegisterAttachmentCommands();
        RegisterInterchangeCommands();
        RegisterLayoutCommands();
        RegisterDialogCommands();
        RegisterRecoverCommand();
        LoadPreferences();
        BuildRibbon();
        BuildSnapMenu();
        InitializeRecovery();
        _drafting.Changed += OnDraftingChanged;
        OpenSession(new CadDocument(LengthUnit.Millimeter), null);
        RefreshDraftingToggles(); // the status bar shows the drafting aids loaded from preferences
        Loaded += (_, _) =>
        {
            Canvas.Focus();
            OfferRecovery();

            // Drawings named on the command line (e.g. opening an .axcad or .dxf file from Explorer) open in tabs.
            foreach (var arg in Environment.GetCommandLineArgs().Skip(1).Where(a => !a.StartsWith('-')))
            {
                OpenPath(arg);
            }
        };
        Closed += (_, _) =>
        {
            SavePreferences(); // drafting aids as left at exit
            _renderer.Dispose();
            _images.Dispose();
        };
    }

    private SelectionSet Selection => _engine.Selection;

    private string DocumentName => _active?.Name ?? "Drawing1";

    private void RegisterShellCommands()
    {
        _registry.Register(new CommandDescriptor("NEW", [], "Start a new drawing", () => new UiActionCommand("NEW", NewDrawing), Repeatable: false));
        _registry.Register(new CommandDescriptor("OPEN", [], "Open an AxisCAD drawing", () => new UiActionCommand("OPEN", OpenDrawing), Repeatable: false));
        _registry.Register(new CommandDescriptor("SAVE", [], "Save the drawing", () => new UiActionCommand("SAVE", () => Save()), Repeatable: false));
        _registry.Register(new CommandDescriptor("SAVEAS", [], "Save the drawing under a new name", () => new UiActionCommand("SAVEAS", () => SaveAs()), Repeatable: false));
        _registry.Register(new CommandDescriptor("CLOSE", [], "Close the active drawing tab", () => new UiActionCommand("CLOSE", () => CloseSession(_active!)), Repeatable: false));
        _registry.Register(new CommandDescriptor("BCLOSE", [], "Finish editing a block (offers to save it into its drawing)", () => new UiActionCommand("BCLOSE", CloseBlockEditor), Repeatable: false));
        _registry.Register(new CommandDescriptor("INSERTFILE", [], "Insert an AxisCAD drawing as a block", () => new UiActionCommand("INSERTFILE", InsertDrawingFile), Repeatable: false));
        _registry.Register(new CommandDescriptor("PROPERTIES", ["PR"], "Show or hide the inspector", () => new UiActionCommand("PROPERTIES", ToggleInspector), Repeatable: false));
    }

    // ---------------------------------------------------------------- document session

    /// <summary>Opens a drawing in a new tab and makes it active. An untouched empty drawing in the active tab is replaced.</summary>
    private DocumentSession OpenSession(CadDocument document, string? path)
    {
        var replace = _active is { IsPristine: true } ? _active : null;
        var number = replace?.Number ?? _nextDrawingNumber++;
        var engine = new CommandEngine(document, _registry, new SelectionSet(), this) { Drafting = _drafting, Clipboard = _clipboard, FileWriter = this };
        var session = new DocumentSession(document, engine, path, number);
        var index = replace is null ? _sessions.Count : _sessions.IndexOf(replace);
        _sessions.Insert(index, session);
        Activate(session);
        if (replace is not null)
        {
            _sessions.Remove(replace);
            RebuildTabs();
        }

        return session;
    }

    /// <summary>
    /// Switches the window to <paramref name="session"/>. The previous tab's active command is cancelled first (UI-04:
    /// a command never continues in, or commits to, a drawing that is not shown), and its view and console are kept.
    /// </summary>
    private void Activate(DocumentSession session)
    {
        if (ReferenceEquals(session, _active))
        {
            return;
        }

        _snapMemory.Clear(); // picked-up lines belong to the drawing they were in

        if (_active is { } previous)
        {
            CancelWindowSelection();
            _panning = false;
            if (_engine.Active is { } running && running is not UiActionCommand)
            {
                _engine.Cancel();
                AppendHistory($"{running.Name} cancelled: switched to another drawing.");
            }

            previous.View = _view;
            previous.ViewInitialized = _viewInitialized;
            previous.ViewSpace = _viewSpace;
            previous.History = HistoryBox.Text;
            _document.Changed -= OnDocumentChanged;
            _engine.StateChanged -= OnEngineStateChanged;
            _engine.MessagePosted -= OnEngineMessage;
            _engine.Selection.Changed -= OnSelectionChanged;
        }

        _active = session;
        _document = session.Document;
        _engine = session.Engine;
        _view = session.View;
        _viewHistory = session.ViewHistory;
        _viewInitialized = session.ViewInitialized;
        _viewSpace = session.ViewInitialized ? session.ViewSpace : _document.State.ActiveLayoutId;
        _document.Changed += OnDocumentChanged;
        _engine.StateChanged += OnEngineStateChanged;
        _engine.MessagePosted += OnEngineMessage;
        _engine.Selection.Changed += OnSelectionChanged;
        HistoryBox.Text = session.History;
        HistoryBox.ScrollToEnd();

        if (!_viewInitialized && Canvas.ActualWidth > 1)
        {
            _view = _view.WithViewport(Canvas.ActualWidth, Canvas.ActualHeight);
            FitSpace();
            _viewInitialized = true;
        }
        else if (_viewInitialized && Canvas.ActualWidth > 1)
        {
            _view = _view.WithViewport(Canvas.ActualWidth, Canvas.ActualHeight); // the window may have been resized meanwhile
        }

        RebuildTabs();
        SyncViewSpace();
        RefreshAll();
    }

    /// <summary>
    /// Closes a tab after offering to save it. Closing the last tab leaves a new empty drawing. A drawing's block
    /// editor tabs are closed first; a block editor tab offers to put its changes back into its drawing.
    /// </summary>
    private bool CloseSession(DocumentSession session)
    {
        foreach (var editor in _sessions.Where(s => ReferenceEquals(s.EditingBlock?.Parent, session)).ToList())
        {
            if (!CloseSession(editor))
            {
                return false;
            }
        }

        Activate(session);
        if (session.EditingBlock is { } editing)
        {
            if (!ConfirmBlockChanges(session))
            {
                return false;
            }

            _sessions.Remove(session);
            Activate(_sessions.Contains(editing.Parent) ? editing.Parent : _sessions[0]);
            RebuildTabs();
            return true;
        }

        if (!ConfirmDiscardChanges())
        {
            return false;
        }

        DiscardRecovery(session); // saved or changes discarded: the autosave copy is no longer needed
        var index = _sessions.IndexOf(session);
        if (_sessions.Count == 1)
        {
            OpenSessionAfterClose(session.Document.State.Units, session);
            return true;
        }

        Activate(_sessions[index == _sessions.Count - 1 ? index - 1 : index + 1]);
        _sessions.Remove(session);
        RebuildTabs();
        return true;
    }

    private void OpenSessionAfterClose(LengthUnit units, DocumentSession closing)
    {
        var engine = new CommandEngine(new CadDocument(units), _registry, new SelectionSet(), this) { Drafting = _drafting, Clipboard = _clipboard, FileWriter = this };
        var fresh = new DocumentSession(engine.Document, engine, null, _nextDrawingNumber++);
        _sessions.Add(fresh);
        Activate(fresh);
        _sessions.Remove(closing);
        RebuildTabs();
    }

    private void CycleTabs(int step)
    {
        if (_sessions.Count > 1 && _active is not null)
        {
            var i = (_sessions.IndexOf(_active) + step + _sessions.Count) % _sessions.Count;
            Activate(_sessions[i]);
        }
    }

    private void RebuildTabs()
    {
        DocumentTabs.Children.Clear();
        foreach (var session in _sessions)
        {
            var active = ReferenceEquals(session, _active);
            var marker = session.Document.IsDirty ? " •" : string.Empty;
            var name = new Button
            {
                Style = (Style)FindResource("TabButton"),
                Content = session.Name + marker,
                ToolTip = session.FilePath ?? "Not saved yet",
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
            };
            AutomationProperties.SetName(name, $"Drawing tab {session.Name}{(active ? ", active" : string.Empty)}");
            name.Click += (_, _) =>
            {
                Activate(session);
                Canvas.Focus();
            };
            var close = new Button
            {
                Style = (Style)FindResource("TabButton"),
                Content = "×",
                ToolTip = $"Close {session.Name} (Ctrl+W)",
                Padding = new Thickness(6, 0, 6, 0),
            };
            AutomationProperties.SetName(close, $"Close {session.Name}");
            close.Click += (_, _) =>
            {
                CloseSession(session);
                Canvas.Focus();
            };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(name);
            panel.Children.Add(close);
            var tab = new Border
            {
                BorderThickness = new Thickness(1, 1, 1, 0),
                CornerRadius = new CornerRadius(4, 4, 0, 0),
                Margin = new Thickness(0, 0, 2, 0),
                Padding = new Thickness(6, 2, 2, 2),
                Child = panel,
            };
            tab.SetResourceReference(Border.BackgroundProperty, active ? "CanvasBrush" : "PanelBrush"); // follows theme changes
            tab.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            DocumentTabs.Children.Add(tab);
        }

    }

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        Selection.Reconcile(_document.State);
        SyncViewSpace();
        ShowNewObjects(e);
        RebuildLayoutTabs();
        RefreshTitle();
        RefreshUndoRedo();
        RefreshUnits();
        RefreshInspector();
        RefreshLayers();
        UpdateCursorWorld();
        InvalidateCanvas();
    }

    private void OnEngineStateChanged(object? sender, EventArgs e)
    {
        RefreshToolState();
        RefreshUndoRedo();
        UpdateCursorWorld(); // the prompt (anchor, point input) may have changed
        InvalidateCanvas();
        if (_engine.Prompt.Has(PromptInput.Text | PromptInput.Paragraph) && !_paragraphPending)
        {
            // After the current input event finishes, so the dialog does not re-enter the engine mid-dispatch.
            _paragraphPending = true;
            Dispatcher.BeginInvoke(ShowParagraphEditor, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private bool _paragraphPending;

    /// <summary>Multi-line text entry for MTEXT/TEXTEDIT; Cancel cancels the command.</summary>
    private void ShowParagraphEditor()
    {
        try
        {
            var prompt = _engine.Prompt;
            if (!prompt.Has(PromptInput.Text | PromptInput.Paragraph))
            {
                return;
            }

            var dialog = new ParagraphDialog(_engine.Active?.Name ?? "Text", prompt.Message, prompt.InitialText ?? string.Empty) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                _engine.SubmitText(dialog.Value);
            }
            else
            {
                _engine.Cancel();
            }
        }
        finally
        {
            _paragraphPending = false;
            Canvas.Focus();
        }
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        RefreshInspector();
        InvalidateCanvas();
        ScheduleAutomationRefresh();
        AnnounceSelection();
    }

    private void OnEngineMessage(object? sender, CommandMessage message)
    {
        AppendHistory(message.Kind == CommandMessageKind.Error ? "! " + message.Text : message.Text);
        if (message.Kind != CommandMessageKind.Echo)
        {
            Announce(message.Text, message.Kind == CommandMessageKind.Error);
            StatusMessage.Text = message.Text;
            StatusMessage.Foreground = (Brush)FindResource(message.Kind == CommandMessageKind.Error ? "ErrorBrush" : "TextBrush");
        }
    }

    private void AppendHistory(string line)
    {
        if (HistoryBox.LineCount > MaxHistoryLines)
        {
            var text = HistoryBox.Text;
            HistoryBox.Text = text[(text.IndexOf('\n', StringComparison.Ordinal) + 1)..];
        }

        if (HistoryBox.Text.Length > 0)
        {
            HistoryBox.AppendText(Environment.NewLine);
        }

        HistoryBox.AppendText(line);
        HistoryBox.ScrollToEnd();
    }

    // ---------------------------------------------------------------- commands

    private void OnAnnoScaleButton(object sender, RoutedEventArgs e)
    {
        RunCommand("ANNOSCALE");
        CommandInput.Focus();
    }

    private void RunCommand(string name)
    {
        _engine.Start(name);
        if (!CommandInput.IsKeyboardFocused)
        {
            Canvas.Focus();
        }
    }

    private void OnCommandButton(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string name })
        {
            RunCommand(name);
        }
    }

    private void OnToolButton(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string name } button)
        {
            if (_engine.Active?.Name == name)
            {
                _engine.Cancel(); // clicking the active tool again cancels it
            }
            else
            {
                RunCommand(name);
            }

            button.IsChecked = _engine.Active?.Name == name;
        }
    }

    private void OnOptionButton(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string keyword })
        {
            _engine.SubmitText(keyword);
            Canvas.Focus();
        }
    }

    private void SubmitCommandLine()
    {
        var text = CommandInput.Text;
        CommandInput.Clear();
        _engine.SubmitText(text);
    }

    private void OnCommandTextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshDynamicInput();
        var text = CommandInput.Text.Trim();
        if (_engine.IsIdle && text.Length > 0 && !text.Contains(' ', StringComparison.Ordinal))
        {
            var matches = _registry.Complete(text).Select(d => d.Name).Take(6).ToList();
            SuggestionText.Text = matches.Count > 0 ? string.Join("  ", matches) : "no matching command";
        }
        else
        {
            SuggestionText.Text = string.Empty;
        }
    }

    // ---------------------------------------------------------------- keyboard

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // F6 / Shift+F6 move between the window's areas from anywhere, property fields included (D-056).
        if (e.Key == Key.F6 && (Keyboard.Modifiers & ~ModifierKeys.Shift) == ModifierKeys.None)
        {
            e.Handled = FocusNextArea(backwards: (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            return;
        }

        var focused = Keyboard.FocusedElement;
        var inCommandLine = ReferenceEquals(focused, CommandInput);
        if (focused is TextBox && !inCommandLine)
        {
            return; // other text fields keep normal editing keys
        }

        // Enter/Space/Delete belong to the drawing only when the canvas or command line has focus;
        // buttons, lists and check boxes keep their normal keyboard behaviour (U-01).
        var drawingFocus = inCommandLine || focused is null || ReferenceEquals(focused, Canvas) || ReferenceEquals(focused, this);
        if (!drawingFocus && e.Key is Key.Enter or Key.Space or Key.Delete)
        {
            return;
        }

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var commandTextEmpty = CommandInput.Text.Length == 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        switch (key)
        {
            case Key.Escape:
                if (CancelImport())
                {
                }
                else if (CancelWindowSelection())
                {
                }
                else if (!commandTextEmpty)
                {
                    CommandInput.Clear();
                }
                else if (!_engine.Cancel())
                {
                    if (Selection.Count > 0)
                    {
                        Announce("Selection cleared.");
                    }

                    Selection.Clear();
                }

                e.Handled = true;
                break;

            case Key.Enter:
                if (inCommandLine)
                {
                    SubmitCommandLine();
                }
                else
                {
                    _engine.Enter();
                }

                e.Handled = true;
                break;

            // Space acts as Enter unless it is part of typed input for an active command (e.g. 12' 6").
            // Text prompts (names, text content) take a literal space.
            case Key.Space when !ctrl && (_engine.IsIdle || (commandTextEmpty && !_engine.Prompt.Has(PromptInput.Text))):
                if (inCommandLine)
                {
                    SubmitCommandLine();
                }
                else
                {
                    _engine.Enter();
                }

                e.Handled = true;
                break;

            case Key.F3:
            case Key.F5:
            case Key.F7:
            case Key.F8:
            case Key.F9:
            case Key.F11:
            case Key.F12:
            // Shift+F10 is the keyboard's context-menu key (the OSNAP button's snap list), so only plain F10 flips polar.
            case Key.F10 when !shift:
                FlipDrafting(key);
                e.Handled = true;
                break;

            case Key.Z when ctrl && commandTextEmpty:
                UndoShortcut();
                e.Handled = true;
                break;
            case Key.Y when ctrl && commandTextEmpty:
                RunCommand("REDO");
                e.Handled = true;
                break;
            case Key.S when ctrl:
                RunCommand(shift ? "SAVEAS" : "SAVE");
                e.Handled = true;
                break;
            case Key.O when ctrl:
                RunCommand("OPEN");
                e.Handled = true;
                break;
            case Key.P when ctrl:
                RunCommand("PLOT");
                e.Handled = true;
                break;
            case Key.N when ctrl:
                RunCommand("NEW");
                e.Handled = true;
                break;
            case Key.W when ctrl:
            case Key.F4 when ctrl:
                RunCommand("CLOSE");
                e.Handled = true;
                break;
            case Key.Tab when ctrl:
                CycleTabs(shift ? -1 : 1);
                e.Handled = true;
                break;
            case Key.A when ctrl && shift && commandTextEmpty:
                ToggleGroupSelection();
                e.Handled = true;
                break;
            case Key.A when ctrl && commandTextEmpty && _engine.IsIdle:
                RunCommand("SELECTALL");
                e.Handled = true;
                break;
            // Objects to and from the clipboard (D-063); with text in the command line these keys edit the text.
            case Key.C when ctrl && commandTextEmpty && drawingFocus:
                RunCommand(shift ? "COPYBASE" : "COPYCLIP");
                e.Handled = true;
                break;
            case Key.X when ctrl && commandTextEmpty && drawingFocus:
                RunCommand("CUTCLIP");
                e.Handled = true;
                break;
            case Key.V when ctrl && commandTextEmpty && drawingFocus:
                RunCommand(shift ? "PASTEORIG" : "PASTECLIP");
                e.Handled = true;
                break;
            case Key.Delete when commandTextEmpty && _engine.IsIdle && Selection.Count > 0:
                RunCommand("ERASE");
                e.Handled = true;
                break;
        }
    }

    /// <summary>Ctrl+Z inside LINE/PLINE removes the last staged point; otherwise undoes the last transaction.</summary>
    private void UndoShortcut()
    {
        if (_engine.Active is { } active && active.Prompt.MatchOption("U") is not null)
        {
            _engine.SubmitText("U");
        }
        else
        {
            RunCommand("UNDO");
        }
    }

    /// <summary>Typing while the canvas has focus goes to the command line.</summary>
    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0]))
        {
            return;
        }

        CommandInput.Focus();
        CommandInput.AppendText(e.Text);
        CommandInput.CaretIndex = CommandInput.Text.Length;
        e.Handled = true;
    }

    private void OnStatusToggle(object sender, RoutedEventArgs e)
    {
        if (sender == IsoToggle)
        {
            _drafting.Isometric = !_drafting.Isometric;
            StatusMessage.Text = _drafting.Isometric
                ? $"Isometric drafting on, {Isometric.Describe(_drafting.IsoPlane).ToLowerInvariant()} plane (F5 changes the plane)"
                : "Isometric drafting off";
            StatusMessage.Foreground = (Brush)FindResource("TextBrush");
            RefreshDraftingToggles();
            return;
        }

        var key = sender == GridToggle ? Key.F7 : sender == SnapToggle ? Key.F9 : sender == OrthoToggle ? Key.F8 : sender == PolarToggle ? Key.F10
            : sender == OtrackToggle ? Key.F11 : sender == DynToggle ? Key.F12 : Key.F3;
        FlipDrafting(key);
    }

    /// <summary>Flips one drafting aid in the session settings; the toggles are refreshed from those settings.</summary>
    private void FlipDrafting(Key key)
    {
        var d = _drafting;
        if (key == Key.F5)
        {
            d.IsoPlane = Isometric.Next(d.IsoPlane);
            StatusMessage.Text = $"Isometric plane: {Isometric.Describe(d.IsoPlane).ToLowerInvariant()}"
                + (d.Isometric ? string.Empty : " (isometric drafting is off: click ISO or type ISODRAFT)");
            StatusMessage.Foreground = (Brush)FindResource("TextBrush");
            RefreshDraftingToggles();
            return;
        }

        (string Name, bool On) result = key switch
        {
            Key.F11 => ("Object snap tracking", d.ObjectTracking = !d.ObjectTracking),
            Key.F12 => ("Dynamic input", d.DynamicInput = !d.DynamicInput),
            Key.F3 => ("Object snap", d.ObjectSnap = !d.ObjectSnap),
            Key.F7 => ("Grid", d.Grid = !d.Grid),
            Key.F8 => ("Ortho", d.Ortho = !d.Ortho),
            Key.F9 => ("Snap", d.GridSnap = !d.GridSnap),
            _ => ("Polar tracking", d.Polar = !d.Polar),
        };
        StatusMessage.Text = $"{result.Name} {(result.On ? "on" : "off")}";
        StatusMessage.Foreground = (Brush)FindResource("TextBrush");
        RefreshDraftingToggles();
    }

    private void OnDraftingChanged(object? sender, EventArgs e) => RefreshDraftingToggles();

    private void RefreshDraftingToggles()
    {
        GridToggle.IsChecked = _drafting.Grid;
        SnapToggle.IsChecked = _drafting.GridSnap;
        OrthoToggle.IsChecked = _drafting.Ortho;
        PolarToggle.IsChecked = _drafting.Polar;
        OsnapToggle.IsChecked = _drafting.ObjectSnap;
        OtrackToggle.IsChecked = _drafting.ObjectTracking;
        DynToggle.IsChecked = _drafting.DynamicInput;
        IsoToggle.IsChecked = _drafting.Isometric;
        IsoToggle.Content = "ISO " + Isometric.Describe(_drafting.IsoPlane);
        IsoToggle.ToolTip = $"Isometric drafting: ORTHO, grid snap and the grid follow the {Isometric.Describe(_drafting.IsoPlane).ToLowerInvariant()} plane; F5 changes the plane; ELLIPSE offers isocircles";
        LineweightToggle.IsChecked = _showLineweights;
        foreach (var toggle in _constraintToggles)
        {
            toggle.IsChecked = _drafting.ShowConstraints;
        }

        PolarToggle.ToolTip = $"Polar tracking (F10), every {_drafting.PolarIncrementDegrees.ToString("G", CultureInfo.InvariantCulture)}°; POLAR command changes it; turns ORTHO off";
        OsnapToggle.ToolTip = $"Object snap (F3): {Commands.Edit.OsnapCommand.Describe(_drafting.Modes)}. Right-click (or Shift+F10) to choose snaps";
        UpdateCursorWorld();
        InvalidateCanvas();
    }

    // ---------------------------------------------------------------- files

    private bool ConfirmDiscardChanges()
    {
        if (!_document.IsDirty)
        {
            return true;
        }

        var answer = MessageBox.Show(this, $"Save changes to {DocumentName}?", "AxisCAD", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return answer switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void NewDrawing()
    {
        var dialog = new NewDrawingDialog(_document.State.Units) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Setup is { } setup)
        {
            var session = OpenSession(setup.Create(), null);
            session.HomeArea = setup.SheetArea;
            FitSpace();
            AfterViewChange();
            StatusMessage.Text = $"New drawing in {UnitConversion.Abbreviation(setup.Units)}. {setup.Describe()}";
        }
    }

    private void OpenDrawing()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Drawings (*.axcad;*.dxf)|*.axcad;*.dxf|AxisCAD drawing (*.axcad)|*.axcad|DXF drawing (*.dxf)|*.dxf",
            CheckFileExists = true,
            Title = "Open drawing",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        OpenPath(dialog.FileName);
    }

    private void OpenPath(string path)
    {
        if (IsDxf(path))
        {
            ImportDxf(path);
            return;
        }

        if (_sessions.FirstOrDefault(s => s.IsSameFile(path)) is { } open)
        {
            Activate(open);
            StatusMessage.Text = $"{Path.GetFileName(path)} is already open.";
            return;
        }

        try
        {
            var loaded = NativeFormat.Load(path);
            var state = LoadReferences(loaded.State, Path.GetDirectoryName(Path.GetFullPath(path)));
            OpenSession(new CadDocument(loaded.DocumentId, state), Path.GetFullPath(path));
            StatusMessage.Text = $"Opened {Path.GetFileName(path)} ({loaded.State.Entities.Count:N0} object{(loaded.State.Entities.Count == 1 ? "" : "s")}).";
            RememberRecent(path);
        }
        catch (Exception ex) when (ex is NativeFormatException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write("open-failed", ex);
            MessageBox.Show(this, $"The drawing could not be opened.\n\n{ex.Message}\n\nNo open drawing was changed.",
                "Open drawing", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool Save() => _active!.EditingBlock is not null ? SaveBlock(_active) : _active.FilePath is { } path ? SaveTo(path) : SaveAs();

    private bool SaveAs()
    {
        if (_active!.EditingBlock is not null)
        {
            SetStatus("A block being edited has no file of its own: Save puts it back into its drawing.", error: true);
            return false;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "AxisCAD drawing (*.axcad)|*.axcad",
            DefaultExt = NativeFormat.FileExtension,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = DocumentName,
            Title = "Save drawing as",
        };
        return dialog.ShowDialog(this) == true && SaveTo(dialog.FileName);
    }

    private bool SaveTo(string path)
    {
        try
        {
            if (_sessions.FirstOrDefault(s => !ReferenceEquals(s, _active) && s.IsSameFile(path)) is { } other)
            {
                MessageBox.Show(this, $"{Path.GetFileName(path)} is open in another tab ({other.Name}). Close that tab first, or choose another name.",
                    "Save drawing", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            NativeFormat.Save(path, _document.DocumentId, _document.State);
            _active!.FilePath = path;
            _active.UntitledName = null;
            _document.MarkSaved();
            DiscardRecovery(_active);
            RememberRecent(path);
            StatusMessage.Text = $"Saved {Path.GetFileName(path)}.";
            StatusMessage.Foreground = (Brush)FindResource("TextBrush");
            RefreshTitle();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Write("save-failed", ex);
            MessageBox.Show(this, $"The drawing was not saved.\n\n{ex.Message}\n\nAny existing file was left unchanged.",
                "Save drawing", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    /// <summary>Offers to save every changed drawing, tab by tab; Cancel on any of them keeps the window open.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _engine.Cancel();

        // Block editors first: saving one changes its drawing.
        foreach (var session in _sessions.OrderBy(s => s.EditingBlock is null).ToList())
        {
            if (!session.Document.IsDirty)
            {
                continue;
            }

            Activate(session);
            if (!(session.EditingBlock is not null ? ConfirmBlockChanges(session) : ConfirmDiscardChanges()))
            {
                e.Cancel = true;
                return;
            }
        }
    }

    // ---------------------------------------------------------------- units and theme

    private void OnUnitsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUnitsEvent || UnitsCombo.SelectedItem is not ComboBoxItem { Tag: string tag })
        {
            return;
        }

        var target = Enum.Parse<LengthUnit>(tag);
        var current = _document.State.Units;
        if (target == current)
        {
            return;
        }

        _engine.Cancel();
        bool? rescale = false;
        if (!_document.State.Entities.IsEmpty)
        {
            rescale = AskRescale(current, target);
        }

        if (rescale is null)
        {
            RefreshUnits(); // cancelled: show the real units again
            return;
        }

        try
        {
            UnitChange.Apply(_document, target, rescale.Value);
            StatusMessage.Text = $"Units changed to {UnitConversion.Abbreviation(target)} ({(rescale.Value ? "rescaled" : "reinterpreted")}).";
        }
        catch (TransactionException ex)
        {
            MessageBox.Show(this, ex.Message, "Change units", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        RefreshUnits();
        UpdateCursorWorld();
    }

    private bool? AskRescale(LengthUnit from, LengthUnit to)
    {
        var f = UnitConversion.Abbreviation(from);
        var t = UnitConversion.Abbreviation(to);
        if (!UnitChange.CanRescale(from, to))
        {
            var ok = MessageBox.Show(this,
                $"Unitless drawings have no physical size, so geometry keeps its numbers (1 {f} becomes 1 {t}).\n\nContinue?",
                "Change units", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            return ok == MessageBoxResult.OK ? false : null;
        }

        var example = UnitConversion.Convert(1, from, to).ToString("G6", CultureInfo.InvariantCulture);
        var answer = MessageBox.Show(this,
            $"Change drawing units from {f} to {t}.\n\n" +
            $"Yes — Rescale: keep physical size (1 {f} becomes {example} {t}).\n" +
            $"No — Reinterpret: keep the numbers (1 {f} becomes 1 {t}).\n" +
            "Cancel — keep current units.",
            "Change units", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };
    }

    private void OnToggleTheme(object sender, RoutedEventArgs e)
    {
        ApplyTheme(!_dark);
        SavePreferences();
    }

    private void ApplyTheme(bool dark)
    {
        _dark = dark;
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        dictionaries[0] = new ResourceDictionary { Source = new Uri(_dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative) };
        ThemeButton.Content = _dark ? "Light theme" : "Dark theme";
        if (_active is not null)
        {
            // Code-built rows take their brushes when they are built, so rebuild them with the new theme's.
            RefreshInspector();
            RefreshLayers();
            StatusMessage.Foreground = (Brush)FindResource("TextBrush");
            InvalidateCanvas();
        }
    }

    // ---------------------------------------------------------------- panels

    private void RefreshAll()
    {
        RefreshTitle();
        RefreshUndoRedo();
        RefreshUnits();
        RefreshToolState();
        RefreshInspector();
        RefreshLayers();
        RefreshZoomText();
        RebuildLayoutTabs();
        InvalidateCanvas();
    }

    private void RefreshTitle()
    {
        var marker = _document.IsDirty ? " •" : string.Empty;
        Title = $"{DocumentName}{marker} — AxisCAD";
        RebuildTabs();
    }

    private void RefreshUndoRedo()
    {
        _undoButton.IsEnabled = _document.CanUndo;
        _redoButton.IsEnabled = _document.CanRedo;
        _undoButton.ToolTip = _document.UndoDescription is { } u ? $"Undo {u} (Ctrl+Z)" : "Nothing to undo";
        _redoButton.ToolTip = _document.RedoDescription is { } r ? $"Redo {r} (Ctrl+Y)" : "Nothing to redo";
    }

    private void RefreshUnits()
    {
        _suppressUnitsEvent = true;
        UnitsCombo.SelectedItem = UnitsCombo.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == _document.State.Units.ToString());
        _suppressUnitsEvent = false;
        var annotation = AnnotationScaling.Describe(_document.State.AnnotationScale);
        AnnoScaleButton.Content = "Anno " + annotation;
        AutomationProperties.SetName(AnnoScaleButton, "Annotation scale " + annotation);
        RefreshViewLabel();
    }

    private void RefreshToolState()
    {
        var active = _engine.Active;
        ToolNameText.Text = active?.Name ?? string.Empty;
        var prompt = _engine.Prompt;
        ToolPromptText.Text = active is null ? "Select objects or type a command" : prompt.Display;
        PromptText.Text = active is null ? "Command:" : prompt.Display;
        AnnouncePrompt(ToolPromptText.Text);

        OptionButtons.Children.Clear();
        foreach (var option in prompt.Options)
        {
            var b = new Button
            {
                Style = (Style)FindResource("BarButton"),
                Content = option.Label,
                Tag = option.Keyword,
                ToolTip = $"Option {option.Label} (type {option.Keyword})",
            };
            b.Click += OnOptionButton;
            OptionButtons.Children.Add(b);
        }

        foreach (var toggle in _toolToggles)
        {
            toggle.IsChecked = toggle.Tag is string name && name == active?.Name;
        }

        if (active is null)
        {
            CursorInfoText.Text = string.Empty;
        }

        OnCommandTextChanged(CommandInput, null!);
    }
}
