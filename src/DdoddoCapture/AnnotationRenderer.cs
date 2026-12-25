using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace DdoddoCapture;

/// <summary>편집 화면과 저장 결과가 같은 모양이 되도록 주석 그리기를 한곳에 모았다.</summary>
internal static class AnnotationRenderer
{
    /// <summary>형광펜 칠 투명도(0-255).</summary>
    internal const int HighlightAlpha = 105;

    /// <summary>모자이크 영역을 미리 픽셀화해 두는 보관소. 편집 화면이 다시 그릴 때마다 계산하지 않게 한다.</summary>
    internal sealed class MosaicCache : IDisposable
    {
        private readonly Dictionary<Annotation, Bitmap> _items = [];

        internal Bitmap? Get(Annotation item, Bitmap source)
        {
            if (_items.TryGetValue(item, out var cached)) return cached;
            var made = PixelatedRegion(source, item.Bounds);
            if (made != null) _items[item] = made;
            return made;
        }

        /// <summary>목록에 더는 없는 항목의 그림을 버린다.</summary>
        internal void Retain(IEnumerable<Annotation> alive)
        {
            var keep = alive.Where(a => a.Tool == AnnotationTool.Mosaic).ToHashSet();
            foreach (var key in _items.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                _items[key].Dispose();
                _items.Remove(key);
            }
        }

        internal int Count => _items.Count;

        public void Dispose()
        {
            foreach (var bitmap in _items.Values) bitmap.Dispose();
            _items.Clear();
        }
    }

    /// <summary>원본에서 영역만 잘라 모자이크 처리한 새 비트맵. 영역이 이미지 밖이면 null.</summary>
    internal static Bitmap? PixelatedRegion(Bitmap source, Rectangle region)
    {
        var area = Rectangle.Intersect(new Rectangle(Point.Empty, source.Size), AnnotationModel.Normalize(region));
        if (area.Width <= 0 || area.Height <= 0) return null;
        var piece = source.Clone(area, PixelFormat.Format32bppArgb);
        AnnotationModel.Pixelate(piece, new Rectangle(Point.Empty, piece.Size));
        return piece;
    }

    /// <summary>
    /// 주석 하나를 그린다(원본 이미지 좌표). 모자이크는 원본 픽셀에서 만든 그림을 쓰며, 자르기는 그리지 않는다.
    /// <paramref name="cache"/> 가 없으면 매번 새로 계산한다.
    /// </summary>
    internal static void Draw(Graphics g, Annotation item, Bitmap source, MosaicCache? cache = null)
    {
        switch (item.Tool)
        {
            case AnnotationTool.Arrow:
            case AnnotationTool.Rectangle:
                DrawShape(g, item);
                break;
            case AnnotationTool.Mosaic:
                DrawMosaic(g, item, source, cache);
                break;
            case AnnotationTool.Highlighter:
                using (var brush = new SolidBrush(Color.FromArgb(HighlightAlpha, item.StrokeColor)))
                    g.FillRectangle(brush, item.Bounds);
                break;
            case AnnotationTool.StepNumber:
                DrawBadge(g, item);
                break;
            case AnnotationTool.Text:
                DrawLabel(g, item);
                break;
        }
    }

