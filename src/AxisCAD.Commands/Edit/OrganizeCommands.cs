using AxisCAD.Commands.Properties;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// MATCHPROP: pick a source object, then select destination objects and press Enter. Every destination takes the
/// source's layer and colour; text also takes its style and height, dimensions their dimension style. One undo step.
/// </summary>
public sealed class MatchPropCommand : CadCommand
{
    private Entity? _source;

    public override string Name => "MATCHPROP";

    public override Prompt Prompt => _source is null
        ? new Prompt("Select source object", PromptInput.Point | PromptInput.Pick, [])
        : new Prompt("Select destination objects, Enter to apply", PromptInput.Selection | PromptInput.Enter, []);

    public override void Start() => Context.Selection.Clear(); // destinations are chosen after the source

    public override void OnPoint(Geometry.Point2 point)
    {
        if (_source is not null)
        {
            base.OnPoint(point);
            return;
        }

        if (Context.PickEntity(point) is not { } source)
        {
            Context.Error("No object there.");
            return;
        }

        _source = source;
        Context.Info($"Source: {source.TypeName.ToLowerInvariant()} on layer '{Context.State.FindLayer(source.LayerId)?.Name}'.");
    }

    public override void OnEnter()
    {
        if (_source is not { } source)
        {
            Finish();
            return;
        }

        var state = Context.State;
        var targets = Context.Selection.Items
            .Where(id => id != source.Id && state.Entities.TryGetValue(id, out var e) && SelectionSet.IsSelectable(state, e))
            .Select(id => state.Entities[id])
            .ToList();
        if (targets.Count == 0)
        {
            Context.Info("No destination objects selected; nothing changed.");
            Finish();
            return;
        }

        if (state.FindLayer(source.LayerId) is { IsFrozen: true })
        {
            Context.Error("The source object's layer is frozen; objects cannot be moved onto it.");
            return;
        }

        var changed = 0;
        if (Context.TryCommit(targets.Count == 1 ? "Match properties" : $"Match properties of {targets.Count} objects", tx =>
            {
                foreach (var t in targets)
                {
                    var next = Match(t, source);
                    if (!next.Equals(t))
                    {
                        tx.Replace(next);
                        changed++;
                    }
                }
            }))
        {
            Context.Selection.Clear();
            Context.Info($"{changed} of {targets.Count} object{(targets.Count == 1 ? string.Empty : "s")} changed.");
        }

        Finish();
    }

    /// <summary>The destination with the source's matchable properties.</summary>
    public static Entity Match(Entity destination, Entity source)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(source);
        var result = destination with { LayerId = source.LayerId, Color = source.Color, Transparency = source.Transparency };
        return (result, source) switch
        {
            (TextEntity t, TextEntity s) => t with { Style = s.Style, Height = s.Height },
            (AttributeDefinitionEntity t, AttributeDefinitionEntity s) => t with { Style = s.Style, Height = s.Height },
            (DimensionEntity d, DimensionEntity s) => d with { Style = s.Style },
            (LeaderEntity l, LeaderEntity s) => l with { Style = s.Style, TextStyle = s.TextStyle },
            _ => result,
        };
    }
}

/// <summary>DRAWORDER: moves the selected objects to the front (drawn on top) or the back. One undo step.</summary>
public sealed class DrawOrderCommand : SelectionEditCommand
{
    private static readonly PromptOption Front = new("F", "Front");
    private static readonly PromptOption Back = new("B", "Back");

    public override string Name => "DRAWORDER";

    protected override Prompt StepPrompt => new("Move to", PromptInput.Enter, [Front, Back]);

    public override void OnOption(string keyword)
    {
        if (!HasSources || (keyword != Front.Keyword && keyword != Back.Keyword))
        {
            base.OnOption(keyword);
            return;
        }

        var toFront = keyword == Front.Keyword;
        var ids = Sources.Select(e => e.Id).ToList();
        if (Context.TryCommit(toFront ? "Bring to front" : "Send to back", tx => tx.Reorder(ids, toFront)))
        {
            Context.Info($"{ids.Count} object{(ids.Count == 1 ? string.Empty : "s")} moved to the {(toFront ? "front" : "back")}.");
        }

        Finish();
    }
}

/// <summary>SELECTALL: selects every object of the current space on displayed, unlocked layers.</summary>
public sealed class SelectAllCommand : CadCommand
{
    public override string Name => "SELECTALL";

    public override Prompt Prompt => Prompt.Idle;

    public override void Start()
    {
        var state = Context.State;
        var ids = state.OrderedEntities.Where(e => SelectionSet.IsSelectable(state, e)).Select(e => e.Id).ToList();
        Context.Selection.Clear();
        Context.Selection.Add(ids);
        Context.Info(ids.Count == 1 ? "1 object selected." : $"{ids.Count} objects selected.");
        Finish();
    }
}

/// <summary>
/// QSELECT: selects the objects of the current space that match an object type, a layer and a colour (each may be
/// left as "any"). Only displayed, unlocked layers are searched. Replaces the selection; changes nothing in the drawing.
/// </summary>
public sealed class QuickSelectCommand : CadCommand
{
    private static readonly PromptOption Any = new("*", "Any");
    private int _step;
    private string? _type;
    private LayerId? _layer;

    public override string Name => "QSELECT";

    public override Prompt Prompt => _step switch
    {
        0 => new Prompt("Object type", PromptInput.Enter, [Any, .. TypeOptions()]),
        1 => new Prompt("Layer name, or Enter for any layer", PromptInput.Text | PromptInput.Enter, []),
        _ => new Prompt("Colour (ByLayer, Foreground, #RRGGBB or R,G,B), or Enter for any colour", PromptInput.Text | PromptInput.Enter, []),
    };

    private IEnumerable<PromptOption> TypeOptions() =>
        Context.State.OrderedEntities.Select(e => e.TypeName).Distinct().Order(StringComparer.Ordinal)
            .Select(n => new PromptOption(n.Replace(" ", string.Empty, StringComparison.Ordinal), n));

    public override void OnOption(string keyword)
    {
        if (_step != 0)
        {
            base.OnOption(keyword);
            return;
        }

        _type = keyword == Any.Keyword ? null : TypeOptions().First(o => o.Keyword == keyword).Label;
        _step = 1;
    }

    public override void OnText(string text)
    {
        if (_step == 1)
        {
            if (LayerEdits.FindByName(Context.State, text.Trim()) is not { } layer)
            {
                Context.Error($"There is no layer named '{text.Trim()}'.");
                return;
            }

            _layer = layer.Id;
            _step = 2;
            return;
        }

        if (!PropertyEditor.TryParseColor(text, out var color))
        {
            Context.Error("Colour must be ByLayer, ByBlock, Foreground, #RRGGBB or R,G,B.");
            return;
        }

        Apply(color);
    }

    public override void OnEnter()
    {
        if (_step < 2)
        {
            _step++; // Enter: any type / any layer
            return;
        }

        Apply(null);
    }

    private void Apply(CadColor? color)
    {
        var state = Context.State;
        var ids = state.OrderedEntities
            .Where(e => SelectionSet.IsSelectable(state, e)
                && (_type is null || e.TypeName == _type)
                && (_layer is null || e.LayerId == _layer)
                && (color is null || e.Color == color))
            .Select(e => e.Id)
            .ToList();
        Context.Selection.Clear();
        Context.Selection.Add(ids);
        Context.Info(ids.Count == 1 ? "1 object selected." : $"{ids.Count} objects selected.");
        Finish();
    }
}