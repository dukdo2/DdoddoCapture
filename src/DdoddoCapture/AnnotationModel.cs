namespace DdoddoCapture;

internal enum AnnotationTool { Arrow, Rectangle, Mosaic }
internal enum AnnotationColor { Red, Orange, Blue }

internal sealed record Annotation(AnnotationTool Tool, Point Start, Point End, AnnotationColor Color = AnnotationColor.Red)
{
    internal Rectangle Bounds => AnnotationModel.Normalize(Start, End);
}

/// <summary>Annotation history and pixelation helpers, kept independent of the editor UI.</summary>
internal sealed class AnnotationModel
{
    private readonly List<Annotation> _items = new();
    private readonly Stack<Annotation> _redo = new();
    internal IReadOnlyList<Annotation> Items => _items;
    internal bool CanUndo => _items.Count != 0;
    internal bool CanRedo => _redo.Count != 0;

    internal void Add(Annotation item)
    {
        if (item.Start == item.End || (item.Tool != AnnotationTool.Arrow && (item.Bounds.Width == 0 || item.Bounds.Height == 0))) return;
        _items.Add(item);
        if (_items.Count > 30) _items.RemoveAt(0);
        _redo.Clear();
    }

    internal bool Undo()
    {
        if (_items.Count == 0) return false;
        _redo.Push(_items[^1]);
        _items.RemoveAt(_items.Count - 1);
        return true;
    }

    internal bool Redo()
    {
        if (_redo.Count == 0) return false;
        _items.Add(_redo.Pop());
        return true;
    }

    internal static Rectangle Normalize(Rectangle drag) => Rectangle.FromLTRB(
        Math.Min(drag.Left, drag.Right), Math.Min(drag.Top, drag.Bottom),
        Math.Max(drag.Left, drag.Right), Math.Max(drag.Top, drag.Bottom));

    internal static Rectangle Normalize(Point start, Point end) => Rectangle.FromLTRB(
        Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));

    /// <summary>Destructively replaces each source block with its average color.</summary>
    internal static void Pixelate(Bitmap bitmap, Rectangle region, int blockSize = 11)
    {
        var area = Rectangle.Intersect(new Rectangle(Point.Empty, bitmap.Size), region);
        if (area.Width <= 0 || area.Height <= 0) return;
        blockSize = Math.Max(1, blockSize);
        using var g = Graphics.FromImage(bitmap);
        for (int y = area.Top; y < area.Bottom; y += blockSize)
        for (int x = area.Left; x < area.Right; x += blockSize)
        {
            var block = Rectangle.FromLTRB(x, y, Math.Min(x + blockSize, area.Right), Math.Min(y + blockSize, area.Bottom));
            long r = 0, green = 0, b = 0, a = 0, count = 0;
            for (int py = block.Top; py < block.Bottom; py++)
            for (int px = block.Left; px < block.Right; px++)
            {
                var c = bitmap.GetPixel(px, py); r += c.R; green += c.G; b += c.B; a += c.A; count++;
            }
            using var brush = new SolidBrush(Color.FromArgb((int)(a / count), (int)(r / count), (int)(green / count), (int)(b / count)));
            g.FillRectangle(brush, block);
        }
    }
}
