using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DdoddoCapture;

/// <summary><see cref="TextSelect"/> 는 주석을 남기지 않는, 이미지 속 글자를 골라 복사하는 도구다.</summary>
internal enum AnnotationTool { Arrow, Rectangle, Mosaic, Highlighter, StepNumber, Text, Crop, TextSelect }

/// <summary>
/// Stroke 가 비어 있으면(기본값) 팔레트 첫 색(빨강)으로 그린다. 모자이크·자르기는 색을 쓰지 않는다.
/// Width 가 0 이면 보통(4px). Number 는 번호 배지, Text 는 글자 주석에서만 쓴다.
/// 좌표는 항상 원본 이미지 기준이며, 자르기 뒤에도 바뀌지 않는다.
/// </summary>
internal sealed record Annotation(AnnotationTool Tool, Point Start, Point End, Color Stroke = default,
    int Width = 0, string? Text = null, int Number = 0)
{
    internal Rectangle Bounds => AnnotationModel.Normalize(Start, End);
    internal Color StrokeColor => Stroke.IsEmpty ? AnnotationModel.Palette[0] : Stroke;
    internal int StrokeWidth => AnnotationModel.ClampStroke(Width);
}

/// <summary>Annotation history and pixelation helpers, kept independent of the editor UI.</summary>
internal sealed class AnnotationModel
{
    /// <summary>되돌리기·초기화로 거슬러 올라갈 수 있는 최대 단계.</summary>
    internal const int MaxHistory = 100;

    internal const int ThinStroke = 2;
    internal const int NormalStroke = 4;
    internal const int ThickStroke = 7;

    /// <summary>자유 굵기 조절 범위(px).</summary>
    internal const int MinStroke = 1;
    internal const int MaxStroke = 24;

    /// <summary>배지·글자 크기는 이 굵기에서 더 커지지 않는다(굵은 선을 골라도 배지가 화면을 덮지 않게).</summary>
    private const int MaxScaleStroke = 12;

    /// <summary>자르기로 남겨야 하는 최소 한 변(px). 이보다 작은 드래그는 실수로 보고 무시한다.</summary>
    internal const int MinCropSize = 8;

    /// <summary>선 굵기 3단계: 얇게, 보통, 굵게.</summary>
    internal static readonly IReadOnlyList<int> StrokeWidths = [ThinStroke, NormalStroke, ThickStroke];

    internal static readonly IReadOnlyList<string> StrokeNames = ["얇게", "보통", "굵게"];

    /// <summary>편집 창 팔레트: 빨강, 주황, 노랑, 초록, 하늘, 보라, 검정, 흰색.</summary>
    internal static readonly IReadOnlyList<Color> Palette =
    [
        Color.FromArgb(0xEF, 0x44, 0x44), Color.FromArgb(0xF9, 0x73, 0x16), Color.FromArgb(0xEA, 0xB3, 0x08),
        Color.FromArgb(0x22, 0xC5, 0x5E), Color.FromArgb(0x0E, 0xA5, 0xE9), Color.FromArgb(0xA8, 0x55, 0xF7),
        Color.FromArgb(0x11, 0x18, 0x27), Color.FromArgb(0xFF, 0xFF, 0xFF),
    ];

    internal static readonly IReadOnlyList<string> PaletteNames = ["빨강", "주황", "노랑", "초록", "하늘", "보라", "검정", "흰색"];

    private readonly List<Annotation> _items = new();
    internal IReadOnlyList<Annotation> Items => _items;
    internal bool CanUndo => _items.Count != 0;

    /// <summary>다음 번호 배지가 가질 번호. 되돌리면 같은 번호를 다시 쓴다.</summary>
    internal int NextStepNumber => _items.Count(i => i.Tool == AnnotationTool.StepNumber) + 1;

    /// <summary>시작점과 끝점이 같아도 의미가 있는 도구(클릭으로 놓는 번호·글자).</summary>
    internal static bool IsPointTool(AnnotationTool tool) => tool is AnnotationTool.StepNumber or AnnotationTool.Text;

    /// <summary>선 굵기 단계(0-2)를 픽셀 굵기로 바꾼다. 범위를 벗어난 값은 가장 가까운 단계로 맞춘다.</summary>
    internal static int StrokeForLevel(int level) => StrokeWidths[Math.Clamp(level, 0, StrokeWidths.Count - 1)];

    /// <summary>굵기를 1-24px 로 맞춘다. 0 이하(지정 안 함)는 보통(4px).</summary>
    internal static int ClampStroke(int width) => width <= 0 ? NormalStroke : Math.Clamp(width, MinStroke, MaxStroke);

    /// <summary>임의의 굵기를 가장 가까운 3단계 값으로 맞춘다.</summary>
    internal static int SnapStroke(int width)
        => width <= 0 ? NormalStroke : StrokeWidths.OrderBy(w => Math.Abs(w - width)).First();

    /// <summary>주석을 넣는다. 쓸모없는 입력(크기 없는 드래그, 빈 글자, 너무 작은 자르기)은 false.</summary>
    internal bool Add(Annotation item)
    {
        if (!IsAcceptable(item)) return false;
        _items.Add(item);
        if (_items.Count > MaxHistory) _items.RemoveAt(0);
        return true;
    }

