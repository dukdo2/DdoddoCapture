using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DdoddoCapture;

internal enum RecordingFormat { Mp4, Gif }

internal enum RecordingStopReason { Stopped, Cancelled, TimeLimit, DiskFull, Error }

/// <param name="Region">녹화할 영역(화면 좌표, 짝수 크기).</param>
internal sealed record RecordingRequest(Rectangle Region, RecordingFormat Format, int Fps, string Path, bool IncludeCursor = true)
{
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromMinutes(10);
}

/// <param name="Path">저장된 파일. 취소했거나 저장하지 못했으면 null.</param>
internal sealed record RecordingResult(string? Path, RecordingStopReason Reason, int Frames, TimeSpan Duration, string? Error);

/// <summary>녹화 영역·크기 계산(화면 없이 시험할 수 있는 순수 함수).</summary>
internal static class RecordingMath
{
    /// <summary>H.264 인코더가 받는 가장 작은 변.</summary>
    public const int MinSide = 64;
    private const int Mp4MaxSide = 4096;
    private const long Mp4MaxPixels = 4096L * 2304;
    private const int GifMaxSide = 1280;

    /// <summary>
    /// 가로·세로를 2의 배수로 맞춘다(홀수면 1px 줄임). 너무 작으면 <see cref="MinSide"/> 까지 넓히되
    /// <paramref name="bounds"/> 밖으로 나가지 않게 옮긴다.
    /// </summary>
    public static Rectangle EvenRegion(Rectangle region, Rectangle bounds)
    {
        int width = Math.Max(MinSide, region.Width & ~1);
        int height = Math.Max(MinSide, region.Height & ~1);
        width = Math.Min(width, bounds.Width & ~1);
        height = Math.Min(height, bounds.Height & ~1);
        int x = Math.Clamp(region.X, bounds.Left, bounds.Right - width);
        int y = Math.Clamp(region.Y, bounds.Top, bounds.Bottom - height);
        return new Rectangle(x, y, width, height);
    }

    /// <summary>
    /// 파일에 담을 크기. MP4 는 인코더 한도(긴 변 4096, 약 940만 화소)를, GIF 는 가볍게 쓰도록 긴 변 1280 을
    /// 넘지 않게 비율대로 줄인다. 결과는 항상 2의 배수다.
    /// </summary>
    public static Size EncodeSize(Size region, RecordingFormat format)
    {
        double scale = 1.0;
        int longSide = Math.Max(region.Width, region.Height);
        int maxSide = format == RecordingFormat.Gif ? GifMaxSide : Mp4MaxSide;
        if (longSide > maxSide) scale = (double)maxSide / longSide;
        long pixels = (long)region.Width * region.Height;
        if (format == RecordingFormat.Mp4 && pixels * scale * scale > Mp4MaxPixels)
            scale = Math.Sqrt((double)Mp4MaxPixels / pixels);
        int width = Math.Max(2, (int)(region.Width * scale) & ~1);
        int height = Math.Max(2, (int)(region.Height * scale) & ~1);
        return new Size(width, height);
    }

    public static string Extension(RecordingFormat format) => format == RecordingFormat.Gif ? ".gif" : ".mp4";

    /// <summary>녹화_yyyyMMdd_HHmmss. 같은 이름이 있으면 _2, _3 을 붙인다.</summary>
    public static string UniquePath(string folder, DateTime time, RecordingFormat format)
    {
        var name = $"녹화_{time:yyyyMMdd_HHmmss}";
        var path = System.IO.Path.Combine(folder, name + Extension(format));
        for (int i = 2; File.Exists(path); i++)
            path = System.IO.Path.Combine(folder, $"{name}_{i}{Extension(format)}");
        return path;
    }

    public static string FormatElapsed(TimeSpan time) => $"{(int)time.TotalMinutes:00}:{time.Seconds:00}";
}

