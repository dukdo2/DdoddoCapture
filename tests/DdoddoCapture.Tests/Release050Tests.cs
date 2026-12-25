using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

public sealed class ScreenshotCommandTests
{
    [Fact]
    public void TryGetOutputPath_AcceptsOnlyTheDedicatedTwoArgumentCommand()
    {
        Assert.True(ScreenshotCommand.TryGetOutputPath(["--capture-screenshot", "docs/screenshot.png"], out var path));
        Assert.Equal("docs/screenshot.png", path);
        Assert.False(ScreenshotCommand.TryGetOutputPath(["--selftest", "capture.png"], out _));
        Assert.False(ScreenshotCommand.TryGetOutputPath(["--capture-screenshot"], out _));
        Assert.False(ScreenshotCommand.TryGetOutputPath(["--capture-screenshot", "", "extra"], out _));
    }
}

public sealed class HotkeyConfigTests
{
    [Fact]
    public void Defaults_AreSimplifiedSevenKeys()
    {
        var c = new HotkeyConfig();
        Assert.Equal(Keys.PrintScreen, c.Trigger);
        Assert.Equal(Keys.D1, c.Free);
        Assert.Equal(Keys.D2, c.Window);
        Assert.Equal(Keys.D3, c.Full);
        Assert.Equal(Keys.D4, c.Monitor);
        Assert.Equal(Keys.Tab, c.ToggleShape);
        Assert.Equal(Keys.Escape, c.Cancel);
        Assert.Empty(c.FindDuplicates());
    }

    [Theory]
    [InlineData(Keys.PrintScreen, "PrtSc")]
    [InlineData(Keys.PrintScreen | Keys.Control, "Ctrl+PrtSc")]
    [InlineData(Keys.S | Keys.Control | Keys.Alt | Keys.Shift, "Ctrl+Alt+Shift+S")]
    [InlineData(Keys.D1, "1")]
    [InlineData(Keys.NumPad4, "Num4")]
    [InlineData(Keys.Tab, "Tab")]
    [InlineData(Keys.Escape, "Esc")]
    [InlineData(Keys.F9, "F9")]
    [InlineData(Keys.None, "없음")]
    public void Format_ShowsReadableKeyNames(Keys keys, string expected)
        => Assert.Equal(expected, HotkeyConfig.Format(keys));

    [Fact]
    public void OverlayKeys_ResolveToActions_AndOldKeysAreGone()
    {
        var c = new HotkeyConfig();
        Assert.Equal(OverlayAction.Free, c.Resolve(Keys.D1));
        Assert.Equal(OverlayAction.Window, c.Resolve(Keys.D2));
        Assert.Equal(OverlayAction.Full, c.Resolve(Keys.D3));
        Assert.Equal(OverlayAction.Monitor, c.Resolve(Keys.D4));
        Assert.Equal(OverlayAction.ToggleShape, c.Resolve(Keys.Tab));
        Assert.Equal(OverlayAction.Cancel, c.Resolve(Keys.Escape));
        foreach (var old in new[] { Keys.M, Keys.F, Keys.W, Keys.Space, Keys.Enter })
            Assert.Equal(OverlayAction.None, c.Resolve(old));
    }

    [Fact]
    public void NumPad_WorksOnlyWhileDefaultDigitsAreBound()
    {
        var c = new HotkeyConfig();
        Assert.Equal(OverlayAction.Free, c.Resolve(Keys.NumPad1));
        Assert.Equal(OverlayAction.Monitor, c.Resolve(Keys.NumPad4));
        c.Free = Keys.Q;
        Assert.Equal(OverlayAction.None, c.Resolve(Keys.NumPad1));
        Assert.Equal(OverlayAction.Free, c.Resolve(Keys.Q));
    }

    [Fact]
    public void FindConflict_DetectsDuplicatesIncludingNumPadAlias()
    {
        var c = new HotkeyConfig();
        Assert.Equal(HotkeySlot.Free, c.FindConflict(HotkeySlot.Window, Keys.D1));
        Assert.Equal(HotkeySlot.Monitor, c.FindConflict(HotkeySlot.Full, Keys.NumPad4));
        Assert.Null(c.FindConflict(HotkeySlot.Window, Keys.Q));
        Assert.Null(c.FindConflict(HotkeySlot.Window, Keys.D2));
        c.Trigger = Keys.F9;
        Assert.Equal(HotkeySlot.Trigger, c.FindConflict(HotkeySlot.Cancel, Keys.F9));
    }

