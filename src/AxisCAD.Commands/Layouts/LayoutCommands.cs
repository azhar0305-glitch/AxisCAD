using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Layouts;

/// <summary>
/// LAYOUT: create, switch to, rename, delete or list paper-space layouts (PRT-02). Switching is not an edit;
/// creating, renaming and deleting are undoable transactions. Deleting a layout deletes the objects on it.
/// </summary>
public sealed class LayoutCommand : CadCommand
{
    private static readonly PromptOption New = new("N", "New");
    private static readonly PromptOption Set = new("S", "Set");
    private static readonly PromptOption Rename = new("R", "Rename");
    private static readonly PromptOption Delete = new("D", "Delete");
    private static readonly PromptOption ModelSpace = new("M", "Model");
    private static readonly PromptOption List = new("L", "List");
    private static readonly PromptOption[] All = [New, Set, Rename, Delete, ModelSpace, List];

    private PromptOption? _operation;
    private Layout? _renaming;

    public override string Name => "LAYOUT";

    public override Prompt Prompt
    {
        get
        {
            var state = Context.State;
            if (_operation is null)
            {
                return new Prompt($"Current space: {state.ActiveLayout?.Name ?? Layout.ModelName}. Layout option", PromptInput.Enter, All);
            }

            if (_operation == New)
            {
                return new Prompt($"Name for the new layout <{LayoutEdits.NextName(state)}>", PromptInput.Text | PromptInput.Enter, []);
            }

            if (_renaming is { } r)
            {
                return new Prompt($"New name for '{r.Name}'", PromptInput.Text | PromptInput.Enter, []);
            }

            var current = state.ActiveLayout is { } a ? $" <{a.Name}>" : string.Empty;
            return new Prompt($"Layout to {_operation.Label.ToLowerInvariant()}{current}", PromptInput.Text | PromptInput.Enter, []);
        }
    }

    public override void OnOption(string keyword)
    {
        if (_operation is not null || All.FirstOrDefault(o => o.Keyword == keyword) is not { } option)
        {
            base.OnOption(keyword);
            return;
        }

        if (option == ModelSpace)
        {
            Context.Document.SetActiveLayout(null);
            Context.Selection.Clear();
            Context.Info("Model space.");
            Finish();
            return;
        }

        if (option == List)
        {
            var layouts = Context.State.Layouts;
            Context.Info(layouts.Count == 0
                ? "There are no layouts. LAYOUT New creates one."
                : string.Join("; ", layouts.Select(l => string.Create(CultureInfo.InvariantCulture,
                    $"{l.Name}: {l.Page.Paper.Name} {l.Page.Orientation.ToString().ToLowerInvariant()}, {l.PaperOrder.Count} object(s)"))));
            return;
        }

        _operation = option;
    }

    public override void OnText(string text)
    {
        var state = Context.State;
        if (_operation == New)
        {
            Create(text.Trim());
            return;
        }

        if (_renaming is { } r)
        {
            if (Context.TryCommit("Rename layout", tx => tx.Update(s => LayoutEdits.Rename(s, r.Id, text.Trim()))))
            {
                Context.Info($"Layout '{r.Name}' renamed to '{text.Trim()}'.");
                Finish();
            }

            return;
        }

        if (state.FindLayout(text.Trim()) is not { } layout)
        {
            Context.Error($"There is no layout named '{text.Trim()}'.");
            return;
        }

        Apply(layout);
    }

    public override void OnEnter()
    {
        if (_operation is null || _renaming is not null)
        {
            Finish();
            return;
        }

        if (_operation == New)
        {
            Create(LayoutEdits.NextName(Context.State));
        }
        else if (Context.State.ActiveLayout is { } current)
        {
            Apply(current);
        }
        else
        {
            Context.Error("Type a layout name.");
        }
    }

    private void Apply(Layout layout)
    {
        if (_operation == Set)
        {
            Context.Document.SetActiveLayout(layout.Id);
            Context.Selection.Clear();
            Context.Info($"Layout '{layout.Name}'.");
            Finish();
        }
        else if (_operation == Rename)
        {
            _renaming = layout;
        }
        else if (_operation == Delete)
        {
            var count = layout.PaperOrder.Count;
            if (Context.TryCommit("Delete layout", tx => tx.Update(s => LayoutEdits.Delete(s, layout.Id))))
            {
                Context.Selection.Reconcile(Context.State);
                Context.Info($"Layout '{layout.Name}' and its {count} object(s) deleted. Undo restores them.");
                Finish();
            }
        }
    }

    private void Create(string name)
    {
        var id = LayoutId.New();
        if (Context.TryCommit("New layout", tx => tx.Update(s => LayoutEdits.Create(s, id, name, PageSetup.Default))))
        {
            Context.Document.SetActiveLayout(id);
            Context.Selection.Clear();
            Context.Info($"Layout '{name}' created ({PageSetup.Default.Paper.Name} {PageSetup.Default.Orientation.ToString().ToLowerInvariant()}). MVIEW adds a viewport; PLOT prints it.");
            Finish();
        }
    }
}

