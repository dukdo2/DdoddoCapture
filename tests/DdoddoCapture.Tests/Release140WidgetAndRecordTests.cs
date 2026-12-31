using System.Drawing;
using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

public sealed class Release140WidgetAndRecordTests
{
    [Fact]
    public void PickWindowsAt_PutsSmallLayeredWidgetAheadOfTaskbar()
    {
        var bar = new WindowInfo(new IntPtr(1), new Rectangle(0, 900, 1920, 180), "", "Shell_TrayWnd");
        var widget = new WindowInfo(new IntPtr(2), new Rectangle(800, 910, 808, 48), "tokens", "TokenTaskbarWidget");
        var app = new WindowInfo(new IntPtr(3), new Rectangle(700, 700, 1000, 400), "App", "Window");
        var picked = ScreenGrabber.PickWindowsAt([bar, app, widget], new Point(900, 920));
        Assert.Equal(widget, picked[0]);
        Assert.Equal(bar, picked[^1]);
    }

    [Fact]
    public void EvenRegion_AdjustsOddDimensionsAndStaysInsideVirtualScreen()
    {
        var screen = new Rectangle(-1920, 0, 3840, 1080);
        var adjusted = RecordingMath.EvenRegion(new Rectangle(1900, 100, 811, 501), screen);
        Assert.Equal(810, adjusted.Width);
        Assert.Equal(500, adjusted.Height);
        Assert.True(screen.Contains(adjusted));
    }

    [Fact]
    public void RecordingClock_ExcludesPausedTime()
    {
        var now = TimeSpan.Zero;
        var clock = new RecordingClock(() => now);
        clock.Start();
        now += TimeSpan.FromSeconds(3);
        clock.Pause();
        now += TimeSpan.FromSeconds(20);
        clock.Resume();
        now += TimeSpan.FromSeconds(2);
        Assert.Equal(TimeSpan.FromSeconds(5), clock.Elapsed);
    }

    [Fact]
    public void RecordingHotkey_DefaultsToSixAndCanBeCustomized()
    {
        var hotkeys = HotkeyConfig.CreateDefault();
        Assert.Equal(Keys.D6, hotkeys.Get(HotkeySlot.Recording));
        Assert.Equal(OverlayAction.Recording, hotkeys.Resolve(Keys.D6));
        hotkeys.Set(HotkeySlot.Recording, Keys.F8);
        Assert.Equal(OverlayAction.Recording, hotkeys.Resolve(Keys.F8));
    }

    [Fact]
    public void GifRecorder_WritesValidAnimatedGifAndReleasesFile()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".gif");
        try
        {
            using var recorder = new ScreenRecorder(new RecordingRequest(new Rectangle(0, 0, 64, 64), RecordingFormat.Gif, 12, path), new TestFrames(new Size(64, 64), 5));
            recorder.Start();
            Assert.True(recorder.Wait(TimeSpan.FromSeconds(10)));
            Assert.Equal(path, recorder.Result?.Path);
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length > 100);
            Assert.Equal("GIF89a", System.Text.Encoding.ASCII.GetString(bytes, 0, 6));
            File.Delete(path);
            Assert.False(File.Exists(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Mp4Recorder_WritesValidMp4AndReleasesFile()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mp4");
        try
        {
            using var recorder = new ScreenRecorder(new RecordingRequest(new Rectangle(0, 0, 64, 64), RecordingFormat.Mp4, 24, path), new TestFrames(new Size(64, 64), 5));
            recorder.Start();
            Assert.True(recorder.Wait(TimeSpan.FromSeconds(20)));
            Assert.Equal(path, recorder.Result?.Path);
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length > 100);
            Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(bytes, 4, 4));
            File.Delete(path);
            Assert.False(File.Exists(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private sealed class TestFrames(Size size, int count) : IFrameSource
    {
        private int _next;
        public Size Size => size;
        public bool TryCapture(Span<int> destination)
        {
            if (_next++ >= count) return false;
            destination.Fill(unchecked((int)(0xFF000000u | (uint)(_next * 0x19375))));
            return true;
        }
        public void Dispose() { }
    }
}
