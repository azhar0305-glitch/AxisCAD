using AxisCAD.Commands;

namespace AxisCAD.Desktop.Tests;

/// <summary>The toolbar (D-039) names only commands that exist, and every entry has an icon that parses.</summary>
public sealed class RibbonLayoutTests
{
    /// <summary>Commands the window registers itself (MainWindow.RegisterShellCommands, interchange, layout and dialog commands).</summary>
    private static readonly HashSet<string> WindowCommands = ["NEW", "OPEN", "SAVE", "SAVEAS", "CLOSE", "PROPERTIES", "INSERTFILE", "BCLOSE", "IMPORT", "PDFIMPORT", "EXPORT", "PLOT", "PAGESETUP", "PUBLISH", "XATTACH", "IMAGEATTACH",
        "DIMSTYLE", "STYLE", "MLEADERSTYLE", "UNITS", "DSETTINGS", "OPTIONS", "RECOVER"];

    private static readonly HashSet<string> Actions = [RibbonLayout.ZoomExtentsAction, RibbonLayout.RecentAction, RibbonLayout.InspectorAction, RibbonLayout.SymbolsAction, RibbonLayout.ConstraintsAction];

    [Fact]
    public void Every_command_entry_is_a_registered_command()
    {
        var registry = CommandCatalog.CreateDefault();
        foreach (var item in RibbonLayout.AllItems.Where(i => i.Kind != RibbonItemKind.Action))
        {
            Assert.True(registry.TryResolve(item.Id, out _) || WindowCommands.Contains(item.Id), $"'{item.Id}' is not a command");
        }
    }

    [Fact]
    public void Every_action_entry_is_handled()
    {
        Assert.All(RibbonLayout.AllItems.Where(i => i.Kind == RibbonItemKind.Action), i => Assert.Contains(i.Id, Actions));
    }

    [Fact]
    public void Every_entry_has_an_icon_and_every_icon_parses()
    {
        foreach (var item in RibbonLayout.AllItems)
        {
            Assert.Contains(item.Id, RibbonIcons.Keys);
        }

        Assert.All(RibbonIcons.Keys, key => Assert.False(RibbonIcons.Get(key).Bounds.IsEmpty, key));
    }

    [Fact]
    public void Visible_captions_are_part_of_the_accessible_names()
    {
        // WCAG 2.5.3 (label in name): speech users say what they see.
        Assert.All(RibbonLayout.AllItems, i => Assert.Contains(i.Caption.ToLowerInvariant(), i.Label.ToLowerInvariant(), StringComparison.Ordinal));
    }

    [Fact]
    public void Tools_appear_once_per_tab()
    {
        foreach (var tab in RibbonLayout.Tabs)
        {
            var ids = tab.Groups.SelectMany(g => g.Items).Select(i => i.Id).ToList();
            Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        }
    }
}
