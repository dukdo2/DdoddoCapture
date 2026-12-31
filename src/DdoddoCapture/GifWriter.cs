namespace DdoddoCapture;

/// <summary>
/// 끝없이 반복하는 GIF89a 를 직접 쓴다. 화면마다 255색 팔레트를 만들고, 바뀐 사각형 안에서 바뀐 화소만 담아
/// 파일을 작게 한다. 같은 화면이 이어지면 앞 화면의 표시 시간만 늘린다.
/// </summary>
internal sealed class GifWriter : IFrameWriter
{
    private const int TransparentIndex = 255;
    private const int MaxColors = 255;

    private readonly Size _size;
    private readonly FileStream _stream;
    private readonly BinaryWriter _out;
    private int[]? _previous;
    private PendingFrame? _pending;
    private bool _completed;

    public int Frames { get; private set; }

    private sealed record PendingFrame(Rectangle Area, byte[] Palette, byte[] Data, bool Transparent, TimeSpan Start);

    public GifWriter(string path, Size size)
    {
        if (size.Width is < 1 or > ushort.MaxValue || size.Height is < 1 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(size));
        _size = size;
        _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        _out = new BinaryWriter(_stream);
        _out.Write("GIF89a"u8);
        _out.Write((ushort)size.Width);
        _out.Write((ushort)size.Height);
        _out.Write((byte)0x70); // 전체 팔레트 없음(화면마다 따로)
        _out.Write((byte)0);
        _out.Write((byte)0);
        _out.Write([0x21, 0xFF, 0x0B]);
        _out.Write("NETSCAPE2.0"u8);
        _out.Write([0x03, 0x01, 0x00, 0x00, 0x00]); // 반복 0 = 계속
    }

    public void Write(ReadOnlySpan<int> bgra, TimeSpan time)
    {
        if (bgra.Length != _size.Width * _size.Height) throw new ArgumentException("화면 크기가 다릅니다.", nameof(bgra));
        Frames++;
        Rectangle area;
        if (_previous == null)
        {
            area = new Rectangle(Point.Empty, _size);
        }
        else
        {
            area = ChangedArea(bgra, _previous);
            if (area.IsEmpty) return; // 그대로면 앞 화면이 이어진다.
            Flush(time);
        }

        _pending = Encode(bgra, _previous, area, time);
        _previous ??= new int[bgra.Length];
        bgra.CopyTo(_previous);
    }

    public void Complete(TimeSpan end)
    {
        if (_completed) return;
        Flush(end);
        _out.Write((byte)0x3B);
        _out.Flush();
        _completed = true;
    }

    public void Dispose()
    {
        _out.Dispose();
        _stream.Dispose();
    }

    private void Flush(TimeSpan end)
    {
        if (_pending is not { } frame) return;
        _pending = null;
        // 1/100초 단위. 양 끝을 각각 반올림해 오차가 쌓이지 않게 하고, 2 미만은 뷰어가 느리게 바꾸므로 피한다.
        long delay = Math.Clamp(Centiseconds(end) - Centiseconds(frame.Start), 2, ushort.MaxValue);
        _out.Write([0x21, 0xF9, 0x04]);
        _out.Write((byte)((1 << 2) | (frame.Transparent ? 1 : 0))); // 다음 화면 밑에 그대로 둔다
        _out.Write((ushort)delay);
        _out.Write((byte)TransparentIndex);
        _out.Write((byte)0);
        _out.Write((byte)0x2C);
        _out.Write((ushort)frame.Area.X);
        _out.Write((ushort)frame.Area.Y);
        _out.Write((ushort)frame.Area.Width);
        _out.Write((ushort)frame.Area.Height);
        _out.Write((byte)0x87); // 지역 팔레트 256칸
        _out.Write(frame.Palette);
        _out.Write(frame.Data);
    }

    private static long Centiseconds(TimeSpan time) => (long)Math.Round(time.TotalMilliseconds / 10.0);

