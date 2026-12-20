using System.Windows.Input;

namespace AxisCAD.Desktop.Tests;

/// <summary>D-056: the arrow keys inside a group of buttons move in reading order and wrap round.</summary>
public sealed class ArrowNavigationTests
{
    [Theory]
    [InlineData(0, Key.Right, 1)]
    [InlineData(0, Key.Down, 1)]
    [InlineData(3, Key.Right, 0)]
    [InlineData(0, Key.Left, 3)]
    [InlineData(2, Key.Up, 1)]
    [InlineData(2, Key.Home, 0)]
    [InlineData(1, Key.End, 3)]
    [InlineData(-1, Key.Right, 0)]
    [InlineData(-1, Key.Left, 3)]
    public void Arrow_keys_step_through_four_buttons(int current, Key key, int expected) =>
        Assert.Equal(expected, ArrowNavigation.Step(current, 4, key));

    [Fact]
    public void An_empty_group_has_nowhere_to_go() => Assert.Equal(-1, ArrowNavigation.Step(0, 0, Key.Right));
}
