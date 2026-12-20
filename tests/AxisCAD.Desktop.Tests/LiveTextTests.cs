namespace AxisCAD.Desktop.Tests;

/// <summary>Dialog error and status lines are read once per new text (D-055 for dialogs).</summary>
public sealed class LiveTextTests
{
    [Theory]
    [InlineData("Scale must be positive.", "", false, true)] // new error
    [InlineData("Scale must be positive.", "Scale must be positive.", false, false)] // cleared and set again while typing
    [InlineData("Scale must be positive.", "Scale must be positive.", true, true)] // OK pressed again
    [InlineData("", "Scale must be positive.", false, false)] // cleared: nothing to read
    [InlineData("   ", "", true, false)]
    public void Settled_text_is_read_only_when_new_or_forced(string current, string last, bool force, bool read) =>
        Assert.Equal(read, LiveText.ShouldRead(current, last, force));
}