    [Fact]
    public void FindDuplicates_ListsPairs()
    {
        var c = new HotkeyConfig { Window = Keys.D1 };
        var dup = Assert.Single(c.FindDuplicates());
        Assert.Equal((HotkeySlot.Free, HotkeySlot.Window), dup);
    }

    [Theory]
    [InlineData(HotkeySlot.Trigger, Keys.PrintScreen, true)]
    [InlineData(HotkeySlot.Trigger, Keys.F9, true)]
    [InlineData(HotkeySlot.Trigger, Keys.S | Keys.Control | Keys.Alt, true)]
    [InlineData(HotkeySlot.Trigger, Keys.A, false)]
    [InlineData(HotkeySlot.Trigger, Keys.A | Keys.Shift, false)]
    [InlineData(HotkeySlot.Trigger, Keys.ControlKey, false)]
    [InlineData(HotkeySlot.Free, Keys.Q, true)]
    [InlineData(HotkeySlot.Free, Keys.Q | Keys.Control, false)]
    [InlineData(HotkeySlot.Free, Keys.Left, false)]
    [InlineData(HotkeySlot.Cancel, Keys.None, false)]
    public void Validate_AcceptsOnlyUsableKeys(HotkeySlot slot, Keys keys, bool valid)
        => Assert.Equal(valid, HotkeyConfig.Validate(slot, keys) == null);

    [Fact]
    public void Normalize_RestoresInvalidAndDuplicatedKeys()
    {
        var c = new HotkeyConfig { Trigger = Keys.A, Free = Keys.D2, Window = Keys.D2, Cancel = Keys.None };
        c.Normalize();
        Assert.Equal(Keys.PrintScreen, c.Trigger);
        Assert.Equal(Keys.Escape, c.Cancel);
        Assert.Empty(c.FindDuplicates());
    }

    [Fact]
    public void ResetToDefault_RestoresAllSlots()
    {
        var c = new HotkeyConfig { Trigger = Keys.F9, Free = Keys.Q, ToggleShape = Keys.R };
        c.ResetToDefault();
        foreach (var slot in HotkeyConfig.AllSlots) Assert.Equal(HotkeyConfig.DefaultFor(slot), c.Get(slot));
    }

    [Fact]
    public void MatchesTrigger_PlainPrintScreenAcceptsAnyModifier_CustomRequiresExactModifiers()
    {
        Assert.True(HotkeyConfig.MatchesTrigger(Keys.PrintScreen, Keys.PrintScreen, Keys.Control));
        Assert.True(HotkeyConfig.MatchesTrigger(Keys.PrintScreen, Keys.PrintScreen, Keys.None));
        Assert.False(HotkeyConfig.MatchesTrigger(Keys.PrintScreen, Keys.Pause, Keys.None));
        var custom = Keys.S | Keys.Control | Keys.Alt;
        Assert.True(HotkeyConfig.MatchesTrigger(custom, Keys.S, Keys.Control | Keys.Alt));
        Assert.False(HotkeyConfig.MatchesTrigger(custom, Keys.S, Keys.Control));
        Assert.False(HotkeyConfig.MatchesTrigger(custom, Keys.S, Keys.Control | Keys.Alt | Keys.Shift));
        Assert.False(HotkeyConfig.MatchesTrigger(Keys.F9, Keys.F9, Keys.Control));
    }
}

public sealed class SettingsRoundTripTests
{
    [Fact]
    public void AppSettings_RoundTripsHotkeysAndHistoryCount()
    {
        var settings = new AppSettings { MaxHistoryCount = 42 };
        settings.Hotkeys.Trigger = Keys.F9 | Keys.Control;
        settings.Hotkeys.Free = Keys.Q;
        var json = JsonSerializer.Serialize(settings);
        var loaded = JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.Equal(42, loaded.MaxHistoryCount);
        Assert.Equal(Keys.F9 | Keys.Control, loaded.Hotkeys.Trigger);
        Assert.Equal(Keys.Q, loaded.Hotkeys.Free);
        Assert.Equal(Keys.Tab, loaded.Hotkeys.ToggleShape);
    }

