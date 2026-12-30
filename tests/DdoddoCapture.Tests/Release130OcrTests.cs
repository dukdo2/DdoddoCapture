using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;
using System.Windows.Forms;
using DdoddoCapture;
using Windows.Media.Ocr;
using Xunit;

namespace DdoddoCapture.Tests;

/// <summary>v1.3.0: 캡처 속 글자 선택·복사. 창 시험은 클립보드를 건드리지 않게 복사 동작을 바꿔 끼운다.</summary>
[Collection("Release101")]
public sealed class Release130OcrTests
{
    // ── 영역 선택과 줄 병합 ──

    private static (string, RectangleF) W(string text, float x, float y, float width = 50, float height = 20)
        => (text, new RectangleF(x, y, width, height));

    /// <summary>세 줄: y=10, 40, 70. 단어는 x=10, 80, 150 에서 시작한다(폭 50).</summary>
    private static OcrExtractionResult Sample() => OcrService.BuildResult(
    [
        [W("alpha", 10, 10), W("beta", 80, 10), W("gamma", 150, 10)],
        [W("delta", 10, 40), W("epsilon", 80, 40), W("zeta", 150, 40)],
        [W("eta", 10, 70), W("theta", 80, 70)],
    ], "ko");

    private static string Lines(params string[] lines) => string.Join(Environment.NewLine, lines);

    [Fact]
    public void BuildResult_KeepsLinesWordsAndIndexes()
    {
        var result = Sample();
        Assert.Equal(Lines("alpha beta gamma", "delta epsilon zeta", "eta theta"), result.FullText);
        Assert.Equal(3, result.Lines.Count);
        Assert.Equal(8, result.Words.Count);
        var epsilon = result.Words.Single(w => w.Text == "epsilon");
        Assert.Equal((1, 1), (epsilon.LineIndex, epsilon.WordIndex));
        Assert.Equal(new RectangleF(10, 10, 190, 20), result.Lines[0].Bounds);
        Assert.True(result.HasText);
    }

    [Fact]
    public void ExtractTextInRect_PicksOnlyCrossedWordsAcrossLines()
        => Assert.Equal(Lines("beta gamma", "epsilon zeta"),
            OcrService.ExtractTextInRect(Sample(), new RectangleF(90, 15, 100, 40)));

    [Fact]
    public void ExtractTextInRect_DragFromBottomRightGivesSameText()
    {
        var reversed = RectangleF.FromLTRB(190, 55, 90, 15);
        Assert.Equal(Lines("beta gamma", "epsilon zeta"), OcrService.ExtractTextInRect(Sample(), reversed));
    }

    [Theory]
    [InlineData(300, 10, 40, 40)]  // 글자 오른쪽 빈 곳
    [InlineData(10, 100, 200, 30)] // 글자 아래 빈 곳
    [InlineData(100, 20, 0, 0)]    // 크기 없는 영역
    public void ExtractTextInRect_EmptyArea_ReturnsNothing(float x, float y, float width, float height)
        => Assert.Equal("", OcrService.ExtractTextInRect(Sample(), new RectangleF(x, y, width, height)));

    [Fact]
    public void ExtractTextInRect_Boundaries_OverlapCountsButTouchingDoesNot()
    {
        var result = Sample();
        // alpha 는 x=10-60. 오른쪽 끝에 닿기만 하면 빼고, 1px 이라도 겹치면 넣는다.
        Assert.Equal("", OcrService.ExtractTextInRect(result, new RectangleF(60, 15, 20, 5)));
        Assert.Equal("alpha", OcrService.ExtractTextInRect(result, new RectangleF(59, 15, 20, 5)));
        Assert.Equal("alpha beta", OcrService.ExtractTextInRect(result, new RectangleF(59, 15, 22, 5)));
    }

    [Fact]
    public void ExtractTextInRect_StraightHorizontalDrag_SelectsThatLine()
        => Assert.Equal("delta epsilon zeta", OcrService.ExtractTextInRect(Sample(), new RectangleF(12, 50, 170, 0)));

    [Fact]
    public void JoinWords_GluesTightHangulButKeepsSpacesAndLatinWords()
    {
        // 높이 20: 사이 2px 은 같은 어절, 10px 은 띄어쓰기.
        var korean = OcrService.BuildResult(
            [[W("안", 0, 0, 18), W("녕", 20, 0, 18), W("하", 48, 0, 18), W("세", 68, 0, 18), W(".", 87, 14, 3, 4)]], "ko");
        Assert.Equal("안녕 하세.", korean.FullText);

        var mixed = OcrService.BuildResult([[W("3", 0, 0, 12), W("개", 14, 0, 18), W("open", 44, 0, 40), W("file", 86, 0, 30)]], "ko");
        Assert.Equal("3개 open file", mixed.FullText);
    }

