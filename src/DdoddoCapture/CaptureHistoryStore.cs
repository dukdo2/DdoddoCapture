using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DdoddoCapture;

/// <summary>PNG 인코딩을 한곳에 모았다. 한 번 만든 바이트를 파일 저장·클립보드·보관함이 함께 쓴다.</summary>
internal static class PngCodec
{
    private static int _encodeCount;

    /// <summary>지금까지 인코딩한 횟수(시험에서 중복 인코딩이 없는지 확인할 때 쓴다).</summary>
    internal static int EncodeCount => Volatile.Read(ref _encodeCount);

    internal static byte[] Encode(Bitmap image)
    {
        Interlocked.Increment(ref _encodeCount);
        using var ms = new MemoryStream();
        image.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }
}

/// <summary>
/// 보관함에 들어 있는 캡처 한 장. 원본은 압축된 PNG 바이트로만 들고 있고,
/// 오래된 항목은 디스크 캐시 파일로 내려 보내(스필) RAM 에는 작은 썸네일만 남긴다.
/// </summary>
internal sealed class CaptureHistoryItem : IDisposable
{
    public const int ThumbWidth = 160;
    public const int ThumbHeight = 100;

    private byte[]? _png;
    private string? _spillPath;
    private Bitmap? _thumbnail;
    private bool _disposed;
    private readonly int _pngLength;

    public int Id { get; }
    public DateTime Time { get; }
    public CaptureKind Kind { get; }
    public int Width { get; }
    public int Height { get; }
    public string? SavedPath { get; }
    /// <summary>필요할 때만 생성하는 작은 GDI 썸네일.</summary>
    public Bitmap Thumbnail
    {
        get
        {
            if (_disposed) throw new ArgumentException("비트맵이 이미 해제되었습니다.", nameof(Thumbnail));
            return _thumbnail ??= MakeThumbnailFromStoredImage();
        }
    }

    internal bool IsThumbnailLoaded => _thumbnail != null && !_disposed;
    public int PngBytes => _pngLength;

    /// <summary>PNG 바이트를 RAM 에 들고 있으면 true, 디스크 캐시로 내려갔으면 false.</summary>
    internal bool IsInMemory => _png != null;

    /// <summary>디스크 캐시 파일 경로(RAM 에 있으면 null).</summary>
    internal string? SpillPath => _spillPath;

