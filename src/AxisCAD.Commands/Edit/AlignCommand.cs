using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// ALIGN (D-064): moves and turns the selected objects so a first source point lands on a first destination point and
/// the line to a second source point runs along the line to a second destination point; optionally scales them so
/// the two lengths match. Enter after the first pair only moves. One undo step.
/// </summary>
public sealed class AlignCommand : SelectionEditCommand
{
    private static readonly PromptOption YesOption = new("Y", "Yes");
    private static readonly PromptOption NoOption = new("N", "No");
    private readonly List<Point2> _points = [];

    public override string Name => "ALIGN";

    protected override Prompt StepPrompt => _points.Count switch
    {
        0 => new Prompt("Specify first source point", PromptInput.Point, []),
        1 => new Prompt("Specify first destination point", PromptInput.Point, [], _points[0]),
        2 => new Prompt("Specify second source point, Enter to only move", PromptInput.Point | PromptInput.Enter, []),
        3 => new Prompt("Specify second destination point", PromptInput.Point, [], _points[1]),
        _ => new Prompt("Scale the objects so the second points meet? <No>", PromptInput.Enter, [YesOption, NoOption]),
    };

    public override void OnPoint(Point2 point)
    {
        if (!HasSources || _points.Count >= 4)
        {
            base.OnPoint(point);
            return;
        }

        if (_points.Count == 3 && point.DistanceTo(_points[1]) <= Context.Tolerance.Linear)
        {
            Context.Error("The second destination point must differ from the first.");
            return;
        }

        if (_points.Count == 2 && point.DistanceTo(_points[0]) <= Context.Tolerance.Linear)
        {
            Context.Error("The second source point must differ from the first.");
            return;
        }

        _points.Add(point);
    }

    protected override void OnStepEnter()
    {
        if (_points.Count == 2)
        {
            Apply(Transform2.Translation(_points[1] - _points[0]));
        }
        else if (_points.Count == 4)
        {
            Apply(Build(scale: false));
        }
        else
        {
            base.OnStepEnter();
        }
    }

    public override void OnOption(string keyword)
    {
        if (_points.Count == 4 && (keyword == YesOption.Keyword || keyword == NoOption.Keyword))
        {
            Apply(Build(scale: keyword == YesOption.Keyword));
            return;
        }

        base.OnOption(keyword);
    }

    protected override void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
        switch (_points.Count)
        {
            case 1:
                AddTransformedPreview(preview, Transform2.Translation(cursor - _points[0]));
                preview.Guides.Add((_points[0], cursor));
                break;
            case 2:
            case 3:
                AddTransformedPreview(preview, Transform2.Translation(_points[1] - _points[0]));
                preview.Guides.Add((_points[0], _points[1]));
                break;
            default:
                if (_points.Count == 4)
                {
                    AddTransformedPreview(preview, Build(scale: false));
                }

                break;
        }
    }

    /// <summary>Translation s1→d1, then rotation (and optional scale) about d1 taking s2−s1 onto d2−d1.</summary>
    public static Transform2 Transform(Point2 s1, Point2 d1, Point2 s2, Point2 d2, bool scale)
    {
        var from = s2 - s1;
        var to = d2 - d1;
        var t = Transform2.Translation(d1 - s1).Then(Transform2.Rotation(to.Angle - from.Angle, d1));
        return scale ? t.Then(Transform2.Scaling(to.Length / from.Length, d1)) : t;
    }

    private Transform2 Build(bool scale) => Transform(_points[0], _points[1], _points[2], _points[3], scale);

    private void Apply(Transform2 transform)
    {
        CommitTransform("Align", transform, copy: false);
        Finish();
    }
}
