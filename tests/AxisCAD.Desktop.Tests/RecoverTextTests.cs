namespace AxisCAD.Desktop.Tests;

/// <summary>RECOVER's report heading and status line count objects and problems in correct English.</summary>
public sealed class RecoverTextTests
{
    [Theory]
    [InlineData(1, 1, "1 problem was found in a.axcad. 1 object was kept.")]
    [InlineData(2, 0, "2 problems were found in a.axcad. 0 objects were kept.")]
    [InlineData(1, 3, "1 problem was found in a.axcad. 3 objects were kept.")]
    [InlineData(0, 3, "a.axcad has no errors: it opens normally.")]
    public void Heading(int problems, int objects, string expected) =>
        Assert.Equal(expected, RecoverText.Heading("a.axcad", problems, objects));

    [Theory]
    [InlineData(1, 1, "Recovered a.axcad: 1 object, 1 problem repaired. Save As stores it.")]
    [InlineData(2, 3, "Recovered a.axcad: 3 objects, 2 problems repaired. Save As stores it.")]
    public void Status(int problems, int objects, string expected) =>
        Assert.Equal(expected, RecoverText.Status("a.axcad", problems, objects));
}
