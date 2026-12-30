using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DdoddoCapture;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (ScreenshotCommand.TryGetOutputPath(args, out var screenshotPath))
            return ScreenshotCommand.Run(screenshotPath);

        // 시험용: 화면 전체를 한 번 찍어 지정한 파일로 저장하고 끝낸다(키 훅·창 없이 캡처 경로만 확인).
        if (args.Length == 2 && args[0] == "--selftest")
        {
            using var snap = ScreenGrabber.Grab(includeCursor: true);
            snap.OutputImage.Save(args[1], ImageFormat.Png);
            Console.WriteLine($"{snap.VirtualBounds} windows={snap.Windows.Count} monitors={snap.Monitors.Count}");
            return 0;
        }

        // 시험용: 이미지 파일의 글자를 읽어 텍스트 파일로 남긴다(배포본에서 글자 인식이 되는지 확인). 클립보드는 건드리지 않는다.
        if (args.Length == 3 && args[0] == "--ocr-selftest")
        {
            using var image = new Bitmap(args[1]);
            var result = OcrService.RecognizeAsync(image).GetAwaiter().GetResult();
            File.WriteAllText(args[2], result.ErrorMessage ?? $"[{result.LanguageTag}] {result.Lines.Count}{Environment.NewLine}{result.FullText}");
            return result.ErrorMessage == null ? 0 : 1;
        }

        using var mutex = new Mutex(true, @"Local\DdoddoCapture.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("또또캡처가 이미 실행 중입니다. 트레이 아이콘을 확인하세요.", "또또캡처", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        Application.ThreadException += (_, e) => Log.Write("UI 예외: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("처리 안 된 예외: " + e.ExceptionObject);

        Application.Run(new TrayContext());
        return 0;
    }
}

/// <summary>문서용 대표 화면을 개인정보 없이 렌더링한다.</summary>
internal static class ScreenshotCommand
{
    internal static bool TryGetOutputPath(string[] args, out string path)
    {
        path = "";
        if (args.Length != 2 || !string.Equals(args[0], "--capture-screenshot", StringComparison.Ordinal)) return false;
        path = args[1];
        return !string.IsNullOrWhiteSpace(path);
    }

    internal static int Run(string path)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            using var store = new CaptureHistoryStore(20);
            for (int i = 0; i < 5; i++)
            {
                using var image = MakeSampleImage(i);
                store.Add(image, i == 0 ? CaptureKind.Region : CaptureKind.Window,
                    new DateTime(2026, 12, 25, 10, 24 - i * 3, 0));
            }

            var settings = new AppSettings { ThemeMode = "dark" };
            using var form = new HistoryForm(store, settings, () => { }, () => { }, () => { }, _ => { });
            // dotnet 으로 띄웠을 때도 앱 아이콘이 보이게 옆의 실행 파일에서 아이콘을 읽는다.
            try
            {
                var exe = Path.ChangeExtension(typeof(Program).Assembly.Location, ".exe");
                if (File.Exists(exe)) form.Icon = Icon.ExtractAssociatedIcon(exe);
            }
            catch { }
            form.Shown += (_, _) => form.BeginInvoke(() =>
            {
                try
                {
                    using var rendered = new Bitmap(form.ClientSize.Width, form.ClientSize.Height);
                    form.DrawToBitmap(rendered, new Rectangle(Point.Empty, rendered.Size));
                    rendered.Save(fullPath, ImageFormat.Png);
                }
                catch (Exception ex)
                {
                    Log.Write("대표 화면 저장 실패: " + ex);
                }
                finally { form.Close(); }
            });
            Application.Run(form);
            return File.Exists(fullPath) ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static Bitmap MakeSampleImage(int variant)
    {
        var image = new Bitmap(1200, 760);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(245, 247, 250));
        using var top = new SolidBrush(Color.FromArgb(30, 41, 59));
        g.FillRectangle(top, 0, 0, image.Width, 78);
        using var titleFont = new Font("맑은 고딕", 27, FontStyle.Bold);
        using var normalFont = new Font("맑은 고딕", 18);
        using var smallFont = new Font("맑은 고딕", 14);
        g.DrawString(variant == 0 ? "작업 공간" : "아이디어 노트", titleFont, Brushes.White, 54, 18);
        g.DrawString("오늘의 할 일", titleFont, Brushes.Black, 68, 126);
        var labels = new[] { "자료를 정리하고 중요한 내용을 표시해요", "필요한 부분을 캡처해 바로 공유해요", "편집한 이미지는 원본과 함께 보관해요" };
        for (int i = 0; i < labels.Length; i++)
        {
            int y = 220 + i * 112;
            using var card = new SolidBrush(Color.White);
            using var border = new Pen(Color.FromArgb(220, 226, 232), 2);
            g.FillRectangle(card, 68, y, 1060, 82);
            g.DrawRectangle(border, 68, y, 1060, 82);
            using var accent = new SolidBrush(i == variant % 3 ? Color.FromArgb(14, 165, 233) : Color.FromArgb(148, 163, 184));
            g.FillEllipse(accent, 94, y + 26, 28, 28);
            g.DrawString(labels[(i + variant) % labels.Length], normalFont, Brushes.Black, 145, y + 23);
        }
        g.DrawString("또또캡처 예시 화면 · 개인 정보 없음", smallFont, Brushes.Gray, 68, 690);

