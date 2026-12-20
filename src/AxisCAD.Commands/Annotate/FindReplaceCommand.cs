using System.Text.RegularExpressions;
using AxisCAD.Model;

namespace AxisCAD.Commands.Annotate;

/// <summary>
/// The words FIND looks through (D-047): text and multiline text, leader notes, dimension text overrides, block
/// attribute values and table cells. Plain text matching (no wildcards), optionally case-sensitive and whole-word.
/// </summary>
public sealed class TextSearch
{
    private readonly Regex _regex;

    public TextSearch(string query, bool matchCase, bool wholeWords)
    {
        ArgumentException.ThrowIfNullOrEmpty(query);
        Query = query;
        var pattern = Regex.Escape(query);
        if (wholeWords)
        {
            pattern = $@"(?<!\w){pattern}(?!\w)";
        }

        var options = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        _regex = new Regex(pattern, options, TimeSpan.FromSeconds(1));
    }

    public string Query { get; }

    /// <summary>Occurrences in <paramref name="entity"/> (0 when it has no searchable words).</summary>
    public int Count(Entity entity) => Fields(entity).Sum(f => _regex.Count(f));

    /// <summary>
    /// <paramref name="entity"/> with every occurrence replaced, or null when nothing matched. The result is not
    /// validated: the caller checks it (a text cannot become empty).
    /// </summary>
    public Entity? Replace(Entity entity, string replacement)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(replacement);
        if (Count(entity) == 0)
        {
            return null;
        }

        string R(string s) => _regex.Replace(s, _ => replacement);
        return entity switch
        {
            TextEntity t => t with { Content = R(t.Content) },
            LeaderEntity l => l with { Content = R(l.Content) },
            DimensionEntity { Override: { } o } d => d with { Override = R(o) },
            InsertEntity i => i with
            {
                Attributes = i.Block.Attributes.Aggregate(i.Attributes, (values, a) =>
                {
                    var now = i.ValueOf(a);
                    var next = R(now);
                    return next == now ? values : values.With(a.Tag, next);
                }),
            },
            TableEntity tb => tb.MapCells(R),
            _ => null,
        };
    }

    private static IEnumerable<string> Fields(Entity e) => e switch
    {
        TextEntity t => [t.Content],
        LeaderEntity l => [l.Content],
        DimensionEntity { Override: { } o } => [o],
        InsertEntity i => i.Block.Attributes.Select(i.ValueOf),
        TableEntity tb => tb.Cells,
        _ => [],
    };
}

/// <summary>
/// FIND (D-047): find words in the drawing's text and replace them. Looks in the selected objects, or in the whole
/// active space when nothing is selected. After the words to find (Match case and Whole words toggle), type the
/// replacement, Remove to delete the words, or press Enter to select the objects that contain them. Every replacement
/// is one undo step; objects on locked layers are left alone.
/// </summary>
public sealed class FindReplaceCommand : CadCommand
{
    private static readonly PromptOption MatchCaseOption = new("MC", "Match case");
    private static readonly PromptOption WholeWordsOption = new("W", "Whole words");
    private static readonly PromptOption RemoveOption = new("RM", "Remove");

    private List<Entity> _scope = [];
    private bool _inSelection;
    private bool _matchCase;
    private bool _wholeWords;
    private TextSearch? _search;
    private List<Entity> _matches = [];

    public override string Name => "FIND";

    public override Prompt Prompt => _search is null
        ? new Prompt($"Find text in {(_inSelection ? "the selected objects" : "the drawing")} (match case {OnOff(_matchCase)}, whole words {OnOff(_wholeWords)})",
            PromptInput.Text, [MatchCaseOption, WholeWordsOption])
        : new Prompt($"Replace \"{_search.Query}\" with, or Enter to select the {_matches.Count} object{(_matches.Count == 1 ? string.Empty : "s")} that contain it",
            PromptInput.Text | PromptInput.Enter, [RemoveOption]);

