using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands;

public enum CommandMessageKind
{
    /// <summary>Echo of what the user entered, including the command it answered.</summary>
    Echo,
    Info,
    Error,
}

public sealed record CommandMessage(CommandMessageKind Kind, string Text);

/// <summary>
/// Per-document command dispatcher shared by toolbar, aliases and command line. Parses typed input
/// according to the active prompt, routes picked points, handles Enter/Escape and idle repeat.
/// </summary>
public sealed class CommandEngine
{
    public const int MaxHistory = 500;
    private readonly List<CommandMessage> _history = [];

    public CommandEngine(CadDocument document, CommandRegistry registry, SelectionSet? selection = null, IViewController? view = null)
    {
        Document = document ?? throw new ArgumentNullException(nameof(document));
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
        Selection = selection ?? new SelectionSet();
        View = view;
        Context = new CommandContext(this);
    }

    public CadDocument Document { get; }
    public CommandRegistry Registry { get; }
    public SelectionSet Selection { get; }
    public IViewController? View { get; set; }

    /// <summary>Where COPYCLIP, CUTCLIP and PASTECLIP keep objects (D-063); null when there is none.</summary>
    public Edit.IObjectClipboard? Clipboard { get; init; }

    /// <summary>Where WBLOCK writes a new drawing file (D-064); null when files cannot be written.</summary>
    public Blocks.IDrawingFileWriter? FileWriter { get; init; }

    /// <summary>What the last ERASE removed in this drawing, for OOPS (D-064).</summary>
    public Edit.ErasedObjects? LastErased { get; set; }

    /// <summary>What the last LAYISO changed in this drawing, for LAYUNISO (D-064).</summary>
    public Edit.LayerIsolation? LayerIsolation { get; set; }
    public CommandContext Context { get; }

    /// <summary>Drafting aids (OSNAP, ORTHO, polar, grid snap); may be shared by the session across documents.</summary>
    public DraftingSettings Drafting { get; init; } = new();

    public CadCommand? Active { get; private set; }
    public Prompt Prompt => Active?.Prompt ?? Prompt.Idle;
    public bool IsIdle => Active is null;

    /// <summary>Name of the last command that finished normally and may be repeated by idle Enter.</summary>
    public string? LastCommandName { get; private set; }

    /// <summary>Object pick reach in drawing units (half the pickbox at the current zoom); set by the view.</summary>
    public double PickRadius { get; set; } = 1e-3;

    /// <summary>Current pointer position in drawing units after ORTHO/snap; used for direct distance entry.</summary>
    public Point2 Cursor { get; set; }

    /// <summary>
    /// Where a typed distance is measured from instead of the prompt's previous point: the tracked point when the
    /// pointer is on an object snap tracking guide (D-048). Set by the view with <see cref="Cursor"/>; null otherwise.
    /// </summary>
    public Point2? DistanceOrigin { get; set; }

    public IReadOnlyList<CommandMessage> History => _history;

    public event EventHandler<CommandMessage>? MessagePosted;

    /// <summary>Raised when the active command or its prompt may have changed.</summary>
    public event EventHandler? StateChanged;

    internal Point2? LastPoint { get; set; }
    internal bool ErrorRaised { get; set; }

    /// <summary>Starts a command by name or alias, cancelling any active command first.</summary>
    public bool Start(string token)
    {
        if (!Registry.TryResolve(token, out var descriptor))
        {
            Post(CommandMessageKind.Error, $"Unknown command '{token.Trim()}'.");
            return false;
        }

        if (descriptor.Factory is null)
        {
            Post(CommandMessageKind.Error, $"{descriptor.Name} is not available yet.");
            return false;
        }

        if (Active is not null)
        {
            Cancel();
        }

        var command = descriptor.Factory();
        command.Attach(Context);
        Active = command;
        LastPoint = null;
        ErrorRaised = false;
        Post(CommandMessageKind.Echo, $"Command: {descriptor.Name}");
        command.Start();
        AfterInput(descriptor.Repeatable);
        return true;
    }

    /// <summary>
    /// Starts a command instance that is not in the registry (e.g. a grip edit started by the pointer).
    /// It is never repeated by idle Enter.
    /// </summary>
    public void Run(CadCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Active is not null)
        {
            Cancel();
        }

