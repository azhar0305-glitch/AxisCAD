using System.Globalization;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// LTSCALE: sets the drawing's linetype scale, which multiplies every dash pattern (a drawing setting, saved with
/// the file and undoable). Patterns are defined in millimetres; viewports size them on paper (D-032).
/// </summary>
public sealed class LinetypeScaleCommand : CadCommand
{
    public override string Name => "LTSCALE";

    public override Prompt Prompt => new(
        string.Create(CultureInfo.InvariantCulture, $"Specify linetype scale (current {Context.State.LinetypeScale:G6})"),
        PromptInput.Scalar | PromptInput.Enter,
        [],
        Scalar: ScalarKind.Number);

    public override void OnScalar(double value)
    {
        if (Linetypes.ValidateScale(value) is { } error)
        {
            Context.Error(error);
            return;
        }

        if (Context.TryCommit("Linetype scale", tx => tx.Update(s => s with { LinetypeScale = value })))
        {
            Context.Info(string.Create(CultureInfo.InvariantCulture, $"Linetype scale set to {value:G6}."));
            Finish();
        }
    }
}