    private static bool IsAcceptable(Annotation item)
    {
        if (IsPointTool(item.Tool))
            return item.Tool != AnnotationTool.Text || !string.IsNullOrWhiteSpace(item.Text);
        if (item.Start == item.End) return false;
        var bounds = item.Bounds;
        if (item.Tool == AnnotationTool.Arrow) return true;
        if (item.Tool == AnnotationTool.Crop) return bounds.Width >= MinCropSize && bounds.Height >= MinCropSize;
        return bounds.Width != 0 && bounds.Height != 0;
    }

    internal bool Undo()
    {
        if (_items.Count == 0) return false;
        _items.RemoveAt(_items.Count - 1);
        return true;
    }

    /// <summary>모든 주석과 자르기를 지워 원본 상태로 되돌린다(초기화). 지울 것이 있었으면 true.</summary>
    internal bool Clear()
    {
        if (_items.Count == 0) return false;
        _items.Clear();
        return true;
    }

    /// <summary>
    /// 지금 적용된 자르기 영역(원본 이미지 좌표). 자르기를 여러 번 했으면 안쪽으로 계속 좁혀진다.
    /// 자르기가 없으면 null.
    /// </summary>
    internal Rectangle? CropBounds(Size imageSize)
    {
        Rectangle? result = null;
        var current = new Rectangle(Point.Empty, imageSize);
        foreach (var item in _items)
        {
            if (item.Tool != AnnotationTool.Crop) continue;
            var next = Rectangle.Intersect(current, item.Bounds);
            if (next.Width < 1 || next.Height < 1) continue;
            current = next;
            result = next;
        }
        return result;
    }

    internal static Rectangle Normalize(Rectangle drag) => Rectangle.FromLTRB(
        Math.Min(drag.Left, drag.Right), Math.Min(drag.Top, drag.Bottom),
        Math.Max(drag.Left, drag.Right), Math.Max(drag.Top, drag.Bottom));

    internal static Rectangle Normalize(Point start, Point end) => Rectangle.FromLTRB(
        Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));

    /// <summary>바탕색 위에 읽기 좋은 글자색(밝은 바탕은 검정, 어두운 바탕은 흰색).</summary>
    internal static Color ReadableTextColor(Color background)
    {
        double luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255.0;
        return luminance > 0.62 ? Color.FromArgb(0x11, 0x18, 0x27) : Color.White;
    }

    /// <summary>번호 배지 지름. 굵기에 비례해 커지며(2/4/7px → 24/32/44px), 12px 이상은 64px 로 멈춘다.</summary>
    internal static int BadgeDiameter(int strokeWidth) => 16 + Math.Min(ClampStroke(strokeWidth), MaxScaleStroke) * 4;

    /// <summary>글자 주석 글자 크기(px). 굵기에 비례해 커지며(2/4/7px → 16/20/26px), 최대 36px.</summary>
    internal static int TextPixelSize(int strokeWidth) => 12 + Math.Min(ClampStroke(strokeWidth), MaxScaleStroke) * 2;

    /// <summary>
    /// 블록마다 평균 색으로 바꾼다(원본을 직접 바꾼다). 32bppArgb 로 한 번에 잠가 포인터로 처리하므로
    /// 4K 전체 영역도 즉시 끝난다. 범위가 이미지를 벗어나면 안쪽만 처리하고, 작은 영역도 안전하다.
    /// </summary>
    internal static unsafe void Pixelate(Bitmap bitmap, Rectangle region, int blockSize = 11)
    {
        var area = Rectangle.Intersect(new Rectangle(Point.Empty, bitmap.Size), Normalize(region));
        if (area.Width <= 0 || area.Height <= 0) return;
        blockSize = Math.Max(1, blockSize);
        var data = bitmap.LockBits(area, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride, width = data.Width, height = data.Height;
            nint scan0 = data.Scan0;
            int blockRows = (height + blockSize - 1) / blockSize;
            void ProcessRow(int row)
            {
                byte* basePtr = (byte*)scan0;
                int y0 = row * blockSize, y1 = Math.Min(y0 + blockSize, height);
                for (int x0 = 0; x0 < width; x0 += blockSize)
                {
                    int x1 = Math.Min(x0 + blockSize, width);
                    long b = 0, g = 0, r = 0, a = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        byte* p = basePtr + (long)y * stride + x0 * 4;
                        for (int x = x0; x < x1; x++, p += 4) { b += p[0]; g += p[1]; r += p[2]; a += p[3]; }
                    }
                    long count = (long)(y1 - y0) * (x1 - x0);
                    byte ab = (byte)(b / count), ag = (byte)(g / count), ar = (byte)(r / count), aa = (byte)(a / count);
                    for (int y = y0; y < y1; y++)
                    {
                        byte* p = basePtr + (long)y * stride + x0 * 4;
                        for (int x = x0; x < x1; x++, p += 4) { p[0] = ab; p[1] = ag; p[2] = ar; p[3] = aa; }
                    }
                }
            }
            // 영역이 크면 블록 줄 단위로 나눠 병렬 처리한다. 줄마다 서로 다른 메모리만 건드린다.
            if ((long)width * height >= 200_000 && blockRows > 1) Parallel.For(0, blockRows, ProcessRow);
            else for (int row = 0; row < blockRows; row++) ProcessRow(row);
        }
        finally { bitmap.UnlockBits(data); }
    }
}
