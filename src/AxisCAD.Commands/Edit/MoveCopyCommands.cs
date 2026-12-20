using AxisCAD.Commands.Input;
using AxisCAD.Geometry;

namespace AxisCAD.Commands.Edit;

/// <summary>MOVE: select; base point; second point. One transaction; IDs are preserved.</summary>
public sealed class MoveCommand : SelectionEditCommand
{
    private Point2? _base;

    public override string Name => "MOVE";

    protected override Prompt StepPrompt => _base is { } b
        ? new Prompt("Specify second point", PromptInput.Point, [], b)
        : new Prompt("Specify base point", PromptInput.Point, []);

    public override void OnPoint(Point2 point)
    {
        if (_base is not { } b)
        {
            _base = point;
            return;
        }

        if (CommitTransform("Move", Transform2.Translation(point - b), copy: false))
        {
            Finish();
        }
    }

    protected override void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
        if (_base is { } b)
        {
            AddTransformedPreview(preview, Transform2.Translation(cursor - b));
            preview.Guides.Add((b, cursor));
        }
    }

    public override string? DescribeCursor(Point2 cursor) => _base is { } b ? DescribeDisplacement(Context, b, cursor) : null;

    internal static string DescribeDisplacement(CommandContext context, Point2 from, Point2 to)
    {
        var d = to - from;
        return $"Distance {context.Formatter.Format(d.Length)}   Angle {LengthFormatter.FormatAngle(d.Angle)}";
    }
}

/// <summary>
/// COPY: select; base point; one or more destination points. All copies are staged and committed as one
/// transaction on Enter; Undo removes the last staged copy; Esc discards all of them.
/// </summary>
public sealed class CopyCommand : SelectionEditCommand
{
    private static readonly PromptOption UndoOption = new("U", "Undo");
    private readonly List<Vector2> _offsets = [];
    private Point2? _base;

    public override string Name => "COPY";

    protected override Prompt StepPrompt => _base is { } b
        ? new Prompt(_offsets.Count == 0 ? "Specify second point" : "Specify second point or Enter to finish",
            PromptInput.Point | PromptInput.Enter, _offsets.Count == 0 ? [] : [UndoOption], b)
        : new Prompt("Specify base point", PromptInput.Point, []);

    public override void OnPoint(Point2 point)
    {
        if (_base is not { } b)
        {
            _base = point;
            return;
        }

        var d = point - b;
        if (d.Length <= Context.Tolerance.Linear)
        {
            Context.Error("The copy would land on the original. Specify a different point.");
            return;
        }

        _offsets.Add(d);
    }

    public override void OnOption(string keyword)
    {
        if (_base is not null && keyword == UndoOption.Keyword && _offsets.Count > 0)
        {
            _offsets.RemoveAt(_offsets.Count - 1);
            return;
        }

        base.OnOption(keyword);
    }

    protected override void OnStepEnter()
    {
        if (_offsets.Count == 0)
        {
            Context.Info("Nothing copied.");
            Finish();
            return;
        }

        if (CommitTransforms("Copy", _offsets.Select(Transform2.Translation).ToList(), copy: true))
        {
            Finish();
        }
    }

    public override void OnCancel() => _offsets.Clear();

    protected override void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
        if (_base is not { } b)
        {
            return;
        }

        foreach (var d in _offsets)
        {
            AddTransformedPreview(preview, Transform2.Translation(d));
        }

        AddTransformedPreview(preview, Transform2.Translation(cursor - b));
        preview.Guides.Add((b, cursor));
    }

    public override string? DescribeCursor(Point2 cursor) =>
        _base is { } b ? MoveCommand.DescribeDisplacement(Context, b, cursor) + $"   Copies {_offsets.Count}" : null;
}
