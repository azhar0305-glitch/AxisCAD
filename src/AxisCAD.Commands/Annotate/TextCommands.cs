using System.Globalization;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Annotate;

/// <summary>Shared text-placement helpers: justification keywords, default height, substitution warnings.</summary>
public static class TextPlacement
{
    /// <summary>Justification options: L/C/R on the baseline, M = middle centre, and the 3×3 grid TL…BR.</summary>
    public static IReadOnlyList<PromptOption> JustifyOptions { get; } =
    [
        new("L", "Left"), new("C", "Center"), new("R", "Right"), new("M", "Middle"),
        new("TL", "TL"), new("TC", "TC"), new("TR", "TR"),
        new("ML", "ML"), new("MC", "MC"), new("MR", "MR"),
        new("BL", "BL"), new("BC", "BC"), new("BR", "BR"),
    ];

    public static (TextHAlign H, TextVAlign V)? ParseJustify(string keyword) => keyword.ToUpperInvariant() switch
    {
        "L" => (TextHAlign.Left, TextVAlign.Baseline),
        "C" => (TextHAlign.Center, TextVAlign.Baseline),
        "R" => (TextHAlign.Right, TextVAlign.Baseline),
        "M" or "MC" => (TextHAlign.Center, TextVAlign.Middle),
        "TL" => (TextHAlign.Left, TextVAlign.Top),
        "TC" => (TextHAlign.Center, TextVAlign.Top),
        "TR" => (TextHAlign.Right, TextVAlign.Top),
        "ML" => (TextHAlign.Left, TextVAlign.Middle),
        "MR" => (TextHAlign.Right, TextVAlign.Middle),
        "BL" => (TextHAlign.Left, TextVAlign.Bottom),
        "BC" => (TextHAlign.Center, TextVAlign.Bottom),
        "BR" => (TextHAlign.Right, TextVAlign.Bottom),
        _ => null,
    };

    public static string FormatJustify(TextHAlign h, TextVAlign v) => (h, v) switch
    {
        (TextHAlign.Left, TextVAlign.Baseline) => "Left",
        (TextHAlign.Center, TextVAlign.Baseline) => "Center",
        (TextHAlign.Right, TextVAlign.Baseline) => "Right",
        _ => (v switch { TextVAlign.Top => "T", TextVAlign.Middle => "M", _ => "B" })
             + (h switch { TextHAlign.Left => "L", TextHAlign.Center => "C", _ => "R" }),
    };

    /// <summary>
    /// Height for new text: a fixed style height (× the annotation scale for an annotative style in model space, D-048),
    /// else the last height entered, else a unit default.
    /// </summary>
    public static double DefaultHeight(CommandContext context, TextStyle style)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(style);
        return style.Height > 0 ? style.Height * context.State.AnnotationFactor(style.Annotative) : context.Drafting.TextHeight ?? context.Units switch
        {
            LengthUnit.Millimeter => 2.5,
            LengthUnit.Centimeter => 0.25,
            LengthUnit.Meter => 0.25,
            LengthUnit.Inch => 6,
            LengthUnit.Foot => 0.5,
            _ => 1,
        };
    }

    /// <summary>Reports characters the stroke font draws as substitutes (ANN-01).</summary>
    public static void WarnMissing(CommandContext context, IEnumerable<string> contents)
    {
        ArgumentNullException.ThrowIfNull(context);
        var missing = contents.Sum(TextLayout.CountMissing);
        if (missing > 0)
        {
            context.Info($"{missing} character{(missing == 1 ? " is" : "s are")} not in the {StrokeFont.Name} font and {(missing == 1 ? "is" : "are")} shown as a box.");
        }
    }

    /// <summary>Command-line content: <c>\P</c> starts a new line. Line endings are normalised.</summary>
    public static string ParseContent(string text) =>
        TextEntity.NormalizeContent(text.Replace("\\P", "\n", StringComparison.Ordinal));

    public static string? CheckContent(string content) =>
        content.Trim().Length == 0 ? "The text is empty."
        : content.Length > TextEntity.MaxLength ? $"Text is limited to {TextEntity.MaxLength:N0} characters."
        : content.Any(c => c != '\n' && char.IsControl(c)) ? "The text contains control characters."
        : null;
}

