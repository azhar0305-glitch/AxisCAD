using AxisCAD.Commands.Annotate;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Blocks;

/// <summary>
/// ATTDEF (BLK-01 P2, D-047): tag (Invisible toggles), the question asked on insert, the default value, then the text's
/// start point (Justify/Style first), height unless the style fixes it, and rotation. Make it part of a block with
/// BLOCK; each reference then shows its own value.
/// </summary>
public sealed class AttributeDefinitionCommand : CadCommand
{
    private static readonly PromptOption InvisibleOption = new("I", "Invisible");
    private static readonly PromptOption JustifyOption = new("J", "Justify");
    private static readonly PromptOption StyleOption = new("S", "Style");

    private Step _step;
    private string _tag = string.Empty;
    private string _question = string.Empty;
    private string _default = string.Empty;
    private bool _invisible;
    private TextStyle? _style;
    private TextHAlign _h = TextHAlign.Left;
    private TextVAlign _v = TextVAlign.Baseline;
    private Point2 _start;
    private double _height;

    private enum Step
    {
        Tag,
        Question,
        Default,
        Start,
        Justify,
        Style,
        Height,
        Rotation,
    }

    public override string Name => "ATTDEF";

    private TextStyle Style => _style ?? Context.State.CurrentTextStyle;

    public override Prompt Prompt => _step switch
    {
        Step.Tag => new Prompt(_invisible ? "Attribute tag (invisible)" : "Attribute tag", PromptInput.Text, [InvisibleOption]),
        Step.Question => new Prompt($"Question asked on insert <{_tag}>", PromptInput.Text | PromptInput.Enter, []),
        Step.Default => new Prompt("Default value <none>", PromptInput.Text | PromptInput.Enter, []),
        Step.Justify => new Prompt("Enter a justification", PromptInput.None, TextPlacement.JustifyOptions),
        Step.Style => new Prompt($"Enter text style name <{Style.Name}>", PromptInput.Text | PromptInput.Enter, []),
        Step.Height => new Prompt($"Specify height <{Context.Formatter.Format(TextPlacement.DefaultHeight(Context, Style))}>",
            PromptInput.Point | PromptInput.Scalar | PromptInput.Enter, [], _start),
        Step.Rotation => new Prompt("Specify rotation angle <0>", PromptInput.Point | PromptInput.Scalar | PromptInput.Enter, [], _start, ScalarKind.Angle),
        _ => new Prompt($"Specify start point ({Style.Name}, {TextPlacement.FormatJustify(_h, _v)})", PromptInput.Point, [JustifyOption, StyleOption]),
    };

    public override void OnOption(string keyword)
    {
        switch (_step)
        {
            case Step.Tag when keyword == InvisibleOption.Keyword:
                _invisible = !_invisible;
                return;
            case Step.Start when keyword == JustifyOption.Keyword:
                _step = Step.Justify;
                return;
            case Step.Start when keyword == StyleOption.Keyword:
                _step = Step.Style;
                return;
            case Step.Justify when TextPlacement.ParseJustify(keyword) is { } j:
                (_h, _v) = j;
                _step = Step.Start;
                return;
            default:
                base.OnOption(keyword);
                return;
        }
    }

    public override void OnText(string text)
    {
        switch (_step)
        {
            case Step.Tag:
                var tag = AttributeDefinitionEntity.NormalizeTag(text);
                if (AttributeDefinitionEntity.ValidateTag(tag) is { } tagError)
                {
                    Context.Error(tagError);
                    return;
                }

                _tag = tag;
                _step = Step.Question;
                return;
            case Step.Question:
                if (AttributeDefinitionEntity.ValidateValue(text) is { } questionError)
                {
                    Context.Error(questionError);
                    return;
                }

                _question = text.Trim();
                _step = Step.Default;
                return;
            case Step.Default:
                if (AttributeDefinitionEntity.ValidateValue(text) is { } valueError)
                {
                    Context.Error(valueError);
                    return;
                }

                _default = text.Trim();
                _step = Step.Start;
                return;
            case Step.Style:
                if (TextStyleEdits.FindByName(Context.State, text) is not { } style)
                {
                    Context.Error($"There is no text style named '{text.Trim()}'.");
                    return;
                }

                _style = style;
                _step = Step.Start;
                return;
            default:
                base.OnText(text);
                return;
        }
    }

    public override void OnEnter()
    {
        switch (_step)
        {
            case Step.Question:
                _question = string.Empty;
                _step = Step.Default;
                return;
            case Step.Default:
                _default = string.Empty;
                _step = Step.Start;
                return;
            case Step.Style:
                _step = Step.Start;
                return;
            case Step.Height:
                SetHeight(TextPlacement.DefaultHeight(Context, Style));
                return;
            case Step.Rotation:
                Commit(0);
                return;
            default:
                Context.Info("Nothing created.");
                Finish();
                return;
        }
    }

    public override void OnPoint(Point2 point)
    {
        switch (_step)
        {
            case Step.Start:
                _start = point;
                _height = TextPlacement.DefaultHeight(Context, Style);
                _step = Style.Height > 0 ? Step.Rotation : Step.Height;
                return;
            case Step.Height:
                SetHeight(_start.DistanceTo(point));
                return;
            case Step.Rotation when point.DistanceTo(_start) > Context.Tolerance.Linear:
                Commit((point - _start).Angle);
                return;
            case Step.Rotation:
                Context.Error("The direction point must differ from the start point.");
                return;
            default:
                base.OnPoint(point);
                return;
        }
    }

