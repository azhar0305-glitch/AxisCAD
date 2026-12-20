using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

public sealed class LayoutTests
{
    private static (CadDocument Doc, LayoutId Layout) WithLayout(string name = "Sheet 1")
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var id = LayoutId.New();
        using (var tx = doc.BeginTransaction("Layout"))
        {
            tx.Update(s => LayoutEdits.Create(s, id, name, PageSetup.Default));
            tx.Commit();
        }

        return (doc, id);
    }

    private static LineEntity Line(double y) => new(EntityId.New(), LayerId.Zero, new Point2(0, y), new Point2(100, y));

    private static void Add(CadDocument doc, Entity e)
    {
        using var tx = doc.BeginTransaction("Add");
        tx.Add(e);
        tx.Commit();
    }

    [Fact]
    public void Entities_go_to_the_active_space_and_queries_see_only_that_space()
    {
        var (doc, layout) = WithLayout();
        var model = Line(0);
        Add(doc, model);

        doc.SetActiveLayout(layout);
        var paper = Line(10);
        Add(doc, paper);

        var s = doc.State;
        Assert.Equal([model.Id], s.DrawOrder);
        Assert.Equal([paper.Id], s.FindLayout(layout)!.PaperOrder);
        Assert.Equal([paper.Id], s.OrderedEntities.Select(e => e.Id));
        Assert.Equal([model.Id], s.ModelEntities.Select(e => e.Id));
        Assert.Equal([paper.Id], SpatialIndex.For(s).Query(new Bounds2(-1, -1, 200, 200)).Select(e => e.Id));
        Assert.Equal([model.Id], SpatialIndex.ForModel(s).Query(new Bounds2(-1, -1, 200, 200)).Select(e => e.Id));
        Assert.Equal(new Bounds2(0, 10, 100, 10), s.Extents);
        Assert.Equal(new Bounds2(0, 0, 100, 0), s.ModelExtents);
        Assert.Equal(LengthUnit.Millimeter, s.ActiveUnits);
        Assert.Equal(layout, s.SpaceOf(paper.Id));
        Assert.Null(s.SpaceOf(model.Id));
    }

    [Fact]
    public void Switching_space_is_not_an_edit_and_undo_returns_to_the_edited_space()
    {
        var (doc, layout) = WithLayout();
        doc.MarkSaved();
        var undoCount = doc.UndoCount;
        var kinds = new List<DocumentChangeKind>();
        doc.Changed += (_, e) => kinds.Add(e.Kind);

        doc.SetActiveLayout(layout);
        Assert.False(doc.IsDirty);
        Assert.Equal(undoCount, doc.UndoCount);
        Assert.Equal([DocumentChangeKind.SpaceChanged], kinds);

        var paper = Line(5);
        Add(doc, paper);
        doc.SetActiveLayout(null);
        Assert.True(doc.Undo());
        Assert.Equal(layout, doc.State.ActiveLayoutId); // undo shows the space it changed
        Assert.Empty(doc.State.FindLayout(layout)!.PaperOrder);
        Assert.True(doc.Redo());
        Assert.Equal([paper.Id], doc.State.FindLayout(layout)!.PaperOrder);

        Assert.Throws<ArgumentException>(() => doc.SetActiveLayout(LayoutId.New()));
    }

    [Fact]
    public void Erase_removes_from_the_owning_space()
    {
        var (doc, layout) = WithLayout();
        var model = Line(0);
        Add(doc, model);
        doc.SetActiveLayout(layout);
        var paper = Line(1);
        Add(doc, paper);

        using (var tx = doc.BeginTransaction("Erase"))
        {
            tx.Remove(model.Id); // from model space while the layout is active
            tx.Remove(paper.Id);
            tx.Commit();
        }

        Assert.Empty(doc.State.DrawOrder);
        Assert.Empty(doc.State.FindLayout(layout)!.PaperOrder);
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Viewports_live_only_on_layouts_and_not_in_blocks()
    {
        var (doc, layout) = WithLayout();
        var vp = new ViewportEntity(EntityId.New(), LayerId.Zero, new Point2(100, 100), 80, 60, new Point2(0, 0), 0.02);
        Assert.Throws<TransactionException>(() => Add(doc, vp));
        doc.SetActiveLayout(layout);
        Add(doc, vp);
        Assert.Null(doc.State.Validate(doc.Tolerance));

        var block = new BlockDefinition(BlockId.New(), "Frame", Point2.Origin, [vp with { Id = EntityId.New() }]);
        Assert.Contains("viewport", block.Validate(Tolerance.Default), StringComparison.Ordinal);
    }

    [Fact]
    public void Layout_names_are_unique_and_model_is_reserved()
    {
        var (doc, layout) = WithLayout("Plan");
        void Run(Func<DrawingState, DrawingState> change)
        {
            using var tx = doc.BeginTransaction("Edit");
            tx.Update(change);
            tx.Commit();
        }

        Assert.Throws<TransactionException>(() => Run(s => LayoutEdits.Create(s, LayoutId.New(), "plan", PageSetup.Default)));
        Assert.Throws<TransactionException>(() => Run(s => LayoutEdits.Create(s, LayoutId.New(), "MODEL", PageSetup.Default)));
        Assert.Throws<TransactionException>(() => Run(s => LayoutEdits.Create(s, LayoutId.New(), " x", PageSetup.Default)));
        Assert.Equal("Layout1", LayoutEdits.NextName(doc.State));
        Run(s => LayoutEdits.Rename(s, layout, "Ground floor"));
        Assert.Equal("Ground floor", doc.State.Layouts.Single().Name);
        var bad = PageSetup.Default with { Margins = PaperMargins.Uniform(500) };
        Assert.Throws<TransactionException>(() => Run(s => LayoutEdits.SetPage(s, layout, bad)));
    }

    [Fact]
    public void Deleting_a_layout_deletes_its_content_only_and_leaves_model_space()
    {
        var (doc, layout) = WithLayout();
        var model = Line(0);
        Add(doc, model);
        doc.SetActiveLayout(layout);
        Add(doc, Line(1));
        Add(doc, new ViewportEntity(EntityId.New(), LayerId.Zero, new Point2(100, 100), 80, 60, Point2.Origin, 1));

        using (var tx = doc.BeginTransaction("Delete layout"))
        {
            tx.Update(s => LayoutEdits.Delete(s, layout));
            tx.Commit();
        }

        Assert.Empty(doc.State.Layouts);
        Assert.Null(doc.State.ActiveLayoutId);
        Assert.Equal([model.Id], doc.State.Entities.Keys);
        Assert.True(doc.Undo());
        Assert.Equal(3, doc.State.Entities.Count);
    }

    [Fact]
    public void Paper_dimensions_measure_millimetres()
    {
        var doc = new CadDocument(LengthUnit.Foot);
        var layout = LayoutId.New();
        using (var tx = doc.BeginTransaction("Layout"))
        {
            tx.Update(s => LayoutEdits.Create(s, layout, "Sheet", PageSetup.Default));
            tx.Commit();
        }

        doc.SetActiveLayout(layout);
        var style = doc.State.CurrentDimStyle;
        DimensionEntity Dim(LengthUnit u) => new(EntityId.New(), LayerId.Zero, DimensionKind.Aligned, new Point2(0, 0), new Point2(50, 0), default, new Point2(25, 10), style, u);
        Assert.Throws<TransactionException>(() => Add(doc, Dim(LengthUnit.Foot)));
        Add(doc, Dim(LengthUnit.Millimeter));
        Assert.Null(doc.State.Validate(doc.Tolerance));
    }

    [Fact]
    public void Viewport_geometry_maps_model_to_paper()
    {
        var vp = new ViewportEntity(EntityId.New(), LayerId.Zero, new Point2(150, 100), 200, 100, new Point2(2500, 1000), 0.02);
        Assert.Equal(new Bounds2(50, 50, 250, 150), vp.Bounds);
        Assert.Equal(new Bounds2(-2500, -1500, 7500, 3500), vp.ModelBounds);
        Assert.Equal(new Point2(150, 100), vp.ModelToPaper.Apply(new Point2(2500, 1000)));
        Assert.Equal(new Point2(250, 100), vp.ModelToPaper.Apply(new Point2(7500, 1000)));
        Assert.Equal(new Point2(7500, 3500), vp.PaperToModel(new Point2(250, 150)));

        var fit = vp.FitTo(new Bounds2(0, 0, 10000, 2000));
        Assert.Equal(new Point2(5000, 1000), fit.ViewCenter);
        Assert.Equal(0.02, fit.Scale, 15); // 200 mm / 10000 limits (100/2000 = 0.05 would not fit the width)

        var moved = (ViewportEntity)vp.Transform(Transform2.Translation(new Vector2(10, -5)));
        Assert.Equal(new Point2(160, 95), moved.Center);
        Assert.Equal(vp.ViewCenter, moved.ViewCenter);
        var scaled = (ViewportEntity)vp.Transform(Transform2.Scaling(2, new Point2(150, 100)));
        Assert.Equal((400, 200, 0.02), (scaled.Width, scaled.Height, scaled.Scale)); // shows more model, same view scale
        Assert.Throws<NotSupportedException>(() => vp.Transform(Transform2.Rotation(0.3, Point2.Origin)));
        Assert.Throws<NotSupportedException>(() => vp.Transform(Transform2.Mirror(Point2.Origin, new Point2(0, 1))));

        Assert.NotNull((vp with { Scale = 0 }).Validate(Tolerance.Default));
        Assert.NotNull((vp with { Width = -1 }).Validate(Tolerance.Default));
        Assert.Equal(50, vp.DistanceTo(new Point2(150, 200)), 12);
    }

    [Fact]
    public void Page_setup_geometry()
    {
        var a4 = new PageSetup(PaperSize.A4, PaperOrientation.Portrait, new PaperMargins(10, 20, 5, 15), "Color");
        Assert.Equal((210, 297), (a4.PageWidth, a4.PageHeight));
        Assert.Equal(new Bounds2(10, 20, 205, 282), a4.PrintableBounds);
        var land = a4 with { Orientation = PaperOrientation.Landscape };
        Assert.Equal((297, 210), (land.PageWidth, land.PageHeight));
        Assert.Equal(215.9, PaperSize.Letter.WidthMm, 12);
        Assert.Equal(355.6, PaperSize.Legal.HeightMm, 12);
        Assert.NotNull(PaperSize.Custom(5, 100).Validate());
        Assert.NotNull(PaperSize.Custom(100, 6000).Validate());
        Assert.Null(PaperSize.Custom(100, 5000).Validate());
        Assert.NotNull((a4 with { PlotProfile = "" }).Validate());
    }
}
