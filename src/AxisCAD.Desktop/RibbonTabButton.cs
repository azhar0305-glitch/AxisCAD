using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace AxisCAD.Desktop;

/// <summary>
/// A toolbar tab: a radio button on screen (one tab open at a time), a tab item for UI Automation, so screen readers say
/// "tab item, 1 of 5" rather than "radio button". Selecting it through UI Automation opens the tab, as a click does.
/// </summary>
public sealed class RibbonTabButton : RadioButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new RibbonTabPeer(this);

    private sealed class RibbonTabPeer(RadioButton owner) : RadioButtonAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
    }
}
