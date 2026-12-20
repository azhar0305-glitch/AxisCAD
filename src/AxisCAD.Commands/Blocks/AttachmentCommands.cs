using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Blocks;

/// <summary>What the desktop provides for attached files (D-051, D-052): reading drawings and checking image files.</summary>
public interface IAttachmentHost
{
    /// <summary>Reads an attached drawing by its stored path (relative paths start at the drawing's folder).</summary>
    (DrawingState? State, string? Problem) ReadDrawing(string storedPath);

    /// <summary>Why an attached image cannot be shown (not found, unreadable), or null when it loads.</summary>
    string? ImageProblem(string storedPath);

    /// <summary>Forgets the image files read so far, so they are read again.</summary>
    void ReloadImages();
}

/// <summary>XREF (D-052): list, reload, bind or detach external references.</summary>
public sealed class XrefCommand : CadCommand
{
    private static readonly PromptOption ListOption = new("L", "List");
    private static readonly PromptOption ReloadOption = new("R", "Reload");
    private static readonly PromptOption BindOption = new("B", "Bind");
    private static readonly PromptOption DetachOption = new("D", "Detach");

    private string? _action;

    public override string Name => "XREF";

    public override Prompt Prompt => _action is null
        ? new Prompt(string.Create(CultureInfo.InvariantCulture, $"External references: {ExternalReferences.All(Context.State).Count} attached, Enter to list"),
            PromptInput.Enter, [ListOption, ReloadOption, BindOption, DetachOption])
        : new Prompt($"Name of the reference to {(_action == "B" ? "bind" : "detach")} (? to list)", PromptInput.Text, []);

    public override void Start()
    {
        if (ExternalReferences.All(Context.State).Count == 0)
        {
            Context.Info("This drawing has no external references. Attach a drawing with XATTACH.");
            Finish();
        }
    }

    public override void OnOption(string keyword)
    {
        switch (keyword)
        {
            case "L":
                List();
                Finish();
                return;
            case "R":
                Reload();
                Finish();
                return;
            case "B" or "D":
                _action = keyword;
                return;
        }

        base.OnOption(keyword);
    }

    public override void OnEnter()
    {
        List();
        Finish();
    }

    public override void OnText(string text)
    {
        if (text.Trim() == "?")
        {
            List();
            return;
        }

        var state = Context.State;
        if (_action == "B")
        {
            var bound = ExternalReferences.Bind(state, text, out var error);
            if (bound is null)
            {
                Context.Error(error!);
                return;
            }

            if (Context.TryCommit($"Bind {text.Trim()}", tx => tx.Update(_ => bound)))
            {
                Context.Info($"'{text.Trim()}' is now a block of this drawing and is saved with it.");
            }

            Finish();
            return;
        }

        var detached = ExternalReferences.Detach(state, text, out var removed, out var detachError);
        if (detached is null)
        {
            Context.Error(detachError!);
            return;
        }

        if (Context.TryCommit($"Detach {text.Trim()}", tx => tx.Update(_ => detached)))
        {
            Context.Selection.Clear();
            Context.Info(string.Create(CultureInfo.InvariantCulture, $"'{text.Trim()}' detached; {removed} reference{(removed == 1 ? string.Empty : "s")} removed."));
        }

        Finish();
    }

    private void List()
    {
        foreach (var block in ExternalReferences.All(Context.State))
        {
            Context.Info(ExternalReferences.Describe(block));
        }
    }

    private void Reload()
    {
        if (Context.View is not IAttachmentHost host)
        {
            Context.Error("Files cannot be read here.");
            return;
        }

        if (Context.TryCommit("Reload references", tx => tx.Update(s => ExternalReferences.Load(s, host.ReadDrawing))))
        {
            var all = ExternalReferences.All(Context.State);
            var failed = all.Count(b => b.ExternalProblem is not null);
            Context.Info(failed == 0
                ? string.Create(CultureInfo.InvariantCulture, $"{all.Count} external reference{(all.Count == 1 ? string.Empty : "s")} reloaded.")
                : string.Create(CultureInfo.InvariantCulture, $"{all.Count - failed} reloaded, {failed} could not be loaded (XREF List shows why)."));
        }
    }
}

