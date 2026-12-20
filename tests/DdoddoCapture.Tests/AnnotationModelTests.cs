using System.Drawing;
using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

public sealed class AnnotationModelTests
{
    [Fact]
    public void AddUndoRedo_TracksAnnotationsAndEmptyStates()
    {
        var model = new AnnotationModel();
        Assert.False(model.Undo());
        Assert.False(model.Redo());
        var item = new Annotation(AnnotationTool.Arrow, new Point(2, 3), new Point(20, 30));
        model.Add(item);
        Assert.Equal(item, Assert.Single(model.Items));
        Assert.True(model.Undo());
        Assert.Empty(model.Items);
        Assert.True(model.Redo());
        Assert.Equal(item, Assert.Single(model.Items));
    }

    [Fact]
    public void Add_LimitsUndoHistoryToThirtyItems()
    {
        var model = new AnnotationModel();
        for (int i = 0; i < 31; i++) model.Add(new Annotation(AnnotationTool.Arrow, new Point(i, 0), new Point(i + 1, 1)));
        for (int i = 0; i < 30; i++) Assert.True(model.Undo());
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
