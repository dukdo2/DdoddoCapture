using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

public sealed class AnnotationViewportTests
{
    [Fact]
    public void FitZoom_ShrinksLargeImagesAndKeepsSmallImagesAtOneToOne()
    {
        Assert.Equal(0.5f, AnnotationViewport.FitZoom(new Size(2000, 1000), new Size(1000, 800)), 3);
        Assert.Equal(1f, AnnotationViewport.FitZoom(new Size(400, 300), new Size(1000, 800)));
        Assert.Equal(AnnotationViewport.MinimumZoom, AnnotationViewport.FitZoom(new Size(10000, 8000), new Size(100, 80)));
        Assert.Equal(AnnotationViewport.MinimumZoom, AnnotationViewport.ClampZoom(0.1f));
        Assert.Equal(AnnotationViewport.MaximumZoom, AnnotationViewport.ClampZoom(5f));
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    [InlineData(2.5f)]
    public void ImageAndCanvasCoordinates_RoundTrip(float zoom)
    {
        var source = new Size(1600, 1200);
        var original = new Point(713, 428);
        var canvas = AnnotationViewport.ImageToCanvas(original, zoom, source);
        var roundTrip = AnnotationViewport.CanvasToImage(canvas, zoom, source);
        Assert.InRange(Math.Abs(roundTrip.X - original.X), 0, 1);
        Assert.InRange(Math.Abs(roundTrip.Y - original.Y), 0, 1);
    }

    [Fact]
    public void AnchorScroll_KeepsImagePointUnderViewportAnchor()
    {
        var anchor = new Point(120, 90);
        var scroll = new Point(300, 220);
        var next = AnnotationViewport.AnchorScroll(anchor, scroll, 1f, 2f);
        Assert.Equal(new Point(720, 530), next);
        var imageXBefore = (scroll.X + anchor.X) / 1f;
        var imageXAfter = (next.X + anchor.X) / 2f;
        Assert.Equal(imageXBefore, imageXAfter);
    }

    [Fact]
    public void ShouldSkipOwnWindow_SkipsToolWindowsHiddenTitlesAndOverlaysButKeepsEditor()
    {
        Assert.True(ScreenGrabber.ShouldSkipOwnWindow(Native.WS_EX_TOOLWINDOW, "", false));
        Assert.True(ScreenGrabber.ShouldSkipOwnWindow(0, "  ", false));
        Assert.True(ScreenGrabber.ShouldSkipOwnWindow(0, "Overlay", true));
        Assert.False(ScreenGrabber.ShouldSkipOwnWindow(0, "또또캡처 - 주석 편집", false));
        Assert.False(ScreenGrabber.ShouldSkipOwnWindow(0, "또또캡처 - 보관함", false));
    }
}
