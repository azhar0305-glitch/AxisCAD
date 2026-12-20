using AxisCAD.Geometry;

namespace AxisCAD.Commands;

/// <summary>
/// One interactive command session (state machine). The engine routes parsed input to the On* methods.
/// Commands stage changes privately and commit them through <see cref="CommandContext.TryCommit"/> exactly once
/// when finished; cancelling discards the staged state.
/// </summary>
public abstract class CadCommand
{
    private CommandContext? _context;

    public abstract string Name { get; }

    public abstract Prompt Prompt { get; }

    public bool IsFinished { get; private set; }

    protected CommandContext Context => _context ?? throw new InvalidOperationException("Command is not attached to an engine.");

    internal void Attach(CommandContext context) => _context = context;

    /// <summary>Called once after attachment; may finish immediately (e.g. UNDO).</summary>
    public virtual void Start()
    {
    }

    public virtual void OnPoint(Point2 point) => Context.Error("A point is not expected here.");

    public virtual void OnScalar(double value) => Context.Error("A value is not expected here.");

    public virtual void OnOption(string keyword) => Context.Error("That option is not available.");

    public virtual void OnText(string text) => Context.Error("Text is not expected here.");

    /// <summary>Enter (or empty input). Default: finish without changes.</summary>
    public virtual void OnEnter() => Finish();

    /// <summary>Escape: discard staged changes. The engine marks the command finished afterwards.</summary>
    public virtual void OnCancel()
    {
    }

    public virtual void BuildPreview(Point2 cursor, PreviewScene preview)
    {
    }

    /// <summary>Live measurement text for the tool options bar, e.g. "Length 12'-0" Angle 90°".</summary>
    public virtual string? DescribeCursor(Point2 cursor) => null;

    protected void Finish() => IsFinished = true;

    internal void MarkFinished() => IsFinished = true;
}
