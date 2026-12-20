namespace AxisCAD.Commands.Edit;

/// <summary>UNDO (U): reverts the latest transaction.</summary>
public sealed class UndoCommand : CadCommand
{
    public override string Name => "UNDO";

    public override Prompt Prompt => Prompt.Idle;

    public override void Start()
    {
        var description = Context.Document.UndoDescription;
        if (Context.Document.Undo())
        {
            Context.Selection.Reconcile(Context.State);
            Context.Info($"Undo: {description}");
        }
        else
        {
            Context.Info("Nothing to undo.");
        }

        Finish();
    }
}

/// <summary>REDO: reapplies the latest undone transaction.</summary>
public sealed class RedoCommand : CadCommand
{
    public override string Name => "REDO";

    public override Prompt Prompt => Prompt.Idle;

    public override void Start()
    {
        var description = Context.Document.RedoDescription;
        if (Context.Document.Redo())
        {
            Context.Selection.Reconcile(Context.State);
            Context.Info($"Redo: {description}");
        }
        else
        {
            Context.Info("Nothing to redo.");
        }

        Finish();
    }
}
