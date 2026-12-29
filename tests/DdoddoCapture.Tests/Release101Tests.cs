using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

/// <summary>PNG 인코딩 횟수 카운터를 쓰는 시험은 다른 시험과 겹치지 않게 따로 돌린다.</summary>
[CollectionDefinition("Release101", DisableParallelization = true)]
public sealed class Release101Collection;

[Collection("Release101")]
public sealed class Release101Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ddc-spill-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static Bitmap Noise(int w, int h, int seed)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var rnd = new Random(seed);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var row = new byte[data.Stride];
        for (int y = 0; y < h; y++)
        {
            rnd.NextBytes(row);
            for (int x = 3; x < row.Length; x += 4) row[x] = 255;
            Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
        }
        bmp.UnlockBits(data);
        return bmp;
    }

    private static Bitmap Solid(int w, int h, Color color)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(color);
        return bmp;
    }

    private int SpillFileCount => Directory.Exists(_dir) ? Directory.GetFiles(_dir, "*.png").Length : 0;

    // ── 디스크 스필 ──

    [Fact]
    public void Store_KeepsOnlyNewestFiveInMemory_AndSpillsTheRest()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        for (int i = 0; i < 8; i++)
        {
            using var bmp = Noise(80, 60, i);
            store.Add(bmp, CaptureKind.Region, DateTime.Now);
        }
        Assert.Equal(8, store.Count);
        for (int i = 0; i < 8; i++)
            Assert.Equal(i < CaptureHistoryStore.RamKeepCount, store.Items[i].IsInMemory);
        Assert.Equal(3, SpillFileCount);
        Assert.All(store.Items.Skip(5), item => Assert.True(File.Exists(item.SpillPath)));
        Assert.All(store.Items.Skip(5), item => Assert.StartsWith(_dir, item.SpillPath));
    }

    [Fact]
    public void SpilledItem_StillLoadsSavesAndReportsSize()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        using var first = Solid(40, 30, Color.FromArgb(255, 10, 200, 30));
        var oldest = store.Add(first, CaptureKind.Region, DateTime.Now);
        int sizeBefore = oldest.PngBytes;
        for (int i = 0; i < 6; i++)
        {
            using var bmp = Noise(40, 30, i);
            store.Add(bmp, CaptureKind.Window, DateTime.Now);
        }
        Assert.False(oldest.IsInMemory);
        Assert.Equal(sizeBefore, oldest.PngBytes);

        using (var loaded = oldest.LoadImage())
        {
            Assert.Equal(new Size(40, 30), loaded.Size);
            Assert.Equal(Color.FromArgb(255, 10, 200, 30).ToArgb(), loaded.GetPixel(20, 15).ToArgb());
        }
        var target = Path.Combine(_dir, "out", "saved.png");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        oldest.SaveTo(target);
        using var reopened = new Bitmap(target);
        Assert.Equal(new Size(40, 30), reopened.Size);
    }

    [Fact]
    public void HundredCaptures_KeepRamPngBytesNearFiveItems()
    {
        using var store = new CaptureHistoryStore(100, _dir);
        for (int i = 0; i < 100; i++)
        {
            using var bmp = Noise(320, 200, i);
            store.Add(bmp, CaptureKind.Region, DateTime.Now);
        }
        Assert.Equal(100, store.Count);
        Assert.Equal(CaptureHistoryStore.RamKeepCount, store.Items.Count(i => i.IsInMemory));
        Assert.Equal(95, SpillFileCount);
        long ramBytes = store.Items.Where(i => i.IsInMemory).Sum(i => (long)i.PngBytes);
        long totalBytes = store.Items.Sum(i => (long)i.PngBytes);
        Assert.True(ramBytes * 10 < totalBytes, $"RAM {ramBytes} / 전체 {totalBytes}");
    }

    [Fact]
    public void RemovingItems_DeletesTheirCacheFiles()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        for (int i = 0; i < 9; i++)
        {
            using var bmp = Noise(30, 30, i);
            store.Add(bmp, CaptureKind.Region, DateTime.Now);
        }
        Assert.Equal(4, SpillFileCount);

        var spilled = store.Items[6];
        var path = spilled.SpillPath!;
        Assert.True(store.Remove(spilled));
        Assert.False(File.Exists(path));
        Assert.Equal(3, SpillFileCount);

        store.RemoveRange(store.Items.Skip(5).ToList());
        Assert.Equal(0, SpillFileCount);
    }

    [Fact]
    public void Resize_AndClear_AndDispose_CleanUpCacheFiles()
    {
        var store = new CaptureHistoryStore(20, _dir);
        for (int i = 0; i < 12; i++)
        {
            using var bmp = Noise(30, 30, i);
            store.Add(bmp, CaptureKind.Region, DateTime.Now);
        }
        Assert.Equal(7, SpillFileCount);
        store.Resize(8); // 오래된 4장이 지워진다.
        Assert.Equal(3, SpillFileCount);
        store.Clear();
        Assert.Equal(0, SpillFileCount);
        for (int i = 0; i < 7; i++)
        {
            using var bmp = Noise(30, 30, i);
            store.Add(bmp, CaptureKind.Region, DateTime.Now);
        }
        Assert.Equal(2, SpillFileCount);
        store.Dispose();
        Assert.Equal(0, SpillFileCount);
    }

    [Fact]
    public void TrimmedItems_NeverLeaveCacheFilesBehind()
    {
        using var store = new CaptureHistoryStore(6, _dir);
        for (int i = 0; i < 15; i++)
        {
            using var bmp = Noise(30, 30, i);
            store.Add(bmp, CaptureKind.Region, DateTime.Now);
        }
        Assert.Equal(6, store.Count);
        Assert.Equal(1, SpillFileCount);
    }

    [Fact]
    public void DisposedSpilledItem_CannotBeReadAgain()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        for (int i = 0; i < 7; i++)
        {
            using var bmp = Noise(30, 30, i);
            store.Add(bmp, CaptureKind.Region, DateTime.Now);
        }
        var item = store.Items[6];
        store.Remove(item);
        Assert.Throws<ObjectDisposedException>(() => item.ReadPng());
    }

    [Fact]
    public void CleanSpillDirectory_RemovesLeftoverPngFilesOnly()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "old1.png"), "x");
        File.WriteAllText(Path.Combine(_dir, "old2.png"), "x");
        File.WriteAllText(Path.Combine(_dir, "keep.txt"), "x");
        CaptureHistoryStore.CleanSpillDirectory(_dir);
        Assert.Equal(0, SpillFileCount);
        Assert.True(File.Exists(Path.Combine(_dir, "keep.txt")));
        CaptureHistoryStore.CleanSpillDirectory(Path.Combine(_dir, "missing")); // 없는 폴더는 조용히 넘어간다.
    }

    [Fact]
    public void SpillDirectory_DefaultsToLocalAppData()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DdoddoCapture", "history");
        Assert.Equal(expected, AppSettings.HistorySpillDir);
    }

    // ── 단일 PNG 인코딩 ──

    [Fact]
    public void Add_WithEncodedPng_SharesBytesWithoutEncodingAgain()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        using var bmp = Noise(100, 80, 1);
        var png = PngCodec.Encode(bmp);
        int before = PngCodec.EncodeCount;
        var item = store.Add(bmp, CaptureKind.Region, DateTime.Now, null, png);
        Assert.Equal(before, PngCodec.EncodeCount);
        Assert.Same(png, item.ReadPng());
        Assert.Equal(png.Length, item.PngBytes);
    }

    [Fact]
    public void Add_WithoutPng_EncodesExactlyOnce()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        using var bmp = Noise(100, 80, 2);
        int before = PngCodec.EncodeCount;
        store.Add(bmp, CaptureKind.Region, DateTime.Now);
        Assert.Equal(before + 1, PngCodec.EncodeCount);
    }

    [Fact]
    public void AddEdited_ReusesEncodedPng()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        using var original = Noise(60, 40, 3);
        var first = store.Add(original, CaptureKind.Window, DateTime.Now);
        using var edited = Noise(60, 40, 4);
        var png = PngCodec.Encode(edited);
        int before = PngCodec.EncodeCount;
        var second = store.AddEdited(edited, first, png);
        Assert.Equal(before, PngCodec.EncodeCount);
        Assert.Equal(CaptureKind.Window, second.Kind);
        Assert.Same(png, second.ReadPng());
    }

    [Fact]
    public void SharedPng_WrittenToFile_MatchesTheHistoryCopy()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        using var bmp = Noise(50, 50, 5);
        var png = PngCodec.Encode(bmp);
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "capture.png");
        File.WriteAllBytes(file, png);
        var item = store.Add(bmp, CaptureKind.Region, DateTime.Now, file, png);
        Assert.Equal(File.ReadAllBytes(file), item.ReadPng());
    }

    // ── LoadImage ──

    [Fact]
    public void LoadImage_ReturnsArgbWithAlphaIntact()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        using var src = new Bitmap(10, 10, PixelFormat.Format32bppArgb);
        src.SetPixel(1, 1, Color.FromArgb(128, 200, 40, 90));
        src.SetPixel(2, 2, Color.FromArgb(0, 0, 0, 0));
        src.SetPixel(3, 3, Color.FromArgb(255, 1, 2, 3));
        var item = store.Add(src, CaptureKind.Freeform, DateTime.Now);
        using var loaded = item.LoadImage();
        Assert.Equal(PixelFormat.Format32bppArgb, loaded.PixelFormat);
        Assert.Equal(Color.FromArgb(128, 200, 40, 90).ToArgb(), loaded.GetPixel(1, 1).ToArgb());
        Assert.Equal(0, loaded.GetPixel(2, 2).A);
        Assert.Equal(Color.FromArgb(255, 1, 2, 3).ToArgb(), loaded.GetPixel(3, 3).ToArgb());
    }

    [Fact]
    public void LoadImage_CanBeCalledRepeatedlyAndCloned()
    {
        using var store = new CaptureHistoryStore(20, _dir);
        using var src = Solid(64, 48, Color.CornflowerBlue);
        var item = store.Add(src, CaptureKind.Region, DateTime.Now);
        using var a = item.LoadImage();
        using var b = item.LoadImage();
        using var clone = (Bitmap)a.Clone();
        Assert.Equal(a.GetPixel(5, 5), b.GetPixel(5, 5));
        Assert.Equal(a.GetPixel(5, 5), clone.GetPixel(5, 5));
        Assert.NotSame(a, b);
    }

    // ── 키보드 훅 ──

    [Fact]
    public void IsRelevantKey_OnlyTriggerWhenNoOverlay()
    {
        var config = new HotkeyConfig();
        Assert.True(KeyboardHook.IsRelevantKey(config, (int)Keys.PrintScreen, false));
        Assert.False(KeyboardHook.IsRelevantKey(config, (int)Keys.A, false));
        Assert.False(KeyboardHook.IsRelevantKey(config, (int)Keys.Escape, false));
        Assert.False(KeyboardHook.IsRelevantKey(config, (int)Keys.Left, false));
    }

    [Fact]
    public void IsRelevantKey_OverlayAddsItsKeysAndArrows()
    {
        var config = new HotkeyConfig();
        Assert.True(KeyboardHook.IsRelevantKey(config, (int)Keys.Escape, true));
        Assert.True(KeyboardHook.IsRelevantKey(config, (int)Keys.D1, true));
        Assert.True(KeyboardHook.IsRelevantKey(config, (int)Keys.Tab, true));
        Assert.True(KeyboardHook.IsRelevantKey(config, (int)Keys.Down, true));
        Assert.False(KeyboardHook.IsRelevantKey(config, (int)Keys.A, true));
        Assert.False(KeyboardHook.IsRelevantKey(config, (int)Keys.Space, true));
    }

    [Fact]
    public void IsRelevantKey_FollowsCustomTrigger()
    {
        var config = new HotkeyConfig { Trigger = Keys.F9 | Keys.Control };
        Assert.True(KeyboardHook.IsRelevantKey(config, (int)Keys.F9, false));
        Assert.False(KeyboardHook.IsRelevantKey(config, (int)Keys.PrintScreen, false));
    }

    [Fact]
    public void Hook_PassesUnrelatedKeysThroughReadingOnlyTheKeyCode()
    {
        using var invoker = new Control();
        using var hook = new KeyboardHook(invoker) { Hotkeys = new HotkeyConfig() };
        bool fired = false;
        hook.TriggerPressed += _ => fired = true;
        // 키 코드 4바이트만 있는 버퍼를 준다. 구조체 전체(24바이트)를 읽으려 하면 이 시험이 깨질 수 있다.
        var buffer = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.WriteInt32(buffer, (int)Keys.A);
            var result = hook.HandleKey(0, (IntPtr)0x100, buffer);
            Assert.NotEqual(1, (long)result); // 삼키지 않는다.
            Assert.False(fired);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [Fact]
    public void Hook_SwallowsPrintScreenRelease_AndIgnoresWhenSuspended()
    {
        using var invoker = new Control();
        using var hook = new KeyboardHook(invoker) { Hotkeys = new HotkeyConfig() };
        var buffer = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.WriteInt32(buffer, (int)Keys.PrintScreen);
            Assert.Equal(1, (long)hook.HandleKey(0, (IntPtr)0x101, buffer)); // WM_KEYUP
            hook.SuspendCapture = true;
            Assert.NotEqual(1, (long)hook.HandleKey(0, (IntPtr)0x101, buffer));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // ── 편집기 줌/팬 ──

    [Theory]
    [InlineData(0.25f, 0)]
    [InlineData(1f, 0)]
    [InlineData(3f, 0)]
    public void VisibleSource_WholeCanvasCoversWholeViewAtAnyZoom(float zoom, int offset)
    {
        var view = new Rectangle(offset, offset, 400, 300);
        var clip = new Rectangle(0, 0, (int)Math.Ceiling(view.Width * zoom), (int)Math.Ceiling(view.Height * zoom));
        Assert.Equal(view, AnnotationViewport.VisibleSource(clip, zoom, view));
    }

    [Fact]
    public void VisibleSource_ReturnsOnlyTheDirtyPartPlusMargin()
    {
        var view = new Rectangle(0, 0, 4000, 3000);
        var src = AnnotationViewport.VisibleSource(new Rectangle(200, 100, 400, 200), 2f, view, 2);
        Assert.Equal(Rectangle.FromLTRB(98, 48, 302, 152), src);
        Assert.True(src.Width * src.Height < view.Width * view.Height / 100);
    }

    [Fact]
    public void VisibleSource_OffsetsByCropViewAndStaysInsideIt()
    {
        var view = new Rectangle(500, 300, 1000, 800);
        var src = AnnotationViewport.VisibleSource(new Rectangle(0, 0, 100, 50), 1f, view, 2);
        Assert.Equal(new Rectangle(500, 300, 102, 52), src);
        var far = AnnotationViewport.VisibleSource(new Rectangle(900, 700, 500, 500), 1f, view, 2);
        Assert.Equal(1500, far.Right);
        Assert.Equal(1100, far.Bottom);
    }

    [Fact]
    public void VisibleSource_EmptyClipOrOutsideViewIsEmpty()
    {
        var view = new Rectangle(0, 0, 100, 100);
        Assert.True(AnnotationViewport.VisibleSource(Rectangle.Empty, 1f, view).IsEmpty);
        Assert.True(AnnotationViewport.VisibleSource(new Rectangle(5000, 5000, 10, 10), 1f, view).IsEmpty);
    }

    [Theory]
    [InlineData(true, 0.5f, InterpolationMode.Bilinear)]
    [InlineData(true, 3f, InterpolationMode.Bilinear)]
    [InlineData(false, 1f, InterpolationMode.HighQualityBicubic)]
    [InlineData(false, 0.5f, InterpolationMode.HighQualityBicubic)]
    [InlineData(false, 3f, InterpolationMode.HighQualityBilinear)]
    public void PickInterpolation_FastWhileMovingAndSharpWhenStill(bool interacting, float zoom, InterpolationMode expected)
        => Assert.Equal(expected, AnnotationViewport.PickInterpolation(interacting, zoom));

    // ── 캡처 화면 ──

    [Fact]
    public void ReadPixel_MatchesGetPixelAndClampsOutOfRange()
    {
        using var bmp = Noise(30, 20, 9);
        foreach (var (x, y) in new[] { (0, 0), (29, 19), (7, 11), (15, 3) })
            Assert.Equal(bmp.GetPixel(x, y).ToArgb(), OverlayForm.ReadPixel(bmp, x, y).ToArgb());
        Assert.Equal(bmp.GetPixel(0, 0).ToArgb(), OverlayForm.ReadPixel(bmp, -50, -50).ToArgb());
        Assert.Equal(bmp.GetPixel(29, 19).ToArgb(), OverlayForm.ReadPixel(bmp, 500, 500).ToArgb());
    }

    [Fact]
    public void ReadPixel_WorksOnOpaque24BitImages()
    {
        using var bmp = new Bitmap(10, 10, PixelFormat.Format24bppRgb);
        bmp.SetPixel(4, 4, Color.FromArgb(12, 34, 56));
        var px = OverlayForm.ReadPixel(bmp, 4, 4);
        Assert.Equal((12, 34, 56), (px.R, px.G, px.B));
    }
}

/// <summary>창을 실제로 띄워 그리기 경로가 예외 없이 도는지 확인한다.</summary>
[Collection("Release101")]
public sealed class Release101WindowTests
{
    private static void RunSta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private static void Pump(Form form)
    {
        form.Show();
        for (int i = 0; i < 5; i++) { Application.DoEvents(); Thread.Sleep(20); }
    }

    [Fact]
    public void AnnotationForm_PaintsLargeImageAtSeveralZoomLevels()
    {
        RunSta(() =>
        {
            using var big = new Bitmap(3000, 2000, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(big)) g.Clear(Color.SteelBlue);
            using var form = new AnnotationForm(big, "dark");
            Pump(form);
            var zoomAt = typeof(AnnotationForm).GetMethod("ZoomAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            foreach (var z in new[] { 1f, 2.5f, 0.5f, 4f })
            {
                zoomAt.Invoke(form, [z, new Point(100, 100)]);
                for (int i = 0; i < 3; i++) { Application.DoEvents(); Thread.Sleep(15); }
            }
            Thread.Sleep(250); // 멈춘 뒤 고품질로 다시 그리는 시간
            Application.DoEvents();

            // 실제로 이미지가 그려지는지 캔버스를 비트맵으로 떠서 확인한다.
            var canvas = (Control)typeof(AnnotationForm).GetField("_canvas", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(form)!;
            using var shot = new Bitmap(Math.Min(canvas.Width, 600), Math.Min(canvas.Height, 400));
            canvas.DrawToBitmap(shot, new Rectangle(Point.Empty, shot.Size));
            var px = shot.GetPixel(shot.Width / 2, shot.Height / 2);
            Assert.True(Math.Abs(px.R - Color.SteelBlue.R) < 6 && Math.Abs(px.G - Color.SteelBlue.G) < 6 && Math.Abs(px.B - Color.SteelBlue.B) < 6, $"캔버스 색 {px}");
            form.Close();
        });
    }

    [Fact]
    public void HistoryForm_ShowsSpilledItemsAndDisposesCleanly()
    {
        RunSta(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "ddc-form-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var store = new CaptureHistoryStore(30, dir);
                for (int i = 0; i < 9; i++)
                {
                    using var bmp = new Bitmap(320, 200, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(255, i * 20, 100, 200));
                    store.Add(bmp, CaptureKind.Region, DateTime.Now);
                }
                using var form = new HistoryForm(store, new AppSettings { ThemeMode = "light" }, () => { }, () => { }, () => { }, _ => { });
                Pump(form);
                var select = typeof(HistoryForm).GetMethod("SelectOnly", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                select.Invoke(form, [8]); // 디스크로 내려간 가장 오래된 항목의 미리보기
                Application.DoEvents();
                form.Close();
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });
    }
}
