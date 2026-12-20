using AxisCAD.Commands.Input;
using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>DOC-02 / NFR-01: configurable display precision; stored geometry is never rounded.</summary>
public class PrecisionTests
{
    private static CommandEngine Engine(CadDocument doc) => new(doc, CommandCatalog.CreateDefault());

    [Fact]
    public void Decimal_places_change_the_display_but_not_the_geometry()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var e = Engine(doc);
        foreach (var t in new[] { "LINE", "0,0", "10.123456,0", "" })
        {
            e.SubmitText(t);
        }

        Assert.Equal("10.12", LengthFormatter.For(doc.State).Format(10.123456)); // mm default: 2 places
        e.SubmitText("PRECISION");
        e.SubmitText("4");
        Assert.Equal(4, doc.State.Precision.DecimalPlaces);
        Assert.Equal("10.1235", LengthFormatter.For(doc.State).Format(10.123456));
        Assert.Equal(10.123456, ((LineEntity)doc.State.Entities.Values.Single()).End.X); // geometry untouched
        Assert.Contains(e.History, m => m.Text.Contains("4 decimal places", StringComparison.Ordinal));

        Assert.True(doc.Undo());
        Assert.Null(doc.State.Precision.DecimalPlaces);
    }

    [Theory]
    [InlineData("9")]
    [InlineData("2.5")]
    [InlineData("-1")]
    public void Invalid_decimal_places_are_refused(string input)
    {
        var doc = new CadDocument(LengthUnit.Meter);
        var e = Engine(doc);
        e.SubmitText("PRECISION");
        e.SubmitText(input);
        Assert.Equal(DisplayPrecision.Default, doc.State.Precision);
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("Decimal places", StringComparison.Ordinal));
    }

    [Fact]
    public void Feet_drawings_set_the_smallest_inch_fraction()
    {
        var doc = new CadDocument(LengthUnit.Foot);
        var e = Engine(doc);
        var value = 1 + (3.0 + 5.0 / 32) / 12; // 1'-3 5/32"
        Assert.Equal("1'-3 3/16\"", LengthFormatter.For(doc.State).Format(value)); // default 1/16: the 5/32 tie rounds up
        e.SubmitText("PREC");
        e.SubmitText("3"); // not a power of two
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("smallest fraction", StringComparison.Ordinal));
        e.SubmitText("32");
        Assert.Equal(32, doc.State.Precision.FractionDenominator);
        Assert.Equal("1'-3 5/32\"", LengthFormatter.For(doc.State).Format(value));

        e.SubmitText("PRECISION");
        e.SubmitText("1");
        Assert.Equal("1'-3\"", LengthFormatter.For(doc.State).Format(value)); // whole inches

        e.SubmitText("PRECISION");
        e.SubmitText("D");
        Assert.Null(doc.State.Precision.FractionDenominator);
    }

    [Fact]
    public void Paper_millimetres_on_a_layout_keep_their_default()
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Inch) with { Precision = new DisplayPrecision(DecimalPlaces: 0) };
        Assert.Equal("1.23", LengthFormatter.For(state, LengthUnit.Millimeter).Format(1.234));
    }

    [Fact]
    public void Inspector_shows_and_edits_the_precision()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var row = PropertyEditor.Describe(doc.State, []).Single(r => r.Key == "precision");
        Assert.Equal("2 decimal places", row.Value);
        Assert.True(PropertyEditor.Apply(doc, [], "precision", "3").Success);
        Assert.Equal(3, doc.State.Precision.DecimalPlaces);
        Assert.True(PropertyEditor.Apply(doc, [], "precision", "1 decimal place").Success); // the shown wording is accepted
        Assert.Equal(1, doc.State.Precision.DecimalPlaces);
        Assert.False(PropertyEditor.Apply(doc, [], "precision", "twelve").Success);
        Assert.True(PropertyEditor.Apply(doc, [], "precision", "default").Success);
        Assert.Null(doc.State.Precision.DecimalPlaces);

        var feet = new CadDocument(LengthUnit.Foot);
        Assert.True(PropertyEditor.Apply(feet, [], "precision", "1/64").Success);
        Assert.Equal("1/64 inch", PropertyEditor.Describe(feet.State, []).Single(r => r.Key == "precision").Value);
        Assert.False(PropertyEditor.Apply(feet, [], "precision", "1/100").Success);
    }
}