    [Fact]
    public void AppSettings_DefaultsToTwentyAndOldFilesStillLoad()
    {
        Assert.Equal(20, new AppSettings().MaxHistoryCount);
        var old = JsonSerializer.Deserialize<AppSettings>("{\"AutoSave\":false}")!;
        Assert.Equal(20, old.MaxHistoryCount);
        Assert.Equal(Keys.PrintScreen, old.Hotkeys.Trigger);
    }

    [Theory]
    [InlineData(-5, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(20, 20)]
    [InlineData(100, 100)]
    [InlineData(250, 100)]
    public void NormalizeMaxHistoryCount_ClampsToOneAndHundred(int input, int expected)
        => Assert.Equal(expected, AppSettings.NormalizeMaxHistoryCount(input));
}

public sealed class CaptureHistoryStoreTests
{
    private static Bitmap MakeImage(int w, int h, Color color)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(color);
        return bmp;
    }

    private static void AddN(CaptureHistoryStore store, int n, int start = 0)
    {
        for (int i = start; i < start + n; i++)
        {
            using var img = MakeImage(20 + i, 10, Color.FromArgb(255, i % 256, 0, 0));
            store.Add(img, CaptureKind.Region, new DateTime(2026, 12, 20, 10, 0, i % 60));
        }
    }

    [Fact]
    public void Add_InsertsNewestFirst()
    {
        using var store = new CaptureHistoryStore(5);
        AddN(store, 3);
        Assert.Equal([22, 21, 20], store.Items.Select(i => i.Width).ToArray());
    }

    [Fact]
    public void Add_OverCapacity_DropsOldestAndDisposesThem()
    {
        using var store = new CaptureHistoryStore(3);
        AddN(store, 3);
        var oldest = store.Items[^1];
        AddN(store, 1, start: 3);
        Assert.Equal(3, store.Count);
        Assert.DoesNotContain(oldest, store.Items);
        Assert.Throws<ArgumentException>(() => _ = oldest.Thumbnail.Width); // 해제된 비트맵
        Assert.Equal(23, store.Items[0].Width);
    }

    [Fact]
    public void Resize_ShrinkRemovesOldestImmediately_GrowKeepsAll()
    {
        using var store = new CaptureHistoryStore(10);
        AddN(store, 6);
        store.Resize(2);
        Assert.Equal(2, store.Count);
        Assert.Equal([25, 24], store.Items.Select(i => i.Width).ToArray());
        store.Resize(50);
        Assert.Equal(2, store.Count);
        Assert.Equal(50, store.MaxCount);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(500, 100)]
    public void Constructor_NormalizesMaxCount(int input, int expected)
    {
        using var store = new CaptureHistoryStore(input);
        Assert.Equal(expected, store.MaxCount);
    }

    [Fact]
    public void LoadImage_RestoresIdenticalPixels()
    {
        using var store = new CaptureHistoryStore(5);
        using var src = MakeImage(30, 20, Color.FromArgb(200, 10, 120, 240));
        src.SetPixel(3, 4, Color.FromArgb(0, 0, 0, 0));
        var item = store.Add(src, CaptureKind.Freeform, DateTime.Now);
        using var restored = item.LoadImage();
        Assert.Equal(src.Size, restored.Size);
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
            {
                // 반투명 픽셀은 GDI+ 가 PNG 를 읽을 때 색 값이 1 안팎으로 달라질 수 있다. 투명도는 그대로여야 한다.
                var a = src.GetPixel(x, y);
                var b = restored.GetPixel(x, y);
                Assert.Equal(a.A, b.A);
                Assert.InRange(Math.Abs(a.R - b.R), 0, 2);
                Assert.InRange(Math.Abs(a.G - b.G), 0, 2);
                Assert.InRange(Math.Abs(a.B - b.B), 0, 2);
            }
        Assert.True(item.Thumbnail.Width <= CaptureHistoryItem.ThumbWidth && item.Thumbnail.Height <= CaptureHistoryItem.ThumbHeight);
    }

