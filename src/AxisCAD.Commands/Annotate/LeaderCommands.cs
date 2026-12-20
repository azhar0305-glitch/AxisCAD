using System.Globalization;
using AxisCAD.Commands.Edit;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Annotate;

/// <summary>
/// MLEADER: arrow tip, landing location, then the note (multi-line; Enter for none). The note goes on the side of
/// the landing away from the tip and reads horizontally. Uses the current leader style, text style and layer; one
/// transaction (D-044).
/// </summary>
public sealed class LeaderCommand : CadCommand
{
    private Point2? _tip;
    private Point2? _landing;

    public override string Name => "MLEADER";

    public override Prompt Prompt =>
        _tip is null ? new Prompt("Specify leader arrowhead location", PromptInput.Point, [])
        : _landing is null ? new Prompt("Specify leader landing location", PromptInput.Point, [], _tip)
        : new Prompt("Enter the note (\\P starts a new line, Enter for none)", PromptInput.Text | PromptInput.Paragraph | PromptInput.Enter, []);

    /// <summary>Note text from the command line or editor: <c>\P</c> and line breaks start new lines; blank lines at the ends are dropped.</summary>
    public static string ParseNote(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = TextPlacement.ParseContent(text).Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[0].Trim().Length == 0)
        {
            lines.RemoveAt(0);
        }

        while (lines.Count > 0 && lines[^1].Trim().Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join('\n', lines);
    }

    /// <summary>An error for a note that cannot be stored, or null. An empty note is allowed.</summary>
    public static string? CheckNote(string note) =>
        note.Length > TextEntity.MaxLength ? $"Text is limited to {TextEntity.MaxLength:N0} characters."
        : note.Any(c => c != '\n' && char.IsControl(c)) ? "The text contains control characters."
        : null;

    public override void OnPoint(Point2 point)
    {
        if (_tip is null)
        {
            _tip = point;
            return;
        }

        if (_landing is null)
        {
            if (point.DistanceTo(_tip.Value) <= Context.Tolerance.Linear)
            {
                Context.Error("The landing must be away from the arrowhead.");
                return;
            }

            _landing = point;
            return;
        }

        base.OnPoint(point);
    }

    public override void OnText(string text)
    {
        if (_landing is null)
        {
            base.OnText(text);
            return;
        }

        var note = ParseNote(text);
        if (CheckNote(note) is { } error)
        {
            Context.Error(error);
            return;
        }

        Create(note);
    }

    public override void OnEnter()
    {
        if (_landing is null)
        {
            Context.Info("Nothing created.");
            Finish();
            return;
        }

        Create(string.Empty);
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_tip is { } tip && _landing is null && Build(tip, cursor, string.Empty) is { } leader)
        {
            preview.Entities.Add(leader);
        }
    }

    private LeaderEntity? Build(Point2 tip, Point2 landing, string note)
    {
        var s = Context.State;
        var leader = new LeaderEntity(EntityId.New(), s.CurrentLayerId, [new LeaderLine([tip])], landing, note, 0, s.CurrentLeaderStyle, s.CurrentTextStyle)
        {
            SizeFactor = s.AnnotationFactor(s.CurrentLeaderStyle.Annotative),
        };
        return leader.Validate(Context.Tolerance) is null ? leader : null;
    }

    private void Create(string note)
    {
        var s = Context.State;
        var leader = new LeaderEntity(EntityId.New(), s.CurrentLayerId, [new LeaderLine([_tip!.Value])], _landing!.Value, note, 0, s.CurrentLeaderStyle, s.CurrentTextStyle)
        {
            SizeFactor = s.AnnotationFactor(s.CurrentLeaderStyle.Annotative),
        };
        if (leader.Validate(Context.Tolerance) is { } error)
        {
            Context.Error(error);
            return;
        }

        if (Context.TryCommit("Leader", tx => tx.Add(leader)))
        {
            Context.Info(note.Length == 0 ? "Leader created without a note." : "Leader created.");
            TextPlacement.WarnMissing(Context, [note]);
            Finish();
        }
    }
}

