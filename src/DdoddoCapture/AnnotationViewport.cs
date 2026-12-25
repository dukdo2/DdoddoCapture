namespace DdoddoCapture;

/// <summary>Pure viewport math shared by the annotation editor and its tests.</summary>
internal static class AnnotationViewport
{
    internal const float MinimumZoom = 0.25f;
    internal const float MaximumZoom = 4.0f;

    internal static float ClampZoom(float zoom) => Math.Clamp(zoom, MinimumZoom, MaximumZoom);

    internal static float FitZoom(Size source, Size viewport)
    {
        if (source.Width <= 0 || source.Height <= 0 || viewport.Width <= 0 || viewport.Height <= 0) return 1f;
        return Math.Clamp(Math.Min(1f, Math.Min((float)viewport.Width / source.Width, (float)viewport.Height / source.Height)), MinimumZoom, 1f);
    }

    internal static Point CanvasToImage(PointF canvasPoint, float zoom, Size source)
    {
        zoom = ClampZoom(zoom);
        return new Point(Math.Clamp((int)Math.Round(canvasPoint.X / zoom), 0, Math.Max(0, source.Width - 1)),
            Math.Clamp((int)Math.Round(canvasPoint.Y / zoom), 0, Math.Max(0, source.Height - 1)));
    }

    internal static PointF ImageToCanvas(Point imagePoint, float zoom, Size source)
    {
        _ = source;
        zoom = ClampZoom(zoom);
        return new PointF(imagePoint.X * zoom, imagePoint.Y * zoom);
    }

    internal static Point AnchorScroll(Point anchorInViewport, Point scrollOffset, float oldZoom, float newZoom)
    {
        oldZoom = ClampZoom(oldZoom);
        newZoom = ClampZoom(newZoom);
        var ratio = newZoom / oldZoom;
        return new Point(Math.Max(0, (int)Math.Round((scrollOffset.X + anchorInViewport.X) * ratio - anchorInViewport.X)),
            Math.Max(0, (int)Math.Round((scrollOffset.Y + anchorInViewport.Y) * ratio - anchorInViewport.Y)));
    }
}