    private static void DrawShape(Graphics g, Annotation item)
    {
        bool arrow = item.Tool == AnnotationTool.Arrow;
        using var pen = new Pen(item.StrokeColor, item.StrokeWidth)
        {
            StartCap = LineCap.Round,
            EndCap = arrow ? LineCap.ArrowAnchor : LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        if (item.Tool == AnnotationTool.Rectangle) g.DrawRectangle(pen, item.Bounds);
        else g.DrawLine(pen, item.Start, item.End);
    }

    private static void DrawMosaic(Graphics g, Annotation item, Bitmap source, MosaicCache? cache)
    {
        var area = Rectangle.Intersect(new Rectangle(Point.Empty, source.Size), item.Bounds);
        if (area.Width <= 0 || area.Height <= 0) return;
        if (cache != null)
        {
            var piece = cache.Get(item, source);
            if (piece != null) g.DrawImage(piece, area.Location);
            return;
        }
        using var fresh = PixelatedRegion(source, item.Bounds);
        if (fresh != null) g.DrawImage(fresh, area.Location);
    }

    /// <summary>번호 배지: 고른 색 원 안에 읽기 좋은 색으로 번호를 쓴다. 시작점이 중심이다.</summary>
    private static void DrawBadge(Graphics g, Annotation item)
    {
        int d = AnnotationModel.BadgeDiameter(item.StrokeWidth);
        var circle = new Rectangle(item.Start.X - d / 2, item.Start.Y - d / 2, d, d);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var fill = new SolidBrush(item.StrokeColor)) g.FillEllipse(fill, circle);
        using (var ring = new Pen(Color.FromArgb(220, 255, 255, 255), Math.Max(1.5f, d / 14f)))
        {
            // 어두운 배경과 같은 색이어도 보이도록 옅은 바깥 테두리를 둔다.
            var outer = circle; outer.Inflate(1, 1);
            using var edge = new Pen(Color.FromArgb(120, 0, 0, 0), 1.2f);
            g.DrawEllipse(edge, outer);
            if (AnnotationModel.ReadableTextColor(item.StrokeColor) == Color.White) g.DrawEllipse(ring, circle);
        }
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("맑은 고딕", d * 0.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(AnnotationModel.ReadableTextColor(item.StrokeColor));
        using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(Math.Max(1, item.Number).ToString(), font, textBrush, new RectangleF(circle.X, circle.Y + 1, circle.Width, circle.Height), format);
        g.Restore(state);
    }

    /// <summary>글자 주석 크기. 시작점이 왼쪽 위다.</summary>
    internal static Size MeasureLabel(Graphics g, Annotation item)
    {
        using var font = LabelFont(item);
        var size = g.MeasureString(item.Text ?? "", font, int.MaxValue, StringFormat.GenericTypographic);
        int pad = LabelPadding(item);
        return new Size((int)Math.Ceiling(size.Width) + pad * 2, (int)Math.Ceiling(size.Height) + pad * 2);
    }

    private static Font LabelFont(Annotation item)
        => new("맑은 고딕", AnnotationModel.TextPixelSize(item.StrokeWidth), FontStyle.Bold, GraphicsUnit.Pixel);

    private static int LabelPadding(Annotation item) => Math.Max(4, AnnotationModel.TextPixelSize(item.StrokeWidth) / 3);

    /// <summary>글자 주석: 고른 색 바탕의 둥근 라벨 안에 글자를 쓴다.</summary>
    private static void DrawLabel(Graphics g, Annotation item)
    {
        if (string.IsNullOrWhiteSpace(item.Text)) return;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var size = MeasureLabel(g, item);
        var box = new Rectangle(item.Start, size);
        int pad = LabelPadding(item);
        using (var path = ThemeHelper.RoundedRect(new RectangleF(box.X, box.Y, box.Width, box.Height), Math.Max(4, pad)))
        {
            using var fill = new SolidBrush(item.StrokeColor);
            g.FillPath(fill, path);
            using var edge = new Pen(Color.FromArgb(90, 0, 0, 0), 1f);
            g.DrawPath(edge, path);
        }
        using var font = LabelFont(item);
        using var textBrush = new SolidBrush(AnnotationModel.ReadableTextColor(item.StrokeColor));
        g.DrawString(item.Text, font, textBrush, new PointF(box.X + pad, box.Y + pad), StringFormat.GenericTypographic);
        g.Restore(state);
    }

    /// <summary>
    /// 주석을 모두 얹은 결과 이미지. 자르기가 있으면 그 영역만 남긴다(원본은 그대로).
    /// 반환한 비트맵은 호출한 쪽에서 Dispose 한다.
    /// </summary>
    internal static Bitmap Render(Bitmap source, IReadOnlyList<Annotation> items, Rectangle? crop = null)
    {
        using var full = (Bitmap)source.Clone(new Rectangle(Point.Empty, source.Size), PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(full))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var item in items) Draw(g, item, source);
        }
        if (crop is not { } rect) return (Bitmap)full.Clone();
        var area = Rectangle.Intersect(new Rectangle(Point.Empty, full.Size), rect);
        if (area.Width <= 0 || area.Height <= 0) return (Bitmap)full.Clone();
        return full.Clone(area, PixelFormat.Format32bppArgb);
    }
}
