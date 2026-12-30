using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace DdoddoCapture;

/// <summary>인식한 단어 하나. <see cref="Bounds"/> 는 인식에 넘긴 이미지의 픽셀 좌표다.</summary>
internal sealed record OcrWordBox(string Text, RectangleF Bounds, int LineIndex, int WordIndex);

/// <summary>인식한 한 줄. <see cref="Text"/> 는 띄어쓰기를 보정한 글이다.</summary>
internal sealed record OcrLineBox(string Text, RectangleF Bounds, int LineIndex, IReadOnlyList<OcrWordBox> Words);

/// <summary>글자 인식 결과. 인식 자체를 못 했으면 <see cref="ErrorMessage"/> 에 이유가 있다.</summary>
internal sealed record OcrExtractionResult(string FullText, IReadOnlyList<OcrLineBox> Lines, IReadOnlyList<OcrWordBox> Words,
    string LanguageTag, string? ErrorMessage)
{
    internal bool HasText => ErrorMessage == null && FullText.Length > 0;

    internal static OcrExtractionResult Failed(string message) => new("", [], [], "", message);
}

/// <summary>
/// Windows 에 들어 있는 글자 인식(<c>Windows.Media.Ocr</c>)을 감싼다. 이미지는 PC 밖으로 나가지 않는다.
/// </summary>
internal static class OcrService
{
    internal const string NoLanguageMessage = "Windows 설정에서 한국어/영어 언어 팩을 설치하면 글자 인식을 쓸 수 있습니다.";
    internal const string NoTextMessage = "읽을 글자를 찾지 못했습니다.";
    internal const string FailedMessage = "글자를 읽지 못했습니다.";

    // 화면의 작은 글씨(11-14px)는 그대로 넣으면 자주 틀려 2배로 키운다. 큰 글씨도 2배가 3배보다 정확했다.
    // 아주 큰 캡처는 메모리를 아끼려고 키우는 정도를 줄인다.
    private const int MaxUpscale = 2;
    private const long MaxPreparedPixels = 20_000_000;

    // 글자가 가장자리에 붙어 있거나 이미지가 낮으면 놓치므로 둘레에 바탕색 여백을 준다.
    private const int Padding = 24;

    // 한글처럼 글자 단위로 끊겨 나온 조각은, 사이가 글자 높이의 이 비율보다 좁으면 붙인다(실제 띄어쓰기는 0.4 이상).
    private const float JoinGapRatio = 0.22f;

    /// <summary>
    /// 이미지의 글자를 읽는다. 실패해도 예외를 던지지 않고 <see cref="OcrExtractionResult.ErrorMessage"/> 로 알린다.
    /// 픽셀은 호출 즉시 복사하므로, 호출이 돌아온 뒤에는 <paramref name="image"/> 를 바로 버려도 된다.
    /// </summary>
    internal static Task<OcrExtractionResult> RecognizeAsync(Bitmap image)
    {
        Bitmap copy;
        try { copy = new Bitmap(image); }
        catch (Exception ex)
        {
            Log.Write("글자 인식 준비 실패: " + ex.Message);
            return Task.FromResult(OcrExtractionResult.Failed(FailedMessage));
        }
        return Task.Run(async () =>
        {
            using (copy) return await RecognizeCopyAsync(copy).ConfigureAwait(false);
        });
    }

    private static async Task<OcrExtractionResult> RecognizeCopyAsync(Bitmap image)
    {
        try
        {
            var engine = CreateEngine();
            if (engine == null) return OcrExtractionResult.Failed(NoLanguageMessage);

            var (scale, padding) = PlanScale(image.Size, (int)OcrEngine.MaxImageDimension);
            using var software = ToSoftwareBitmap(image, scale, padding);
            var raw = await engine.RecognizeAsync(software);

            var lines = raw.Lines.Select(line => (IReadOnlyList<(string, RectangleF)>)line.Words.Select(word =>
            {
                var r = word.BoundingRect;
                var box = new RectangleF((float)((r.X - padding) / scale), (float)((r.Y - padding) / scale),
                    (float)(r.Width / scale), (float)(r.Height / scale));
                return (word.Text, box);
            }).ToList()).ToList();
            return BuildResult(lines, engine.RecognizerLanguage.LanguageTag);
        }
        catch (Exception ex)
        {
            Log.Write("글자 인식 실패: " + ex.Message);
            return OcrExtractionResult.Failed(FailedMessage);
        }
    }

