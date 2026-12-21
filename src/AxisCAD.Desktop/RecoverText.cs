namespace AxisCAD.Desktop;

/// <summary>The wording of RECOVER's report heading and status line.</summary>
public static class RecoverText
{
    public static string Heading(string file, int problems, int objects) => problems == 0
        ? $"{file} has no errors: it opens normally."
        : $"{problems:N0} problem{(problems == 1 ? " was" : "s were")} found in {file}. {objects:N0} object{(objects == 1 ? " was" : "s were")} kept.";

    public static string Status(string file, int problems, int objects) =>
        $"Recovered {file}: {objects:N0} object{(objects == 1 ? "" : "s")}, {problems:N0} problem{(problems == 1 ? "" : "s")} repaired. Save As stores it.";
}