/// <summary>IMAGE (D-051): list attached images, read their files again, detach one, or show or hide image frames.</summary>
public sealed class ImageCommand : CadCommand
{
    private static readonly PromptOption ListOption = new("L", "List");
    private static readonly PromptOption ReloadOption = new("R", "Reload");
    private static readonly PromptOption DetachOption = new("D", "Detach");
    private static readonly PromptOption FrameOption = new("F", "Frames");
    private static readonly PromptOption FramesOnOption = new("ON", "ON");
    private static readonly PromptOption OffOption = new("OFF", "OFF");

    private Step _step;

    private enum Step
    {
        Choose,
        Detach,
        Frames,
    }

    public override string Name => "IMAGE";

    private IReadOnlyList<ImageEntity> Images => [.. Context.State.Entities.Values.OfType<ImageEntity>()];

    public override Prompt Prompt => _step switch
    {
        Step.Detach => new Prompt("File name of the image to detach (? to list)", PromptInput.Text, []),
        Step.Frames => new Prompt("Image frames", PromptInput.Enter, [FramesOnOption, OffOption]),
        _ => new Prompt(string.Create(CultureInfo.InvariantCulture, $"Images: {Images.Count} attached, Enter to list"), PromptInput.Enter, [ListOption, ReloadOption, DetachOption, FrameOption]),
    };

    public override void Start()
    {
        if (Images.Count == 0)
        {
            Context.Info("This drawing has no images. Attach one with IMAGEATTACH.");
            Finish();
        }
    }

    public override void OnOption(string keyword)
    {
        switch (_step, keyword)
        {
            case (Step.Choose, "L"):
                List();
                Finish();
                return;
            case (Step.Choose, "R"):
                if (Context.View is IAttachmentHost host)
                {
                    host.ReloadImages();
                    var missing = Images.Select(i => i.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(p => host.ImageProblem(p) is not null);
                    Context.Info(missing == 0 ? "Image files read again." : string.Create(CultureInfo.InvariantCulture, $"Image files read again; {missing} could not be found or read."));
                }
                else
                {
                    Context.Error("Files cannot be read here.");
                }

                Finish();
                return;
            case (Step.Choose, "D"):
                _step = Step.Detach;
                return;
            case (Step.Choose, "F"):
                _step = Step.Frames;
                return;
            case (Step.Frames, "ON" or "OFF"):
                SetFrames(keyword == "ON");
                return;
        }

        base.OnOption(keyword);
    }

    public override void OnEnter()
    {
        if (_step == Step.Frames)
        {
            Finish();
            return;
        }

        List();
        Finish();
    }

    public override void OnText(string text)
    {
        if (text.Trim() == "?")
        {
            List();
            return;
        }

        var name = text.Trim();
        var matches = Images.Where(i => string.Equals(i.FileName, name, StringComparison.OrdinalIgnoreCase) || string.Equals(i.Path, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            Context.Error($"No image file named '{name}' is attached. Type ? to list them.");
            return;
        }

        if (matches.Any(m => !Context.IsEditable(m)))
        {
            Context.Error("Some of those images are on locked or hidden layers. Nothing changed.");
            Finish();
            return;
        }

        if (Context.TryCommit($"Detach {name}", tx =>
            {
                foreach (var m in matches)
                {
                    tx.Remove(m.Id);
                }
            }))
        {
            Context.Selection.Clear();
            Context.Info(string.Create(CultureInfo.InvariantCulture, $"'{name}' detached; {matches.Count} image{(matches.Count == 1 ? string.Empty : "s")} removed."));
        }

        Finish();
    }

    private void List()
    {
        var host = Context.View as IAttachmentHost;
        foreach (var group in Images.GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase))
        {
            var first = group.First();
            var problem = host?.ImageProblem(first.Path);
            Context.Info(string.Create(CultureInfo.InvariantCulture,
                $"{first.FileName} ({first.Path}) {first.PixelWidth}×{first.PixelHeight} px, {group.Count()} placed, {problem ?? "found"}"));
        }
    }

    private void SetFrames(bool show)
    {
        var all = Images.Where(i => i.ShowFrame != show && Context.IsEditable(i)).ToList();
        if (all.Count == 0)
        {
            Context.Info(show ? "Every image already shows its frame." : "No image shows a frame.");
            Finish();
            return;
        }

        if (Context.TryCommit(show ? "Show image frames" : "Hide image frames", tx =>
            {
                foreach (var i in all)
                {
                    tx.Replace(i with { ShowFrame = show });
                }
            }))
        {
            Context.Info(string.Create(CultureInfo.InvariantCulture, $"{all.Count} image frame{(all.Count == 1 ? string.Empty : "s")} {(show ? "shown" : "hidden")}."));
        }

        Finish();
    }
}

/// <summary>
/// IMAGEATTACH's placement (D-051), started by the desktop after a file is chosen: the lower-left corner, then the
/// width (typed, or a second point that also sets the rotation). Enter takes the image at 96 pixels per inch.
/// </summary>
public sealed class ImageAttachCommand(string storedPath, int pixelWidth, int pixelHeight) : CadCommand
{
    private Point2? _corner;

