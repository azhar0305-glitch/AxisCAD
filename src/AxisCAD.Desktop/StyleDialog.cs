using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using AxisCAD.Commands.Properties;
using AxisCAD.Model;

namespace AxisCAD.Desktop;

/// <summary>
/// The dimension, text and leader style dialog (D-061): the styles on the left (New, Set current), the selected style's
/// settings on the right. Edits stay in a <see cref="StyleTableDraft{TStyle, TId}"/> until OK, which commits the whole
/// table through <paramref name="commit"/> as one undo step; Cancel or Esc changes nothing.
/// </summary>
internal sealed class StyleDialog<TStyle, TId> : Window
    where TStyle : class
    where TId : struct
{
    private readonly StyleTableDraft<TStyle, TId> _draft;
    private readonly IReadOnlyList<StyleField<TStyle>> _fields;
    private readonly Func<TStyle, string>? _sample;
    private readonly Func<IReadOnlyList<TStyle>, TId, EditResult> _commit;
    private readonly ListBox _list = new() { MinHeight = 220, MinWidth = 180 };
    private readonly List<Control> _editors = [];
    private readonly TextBlock _sampleText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), MaxWidth = 380 };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 560, Visibility = Visibility.Collapsed };
    private readonly bool _showList;
    private bool _loading;

    public StyleDialog(string title, StyleTableDraft<TStyle, TId> draft, IReadOnlyList<StyleField<TStyle>> fields,
        Func<IReadOnlyList<TStyle>, TId, EditResult> commit, Func<TStyle, string>? sample = null, bool showList = true)
    {
        _showList = showList;
        _draft = draft;
        _fields = fields;
        _commit = commit;
        _sample = sample;
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 12.5;
        SetResourceReference(BackgroundProperty, "PanelBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        _sampleText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _error.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
        LiveText.SetMode(_error, System.Windows.Automation.AutomationLiveSetting.Assertive);
        Content = Build();
        WindowFit.ToWorkArea(this);
        RefreshList();
        ShowSelected();
        Loaded += (_, _) =>
        {
            if (!_showList)
            {
                _editors.FirstOrDefault()?.Focus();
                return;
            }

            _list.Focus();
            if (_list.ItemContainerGenerator.ContainerFromIndex(_list.SelectedIndex) is ListBoxItem item)
            {
                item.Focus();
            }
        };
    }

    /// <summary>What OK did, for the status bar (null when the dialog was cancelled).</summary>
    public string? ResultMessage { get; private set; }

    private UIElement Build()
    {
        var root = new Grid { Margin = new Thickness(18) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        if (_showList)
        {
            root.Children.Add(BuildList());
        }

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        StackPanel? column = null;
        Grid? grid = null;
        for (var i = 0; i < _fields.Count; i++)
        {
            var field = _fields[i];
            if (grid is null || field.Group is not null)
            {
                column = new StackPanel { Margin = new Thickness(column is null ? 0 : 24, 0, 0, 0) };
                column.Children.Add(Heading(field.Group ?? "Settings"));
                grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
                column.Children.Add(grid);
                right.Children.Add(column);
            }

            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var editor = MakeEditor(field);
            _editors.Add(editor);
            if (field.Kind != StyleFieldKind.Check)
            {
                var label = new Label { Content = field.Label, Target = editor, Padding = new Thickness(0, 4, 12, 4), VerticalAlignment = VerticalAlignment.Center };
                label.SetResourceReference(ForegroundProperty, "TextBrush");
                Grid.SetRow(label, row);
                grid.Children.Add(label);
                Grid.SetColumn(editor, 1);
            }
            else
            {
                Grid.SetColumnSpan(editor, 2);
            }

            Grid.SetRow(editor, row);
            grid.Children.Add(editor);
        }

        var settings = new StackPanel();
        settings.Children.Add(right);
        if (_sample is not null)
        {
            settings.Children.Add(_sampleText);
        }

        Grid.SetColumn(settings, _showList ? 1 : 0);
        root.Children.Add(settings);

        Grid.SetRow(_error, 1);
        Grid.SetColumnSpan(_error, 2);
        root.Children.Add(_error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => OnOk();
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 });
        Grid.SetRow(buttons, 2);
        Grid.SetColumnSpan(buttons, 2);
        root.Children.Add(buttons);
        return root;
    }

    private StackPanel BuildList()
    {
        var left = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
        left.Children.Add(Heading("Styles"));
        _list.SetResourceReference(BackgroundProperty, "CanvasBrush");
        _list.SetResourceReference(ForegroundProperty, "TextBrush");
        _list.SetResourceReference(BorderBrushProperty, "InputBorderBrush");
        _list.ItemContainerStyle = ItemStyle();
        AutomationProperties.SetName(_list, "Styles");
        AutomationProperties.SetHelpText(_list, "(current) marks the style new objects use.");
        _list.SelectionChanged += (_, _) => OnSelectionChanged();
        left.Children.Add(_list);
        var listButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        listButtons.Children.Add(MakeButton("_New", "Adds a copy of the selected style.", OnNew));
        listButtons.Children.Add(MakeButton("Set _current", "New objects use the current style.", OnSetCurrent));
        left.Children.Add(listButtons);
        return left;
    }

    /// <summary>
    /// List rows in the theme's colours (the system list style keeps light-blue rows in the dark theme): the selected row
    /// is raised and marked with an accent bar, so selection is not shown by colour alone.
    /// </summary>
    private static Style ItemStyle()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.PaddingProperty, new Thickness(6, 3, 6, 3));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(3, 0, 0, 0));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Background)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding(nameof(BorderBrush)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = border }));
        style.Setters.Add(new Setter(BackgroundProperty, System.Windows.Media.Brushes.Transparent));
        style.Setters.Add(new Setter(BorderBrushProperty, System.Windows.Media.Brushes.Transparent));
        style.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("TextBrush")));
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("PanelRaisedBrush")));
        selected.Setters.Add(new Setter(BorderBrushProperty, new DynamicResourceExtension("AccentBrush")));
        style.Triggers.Add(selected);
        return style;
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };

    private static Button MakeButton(string content, string help, Action click)
    {
        var b = new Button { Content = content, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), ToolTip = help };
        AutomationProperties.SetHelpText(b, help);
        b.Click += (_, _) => click();
        return b;
    }

    private Control MakeEditor(StyleField<TStyle> field)
    {
        Control editor;
        switch (field.Kind)
        {
            case StyleFieldKind.Choice:
                var combo = new ComboBox { ItemsSource = field.Choices, Margin = new Thickness(0, 3, 0, 3) };
                combo.SelectionChanged += (_, _) =>
                {
                    if (!_loading && combo.SelectedItem is string choice)
                    {
                        Apply(field, choice);
                    }
                };
                editor = combo;
                break;
            case StyleFieldKind.Check:
                var check = new CheckBox { Content = field.Label, Margin = new Thickness(0, 6, 0, 3) };
                check.SetResourceReference(ForegroundProperty, "TextBrush");
                check.Click += (_, _) => Apply(field, check.IsChecked == true ? "true" : "false");
                editor = check;
                break;
            default:
                var box = new TextBox { Margin = new Thickness(0, 3, 0, 3) };
                box.LostKeyboardFocus += (_, _) => ApplyText(field, box);
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        ApplyText(field, box);
                    }
                };
                editor = box;
                break;
        }

        AutomationProperties.SetName(editor, field.Label);
        if (field.Help is not null)
        {
            AutomationProperties.SetHelpText(editor, field.Help);
            editor.ToolTip = field.Help;
        }

        return editor;
    }

    private void ApplyText(StyleField<TStyle> field, TextBox box)
    {
        if (!_loading && !box.IsReadOnly && box.Text != field.Get(_draft.SelectedStyle))
        {
            Apply(field, box.Text);
        }
    }

    private bool Apply(StyleField<TStyle> field, string text)
    {
        var error = _draft.Set(field, text);
        if (error is not null)
        {
            ShowError(error);
            return false;
        }

        ClearError();
        var selected = _draft.Selected;
        RefreshList();
        _draft.Selected = selected;
        ShowSelected();
        return true;
    }

    /// <summary>Applies every text field of the selected style that differs from it; false when one is rejected.</summary>
    private bool ApplyPendingText()
    {
        for (var i = 0; i < _fields.Count; i++)
        {
            if (_editors[i] is TextBox { IsReadOnly: false } box && box.Text != _fields[i].Get(_draft.SelectedStyle) && !Apply(_fields[i], box.Text))
            {
                box.Focus();
                box.SelectAll();
                return false;
            }
        }

        return true;
    }

    private void OnSelectionChanged()
    {
        if (_loading || _list.SelectedIndex < 0 || _list.SelectedIndex == _draft.Selected)
        {
            return;
        }

        var target = _list.SelectedIndex;
        if (!ApplyPendingText())
        {
            _loading = true;
            _list.SelectedIndex = _draft.Selected;
            _loading = false;
            return;
        }

        _draft.Selected = target;
        ShowSelected();
    }

    private void OnNew()
    {
        if (!ApplyPendingText())
        {
            return;
        }

        _draft.AddCopyOfSelected();
        RefreshList();
        ShowSelected();
        if (_editors.FirstOrDefault() is TextBox name)
        {
            name.Focus();
            name.SelectAll();
        }
    }

    private void OnSetCurrent()
    {
        if (!ApplyPendingText())
        {
            return;
        }

        _draft.MakeSelectedCurrent();
        RefreshList();
    }

    private void OnOk()
    {
        if (!ApplyPendingText())
        {
            return;
        }

        var result = _commit(_draft.Styles, _draft.Current);
        if (!result.Success)
        {
            ShowError(result.Message);
            return;
        }

        ResultMessage = result.Message;
        DialogResult = true;
    }

    private void RefreshList()
    {
        _loading = true;
        var selected = _draft.Selected;
        _list.Items.Clear();
        foreach (var style in _draft.Styles)
        {
            _list.Items.Add(new ListBoxItem { Content = _draft.ListName(style), FontWeight = _draft.IsCurrent(style) ? FontWeights.SemiBold : FontWeights.Normal });
        }

        _list.SelectedIndex = selected;
        _loading = false;
    }

    private void ShowSelected()
    {
        _loading = true;
        var style = _draft.SelectedStyle;
        _list.SelectedIndex = _draft.Selected;
        for (var i = 0; i < _fields.Count; i++)
        {
            var field = _fields[i];
            var value = field.Get(style);
            var readOnly = field.IsReadOnly?.Invoke(style) == true;
            switch (_editors[i])
            {
                case TextBox box:
                    box.Text = value;
                    box.IsReadOnly = readOnly;
                    break;
                case ComboBox combo:
                    combo.SelectedItem = value;
                    break;
                case CheckBox check:
                    check.IsChecked = value == "true";
                    break;
            }
        }

        if (_sample is not null)
        {
            _sampleText.Text = _sample(style);
        }

        _loading = false;
    }

    private void ShowError(string message)
    {
        _error.Text = message;
        _error.Visibility = Visibility.Visible;
        LiveText.Announce(_error);
    }

    private void ClearError()
    {
        _error.Text = string.Empty;
        _error.Visibility = Visibility.Collapsed;
    }
}

/// <summary>
/// The units, drafting settings and options dialogs (D-061): one settings record edited with the style dialog's
/// fields, without the style list. OK hands the edited record to <c>commit</c>; Cancel or Esc changes nothing.
/// </summary>
internal static class SettingsDialog
{
    public static StyleDialog<T, int> Create<T>(string title, T value, IReadOnlyList<StyleField<T>> fields, Func<T, EditResult> commit, Func<T, string>? sample = null)
        where T : class =>
        new(title, new StyleTableDraft<T, int>([value], 0, _ => 0, _ => title, (v, _) => v), fields, (items, _) => commit(items[0]), sample, showList: false);
}
