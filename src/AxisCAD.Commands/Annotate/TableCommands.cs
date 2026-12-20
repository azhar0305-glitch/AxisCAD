using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Annotate;

/// <summary>
/// Typing cell text into a table (D-047), shared by TABLE and TABLEDIT. Each typed cell is one undo step and moves on to
/// the next cell (along the row, then down); a click picks another cell; "." empties the cell; Enter finishes.
/// </summary>
internal sealed class CellFiller(Action finish, CommandContext context, EntityId tableId, int row, int column)
{
    public static readonly PromptOption ClearOption = new(".", "Clear cell");

    public int Row { get; private set; } = row;

    public int Column { get; private set; } = column;

    public TableEntity? Table => context.State.Entities.GetValueOrDefault(tableId) as TableEntity;

    public Prompt Prompt
    {
        get
        {
            var current = Table is { } t && Row < t.RowCount && Column < t.ColumnCount ? t.Cell(Row, Column) : string.Empty;
            var shown = current.Length == 0 ? "empty" : Shorten(current.Replace("\n", "\\P", StringComparison.Ordinal));
            return new Prompt($"Row {Row + 1}, column {Column + 1} <{shown}>: type its text (\\P new line), click another cell, or Enter to finish",
                PromptInput.Text | PromptInput.Point | PromptInput.Pick | PromptInput.Enter, [ClearOption]);
        }
    }

    public void Text(string text) => Set(TextPlacement.ParseContent(text));

    public void Clear() => Set(string.Empty);

    public void Point(Point2 point)
    {
        if (Table is not { } t)
        {
            finish();
            return;
        }

        if (t.CellAt(point) is not { } cell)
        {
            context.Error("That point is not in a cell of this table.");
            return;
        }

        (Row, Column) = cell;
    }

    private void Set(string content)
    {
        if (Table is not { } t)
        {
            context.Error("The table no longer exists.");
            finish();
            return;
        }

        if (TableEntity.CheckCell(content) is { } error)
        {
            context.Error(error);
            return;
        }

        if (t.Cell(Row, Column) != content && !context.TryCommit("Table cell", tx => tx.Replace(t.WithCell(Row, Column, content))))
        {
            return;
        }

        TextPlacement.WarnMissing(context, [content]);
        Column++;
        if (Column >= t.ColumnCount)
        {
            Column = 0;
            Row++;
        }

        if (Row >= t.RowCount)
        {
            context.Info("Last cell filled.");
            finish();
        }
    }

    private static string Shorten(string s) => s.Length <= 40 ? s : string.Concat(s.AsSpan(0, 37), "...");
}

/// <summary>
/// TABLE (D-047): number of columns, number of rows, then the top-left corner (Width sets the column width,
/// Height the text height). The empty table is one undo step; then each cell's text can be typed in turn.
/// </summary>
public sealed class TableCommand : CadCommand
{
    private static readonly PromptOption WidthOption = new("W", "Column width");
    private static readonly PromptOption HeightOption = new("H", "Text height");

    private Step _step = Step.Columns;
    private int _columns = 3;
    private int _rows = 4;
    private double? _width;
    private double? _textHeight;
    private CellFiller? _filler;

    private enum Step
    {
        Columns,
        Rows,
        Corner,
        Width,
        TextHeight,
        Cells,
    }

    public override string Name => "TABLE";

    private double TextHeight => _textHeight ?? TextPlacement.DefaultHeight(Context, Context.State.CurrentTextStyle);

    private double ColumnWidth => _width ?? (TextHeight * 12);

    public override Prompt Prompt => _step switch
    {
        Step.Columns => new Prompt($"Number of columns <{_columns}>", PromptInput.Scalar | PromptInput.Enter, [], Scalar: ScalarKind.Number),
        Step.Rows => new Prompt($"Number of rows <{_rows}>", PromptInput.Scalar | PromptInput.Enter, [], Scalar: ScalarKind.Number),
        Step.Width => new Prompt($"Column width <{Context.Formatter.Format(ColumnWidth)}>", PromptInput.Scalar | PromptInput.Enter, []),
        Step.TextHeight => new Prompt($"Text height <{Context.Formatter.Format(TextHeight)}>", PromptInput.Scalar | PromptInput.Enter, []),
        Step.Cells => _filler!.Prompt,
        _ => new Prompt($"Specify top-left corner ({_columns} × {_rows}, columns {Context.Formatter.Format(ColumnWidth)} wide, text {Context.Formatter.Format(TextHeight)})",
            PromptInput.Point, [WidthOption, HeightOption]),
    };