    [Fact]
    public void LoadImage_OpaquePixelsAreExact()
    {
        using var store = new CaptureHistoryStore(5);
        using var src = MakeImage(16, 16, Color.FromArgb(255, 12, 200, 99));
        src.SetPixel(5, 5, Color.FromArgb(255, 250, 1, 77));
        var item = store.Add(src, CaptureKind.Region, DateTime.Now);
        using var restored = item.LoadImage();
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                Assert.Equal(src.GetPixel(x, y).ToArgb(), restored.GetPixel(x, y).ToArgb());
    }

    [Fact]
    public void RemoveAndClear_RaiseChangedAndEmptyTheStore()
    {
        using var store = new CaptureHistoryStore(5);
        AddN(store, 3);
        int changes = 0;
        store.Changed += () => changes++;
        Assert.True(store.Remove(store.Items[1]));
        Assert.Equal(2, store.Count);
        store.Clear();
        Assert.Equal(0, store.Count);
        Assert.Equal(2, changes);
        store.Clear();
        Assert.Equal(2, changes); // 이미 비었으면 알리지 않는다.
    }

    [Fact]
    public void SaveTo_WritesTheStoredPng()
    {
        using var store = new CaptureHistoryStore(5);
        using var src = MakeImage(8, 8, Color.Green);
        var item = store.Add(src, CaptureKind.Window, DateTime.Now);
        var path = Path.Combine(Path.GetTempPath(), $"ddc_{Guid.NewGuid():N}.png");
        try
        {
            item.SaveTo(path);
            using var loaded = new Bitmap(path);
            Assert.Equal(new Size(8, 8), loaded.Size);
        }
        finally { File.Delete(path); }
    }
}

