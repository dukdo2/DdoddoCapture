using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

/// <summary>v1.1.0: 창 캡처 필터(모든 보이는 창)와 1-24px 선 굵기.</summary>
public sealed class Release110Tests
{
    private static readonly Rectangle Screen = new(0, 0, 1920, 1080);
    private static readonly Rectangle Normal = new(100, 100, 800, 600);

    private static bool Include(int ex = 0, byte? alpha = null, string cls = "Chrome_WidgetWin_1", Rectangle? bounds = null,
        bool visible = true, bool iconic = false, bool cloaked = false, bool own = false)
        => ScreenGrabber.ShouldIncludeWindow(visible, iconic, cloaked, ex, alpha, cls, bounds ?? Normal, Screen, own);

    // ── 창 캡처 필터 ──

    [Fact]
    public void PlainWindow_IsIncluded() => Assert.True(Include());

    [Theory]
    [InlineData("Chrome_WidgetWin_1")] // Hatch 같은 Electron/Chrome 도구형 앱
    [InlineData("Shell_TrayWnd")]      // 작업 표시줄
    [InlineData("WindowsForms10.Window.8.app.0.1")] // 화면 고정 창(PinForm)
    public void ToolWindows_AreIncluded(string cls)
        => Assert.True(Include(ex: Native.WS_EX_TOOLWINDOW, cls: cls));

    [Fact]
    public void TopmostNoActivateAndNonLayeredTransparent_AreIncluded()
    {
        Assert.True(Include(ex: Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW));
        Assert.True(Include(ex: Native.WS_EX_TRANSPARENT)); // 레이어드가 아닌 투명 스타일은 제외하지 않는다.
    }

    [Fact]
    public void ClickThroughLayeredOverlay_IsExcluded()
        => Assert.False(Include(ex: Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT, cls: "SIBTranslucentLayer"));

    [Fact]
    public void LayeredOnly_IsIncludedUnlessFullyTransparent()
    {
        Assert.True(Include(ex: Native.WS_EX_LAYERED));
        Assert.True(Include(ex: Native.WS_EX_LAYERED, alpha: 255));
        Assert.True(Include(ex: Native.WS_EX_LAYERED, alpha: 1));
        Assert.False(Include(ex: Native.WS_EX_LAYERED, alpha: 0));
        Assert.True(Include(ex: 0, alpha: 0)); // 레이어드가 아니면 알파값은 의미가 없다.
    }

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    [InlineData("EdgeUiInputTopWndClass")]
    [InlineData("DummyDwmListenerWindow")]
    [InlineData("progman")]
    public void DesktopAndGhostClasses_AreExcluded(string cls) => Assert.False(Include(cls: cls));

    [Fact]
    public void HiddenMinimizedCloaked_AreExcluded()
    {
        Assert.False(Include(visible: false));
        Assert.False(Include(iconic: true));
        Assert.False(Include(cloaked: true));
    }

    [Fact]
    public void OwnOverlayAndToast_AreExcluded_ButOtherOwnWindowsAreIncluded()
    {
        Assert.False(Include(own: true));
        // 보관함·편집·설정·고정 창은 own=false 로 들어오므로 모두 포함된다.
        Assert.True(Include(own: false, cls: "WindowsForms10.Window.8.app.0.2"));
    }

    [Theory]
    [InlineData(7, 300)]
    [InlineData(300, 7)]
    [InlineData(0, 0)]
    public void TinyWindows_AreExcluded(int w, int h) => Assert.False(Include(bounds: new Rectangle(100, 100, w, h)));

    [Fact]
    public void EightPixelWindow_IsIncluded() => Assert.True(Include(bounds: new Rectangle(100, 100, 8, 8)));

    [Fact]
    public void OffScreenWindows_AreExcluded()
    {
        Assert.False(Include(bounds: new Rectangle(5000, 100, 400, 300)));
        Assert.False(Include(bounds: new Rectangle(-900, 100, 400, 300)));
        Assert.True(Include(bounds: new Rectangle(-200, 100, 400, 300))); // 일부만 걸쳐도 포함
        Assert.True(Include(bounds: new Rectangle(0, 1024, 1920, 56))); // 작업 표시줄
    }

    [Fact]
    public void ThreeDifferentToolWindowsStayInZOrder()
    {
        var windows = new[]
        {
            (Cls: "Chrome_WidgetWin_1", Bounds: new Rectangle(10, 10, 1008, 671)),
            (Cls: "Shell_TrayWnd", Bounds: new Rectangle(0, 1024, 1920, 56)),
            (Cls: "Progman", Bounds: Screen),
        };
        var kept = windows.Where(w => Include(ex: Native.WS_EX_TOOLWINDOW, cls: w.Cls, bounds: w.Bounds)).Select(w => w.Cls).ToList();
        Assert.Equal(["Chrome_WidgetWin_1", "Shell_TrayWnd"], kept);
    }

