using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// A table of text cells (D-047). <see cref="Position"/> is the top-left corner; columns run along the
/// <see cref="Rotation"/> direction and rows downward from it. <see cref="Cells"/> is row-major. A row is as tall as
/// its stored height or as its tallest cell needs, whichever is more; cell text wraps at the column width.
/// Cells are not merged. The style record is embedded by reference (D-023).
/// </summary>
public sealed record TableEntity(EntityId Id, LayerId LayerId, Point2 Position, ImmutableArray<double> ColumnWidths,
    ImmutableArray<double> RowHeights, ImmutableArray<string> Cells, double TextHeight, TextStyle Style) : Entity(Id, LayerId)
{
    public const int MaxRows = 1000;
    public const int MaxColumns = 100;
    public const int MaxCellLength = 2048;

    /// <summary>Space between a cell's border and its text, as a multiple of the text height.</summary>
    public const double MarginFactor = 0.6;

    private static readonly ConditionalWeakTable<TableEntity, Geometry> Cache = new();

    public double Rotation { get; init; }

    /// <summary>Horizontal placement of the text in every cell (vertically it is centred).</summary>
    public TextHAlign CellAlign { get; init; } = TextHAlign.Center;

    public int RowCount => RowHeights.Length;

    public int ColumnCount => ColumnWidths.Length;

    public double Margin => TextHeight * MarginFactor;

    public override string TypeName => "Table";

    public Vector2 Direction => new(Math.Cos(Rotation), Math.Sin(Rotation));

    /// <summary>Row height for one line of text with margins.</summary>
    public static double SingleLineRowHeight(double textHeight) => textHeight * (1 + (2 * MarginFactor));

    /// <summary>An empty table with every row one line high.</summary>
    public static TableEntity Create(EntityId id, LayerId layer, Point2 topLeft, int rows, int columns, double columnWidth, double textHeight, TextStyle style) =>
        new(id, layer, topLeft, [.. Enumerable.Repeat(columnWidth, columns)], [.. Enumerable.Repeat(SingleLineRowHeight(textHeight), rows)],
            [.. Enumerable.Repeat(string.Empty, rows * columns)], textHeight, style);

    public string Cell(int row, int column) => Cells[(row * ColumnCount) + column];

    public TableEntity WithCell(int row, int column, string content) => this with { Cells = Cells.SetItem((row * ColumnCount) + column, content) };

    /// <summary>The table with <paramref name="map"/> applied to every cell's content.</summary>
    public TableEntity MapCells(Func<string, string> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return this with { Cells = [.. Cells.Select(map)] };
    }

    /// <summary>The table with rows and columns added at the end (empty) or removed from the end.</summary>
    public TableEntity Resize(int rows, int columns)
    {
        var cells = new string[rows * columns];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                cells[(r * columns) + c] = r < RowCount && c < ColumnCount ? Cell(r, c) : string.Empty;
            }
        }

        var lastWidth = ColumnWidths.IsEmpty ? TextHeight * 12 : ColumnWidths[^1];
        var lastHeight = RowHeights.IsEmpty ? SingleLineRowHeight(TextHeight) : RowHeights[^1];
        return this with
        {
            ColumnWidths = [.. Enumerable.Range(0, columns).Select(c => c < ColumnCount ? ColumnWidths[c] : lastWidth)],
            RowHeights = [.. Enumerable.Range(0, rows).Select(r => r < RowCount ? RowHeights[r] : lastHeight)],
            Cells = [.. cells],
        };
    }

    /// <summary>Drawn row heights (stored height or what the tallest cell needs).</summary>
    public IReadOnlyList<double> ActualRowHeights => Get().Rows;

    public double Width => ColumnWidths.Sum();

    public double Height => Get().Rows.Sum();

    /// <summary>The cell containing <paramref name="world"/>, or null outside the table.</summary>
    public (int Row, int Column)? CellAt(Point2 world)
    {
        var local = ToLocal(world);
        if (local.X < 0 || local.Y > 0)
        {
            return null;
        }

        int? column = null;
        var x = 0.0;
        for (var c = 0; c < ColumnCount; c++)
        {
            x += ColumnWidths[c];
            if (local.X <= x)
            {
                column = c;
                break;
            }
        }

        var y = 0.0;
        var rows = Get().Rows;
        for (var r = 0; r < rows.Count && column is { } col; r++)
        {
            y -= rows[r];
            if (local.Y >= y)
            {
                return (r, col);
            }
        }

        return null;
    }

    /// <summary>The text drawn in each non-empty cell (ids are the table's; not part of the drawing).</summary>
    public IReadOnlyList<TextEntity> CellTexts => Get().Texts;

    public Point2 ToWorld(Point2 local)
    {
        var d = Direction;
        return Position + (d * local.X) + (d.Perpendicular * local.Y);
    }

    public Point2 ToLocal(Point2 world)
    {
        var d = Direction;
        var v = world - Position;
        return new Point2(v.Dot(d), v.Dot(d.Perpendicular));
    }

    /// <summary>The four outer corners, counterclockwise from the top left.</summary>
    public Point2[] Corners => [Position, ToWorld(new Point2(0, -Height)), ToWorld(new Point2(Width, -Height)), ToWorld(new Point2(Width, 0))];

    public override Bounds2 Bounds => Corners.Aggregate(Bounds2.Empty, (b, p) => b.Include(p));

    public override string? Validate(Tolerance tolerance)
    {
        if (CheckFinite(Position, "Table position") is { } e)
        {
            return e;
        }

        if (RowHeights.IsDefaultOrEmpty || ColumnWidths.IsDefaultOrEmpty || RowCount > MaxRows || ColumnCount > MaxColumns)
        {
            return $"A table needs 1-{MaxRows} rows and 1-{MaxColumns} columns.";
        }

        if (Cells.IsDefault || Cells.Length != RowCount * ColumnCount)
        {
            return "The table's cells do not match its rows and columns.";
        }

        if (ColumnWidths.Concat(RowHeights).Any(v => !double.IsFinite(v) || v <= tolerance.Linear))
        {
            return "Table rows and columns must be larger than zero.";
        }

        if (!double.IsFinite(TextHeight) || TextHeight <= tolerance.Linear || !double.IsFinite(Rotation))
        {
            return "The table's text height must be greater than zero.";
        }

        if (ColumnWidths.Any(w => w <= 2 * Margin))
        {
            return "A column is narrower than the space its text needs around it; make it wider or the text smaller.";
        }

        if (!Enum.IsDefined(CellAlign))
        {
            return "Unknown cell alignment.";
        }

        foreach (var cell in Cells)
        {
            if (CheckCell(cell) is { } error)
            {
                return error;
            }
        }

        return Style.Validate();
    }

    public static string? CheckCell(string content) =>
        content is null ? "A cell is missing."
        : content.Length > MaxCellLength ? $"A cell holds at most {MaxCellLength:N0} characters."
        : content.Any(c => c != '\n' && char.IsControl(c)) || content.EndsWith('\n') ? "A cell contains control characters."
        : null;

    public override string? ValidateReferences(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var table = state.FindTextStyle(Style.Id);
        return table is null ? "A table uses a text style that does not exist."
            : !table.Equals(Style) ? $"A table does not match text style '{table.Name}'."
            : null;
    }

    public override double DistanceTo(Point2 p)
    {
        var local = ToLocal(p);
        var box = new Bounds2(0, -Height, Width, 0);
        return box.Contains(local) ? 0 : local.DistanceTo(box.ClosestPoint(local));
    }

    public override bool Crosses(Bounds2 window, Tolerance tolerance)
    {
        var c = Corners;
        for (var i = 0; i < 4; i++)
        {
            if (Intersections.SegmentIntersectsBounds(c[i], c[(i + 1) % 4], window))
            {
                return true;
            }
        }

        return DistanceTo(window.Center) == 0;
    }

    /// <summary>
    /// Similarity transforms only. Like text, a mirrored table stays readable: it covers the mirrored area with its
    /// rows still running downward and its columns left to right.
    /// </summary>
    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out var s))
        {
            throw new NotSupportedException("A table can only be moved, rotated, mirrored or scaled uniformly.");
        }

        var d = transform.Apply(Direction);
        if (transform.IsMirroring && (d.X < -1e-12 || (Math.Abs(d.X) <= 1e-12 && d.Y < 0)))
        {
            d = -d;
        }

        d = Vector2.FromPolar(1, d.Angle);
        var image = Corners.Select(transform.Apply).ToArray();
        var topLeft = image.OrderBy(p => Math.Round((p - Point2.Origin).Dot(d) - (p - Point2.Origin).Dot(d.Perpendicular), 9)).First();
        return this with
        {
            Position = topLeft,
            Rotation = d.Angle,
            ColumnWidths = [.. ColumnWidths.Select(w => w * s)],
            RowHeights = [.. RowHeights.Select(h => h * s)],
            TextHeight = TextHeight * s,
        };
    }

    /// <summary>The grid: outer border and the lines between rows and columns.</summary>
    public override IEnumerable<Curve2> Curves() => Get().Lines;

    public override IEnumerable<DisplayPart> Display()
    {
        foreach (var line in Get().Lines)
        {
            yield return new CurvePart(line, Color, LayerId);
        }

        foreach (var text in Get().Texts)
        {
            foreach (var part in text.Display())
            {
                yield return part;
            }
        }
    }

    public bool Equals(TableEntity? other) =>
        other is not null && (ReferenceEquals(this, other)
            || (base.Equals(other) && Position == other.Position
                && ColumnWidths.SequenceEqual(other.ColumnWidths) && RowHeights.SequenceEqual(other.RowHeights)
                && Cells.SequenceEqual(other.Cells) && TextHeight == other.TextHeight && Style.Equals(other.Style)
                && Rotation == other.Rotation && CellAlign == other.CellAlign));

    public override int GetHashCode() => HashCode.Combine(Id, Position, RowCount, ColumnCount, TextHeight, Rotation);

    private Geometry Get() => Cache.GetValue(this, static t => new Geometry(t));

    /// <summary>Row heights, grid lines and cell texts, computed once per instance.</summary>
    private sealed class Geometry
    {
        public Geometry(TableEntity t)
        {
            var margin = t.Margin;
            var texts = new List<TextEntity>();
            var rows = new double[t.RowCount];
            var pending = new List<(int Row, double X, TextEntity Text)>();
            for (var r = 0; r < t.RowCount; r++)
            {
                var needed = 0.0;
                var x = 0.0;
                for (var c = 0; c < t.ColumnCount; c++)
                {
                    var columnWidth = t.ColumnWidths[c];
                    var content = t.Cell(r, c);
                    if (content.Trim().Length > 0)
                    {
                        var text = new TextEntity(t.Id, t.LayerId, Point2.Origin, content, t.TextHeight, t.Rotation, t.Style)
                        {
                            WrapWidth = Math.Max(columnWidth - (2 * margin), t.TextHeight),
                            HAlign = t.CellAlign,
                            VAlign = TextVAlign.Middle,
                            Color = t.Color,
                        };
                        var lineCount = text.Layout.Lines.Count;
                        var tall = t.TextHeight * (1 + ((lineCount - 1) * StrokeFont.LineSpacing / StrokeFont.CapHeight));
                        needed = Math.Max(needed, tall + (2 * margin));
                        var anchor = t.CellAlign switch
                        {
                            TextHAlign.Left => x + margin,
                            TextHAlign.Right => x + columnWidth - margin,
                            _ => x + (columnWidth / 2),
                        };
                        pending.Add((r, anchor, text));
                    }

                    x += columnWidth;
                }

                rows[r] = Math.Max(t.RowHeights[r], needed);
            }

            var tops = new double[t.RowCount + 1];
            for (var r = 0; r < t.RowCount; r++)
            {
                tops[r + 1] = tops[r] - rows[r];
            }

            foreach (var (row, anchorX, text) in pending)
            {
                texts.Add(text with { Position = t.ToWorld(new Point2(anchorX, (tops[row] + tops[row + 1]) / 2)) });
            }

            var width = t.ColumnWidths.Sum();
            var bottom = tops[^1];
            var lines = new List<Curve2>();
            foreach (var y in tops)
            {
                lines.Add(Curve2.Segment(t.ToWorld(new Point2(0, y)), t.ToWorld(new Point2(width, y))));
            }

            var cx = 0.0;
            lines.Add(Curve2.Segment(t.ToWorld(new Point2(0, 0)), t.ToWorld(new Point2(0, bottom))));
            foreach (var w in t.ColumnWidths)
            {
                cx += w;
                lines.Add(Curve2.Segment(t.ToWorld(new Point2(cx, 0)), t.ToWorld(new Point2(cx, bottom))));
            }

            Rows = rows;
            Texts = texts;
            Lines = lines;
        }

        public IReadOnlyList<double> Rows { get; }

        public IReadOnlyList<TextEntity> Texts { get; }

        public IReadOnlyList<Curve2> Lines { get; }
    }
}
