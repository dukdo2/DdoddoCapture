using System.Drawing.Drawing2D;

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

    /// <summary>
    /// 다시 그려야 하는 화면 영역(<paramref name="canvasClip"/>, 확대된 캔버스 좌표)에 해당하는 원본 이미지 영역.
    /// 보간에 쓰는 이웃 픽셀을 위해 <paramref name="margin"/> 만큼 넓히고, 보이는 영역(<paramref name="view"/>) 안으로 제한한다.
    /// </summary>
    internal static Rectangle VisibleSource(Rectangle canvasClip, float zoom, Rectangle view, int margin = 2)
    {
        if (canvasClip.Width <= 0 || canvasClip.Height <= 0) return Rectangle.Empty;
        zoom = ClampZoom(zoom);
        int left = (int)Math.Floor(canvasClip.Left / zoom) - margin + view.X;
        int top = (int)Math.Floor(canvasClip.Top / zoom) - margin + view.Y;
        int right = (int)Math.Ceiling(canvasClip.Right / zoom) + margin + view.X;
        int bottom = (int)Math.Ceiling(canvasClip.Bottom / zoom) + margin + view.Y;
        var area = Rectangle.Intersect(Rectangle.FromLTRB(left, top, right, bottom), view);
        return area.Width <= 0 || area.Height <= 0 ? Rectangle.Empty : area;
    }

    /// <summary>끌기·이동·확대 중에는 빠른 보간, 멈추면 고품질 보간을 쓴다.</summary>
    internal static InterpolationMode PickInterpolation(bool interacting, float zoom)
        => interacting ? InterpolationMode.Bilinear
            : zoom > 2f ? InterpolationMode.HighQualityBilinear : InterpolationMode.HighQualityBicubic;
}
