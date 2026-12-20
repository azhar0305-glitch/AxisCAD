using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>RECTANG: two opposite corners → closed counter-clockwise polyline; zero area is rejected.</summary>
public sealed class RectangleCommand : CadCommand
{
    private Point2? _first;

    public override string Name => "RECTANG";

    public override Prompt Prompt => _first is { } f
        ? new Prompt("Specify other corner point", PromptInput.Point, [], f)
        : new Prompt("Specify first corner point", PromptInput.Point, []);

    public override void OnPoint(Point2 point)
    {
        if (_first is not { } f)
        {
            _first = point;
            return;
        }

        var tol = Context.Tolerance.Linear;
        if (Math.Abs(point.X - f.X) <= tol || Math.Abs(point.Y - f.Y) <= tol)
        {
            Context.Error("The rectangle has zero width or height; specify a different corner.");
            return;
        }

        var entity = Build(EntityId.New(), f, point);
        if (Context.TryCommit("Rectangle", tx => tx.Add(entity)))
        {
            Finish();
        }
    }

    public override void OnEnter()
    {
        Context.Info("Nothing created.");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_first is { } f && Math.Abs(cursor.X - f.X) > 0 && Math.Abs(cursor.Y - f.Y) > 0)
        {
            preview.Entities.Add(Build(default, f, cursor));
        }
    }

    public override string? DescribeCursor(Point2 cursor) => _first is { } f
        ? $"Width {Context.Formatter.Format(Math.Abs(cursor.X - f.X))}   Height {Context.Formatter.Format(Math.Abs(cursor.Y - f.Y))}"
        : null;

    private PolylineEntity Build(EntityId id, Point2 a, Point2 b)
    {
        var box = Bounds2.FromPoints(a, b);
        var vertices = box.Corners().Select(p => new PolylineVertex(p)).ToImmutableArray();
        return new PolylineEntity(id, Context.State.CurrentLayerId, vertices, isClosed: true);
    }
}