/// <summary>일시정지한 시간을 뺀 녹화 경과 시간.</summary>
internal sealed class RecordingClock
{
    private readonly Func<TimeSpan> _now;
    private readonly object _gate = new();
    private TimeSpan _accumulated;
    private TimeSpan _resumedAt;
    private bool _running;
    private bool _started;

    public RecordingClock(Func<TimeSpan>? now = null)
    {
        if (now == null)
        {
            var watch = Stopwatch.StartNew();
            now = () => watch.Elapsed;
        }
        _now = now;
    }

    public bool IsPaused
    {
        get { lock (_gate) return _started && !_running; }
    }

    public TimeSpan Elapsed
    {
        get { lock (_gate) return _running ? _accumulated + (_now() - _resumedAt) : _accumulated; }
    }

    public void Start()
    {
        lock (_gate)
        {
            _accumulated = TimeSpan.Zero;
            _resumedAt = _now();
            _started = _running = true;
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (!_running) return;
            _accumulated += _now() - _resumedAt;
            _running = false;
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (!_started || _running) return;
            _resumedAt = _now();
            _running = true;
        }
    }
}

/// <summary>녹화할 화면 한 장씩을 내주는 쪽. 시험에서는 만든 그림을 넣는다.</summary>
internal interface IFrameSource : IDisposable
{
    Size Size { get; }

    /// <summary>위에서 아래 순서의 BGRA 화소를 채운다. 더 줄 화면이 없으면 false.</summary>
    bool TryCapture(Span<int> destination);
}

/// <summary>화면을 받아 파일로 쓰는 쪽.</summary>
internal interface IFrameWriter : IDisposable
{
    int Frames { get; }
    void Write(ReadOnlySpan<int> bgra, TimeSpan time);

    /// <summary>파일을 마무리한다. <paramref name="end"/> 는 마지막 화면이 끝나는 시각.</summary>
    void Complete(TimeSpan end);
}

/// <summary>GDI DIB 구역 하나(위에서 아래 순서 32비트).</summary>
internal sealed class DibSurface : IDisposable
{
    private IntPtr _bitmap;
    private IntPtr _previous;

    public IntPtr Dc { get; private set; }
    public IntPtr Bits { get; private set; }
    public Size Size { get; }

    public DibSurface(Size size)
    {
        Size = size;
        var header = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
            biWidth = size.Width,
            biHeight = -size.Height,
            biPlanes = 1,
            biBitCount = 32,
        };
        Dc = Native.CreateCompatibleDC(IntPtr.Zero);
        _bitmap = Native.CreateDIBSection(Dc, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (Dc == IntPtr.Zero || _bitmap == IntPtr.Zero)
        {
            Dispose();
            throw new InvalidOperationException("녹화에 쓸 메모리를 만들지 못했습니다.");
        }
        Bits = bits;
        _previous = Native.SelectObject(Dc, _bitmap);
    }

    public unsafe void CopyTo(Span<int> destination)
    {
        Native.GdiFlush();
        new ReadOnlySpan<int>((void*)Bits, Size.Width * Size.Height).CopyTo(destination);
    }

    public void Dispose()
    {
        if (_previous != IntPtr.Zero) Native.SelectObject(Dc, _previous);
        if (_bitmap != IntPtr.Zero) Native.DeleteObject(_bitmap);
        if (Dc != IntPtr.Zero) Native.DeleteDC(Dc);
        _previous = _bitmap = Dc = Bits = IntPtr.Zero;
    }
}

/// <summary>화면의 한 영역을 BitBlt 로 읽는다. 파일 크기가 영역보다 작으면 줄여서 담는다.</summary>
internal sealed class ScreenFrameSource : IFrameSource
{
    /// <summary>잠금 화면·권한 확인 창처럼 잠시 못 읽는 것은 넘기고, 이보다 길면 녹화를 끝낸다.</summary>
    private static readonly TimeSpan FailureLimit = TimeSpan.FromSeconds(5);