    /// <param name="png">이미 인코딩한 PNG 가 있으면 넘겨 다시 인코딩하지 않는다.</param>
    internal CaptureHistoryItem(int id, Bitmap image, CaptureKind kind, DateTime time, string? savedPath, byte[]? png = null)
    {
        Id = id;
        Time = time;
        Kind = kind;
        Width = image.Width;
        Height = image.Height;
        SavedPath = savedPath;
        _png = png ?? PngCodec.Encode(image);
        _pngLength = _png.Length;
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
    public void SaveTo(string path) => File.WriteAllBytes(path, ReadPng());

    /// <summary>보관된 PNG 바이트. 디스크로 내려간 항목은 캐시 파일에서 읽는다.</summary>
    internal byte[] ReadPng()
    {
        var png = _png;
        if (png != null) return png;
        var path = _spillPath ?? throw new ObjectDisposedException(nameof(CaptureHistoryItem));
        return File.ReadAllBytes(path);
    }

    /// <summary>PNG 바이트를 캐시 파일로 내리고 RAM 에서 놓는다. 쓰지 못하면 RAM 에 그대로 둔다.</summary>
    internal bool Spill(string directory)
    {
        var png = _png;
        if (png == null) return true;
        try
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(path, png);
            _spillPath = path;
            _png = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>보관된 PNG 를 새 비트맵으로 복원한다. 호출한 쪽에서 Dispose 한다.</summary>
    public Bitmap LoadImage()
    {
        // 읽기 전용 스트림은 비트맵이 살아 있는 동안 유지돼야 한다. 메모리 스트림이라 놓지 않아도 새는 것이 없다.
        var ms = new MemoryStream(ReadPng(), writable: false);
        var decoded = new Bitmap(ms);
        if (decoded.PixelFormat == PixelFormat.Format32bppArgb) return decoded; // 그대로 써도 되면 풀해상도 복사를 건너뛴다.
        using var source = decoded;
        var copy = new Bitmap(decoded.Width, decoded.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(copy);
        g.CompositingMode = CompositingMode.SourceCopy; // 반투명 픽셀 값이 바뀌지 않게 그대로 옮긴다.
        g.DrawImage(source, new Rectangle(0, 0, copy.Width, copy.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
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

    private Bitmap MakeThumbnailFromStoredImage()
    {
        using var image = LoadImage();
        return MakeThumbnail(image);
    }

    /// <summary>창이 닫힐 때 GDI 핸들을 즉시 반환한다. 다음 접근에서 다시 만든다.</summary>
    internal void ReleaseThumbnail()
    {
        if (_thumbnail == null) return;
        _thumbnail.Dispose();
        _thumbnail = null;
    }

    public void Dispose()
    {
        _disposed = true;
        _thumbnail?.Dispose();
        var path = _spillPath;
        _spillPath = null;
        _png = null;
        if (path == null) return;
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>최근 N 개(1-100) 캡처를 최신순으로 보관한다. 넘치면 가장 오래된 것부터 지운다.</summary>
internal sealed class CaptureHistoryStore : IDisposable
{
    public const int MinCount = 1;
    public const int MaxCountLimit = 100;
    public const int DefaultCount = 20;

    /// <summary>PNG 바이트를 RAM 에 두는 최근 항목 수. 나머지는 디스크 캐시로 내린다.</summary>
    public const int RamKeepCount = 5;

    private readonly List<CaptureHistoryItem> _items = [];
    private readonly string _spillDirectory;
    private int _nextId = 1;

    public CaptureHistoryStore(int maxCount = DefaultCount, string? spillDirectory = null)
    {
        MaxCount = Normalize(maxCount);
        _spillDirectory = spillDirectory ?? AppSettings.HistorySpillDir;
    }

    /// <summary>이전 실행이 비정상 종료돼 남은 캐시 파일을 지운다. 프로그램을 시작할 때 한 번 부른다.</summary>
    public static void CleanSpillDirectory(string? directory = null)
    {
        directory ??= AppSettings.HistorySpillDir;
        try
        {
            if (!Directory.Exists(directory)) return;
            foreach (var file in Directory.EnumerateFiles(directory, "*.png"))
            {
                try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public int MaxCount { get; private set; }

    /// <summary>최신순(0번이 가장 최근).</summary>
    public IReadOnlyList<CaptureHistoryItem> Items => _items;

    public int Count => _items.Count;

    /// <summary>모든 항목의 현재 썸네일 GDI 비트맵을 즉시 해제한다.</summary>
    public void ReleaseThumbnails()
    {
        foreach (var item in _items) item.ReleaseThumbnail();
    }

    /// <summary>항목이 추가·삭제되거나 보관 개수가 줄어 정리되면 발생한다.</summary>
    public event Action? Changed;

    public static int Normalize(int value) => Math.Clamp(value, MinCount, MaxCountLimit);

    /// <param name="png">이미 인코딩한 PNG 가 있으면 넘긴다. 같은 바이트를 공유하고 다시 인코딩하지 않는다.</param>
    public CaptureHistoryItem Add(Bitmap image, CaptureKind kind, DateTime time, string? savedPath = null, byte[]? png = null)
    {
        var item = new CaptureHistoryItem(_nextId++, image, kind, time, savedPath, png);
        _items.Insert(0, item);
        var removed = TrimToMax();
        SpillOld();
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
    public CaptureHistoryItem AddEdited(Bitmap edited, CaptureHistoryItem original, byte[]? png = null)
        => Add(edited, original.Kind, DateTime.Now, null, png);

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

    /// <summary>최근 <see cref="RamKeepCount"/> 개를 뺀 나머지의 PNG 를 디스크 캐시로 내린다.</summary>
    private void SpillOld()
    {
        for (int i = RamKeepCount; i < _items.Count; i++)
            if (_items[i].IsInMemory) _items[i].Spill(_spillDirectory);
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
