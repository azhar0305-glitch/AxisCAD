using System.Globalization;
using AxisCAD.Commands.Input;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>OSNAP: toggle running object snap modes; Enter finishes. Does not change the drawing.</summary>
public sealed class OsnapCommand : CadCommand
{
    private static readonly (PromptOption Option, ObjectSnapModes Mode)[] Choices =
    [
        (new("END", "Endpoint"), ObjectSnapModes.Endpoint),
        (new("MID", "Midpoint"), ObjectSnapModes.Midpoint),
        (new("CEN", "Centre"), ObjectSnapModes.Center),
        (new("QUA", "Quadrant"), ObjectSnapModes.Quadrant),
        (new("INT", "Intersection"), ObjectSnapModes.Intersection),
        (new("PER", "Perpendicular"), ObjectSnapModes.Perpendicular),
        (new("NEA", "Nearest"), ObjectSnapModes.Nearest),
        (new("NOD", "Node"), ObjectSnapModes.Node),
        (new("TAN", "Tangent"), ObjectSnapModes.Tangent),
        (new("INS", "Insertion"), ObjectSnapModes.Insertion),
        (new("GCE", "Geometric centre"), ObjectSnapModes.GeometricCenter),
        (new("APP", "Apparent intersection"), ObjectSnapModes.ApparentIntersection),
        (new("EXT", "Extension"), ObjectSnapModes.Extension),
        (new("PAR", "Parallel"), ObjectSnapModes.Parallel),
        (new("ALL", "All"), ObjectSnapModes.All),
        (new("NONE", "None"), ObjectSnapModes.None),
    ];

    public override string Name => "-OSNAP";

    public override Prompt Prompt => new($"Snap modes on: {Describe(Context.Drafting.Modes)}. Toggle a mode, Enter to finish",
        PromptInput.Enter, Choices.Select(c => c.Option).ToList());

    public override void OnOption(string keyword)
    {
        var (_, mode) = Choices.First(c => c.Option.Keyword == keyword);
        var d = Context.Drafting;
        d.Modes = mode switch
        {
            ObjectSnapModes.All => ObjectSnapModes.All,
            ObjectSnapModes.None => ObjectSnapModes.None,
            _ => d.Modes ^ mode,
        };
        if (d.Modes != ObjectSnapModes.None)
        {
            d.ObjectSnap = true;
        }

        Context.Info($"Object snap modes: {Describe(d.Modes)}.");
    }

    public static string Describe(ObjectSnapModes modes) => modes == ObjectSnapModes.None
        ? "none"
        : string.Join(", ", Choices.Where(c => c.Mode is not (ObjectSnapModes.All or ObjectSnapModes.None) && (modes & c.Mode) != 0).Select(c => c.Option.Label));
}

/// <summary>POLAR: set the polar tracking increment (degrees) and turn polar tracking on.</summary>
public sealed class PolarCommand : CadCommand
{
    public override string Name => "POLAR";

    public override Prompt Prompt => new(
        $"Polar increment angle in degrees <{Context.Drafting.PolarIncrementDegrees.ToString("G", CultureInfo.InvariantCulture)}>",
        PromptInput.Scalar | PromptInput.Enter, [], null, ScalarKind.Number);

    public override void OnScalar(double value)
    {
        if (!(value > 0 && value <= 180))
        {
            Context.Error("The increment must be greater than 0 and at most 180 degrees.");
            return;
        }

        Context.Drafting.PolarIncrementDegrees = value;
        OnEnter();
    }

    public override void OnEnter()
    {
        Context.Drafting.Polar = true;
        Context.Info($"Polar tracking on, every {Context.Drafting.PolarIncrementDegrees.ToString("G", CultureInfo.InvariantCulture)}°.");
        Finish();
    }
}

/// <summary>
/// ISODRAFT: turn isometric drafting on in the left, top or right plane, or turn it off (D-048). Enter keeps the
/// current plane and turns it on. Does not change the drawing.
/// </summary>
public sealed class IsoDraftCommand : CadCommand
{
    private static readonly PromptOption Left = new("L", "Left");
    private static readonly PromptOption Top = new("T", "Top");
    private static readonly PromptOption Right = new("R", "Right");
    private static readonly PromptOption Off = new("O", "Off");

    public override string Name => "ISODRAFT";

    public override Prompt Prompt => new(
        $"Isometric plane <{Isometric.Describe(Context.Drafting.IsoPlane)}>", PromptInput.Enter, [Left, Top, Right, Off]);

    public override void OnOption(string keyword)
    {
        var d = Context.Drafting;
        if (keyword == Off.Keyword)
        {
            d.Isometric = false;
            Context.Info("Isometric drafting off.");
            Finish();
            return;
        }

        d.IsoPlane = keyword == Left.Keyword ? IsoPlane.Left : keyword == Top.Keyword ? IsoPlane.Top : IsoPlane.Right;
        OnEnter();
    }

    public override void OnEnter()
    {
        Context.Drafting.Isometric = true;
        Context.Info($"Isometric drafting on, {Isometric.Describe(Context.Drafting.IsoPlane).ToLowerInvariant()} plane. F5 changes the plane.");
        Finish();
    }
}

/// <summary>
/// ANNOSCALE: set the drawing's annotation scale (D-048), e.g. 1:50 or 1/4"=1'-0". Annotative text, dimensions and
/// leaders in model space are resized to it in one undoable step. Enter keeps the current scale.
/// </summary>
public sealed class AnnotationScaleCommand : CadCommand
{
    public override string Name => "ANNOSCALE";

    public override Prompt Prompt => new(
        $"Annotation scale <{AnnotationScaling.Describe(Context.State.AnnotationScale)}> ({AnnotationScaling.CountAnnotative(Context.State)} annotative object(s))",
        PromptInput.Text | PromptInput.Enter, []);

    public override void OnText(string text)
    {
        if (!AnnotationScaling.TryParse(text, Context.State.Units, out var scale, out var error))
        {
            Context.Error(error!);
            return;
        }

        var result = AnnotationScaling.SetScale(Context.Document, scale);
        if (!result.Success)
        {
            Context.Error(result.Message);
            return;
        }

        Context.Info(result.Message);
        Finish();
    }

    public override void OnEnter()
    {
        Context.Info($"Annotation scale stays {AnnotationScaling.Describe(Context.State.AnnotationScale)}.");
        Finish();
    }
}
