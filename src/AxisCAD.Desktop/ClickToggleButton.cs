using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;

namespace AxisCAD.Desktop;

/// <summary>
/// A toggle button whose UI Automation Toggle (Narrator, voice control) acts like a click: the button flips and raises
/// Click, so handlers that react to Click work for every kind of input. WPF's own Toggle flips the button without Click.
/// Looks and behaves exactly like <see cref="ToggleButton"/> otherwise.
/// </summary>
public class ClickToggleButton : ToggleButton
{
    static ClickToggleButton() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ClickToggleButton), new FrameworkPropertyMetadata(typeof(ToggleButton)));

    protected override AutomationPeer OnCreateAutomationPeer() => new ClickTogglePeer(this);

    /// <summary>The same path as a mouse click or Space: flips the state, then raises Click.</summary>
    internal void ClickFromAutomation() => OnClick();

    private sealed class ClickTogglePeer(ClickToggleButton owner) : ToggleButtonAutomationPeer(owner), IToggleProvider
    {
        ToggleState IToggleProvider.ToggleState => owner.IsChecked switch
        {
            true => ToggleState.On,
            false => ToggleState.Off,
            _ => ToggleState.Indeterminate,
        };

        void IToggleProvider.Toggle()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            owner.ClickFromAutomation();
        }
    }
}