    private Rectangle ChangedArea(ReadOnlySpan<int> current, int[] previous)
    {
        int width = _size.Width, height = _size.Height;
        int left = width, right = -1, top = -1, bottom = -1;
        for (int y = 0; y < height; y++)
        {
            var row = current.Slice(y * width, width);
            var old = previous.AsSpan(y * width, width);
            if (row.SequenceEqual(old)) continue;
            int x1 = 0;
            while (x1 < width && ((row[x1] ^ old[x1]) & 0xFFFFFF) == 0) x1++;
            if (x1 == width) continue; // 알파만 다르다.
            int x2 = width - 1;
            while (((row[x2] ^ old[x2]) & 0xFFFFFF) == 0) x2--;
            if (top < 0) top = y;
            bottom = y;
            left = Math.Min(left, x1);
            right = Math.Max(right, x2);
        }
        return top < 0 ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    private PendingFrame Encode(ReadOnlySpan<int> pixels, int[]? previous, Rectangle area, TimeSpan time)
    {
        var histogram = new ColorHistogram();
        var keys = new int[area.Width * area.Height]; // 화소마다 15비트 색 번호, 안 바뀐 화소는 -1
        bool transparent = false;
        for (int y = 0; y < area.Height; y++)
        {
            int offset = (area.Y + y) * _size.Width + area.X;
            for (int x = 0; x < area.Width; x++)
            {
                int color = pixels[offset + x];
                if (previous != null && ((color ^ previous[offset + x]) & 0xFFFFFF) == 0)
                {
                    keys[y * area.Width + x] = -1;
                    transparent = true;
                }
                else keys[y * area.Width + x] = histogram.Add(color);
            }
        }

        var (palette, lookup) = histogram.BuildPalette(MaxColors);
        var indexes = new byte[keys.Length];
        for (int i = 0; i < keys.Length; i++)
            indexes[i] = keys[i] < 0 ? (byte)TransparentIndex : lookup[keys[i]];
        return new PendingFrame(area, palette, Lzw.Encode(indexes), transparent, time);
    }

    /// <summary>채널당 5비트로 묶어 세고, 중앙값 자르기로 팔레트를 만든다. 색이 적은 화면은 원래 색이 그대로 남는다.</summary>
    private sealed class ColorHistogram
    {
        private const int Bins = 1 << 15;
        private readonly int[] _count = new int[Bins];
        private readonly long[] _r = new long[Bins];
        private readonly long[] _g = new long[Bins];
        private readonly long[] _b = new long[Bins];

        public int Add(int color)
        {
            int r = (color >> 16) & 0xFF, g = (color >> 8) & 0xFF, b = color & 0xFF;
            int key = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
            _count[key]++;
            _r[key] += r;
            _g[key] += g;
            _b[key] += b;
            return key;
        }

        private static int Channel(int key, int channel) => (key >> (10 - channel * 5)) & 31;

        public (byte[] Palette, byte[] Lookup) BuildPalette(int maxColors)
        {
            var used = new List<int>();
            for (int i = 0; i < Bins; i++)
                if (_count[i] > 0) used.Add(i);

            var boxes = new List<Box> { MakeBox(used.ToArray()) };
            while (boxes.Count < maxColors)
            {
                int pick = -1;
                long best = 0;
                for (int i = 0; i < boxes.Count; i++)
                {
                    var box = boxes[i];
                    if (box.Keys.Length < 2) continue;
                    long score = box.Pixels * box.Range;
                    if (score > best) { best = score; pick = i; }
                }
                if (pick < 0) break;

                var target = boxes[pick];
                int channel = target.Channel;
                Array.Sort(target.Keys, (a, b) => Channel(a, channel).CompareTo(Channel(b, channel)));
                long half = target.Pixels / 2, sum = 0;
                int cut = 1;
                for (; cut < target.Keys.Length - 1; cut++)
                {
                    sum += _count[target.Keys[cut - 1]];
                    if (sum >= half) break;
                }
                boxes[pick] = MakeBox(target.Keys[..cut]);
                boxes.Add(MakeBox(target.Keys[cut..]));
            }

            var palette = new byte[256 * 3];
            var lookup = new byte[Bins];
            for (int i = 0; i < boxes.Count; i++)
            {
                long n = 0, r = 0, g = 0, b = 0;
                foreach (var key in boxes[i].Keys)
                {
                    n += _count[key];
                    r += _r[key];
                    g += _g[key];
                    b += _b[key];
                    lookup[key] = (byte)i;
                }
                if (n == 0) continue;
                palette[i * 3] = (byte)((r + n / 2) / n);
                palette[i * 3 + 1] = (byte)((g + n / 2) / n);
                palette[i * 3 + 2] = (byte)((b + n / 2) / n);
            }
            return (palette, lookup);
        }

        private sealed record Box(int[] Keys, long Pixels, int Channel, int Range);

        private Box MakeBox(int[] keys)
        {
            long pixels = 0;
            Span<int> min = [31, 31, 31];
            Span<int> max = [0, 0, 0];
            foreach (var key in keys)
            {
                pixels += _count[key];
                for (int c = 0; c < 3; c++)
                {
                    int v = Channel(key, c);
                    min[c] = Math.Min(min[c], v);
                    max[c] = Math.Max(max[c], v);
                }
            }
            int channel = 0, range = 0;
            for (int c = 0; c < 3; c++)
                if (max[c] - min[c] > range) { range = max[c] - min[c]; channel = c; }
            return new Box(keys, pixels, channel, range);
        }
    }

    /// <summary>GIF 의 가변 폭 LZW(8비트 색 번호). 결과는 최소 코드 크기, 하위 블록들, 끝 표시까지다.</summary>
    internal static class Lzw
    {
        private const int MinCodeSize = 8;
        private const int ClearCode = 1 << MinCodeSize;
        private const int EndCode = ClearCode + 1;
        private const int MaxCodes = 4096;
        private const int TableSize = 8192; // 2의 거듭제곱, 최대 항목 수의 두 배

        public static byte[] Encode(ReadOnlySpan<byte> indexes)
        {
            var output = new MemoryStream();
            output.WriteByte(MinCodeSize);
            var block = new byte[255];
            int blockLength = 0, bits = 0;
            uint buffer = 0;
            int codeSize = MinCodeSize + 1, next = EndCode + 1;
            var keys = new int[TableSize];
            var codes = new short[TableSize];
            Array.Fill(keys, -1);

            void PutByte(byte value)
            {
                block[blockLength++] = value;
                if (blockLength < block.Length) return;
                output.WriteByte((byte)blockLength);
                output.Write(block, 0, blockLength);
                blockLength = 0;
            }

            void Emit(int code)
            {
                buffer |= (uint)code << bits;
                bits += codeSize;
                while (bits >= 8)
                {
                    PutByte((byte)buffer);
                    buffer >>= 8;
                    bits -= 8;
                }
            }

            Emit(ClearCode);
            if (indexes.Length > 0)
            {
                int prefix = indexes[0];
                for (int i = 1; i < indexes.Length; i++)
                {
                    int k = indexes[i];
                    int key = (prefix << 8) | k;
                    int slot = (int)(((uint)key * 2654435761u) >> 19);
                    while (keys[slot] != -1 && keys[slot] != key) slot = (slot + 1) & (TableSize - 1);
                    if (keys[slot] == key)
                    {
                        prefix = codes[slot];
                        continue;
                    }
                    Emit(prefix);
                    if (next < MaxCodes)
                    {
                        keys[slot] = key;
                        codes[slot] = (short)next;
                        if (next == 1 << codeSize && codeSize < 12) codeSize++;
                        next++;
                    }
                    else
                    {
                        Emit(ClearCode);
                        Array.Fill(keys, -1);
                        codeSize = MinCodeSize + 1;
                        next = EndCode + 1;
                    }
                    prefix = k;
                }
                Emit(prefix);
                if (next == 1 << codeSize && codeSize < 12) codeSize++; // 읽는 쪽은 여기서 폭을 늘린다.
            }
            Emit(EndCode);
            if (bits > 0) PutByte((byte)buffer);
            if (blockLength > 0)
            {
                output.WriteByte((byte)blockLength);
                output.Write(block, 0, blockLength);
            }
            output.WriteByte(0);
            return output.ToArray();
        }
    }
}
