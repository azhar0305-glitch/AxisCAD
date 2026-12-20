using System.ComponentModel;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AxisCAD.Desktop;

/// <summary>
/// Screen-reader announcements (D-055): command prompts, results, errors and status-bar messages are read out through
/// one hidden live region. Messages from one input are combined; errors interrupt, everything else waits its turn.
/// </summary>
public partial class MainWindow
{
    private readonly AnnouncementQueue _announcements = new();
    private string? _announcedPrompt;
    private DependencyPropertyDescriptor? _statusTextDescriptor;

    private void StartAnnouncements()
    {
        // Every status-bar message (many places set the text directly) is read out; engine messages and SetStatus
        // also announce explicitly so a repeated message, which does not change the text, is still heard.
        _statusTextDescriptor = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        _statusTextDescriptor.AddValueChanged(StatusMessage, OnStatusTextChanged);
    }

    private void StopAnnouncements() => _statusTextDescriptor?.RemoveValueChanged(StatusMessage, OnStatusTextChanged);

    private void OnStatusTextChanged(object? sender, EventArgs e) => Announce(StatusMessage.Text);

    /// <summary>Announces the prompt only when it differs from the last one announced.</summary>
    private void AnnouncePrompt(string prompt)
    {
        if (!string.Equals(prompt, _announcedPrompt, StringComparison.Ordinal))
        {
            _announcedPrompt = prompt;
            Announce(prompt);
        }
    }

    private void Announce(string? text, bool urgent = false)
    {
        if (_announcements.Add(text, urgent))
        {
            // After the input has been handled, so its result, any error and the next prompt go out together.
            Dispatcher.BeginInvoke(FlushAnnouncements, DispatcherPriority.Background);
        }
    }

    private void FlushAnnouncements()
    {
        if (_announcements.Flush() is not { } announcement)
        {
            return;
        }

        AutomationProperties.SetLiveSetting(ScreenReaderAnnouncement, announcement.Assertive ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        ScreenReaderAnnouncement.Text = announcement.Text;
        var peer = UIElementAutomationPeer.FromElement(ScreenReaderAnnouncement) ?? UIElementAutomationPeer.CreatePeerForElement(ScreenReaderAnnouncement);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