    public override void Start()
    {
        var state = Context.State;
        _inSelection = Context.Selection.Count > 0;
        _scope = _inSelection
            ? [.. Context.Selection.Items.Select(id => state.Entities.GetValueOrDefault(id)).OfType<Entity>()]
            : [.. state.OrderedEntities];
    }

    public override void OnOption(string keyword)
    {
        if (_search is null && keyword == MatchCaseOption.Keyword)
        {
            _matchCase = !_matchCase;
            return;
        }

        if (_search is null && keyword == WholeWordsOption.Keyword)
        {
            _wholeWords = !_wholeWords;
            return;
        }

        if (_search is not null && keyword == RemoveOption.Keyword)
        {
            ReplaceAll(string.Empty);
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnText(string text)
    {
        if (_search is not null)
        {
            ReplaceAll(text);
            return;
        }

        _search = new TextSearch(text, _matchCase, _wholeWords);
        try
        {
            _matches = [.. _scope.Where(e => _search.Count(e) > 0)];
        }
        catch (RegexMatchTimeoutException)
        {
            Context.Error("The search took too long and was stopped.");
            Finish();
            return;
        }

        if (_matches.Count == 0)
        {
            Context.Info($"\"{text}\" was not found.");
            Finish();
            return;
        }

        var total = _matches.Sum(_search.Count);
        Context.Info($"Found {total} occurrence{(total == 1 ? string.Empty : "s")} in {_matches.Count} object{(_matches.Count == 1 ? string.Empty : "s")}.");
    }

    public override void OnEnter()
    {
        if (_search is null)
        {
            Finish();
            return;
        }

        var state = Context.State;
        var selectable = _matches.Where(e => SelectionSet.IsSelectable(state, e)).Select(e => e.Id).ToList();
        Context.Selection.Clear();
        Context.Selection.Add(selectable);
        Context.Info(selectable.Count == _matches.Count
            ? $"{selectable.Count} object{(selectable.Count == 1 ? string.Empty : "s")} selected."
            : $"{selectable.Count} object{(selectable.Count == 1 ? string.Empty : "s")} selected; {_matches.Count - selectable.Count} on locked or frozen layers not selected.");
        Finish();
    }

    private void ReplaceAll(string replacement)
    {
        var search = _search!;
        var changed = new List<Entity>();
        var locked = 0;
        var invalid = 0;
        var occurrences = 0;
        foreach (var e in _matches)
        {
            if (!Context.IsEditable(e))
            {
                locked++;
                continue;
            }

            var edited = search.Replace(e, replacement);
            if (edited is null)
            {
                continue;
            }

            if ((edited is TextEntity { Content: var c } && c.Trim().Length == 0) || edited.Validate(Context.Tolerance) is not null)
            {
                invalid++;
                continue;
            }

            occurrences += search.Count(e);
            changed.Add(edited);
        }

        var notes = new List<string>();
        if (locked > 0)
        {
            notes.Add($"{locked} on locked layers left alone");
        }

        if (invalid > 0)
        {
            notes.Add($"{invalid} left alone because the result would be empty or invalid");
        }

        var suffix = notes.Count == 0 ? "." : $" ({string.Join("; ", notes)}).";
        if (changed.Count == 0)
        {
            Context.Info("Nothing replaced" + suffix);
            Finish();
            return;
        }

        if (Context.TryCommit($"Replace \"{search.Query}\"", tx =>
            {
                foreach (var e in changed)
                {
                    tx.Replace(e);
                }
            }))
        {
            Context.Info($"Replaced {occurrences} occurrence{(occurrences == 1 ? string.Empty : "s")} in {changed.Count} object{(changed.Count == 1 ? string.Empty : "s")}{suffix}");
            TextPlacement.WarnMissing(Context, [replacement]);
        }

        Finish();
    }

    private static string OnOff(bool value) => value ? "on" : "off";
}
