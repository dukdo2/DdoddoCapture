using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

public sealed class Release100Tests
{
    private static Bitmap Solid(int w, int h, Color color)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(color);
        return bmp;
    }

    // ── 선 굵기 ──

    [Fact]
    public void StrokeWidths_AreTwoFourAndSeven()
    {
        Assert.Equal([2, 4, 7], AnnotationModel.StrokeWidths);
        Assert.Equal(3, AnnotationModel.StrokeNames.Count);
        Assert.Equal(2, AnnotationModel.StrokeForLevel(0));
        Assert.Equal(4, AnnotationModel.StrokeForLevel(1));
        Assert.Equal(7, AnnotationModel.StrokeForLevel(2));
    }

    [Theory]
    [InlineData(-5, 2)]
    [InlineData(99, 7)]
    public void StrokeForLevel_ClampsOutOfRangeLevels(int level, int expected)
        => Assert.Equal(expected, AnnotationModel.StrokeForLevel(level));

    [Theory]
    [InlineData(0, 4)]
    [InlineData(-3, 4)]
    [InlineData(1, 2)]
    [InlineData(3, 2)]
    [InlineData(5, 4)]
    [InlineData(6, 7)]
    [InlineData(40, 7)]
    public void SnapStroke_PicksNearestStep(int width, int expected)
        => Assert.Equal(expected, AnnotationModel.SnapStroke(width));

    [Fact]
    public void Annotation_WithoutWidth_UsesNormalStroke()
    {
        Assert.Equal(4, new Annotation(AnnotationTool.Arrow, new Point(0, 0), new Point(5, 5)).StrokeWidth);
        Assert.Equal(7, new Annotation(AnnotationTool.Arrow, new Point(0, 0), new Point(5, 5), default, 7).StrokeWidth);
    }

    [Fact]
    public void ThickerStroke_PaintsMorePixels()
    {
        int Count(int width)
        {
            using var src = Solid(120, 60, Color.White);
            using var output = AnnotationRenderer.Render(src, [new Annotation(AnnotationTool.Rectangle, new Point(20, 20), new Point(100, 40), Color.Black, width)]);
            int n = 0;
            for (int y = 0; y < output.Height; y++)
                for (int x = 0; x < output.Width; x++)
                    if (output.GetPixel(x, y).R < 128) n++;
            return n;
        }
        int thin = Count(2), normal = Count(4), thick = Count(7);
        Assert.True(thin < normal && normal < thick, $"{thin} < {normal} < {thick}");
    }

    // ── 형광펜 ──

    [Fact]
    public void Highlighter_TintsButKeepsContentVisible()
    {
        using var src = Solid(60, 40, Color.White);
        src.SetPixel(30, 20, Color.Black);
        var item = new Annotation(AnnotationTool.Highlighter, new Point(10, 10), new Point(50, 30), AnnotationModel.Palette[2]);
        using var output = AnnotationRenderer.Render(src, [item]);

        var tinted = output.GetPixel(15, 15);
        Assert.NotEqual(Color.White.ToArgb(), tinted.ToArgb());
        Assert.True(tinted.B < 200, "노란 형광이 파랑 성분을 줄여야 한다");
        Assert.True(output.GetPixel(30, 20).R < 130, "검은 글자는 형광 아래에서도 어둡게 남아야 한다");
        Assert.Equal(Color.White.ToArgb(), output.GetPixel(5, 5).ToArgb()); // 바깥은 그대로
    }

    [Fact]
    public void Highlighter_NeedsAreaButNotAStroke()
    {
        var model = new AnnotationModel();
        Assert.False(model.Add(new Annotation(AnnotationTool.Highlighter, new Point(5, 5), new Point(5, 5))));
        Assert.False(model.Add(new Annotation(AnnotationTool.Highlighter, new Point(5, 5), new Point(5, 30))));
        Assert.True(model.Add(new Annotation(AnnotationTool.Highlighter, new Point(5, 5), new Point(40, 30))));
    }

    // ── 번호 배지 ──

    [Fact]
    public void StepNumber_CountsUpAndReusesNumberAfterUndo()
    {
        var model = new AnnotationModel();
        Assert.Equal(1, model.NextStepNumber);
        model.Add(new Annotation(AnnotationTool.StepNumber, new Point(10, 10), new Point(10, 10), default, 0, null, model.NextStepNumber));
        model.Add(new Annotation(AnnotationTool.Rectangle, new Point(0, 0), new Point(9, 9))); // 다른 도구는 세지 않는다
        model.Add(new Annotation(AnnotationTool.StepNumber, new Point(50, 10), new Point(50, 10), default, 0, null, model.NextStepNumber));
        Assert.Equal([1, 2], model.Items.Where(i => i.Tool == AnnotationTool.StepNumber).Select(i => i.Number));
        Assert.Equal(3, model.NextStepNumber);
        model.Undo(); // 사각형
        model.Undo(); // 2번 배지
        Assert.Equal(2, model.NextStepNumber);
    }

    [Fact]
    public void StepNumber_AcceptsSinglePointClick()
    {
        var model = new AnnotationModel();
        Assert.True(model.Add(new Annotation(AnnotationTool.StepNumber, new Point(7, 7), new Point(7, 7), default, 0, null, 1)));
    }

    [Fact]
    public void StepNumber_DrawsBadgeCenteredOnPoint()
    {
        using var src = Solid(100, 100, Color.White);
        var item = new Annotation(AnnotationTool.StepNumber, new Point(50, 50), new Point(50, 50), AnnotationModel.Palette[0], 4, null, 3);
        using var output = AnnotationRenderer.Render(src, [item]);
        int d = AnnotationModel.BadgeDiameter(4);
        Assert.Equal(32, d);
        var edge = output.GetPixel(50 - d / 2 + 2, 50);
        Assert.NotEqual(Color.White.ToArgb(), edge.ToArgb());
        Assert.Equal(Color.White.ToArgb(), output.GetPixel(5, 5).ToArgb());
        Assert.Equal(Color.White.ToArgb(), output.GetPixel(95, 95).ToArgb());
    }

    [Theory]
    [InlineData(2, 24)]
    [InlineData(4, 32)]
    [InlineData(7, 44)]
    public void BadgeDiameter_GrowsWithStroke(int stroke, int expected)
        => Assert.Equal(expected, AnnotationModel.BadgeDiameter(stroke));

    [Fact]
    public void ReadableTextColor_PicksContrastingColor()
    {
        Assert.Equal(Color.White, AnnotationModel.ReadableTextColor(AnnotationModel.Palette[0]));   // 빨강
        Assert.Equal(Color.White, AnnotationModel.ReadableTextColor(AnnotationModel.Palette[6]));   // 검정
        Assert.NotEqual(Color.White, AnnotationModel.ReadableTextColor(AnnotationModel.Palette[2])); // 노랑
        Assert.NotEqual(Color.White, AnnotationModel.ReadableTextColor(Color.White));
    }

    // ── 글자 ──

    [Fact]
    public void Text_RejectsEmptyAndAcceptsLabel()
    {
        var model = new AnnotationModel();
        Assert.False(model.Add(new Annotation(AnnotationTool.Text, new Point(5, 5), new Point(5, 5), default, 0, "")));
        Assert.False(model.Add(new Annotation(AnnotationTool.Text, new Point(5, 5), new Point(5, 5), default, 0, "   ")));
        Assert.False(model.Add(new Annotation(AnnotationTool.Text, new Point(5, 5), new Point(5, 5))));
        Assert.True(model.Add(new Annotation(AnnotationTool.Text, new Point(5, 5), new Point(5, 5), default, 0, "여기 확인")));
    }

    [Theory]
    [InlineData(2, 16)]
    [InlineData(4, 20)]
    [InlineData(7, 26)]
    public void TextPixelSize_FollowsStrokeStep(int stroke, int expected)
        => Assert.Equal(expected, AnnotationModel.TextPixelSize(stroke));

    [Fact]
    public void Text_RendersLabelBackgroundAtAnchor()
    {
        using var src = Solid(200, 80, Color.White);
        var item = new Annotation(AnnotationTool.Text, new Point(20, 20), new Point(20, 20), AnnotationModel.Palette[4], 4, "확인");
        using var output = AnnotationRenderer.Render(src, [item]);
        Assert.NotEqual(Color.White.ToArgb(), output.GetPixel(24, 24).ToArgb());
        Assert.Equal(Color.White.ToArgb(), output.GetPixel(2, 2).ToArgb());
        using var g = Graphics.FromImage(output);
        var size = AnnotationRenderer.MeasureLabel(g, item);
        Assert.True(size.Width > 20 && size.Height > 16);
        Assert.Equal(Color.White.ToArgb(), output.GetPixel(20 + size.Width + 6, 20 + size.Height / 2).ToArgb());
    }

    // ── 자르기 ──

    [Fact]
    public void Crop_RejectsTinyDrags()
    {
        var model = new AnnotationModel();
        Assert.False(model.Add(new Annotation(AnnotationTool.Crop, new Point(10, 10), new Point(10, 10))));
        Assert.False(model.Add(new Annotation(AnnotationTool.Crop, new Point(10, 10), new Point(17, 60))));
        Assert.False(model.Add(new Annotation(AnnotationTool.Crop, new Point(10, 10), new Point(60, 17))));
        Assert.True(model.Add(new Annotation(AnnotationTool.Crop, new Point(10, 10), new Point(18, 18))));
    }

    [Fact]
    public void CropBounds_IsNullWithoutCropAndClampsToImage()
    {
        var model = new AnnotationModel();
        var size = new Size(200, 100);
        Assert.Null(model.CropBounds(size));
        model.Add(new Annotation(AnnotationTool.Rectangle, new Point(1, 1), new Point(20, 20)));
        Assert.Null(model.CropBounds(size));

        model.Add(new Annotation(AnnotationTool.Crop, new Point(150, 60), new Point(260, 140))); // 이미지 밖으로 삐져나감
        Assert.Equal(new Rectangle(150, 60, 50, 40), model.CropBounds(size));
    }

    [Fact]
    public void CropBounds_NarrowsOnSecondCropAndUndoRestoresFirst()
    {
        var model = new AnnotationModel();
        var size = new Size(400, 300);
        model.Add(new Annotation(AnnotationTool.Crop, new Point(50, 50), new Point(350, 250)));
        model.Add(new Annotation(AnnotationTool.Crop, new Point(100, 100), new Point(200, 200)));
        Assert.Equal(new Rectangle(100, 100, 100, 100), model.CropBounds(size));
        model.Undo();
        Assert.Equal(new Rectangle(50, 50, 300, 200), model.CropBounds(size));
        model.Undo();
        Assert.Null(model.CropBounds(size));
    }

    [Fact]
    public void CropBounds_IgnoresCropOutsideCurrentArea()
    {
        var model = new AnnotationModel();
        var size = new Size(400, 300);
        model.Add(new Annotation(AnnotationTool.Crop, new Point(0, 0), new Point(100, 100)));
        model.Add(new Annotation(AnnotationTool.Crop, new Point(300, 200), new Point(380, 280))); // 앞 자르기 밖
        Assert.Equal(new Rectangle(0, 0, 100, 100), model.CropBounds(size));
    }

    [Fact]
    public void Clear_AfterCrop_RestoresFullImage()
    {
        using var src = Solid(120, 80, Color.White);
        var model = new AnnotationModel();
        model.Add(new Annotation(AnnotationTool.Crop, new Point(10, 10), new Point(60, 50)));
        using (var cropped = AnnotationRenderer.Render(src, model.Items, model.CropBounds(src.Size)))
            Assert.Equal(new Size(50, 40), cropped.Size);
        Assert.True(model.Clear());
        Assert.Null(model.CropBounds(src.Size));
        using var full = AnnotationRenderer.Render(src, model.Items, model.CropBounds(src.Size));
        Assert.Equal(src.Size, full.Size);
    }

    [Fact]
    public void Render_CropKeepsAnnotationsInOriginalCoordinates()
    {
        using var src = Solid(200, 100, Color.White);
        var items = new List<Annotation>
        {
            new(AnnotationTool.Crop, new Point(100, 20), new Point(180, 80)),
            new(AnnotationTool.Highlighter, new Point(110, 30), new Point(150, 50), AnnotationModel.Palette[2]),
        };
        using var output = AnnotationRenderer.Render(src, items, new Rectangle(100, 20, 80, 60));
        Assert.Equal(new Size(80, 60), output.Size);
        Assert.NotEqual(Color.White.ToArgb(), output.GetPixel(20, 20).ToArgb()); // 원본 (120,40) 위치의 형광
        Assert.Equal(Color.White.ToArgb(), output.GetPixel(70, 50).ToArgb());
    }

    [Fact]
    public void Render_OutOfRangeCropFallsBackToFullImage()
    {
        using var src = Solid(50, 50, Color.White);
        using var output = AnnotationRenderer.Render(src, [], new Rectangle(500, 500, 10, 10));
        Assert.Equal(src.Size, output.Size);
    }

    // ── 히스토리 ──

    [Fact]
    public void History_AllowsExactlyOneHundredUndoSteps()
    {
        Assert.Equal(100, AnnotationModel.MaxHistory);
        var model = new AnnotationModel();
        for (int i = 0; i < 150; i++) model.Add(new Annotation(AnnotationTool.Arrow, new Point(i, 0), new Point(i + 1, 5)));
        Assert.Equal(100, model.Items.Count);
        int undone = 0;
        while (model.Undo()) undone++;
        Assert.Equal(100, undone);
    }

    // ── LockBits 모자이크 ──

    [Fact]
    public void Pixelate_BoundaryRegionsDoNotThrow()
    {
        using var bmp = Solid(20, 20, Color.Blue);
        AnnotationModel.Pixelate(bmp, new Rectangle(-10, -10, 15, 15));   // 왼쪽 위 밖
        AnnotationModel.Pixelate(bmp, new Rectangle(15, 15, 50, 50));     // 오른쪽 아래 밖
        AnnotationModel.Pixelate(bmp, new Rectangle(100, 100, 5, 5));     // 완전히 밖
        AnnotationModel.Pixelate(bmp, new Rectangle(3, 3, 0, 9));         // 너비 0
        AnnotationModel.Pixelate(bmp, new Rectangle(5, 5, 1, 1), 50);     // 한 픽셀, 큰 블록
        AnnotationModel.Pixelate(bmp, new Rectangle(0, 0, 20, 20), 0);    // 블록 0 은 1 로 보정
        Assert.Equal(Color.Blue.ToArgb(), bmp.GetPixel(10, 10).ToArgb());
    }

    [Fact]
    public void Pixelate_ReversedRegionIsNormalized()
    {
        using var bmp = Solid(8, 8, Color.Black);
        bmp.SetPixel(0, 0, Color.White);
        AnnotationModel.Pixelate(bmp, Rectangle.FromLTRB(4, 4, 0, 0), 4); // 오른쪽 아래에서 왼쪽 위로 끈 영역
        Assert.Equal(bmp.GetPixel(0, 0), bmp.GetPixel(3, 3));
        Assert.NotEqual(Color.White.ToArgb(), bmp.GetPixel(0, 0).ToArgb());
    }

    [Fact]
    public void Pixelate_PartialLastBlockUsesItsOwnAverage()
    {
        using var bmp = Solid(5, 1, Color.Black);
        bmp.SetPixel(4, 0, Color.FromArgb(255, 200, 100, 50));
        AnnotationModel.Pixelate(bmp, new Rectangle(0, 0, 5, 1), 4); // 블록 [0-3], 남은 [4]
        Assert.Equal(Color.FromArgb(255, 0, 0, 0).ToArgb(), bmp.GetPixel(2, 0).ToArgb());
        Assert.Equal(Color.FromArgb(255, 200, 100, 50).ToArgb(), bmp.GetPixel(4, 0).ToArgb());
    }

    [Fact]
    public void Pixelate_DoesNotTouchPixelsOutsideRegion()
    {
        using var bmp = Solid(30, 30, Color.White);
        for (int i = 0; i < 30; i++) bmp.SetPixel(i, 15, Color.Black);
        AnnotationModel.Pixelate(bmp, new Rectangle(10, 10, 10, 10), 5);
        Assert.Equal(Color.Black.ToArgb(), bmp.GetPixel(5, 15).ToArgb());
        Assert.Equal(Color.Black.ToArgb(), bmp.GetPixel(25, 15).ToArgb());
        Assert.Equal(Color.White.ToArgb(), bmp.GetPixel(15, 9).ToArgb());
        Assert.NotEqual(bmp.GetPixel(12, 12).ToArgb(), bmp.GetPixel(12, 17).ToArgb());
    }

    [Fact]
    public void Pixelate_FourKRegionFinishesQuickly()
    {
        using var bmp = new Bitmap(3840, 2160, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, 3840, 2160), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var row = new byte[data.Stride];
        for (int x = 0; x < 3840; x++) { row[x * 4] = (byte)(x * 7); row[x * 4 + 1] = (byte)(x * 3); row[x * 4 + 2] = (byte)x; row[x * 4 + 3] = 255; }
        for (int y = 0; y < 2160; y++) System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
        bmp.UnlockBits(data);

        AnnotationModel.Pixelate(bmp, new Rectangle(0, 0, 10, 10)); // 예열
        var watch = Stopwatch.StartNew();
        AnnotationModel.Pixelate(bmp, new Rectangle(0, 0, 3840, 2160));
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 1500, $"4K 모자이크가 너무 느려요: {watch.ElapsedMilliseconds}ms");
        Assert.Equal(bmp.GetPixel(0, 0), bmp.GetPixel(10, 10)); // 같은 블록은 같은 색
    }

    [Fact]
    public void MosaicCache_ReusesBitmapsAndDropsRemovedOnes()
    {
        using var src = Solid(60, 60, Color.Gray);
        using var cache = new AnnotationRenderer.MosaicCache();
        var a = new Annotation(AnnotationTool.Mosaic, new Point(0, 0), new Point(20, 20));
        var b = new Annotation(AnnotationTool.Mosaic, new Point(30, 30), new Point(50, 50));
        var first = cache.Get(a, src);
        Assert.Same(first, cache.Get(a, src));
        cache.Get(b, src);
        Assert.Equal(2, cache.Count);
        cache.Retain([a]);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void Render_MosaicIsNotUndoneByLaterDrawingOnTop()
    {
        using var src = Solid(40, 40, Color.White);
        src.SetPixel(5, 5, Color.Black);
        var items = new List<Annotation> { new(AnnotationTool.Mosaic, new Point(0, 0), new Point(20, 20)) };
        using var output = AnnotationRenderer.Render(src, items);
        Assert.NotEqual(Color.Black.ToArgb(), output.GetPixel(5, 5).ToArgb());
        Assert.Equal(output.GetPixel(5, 5), output.GetPixel(6, 6));
    }

    // ── 고정 창 ──

    [Theory]
    [InlineData(0.01f, PinForm.MinScale)]
    [InlineData(100f, PinForm.MaxScale)]
    [InlineData(1.5f, 1.5f)]
    [InlineData(float.NaN, 1f)]
    public void PinScale_IsClamped(float input, float expected)
        => Assert.Equal(expected, PinForm.ClampScale(input));

    [Theory]
    [InlineData(0.0, 0.3)]
    [InlineData(5.0, 1.0)]
    [InlineData(0.55, 0.55)]
    public void PinOpacity_IsClampedToThirtyToHundredPercent(double input, double expected)
        => Assert.Equal(expected, PinForm.ClampOpacity(input), 6);

    [Fact]
    public void PinOpacity_WheelStepsByTenPercentWithinRange()
    {
        Assert.Equal(0.9, PinForm.StepOpacity(1.0, -120), 6);
        Assert.Equal(1.0, PinForm.StepOpacity(1.0, 120), 6);
        Assert.Equal(0.3, PinForm.StepOpacity(0.3, -120), 6);
        Assert.Equal(0.4, PinForm.StepOpacity(0.3, 120), 6);
        double v = 1.0;
        for (int i = 0; i < 20; i++) v = PinForm.StepOpacity(v, -120);
        Assert.Equal(PinForm.MinOpacity, v, 6);
    }

    [Fact]
    public void PinScale_WheelStepsAndNeverLeavesRange()
    {
        Assert.True(PinForm.StepScale(1f, 120) > 1f);
        Assert.True(PinForm.StepScale(1f, -120) < 1f);
        float s = 1f;
        for (int i = 0; i < 200; i++) s = PinForm.StepScale(s, 120);
        Assert.Equal(PinForm.MaxScale, s);
        for (int i = 0; i < 400; i++) s = PinForm.StepScale(s, -120);
        Assert.Equal(PinForm.MinScale, s);
    }

    [Fact]
    public void PinInitialScale_FitsLargeImagesAndKeepsSmallOnes()
    {
        Assert.Equal(1f, PinForm.InitialScale(new Size(400, 300), new Size(1920, 1080)));
        float big = PinForm.InitialScale(new Size(3840, 2160), new Size(1920, 1080));
        Assert.InRange(big, 0.1f, 0.5f);
        var fitted = PinForm.ScaledSize(new Size(3840, 2160), big);
        Assert.True(fitted.Width <= 1920 && fitted.Height <= 1080);
        Assert.Equal(1f, PinForm.InitialScale(new Size(0, 0), new Size(100, 100)));
    }

    [Fact]
    public void PinScaledSize_NeverCollapsesToZero()
    {
        var size = PinForm.ScaledSize(new Size(3, 3), 0f);
        Assert.True(size.Width >= 1 && size.Height >= 1);
    }

    [Fact]
    public void PinClampToArea_KeepsAGrabbableCorner()
    {
        var area = new Rectangle(0, 0, 1920, 1040);
        var size = new Size(500, 300);
        Assert.Equal(new Point(-460, -260), PinForm.ClampToArea(new Point(-5000, -5000), size, area));
        Assert.Equal(new Point(1880, 1000), PinForm.ClampToArea(new Point(9000, 9000), size, area));
        Assert.Equal(new Point(100, 200), PinForm.ClampToArea(new Point(100, 200), size, area));
    }

    // ── 보관함 표시 ──

    [Theory]
    [InlineData(0, "약 0 B")]
    [InlineData(512, "약 512 B")]
    [InlineData(1024, "약 1 KB")]
    [InlineData(125 * 1024, "약 125 KB")]
    [InlineData(1024 * 1024, "약 1.0 MB")]
    [InlineData(5 * 1024 * 1024 + 300 * 1024, "약 5.3 MB")]
    [InlineData(-1, "약 0 B")]
    public void FormatBytes_ShowsApproximateSize(long bytes, string expected)
        => Assert.Equal(expected, CaptureHistoryItem.FormatBytes(bytes));

    [Fact]
    public void HistoryItem_ExposesResolutionAndSize()
    {
        using var store = new CaptureHistoryStore(5);
        using var bmp = Solid(640, 380, Color.White);
        var item = store.Add(bmp, CaptureKind.Region, new DateTime(2026, 12, 25, 10, 0, 0));
        Assert.Equal("640×380", item.ResolutionText);
        Assert.StartsWith("약 ", item.SizeText);
        Assert.Contains("640×380", item.Caption);
        Assert.Contains(item.SizeText, item.Caption);
    }

    [Fact]
    public void ClipboardBatch_WritesFilesForDragExport()
    {
        using var store = new CaptureHistoryStore(5);
        using var a = Solid(30, 20, Color.Red);
        using var b = Solid(30, 20, Color.Blue);
        var first = store.Add(a, CaptureKind.Region, new DateTime(2026, 12, 25, 10, 0, 0));
        var second = store.Add(b, CaptureKind.Window, new DateTime(2026, 12, 25, 10, 1, 0));
        var dir = Path.Combine(Path.GetTempPath(), "ddc-drag-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = BatchFiles.WriteForClipboard([second, first], dir, t => $"cap_{t:HHmm}");
            Assert.Equal(2, paths.Count);
            Assert.All(paths, p => Assert.True(File.Exists(p)));
            Assert.StartsWith("01_", Path.GetFileName(paths[0]));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ── 버전 ──

    [Fact]
    public void CurrentVersion_IsOnePointTwoZero()
    {
        var info = typeof(AnnotationModel).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().Single().InformationalVersion;
        Assert.StartsWith("1.2.0", info);
        Assert.Equal(new Version(1, 2, 0, 0), typeof(AnnotationModel).Assembly.GetName().Version);
    }
}