/// <summary>
/// MLEADERADD and MLEADERREMOVE: pick a leader (or have one selected), then pick arrowhead locations to add leader
/// lines to it, or leader lines to remove. Each pick is one undo step; Enter finishes. The last line cannot be removed.
/// </summary>
public sealed class LeaderLineEditCommand(bool remove) : CadCommand
{
    private EntityId? _leader;
    private int _changed;

    public override string Name => remove ? "MLEADERREMOVE" : "MLEADERADD";

    public override Prompt Prompt =>
        _leader is null ? new Prompt("Select a leader", PromptInput.Point | PromptInput.Pick, [])
        : remove ? new Prompt("Select a leader line to remove, or Enter to finish", PromptInput.Point | PromptInput.Pick | PromptInput.Enter, [])
        : new Prompt("Specify arrowhead location, or Enter to finish", PromptInput.Point | PromptInput.Enter, [], Current?.Landing);

    private LeaderEntity? Current => _leader is { } id ? Context.State.Entities.GetValueOrDefault(id) as LeaderEntity : null;

    public override void Start()
    {
        // A single selected, editable leader is used without asking.
        var selected = Context.Selection.Items.Select(id => Context.State.Entities.GetValueOrDefault(id)).OfType<LeaderEntity>().ToList();
        if (Context.Selection.Count == 1 && selected.Count == 1 && Context.IsEditable(selected[0]))
        {
            _leader = selected[0].Id;
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_leader is null)
        {
            switch (Context.PickEntity(point))
            {
                case LeaderEntity l when !Context.IsEditable(l):
                    Context.Error("That leader is on a locked layer.");
                    return;
                case LeaderEntity l:
                    _leader = l.Id;
                    return;
                case null:
                    Context.Error("No object there.");
                    return;
                default:
                    Context.Error("Select a leader.");
                    return;
            }
        }

        if (Current is not { } leader)
        {
            Context.Error("The leader no longer exists.");
            Finish();
            return;
        }

        if (remove)
        {
            Remove(leader, point);
        }
        else
        {
            Add(leader, point);
        }
    }

    public override void OnEnter()
    {
        if (_changed == 0)
        {
            Context.Info("No leader lines changed.");
        }

        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (!remove && Current is { } leader && leader.Lines.Length < LeaderEntity.MaxLines)
        {
            var next = leader.WithLine(new LeaderLine([cursor]));
            if (next.Validate(Context.Tolerance) is null)
            {
                preview.Entities.Add(next);
            }
        }
    }

    private void Add(LeaderEntity leader, Point2 tip)
    {
        if (leader.Lines.Length >= LeaderEntity.MaxLines)
        {
            Context.Error($"A leader can have at most {LeaderEntity.MaxLines} leader lines.");
            return;
        }

        var next = leader.WithLine(new LeaderLine([tip]));
        if (next.Validate(Context.Tolerance) is { } error)
        {
            Context.Error(error);
            return;
        }

        if (Context.TryCommit("Add leader line", tx => tx.Replace(next)))
        {
            _changed++;
            Context.Info($"Leader line added ({next.Lines.Length} in all).");
        }
    }

    private void Remove(LeaderEntity leader, Point2 pick)
    {
        var (index, distance) = leader.NearestLine(pick);
        if (index < 0 || distance > Context.PickRadius)
        {
            Context.Error("No leader line of this leader there.");
            return;
        }

        if (leader.WithoutLine(index) is not { } next)
        {
            Context.Error("A leader needs at least one leader line; erase the leader to remove it all.");
            return;
        }

        if (Context.TryCommit("Remove leader line", tx => tx.Replace(next)))
        {
            _changed++;
            Context.Info($"Leader line removed ({next.Lines.Length} left).");
        }
    }
}

