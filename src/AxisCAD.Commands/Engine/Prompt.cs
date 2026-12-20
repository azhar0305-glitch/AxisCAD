using AxisCAD.Geometry;

namespace AxisCAD.Commands;

[Flags]
public enum PromptInput
{
    None = 0,

    /// <summary>A picked or typed point.</summary>
    Point = 1,

    /// <summary>A typed scalar (see <see cref="ScalarKind"/>).</summary>
    Scalar = 2,

    /// <summary>Enter finishes or accepts the default.</summary>
    Enter = 4,

    /// <summary>Canvas selection is active; Enter confirms it.</summary>
    Selection = 8,

    /// <summary>Free text such as a name, passed unparsed to <see cref="CadCommand.OnText"/> (after options).</summary>
    Text = 16,

    /// <summary>
    /// The point picks an object (with <see cref="Point"/>): the pointer is not snapped or constrained and
    /// the pickbox is shown. The command hit-tests with <see cref="CommandContext.PickRadius"/>.
    /// </summary>
    Pick = 32,

    /// <summary>
    /// With <see cref="Text"/>: multi-line text. The desktop opens a multi-line editor pre-filled with
    /// <see cref="Prompt.InitialText"/>; on the command line, <c>\P</c> starts a new line.
    /// </summary>
    Paragraph = 64,
}

public enum ScalarKind
{
    /// <summary>Length in drawing units; feet/inch notation in imperial drawings.</summary>
    Length,

    /// <summary>Plain positive or signed number (factors, counts).</summary>
    Number,

    /// <summary>Angle in degrees.</summary>
    Angle,
}

/// <summary>Keyword option shown in brackets. Matched case-insensitively by <see cref="Keyword"/> or full <see cref="Label"/>.</summary>
public sealed record PromptOption(string Keyword, string Label);

/// <summary>What the active command is asking for.</summary>
public sealed record Prompt(
    string Message,
    PromptInput Accepts,
    IReadOnlyList<PromptOption> Options,
    Point2? Anchor = null,
    ScalarKind Scalar = ScalarKind.Length,
    string? InitialText = null)
{
    public static Prompt Idle { get; } = new("Type a command", PromptInput.None, []);

    public string Display => Options.Count == 0
        ? Message + ":"
        : $"{Message} [{string.Join("/", Options.Select(o => o.Label))}]:";

    public bool Has(PromptInput input) => (Accepts & input) == input;

    public PromptOption? MatchOption(string text)
    {
        var t = text.Trim();
        return Options.FirstOrDefault(o => string.Equals(o.Keyword, t, StringComparison.OrdinalIgnoreCase)
                                        || string.Equals(o.Label, t, StringComparison.OrdinalIgnoreCase));
    }
}
