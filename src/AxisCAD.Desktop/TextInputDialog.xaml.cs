using System.Windows;
using System.Windows.Automation;

namespace AxisCAD.Desktop;

/// <summary>
/// Small modal prompt for one text value (layer names, colours) with optional suggestions. The optional
/// validator runs on OK and keeps the dialog open with its message when the value is rejected.
/// </summary>
public partial class TextInputDialog : Window
{
    private readonly Func<string, string?>? _validate;

    public TextInputDialog(string title, string label, string initial, string? hint = null,
        IEnumerable<string>? suggestions = null, Func<string, string?>? validate = null)
    {
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        _validate = validate;
        Title = title;
        LabelText.Text = label;
        HintText.Text = hint ?? string.Empty;
        HintText.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
        foreach (var s in suggestions ?? [])
        {
            ValueBox.Items.Add(s);
        }

        ValueBox.Text = initial;
        AutomationProperties.SetName(ValueBox, label);
        Loaded += (_, _) =>
        {
            // The hint is the field's help text, so a screen reader reads it with the field; focus lands on the
            // editable box inside the list, so it gets the name and hint too.
            if (hint is not null)
            {
                AutomationProperties.SetHelpText(ValueBox, hint);
            }

            ValueBox.ApplyTemplate();
            if (ValueBox.Template.FindName("PART_EditableTextBox", ValueBox) is System.Windows.Controls.TextBox editor)
            {
                AutomationProperties.SetName(editor, label);
                if (hint is not null)
                {
                    AutomationProperties.SetHelpText(editor, hint);
                }
            }

            ValueBox.Focus();
        };
    }

    public string Value => ValueBox.Text.Trim();

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var error = _validate?.Invoke(Value);
        if (error is not null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            LiveText.Announce(ErrorText);
            return;
        }

        DialogResult = true;
    }
}