    private readonly Rectangle _region;
    private readonly bool _includeCursor;
    private readonly DibSurface _full;
    private readonly DibSurface? _scaled;
    private long _failingSince;

    public Size Size { get; }

    public ScreenFrameSource(Rectangle region, Size outputSize, bool includeCursor)
    {
        _region = region;
        _includeCursor = includeCursor;
        Size = outputSize;
        _full = new DibSurface(region.Size);
        if (outputSize != region.Size)
        {
            try { _scaled = new DibSurface(outputSize); }
            catch
            {
                _full.Dispose();
                throw;
            }
        }
    }

    public bool TryCapture(Span<int> destination)
    {
        var screen = Native.GetDC(IntPtr.Zero);
        bool copied = false;
        if (screen != IntPtr.Zero)
        {
            copied = Native.BitBlt(_full.Dc, 0, 0, _region.Width, _region.Height, screen, _region.X, _region.Y, Native.CaptureRop);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }

        if (copied)
        {
            _failingSince = 0;
            if (_includeCursor) ScreenGrabber.DrawCursor(_full.Dc, _region.Location);
            if (_scaled != null)
            {
                Native.SetStretchBltMode(_scaled.Dc, Native.HALFTONE);
                Native.SetBrushOrgEx(_scaled.Dc, 0, 0, IntPtr.Zero);
                Native.StretchBlt(_scaled.Dc, 0, 0, Size.Width, Size.Height, _full.Dc, 0, 0, _region.Width, _region.Height, Native.SRCCOPY);
            }
        }
        else
        {
            if (_failingSince == 0) _failingSince = Stopwatch.GetTimestamp();
            else if (Stopwatch.GetElapsedTime(_failingSince) > FailureLimit)
                throw new InvalidOperationException("화면을 읽을 수 없어 녹화를 끝냅니다.");
        }

        (_scaled ?? _full).CopyTo(destination); // 읽지 못했으면 직전 화면이 남아 있다.
        return true;
    }

    public void Dispose()
    {
        _scaled?.Dispose();
        _full.Dispose();
    }
}

/// <summary>
/// 별도 스레드에서 정해진 간격으로 화면을 받아 파일에 쓴다. 중지·시간 제한·디스크 부족·오류 어느 쪽이든
/// 그때까지의 화면으로 파일을 마무리하고, 취소하면 파일을 지운다.
/// </summary>
internal sealed class ScreenRecorder : IDisposable
{
    private const long MinFreeBytes = 200L * 1024 * 1024;

    private readonly RecordingRequest _request;
    private readonly IFrameSource? _injectedSource;
    private readonly RecordingClock _clock = new();
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly ManualResetEventSlim _done = new(false);
    private Thread? _thread;
    private volatile bool _stopRequested;
    private volatile bool _cancelRequested;

    public ScreenRecorder(RecordingRequest request, IFrameSource? source = null)
    {
        _request = request;
        _injectedSource = source;
    }

    public RecordingRequest Request => _request;
    public TimeSpan Elapsed => _clock.Elapsed;
    public bool IsPaused => _clock.IsPaused;
    public RecordingResult? Result { get; private set; }

    /// <summary>녹화 스레드에서 한 번 발생한다. 파일 핸들은 이미 닫혀 있다.</summary>
    public event Action<RecordingResult>? Finished;

    public void Start()
    {
        if (_thread != null) throw new InvalidOperationException("이미 시작한 녹화입니다.");
        _thread = new Thread(Record) { IsBackground = true, Name = "DdoddoCapture 녹화" };
        _clock.Start();
        _thread.Start();
    }

    public void Pause()
    {
        _clock.Pause();
        _wake.Set();
    }

    public void Resume()
    {
        _clock.Resume();
        _wake.Set();
    }

    public void Stop()
    {
        _stopRequested = true;
        _wake.Set();
    }

    public void Cancel()
    {
        _cancelRequested = true;
        Stop();
    }

