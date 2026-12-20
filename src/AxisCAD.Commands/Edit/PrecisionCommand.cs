using System.Globalization;
using AxisCAD.Commands.Input;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// PRECISION: how lengths in the drawing's units are displayed (DOC-02, NFR-01). Metric and unitless drawings take a
/// number of decimal places (0–8); feet and inches take the smallest fraction of an inch (1, 2, 4 … 256 for 1/n).
/// Display only: stored geometry is never rounded. A drawing setting, saved with the file and undoable.
/// </summary>
public sealed class PrecisionCommand : CadCommand
{
    private static readonly PromptOption DefaultOption = new("D", "Default");

    public override string Name => "PRECISION";

    private bool Fractional => LengthFormatter.For(Context.State.Units).Style == LengthDisplayStyle.Architectural;

    public override Prompt Prompt
    {
        get
        {
            var current = LengthFormatter.For(Context.State, Context.State.Units).DescribePrecision();
            var text = Fractional
                ? string.Create(CultureInfo.InvariantCulture, $"Smallest fraction of an inch, 1/n: enter n (1, 2, 4 … {DisplayPrecision.MaxFractionDenominator}; current {current})")
                : string.Create(CultureInfo.InvariantCulture, $"Decimal places for lengths (0–{DisplayPrecision.MaxDecimalPlaces}; current {current})");
            return new Prompt(text, PromptInput.Scalar | PromptInput.Enter, [DefaultOption], Scalar: ScalarKind.Number);
        }
    }

    public override void OnScalar(double value)
    {
        if (value != Math.Floor(value) || !double.IsFinite(value) || value < 0 || value > int.MaxValue)
        {
            Context.Error(Fractional ? DisplayPrecision.FractionRule : DisplayPrecision.DecimalPlacesRule);
            return;
        }

        var n = (int)value;
        var precision = Context.State.Precision;
        if (Fractional)
        {
            if (!DisplayPrecision.IsValidFractionDenominator(n))
            {
                Context.Error(DisplayPrecision.FractionRule);
                return;
            }

            Apply(precision with { FractionDenominator = n });
        }
        else
        {
            if (!DisplayPrecision.IsValidDecimalPlaces(n))
            {
                Context.Error(DisplayPrecision.DecimalPlacesRule);
                return;
            }

            Apply(precision with { DecimalPlaces = n });
        }
    }

    public override void OnOption(string keyword)
    {
        if (keyword == DefaultOption.Keyword)
        {
            Apply(Fractional ? Context.State.Precision with { FractionDenominator = null } : Context.State.Precision with { DecimalPlaces = null });
        }
    }

    private void Apply(DisplayPrecision precision)
    {
        if (Context.TryCommit("Display precision", tx => tx.Update(s => s with { Precision = precision })))
        {
            Context.Info($"Lengths now show {LengthFormatter.For(Context.State, Context.State.Units).DescribePrecision()}.");
            Finish();
        }
    }
}