    [Fact]
    public void EnumerateWindows_RunsAgainstRealDesktopWithoutThrowing()
    {
        var list = ScreenGrabber.EnumerateWindows();
        Assert.All(list, w => Assert.True(w.Bounds.Width >= 8 && w.Bounds.Height >= 8));
    }

    [Theory]
    [InlineData("Hatch", "Chrome_WidgetWin_1", 1008, 671, "Hatch  1008 × 671")]
    [InlineData("", "Shell_TrayWnd", 3440, 56, "작업 표시줄  3440 × 56")]
    [InlineData("  ", "Shell_SecondaryTrayWnd", 1920, 48, "작업 표시줄  1920 × 48")]
    [InlineData("", "SomeWidget", 300, 200, "300 × 200")]
    [InlineData(null, null, 10, 20, "10 × 20")]
    public void WindowLabel_HandlesEmptyTitles(string? title, string? cls, int w, int h, string expected)
        => Assert.Equal(expected, OverlayForm.WindowLabel(title, cls, w, h));

    [Fact]
    public void WindowLabel_ShortensLongTitles()
    {
        var label = OverlayForm.WindowLabel(new string('가', 100), "X", 10, 10);
        Assert.StartsWith(new string('가', 39) + "…", label);
    }

    // ── 선 굵기 ──

    [Theory]
    [InlineData(0, 4)]
    [InlineData(-5, 4)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(12, 12)]
    [InlineData(24, 24)]
    [InlineData(25, 24)]
    [InlineData(99, 24)]
    public void ClampStroke_KeepsOneToTwentyFour(int input, int expected)
        => Assert.Equal(expected, AnnotationModel.ClampStroke(input));

    [Fact]
    public void StrokePresets_StayCompatibleAndInsideRange()
    {
        Assert.Equal(1, AnnotationModel.MinStroke);
        Assert.Equal(24, AnnotationModel.MaxStroke);
        Assert.All(AnnotationModel.StrokeWidths, w => Assert.Equal(w, AnnotationModel.ClampStroke(w)));
    }

    [Fact]
    public void Annotation_StrokeWidth_FollowsFreeWidth()
    {
        Assert.Equal(1, new Annotation(AnnotationTool.Arrow, Point.Empty, new Point(5, 5), default, 1).StrokeWidth);
        Assert.Equal(13, new Annotation(AnnotationTool.Arrow, Point.Empty, new Point(5, 5), default, 13).StrokeWidth);
        Assert.Equal(24, new Annotation(AnnotationTool.Arrow, Point.Empty, new Point(5, 5), default, 80).StrokeWidth);
    }

    [Fact]
    public void BadgeAndTextSizes_GrowSmoothlyAndStopAtTwelve()
    {
        int prevBadge = 0, prevText = 0;
        for (int w = 1; w <= 24; w++)
        {
            int d = AnnotationModel.BadgeDiameter(w), t = AnnotationModel.TextPixelSize(w);
            Assert.InRange(d, 20, 64);
            Assert.InRange(t, 14, 36);
            Assert.True(d >= prevBadge && t >= prevText);
            prevBadge = d; prevText = t;
        }
        Assert.Equal(AnnotationModel.BadgeDiameter(12), AnnotationModel.BadgeDiameter(24));
        Assert.Equal(AnnotationModel.TextPixelSize(12), AnnotationModel.TextPixelSize(24));
        Assert.Equal(32, AnnotationModel.BadgeDiameter(0)); // 지정 안 함 = 보통
    }

    private static Bitmap White(int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        return bmp;
    }

