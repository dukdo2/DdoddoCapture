using System.Drawing;
using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

public sealed class AnnotationModelTests
{
    [Fact]
    public void AddUndo_TracksAnnotationsAndEmptyStates()
    {
        var model = new AnnotationModel();
        Assert.False(model.Undo());
        var item = new Annotation(AnnotationTool.Arrow, new Point(2, 3), new Point(20, 30));
        model.Add(item);
        Assert.Equal(item, Assert.Single(model.Items));
        Assert.True(model.Undo());
        Assert.Empty(model.Items);
    }

    [Fact]
    public void Clear_RemovesEveryAnnotationAtOnce()
    {
        var model = new AnnotationModel();
        Assert.False(model.Clear());
        model.Add(new Annotation(AnnotationTool.Arrow, new Point(0, 0), new Point(10, 10)));
        model.Add(new Annotation(AnnotationTool.Rectangle, new Point(1, 1), new Point(30, 30)));
        model.Add(new Annotation(AnnotationTool.Mosaic, new Point(2, 2), new Point(20, 20)));
        Assert.True(model.Clear());
        Assert.Empty(model.Items);
        Assert.False(model.CanUndo);
    }

    [Fact]
    public void Palette_HasEightColorsAndAnnotationsKeepTheChosenOne()
    {
        Assert.Equal(8, AnnotationModel.Palette.Count);
        Assert.Equal(AnnotationModel.Palette.Count, AnnotationModel.PaletteNames.Count);
        Assert.Equal(Color.FromArgb(0xEF, 0x44, 0x44), AnnotationModel.Palette[0]);
        Assert.Equal(Color.FromArgb(0xFF, 0xFF, 0xFF), AnnotationModel.Palette[7]);

        var model = new AnnotationModel();
        var green = AnnotationModel.Palette[3];
        model.Add(new Annotation(AnnotationTool.Arrow, new Point(0, 0), new Point(10, 10), green));
        model.Add(new Annotation(AnnotationTool.Rectangle, new Point(0, 0), new Point(10, 10), AnnotationModel.Palette[5]));
        Assert.Equal(green, model.Items[0].StrokeColor);
        Assert.Equal(AnnotationModel.Palette[5], model.Items[1].StrokeColor); // 사각형도 고른 색
    }

    [Fact]
    public void Annotation_WithoutColor_DefaultsToFirstPaletteColor()
    {
        var item = new Annotation(AnnotationTool.Arrow, new Point(0, 0), new Point(5, 5));
        Assert.Equal(AnnotationModel.Palette[0], item.StrokeColor);
    }

    [Fact]
    public void Add_LimitsUndoHistoryToHundredItems()
    {
        var model = new AnnotationModel();
        for (int i = 0; i < 101; i++) model.Add(new Annotation(AnnotationTool.Arrow, new Point(i, 0), new Point(i + 1, 1)));
        for (int i = 0; i < 100; i++) Assert.True(model.Undo());
        Assert.False(model.Undo());
    }

    [Fact]
    public void Normalize_HandlesReverseDrag()
    {
        Assert.Equal(new Rectangle(10, 20, 50, 60), AnnotationModel.Normalize(new Point(60, 80), new Point(10, 20)));
    }

    [Fact]
    public void Pixelate_ReplacesBlockWithAverageColor()
    {
        using var bitmap = new Bitmap(4, 4);
        using (var g = Graphics.FromImage(bitmap)) g.Clear(Color.Black);
        bitmap.SetPixel(0, 0, Color.Red);
        AnnotationModel.Pixelate(bitmap, new Rectangle(0, 0, 2, 2), 2);
        Assert.Equal(Color.FromArgb(63, 0, 0), Color.FromArgb(bitmap.GetPixel(0, 0).ToArgb()));
        Assert.Equal(bitmap.GetPixel(0, 0), bitmap.GetPixel(1, 1));
        Assert.Equal(Color.Black.ToArgb(), bitmap.GetPixel(3, 3).ToArgb());
    }
}