/// <summary>
/// TEXT: single-line text. Start point (or Justify/Style first), height unless the style fixes it, rotation, then
/// one line per Enter; an empty line finishes. All lines are created in one transaction.
/// </summary>
public sealed class TextCommand : CadCommand
{
    private enum Step
    {
        Start,
        Justify,
        Style,
        Height,
        Rotation,
        Content,
    }

    private static readonly PromptOption JustifyOption = new("J", "Justify");
    private static readonly PromptOption StyleOption = new("S", "Style");
    private readonly List<string> _lines = [];
    private Step _step;
    private TextStyle? _style;
    private TextHAlign _h = TextHAlign.Left;
    private TextVAlign _v = TextVAlign.Baseline;
    private Point2 _start;
    private double _height;
    private double _rotation;

    public override string Name => "TEXT";

    private TextStyle Style => _style ?? Context.State.CurrentTextStyle;

    public override Prompt Prompt => _step switch
    {
        Step.Justify => new Prompt("Enter a justification", PromptInput.None, TextPlacement.JustifyOptions),
        Step.Style => new Prompt($"Enter text style name <{Style.Name}>", PromptInput.Text | PromptInput.Enter, []),
        Step.Height => new Prompt($"Specify height <{Context.Formatter.Format(TextPlacement.DefaultHeight(Context, Style))}>",
            PromptInput.Point | PromptInput.Scalar | PromptInput.Enter, [], _start),
        Step.Rotation => new Prompt("Specify rotation angle of text <0>", PromptInput.Point | PromptInput.Scalar | PromptInput.Enter, [], _start, ScalarKind.Angle),
        Step.Content => new Prompt(_lines.Count == 0 ? "Enter text" : "Enter next line, or Enter to finish", PromptInput.Text | PromptInput.Enter, []),
        _ => new Prompt($"Specify start point of text ({Style.Name}, {TextPlacement.FormatJustify(_h, _v)})", PromptInput.Point, [JustifyOption, StyleOption]),
    };

