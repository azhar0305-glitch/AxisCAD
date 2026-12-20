using System.Globalization;
using AxisCAD.Commands.Annotate;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Blocks;

/// <summary>
/// BLOCK (BLK-01): name → base point → objects. The objects become a block definition and are replaced by one
/// reference at the base point, in one transaction. Giving an existing name offers to redefine it: every reference,
/// including nested ones, then shows the new contents. Typical block edit: EXPLODE one reference, change it, BLOCK
/// with the same name and Redefine.
/// </summary>
public sealed class BlockCommand : CadCommand
{
    private static readonly PromptOption YesOption = new("Y", "Yes");
    private static readonly PromptOption NoOption = new("N", "No");

    private string? _name;
    private BlockDefinition? _existing;
    private bool _confirmed;
    private Point2? _base;

    public override string Name => "BLOCK";

    public override Prompt Prompt =>
        _name is null ? new Prompt("Block name", PromptInput.Text, [])
        : _existing is not null && !_confirmed ? new Prompt($"Block '{_existing.Name}' already exists. Redefine it", PromptInput.Enter, [YesOption, NoOption])
        : _base is null ? new Prompt("Specify base point", PromptInput.Point, [])
        : new Prompt("Select objects for the block, Enter when done", PromptInput.Selection | PromptInput.Enter, [], _base);

    public override void OnText(string text)
    {
        if (_name is not null)
        {
            base.OnText(text);
            return;
        }

        var name = text.Trim();
        if (BlockDefinition.ValidateName(name) is { } error)
        {
            Context.Error(error);
            return;
        }

        _name = name;
        _existing = BlockEdits.FindByName(Context.State, name);
    }

    public override void OnOption(string keyword)
    {
        if (_existing is not null && !_confirmed && _name is not null)
        {
            if (keyword == YesOption.Keyword)
            {
                _confirmed = true;
                return;
            }

            if (keyword == NoOption.Keyword)
            {
                Context.Info("Block not changed.");
                Finish();
                return;
            }
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        if (_name is not null && (_existing is null || _confirmed) && _base is null)
        {
            _base = point;
            return;
        }

        base.OnPoint(point);
    }

    public override void OnEnter()
    {
        if (_name is null || (_existing is not null && !_confirmed) || _base is null)
        {
            Context.Info("Block not changed.");
            Finish();
            return;
        }

        Commit(_name, _base.Value);
        Finish();
    }

    private void Commit(string name, Point2 basePoint)
    {
        var state = Context.State;
        var sources = Context.Selection.Items
            .Select(id => state.Entities.GetValueOrDefault(id))
            .OfType<Entity>()
            .Where(e => SelectionSet.IsSelectable(state, e))
            .OrderBy(e => state.DrawOrder.IndexOf(e.Id))
            .ToList();
        if (sources.Count == 0)
        {
            Context.Info("Nothing selected. Block not changed.");
            return;
        }

        var id = _existing?.Id ?? BlockId.New();
        if (_existing is not null && sources.OfType<InsertEntity>().Any(i => i.Block.Uses(id)))
        {
            Context.Error($"A block cannot contain itself: the selection includes a reference to '{_existing.Name}'.");
            return;
        }

        BlockDefinition definition;
        try
        {
            definition = BlockEdits.FromEntities(id, name, basePoint, sources);
        }
        catch (NotSupportedException ex)
        {
            Context.Error(ex.Message);
            return;
        }

        if (definition.Validate(Context.Tolerance) is { } error)
        {
            Context.Error(error);
            return;
        }

        var uses = _existing is null ? 0 : BlockEdits.CountUses(state, id);
        if (Context.TryCommit(_existing is null ? $"Block {name}" : $"Redefine block {name}", tx =>
            {
                tx.Update(s => BlockEdits.Define(s, definition));
                foreach (var e in sources)
                {
                    tx.Remove(e.Id);
                }

                tx.Add(new InsertEntity(EntityId.New(), tx.Working.CurrentLayerId, tx.Working.FindBlock(id)!, basePoint));
            }))
        {
            Context.Selection.Clear();
            var count = $"{sources.Count} object{(sources.Count == 1 ? string.Empty : "s")}";
            Context.Info(_existing is null
                ? $"Block '{name}' defined with {count}; they were replaced by a reference."
                : $"Block '{name}' redefined with {count}; {uses} existing reference{(uses == 1 ? string.Empty : "s")} updated.");
        }
    }
}

/// <summary>
/// INSERT (BLK-01): block name → insertion point, with Scale and Rotation options. "?" lists the blocks. A block with
/// attributes then asks for each value (Enter takes the default) before the reference is added (BLK-01 P2, D-047).
/// </summary>
public sealed class InsertCommand : CadCommand
{
    private static readonly PromptOption ScaleOption = new("S", "Scale");
    private static readonly PromptOption RotationOption = new("R", "Rotation");

