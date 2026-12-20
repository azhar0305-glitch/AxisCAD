using AxisCAD.Commands.Input;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>CURSORSIZE, CURSORCOLOR and AXISICON change display settings only (D-060).</summary>
public sealed class CursorCommandTests
{
    private static (CommandEngine Engine, CadDocument Doc) NewEngine()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()), doc);
    }

    private static string LastMessage(CommandEngine e) => e.History[^1].Text;

    [Fact]
    public void Cursorsize_takes_whole_percentages_from_1_to_100()
    {
        var (e, doc) = NewEngine();
        var before = doc.State;
        Assert.Equal(DraftingSettings.FullCrosshair, e.Drafting.CrosshairSizePercent);

        e.SubmitText("CURSORSIZE");
        e.SubmitText("5");
        Assert.True(e.IsIdle);
        Assert.Equal(5, e.Drafting.CrosshairSizePercent);
        Assert.Contains("5%", LastMessage(e), StringComparison.Ordinal);

        foreach (var bad in new[] { "0", "101", "2.5", "-3" })
        {
            e.SubmitText("CURSORSIZE");
            e.SubmitText(bad);
            Assert.False(e.IsIdle);
            Assert.Contains("whole number from 1 to 100", LastMessage(e), StringComparison.Ordinal);
            Assert.Equal(5, e.Drafting.CrosshairSizePercent);
            e.Cancel();
        }

        e.SubmitText("CURSORSIZE");
        e.SubmitText("");
        Assert.True(e.IsIdle);
        Assert.Equal(5, e.Drafting.CrosshairSizePercent);
        Assert.Same(before, doc.State);
        Assert.False(doc.CanUndo);
    }

    [Theory]
    [InlineData("#FFB000")]
    [InlineData("#ffb000")]
    [InlineData("255,176,0")]
    [InlineData(" 255, 176, 0 ")]
    public void Cursorcolor_takes_hex_or_rgb(string typed)
    {
        var (e, _) = NewEngine();
        e.SubmitText("CURSORCOLOR");
        e.SubmitText(typed);
        Assert.True(e.IsIdle);
        Assert.Equal(CadColor.FromRgb(255, 176, 0), e.Drafting.CrosshairColor);
    }

    [Fact]
    public void Cursorcolor_theme_option_goes_back_to_the_theme_colour_and_rejects_other_input()
    {
        var (e, doc) = NewEngine();
        e.Drafting.CrosshairColor = CadColor.FromRgb(1, 2, 3);
        foreach (var bad in new[] { "ByLayer", "red", "#12345", "300,0,0" })
        {
            e.SubmitText("CURSORCOLOR");
            e.SubmitText(bad);
            Assert.False(e.IsIdle);
            Assert.Equal(CadColor.FromRgb(1, 2, 3), e.Drafting.CrosshairColor);
            e.Cancel();
        }

        e.SubmitText("CURSORCOLOR");
        e.SubmitText("T");
        Assert.True(e.IsIdle);
        Assert.Null(e.Drafting.CrosshairColor);
        Assert.Contains("theme colour", LastMessage(e), StringComparison.Ordinal);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void Axisicon_turns_on_off_and_enter_switches()
    {
        var (e, doc) = NewEngine();
        Assert.True(e.Drafting.ShowAxisIcon);
        e.SubmitText("AXISICON");
        e.SubmitText("OFF");
        Assert.True(e.IsIdle);
        Assert.False(e.Drafting.ShowAxisIcon);
        e.SubmitText("AXISICON");
        e.SubmitText("");
        Assert.True(e.Drafting.ShowAxisIcon);
        e.SubmitText("AXISICON");
        e.SubmitText("on");
        Assert.True(e.Drafting.ShowAxisIcon);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void Settings_reject_values_outside_their_range()
    {
        var d = new DraftingSettings();
        Assert.Throws<ArgumentOutOfRangeException>(() => d.CrosshairSizePercent = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => d.CrosshairSizePercent = 101);
        Assert.Throws<ArgumentException>(() => d.CrosshairColor = CadColor.ByLayer);
    }
}