    [Fact]
    public void BuildResult_NoWords_HasNoText()
    {
        var result = OcrService.BuildResult([[W("  ", 0, 0)]], "ko");
        Assert.False(result.HasText);
        Assert.Empty(result.Lines);
        Assert.Equal((OcrService.NoTextMessage, false), OcrService.CopyNotice(result));
    }

    [Fact]
    public void CopyNotice_ReportsLineCountOrError()
    {
        Assert.Equal(("텍스트를 복사했습니다 (3줄)", true), OcrService.CopyNotice(Sample()));
        Assert.Equal((OcrService.NoLanguageMessage, false),
            OcrService.CopyNotice(OcrExtractionResult.Failed(OcrService.NoLanguageMessage)));
    }

    [Theory]
    [InlineData("en-US,ko", "ko")]
    [InlineData("ja,en-GB", "en-GB")]
    [InlineData("ja", "ja")]
    [InlineData("", null)]
    public void PickFallbackLanguage_PrefersKoreanThenEnglish(string available, string? expected)
        => Assert.Equal(expected, OcrService.PickFallbackLanguage(available.Split(',', StringSplitOptions.RemoveEmptyEntries)));

    [Theory]
    [InlineData(300, 40)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    [InlineData(12000, 200)]
    [InlineData(1, 20000)]
    public void PlanScale_StaysInsideEngineLimit(int width, int height)
    {
        var (scale, padding) = OcrService.PlanScale(new Size(width, height), 10000);
        Assert.InRange(scale, 0.0001, 2.0);
        Assert.True(Math.Round(Math.Max(width, height) * scale) + padding * 2 <= 10000);
        if (width <= 1920) Assert.True(height > 10000 || scale == 2.0);
    }

    // ── 실제 Windows 글자 인식 (언어 팩이 없는 PC 에서는 건너뛴다) ──

    private static bool HasLanguage(string prefix)
        => OcrEngine.AvailableRecognizerLanguages.Any(l => l.LanguageTag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static Bitmap Render(string text, float pixelSize, Color back, Color fore)
    {
        var image = new Bitmap((int)(pixelSize * text.Length), (int)(pixelSize * 2.2f), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(image);
        g.Clear(back);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("맑은 고딕", pixelSize, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(fore);
        g.DrawString(text, font, brush, 6, pixelSize * 0.4f);
        return image;
    }

    private static string NoSpaces(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Fact]
    public async Task RealOcr_ReadsEnglishAndDigits()
    {
        if (OcrEngine.AvailableRecognizerLanguages.Count == 0) return;
        using var image = Render("Hello 12345", 32, Color.White, Color.Black);
        var result = await OcrService.RecognizeAsync(image);

        Assert.Null(result.ErrorMessage);
        Assert.Contains("12345", result.FullText);
        // 한국어 엔진은 소문자 l 을 I 나 1 로 읽기도 한다.
        Assert.Matches("He[lI1|]{2}[o0]", NoSpaces(result.FullText));
        Assert.All(result.Words, w => Assert.True(new RectangleF(-2, -2, image.Width + 4, image.Height + 4).Contains(w.Bounds),
            $"{w.Text} {w.Bounds}"));
    }

    [Theory]
    [InlineData(14f, false)]
    [InlineData(28f, true)]
    public async Task RealOcr_ReadsKorean_OnLightAndDarkBackground(float pixelSize, bool dark)
    {
        if (!HasLanguage("ko")) return;
        using var image = Render("액세스가 거부되었습니다", pixelSize,
            dark ? Color.FromArgb(30, 33, 38) : Color.White, dark ? Color.Gainsboro : Color.Black);
        var result = await OcrService.RecognizeAsync(image);

        Assert.Null(result.ErrorMessage);
        Assert.Equal("액세스가거부되었습니다", NoSpaces(result.FullText));
        Assert.Single(result.Lines);
        Assert.Contains(' ', result.FullText);
    }

    [Fact]
    public async Task RealOcr_WordBoxesAreInOriginalImageCoordinates()
    {
        if (OcrEngine.AvailableRecognizerLanguages.Count == 0) return;
        using var image = new Bitmap(500, 300, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(image))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var font = new Font("맑은 고딕", 28, GraphicsUnit.Pixel);
            g.DrawString("12345", font, Brushes.Black, 250, 180);
        }
        var result = await OcrService.RecognizeAsync(image);

        var word = Assert.Single(result.Words);
        Assert.InRange(word.Bounds.Left, 245, 275);
        Assert.InRange(word.Bounds.Top, 175, 205);
        Assert.InRange(word.Bounds.Width, 50, 110);
    }

    [Fact]
    public async Task RealOcr_SourceCanBeDisposedRightAfterTheCall()
    {
        if (OcrEngine.AvailableRecognizerLanguages.Count == 0) return;
        Task<OcrExtractionResult> reading;
        using (var image = Render("Hello 12345", 32, Color.White, Color.Black)) reading = OcrService.RecognizeAsync(image);
        Assert.Contains("12345", (await reading).FullText);
    }

    [Theory]
    [InlineData(640, 360)]
    [InlineData(8, 8)]
    public async Task RealOcr_BlankImage_SaysNothingToRead(int width, int height)
    {
        if (OcrEngine.AvailableRecognizerLanguages.Count == 0) return;
        using var image = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(image)) g.Clear(Color.SteelBlue);
        var result = await OcrService.RecognizeAsync(image);

        Assert.Null(result.ErrorMessage);
        Assert.Equal("", result.FullText);
        Assert.Equal(("읽을 글자를 찾지 못했습니다.", false), OcrService.CopyNotice(result));
    }

    // ── 편집 창과 보관함 ──

    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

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

    private static void Pump(int rounds = 5)
    {
        for (int i = 0; i < rounds; i++) { Application.DoEvents(); Thread.Sleep(15); }
    }

    private static void PumpUntil(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++) Pump(1);
        Assert.True(done(), "기다리던 상태가 되지 않았습니다");
    }

    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Private)!.GetValue(owner)!;

