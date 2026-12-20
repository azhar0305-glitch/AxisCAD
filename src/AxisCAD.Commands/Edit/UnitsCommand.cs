using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// UNITS: choose drawing units. When the drawing has geometry and both units are physical, asks whether to
/// Rescale (keep physical size) or Reinterpret (keep numbers); see <see cref="UnitChange"/>.
/// </summary>
public sealed class UnitsCommand : CadCommand
{
    private static readonly (PromptOption Option, LengthUnit Unit)[] Choices =
    [
        (new("MM", "mm"), LengthUnit.Millimeter),
        (new("CM", "cm"), LengthUnit.Centimeter),
        (new("M", "m"), LengthUnit.Meter),
        (new("IN", "in"), LengthUnit.Inch),
        (new("FT", "ft"), LengthUnit.Foot),
        (new("UL", "Unitless"), LengthUnit.Unitless),
    ];

    private static readonly PromptOption Rescale = new("R", "Rescale");
    private static readonly PromptOption Reinterpret = new("I", "Reinterpret");
    private LengthUnit? _target;

    public override string Name => "-UNITS";

    public override Prompt Prompt => _target is null
        ? new Prompt($"Drawing units (current {UnitConversion.Abbreviation(Context.Units)})", PromptInput.Enter, Choices.Select(c => c.Option).ToList())
        : UnitChange.CanRescale(Context.Units, _target.Value)
            ? new Prompt("Keep physical size or keep the numbers", PromptInput.Enter, [Rescale, Reinterpret])
            : new Prompt("Unitless has no physical size; numbers are kept", PromptInput.Enter, [Reinterpret]);

    public override void OnOption(string keyword)
    {
        if (_target is null)
        {
            var choice = Choices.First(c => c.Option.Keyword == keyword).Unit;
            if (choice == Context.Units)
            {
                Context.Info($"Units are already {UnitConversion.Abbreviation(choice)}.");
                Finish();
                return;
            }

            _target = choice;
            if (Context.State.Entities.IsEmpty)
            {
                Apply(rescale: false);
            }

            return;
        }

        if (keyword == Rescale.Keyword)
        {
            Apply(rescale: true);
        }
        else if (keyword == Reinterpret.Keyword)
        {
            Apply(rescale: false);
        }
    }

    private void Apply(bool rescale)
    {
        try
        {
            UnitChange.Apply(Context.Document, _target!.Value, rescale);
            Context.Info($"Units set to {UnitConversion.Abbreviation(_target.Value)}{(Context.State.Entities.IsEmpty ? "" : rescale ? " (geometry rescaled)" : " (numbers kept)")}.");
            Finish();
        }
        catch (TransactionException ex)
        {
            Context.Error(ex.Message);
        }
        catch (NotSupportedException ex)
        {
            Context.Error(ex.Message);
        }
    }
}