/// <summary>
/// MLEADERSTYLE: list, create, choose and modify leader styles. Modifying a style updates every leader that uses it,
/// one transaction per change. Enter finishes.
/// </summary>
public sealed class LeaderStyleCommand : CadCommand
{
    private enum Step
    {
        Menu,
        New,
        Current,
        Rename,
        Arrow,
        ArrowSize,
        TextHeight,
        Landing,
    }

    private static readonly PromptOption[] MenuOptions =
    [
        new("N", "New"), new("C", "Current"), new("R", "Rename"), new("K", "Arrow kind"), new("A", "Arrow size"),
        new("T", "Text height"), new("D", "Landing length"), new("AN", "Annotative"), new("L", "List"),
    ];

    private static readonly PromptOption[] ArrowOptions = [new("C", "Closed"), new("O", "Open"), new("D", "Dot"), new("N", "None")];

    private Step _step;

    public override string Name => "-MLEADERSTYLE";

    public override Prompt Prompt
    {
        get
        {
            var s = Context.State.CurrentLeaderStyle;
            var f = Context.Formatter;
            return _step switch
            {
                Step.New => new Prompt("Enter name for new leader style", PromptInput.Text, []),
                Step.Current => new Prompt("Enter leader style name to make current", PromptInput.Text, []),
                Step.Rename => new Prompt($"Enter new name for '{s.Name}'", PromptInput.Text, []),
                Step.Arrow => new Prompt($"Arrow kind <{s.Arrow}>", PromptInput.None, ArrowOptions),
                Step.ArrowSize => new Prompt($"Specify arrow size <{f.Format(s.ArrowSize)}>", PromptInput.Scalar, []),
                Step.TextHeight => new Prompt($"Specify text height <{f.Format(s.TextHeight)}>", PromptInput.Scalar, []),
                Step.Landing => new Prompt($"Specify landing length (0 for none) <{f.Format(s.LandingLength)}>", PromptInput.Scalar, []),
                _ => new Prompt($"Leader style '{s.Name}' ({Describe(s, f)})", PromptInput.Enter, MenuOptions),
            };
        }
    }