    private static void Invoke(object owner, string name, params object[] args)
        => owner.GetType().GetMethod(name, Private)!.Invoke(owner, args);

    private static void Press(Form form, Keys keys) => Invoke(form, "OnEditorKeyDown", form, new KeyEventArgs(keys));

    private static void Drag(AnnotationForm form, Point from, Point to)
    {
        float zoom = Field<float>(form, "_zoom");
        var view = Field<Rectangle>(form, "_view");
        MouseEventArgs At(Point image) => new(MouseButtons.Left, 1,
            (int)Math.Round((image.X - view.X) * zoom), (int)Math.Round((image.Y - view.Y) * zoom), 0);
        var canvas = Field<object>(form, "_canvas");
        Invoke(form, "CanvasMouseDown", canvas, At(from));
        Invoke(form, "CanvasMouseMove", canvas, At(to));
        Invoke(form, "CanvasMouseUp", canvas, At(to));
    }

    private static Bitmap Blank(int width, int height)
    {
        var image = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(image);
        g.Clear(Color.White);
        return image;
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2.5f)]
    [InlineData(0.5f)]
    public void Editor_DragSelectsTextAtAnyZoom(float zoom)
    {
        RunSta(() =>
        {
            using var image = Blank(800, 500);
            var copied = new List<string>();
            using var form = new AnnotationForm(image, "dark")
            {
                RecognizeText = _ => Task.FromResult(Sample()),
                CopyText = text => { copied.Add(text); return true; },
            };
            form.Show();
            Pump();
            Invoke(form, "ZoomAt", zoom, new Point(0, 0));
            Press(form, Keys.D8);
            Assert.Equal(AnnotationTool.TextSelect, Field<AnnotationTool>(form, "_tool"));

            Drag(form, new Point(90, 16), new Point(190, 54));
            Assert.Equal(Lines("beta gamma", "epsilon zeta"), Assert.Single(copied));
            Assert.Equal("선택한 글자를 복사했습니다", Field<PillToast>(form, "_toast").Message);
            Pump();

            Press(form, Keys.Control | Keys.C);
            Assert.Equal(2, copied.Count);
            Assert.Equal(copied[0], copied[1]);

            // Esc: 선택 해제 → 도구 끝내기 → 창은 그대로.
            Press(form, Keys.Escape);
            Assert.Null(Field<RectangleF?>(form, "_textSelection"));
            Assert.Equal(AnnotationTool.TextSelect, Field<AnnotationTool>(form, "_tool"));
            Press(form, Keys.Escape);
            Assert.Equal(AnnotationTool.Arrow, Field<AnnotationTool>(form, "_tool"));
            Assert.True(form.Visible);
            Assert.False(Field<AnnotationModel>(form, "_model").CanUndo); // 글자 선택은 주석을 남기지 않는다.
            form.Close();
        });
    }

    [Fact]
    public void Editor_ReadsOnceUntilImageChanges_AndUsesCroppedCoordinates()
    {
        RunSta(() =>
        {
            using var image = Blank(800, 500);
            var seen = new List<Size>();
            var copied = new List<string>();
            using var form = new AnnotationForm(image, "light")
            {
                RecognizeText = bitmap => { seen.Add(bitmap.Size); return Task.FromResult(Sample()); },
                CopyText = text => { copied.Add(text); return true; },
            };
            form.Show();
            Pump();
            Press(form, Keys.Control | Keys.Shift | Keys.C);
            Press(form, Keys.D8);
            Press(form, Keys.Control | Keys.Shift | Keys.C);
            Assert.Equal(new Size(800, 500), Assert.Single(seen));
            Assert.Equal(2, copied.Count);
            Assert.Equal(Sample().FullText, copied[0]);
            Assert.Equal("텍스트를 복사했습니다 (3줄)", Field<PillToast>(form, "_toast").Message);

            // 자르면 다시 읽고, 좌표는 자른 영역 기준이 된다.
            Press(form, Keys.D7);
            Drag(form, new Point(200, 100), new Point(599, 399));
            Press(form, Keys.D8);
            Assert.Equal(2, seen.Count);
            Assert.Equal(new Size(400, 300), seen[1]);
            Pump();
            Drag(form, new Point(290, 116), new Point(390, 154));
            Assert.Equal(Lines("beta gamma", "epsilon zeta"), copied[^1]);

            Press(form, Keys.Control | Keys.Z); // 도구를 켠 채 되돌려도 새로 읽는다.
            Assert.Equal(3, seen.Count);
            form.Close();
        });
    }

    [Fact]
    public void Editor_NoTextOrError_ShowsNoticeAndKeepsClipboard()
    {
        RunSta(() =>
        {
            using var image = Blank(400, 300);
            var copied = new List<string>();
            var answers = new Queue<OcrExtractionResult>(
                [OcrExtractionResult.Failed(OcrService.NoLanguageMessage), OcrService.BuildResult([], "ko")]);
            using var form = new AnnotationForm(image, "light")
            {
                RecognizeText = _ => Task.FromResult(answers.Dequeue()),
                CopyText = text => { copied.Add(text); return true; },
            };
            form.Show();
            Pump();
            var toast = Field<PillToast>(form, "_toast");
            Press(form, Keys.Control | Keys.Shift | Keys.C);
            Assert.Equal(OcrService.NoLanguageMessage, toast.Message);
            Assert.True(toast.Visible && toast.Right <= form.ClientSize.Width && toast.Left >= 0);
            Press(form, Keys.Control | Keys.Shift | Keys.C); // 실패한 결과는 다시 읽는다.
            Assert.Equal(OcrService.NoTextMessage, toast.Message);
            Assert.Empty(copied);
            form.Close();
        });
    }

    [Fact]
    public void Editor_ClosedWhileReading_DoesNotTouchClipboard()
    {
        RunSta(() =>
        {
            using var image = Blank(400, 300);
            var reading = new TaskCompletionSource<OcrExtractionResult>();
            var copied = new List<string>();
            using var form = new AnnotationForm(image, "light")
            {
                RecognizeText = _ => reading.Task,
                CopyText = text => { copied.Add(text); return true; },
            };
            form.Show();
            Pump();
            Press(form, Keys.Control | Keys.Shift | Keys.C);
            form.Close();
            reading.SetResult(Sample());
            Pump();
            Assert.Empty(copied);
        });
    }

    [Fact]
    public void History_CopiesTextOfOneItem_AndLocksButtonWhileReading()
    {
        RunSta(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "ddc-v130-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var store = new CaptureHistoryStore(10, dir);
                for (int i = 0; i < 2; i++)
                {
                    using var image = Blank(300 + i, 200);
                    store.Add(image, CaptureKind.Region, DateTime.Now);
                }
                var reading = new TaskCompletionSource<OcrExtractionResult>();
                var seen = new List<Size>();
                var copied = new List<string>();
                using var form = new HistoryForm(store, new AppSettings { ThemeMode = "dark" }, () => { }, () => { }, () => { }, _ => { })
                {
                    RecognizeText = bitmap => { seen.Add(bitmap.Size); return reading.Task; },
                    CopyText = text => { copied.Add(text); return true; },
                };
                form.Show();
                Pump();
                var button = Field<Button>(form, "_copyTextButton");
                Assert.True(button.Enabled);

                Invoke(form, "OnFormKeyDown", form, new KeyEventArgs(Keys.Control | Keys.Shift | Keys.C));
                Assert.False(button.Enabled);
                Assert.Equal("읽는 중…", button.Text);
                Invoke(form, "CopySelectedText"); // 읽는 중에는 또 시작하지 않는다.
                Assert.Equal(new Size(301, 200), Assert.Single(seen));

                reading.SetResult(Sample());
                PumpUntil(() => button.Enabled);
                Assert.Equal(Sample().FullText, Assert.Single(copied));
                Assert.Equal("텍스트 복사", button.Text);
                Assert.Equal("텍스트를 복사했습니다 (3줄)", Field<PillToast>(form, "_toast").Message);

                Invoke(form, "SelectAll");
                Assert.False(button.Enabled); // 여러 장은 한 번에 읽지 않는다.
                Assert.Contains(Field<ContextMenuStrip>(form, "_itemMenu").Items.Cast<ToolStripItem>(), i => i.Text == "텍스트 복사");
                form.Close();
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });
    }
}
