using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;

namespace AxisCAD.Desktop;

/// <summary>Modal multi-line text editor used by MTEXT and TEXTEDIT. Ctrl+Enter confirms.</summary>
public partial class ParagraphDialog : Window
{
    public ParagraphDialog(string title, string label, string initial)
    {
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        Title = title;
        LabelText.Text = label;
        ContentBox.Text = initial.Replace("\n", Environment.NewLine, StringComparison.Ordinal);
        AutomationProperties.SetName(ContentBox, "Text content");
        ContentBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                Confirm();
                e.Handled = true;
            }
        };
        Loaded += (_, _) =>
        {
            ContentBox.Focus();
            ContentBox.SelectAll();
        };
    }

    public string Value => ContentBox.Text;

    private void OnOk(object sender, RoutedEventArgs e) => Confirm();

    private void Confirm()
    {
        if (ContentBox.Text.Trim().Length == 0)
        {
            ErrorText.Text = "The text is empty.";
            LiveText.Announce(ErrorText);
            return;
        }

        DialogResult = true;
    }
}