        // 편집 도구 예시: 형광펜, 번호 배지, 화살표, 글자
        var red = AnnotationModel.Palette[0];
        var notes = new List<Annotation>
        {
            new(AnnotationTool.Highlighter, new Point(140, 238), new Point(760, 284), AnnotationModel.Palette[2]),
            new(AnnotationTool.StepNumber, new Point(40, 261), new Point(40, 261), red, 4, null, 1),
            new(AnnotationTool.StepNumber, new Point(40, 373), new Point(40, 373), red, 4, null, 2),
            new(AnnotationTool.StepNumber, new Point(40, 485), new Point(40, 485), red, 4, null, 3),
            new(AnnotationTool.Arrow, new Point(900, 640), new Point(1000, 520), red, 4),
            new(AnnotationTool.Text, new Point(790, 640), new Point(790, 640), AnnotationModel.Palette[4], 4, "여기를 확인해요"),
        };
        var annotated = AnnotationRenderer.Render(image, notes);
        image.Dispose();
        return annotated;
    }
}

internal static class Log
{
    private static readonly object Gate = new();
    private static string PathName => Path.Combine(AppSettings.SettingsDir, "log.txt");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppSettings.SettingsDir);
                var fi = new FileInfo(PathName);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                File.AppendAllText(PathName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

internal static class ClipboardHelper
{
    /// <summary>
    /// 일반 비트맵과 PNG 를 함께 넣는다. PNG 형식이 있어야 자유형 캡처의 투명 부분이 살아 있는 프로그램이 있다.
    /// 다른 프로그램이 클립보드를 잡고 있으면 몇 번 다시 시도한다.
    /// </summary>
    /// <param name="png">이미 인코딩한 PNG 바이트. 없으면 한 번 인코딩한다.</param>
    public static bool SetImage(Bitmap image, byte[]? png = null)
    {
        png ??= PngCodec.Encode(image);
        for (int i = 0; i < 5; i++)
        {
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.Bitmap, true, image);
                // copy: true 로 넣으면 클립보드가 내용을 바로 가져가므로 스트림은 이 안에서 닫아도 된다.
                using var pngStream = new MemoryStream(png, writable: false);
                data.SetData("PNG", false, pngStream);
                Clipboard.SetDataObject(data, true);
                return true;
            }
            catch (ExternalException)
            {
                Thread.Sleep(60);
            }
        }
        return false;
    }

    /// <summary>글을 클립보드에 넣는다. 빈 글은 넣지 않는다.</summary>
    public static bool SetText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < 5; i++)
        {
            try
            {
                Clipboard.SetText(text, TextDataFormat.UnicodeText);
                return true;
            }
            catch (ExternalException)
            {
                Thread.Sleep(60);
            }
        }
        return false;
    }

    /// <summary>
    /// 이미지 파일 여러 개를 파일 목록으로 복사한다. 카카오톡 PC·탐색기·슬랙에 붙여넣으면 여러 장이 한 번에 들어간다.
    /// </summary>
    public static bool SetImageFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return false;
        var list = new System.Collections.Specialized.StringCollection();
        foreach (var path in paths) list.Add(path);
        for (int i = 0; i < 5; i++)
        {
            try
            {
                Clipboard.SetFileDropList(list);
                return true;
            }
            catch (ExternalException)
            {
                Thread.Sleep(60);
            }
        }
        return false;
    }
}
