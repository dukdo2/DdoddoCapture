using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DdoddoCapture;

/// <summary>보관함에 들어 있는 캡처 한 장. 원본은 압축된 PNG 바이트로만 들고 있어 메모리를 아낀다.</summary>
internal sealed class CaptureHistoryItem : IDisposable
{
    public const int ThumbWidth = 160;
    public const int ThumbHeight = 100;

    private readonly byte[] _png;

    public int Id { get; }
    public DateTime Time { get; }
    public CaptureKind Kind { get; }
    public int Width { get; }
    public int Height { get; }
    public string? SavedPath { get; }
    public Bitmap Thumbnail { get; }
    public int PngBytes => _png.Length;

    internal CaptureHistoryItem(int id, Bitmap image, CaptureKind kind, DateTime time, string? savedPath)
    {
        Id = id;
        Time = time;
        Kind = kind;
        Width = image.Width;
        Height = image.Height;
        SavedPath = savedPath;
        using (var ms = new MemoryStream())
        {
            image.Save(ms, ImageFormat.Png);
            _png = ms.ToArray();
        }
        Thumbnail = MakeThumbnail(image);
    }

    public string KindName => CaptureResult.NameOf(Kind);

    public string Caption => $"{Time:HH:mm:ss} · {KindName} · {Width}×{Height} · {SizeText}";

    /// <summary>해상도 문구(예: 1920×1080).</summary>
    public string ResolutionText => $"{Width}×{Height}";

    /// <summary>PNG 로 보관한 대략의 용량(예: 약 124 KB).</summary>
    public string SizeText => FormatBytes(PngBytes);

    /// <summary>바이트 수를 B / KB / MB 로 줄여 보여 준다. 1 MB 미만은 정수 KB, 이상은 소수 한 자리.</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"약 {bytes} B";
        if (bytes < 1024 * 1024) return $"약 {Math.Max(1, (int)Math.Round(bytes / 1024.0))} KB";
        return $"약 {bytes / 1024.0 / 1024.0:0.0} MB";
    }

    /// <summary>보관된 PNG 를 그대로 파일로 저장한다.</summary>
    public void SaveTo(string path) => File.WriteAllBytes(path, _png);

    /// <summary>보관된 PNG 를 새 비트맵으로 복원한다. 호출한 쪽에서 Dispose 한다.</summary>
    public Bitmap LoadImage()
    {
        using var ms = new MemoryStream(_png);
        using var decoded = new Bitmap(ms);
        var copy = new Bitmap(decoded.Width, decoded.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(copy);
        g.CompositingMode = CompositingMode.SourceCopy; // 반투명 픽셀 값이 바뀌지 않게 그대로 옮긴다.
        g.DrawImage(decoded, new Rectangle(0, 0, copy.Width, copy.Height), 0, 0, decoded.Width, decoded.Height, GraphicsUnit.Pixel);
        return copy;
    }

    private static Bitmap MakeThumbnail(Bitmap src)
    {
        double s = Math.Min((double)ThumbWidth / src.Width, (double)ThumbHeight / src.Height);
        s = Math.Min(s, 1.0);
        int w = Math.Max(1, (int)(src.Width * s)), h = Math.Max(1, (int)(src.Height * s));
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(src, 0, 0, w, h);
        return bmp;
    }

    public void Dispose() => Thumbnail.Dispose();
}

/// <summary>최근 N 개(1-100) 캡처를 최신순으로 보관한다. 넘치면 가장 오래된 것부터 지운다.</summary>
internal sealed class CaptureHistoryStore : IDisposable
{
    public const int MinCount = 1;
    public const int MaxCountLimit = 100;
    public const int DefaultCount = 20;

    private readonly List<CaptureHistoryItem> _items = [];
    private int _nextId = 1;

    public CaptureHistoryStore(int maxCount = DefaultCount) => MaxCount = Normalize(maxCount);

    public int MaxCount { get; private set; }

    /// <summary>최신순(0번이 가장 최근).</summary>
    public IReadOnlyList<CaptureHistoryItem> Items => _items;

    public int Count => _items.Count;

    /// <summary>항목이 추가·삭제되거나 보관 개수가 줄어 정리되면 발생한다.</summary>
    public event Action? Changed;

    public static int Normalize(int value) => Math.Clamp(value, MinCount, MaxCountLimit);

    public CaptureHistoryItem Add(Bitmap image, CaptureKind kind, DateTime time, string? savedPath = null)
    {
        var item = new CaptureHistoryItem(_nextId++, image, kind, time, savedPath);
        _items.Insert(0, item);
        var removed = TrimToMax();
        Changed?.Invoke();
        DisposeAll(removed);
        return item;
    }

    /// <summary>보관 개수를 바꾼다. 줄이면 넘치는 오래된 항목을 바로 정리한다.</summary>
    public void Resize(int newMax)
    {
        MaxCount = Normalize(newMax);
        var removed = TrimToMax();
        if (removed.Count == 0) return;
        Changed?.Invoke();
        DisposeAll(removed);
    }

    public bool Remove(CaptureHistoryItem item)
    {
        if (!_items.Remove(item)) return false;
        Changed?.Invoke();
        item.Dispose();
        return true;
    }

    /// <summary>편집한 이미지를 새 항목으로 맨 앞에 넣는다. 원본 항목은 그대로 남는다.</summary>
    public CaptureHistoryItem AddEdited(Bitmap edited, CaptureHistoryItem original)
        => Add(edited, original.Kind, DateTime.Now);

    /// <summary>여러 항목을 한 번에 지운다. 목록 갱신 알림은 한 번만 보낸다. 지운 개수를 돌려준다.</summary>
    public int RemoveRange(IEnumerable<CaptureHistoryItem> items)
    {
        var targets = items.Distinct().ToList();
        var removed = targets.Where(_items.Remove).ToList();
        if (removed.Count == 0) return 0;
        Changed?.Invoke();
        DisposeAll(removed);
        return removed.Count;
    }

    public void Clear()
    {
        if (_items.Count == 0) return;
        var removed = _items.ToList();
        _items.Clear();
        Changed?.Invoke();
        DisposeAll(removed);
    }

    private List<CaptureHistoryItem> TrimToMax()
    {
        var removed = new List<CaptureHistoryItem>();
        while (_items.Count > MaxCount)
        {
            removed.Add(_items[^1]);
            _items.RemoveAt(_items.Count - 1);
        }
        return removed;
    }

    private static void DisposeAll(IEnumerable<CaptureHistoryItem> items)
    {
        foreach (var item in items) item.Dispose();
    }

    public void Dispose()
    {
        var all = _items.ToList();
        _items.Clear();
        DisposeAll(all);
    }
}