    public override void OnOption(string keyword)
    {
        if (_step == Step.Start && keyword == JustifyOption.Keyword)
        {
            _step = Step.Justify;
            return;
        }

        if (_step == Step.Start && keyword == StyleOption.Keyword)
        {
            _step = Step.Style;
            return;
        }

        if (_step == Step.Justify && TextPlacement.ParseJustify(keyword) is { } j)
        {
            (_h, _v) = j;
            _step = Step.Start;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnText(string text)
    {
        if (_step == Step.Style)
        {
            if (TextStyleEdits.FindByName(Context.State, text) is not { } style)
            {
                Context.Error($"There is no text style named '{text.Trim()}'.");
                return;
            }

            _style = style;
            _step = Step.Start;
            return;
        }

        if (_step == Step.Content)
        {
            var line = TextPlacement.ParseContent(text).Replace('\n', ' ');
            if (TextPlacement.CheckContent(line) is { } error)
            {
                Context.Error(error);
                return;
            }

            _lines.Add(line);
            return;
        }

        base.OnText(text);
    }

    public override void OnPoint(Point2 point)
    {
        switch (_step)
        {
            case Step.Start:
                _start = point;
                _step = Style.Height > 0 ? Step.Rotation : Step.Height;
                _height = TextPlacement.DefaultHeight(Context, Style);
                return;
            case Step.Height:
                SetHeight(_start.DistanceTo(point));
                return;
            case Step.Rotation:
                if (point.DistanceTo(_start) <= Context.Tolerance.Linear)
                {
                    Context.Error("The direction point must differ from the start point.");
                    return;
                }

                _rotation = (point - _start).Angle;
                _step = Step.Content;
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
                _rotation = value;
                _step = Step.Content;
                return;
            default:
                base.OnScalar(value);
                return;
        }
    }

    public override void OnEnter()
    {
        switch (_step)
        {
            case Step.Style:
                _step = Step.Start;
                return;
            case Step.Height:
                SetHeight(TextPlacement.DefaultHeight(Context, Style));
                return;
            case Step.Rotation:
                _rotation = 0;
                _step = Step.Content;
                return;
            case Step.Content:
                Commit();
                return;
            default:
                Context.Info("Nothing created.");
                Finish();
                return;
        }
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        foreach (var t in Staged())
        {
            preview.Entities.Add(t);
        }

        if (_step is Step.Height or Step.Rotation)
        {
            preview.Guides.Add((_start, cursor));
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

    private List<TextEntity> Staged()
    {
        var result = new List<TextEntity>(_lines.Count);
        var down = -new Vector2(Math.Cos(_rotation), Math.Sin(_rotation)).Perpendicular * (_height * StrokeFont.LineSpacing / StrokeFont.CapHeight);
        for (var i = 0; i < _lines.Count; i++)
        {
            result.Add(new TextEntity(EntityId.New(), Context.State.CurrentLayerId, _start + (down * i), _lines[i], _height, _rotation, Style)
            {
                HAlign = _h,
                VAlign = _v,
            });
        }

        return result;
    }

    private void Commit()
    {
        var texts = Staged();
        if (texts.Count == 0)
        {
            Context.Info("Nothing created.");
            Finish();
            return;
        }

        if (Context.State.FindTextStyle(Style.Id) is null)
        {
            Context.Error("The text style was deleted; nothing created.");
            Finish();
            return;
        }

        if (Context.TryCommit(texts.Count == 1 ? "Text" : $"Text ({texts.Count} lines)", tx =>
        {
            foreach (var t in texts)
            {
                tx.Add(t);
            }
        }))
        {
            Context.Info(texts.Count == 1 ? "1 text created." : $"{texts.Count} texts created.");
            TextPlacement.WarnMissing(Context, _lines);
        }

        Finish();
    }
}

/// <summary>
/// MTEXT: multi-line text in a box. Two corners give the wrap width (and the attachment point by justification),
/// then the content: a multi-line editor in the desktop, or <c>\P</c> for new lines on the command line.
/// </summary>
public sealed class MTextCommand : CadCommand
{
    private enum Step
    {
        First,
        Opposite,
        Height,
        Rotation,
        Justify,
        Style,
        Content,
    }

    private static readonly PromptOption HeightOption = new("H", "Height");
    private static readonly PromptOption JustifyOption = new("J", "Justify");
    private static readonly PromptOption RotationOption = new("R", "Rotation");
    private static readonly PromptOption StyleOption = new("S", "Style");
    private Step _step;
    private TextStyle? _style;
    private TextHAlign _h = TextHAlign.Left;
    private TextVAlign _v = TextVAlign.Top;
    private Point2 _first;
    private Point2 _opposite;
    private double? _height;
    private double _rotation;

    public override string Name => "MTEXT";

    private TextStyle Style => _style ?? Context.State.CurrentTextStyle;

    private double Height => _height ?? TextPlacement.DefaultHeight(Context, Style);

    public override Prompt Prompt => _step switch
    {
        Step.Opposite => new Prompt("Specify opposite corner", PromptInput.Point, [HeightOption, JustifyOption, RotationOption, StyleOption], _first),
        Step.Height => new Prompt($"Specify height <{Context.Formatter.Format(Height)}>", PromptInput.Point | PromptInput.Scalar | PromptInput.Enter, [], _first),
        Step.Rotation => new Prompt("Specify rotation angle <0>", PromptInput.Point | PromptInput.Scalar | PromptInput.Enter, [], _first, ScalarKind.Angle),
        Step.Justify => new Prompt("Enter a justification", PromptInput.None, TextPlacement.JustifyOptions),
        Step.Style => new Prompt($"Enter text style name <{Style.Name}>", PromptInput.Text | PromptInput.Enter, []),
        Step.Content => new Prompt("Enter text (\\P starts a new line)", PromptInput.Text | PromptInput.Paragraph | PromptInput.Enter, []),
        _ => new Prompt($"Specify first corner ({Style.Name}, height {Context.Formatter.Format(Height)})", PromptInput.Point, []),
    };

    public override void OnOption(string keyword)
    {
        if (_step == Step.Opposite)
        {
            _step = keyword switch
            {
                "H" => Step.Height,
                "J" => Step.Justify,
                "R" => Step.Rotation,
                "S" => Step.Style,
                _ => _step,
            };
            if (_step != Step.Opposite)
            {
                return;
            }
        }

        if (_step == Step.Justify && TextPlacement.ParseJustify(keyword) is { } j)
        {
            (_h, _v) = j;
            _step = Step.Opposite;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        switch (_step)
        {
            case Step.First:
                _first = point;
                _step = Step.Opposite;
                return;
            case Step.Opposite:
                if (!(Math.Abs(Local(point).X) > Context.Tolerance.Linear))
                {
                    Context.Error("The box needs a width along the text direction.");
                    return;
                }

                _opposite = point;
                _step = Step.Content;
                return;
            case Step.Height:
                SetHeight(_first.DistanceTo(point));
                return;
            case Step.Rotation:
                if (point.DistanceTo(_first) <= Context.Tolerance.Linear)
                {
                    Context.Error("The direction point must differ from the first corner.");
                    return;
                }

                _rotation = (point - _first).Angle;
                _step = Step.Opposite;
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
                _rotation = value;
                _step = Step.Opposite;
                return;
            default:
                base.OnScalar(value);
                return;
        }
    }

    public override void OnText(string text)
    {
        if (_step == Step.Style)
        {
            if (TextStyleEdits.FindByName(Context.State, text) is not { } style)
            {
                Context.Error($"There is no text style named '{text.Trim()}'.");
                return;
            }

            _style = style;
            _step = Step.Opposite;
            return;
        }

        if (_step != Step.Content)
        {
            base.OnText(text);
            return;
        }

        var content = TextPlacement.ParseContent(text);
        if (TextPlacement.CheckContent(content) is { } error)
        {
            Context.Error(error);
            return;
        }

        var entity = Shape(content);
        if (Context.TryCommit("Multiline text", tx => tx.Add(entity)))
        {
            Context.Info($"Multiline text created ({entity.Layout.Lines.Count} line{(entity.Layout.Lines.Count == 1 ? string.Empty : "s")}).");
            TextPlacement.WarnMissing(Context, [content]);
            Finish();
        }
    }

    public override void OnEnter()
    {
        switch (_step)
        {
            case Step.Height:
                SetHeight(Height);
                return;
            case Step.Rotation:
                _rotation = 0;
                _step = Step.Opposite;
                return;
            case Step.Style:
                _step = Step.Opposite;
                return;
            default:
                Context.Info("Nothing created.");
                Finish();
                return;
        }
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_step != Step.Opposite)
        {
            return;
        }

        var d = new Vector2(Math.Cos(_rotation), Math.Sin(_rotation));
        var l = Local(cursor);
        var a = _first + (d * l.X);
        var b = a + (d.Perpendicular * l.Y);
        var c = _first + (d.Perpendicular * l.Y);
        preview.Guides.Add((_first, a));
        preview.Guides.Add((a, b));
        preview.Guides.Add((b, c));
        preview.Guides.Add((c, _first));
    }

    private Vector2 Local(Point2 p)
    {
        var d = new Vector2(Math.Cos(_rotation), Math.Sin(_rotation));
        var v = p - _first;
        return new Vector2(v.Dot(d), v.Dot(d.Perpendicular));
    }

    private void SetHeight(double h)
    {
        if (!(h > Context.Tolerance.Linear) || !double.IsFinite(h))
        {
            Context.Error("The text height must be greater than zero.");
            return;
        }

        _height = h;
        Context.Drafting.TextHeight = h;
        _step = Step.Opposite;
    }

    private TextEntity Shape(string content)
    {
        var d = new Vector2(Math.Cos(_rotation), Math.Sin(_rotation));
        var l = Local(_opposite);
        double left = Math.Min(0, l.X), right = Math.Max(0, l.X), bottom = Math.Min(0, l.Y), top = Math.Max(0, l.Y);
        var x = _h switch { TextHAlign.Center => (left + right) / 2, TextHAlign.Right => right, _ => left };
        var y = _v switch { TextVAlign.Middle => (top + bottom) / 2, TextVAlign.Bottom => bottom, _ => top };
        var position = _first + (d * x) + (d.Perpendicular * y);
        return new TextEntity(EntityId.New(), Context.State.CurrentLayerId, position, content, Height, _rotation, Style)
        {
            HAlign = _h,
            VAlign = _v == TextVAlign.Baseline ? TextVAlign.Top : _v,
            WrapWidth = right - left,
        };
    }
}

/// <summary>
/// TEXTEDIT: select a text or a leader and replace its content or note (multi-line editor in the desktop). Enter keeps it;
/// a leader's note is emptied in the properties panel.
/// </summary>
public sealed class TextEditCommand : CadCommand
{
    private Entity? _target;

    public override string Name => "TEXTEDIT";

    public override Prompt Prompt => _target is null
        ? new Prompt("Select text or a leader to edit", PromptInput.Point | PromptInput.Pick, [])
        : new Prompt(_target is LeaderEntity ? "Enter the note (\\P starts a new line)" : "Enter new text (\\P starts a new line)",
            PromptInput.Text | PromptInput.Paragraph | PromptInput.Enter, [], InitialText: CurrentContent);

    private string CurrentContent => _target switch
    {
        TextEntity t => t.Content,
        LeaderEntity l => l.Content,
        _ => string.Empty,
    };

    private static bool IsEditableKind(Entity e) => e is TextEntity or LeaderEntity;

    public override void Start()
    {
        // A single selected text or leader is edited directly.
        if (Context.Selection.Count == 1 && Context.State.Entities.GetValueOrDefault(Context.Selection.Items.First()) is { } e
            && IsEditableKind(e) && Context.IsEditable(e))
        {
            _target = e;
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_target is not null)
        {
            base.OnPoint(point);
            return;
        }

        var e = Context.PickEntity(point, IsEditableKind);
        if (e is null)
        {
            Context.Error("No text or leader there.");
            return;
        }

        if (!Context.IsEditable(e))
        {
            Context.Error($"That {e.TypeName.ToLowerInvariant()} is on a locked layer.");
            return;
        }

        _target = e;
    }

    public override void OnText(string text)
    {
        if (_target is null)
        {
            base.OnText(text);
            return;
        }

        string content;
        string? error;
        if (_target is LeaderEntity)
        {
            content = LeaderCommand.ParseNote(text);
            error = LeaderCommand.CheckNote(content);
        }
        else
        {
            content = TextPlacement.ParseContent(text);
            if (_target is TextEntity { IsMultiline: false })
            {
                content = content.Replace('\n', ' ');
            }

            error = TextPlacement.CheckContent(content);
        }

        if (error is not null)
        {
            Context.Error(error);
            return;
        }

        if (content == CurrentContent)
        {
            Context.Info("Text unchanged.");
            Finish();
            return;
        }

        Entity edited = _target switch
        {
            LeaderEntity l => l with { Content = content },
            TextEntity t => t with { Content = content },
            _ => _target,
        };
        if (Context.TryCommit(_target is LeaderEntity ? "Edit leader note" : "Edit text", tx => tx.Replace(edited)))
        {
            Context.Info(_target is LeaderEntity ? (content.Length == 0 ? "Leader note removed." : "Leader note changed.") : "Text changed.");
            TextPlacement.WarnMissing(Context, [content]);
            Finish();
        }
    }

    public override void OnEnter()
    {
        Context.Info(_target is null ? "Nothing selected." : "Text unchanged.");
        Finish();
    }
}

/// <summary>
/// STYLE: list, create, choose and modify text styles. Modifying a style restyles every text that uses it, in
/// one transaction per change. Enter finishes.
/// </summary>
public sealed class StyleCommand : CadCommand
{
    private enum Step
    {
        Menu,
        New,
        Current,
        Rename,
        Height,
        Width,
        Oblique,
    }

    private static readonly PromptOption[] MenuOptions =
    [
        new("N", "New"), new("C", "Current"), new("R", "Rename"), new("H", "Height"),
        new("W", "Width"), new("O", "Oblique"), new("AN", "Annotative"), new("L", "List"),
    ];

    private Step _step;

    public override string Name => "-STYLE";

    public override Prompt Prompt
    {
        get
        {
            var s = Context.State.CurrentTextStyle;
            return _step switch
            {
                Step.New => new Prompt("Enter name for new text style", PromptInput.Text, []),
                Step.Current => new Prompt("Enter text style name to make current", PromptInput.Text, []),
                Step.Rename => new Prompt($"Enter new name for '{s.Name}'", PromptInput.Text, []),
                Step.Height => new Prompt($"Specify fixed height, 0 for variable <{Context.Formatter.Format(s.Height)}>", PromptInput.Scalar, []),
                Step.Width => new Prompt($"Specify width factor <{s.WidthFactor.ToString("0.###", CultureInfo.InvariantCulture)}>", PromptInput.Scalar, [], Scalar: ScalarKind.Number),
                Step.Oblique => new Prompt($"Specify oblique angle <{Oblique(s)}>", PromptInput.Scalar, [], Scalar: ScalarKind.Angle),
                _ => new Prompt($"Text style '{s.Name}' ({Describe(s)})", PromptInput.Enter, MenuOptions),
            };
        }
    }

    public override void OnOption(string keyword)
    {
        if (_step != Step.Menu)
        {
            base.OnOption(keyword);
            return;
        }

        if (keyword == "AN")
        {
            var current = Context.State.CurrentTextStyle;
            Report(TextStyleEdits.Modify(Context.Document, current with { Annotative = !current.Annotative }));
            return;
        }

        if (keyword == "L")
        {
            foreach (var s in Context.State.TextStyles)
            {
                Context.Info($"{s.Name}{(s.Id == Context.State.CurrentTextStyleId ? " (current)" : string.Empty)}: {Describe(s)}");
            }

            return;
        }

        _step = keyword switch
        {
            "N" => Step.New,
            "C" => Step.Current,
            "R" => Step.Rename,
            "H" => Step.Height,
            "W" => Step.Width,
            _ => Step.Oblique,
        };
    }

    public override void OnText(string text)
    {
        var current = Context.State.CurrentTextStyle;
        EditResult result;
        switch (_step)
        {
            case Step.New:
                result = TextStyleEdits.Create(Context.Document, text, current, out _);
                break;
            case Step.Current:
                result = TextStyleEdits.FindByName(Context.State, text) is { } style
                    ? TextStyleEdits.SetCurrent(Context.Document, style.Id)
                    : EditResult.Fail($"There is no text style named '{text.Trim()}'.");
                break;
            case Step.Rename:
                result = current.Id == TextStyleId.Standard
                    ? EditResult.Fail("The Standard text style cannot be renamed.")
                    : TextStyleEdits.Modify(Context.Document, current with { Name = text.Trim() });
                break;
            default:
                base.OnText(text);
                return;
        }

        Report(result);
    }

    public override void OnScalar(double value)
    {
        var s = Context.State.CurrentTextStyle;
        var result = _step switch
        {
            Step.Height when value >= 0 => TextStyleEdits.Modify(Context.Document, s with { Height = value }),
            Step.Height => EditResult.Fail("The height must be zero (variable) or positive."),
            Step.Width => TextStyleEdits.Modify(Context.Document, s with { WidthFactor = value }),
            Step.Oblique => TextStyleEdits.Modify(Context.Document, s with { ObliqueAngle = Angles.NormalizeSigned(value) }),
            _ => EditResult.Fail("A value is not expected here."),
        };
        Report(result);
    }

    public override void OnEnter()
    {
        if (_step != Step.Menu)
        {
            _step = Step.Menu;
            return;
        }

        Finish();
    }

    private void Report(EditResult result)
    {
        if (result.Success)
        {
            Context.Info(result.Message);
            _step = Step.Menu;
        }
        else
        {
            Context.Error(result.Message);
        }
    }

    private string Describe(TextStyle s) => string.Create(CultureInfo.InvariantCulture,
        $"{s.FontName}, height {(s.Height > 0 ? Context.Formatter.Format(s.Height) : "variable")}{(s.Annotative ? " on paper, annotative" : string.Empty)}, width {s.WidthFactor:0.###}, oblique {Oblique(s)}");

    private static string Oblique(TextStyle s) =>
        Angles.RadiansToDegrees(s.ObliqueAngle).ToString("0.##", CultureInfo.InvariantCulture) + "°";
}