    public override void OnScalar(double value)
    {
        switch (_step)
        {
            case Step.Columns or Step.Rows:
                var max = _step == Step.Columns ? TableEntity.MaxColumns : TableEntity.MaxRows;
                if (value < 1 || value > max || Math.Abs(value - Math.Round(value)) > 1e-9)
                {
                    Context.Error($"Enter a whole number from 1 to {max}.");
                    return;
                }

                if (_step == Step.Columns)
                {
                    _columns = (int)Math.Round(value);
                    _step = Step.Rows;
                }
                else
                {
                    _rows = (int)Math.Round(value);
                    _step = Step.Corner;
                }

                return;
            case Step.Width or Step.TextHeight when !(value > Context.Tolerance.Linear) || !double.IsFinite(value):
                Context.Error("The value must be greater than zero.");
                return;
            case Step.Width:
                _width = value;
                _step = Step.Corner;
                return;
            case Step.TextHeight:
                _textHeight = value;
                Context.Drafting.TextHeight = value;
                _step = Step.Corner;
                return;
            default:
                base.OnScalar(value);
                return;
        }
    }

    public override void OnEnter()
    {
        switch (_step)
        {
            case Step.Columns:
                _step = Step.Rows;
                return;
            case Step.Rows or Step.Width or Step.TextHeight:
                _step = Step.Corner;
                return;
            default:
                Finish();
                return;
        }
    }

    public override void OnOption(string keyword)
    {
        if (_step == Step.Corner && keyword == WidthOption.Keyword)
        {
            _step = Step.Width;
        }
        else if (_step == Step.Corner && keyword == HeightOption.Keyword)
        {
            _step = Step.TextHeight;
        }
        else if (_step == Step.Cells && keyword == CellFiller.ClearOption.Keyword)
        {
            _filler!.Clear();
        }
        else
        {
            base.OnOption(keyword);
        }
    }

    public override void OnText(string text)
    {
        if (_step == Step.Cells)
        {
            _filler!.Text(text);
            return;
        }

        base.OnText(text);
    }

    public override void OnPoint(Point2 point)
    {
        if (_step == Step.Cells)
        {
            _filler!.Point(point);
            return;
        }

        if (_step != Step.Corner)
        {
            base.OnPoint(point);
            return;
        }

        var table = Make(point);
        if (table.Validate(Context.Tolerance) is { } error)
        {
            Context.Error(error);
            return;
        }

        if (Context.TryCommit($"Table {_columns} × {_rows}", tx => tx.Add(table)))
        {
            Context.Info($"Table with {_columns} column{(_columns == 1 ? string.Empty : "s")} and {_rows} row{(_rows == 1 ? string.Empty : "s")} placed.");
            _filler = new CellFiller(Finish, Context, table.Id, 0, 0);
            _step = Step.Cells;
        }
        else
        {
            Finish();
        }
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_step == Step.Corner)
        {
            preview.Entities.Add(Make(cursor));
        }
    }

    private TableEntity Make(Point2 topLeft)
    {
        var style = Context.State.CurrentTextStyle;
        return TableEntity.Create(EntityId.New(), Context.State.CurrentLayerId, topLeft, _rows, _columns, ColumnWidth, TextHeight, style);
    }
}

/// <summary>TABLEDIT (D-047): click a cell of a table, then type cell text in turn as with TABLE. Enter finishes.</summary>
public sealed class TableEditCommand : CadCommand
{
    private CellFiller? _filler;

    public override string Name => "TABLEDIT";

    public override Prompt Prompt => _filler?.Prompt ?? new Prompt("Click a cell of a table", PromptInput.Point | PromptInput.Pick, []);

    public override void OnPoint(Point2 point)
    {
        if (_filler is not null)
        {
            _filler.Point(point);
            return;
        }

        if (Context.PickEntity(point, e => e is TableEntity) is not TableEntity table || table.CellAt(point) is not { } cell)
        {
            Context.Error("No table cell there.");
            return;
        }

        if (!Context.IsEditable(table))
        {
            Context.Error("That table is on a locked layer.");
            return;
        }

        _filler = new CellFiller(Finish, Context, table.Id, cell.Row, cell.Column);
    }

    public override void OnText(string text)
    {
        if (_filler is null)
        {
            base.OnText(text);
            return;
        }

        _filler.Text(text);
    }

    public override void OnOption(string keyword)
    {
        if (_filler is not null && keyword == CellFiller.ClearOption.Keyword)
        {
            _filler.Clear();
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnEnter() => Finish();
}