    /// <summary>가로선(y = 가운데)을 가로로 가로질러 칠해진 세로 픽셀 수.</summary>
    private static int InkRows(Bitmap bmp, int x)
    {
        int rows = 0;
        for (int y = 0; y < bmp.Height; y++)
            if (bmp.GetPixel(x, y).ToArgb() != Color.White.ToArgb()) rows++;
        return rows;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(24)]
    public void Arrow_RendersAtRequestedThickness(int width)
    {
        using var src = White(200, 100);
        var item = new Annotation(AnnotationTool.Arrow, new Point(20, 50), new Point(180, 50), AnnotationModel.Palette[6], width);
        using var output = AnnotationRenderer.Render(src, [item]);
        int rows = InkRows(output, 60); // 화살촉에서 먼 곳
        Assert.InRange(rows, Math.Max(1, width - 1), width + 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(24)]
    public void Rectangle_RendersAtRequestedThickness(int width)
    {
        using var src = White(200, 160);
        var item = new Annotation(AnnotationTool.Rectangle, new Point(30, 40), new Point(170, 120), AnnotationModel.Palette[6], width);
        using var output = AnnotationRenderer.Render(src, [item]);
        // 위쪽 변을 세로로 훑어 가로 한가운데에서 칠해진 픽셀 수를 센다(아래쪽 변과 겹치지 않는 윗부분만).
        int rows = 0;
        for (int y = 0; y < 80; y++)
            if (output.GetPixel(100, y).ToArgb() != Color.White.ToArgb()) rows++;
        Assert.InRange(rows, Math.Max(1, width - 1), width + 3);
        Assert.Equal(Color.White.ToArgb(), output.GetPixel(100, 80).ToArgb()); // 안쪽은 비어 있다.
    }

    [Fact]
    public void ThickerStroke_PaintsMoreInk()
    {
        int Ink(int width)
        {
            using var src = White(120, 80);
            using var output = AnnotationRenderer.Render(src,
                [new Annotation(AnnotationTool.Rectangle, new Point(20, 20), new Point(100, 60), AnnotationModel.Palette[0], width)]);
            int count = 0;
            for (int y = 0; y < output.Height; y++)
                for (int x = 0; x < output.Width; x++)
                    if (output.GetPixel(x, y).ToArgb() != Color.White.ToArgb()) count++;
            return count;
        }
        Assert.True(Ink(1) < Ink(3));
        Assert.True(Ink(3) < Ink(12));
        Assert.True(Ink(12) < Ink(24));
    }

    // ── 편집 창 ──

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void AnnotationForm_BracketKeysStepStrokeAndReportIt(string theme)
    {
        using var image = White(300, 200);
        var reported = new List<int>();
        using var form = new AnnotationForm(image, theme, 30) { StrokeWidthChanged = reported.Add };
        var key = typeof(AnnotationForm).GetMethod("OnEditorKeyDown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var field = typeof(AnnotationForm).GetField("_strokeWidth", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.Equal(24, field.GetValue(form)); // 시작 굵기도 1-24 로 맞춘다.

        void Press(Keys k) => key.Invoke(form, [form, new KeyEventArgs(k)]);
        Press(Keys.Oem6);                       // ] 는 24 에서 더 커지지 않는다.
        Assert.Equal(24, field.GetValue(form));
        Assert.Empty(reported);
        Press(Keys.OemOpenBrackets);            // [
        Press(Keys.OemOpenBrackets);
        Assert.Equal(22, field.GetValue(form));
        Assert.Equal([23, 22], reported);
        Press(Keys.Oem6);
        Assert.Equal(23, field.GetValue(form));
        for (int i = 0; i < 40; i++) Press(Keys.OemOpenBrackets);
        Assert.Equal(1, field.GetValue(form)); // 1px 아래로 내려가거나 4px 로 튀지 않는다. // 1px 아래로 내려가지 않는다.
    }

    // ── 설정 ──

    [Fact]
    public void AnnotationStrokeWidth_DefaultsToFour() => Assert.Equal(4, new AppSettings().AnnotationStrokeWidth);

    [Theory]
    [InlineData(0, 4)]
    [InlineData(-3, 4)]
    [InlineData(1, 1)]
    [InlineData(9, 9)]
    [InlineData(24, 24)]
    [InlineData(500, 24)]
    public void NormalizeStrokeWidth_FixesOutOfRange(int input, int expected)
        => Assert.Equal(expected, AppSettings.NormalizeStrokeWidth(input));

    [Fact]
    public void AnnotationStrokeWidth_SurvivesJsonRoundTrip()
    {
        var settings = new AppSettings { AnnotationStrokeWidth = 17 };
        var json = JsonSerializer.Serialize(settings);
        Assert.Contains("\"AnnotationStrokeWidth\":17", json);
        var loaded = JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.Equal(17, loaded.AnnotationStrokeWidth);
    }

    [Fact]
    public void OldSettingsWithoutStrokeWidth_FallBackToDefault()
    {
        var loaded = JsonSerializer.Deserialize<AppSettings>("{\"ThemeMode\":\"dark\"}")!;
        Assert.Equal(4, AppSettings.NormalizeStrokeWidth(loaded.AnnotationStrokeWidth));
    }
}