/// <summary>Shared checks for the viewport commands.</summary>
internal static class ViewportCommands
{
    public static bool RequirePaper(CommandContext context, string command)
    {
        if (context.State.IsPaperSpace)
        {
            return true;
        }

        context.Error($"{command} works on a layout. Switch to a layout tab (or LAYOUT Set) first.");
        return false;
    }

    /// <summary>The single preselected viewport, if that is exactly what is selected.</summary>
    public static ViewportEntity? Preselected(CommandContext context) =>
        context.Selection.Count == 1 && context.State.Entities.GetValueOrDefault(context.Selection.Items[0]) is ViewportEntity vp ? vp : null;

    public static ViewportEntity? Pick(CommandContext context, Point2 point)
    {
        if (context.PickEntity(point, e => e is ViewportEntity) is ViewportEntity vp)
        {
            if (!context.IsEditable(vp))
            {
                context.Error("That viewport is on a locked layer.");
                return null;
            }

            return vp;
        }

        context.Error("No viewport there; pick a viewport frame.");
        return null;
    }

    public static string Describe(ViewportEntity vp, LengthUnit units) => DrawingScale.Describe(vp.Scale, units);
}

/// <summary>
/// MVIEW: draws a viewport on the active layout by two corners (or Fit: the printable area). The new viewport
/// shows the whole model; VPSCALE sets an exact scale.
/// </summary>
public sealed class MviewCommand : CadCommand
{
    private static readonly PromptOption FitOption = new("F", "Fit");
    private Point2? _first;

    public override string Name => "MVIEW";

    public override Prompt Prompt => _first is null
        ? new Prompt("First corner of the viewport", PromptInput.Point, [FitOption])
        : new Prompt("Opposite corner", PromptInput.Point, [], _first);

    public override void Start()
    {
        if (!ViewportCommands.RequirePaper(Context, Name))
        {
            Finish();
        }
    }

    public override void OnOption(string keyword)
    {
        if (_first is null && keyword == FitOption.Keyword)
        {
            Create(Context.State.ActiveLayout!.Page.PrintableBounds);
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        if (_first is not { } a)
        {
            _first = point;
            Context.LastPoint = point;
            return;
        }

        var rect = Bounds2.FromPoints(a, point);
        if (rect.Width <= Context.Tolerance.Linear || rect.Height <= Context.Tolerance.Linear)
        {
            Context.Error("A viewport needs a width and a height.");
            return;
        }

        Create(rect);
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_first is { } a)
        {
            var c = Bounds2.FromPoints(a, cursor).Corners().ToArray();
            for (var i = 0; i < 4; i++)
            {
                preview.Guides.Add((c[i], c[(i + 1) % 4]));
            }
        }
    }

    private void Create(Bounds2 rect)
    {
        var state = Context.State;
        var vp = new ViewportEntity(EntityId.New(), state.CurrentLayerId, rect.Center, rect.Width, rect.Height, Point2.Origin, 1);
        var extents = state.ModelExtents;
        vp = extents.IsEmpty ? vp : vp.FitTo(extents);
        if (Context.TryCommit("Viewport", tx => tx.Add(vp)))
        {
            Context.Info(extents.IsEmpty
                ? "Viewport created. Model space is empty; VPSCALE sets its scale."
                : $"Viewport created showing the whole model at {ViewportCommands.Describe(vp, state.Units)}. VPSCALE sets an exact scale.");
            Finish();
        }
    }
}

/// <summary>VPSCALE: sets a viewport's exact scale (1:50, 1/4"=1'-0") about its view centre, or Fit to the model.</summary>
public sealed class VpScaleCommand : CadCommand
{
    private static readonly PromptOption FitOption = new("F", "Fit");
    private ViewportEntity? _target;

    public override string Name => "VPSCALE";

    public override Prompt Prompt => _target is null
        ? new Prompt("Select a viewport", PromptInput.Point | PromptInput.Pick, [])
        : new Prompt($"Viewport scale, e.g. 1:50 or 1/4\"=1'-0\" <{ViewportCommands.Describe(_target, Context.State.Units)}>", PromptInput.Text | PromptInput.Enter, [FitOption]);

    public override void Start()
    {
        if (!ViewportCommands.RequirePaper(Context, Name))
        {
            Finish();
            return;
        }

        if (ViewportCommands.Preselected(Context) is { } vp)
        {
            Take(vp);
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_target is not null)
        {
            base.OnPoint(point);
            return;
        }

        if (ViewportCommands.Pick(Context, point) is { } vp)
        {
            Take(vp);
        }
    }

