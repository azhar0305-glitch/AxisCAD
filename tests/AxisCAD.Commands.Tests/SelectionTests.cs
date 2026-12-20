using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>C-04 / SEL-01: pick, window vs crossing, hidden/locked handling, reconciliation.</summary>
public class SelectionTests
{
    private static readonly Tolerance Tol = Tolerance.Default;

    private static (CadDocument Doc, LineEntity Line, CircleEntity Circle, PolylineEntity Box) Setup()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(30, 0), 5);
        var box = new PolylineEntity(EntityId.New(), LayerId.Zero,
            new[] { new Point2(50, -5), new Point2(60, -5), new Point2(60, 5), new Point2(50, 5) }.Select(p => new PolylineVertex(p)).ToImmutableArray(),
            true);
        using var tx = doc.BeginTransaction("Setup");
        tx.Add(line);
        tx.Add(circle);
        tx.Add(box);
        tx.Commit();
        return (doc, line, circle, box);
    }

    [Fact]
    public void Pick_uses_curve_distance_and_tolerance()
    {
        var (doc, line, circle, _) = Setup();
        Assert.Equal(line.Id, SelectionSet.HitTest(doc.State, new Point2(5, 0.4), 0.5)?.Id);
        Assert.Null(SelectionSet.HitTest(doc.State, new Point2(5, 0.6), 0.5));
        Assert.Equal(circle.Id, SelectionSet.HitTest(doc.State, new Point2(35.2, 0), 0.5)?.Id);
        Assert.Null(SelectionSet.HitTest(doc.State, new Point2(30, 0), 0.5)); // centre is not on the curve
    }

    [Fact]
    public void Window_selects_only_enclosed_and_crossing_selects_touched()
    {
        var (doc, line, circle, _) = Setup();
        var window = new Bounds2(-1, -6, 32, 6); // encloses line fully; circle only partially
        Assert.Equal([line.Id], SelectionSet.WindowSelect(doc.State, window, crossing: false, Tol));
        Assert.Equal([line.Id, circle.Id], SelectionSet.WindowSelect(doc.State, window, crossing: true, Tol));
    }

    [Fact]
    public void Crossing_inside_closed_polyline_without_touching_edges_selects_nothing()
    {
        var (doc, _, _, _) = Setup();
        Assert.Empty(SelectionSet.WindowSelect(doc.State, new Bounds2(52, -2, 58, 2), crossing: true, Tol));
    }

    [Fact]
    public void Hidden_and_locked_layers_are_not_selectable()
    {
        var (doc, line, circle, _) = Setup();
        var hidden = new Layer(LayerId.New(), "Hidden") { IsVisible = false };
        var locked = new Layer(LayerId.New(), "Locked") { IsLocked = true };
        using (var tx = doc.BeginTransaction("Layers"))
        {
            tx.Update(s => s with { Layers = s.Layers.Add(hidden).Add(locked) });
            tx.Replace(line with { LayerId = hidden.Id });
            tx.Replace(circle with { LayerId = locked.Id });
            tx.Commit();
        }

        Assert.Null(SelectionSet.HitTest(doc.State, new Point2(5, 0), 1));
        Assert.Null(SelectionSet.HitTest(doc.State, new Point2(35, 0), 1));
        Assert.Single(SelectionSet.WindowSelect(doc.State, new Bounds2(-100, -100, 100, 100), false, Tol));
    }

    [Fact]
    public void Reconcile_drops_removed_entities()
    {
        var (doc, line, circle, _) = Setup();
        var sel = new SelectionSet();
        sel.Add([line.Id, circle.Id]);
        using (var tx = doc.BeginTransaction("Erase"))
        {
            tx.Remove(line.Id);
            tx.Commit();
        }

        sel.Reconcile(doc.State);
        Assert.Equal([circle.Id], sel.Items);
    }

    [Fact]
    public void Selection_changes_raise_events_once()
    {
        var sel = new SelectionSet();
        var count = 0;
        sel.Changed += (_, _) => count++;
        var id = EntityId.New();
        sel.Add([id, id]);
        sel.Add([id]);
        sel.Remove([id]);
        sel.Clear();
        Assert.Equal(2, count);
    }
}
