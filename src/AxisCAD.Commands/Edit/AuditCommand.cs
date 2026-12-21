using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// AUDIT (D-065): checks the open drawing with the same checks as opening a file, and offers the fixes RECOVER would
/// make, applied as one undo step. Also reports objects very far from the origin, which make Zoom Extents unhelpful.
/// </summary>
public sealed class AuditCommand : CadCommand
{
    /// <summary>Objects with a coordinate beyond this many drawing units from the origin are reported as far away.</summary>
    public const double FarAway = 1e8;

    /// <summary>At most this many fixes are listed in the command history; the rest are counted.</summary>
    public const int MaxListed = 20;

    private RepairReport? _report;

    public override string Name => "AUDIT";

    public override Prompt Prompt => new("Fix the errors found?", PromptInput.Enter, [new PromptOption("Y", "Yes"), new PromptOption("N", "No")]);

    public override void Start()
    {
        var state = Context.State;
        var report = DrawingRepair.Repair(state, Context.Tolerance);
        var far = state.Entities.Values.Count(e => IsFarAway(e.Bounds));
        if (far > 0)
        {
            Context.Info($"{far} object{(far == 1 ? " is" : "s are")} more than {FarAway:0.#E+0} units from the origin; Zoom Extents includes {(far == 1 ? "it" : "them")}.");
        }

        if (!report.Changed)
        {
            Context.Info($"Checked {Plural(state.Entities.Count, "object")}, {Plural(state.Layers.Count, "layer")} and {Plural(state.Blocks.Count, "block")}: no errors found.");
            Finish();
            return;
        }

        foreach (var fix in report.Fixes.Take(MaxListed))
        {
            Context.Info(fix);
        }

        if (report.Fixes.Count > MaxListed)
        {
            Context.Info($"… and {report.Fixes.Count - MaxListed} more.");
        }

        if (report.State is null)
        {
            Context.Error($"The drawing has errors that cannot be fixed here: {report.Unfixable}");
            Finish();
            return;
        }

        _report = report;
    }

    private static string Plural(int n, string word) => $"{n:N0} {word}{(n == 1 ? "" : "s")}";

    private static bool IsFarAway(Bounds2 b) =>
        !b.IsEmpty && Math.Max(Math.Max(Math.Abs(b.MinX), Math.Abs(b.MaxX)), Math.Max(Math.Abs(b.MinY), Math.Abs(b.MaxY))) > FarAway;

    public override void OnEnter() => OnOption("Y");

    public override void OnOption(string keyword)
    {
        if (keyword == "N")
        {
            Context.Info($"{_report!.Fixes.Count} error{(_report.Fixes.Count == 1 ? "" : "s")} found; nothing was changed.");
            Finish();
            return;
        }

        if (keyword != "Y")
        {
            base.OnOption(keyword);
            return;
        }

        var repaired = _report!.State!;
        if (Context.TryCommit("Audit fixes", tx => tx.Update(_ => repaired)))
        {
            Context.Info($"Fixed {_report.Fixes.Count} error{(_report.Fixes.Count == 1 ? "" : "s")}.");
        }

        Finish();
    }
}
