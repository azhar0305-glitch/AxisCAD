namespace AxisCAD.Commands.Edit;

/// <summary>SNAP: sets the grid snap increment (a drawing setting, saved with the file and undoable).</summary>
public sealed class SnapCommand : CadCommand
{
    public override string Name => "SNAP";

    public override Prompt Prompt => new(
        $"Specify snap spacing (current {Context.Formatter.Format(Context.State.SnapSpacing)})",
        PromptInput.Scalar | PromptInput.Enter,
        []);

    public override void OnScalar(double value)
    {
        if (!(value > 0) || !double.IsFinite(value))
        {
            Context.Error("Snap spacing must be greater than zero.");
            return;
        }

        if (Context.TryCommit("Snap spacing", tx => tx.Update(s => s with { SnapSpacing = value })))
        {
            Context.Info($"Snap spacing set to {Context.Formatter.Format(value)}.");
            Finish();
        }
    }
}
