using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AxisCAD.Desktop;

/// <summary>
/// Makes a dialog's error or status line read out by screen readers when it changes (D-055 for dialogs). The text is
/// read once it has settled, and only when it differs from what was last read, so an error that is cleared and set
/// again on every keystroke is heard once. <see cref="Announce"/> reads the current text even when it has not changed
/// (the same error after OK is pressed again). Errors use Assertive, status lines Polite.
/// </summary>
public static class LiveText
{
    /// <summary>How long the text must stay unchanged before it is read.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(500);

    public static readonly DependencyProperty ModeProperty = DependencyProperty.RegisterAttached(
        "Mode", typeof(AutomationLiveSetting), typeof(LiveText), new PropertyMetadata(AutomationLiveSetting.Off, OnModeChanged));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(LiveState), typeof(LiveText));

    public static AutomationLiveSetting GetMode(DependencyObject element) => (AutomationLiveSetting)element.GetValue(ModeProperty);

    public static void SetMode(DependencyObject element, AutomationLiveSetting value) => element.SetValue(ModeProperty, value);

    /// <summary>Reads the text out after it settles, even if it is the same as last time.</summary>
    public static void Announce(TextBlock text)
    {
        if (text.GetValue(StateProperty) is LiveState state)
        {
            state.Force = true;
            state.Restart();
        }
    }

    /// <summary>Whether settled text is read: when it differs from what was last read (or is forced) and is not blank.</summary>
    public static bool ShouldRead(string current, string lastRead, bool force) =>
        (force || !string.Equals(current, lastRead, StringComparison.Ordinal)) && current.Trim().Length > 0;

    private static void OnModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text || (AutomationLiveSetting)e.NewValue == AutomationLiveSetting.Off || text.GetValue(StateProperty) is LiveState)
        {
            return;
        }

        var state = new LiveState(text);
        text.SetValue(StateProperty, state);
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).AddValueChanged(text, state.OnTextChanged);
        text.Unloaded += (_, _) =>
        {
            state.Stop();
            DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).RemoveValueChanged(text, state.OnTextChanged);
        };
    }

    private sealed class LiveState
    {
        private readonly TextBlock _text;
        private readonly DispatcherTimer _timer;
        private string _last = string.Empty;

        public LiveState(TextBlock text)
        {
            _text = text;
            _timer = new DispatcherTimer(DispatcherPriority.Background, text.Dispatcher) { Interval = SettleTime };
            _timer.Tick += (_, _) => Flush();
        }

        public bool Force { get; set; }

        public void OnTextChanged(object? sender, EventArgs e) => Restart();

        public void Restart()
        {
            _timer.Stop();
            _timer.Start();
        }

        public void Stop() => _timer.Stop();

        private void Flush()
        {
            _timer.Stop();
            var current = _text.Text ?? string.Empty;
            var read = ShouldRead(current, _last, Force) && _text.IsVisible;
            Force = false;
            _last = current;
            if (!read)
            {
                return;
            }

            AutomationProperties.SetLiveSetting(_text, GetMode(_text));
            var peer = UIElementAutomationPeer.FromElement(_text) ?? UIElementAutomationPeer.CreatePeerForElement(_text);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