    private readonly bool _library;
    private IncomingBlock? _incoming;
    private BlockDefinition? _block;
    private double _scale = 1;
    private double _rotation;
    private Step _step = Step.Name;
    private Point2 _at;
    private AttributeValues _values = AttributeValues.Empty;
    private int _attribute;

    private enum Step
    {
        Name,
        Point,
        Scale,
        Rotation,
        Attribute,
    }

    /// <summary>Places a block already defined in the drawing.</summary>
    public InsertCommand()
    {
    }

    /// <summary>Places a block from outside the drawing (a drawing file or a symbol); its definition is added in the same undo step.</summary>
    public InsertCommand(IncomingBlock incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        _incoming = incoming;
        _step = Step.Point;
    }

    private InsertCommand(bool library) => _library = library;

    /// <summary>SYMBOL: asks for a built-in symbol by name, then places it like INSERT.</summary>
    public static InsertCommand FromLibrary() => new(library: true);

    public override string Name => _library ? "SYMBOL" : "INSERT";

    public override Prompt Prompt => _step switch
    {
        Step.Name when _library => new Prompt("Symbol name (? to list)", PromptInput.Text | PromptInput.Enter, []),
        Step.Name => new Prompt(Context.Drafting.LastBlockName is { } last ? $"Block name (? to list) <{last}>" : "Block name (? to list)",
            PromptInput.Text | PromptInput.Enter, []),
        Step.Point => new Prompt($"Specify insertion point (scale {Number(_scale)}, rotation {Number(Angles.RadiansToDegrees(_rotation))}°)",
            PromptInput.Point, [ScaleOption, RotationOption]),
        Step.Scale => new Prompt($"Scale factor <{Number(_scale)}>", PromptInput.Scalar | PromptInput.Enter, [], Scalar: ScalarKind.Number),
        Step.Attribute when CurrentAttribute is { } a => new Prompt($"{a.Question} <{a.DefaultValue}>", PromptInput.Text | PromptInput.Enter, []),
        _ => new Prompt($"Rotation angle <{Number(Angles.RadiansToDegrees(_rotation))}>", PromptInput.Scalar | PromptInput.Enter, [], Scalar: ScalarKind.Angle),
    };

    public override void Start()
    {
        if (_incoming is not null)
        {
            Prepare(_incoming);
        }
        else if (!_library && Context.State.Blocks.IsEmpty)
        {
            Context.Error("This drawing has no blocks. Create one with BLOCK.");
            Finish();
        }
    }

    private AttributeDefinitionEntity? CurrentAttribute =>
        _block is { } b && _attribute < b.Attributes.Count ? b.Attributes[_attribute] : null;

    public override void OnText(string text)
    {
        if (_step == Step.Attribute && CurrentAttribute is { } a)
        {
            if (AttributeDefinitionEntity.ValidateValue(text) is { } error)
            {
                Context.Error(error);
                return;
            }

            _values = _values.With(a.Tag, text.Trim());
            NextAttribute();
            return;
        }

        if (_step != Step.Name)
        {
            base.OnText(text);
            return;
        }

        var name = text.Trim();
        if (_library)
        {
            ChooseSymbol(name);
            return;
        }

        if (name == "?")
        {
            var names = Context.State.Blocks.Select(b => b.Name).Order(StringComparer.OrdinalIgnoreCase);
            Context.Info("Blocks: " + string.Join(", ", names));
            return;
        }

        Choose(name);
    }

    public override void OnEnter()
    {
        switch (_step)
        {
            case Step.Name when !_library && Context.Drafting.LastBlockName is { } last:
                Choose(last);
                return;
            case Step.Scale or Step.Rotation:
                _step = Step.Point;
                return;
            case Step.Attribute when CurrentAttribute is { } a:
                _values = _values.With(a.Tag, a.DefaultValue);
                NextAttribute();
                return;
            default:
                Finish();
                return;
        }
    }