    /// <summary>파일 마무리까지 기다린다.</summary>
    public bool Wait(TimeSpan timeout) => _thread == null || _done.Wait(timeout);

    private void Record()
    {
        var reason = RecordingStopReason.Stopped;
        string? error = null;
        IFrameSource? source = null;
        IFrameWriter? writer = null;
        var end = TimeSpan.Zero;
        int frames = 0;
        bool completed = false;
        try
        {
            var size = _injectedSource?.Size ?? RecordingMath.EncodeSize(_request.Region.Size, _request.Format);
            source = _injectedSource ?? new ScreenFrameSource(_request.Region, size, _request.IncludeCursor);
            writer = _request.Format == RecordingFormat.Gif
                ? new GifWriter(_request.Path, size)
                : new Mp4Writer(_request.Path, size, _request.Fps);

            var pixels = new int[size.Width * size.Height];
            var interval = TimeSpan.FromSeconds(1.0 / _request.Fps);
            var next = TimeSpan.Zero;
            var nextDiskCheck = TimeSpan.Zero;
            while (!_stopRequested)
            {
                _wake.Reset();
                if (_clock.IsPaused)
                {
                    if (!_stopRequested) _wake.Wait(200);
                    continue;
                }
                var now = _clock.Elapsed;
                if (now >= _request.MaxDuration)
                {
                    reason = RecordingStopReason.TimeLimit;
                    break;
                }
                if (now < next)
                {
                    if (!_stopRequested) _wake.Wait(next - now);
                    continue;
                }
                if (now >= nextDiskCheck)
                {
                    nextDiskCheck = now + TimeSpan.FromSeconds(2);
                    if (IsDiskFull(_request.Path))
                    {
                        reason = RecordingStopReason.DiskFull;
                        break;
                    }
                }
                if (!source.TryCapture(pixels)) break;
                writer.Write(pixels, now);
                end = now + interval;
                next += interval;
                if (next <= now) next = now + interval; // 인코딩이 밀리면 건너뛴다(시각은 실제 그대로).
            }
            var stoppedAt = _clock.Elapsed;
            if (stoppedAt > end) end = stoppedAt;
        }
        catch (Exception ex)
        {
            reason = RecordingStopReason.Error;
            error = ex.Message;
            Log.Write("녹화 오류: " + ex);
        }
        finally
        {
            _clock.Pause();
            if (writer != null)
            {
                frames = writer.Frames;
                if (!_cancelRequested && frames > 0)
                {
                    try
                    {
                        writer.Complete(end);
                        completed = true;
                    }
                    catch (Exception ex)
                    {
                        reason = RecordingStopReason.Error;
                        error ??= ex.Message;
                        Log.Write("녹화 마무리 실패: " + ex);
                    }
                }
                Safely(writer.Dispose);
                if (!completed) Safely(() => File.Delete(_request.Path));
            }
            if (source != null) Safely(source.Dispose);

            if (_cancelRequested) reason = RecordingStopReason.Cancelled;
            Result = new RecordingResult(completed ? _request.Path : null, reason, frames, end, error);
            _done.Set();
            try { Finished?.Invoke(Result); }
            catch (Exception ex) { Log.Write("녹화 완료 처리 실패: " + ex); }
        }
    }

    private static void Safely(Action action)
    {
        try { action(); }
        catch (Exception ex) { Log.Write("녹화 정리 실패: " + ex.Message); }
    }

    private static bool IsDiskFull(string path)
    {
        try
        {
            var root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path));
            return root != null && new DriveInfo(root).AvailableFreeSpace < MinFreeBytes;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false; // 네트워크 경로처럼 남은 공간을 알 수 없는 곳은 쓰기 오류로 잡는다.
        }
    }

    public void Dispose()
    {
        if (_thread != null)
        {
            Stop();
            if (!Wait(TimeSpan.FromSeconds(15))) return;
        }
        else _injectedSource?.Dispose();
        _wake.Dispose();
        _done.Dispose();
    }
}
