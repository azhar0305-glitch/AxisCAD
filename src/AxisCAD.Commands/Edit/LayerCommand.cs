using AxisCAD.Commands.Properties;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// LAYER (command-line form): repeatedly choose an operation, then name the layer. Each operation is applied
/// immediately as its own undoable transaction (like a dialog's Apply); Enter or Esc ends the command.
/// The layer panel offers the same operations through <see cref="LayerEdits"/>.
/// </summary>
public sealed class LayerCommand : CadCommand
{
    private static readonly PromptOption New = new("N", "New");
    private static readonly PromptOption Set = new("S", "Set");
    private static readonly PromptOption Rename = new("R", "Rename");
    private static readonly PromptOption On = new("ON", "On");
    private static readonly PromptOption Off = new("OFF", "Off");
    private static readonly PromptOption Freeze = new("F", "Freeze");
    private static readonly PromptOption Thaw = new("T", "Thaw");
    private static readonly PromptOption Lock = new("LO", "Lock");
    private static readonly PromptOption Unlock = new("UL", "Unlock");
    private static readonly PromptOption Color = new("C", "Color");
    private static readonly PromptOption Linetype = new("LT", "Linetype");
    private static readonly PromptOption Lineweight = new("LW", "Lineweight");
    private static readonly PromptOption Plot = new("P", "Plot");
    private static readonly PromptOption NoPlot = new("NP", "NoPlot");
    private static readonly PromptOption Delete = new("D", "Delete");
    private static readonly PromptOption[] All = [New, Set, Rename, On, Off, Freeze, Thaw, Lock, Unlock, Color, Linetype, Lineweight, Plot, NoPlot, Delete];

    private PromptOption? _operation;
    private Layer? _target;

    public override string Name => "LAYER";

    public override Prompt Prompt
    {
        get
        {
            if (_operation is null)
            {
                return new Prompt($"Current layer '{Context.State.CurrentLayer.Name}'. Enter an option", PromptInput.Enter, All);
            }

            if (_operation == New)
            {
                return new Prompt("Name for new layer", PromptInput.Text | PromptInput.Enter, []);
            }

            if (_target is not null)
            {
                if (_operation == Lineweight)
                {
                    return new Prompt($"Lineweight in mm, 0–{LayerEdits.MaxLineweightMm:0}, or Default <{LayerEdits.FormatLineweight(_target.LineWeightMm)}>", PromptInput.Text | PromptInput.Enter, []);
                }

                return _operation == Rename
                    ? new Prompt($"New name for '{_target.Name}'", PromptInput.Text | PromptInput.Enter, [])
                    : _operation == Linetype
                        ? new Prompt($"Linetype ({string.Join(", ", Linetypes.BuiltIn.Select(p => p.Name))})", PromptInput.Text | PromptInput.Enter, [])
                        : new Prompt("Colour (#RRGGBB, R,G,B or Foreground)", PromptInput.Text | PromptInput.Enter, []);
            }

            return new Prompt($"Layer name to {_operation.Label.ToLowerInvariant()}", PromptInput.Text | PromptInput.Enter, []);
        }
    }

    public override void OnOption(string keyword)
    {
        if (_operation is null && All.FirstOrDefault(o => o.Keyword == keyword) is { } option)
        {
            _operation = option;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnText(string text)
    {
        var doc = Context.Document;
        if (_operation == New)
        {
            Report(LayerEdits.Create(doc, text, out _));
            return;
        }

        if (_target is { } target)
        {
            if (_operation == Rename)
            {
                Report(LayerEdits.Rename(doc, target.Id, text));
            }
            else if (_operation == Linetype)
            {
                Report(LayerEdits.SetLinetype(doc, target.Id, text));
            }
            else if (_operation == Lineweight)
            {
                if (LayerEdits.TryParseLineweight(text, out var mm))
                {
                    Report(LayerEdits.SetLineweight(doc, target.Id, mm));
                }
                else
                {
                    Context.Error(LayerEdits.LineweightRule);
                }
            }
            else if (PropertyEditor.TryParseColor(text, out var color))
            {
                Report(LayerEdits.SetColor(doc, target.Id, color));
            }
            else
            {
                Context.Error("Colour must be #RRGGBB, R,G,B (each 0-255) or Foreground.");
            }

            return;
        }

        if (LayerEdits.FindByName(Context.State, text) is not { } layer)
        {
            Context.Error($"There is no layer named '{text}'.");
            return;
        }

        if (_operation == Rename || _operation == Color || _operation == Linetype || _operation == Lineweight)
        {
            _target = layer;
            return;
        }

        var id = layer.Id;
        Report(_operation!.Keyword switch
        {
            "S" => LayerEdits.SetCurrent(doc, id),
            "ON" => LayerEdits.SetVisible(doc, id, true),
            "OFF" => LayerEdits.SetVisible(doc, id, false),
            "F" => LayerEdits.SetFrozen(doc, id, true),
            "T" => LayerEdits.SetFrozen(doc, id, false),
            "LO" => LayerEdits.SetLocked(doc, id, true),
            "UL" => LayerEdits.SetLocked(doc, id, false),
            "P" => LayerEdits.SetPlottable(doc, id, true),
            "NP" => LayerEdits.SetPlottable(doc, id, false),
            _ => LayerEdits.Delete(doc, id),
        });
    }

    public override void OnEnter()
    {
        if (_operation is null)
        {
            Finish();
            return;
        }

        // Enter at a name prompt goes back to the option list.
        Reset();
    }

    private void Report(EditResult result)
    {
        if (result.Success)
        {
            Context.Info(result.Message);
            Context.Selection.Reconcile(Context.State);
            Reset();
        }
        else
        {
            Context.Error(result.Message);
        }
    }

    private void Reset()
    {
        _operation = null;
        _target = null;
    }
}