    /// <summary>사용자 언어를 먼저 쓰고, 안 되면 설치된 한국어, 영어 순으로 만든다. 하나도 없으면 null.</summary>
    private static OcrEngine? CreateEngine()
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine != null) return engine;
        var tag = PickFallbackLanguage(OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag));
        return tag == null ? null : OcrEngine.TryCreateFromLanguage(new Language(tag));
    }

    /// <summary>설치된 인식 언어 중 한국어, 영어 순으로 고른다. 둘 다 없으면 첫 번째 것, 목록이 비면 null.</summary>
    internal static string? PickFallbackLanguage(IEnumerable<string> available)
    {
        var tags = available.ToList();
        foreach (var primary in new[] { "ko", "en" })
        {
            var match = tags.FirstOrDefault(t => t.Equals(primary, StringComparison.OrdinalIgnoreCase)
                || t.StartsWith(primary + "-", StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return tags.FirstOrDefault();
    }

    /// <summary>인식에 넘길 확대 배율과 여백. 결과 이미지는 <paramref name="maxDimension"/> 을 넘지 않는다.</summary>
    internal static (double Scale, int Padding) PlanScale(Size size, int maxDimension)
    {
        long pixels = Math.Max(1L, (long)size.Width * size.Height);
        double scale = Math.Clamp(Math.Sqrt((double)MaxPreparedPixels / pixels), 1.0, MaxUpscale);
        int longest = Math.Max(1, Math.Max(size.Width, size.Height));
        scale = Math.Min(scale, Math.Max(1, maxDimension - Padding * 2) / (double)longest);
        return (scale, Padding);
    }

    private static SoftwareBitmap ToSoftwareBitmap(Bitmap image, double scale, int padding)
    {
        int width = Math.Max(1, (int)Math.Round(image.Width * scale));
        int height = Math.Max(1, (int)Math.Round(image.Height * scale));
        using var prepared = new Bitmap(width + padding * 2, height + padding * 2, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(prepared))
        using (var attributes = new ImageAttributes())
        {
            // 자유형 캡처의 투명한 부분이 검게 읽히지 않도록 불투명한 바탕 위에 그린다.
            g.Clear(BackgroundOf(image));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(image, new Rectangle(padding, padding, width, height), 0, 0, image.Width, image.Height,
                GraphicsUnit.Pixel, attributes);
        }

        var bytes = new byte[prepared.Width * prepared.Height * 4];
        var data = prepared.LockBits(new Rectangle(Point.Empty, prepared.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); }
        finally { prepared.UnlockBits(data); }
        return SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, prepared.Width, prepared.Height,
            BitmapAlphaMode.Premultiplied);
    }

    /// <summary>여백 색. 왼쪽 위 픽셀이 불투명하면 그 색, 아니면 흰색.</summary>
    private static Color BackgroundOf(Bitmap image)
    {
        var corner = image.GetPixel(0, 0);
        return corner.A == 255 ? corner : Color.White;
    }

    /// <summary>줄마다의 (글자, 위치) 목록을 결과 모델로 바꾼다.</summary>
    internal static OcrExtractionResult BuildResult(IReadOnlyList<IReadOnlyList<(string Text, RectangleF Bounds)>> lines, string languageTag)
    {
        var lineBoxes = new List<OcrLineBox>();
        var allWords = new List<OcrWordBox>();
        foreach (var line in lines)
        {
            int lineIndex = lineBoxes.Count;
            var words = line.Where(w => !string.IsNullOrWhiteSpace(w.Text))
                .Select((w, i) => new OcrWordBox(w.Text.Trim(), w.Bounds, lineIndex, i)).ToList();
            if (words.Count == 0) continue;
            var bounds = words.Skip(1).Aggregate(words[0].Bounds, (sum, w) => RectangleF.Union(sum, w.Bounds));
            lineBoxes.Add(new OcrLineBox(JoinWords(words), bounds, lineIndex, words));
            allWords.AddRange(words);
        }
        var full = string.Join(Environment.NewLine, lineBoxes.Select(l => l.Text));
        return new OcrExtractionResult(full, lineBoxes, allWords, languageTag, null);
    }

    /// <summary>
    /// 한 줄의 단어를 이어 붙인다. 한글·한자·가나가 낀 자리에서 사이가 아주 좁으면 한 어절로 보고 붙인다.
    /// 영문과 숫자끼리는 항상 띄운다.
    /// </summary>
    internal static string JoinWords(IReadOnlyList<OcrWordBox> words)
    {
        if (words.Count == 0) return "";
        float height = words.Max(w => w.Bounds.Height);
        var text = new StringBuilder(words[0].Text);
        for (int i = 1; i < words.Count; i++)
        {
            var previous = words[i - 1];
            var next = words[i];
            bool cjk = IsCjk(previous.Text[^1]) || IsCjk(next.Text[0]);
            bool touching = next.Bounds.Left - previous.Bounds.Right < height * JoinGapRatio;
            if (!(cjk && touching)) text.Append(' ');
            text.Append(next.Text);
        }
        return text.ToString();
    }

    private static bool IsCjk(char c) => c is
        (>= '가' and <= '힣') or (>= 'ㄱ' and <= 'ㆎ')     // 한글 음절, 낱자
        or (>= '぀' and <= 'ヿ') or (>= '㐀' and <= '鿿');    // 가나, 한자

    /// <summary>
    /// 끌어서 고른 영역에 걸친 단어만 줄 순서, 왼쪽부터의 순서로 이어 준다. 걸친 것이 없으면 빈 글.
    /// </summary>
    internal static string ExtractTextInRect(OcrExtractionResult result, RectangleF selectionRect)
        => string.Join(Environment.NewLine, WordsInRect(result, selectionRect)
            .GroupBy(w => w.LineIndex)
            .Select(line => JoinSelected(line.ToList())));

    /// <summary>고른 영역에 걸친 단어(줄, 왼쪽 순).</summary>
    internal static IReadOnlyList<OcrWordBox> WordsInRect(OcrExtractionResult result, RectangleF selectionRect)
    {
        var rect = RectangleF.FromLTRB(
            Math.Min(selectionRect.Left, selectionRect.Right), Math.Min(selectionRect.Top, selectionRect.Bottom),
            Math.Max(selectionRect.Left, selectionRect.Right), Math.Max(selectionRect.Top, selectionRect.Bottom));
        if (rect.Width <= 0 && rect.Height <= 0) return [];
        // 곧게 옆으로만 끌면 높이가 0 이 되므로 1px 두께로 본다.
        if (rect.Width <= 0) rect.Width = 1;
        if (rect.Height <= 0) rect.Height = 1;
        return result.Words.Where(w => w.Bounds.IntersectsWith(rect))
            .OrderBy(w => w.LineIndex).ThenBy(w => w.Bounds.Left).ToList();
    }

    /// <summary>한 줄에서 고른 단어를 잇는다. 중간에 건너뛴 단어가 있으면 그 자리는 띄운다.</summary>
    private static string JoinSelected(IReadOnlyList<OcrWordBox> words)
    {
        var parts = new List<string>();
        int start = 0;
        for (int i = 1; i <= words.Count; i++)
        {
            if (i < words.Count && words[i].WordIndex == words[i - 1].WordIndex + 1) continue;
            parts.Add(JoinWords(words.Skip(start).Take(i - start).ToList()));
            start = i;
        }
        return string.Join(" ", parts);
    }

    /// <summary>전체 복사 뒤에 보여 줄 안내와 성공 여부.</summary>
    internal static (string Message, bool Success) CopyNotice(OcrExtractionResult result)
    {
        if (result.ErrorMessage != null) return (result.ErrorMessage, false);
        if (!result.HasText) return (NoTextMessage, false);
        return ($"텍스트를 복사했습니다 ({result.Lines.Count}줄)", true);
    }
}
