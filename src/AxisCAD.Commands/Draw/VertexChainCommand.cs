using AxisCAD.Commands.Input;
using AxisCAD.Geometry;

namespace AxisCAD.Commands.Draw;

/// <summary>
/// Shared staging for LINE and PLINE: points accumulate privately; Enter, Close or Esc commits once, as one undo
/// step. Esc keeps the segments already drawn and drops only the rubber-band segment to the pointer (D-062); with
/// fewer than two points nothing is created.
/// </summary>
public abstract class VertexChainCommand : CadCommand
{
    private static readonly PromptOption CloseOption = new("C", "Close");
    private static readonly PromptOption UndoOption = new("U", "Undo");

    protected List<Point2> Points { get; } = [];

    public override Prompt Prompt
    {
        get
        {
            if (Points.Count == 0)
            {
                return new Prompt("Specify first point", PromptInput.Point, []);
            }

            var options = Points.Count >= 3 ? new[] { CloseOption, UndoOption } : [UndoOption];
            return new Prompt("Specify next point", PromptInput.Point | PromptInput.Enter, options, Points[^1]);
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (Points.Count > 0 && Points[^1].DistanceTo(point) <= Context.Tolerance.Linear)
        {
            Context.Error("That point repeats the previous one; a zero-length segment is not allowed.");
            return;
        }

        Points.Add(point);
    }

    public override void OnOption(string keyword)
    {
        if (keyword == UndoOption.Keyword)
        {
            if (Points.Count > 0)
            {
                Points.RemoveAt(Points.Count - 1);
                Context.LastPoint = Points.Count > 0 ? Points[^1] : null;
            }

            return;
        }

        if (keyword == CloseOption.Keyword)
        {
            if (Points.Count < 3)
            {
                Context.Error("Close needs at least three points.");
                return;
            }

            if (Points[^1].DistanceTo(Points[0]) <= Context.Tolerance.Linear)
            {
                Context.Error("The last point already coincides with the first point.");
                return;
            }

            if (CommitChain(closed: true))
            {
                Finish();
            }

            return;
        }

        base.OnOption(keyword);
    }

    public override void OnEnter()
    {
        if (Points.Count >= 2)
        {
            if (!CommitChain(closed: false))
            {
                return;
            }
        }
        else
        {
            Context.Info("Nothing created.");
        }

        Finish();
    }

    public override void OnCancel()
    {
        if (Points.Count >= 2 && CommitChain(closed: false))
        {
            var segments = Points.Count - 1;
            Context.Info(segments == 1 ? "Kept the segment drawn." : $"Kept the {segments} segments drawn.");
        }

        Points.Clear();
    }

    public override string? DescribeCursor(Point2 cursor)
    {
        if (Points.Count == 0)
        {
            return null;
        }

        var d = cursor - Points[^1];
        return $"Length {Context.Formatter.Format(d.Length)}   Angle {LengthFormatter.FormatAngle(d.Angle)}";
    }

    /// <summary>Commits the staged chain in one transaction. Returns false (and keeps staging) on failure.</summary>
    protected abstract bool CommitChain(bool closed);
}
