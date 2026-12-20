using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace AxisCAD.Desktop.Tests;

/// <summary>
/// Accessibility (UI-03, REFERENCE_GUIDE palette rules): in both themes every text colour reaches WCAG 2.x 4.5:1 on every
/// background it can appear on, and input boundaries reach 3:1 (WCAG 1.4.11). Reads the shipped theme dictionaries.
/// </summary>
public sealed class ThemeContrastTests
{
    private static readonly string[] Backgrounds = ["BackgroundColor", "CanvasColor", "PanelColor", "PanelRaisedColor"];
    private static readonly string[] TextColors = ["TextColor", "MutedColor", "AccentColor", "SelectionColor", "WarningColor", "ErrorColor"];

    public static TheoryData<string> Themes => new() { "Light", "Dark" };

    [Theory]
    [MemberData(nameof(Themes))]
    public void Text_colours_reach_4_5_to_1_on_every_background(string theme)
    {
        var colors = Load(theme);
        foreach (var fg in TextColors)
            foreach (var bg in Backgrounds)
            {
                var ratio = Contrast(colors[fg], colors[bg]);
                Assert.True(ratio >= 4.5, $"{theme}: {fg} on {bg} is {ratio:0.00}:1");
            }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Input_borders_reach_3_to_1_on_every_background(string theme)
    {
        var colors = Load(theme);
        foreach (var bg in Backgrounds)
        {
            var ratio = Contrast(colors["InputBorderColor"], colors[bg]);
            Assert.True(ratio >= 3, $"{theme}: InputBorderColor on {bg} is {ratio:0.00}:1");
        }
    }

    [Fact]
    public void Contrast_formula_matches_the_wcag_reference_values()
    {
        Assert.Equal(21, Contrast((0, 0, 0), (255, 255, 255)), 3);
        Assert.Equal(4.54, Contrast((0x76, 0x76, 0x76), (255, 255, 255)), 2);
    }

    private static Dictionary<string, (int R, int G, int B)> Load(string theme)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AxisCAD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var path = Path.Combine(dir.FullName, "src", "AxisCAD.Desktop", "Themes", theme + ".xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(path).Root!.Elements().Where(e => e.Name.LocalName == "Color")
            .ToDictionary(e => (string)e.Attribute(x + "Key")!, e => Parse(e.Value.Trim()));
    }

    private static (int, int, int) Parse(string hex) => (
        int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    private static double Contrast((int R, int G, int B) a, (int R, int G, int B) b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance((int R, int G, int B) c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

    private static double Linear(int channel)
    {
        var v = channel / 255.0;
        return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }
}