    public override void OnOption(string keyword)
    {
        if (_target is { } vp && keyword == FitOption.Keyword)
        {
            var extents = Context.State.ModelExtents;
            if (extents.IsEmpty)
            {
                Context.Error("Model space is empty; there is nothing to fit.");
                return;
            }

            Commit(vp.FitTo(extents));
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnText(string text)
    {
        if (_target is not { } vp)
        {
            base.OnText(text);
            return;
        }

        if (!DrawingScale.TryParse(text, Context.State.Units, out var scale, out var error))
        {
            Context.Error(error!);
            return;
        }

        Commit(vp with { Scale = scale });
    }

    private void Take(ViewportEntity vp)
    {
        if (vp.IsLocked)
        {
            Context.Error("The viewport display is locked (VPLOCK Off unlocks it).");
            Finish();
            return;
        }

        _target = vp;
    }

    private void Commit(ViewportEntity next)
    {
        if (Context.TryCommit("Viewport scale", tx => tx.Replace(next)))
        {
            Context.Info($"Viewport scale {ViewportCommands.Describe(next, Context.State.Units)}.");
            Finish();
        }
    }
}

/// <summary>VPLOCK: locks or unlocks the display (scale and view) of the picked viewports.</summary>
public sealed class VpLockCommand : CadCommand
{
    private static readonly PromptOption On = new("ON", "On");
    private static readonly PromptOption Off = new("OFF", "Off");
    private bool? _lock;

    public override string Name => "VPLOCK";

    public override Prompt Prompt => _lock is null
        ? new Prompt("Lock viewport display", PromptInput.Enter, [On, Off])
        : new Prompt($"Pick a viewport to {(_lock.Value ? "lock" : "unlock")}, Enter when done", PromptInput.Point | PromptInput.Pick | PromptInput.Enter, []);

    public override void Start()
    {
        if (!ViewportCommands.RequirePaper(Context, Name))
        {
            Finish();
        }
    }

    public override void OnOption(string keyword)
    {
        if (_lock is null && (keyword == On.Keyword || keyword == Off.Keyword))
        {
            _lock = keyword == On.Keyword;
            if (ViewportCommands.Preselected(Context) is { } vp)
            {
                Apply(vp);
                Finish();
            }

            return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        if (_lock is null)
        {
            base.OnPoint(point);
            return;
        }

        if (ViewportCommands.Pick(Context, point) is { } vp)
        {
            Apply(vp);
        }
    }

    private void Apply(ViewportEntity vp)
    {
        if (vp.IsLocked == _lock)
        {
            Context.Info(vp.IsLocked ? "That viewport is already locked." : "That viewport is already unlocked.");
            return;
        }

        if (Context.TryCommit(_lock == true ? "Lock viewport" : "Unlock viewport", tx => tx.Replace(vp with { IsLocked = _lock!.Value })))
        {
            Context.Info(_lock == true ? "Viewport display locked." : "Viewport display unlocked.");
        }
    }
}

/// <summary>
/// VPPAN: pans the model inside a viewport by a base point and a second point picked on the paper; the frame does
/// not move and the scale is kept.
/// </summary>
public sealed class VpPanCommand : CadCommand
{
    private ViewportEntity? _target;
    private Point2? _base;

    public override string Name => "VPPAN";

    public override Prompt Prompt => _target is null
        ? new Prompt("Select a viewport", PromptInput.Point | PromptInput.Pick, [])
        : _base is null
            ? new Prompt("Base point (on the paper)", PromptInput.Point, [])
            : new Prompt("Second point", PromptInput.Point, [], _base);

    public override void Start()
    {
        if (!ViewportCommands.RequirePaper(Context, Name))
        {
            Finish();
            return;
        }

        if (ViewportCommands.Preselected(Context) is { } vp)
        {
            Take(vp);
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_target is not { } vp)
        {
            if (ViewportCommands.Pick(Context, point) is { } picked)
            {
                Take(picked);
            }

            return;
        }

        if (_base is not { } b)
        {
            _base = point;
            Context.LastPoint = point;
            return;
        }

        var shift = (point - b) * (1 / vp.Scale);
        var next = vp with { ViewCenter = vp.ViewCenter - shift };
        if (Context.TryCommit("Pan viewport", tx => tx.Replace(next)))
        {
            var f = Commands.Input.LengthFormatter.For(Context.State, Context.State.Units);
            Context.Info($"Viewport now centred on {f.FormatPoint(next.ViewCenter)} (model).");
            Finish();
        }
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_target is { } vp && _base is { } b)
        {
            preview.Guides.Add((b, cursor));
            var moved = vp with { Center = vp.Center + (cursor - b) };
            var c = moved.Bounds.Corners().ToArray();
            for (var i = 0; i < 4; i++)
            {
                preview.Guides.Add((c[i], c[(i + 1) % 4]));
            }
        }
    }

    private void Take(ViewportEntity vp)
    {
        if (vp.IsLocked)
        {
            Context.Error("The viewport display is locked (VPLOCK Off unlocks it).");
            Finish();
            return;
        }

        _target = vp;
    }
}