    public override string Name => "IMAGEATTACH";

    public override Prompt Prompt => _corner is not { } c
        ? new Prompt($"Lower-left corner of {Path.GetFileName(storedPath)}", PromptInput.Point, [])
        : new Prompt($"Width or second point <{Context.Formatter.Format(DefaultWidth)}>", PromptInput.Point | PromptInput.Scalar | PromptInput.Enter, [], c);

    /// <summary>The width at 96 pixels per inch in the drawing's units (one unit per pixel when the drawing has none).</summary>
    public double DefaultWidth => UnitConversion.MillimetersPerUnit(Context.Units) is { } mm ? pixelWidth * 25.4 / 96 / mm : pixelWidth;

    public override void OnPoint(Point2 point)
    {
        if (_corner is not { } c)
        {
            _corner = point;
            return;
        }

        var d = point - c;
        if (!(d.Length > Context.Tolerance.Linear))
        {
            Context.Error("The second point must differ from the corner.");
            return;
        }

        Place(d.Length, d.Angle);
    }

    public override void OnScalar(double value)
    {
        if (_corner is null || !(value > 0) || !double.IsFinite(value))
        {
            Context.Error("The width must be greater than zero.");
            return;
        }

        Place(value, 0);
    }

    public override void OnEnter()
    {
        if (_corner is null)
        {
            base.OnEnter();
            return;
        }

        Place(DefaultWidth, 0);
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_corner is { } c && (cursor - c).Length > Context.Tolerance.Linear)
        {
            preview.Entities.Add(Make((cursor - c).Length, (cursor - c).Angle));
        }
    }

    private ImageEntity Make(double width, double rotation) =>
        ImageEntity.Place(EntityId.New(), Context.State.CurrentLayerId, storedPath, _corner!.Value, width, rotation, pixelWidth, pixelHeight);

    private void Place(double width, double rotation)
    {
        var image = Make(width, rotation);
        if (image.Validate(Context.Tolerance) is { } error)
        {
            Context.Error(error);
            Finish();
            return;
        }

        if (Context.TryCommit($"Attach {image.FileName}", tx => tx.Add(image)))
        {
            Context.Info($"Image {image.FileName} attached, {Context.Formatter.Format(image.Width)} × {Context.Formatter.Format(image.Height)}.");
        }

        Finish();
    }
}
