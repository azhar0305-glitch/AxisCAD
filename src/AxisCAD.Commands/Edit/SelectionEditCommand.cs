using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// Base for commands that act on a selection: uses the preselection when present, otherwise prompts
/// for canvas selection confirmed with Enter. The chosen entities are captured once; later steps work on them.
/// </summary>
public abstract class SelectionEditCommand : CadCommand
{
    /// <summary>Above this many objects the preview shows only an outline box, to keep the cursor responsive.</summary>
    public const int MaxPreviewEntities = 2000;

    private IReadOnlyList<Entity>? _sources;

    protected IReadOnlyList<Entity> Sources => _sources ?? [];

    protected bool HasSources => _sources is not null;

    public sealed override Prompt Prompt => _sources is null
        ? new Prompt("Select objects, Enter when done", PromptInput.Selection | PromptInput.Enter, [])
        : StepPrompt;

    /// <summary>The prompt after the selection has been taken.</summary>
    protected abstract Prompt StepPrompt { get; }

    public override void Start()
    {
        if (Context.Selection.Count > 0)
        {
            TakeSelection();
        }
    }

    public sealed override void OnEnter()
    {
        if (_sources is null)
        {
            if (!TakeSelection())
            {
                Context.Info("Nothing selected.");
                Finish();
            }

            return;
        }

        OnStepEnter();
    }

    /// <summary>Enter after selection. Default: finish without changes.</summary>
    protected virtual void OnStepEnter()
    {
        Context.Info("Nothing changed.");
        Finish();
    }

    public sealed override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_sources is not null)
        {
            BuildStepPreview(cursor, preview);
        }
    }

    protected virtual void BuildStepPreview(Point2 cursor, PreviewScene preview)
    {
    }

    /// <summary>Adds the sources transformed by <paramref name="transform"/> to the preview (or their outline when many).</summary>
    protected void AddTransformedPreview(PreviewScene preview, Transform2 transform)
    {
        if (Sources.Count > MaxPreviewEntities)
        {
            var box = Bounds2.Empty;
            foreach (var e in Sources)
            {
                box = box.Union(e.Bounds);
            }

            var c = box.Corners().Select(transform.Apply).ToArray();
            for (var i = 0; i < c.Length; i++)
            {
                preview.Guides.Add((c[i], c[(i + 1) % c.Length]));
            }

            return;
        }

        foreach (var e in Sources)
        {
            try
            {
                preview.Entities.Add(e.Transform(transform));
            }
            catch (NotSupportedException)
            {
                // Shown as unchanged; the commit reports the reason.
            }
        }
    }

    /// <summary>Replaces (or, with <paramref name="copy"/>, duplicates) every source under one transaction per call.</summary>
    protected bool CommitTransform(string verb, Transform2 transform, bool copy) =>
        CommitTransforms(verb, [transform], copy);

    /// <summary>Applies several transforms in one transaction: each produces copies (or, without copy, exactly one replacement).</summary>
    protected bool CommitTransforms(string verb, IReadOnlyList<Transform2> transforms, bool copy)
    {
        if (!copy && transforms.Count != 1)
        {
            throw new ArgumentException("Exactly one transform is needed when replacing.", nameof(transforms));
        }

        var n = Sources.Count;
        var description = n == 1 ? verb : $"{verb} {n} objects";
        var created = new List<EntityId>();
        var ok = Context.TryCommit(description, tx =>
        {
            foreach (var t in transforms)
            {
                if (!copy)
                {
                    foreach (var e in Sources)
                    {
                        tx.Replace(e.Transform(t));
                    }

                    continue;
                }

                // Copies that duplicate an object together with its sources (a hatch and its boundary,
                // a dimension and its line) refer to the copied sources.
                var map = Sources.ToDictionary(e => e.Id, _ => EntityId.New());
                foreach (var e in Sources)
                {
                    var clone = (e.Transform(t) with { Id = map[e.Id] }).RemapReferences(map);
                    tx.Add(clone);
                    created.Add(clone.Id);
                }
            }
        });
        if (ok)
        {
            Context.Selection.Clear();
            var total = copy ? created.Count : n;
            Context.Info($"{total} object{(total == 1 ? string.Empty : "s")} {PastTense(verb)}.");
        }

        return ok;
    }

    private static string PastTense(string verb) => verb switch
    {
        "Copy" => "copied",
        "Align" => "aligned",
        "Mirror" => "mirrored",
        "Array" => "created",
        _ => verb.ToLowerInvariant() + "d",
    };

    private bool TakeSelection()
    {
        var state = Context.State;
        var list = Context.Selection.Items
            .Select(id => state.Entities.TryGetValue(id, out var e) ? e : null)
            .Where(e => e is not null && SelectionSet.IsSelectable(state, e))
            .Cast<Entity>()
            .ToList();
        if (list.Count == 0)
        {
            return false;
        }

        _sources = list;
        Context.Info(list.Count == 1 ? "1 object selected." : $"{list.Count} objects selected.");
        OnSelected();
        return true;
    }

    /// <summary>Called once the selection is captured.</summary>
    protected virtual void OnSelected()
    {
    }
}
