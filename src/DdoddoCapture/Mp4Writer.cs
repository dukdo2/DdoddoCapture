using System.Runtime.InteropServices;

namespace DdoddoCapture;

/// <summary>
/// 윈도우에 들어 있는 Media Foundation(<c>IMFSinkWriter</c>)으로 H.264 MP4 를 쓴다. 따로 넣는 파일이 없다.
/// COM 인터페이스는 가상 함수표 번호로 직접 부르고, 만든 객체는 모두 여기서 놓아 준다.
/// 만들고 쓰고 닫는 일은 같은 스레드(MTA)에서 해야 한다.
/// </summary>
internal sealed unsafe class Mp4Writer : IFrameWriter
{
    private readonly Size _size;
    private readonly long _frameDuration;
    private IntPtr _writer;
    private int _stream;
    private bool _started;
    private long _firstTime = -1;
    private long _lastTime = -1;

    public int Frames { get; private set; }

    public Mp4Writer(string path, Size size, int fps)
    {
        if (size.Width % 2 != 0 || size.Height % 2 != 0)
            throw new ArgumentException("MP4 는 가로·세로가 2의 배수여야 합니다.", nameof(size));
        _size = size;
        _frameDuration = TimeSpan.TicksPerSecond / fps;

        Check(MediaFoundation.MFStartup(MediaFoundation.Version, 0));
        _started = true;
        try
        {
            Open(path, fps);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Open(string path, int fps)
    {
        Check(MediaFoundation.MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out _writer));

        int bitrate = (int)Math.Clamp((long)_size.Width * _size.Height * fps * 3 / 20, 1_000_000, 24_000_000);
        var output = CreateVideoType(MediaFoundation.VideoFormatH264, fps);
        var input = IntPtr.Zero;
        try
        {
            SetUInt32(output, MediaFoundation.MtAverageBitrate, bitrate);
            SetUInt32(output, MediaFoundation.MtMpeg2Profile, 100); // High
            var add = (delegate* unmanaged<IntPtr, IntPtr, int*, int>)Method(_writer, 3);
            int stream;
            Check(add(_writer, output, &stream));
            _stream = stream;

            input = CreateVideoType(MediaFoundation.VideoFormatRgb32, fps);
            SetUInt32(input, MediaFoundation.MtDefaultStride, _size.Width * 4); // 양수: 위에서 아래 순서
            var setInput = (delegate* unmanaged<IntPtr, int, IntPtr, IntPtr, int>)Method(_writer, 4);
            Check(setInput(_writer, _stream, input, IntPtr.Zero));

            var begin = (delegate* unmanaged<IntPtr, int>)Method(_writer, 5);
            Check(begin(_writer));
        }
        finally
        {
            Marshal.Release(output);
            if (input != IntPtr.Zero) Marshal.Release(input);
        }
    }

    public void Write(ReadOnlySpan<int> bgra, TimeSpan time)
    {
        ObjectDisposedException.ThrowIf(_writer == IntPtr.Zero, this);
        if (bgra.Length != _size.Width * _size.Height) throw new ArgumentException("화면 크기가 다릅니다.", nameof(bgra));
        if (_firstTime < 0) _firstTime = time.Ticks;
        long sampleTime = Math.Max(time.Ticks - _firstTime, _lastTime + 1);

        int bytes = bgra.Length * 4;
        IntPtr buffer = IntPtr.Zero, sample = IntPtr.Zero;
        try
        {
            Check(MediaFoundation.MFCreateMemoryBuffer(bytes, out buffer));
            var lockBuffer = (delegate* unmanaged<IntPtr, byte**, int*, int*, int>)Method(buffer, 3);
            byte* data;
            Check(lockBuffer(buffer, &data, null, null));
            MemoryMarshal.AsBytes(bgra).CopyTo(new Span<byte>(data, bytes));
            var unlock = (delegate* unmanaged<IntPtr, int>)Method(buffer, 4);
            Check(unlock(buffer));
            var setLength = (delegate* unmanaged<IntPtr, int, int>)Method(buffer, 6);
            Check(setLength(buffer, bytes));

            Check(MediaFoundation.MFCreateSample(out sample));
            var addBuffer = (delegate* unmanaged<IntPtr, IntPtr, int>)Method(sample, 42);
            Check(addBuffer(sample, buffer));
            var setTime = (delegate* unmanaged<IntPtr, long, int>)Method(sample, 36);
            Check(setTime(sample, sampleTime));
            var setDuration = (delegate* unmanaged<IntPtr, long, int>)Method(sample, 38);
            Check(setDuration(sample, _frameDuration));

            var write = (delegate* unmanaged<IntPtr, int, IntPtr, int>)Method(_writer, 6);
            Check(write(_writer, _stream, sample));
            _lastTime = sampleTime;
            Frames++;
        }
        finally
        {
            if (sample != IntPtr.Zero) Marshal.Release(sample);
            if (buffer != IntPtr.Zero) Marshal.Release(buffer);
        }
    }

    public void Complete(TimeSpan end)
    {
        ObjectDisposedException.ThrowIf(_writer == IntPtr.Zero, this);
        var finish = (delegate* unmanaged<IntPtr, int>)Method(_writer, 11);
        Check(finish(_writer));
    }

    public void Dispose()
    {
        if (_writer != IntPtr.Zero)
        {
            Marshal.Release(_writer);
            _writer = IntPtr.Zero;
        }
        if (_started)
        {
            MediaFoundation.MFShutdown();
            _started = false;
        }
    }

    private IntPtr CreateVideoType(Guid subtype, int fps)
    {
        Check(MediaFoundation.MFCreateMediaType(out var type));
        try
        {
            SetGuid(type, MediaFoundation.MtMajorType, MediaFoundation.MediaTypeVideo);
            SetGuid(type, MediaFoundation.MtSubtype, subtype);
            SetUInt32(type, MediaFoundation.MtInterlaceMode, 2); // progressive
            SetUInt64(type, MediaFoundation.MtFrameSize, Pack(_size.Width, _size.Height));
            SetUInt64(type, MediaFoundation.MtFrameRate, Pack(fps, 1));
            SetUInt64(type, MediaFoundation.MtPixelAspectRatio, Pack(1, 1));
            return type;
        }
        catch
        {
            Marshal.Release(type);
            throw;
        }
    }

    private static long Pack(int high, int low) => ((long)high << 32) | (uint)low;

    private static void* Method(IntPtr instance, int index) => (*(void***)instance)[index];

    private static void SetUInt32(IntPtr attributes, Guid key, int value)
    {
        var set = (delegate* unmanaged<IntPtr, Guid*, int, int>)Method(attributes, 21);
        Check(set(attributes, &key, value));
    }

    private static void SetUInt64(IntPtr attributes, Guid key, long value)
    {
        var set = (delegate* unmanaged<IntPtr, Guid*, long, int>)Method(attributes, 22);
        Check(set(attributes, &key, value));
    }

    private static void SetGuid(IntPtr attributes, Guid key, Guid value)
    {
        var set = (delegate* unmanaged<IntPtr, Guid*, Guid*, int>)Method(attributes, 24);
        Check(set(attributes, &key, &value));
    }

    private static void Check(int hr)
    {
        if (hr >= 0) return;
        var inner = Marshal.GetExceptionForHR(hr);
        throw new InvalidOperationException($"MP4 인코더 오류 0x{hr:X8}: {inner?.Message}", inner);
    }
}

internal static class MediaFoundation
{
    public const int Version = 0x00020070;

    public static readonly Guid MtMajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid MtSubtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid MtAverageBitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    public static readonly Guid MtInterlaceMode = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    public static readonly Guid MtFrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid MtFrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    public static readonly Guid MtPixelAspectRatio = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    public static readonly Guid MtDefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid MtMpeg2Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    public static readonly Guid MediaTypeVideo = new("73646976-0000-0010-8000-00AA00389B71");
    public static readonly Guid VideoFormatH264 = new("34363248-0000-0010-8000-00AA00389B71");
    public static readonly Guid VideoFormatRgb32 = new("00000016-0000-0010-8000-00AA00389B71");

    [DllImport("mfplat.dll")]
    public static extern int MFStartup(int version, int flags);

    [DllImport("mfplat.dll")]
    public static extern int MFShutdown();

    [DllImport("mfplat.dll")]
    public static extern int MFCreateMediaType(out IntPtr type);

    [DllImport("mfplat.dll")]
    public static extern int MFCreateSample(out IntPtr sample);

    [DllImport("mfplat.dll")]
    public static extern int MFCreateMemoryBuffer(int maxLength, out IntPtr buffer);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    public static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr writer);
}
