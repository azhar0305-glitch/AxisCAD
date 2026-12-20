using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Annotate;

/// <summary>
/// SCALETEXT (D-064): changes the height of the selected texts (single-line and multiline), each about its own
/// insertion point, so its justification point stays where it is. Type a new height, or S for a scale factor.
/// One undo step. Other selected objects are left alone.
/// </summary>
public sealed class ScaleTextCommand : SelectionEditCommand
{
    private static readonly PromptOption FactorOption = new("S", "Scale factor");
    private bool _factor;

    public override string Name => "SCALETEXT";

    protected override Prompt StepPrompt => _factor
        ? new Prompt("Scale factor", PromptInput.Scalar, [], Scalar: ScalarKind.Number)
        : new Prompt($"New height <{Context.Formatter.Format(Texts.FirstOrDefault()?.Height ?? 0)}>", PromptInput.Scalar | PromptInput.Enter, [FactorOption]);

    private IEnumerable<TextEntity> Texts => Sources.OfType<TextEntity>();

    protected override void OnSelected()
    {
        if (!Texts.Any())
        {
            Context.Error("No text in the selection. SCALETEXT changes single-line and multiline text.");
            Finish();
        }
    }

    public override void OnOption(string keyword)
    {
        if (keyword == FactorOption.Keyword && HasSources && !_factor)
        {
            _factor = true;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnScalar(double value)
    {
        if (!HasSources)
        {
            base.OnScalar(value);
            return;
        }

        if (!(value > 0) || !double.IsFinite(value))
        {
            Context.Error(_factor ? "The scale factor must be greater than zero." : "The height must be greater than zero.");
            return;
        }

        var texts = Texts.ToList();
        var n = texts.Count;
        if (Context.TryCommit(n == 1 ? "Scale text" : $"Scale {n} texts", tx =>
            {
                foreach (var t in texts)
                {
                    var height = _factor ? t.Height * value : value;
                    tx.Replace(t with { Height = height, WrapWidth = _factor ? t.WrapWidth * value : t.WrapWidth });
                }
            }))
        {
            Context.Selection.Clear();
            Context.Info($"{n} text{(n == 1 ? string.Empty : "s")} {(_factor ? "scaled" : "resized")}.");
        }

        Finish();
    }
}

/// <summary>
/// TXT2MTXT (D-064): joins the selected texts into one multiline text, read from top to bottom (across the direction
/// of the top text). The new text takes the top text's position, justification, height, style, rotation and layer,
/// so its first line stays in place; line spacing follows the multiline text layout. One undo step.
/// </summary>
public sealed class TextToMultilineCommand : SelectionEditCommand
{
    public override string Name => "TXT2MTXT";

    protected override Prompt StepPrompt => new("Joining", PromptInput.None, []);

    protected override void OnSelected()
    {
        var texts = Sources.OfType<TextEntity>().ToList();
        if (texts.Count < 2)
        {
            Context.Error("Select at least two texts to join.");
            Finish();
            return;
        }

        var up = texts[0].Direction.Perpendicular;
        var ordered = texts
            .OrderByDescending(t => (t.Position - Point2.Origin).Dot(up))
            .ThenBy(t => (t.Position - Point2.Origin).Dot(texts[0].Direction))
            .ToList();
        var top = ordered[0];
        var content = string.Join('\n', ordered.Select(t => t.Content));
        if (content.Length > TextEntity.MaxLength)
        {
            Context.Error($"The joined text would be longer than {TextEntity.MaxLength:N0} characters.");
            Finish();
            return;
        }

        var joined = top with { Id = EntityId.New(), Content = content };
        if (Context.TryCommit($"Join {texts.Count} texts", tx =>
            {
                foreach (var t in texts)
                {
                    tx.Remove(t.Id);
                }

                tx.Add(joined);
            }))
        {
            Context.Selection.Clear();
            Context.Info($"{texts.Count} texts joined into one multiline text.");
        }

        Finish();
    }
}