    public override void OnOption(string keyword)
    {
        if (_step == Step.Point && keyword == ScaleOption.Keyword)
        {
            _step = Step.Scale;
            return;
        }

        if (_step == Step.Point && keyword == RotationOption.Keyword)
        {
            _step = Step.Rotation;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnScalar(double value)
    {
        switch (_step)
        {
            case Step.Scale:
                if (!(value > 0) || !double.IsFinite(value))
                {
                    Context.Error("The scale must be greater than zero (use MIRROR to mirror a reference).");
                    return;
                }

                _scale = value;
                _step = Step.Point;
                return;
            case Step.Rotation:
                _rotation = Angles.Normalize(value);
                _step = Step.Point;
                return;
            default:
                base.OnScalar(value);
                return;
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_step != Step.Point || _block is null)
        {
            base.OnPoint(point);
            return;
        }

        _at = point;
        if (_block.Attributes.Count > 0)
        {
            _step = Step.Attribute;
            _attribute = 0;
            _values = AttributeValues.Empty;
            return;
        }

        Place(point);
    }

    private void NextAttribute()
    {
        _attribute++;
        if (CurrentAttribute is null)
        {
            TextPlacement.WarnMissing(Context, _values.Select(kv => kv.Value));
            Place(_at);
        }
    }

    private void Place(Point2 point)
    {
        if (_incoming is not null)
        {
            InsertIncoming(_incoming, point);
            return;
        }

        var block = Context.State.FindBlock(_block!.Id);
        if (block is null)
        {
            Context.Error("The block no longer exists.");
            Finish();
            return;
        }

        var insert = Make(block, point);
        if (Context.TryCommit($"Insert {block.Name}", tx => tx.Add(insert)))
        {
            Context.Info($"Block '{block.Name}' inserted.");
        }

        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_step == Step.Point && _block is not null)
        {
            preview.Entities.Add(Make(_block, cursor));
        }
        else if (_step == Step.Attribute && _block is not null)
        {
            preview.Entities.Add(Make(_block, _at));
        }
    }

    private InsertEntity Make(BlockDefinition block, Point2 at) =>
        new(EntityId.New(), Context.State.CurrentLayerId, block, at) { Scale = _scale, Rotation = _rotation, Attributes = _values };

    /// <summary>Checks that <paramref name="incoming"/> can be merged and keeps the merged definition for the preview.</summary>
    private void Prepare(IncomingBlock incoming)
    {
        try
        {
            _block = incoming.Merge(Context.State).Definition;
            _incoming = incoming;
            _step = Step.Point;
        }
        catch (TransactionException ex)
        {
            Context.Error(ex.Message);
            Finish();
        }
    }

    /// <summary>Adds the definition (and any layers, styles and nested blocks it needs) and the reference as one undo step.</summary>
    private void InsertIncoming(IncomingBlock incoming, Point2 point)
    {
        string? note = null;
        var committed = Context.TryCommit($"Insert {incoming.Name}", tx =>
        {
            var previous = BlockEdits.FindByName(tx.Working, incoming.Name);
            var (state, definition) = incoming.Merge(tx.Working);
            if (!ReferenceEquals(state, tx.Working))
            {
                tx.Update(_ => state);
            }

            if (!incoming.KeepAsBlock)
            {
                // Separate objects: the definition is only a carrier for the placement transform.
                var placed = Make(definition, point).Explode();
                foreach (var e in placed)
                {
                    tx.Add(e);
                }

                tx.Update(BlockEdits.Relink);
                note = $"{placed.Count} object{(placed.Count == 1 ? string.Empty : "s")} placed from '{incoming.Name}'.";
                return;
            }

            if (previous is not null && incoming.RedefineExisting)
            {
                var uses = BlockEdits.CountUses(tx.Working, definition.Id);
                note = uses == 0 ? null : $"Block '{definition.Name}' was redefined: {uses} existing reference{(uses == 1 ? " shows" : "s show")} the new version.";
            }

            tx.Add(Make(tx.Working.FindBlock(definition.Id)!, point));
        });

        if (committed && incoming.KeepAsBlock)
        {
            Context.Drafting.LastBlockName = incoming.Name;
            Context.Info(note ?? $"Block '{incoming.Name}' inserted.");
        }
        else if (committed)
        {
            Context.Info(note ?? $"Block '{incoming.Name}' inserted.");
        }

        Finish();
    }

    private void ChooseSymbol(string name)
    {
        if (name == "?")
        {
            Context.Info("Symbols: " + string.Join(", ", SymbolLibrary.All.Select(s => s.Name)));
            return;
        }

        if (SymbolLibrary.Find(name) is not { } symbol)
        {
            Context.Error($"There is no symbol named '{name}'. Type ? to list the symbols.");
            return;
        }

        Prepare(symbol.ToIncoming());
    }

    private void Choose(string name)
    {
        if (BlockEdits.FindByName(Context.State, name) is not { } block)
        {
            Context.Error($"There is no block named '{name}'. Type ? to list the blocks.");
            return;
        }

        _block = block;
        Context.Drafting.LastBlockName = block.Name;
        _step = Step.Point;
    }

    private static string Number(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}