    public static string Describe(LeaderStyle s, LengthFormatter f)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(f);
        return $"{s.Arrow.ToString().ToLower(CultureInfo.InvariantCulture)} arrow {f.Format(s.ArrowSize)}, text {f.Format(s.TextHeight)}, landing {f.Format(s.LandingLength)}{(s.Annotative ? ", annotative (paper sizes)" : string.Empty)}";
    }

    public override void OnOption(string keyword)
    {
        var s = Context.State.CurrentLeaderStyle;
        if (_step == Step.Arrow)
        {
            var arrow = keyword switch
            {
                "O" => LeaderArrow.Open,
                "D" => LeaderArrow.Dot,
                "N" => LeaderArrow.None,
                _ => LeaderArrow.Closed,
            };
            Report(LeaderStyleEdits.Modify(Context.Document, s with { Arrow = arrow }));
            return;
        }

        if (_step != Step.Menu)
        {
            base.OnOption(keyword);
            return;
        }

        if (keyword == "AN")
        {
            Report(LeaderStyleEdits.Modify(Context.Document, s with { Annotative = !s.Annotative }));
            return;
        }

        if (keyword == "L")
        {
            foreach (var style in Context.State.LeaderStyles)
            {
                Context.Info($"{style.Name}{(style.Id == Context.State.CurrentLeaderStyleId ? " (current)" : string.Empty)}: {Describe(style, Context.Formatter)}");
            }

            return;
        }

        _step = keyword switch
        {
            "N" => Step.New,
            "C" => Step.Current,
            "R" => Step.Rename,
            "K" => Step.Arrow,
            "A" => Step.ArrowSize,
            "T" => Step.TextHeight,
            _ => Step.Landing,
        };
    }

    public override void OnText(string text)
    {
        var current = Context.State.CurrentLeaderStyle;
        EditResult result;
        switch (_step)
        {
            case Step.New:
                result = LeaderStyleEdits.Create(Context.Document, text, current, out _);
                break;
            case Step.Current:
                result = LeaderStyleEdits.FindByName(Context.State, text) is { } style
                    ? LeaderStyleEdits.SetCurrent(Context.Document, style.Id)
                    : EditResult.Fail($"There is no leader style named '{text.Trim()}'.");
                break;
            case Step.Rename:
                result = current.Id == LeaderStyleId.Standard
                    ? EditResult.Fail("The Standard leader style cannot be renamed.")
                    : LeaderStyleEdits.Modify(Context.Document, current with { Name = text.Trim() });
                break;
            default:
                base.OnText(text);
                return;
        }

        Report(result);
    }

    public override void OnScalar(double value)
    {
        var s = Context.State.CurrentLeaderStyle;
        var result = _step switch
        {
            Step.ArrowSize => LeaderStyleEdits.Modify(Context.Document, s with { ArrowSize = value }),
            Step.TextHeight => LeaderStyleEdits.Modify(Context.Document, s with { TextHeight = value }),
            Step.Landing => LeaderStyleEdits.Modify(Context.Document, s with { LandingLength = value }),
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
}

/// <summary>
/// MLEADERALIGN: select leaders, pick the leader to align to, then a direction from its landing. Every other
/// selected leader's landing (and so its note) moves square onto that line; arrow tips stay where they point.
/// One transaction.
/// </summary>
public sealed class LeaderAlignCommand : SelectionEditCommand
{
    private LeaderEntity? _reference;

    public override string Name => "MLEADERALIGN";

    protected override Prompt StepPrompt => _reference is null
        ? new Prompt("Select leader to align to", PromptInput.Point | PromptInput.Pick, [])
        : new Prompt("Specify direction", PromptInput.Point, [], _reference.Landing);

    public override void OnPoint(Point2 point)
    {
        if (!HasSources)
        {
            base.OnPoint(point);
            return;
        }

        if (_reference is null)
        {
            if (Context.PickEntity(point) is LeaderEntity l)
            {
                _reference = l;
            }
            else
            {
                Context.Error("Select a leader.");
            }

            return;
        }

        var moved = Align(Sources, _reference, point, Context.Tolerance, out var error);
        if (moved is null)
        {
            Context.Error(error!);
            return;
        }

        if (moved.Count == 0)
        {
            Context.Info("The leaders are already aligned.");
            Finish();
            return;
        }

        if (Context.TryCommit("Align leaders", tx =>
            {
                foreach (var l in moved)
                {
                    tx.Replace(l);
                }
            }))
        {
            Context.Info($"{moved.Count} leader{(moved.Count == 1 ? string.Empty : "s")} aligned.");
            Finish();
        }
    }

    protected override void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
        if (_reference is not null && Align(Sources, _reference, cursor, Context.Tolerance, out _) is { } moved)
        {
            preview.Entities.AddRange(moved);
        }
    }

    /// <summary>The selected leaders (other than the reference) whose landing moves onto the line, or null with an error.</summary>
    public static List<LeaderEntity>? Align(IReadOnlyList<Entity> sources, LeaderEntity reference, Point2 direction, Tolerance tolerance, out string? error)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(reference);
        error = null;
        if (!(direction - reference.Landing).TryNormalize(tolerance.Linear, out var u))
        {
            error = "The direction point must differ from the leader's landing.";
            return null;
        }

        var leaders = sources.OfType<LeaderEntity>().Where(l => l.Id != reference.Id).ToList();
        if (leaders.Count == 0)
        {
            error = "Select at least one other leader to align.";
            return null;
        }

        var moved = new List<LeaderEntity>();
        foreach (var l in leaders)
        {
            var landing = reference.Landing + (u * (l.Landing - reference.Landing).Dot(u));
            if (landing.DistanceTo(l.Landing) > tolerance.Linear)
            {
                moved.Add(l with { Landing = landing });
            }
        }

        if (moved.FirstOrDefault(l => l.Validate(tolerance) is not null) is { } bad)
        {
            error = "A leader cannot be aligned there: " + bad.Validate(tolerance);
            return null;
        }

        return moved;
    }
}