        command.Attach(Context);
        Active = command;
        LastPoint = null;
        ErrorRaised = false;
        Post(CommandMessageKind.Echo, $"Command: {command.Name}");
        command.Start();
        AfterInput(repeatable: false);
    }

    /// <summary>Text from the command line. Idle: a command name, or empty to repeat. Active: input for the prompt.</summary>
    public void SubmitText(string? text)
    {
        var t = text?.Trim() ?? string.Empty;
        if (Active is null)
        {
            if (t.Length == 0)
            {
                if (LastCommandName is not null)
                {
                    Start(LastCommandName);
                }

                return;
            }

            Start(t);
            return;
        }

        var prompt = Active.Prompt;
        Post(CommandMessageKind.Echo, $"{prompt.Display} {t}".TrimEnd());
        ErrorRaised = false;
        Dispatch(prompt, t);
        AfterInput(IsRepeatable(Active));
    }

    /// <summary>A point picked on the canvas (already ORTHO/snap-adjusted by the caller).</summary>
    public void SubmitPoint(Point2 point)
    {
        if (Active is null || !Active.Prompt.Has(PromptInput.Point))
        {
            return;
        }

        if (!point.IsFinite)
        {
            Post(CommandMessageKind.Error, "The picked point is not finite.");
            return;
        }

        ErrorRaised = false;
        DispatchPoint(point);
        AfterInput(IsRepeatable(Active));
    }

    public void Enter() => SubmitText(string.Empty);

    /// <summary>Cancels the active command and discards its staged changes. Returns false when idle.</summary>
    public bool Cancel()
    {
        if (Active is null)
        {
            return false;
        }

        var command = Active;
        command.OnCancel();
        command.MarkFinished();
        Active = null;
        LastPoint = null;
        Post(CommandMessageKind.Info, "*Cancel*");
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public PreviewScene BuildPreview(Point2 cursor)
    {
        if (Active is null)
        {
            return PreviewScene.Empty;
        }

        var scene = new PreviewScene();
        Active.BuildPreview(cursor, scene);
        return scene;
    }

    public string? DescribeCursor(Point2 cursor) => Active?.DescribeCursor(cursor);

    internal void Post(CommandMessageKind kind, string text)
    {
        var message = new CommandMessage(kind, text);
        _history.Add(message);
        if (_history.Count > MaxHistory)
        {
            _history.RemoveRange(0, _history.Count - MaxHistory);
        }

        MessagePosted?.Invoke(this, message);
    }

    private void Dispatch(Prompt prompt, string t)
    {
        var command = Active!;
        if (t.Length == 0)
        {
            command.OnEnter();
            return;
        }

        if (prompt.MatchOption(t) is { } option)
        {
            command.OnOption(option.Keyword);
            return;
        }

        if (prompt.Has(PromptInput.Text))
        {
            command.OnText(t);
            return;
        }

        if (prompt.Has(PromptInput.Point) && InputParser.LooksLikePoint(t))
        {
            // Relative input is measured from the prompt's anchor (e.g. a COPY base point), else the last point.
            var p = InputParser.ParsePoint(t, Document.State.ActiveUnits, prompt.Anchor ?? LastPoint);
            if (p.Success)
            {
                DispatchPoint(p.Value);
            }
            else
            {
                Context.Error(p.Error!);
            }

            return;
        }

        if (prompt.Has(PromptInput.Scalar))
        {
            var v = prompt.Scalar switch
            {
                ScalarKind.Angle => InputParser.ParseAngleDegrees(t),
                ScalarKind.Number => InputParser.ParseNumber(t),
                _ => InputParser.ParseLength(t, Document.State.ActiveUnits),
            };
            if (v.Success)
            {
                command.OnScalar(v.Value);
            }
            else
            {
                Context.Error(v.Error!);
            }

            return;
        }

        if (prompt.Has(PromptInput.Point) && (DistanceOrigin ?? prompt.Anchor) is { } anchor)
        {
            DirectDistance(anchor, t);
            return;
        }

        Context.Error(prompt.Has(PromptInput.Point)
            ? $"'{t}' is not a point. Use x,y or @dx,dy or @distance<angle."
            : $"'{t}' is not valid here.");
    }

    private void DirectDistance(Point2 anchor, string t)
    {
        var d = InputParser.ParseLength(t, Document.State.ActiveUnits);
        if (!d.Success)
        {
            Context.Error($"'{t}' is not a point or distance. Use x,y or @dx,dy or @distance<angle.");
            return;
        }

        if (!(d.Value > 0))
        {
            Context.Error("Distance must be greater than zero.");
            return;
        }

        if (!(Cursor - anchor).TryNormalize(Document.Tolerance.Linear, out var direction))
        {
            Context.Error("Move the cursor to show a direction, or enter a point.");
            return;
        }

        DispatchPoint(anchor + (direction * d.Value));
    }

    private void DispatchPoint(Point2 p)
    {
        Active!.OnPoint(p);
        if (!ErrorRaised)
        {
            LastPoint = p;
        }
    }

    /// <summary>
    /// Null when the command was cancelled while handling its own input (for example when that input switched the
    /// window to another drawing): nothing is left to repeat.
    /// </summary>
    private bool IsRepeatable(CadCommand? command) =>
        command is not null && Registry.TryResolve(command.Name, out var d) && d.Repeatable;

    private void AfterInput(bool repeatable)
    {
        if (Active is { IsFinished: true } finished)
        {
            if (repeatable)
            {
                LastCommandName = finished.Name;
            }

            Active = null;
            LastPoint = null;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