public sealed class HistoryMultiSelectTests
{
    private static Bitmap MakeImage(int w, Color color)
    {
        var bmp = new Bitmap(w, 10, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(color);
        return bmp;
    }

    private static CaptureHistoryStore StoreWith(int n)
    {
        var store = new CaptureHistoryStore(20);
        for (int i = 0; i < n; i++)
        {
            using var img = MakeImage(20 + i, Color.FromArgb(255, 10 * i, 0, 0));
            store.Add(img, CaptureKind.Region, new DateTime(2026, 12, 21, 9, 0, i));
        }
        return store;
    }

    [Fact]
    public void RemoveRange_RemovesAllAtOnce_RaisesChangedOnce_AndDisposes()
    {
        using var store = StoreWith(5);
        var targets = new[] { store.Items[0], store.Items[2], store.Items[4] };
        int changes = 0;
        store.Changed += () => changes++;
        Assert.Equal(3, store.RemoveRange(targets));
        Assert.Equal(2, store.Count);
        Assert.Equal(1, changes);
        Assert.Throws<ArgumentException>(() => _ = targets[0].Thumbnail.Width);
        Assert.Equal(0, store.RemoveRange(targets)); // 이미 지운 것은 무시
        Assert.Equal(1, changes);
    }

    [Fact]
    public void AddEdited_AddsNewestFirst_AndKeepsTheOriginal()
    {
        using var store = StoreWith(2);
        var original = store.Items[0];
        int originalId = original.Id;
        using var edited = MakeImage(77, Color.Blue);
        var added = store.AddEdited(edited, original);
        Assert.Equal(3, store.Count);
        Assert.Same(added, store.Items[0]);
        Assert.Equal(77, added.Width);
        Assert.Equal(original.Kind, added.Kind);
        Assert.Contains(store.Items, i => i.Id == originalId);
        Assert.Equal(21, original.Width); // 원본 그대로
        Assert.NotEqual(original.Id, added.Id);
    }

    [Theory]
    [InlineData(3, 10, 1, 2)]   // 위로 굴리면 이전(위쪽) 사진
    [InlineData(3, 10, -1, 4)]  // 아래로 굴리면 다음 사진
    [InlineData(0, 10, 120, 0)] // 맨 위에서 멈춤
    [InlineData(9, 10, -120, 9)] // 맨 아래에서 멈춤
    [InlineData(-1, 10, -1, 0)]  // 선택이 없으면 첫 번째
    [InlineData(0, 0, 1, -1)]    // 빈 목록
    public void WheelTarget_MovesOneStepAndStopsAtEdges(int current, int count, int delta, int expected)
        => Assert.Equal(expected, BatchFiles.WheelTarget(current, count, delta));

    [Fact]
    public void RangeIndices_IncludesBothEnds_InEitherDirection()
    {
        Assert.Equal([2, 3, 4, 5], BatchFiles.RangeIndices(2, 5, 10));
        Assert.Equal([2, 3, 4, 5], BatchFiles.RangeIndices(5, 2, 10));
        Assert.Equal([7], BatchFiles.RangeIndices(7, 7, 10));
        Assert.Equal([0, 1, 2], BatchFiles.RangeIndices(-4, 2, 10)); // 범위 밖은 끝으로 맞춘다.
        Assert.Empty(BatchFiles.RangeIndices(0, 0, 0));
    }

    [Fact]
    public void ToggleIndex_AddsOrRemovesKeepingOrder()
    {
        Assert.Equal([1, 3, 6], BatchFiles.ToggleIndex([1, 6], 3));
        Assert.Equal([1, 6], BatchFiles.ToggleIndex([1, 3, 6], 3));
    }

    [Theory]
    [InlineData(2, 5, 2)]
    [InlineData(9, 5, 4)]
    [InlineData(0, 0, -1)]
    public void SelectionAfterRemoval_StaysInsideTheRemainingList(int first, int remaining, int expected)
        => Assert.Equal(expected, BatchFiles.SelectionAfterRemoval(first, remaining));

    [Fact]
    public void WriteForClipboard_CleansOldFiles_AndWritesNumberedPngsOldestFirst()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"ddc_batch_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "old.png"), "stale");
            using var store = StoreWith(3);
            var paths = BatchFiles.WriteForClipboard(store.Items, dir, t => $"cap_{t:HHmmss}");
            Assert.Equal(3, paths.Count);
            Assert.False(File.Exists(Path.Combine(dir, "old.png")));
            Assert.All(paths, p => Assert.True(File.Exists(p)));
            Assert.StartsWith("01_cap_090000", Path.GetFileName(paths[0])); // 가장 오래된 것이 01
            Assert.StartsWith("03_cap_090002", Path.GetFileName(paths[2]));
            using var first = new Bitmap(paths[0]);
            Assert.Equal(20, first.Width);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void SaveAll_AvoidsOverwritingExistingFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"ddc_save_{Guid.NewGuid():N}");
        try
        {
            using var store = StoreWith(2);
            // 같은 시각 이름을 쓰는 두 장도 서로 덮어쓰지 않는다.
            var paths = BatchFiles.SaveAll(store.Items, dir, _ => "same");
            Assert.Equal(2, paths.Distinct().Count());
            Assert.All(paths, p => Assert.True(File.Exists(p)));
            var again = BatchFiles.SaveAll(store.Items, dir, _ => "same");
            Assert.Empty(again.Intersect(paths));
            Assert.Equal(4, Directory.GetFiles(dir, "*.png").Length);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}

public sealed class TriggerPolicyForCustomKeyTests
{
    [Theory]
    [InlineData(Keys.F9, Keys.None)]
    [InlineData(Keys.S | Keys.Control | Keys.Alt, Keys.Control | Keys.Alt)]
    [InlineData(Keys.PrintScreen | Keys.Control, Keys.Control)]
    public void CustomTrigger_AlwaysOpensOptionPopup(Keys trigger, Keys held)
    {
        var d = CaptureTriggerPolicy.ResolveTrigger(trigger, held, CaptureMode.Full);
        Assert.False(d.InstantFull);
        Assert.Equal(CaptureMode.Free, d.OverlayMode);
    }

    [Fact]
    public void PlainPrintScreen_AlwaysOpensPopup_AndModifiersStillQuickCapture()
    {
        var plain = CaptureTriggerPolicy.ResolveTrigger(Keys.PrintScreen, Keys.None, CaptureMode.Window);
        Assert.False(plain.InstantFull);
        Assert.Equal(CaptureMode.Window, plain.OverlayMode);
        Assert.True(CaptureTriggerPolicy.ResolveTrigger(Keys.PrintScreen, Keys.Control, CaptureMode.Free).InstantFull);
    }
}
