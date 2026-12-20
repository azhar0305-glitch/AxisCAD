using System.Globalization;
using AxisCAD.Commands.Input;
using AxisCAD.Commands.Properties;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>CURSORSIZE: set the crosshair size as a percentage of the drawing area (D-060). Does not change the drawing.</summary>
public sealed class CursorSizeCommand : CadCommand
{
    public override string Name => "CURSORSIZE";

    public override Prompt Prompt => new(
        $"Crosshair size, 1 to 100 percent of the drawing area <{Context.Drafting.CrosshairSizePercent.ToString(CultureInfo.InvariantCulture)}>",
        PromptInput.Scalar | PromptInput.Enter, [], null, ScalarKind.Number);

    public override void OnScalar(double value)
    {
        if (!(value >= 1 && value <= DraftingSettings.FullCrosshair) || value != Math.Floor(value))
        {
            Context.Error("The crosshair size must be a whole number from 1 to 100.");
            return;
        }

        Context.Drafting.CrosshairSizePercent = (int)value;
        OnEnter();
    }

    public override void OnEnter()
    {
        var size = Context.Drafting.CrosshairSizePercent;
        Context.Info(size == DraftingSettings.FullCrosshair
            ? "Crosshair size 100%: it reaches the edges of the drawing area."
            : $"Crosshair size {size.ToString(CultureInfo.InvariantCulture)}% of the drawing area.");
        Finish();
    }
}

/// <summary>AXISICON: show or hide the X/Y axis icon (D-060). Enter switches it. Does not change the drawing.</summary>
public sealed class AxisIconCommand : CadCommand
{
    private static readonly PromptOption On = new("ON", "On");
    private static readonly PromptOption Off = new("OFF", "Off");

    public override string Name => "AXISICON";

    public override Prompt Prompt => new(
        $"X/Y axis icon is {(Context.Drafting.ShowAxisIcon ? "on" : "off")}; Enter switches it", PromptInput.Enter, [On, Off]);

    public override void OnOption(string keyword) => Apply(keyword == On.Keyword);

    public override void OnEnter() => Apply(!Context.Drafting.ShowAxisIcon);

    private void Apply(bool show)
    {
        Context.Drafting.ShowAxisIcon = show;
        Context.Info(show
            ? "X/Y axis icon on: at the origin when it is in view, otherwise at the lower-left corner."
            : "X/Y axis icon off.");
        Finish();
    }
}

/// <summary>
/// CURSORCOLOR: set the crosshair colour as #RRGGBB or R,G,B, or go back to the theme's colour (D-060). Does not change
/// the drawing.
/// </summary>
public sealed class CursorColorCommand : CadCommand
{
    private static readonly PromptOption Theme = new("T", "Theme");

    public override string Name => "CURSORCOLOR";

    public override Prompt Prompt => new(
        $"Crosshair colour as #RRGGBB or R,G,B <{Describe(Context.Drafting.CrosshairColor)}>",
        PromptInput.Text | PromptInput.Enter, [Theme]);

    public override void OnOption(string keyword)
    {
        Context.Drafting.CrosshairColor = null;
        OnEnter();
    }

    public override void OnText(string text)
    {
        if (!PropertyEditor.TryParseColor(text, out var color) || color.Kind != CadColorKind.Rgb)
        {
            Context.Error("Type a colour as #RRGGBB (for example #FFB000) or R,G,B (for example 255,176,0), or T for the theme's colour.");
            return;
        }

        Context.Drafting.CrosshairColor = color;
        OnEnter();
    }

    public override void OnEnter()
    {
        Context.Info($"Crosshair colour: {Describe(Context.Drafting.CrosshairColor)}.");
        Finish();
    }

    private static string Describe(CadColor? color) => color is { } c ? PropertyEditor.DisplayColor(c) : "theme colour";
}