    public override void OnScalar(double value)
    {
        switch (_step)
        {
            case Step.Height:
                SetHeight(value);
                return;
            case Step.Rotation:
                Commit(value);
                return;
            default:
                base.OnScalar(value);
                return;
        }
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        switch (_step)
        {
            case Step.Start:
                preview.Entities.Add(Make(cursor, Style.Height > 0 ? Style.Height : TextPlacement.DefaultHeight(Context, Style), 0));
                return;
            case Step.Height:
                preview.Guides.Add((_start, cursor));
                return;
            case Step.Rotation:
                preview.Entities.Add(Make(_start, _height, cursor.DistanceTo(_start) > Context.Tolerance.Linear ? (cursor - _start).Angle : 0));
                preview.Guides.Add((_start, cursor));
                return;
        }
    }

    private void SetHeight(double height)
    {
        if (!(height > Context.Tolerance.Linear) || !double.IsFinite(height))
        {
            Context.Error("The text height must be greater than zero.");
            return;
        }

        _height = height;
        Context.Drafting.TextHeight = height;
        _step = Step.Rotation;
    }

    private AttributeDefinitionEntity Make(Point2 at, double height, double rotation) =>
        new(EntityId.New(), Context.State.CurrentLayerId, _tag, at, height, rotation, Style)
        {
            PromptText = _question,
            DefaultValue = _default,
            Invisible = _invisible,
            HAlign = _h,
            VAlign = _v,
        };

    private void Commit(double rotation)
    {
        var definition = Make(_start, _height, rotation);
        if (Context.TryCommit($"Attribute definition {_tag}", tx => tx.Add(definition)))
        {
            Context.Info($"Attribute {_tag} defined. Include it when you make the block with BLOCK.");
            TextPlacement.WarnMissing(Context, [_tag, _default]);
        }

        Finish();
    }
}

/// <summary>
/// ATTEDIT (BLK-01 P2, D-047): pick a block reference, then each of its attributes asks for a new value; Enter keeps
/// the current one. The changes are one undo step. Values can also be edited (or emptied) in the properties panel.
/// </summary>
public sealed class AttributeEditCommand : CadCommand
{
    private InsertEntity? _target;
    private AttributeValues _values = AttributeValues.Empty;
    private int _index;

    public override string Name => "ATTEDIT";

    private AttributeDefinitionEntity? Current => _target is { } t && _index < t.Block.Attributes.Count ? t.Block.Attributes[_index] : null;

    public override Prompt Prompt => Current is { } a
        ? new Prompt($"{a.Tag}: {a.Question} <{ValueNow(a)}>", PromptInput.Text | PromptInput.Enter, [])
        : new Prompt("Select a block reference with attributes", PromptInput.Point | PromptInput.Pick, []);

    public override void Start()
    {
        if (Context.Selection.Count == 1 && Context.State.Entities.GetValueOrDefault(Context.Selection.Items[0]) is InsertEntity i
            && i.Block.Attributes.Count > 0 && Context.IsEditable(i))
        {
            Choose(i);
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_target is not null)
        {
            base.OnPoint(point);
            return;
        }

        if (Context.PickEntity(point, e => e is InsertEntity) is not InsertEntity insert)
        {
            Context.Error("No block reference there.");
            return;
        }

        if (insert.Block.Attributes.Count == 0)
        {
            Context.Error($"Block '{insert.Block.Name}' has no attributes.");
            return;
        }

        if (!Context.IsEditable(insert))
        {
            Context.Error("That block reference is on a locked layer.");
            return;
        }

        Choose(insert);
    }

    public override void OnText(string text)
    {
        if (Current is not { } a)
        {
            base.OnText(text);
            return;
        }

        if (AttributeDefinitionEntity.ValidateValue(text) is { } error)
        {
            Context.Error(error);
            return;
        }

        _values = _values.With(a.Tag, text.Trim());
        Next();
    }

    public override void OnEnter()
    {
        if (_target is null)
        {
            Context.Info("Nothing selected.");
            Finish();
            return;
        }

        Next();
    }

    private string ValueNow(AttributeDefinitionEntity a) => _values.Get(a.Tag) ?? a.DefaultValue;

    private void Choose(InsertEntity insert)
    {
        _target = insert;
        _values = insert.Attributes;
        _index = 0;
        Context.Info($"Block '{insert.Block.Name}': {insert.Block.Attributes.Count} attribute{(insert.Block.Attributes.Count == 1 ? string.Empty : "s")}. Enter keeps a value.");
    }

    private void Next()
    {
        _index++;
        if (Current is not null)
        {
            return;
        }

        var target = _target!;
        if (target.Attributes.Equals(_values))
        {
            Context.Info("Attributes unchanged.");
        }
        else if (Context.TryCommit($"Edit attributes of {target.Block.Name}", tx => tx.Replace(target with { Attributes = _values })))
        {
            Context.Info("Attributes changed.");
            TextPlacement.WarnMissing(Context, _values.Select(kv => kv.Value));
        }

        Finish();
    }
}
