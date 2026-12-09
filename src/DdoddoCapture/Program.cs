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

        // 시험용: 화면 전체를 한 번 찍어 지정한 파일로 저장하고 끝낸다(키 훅·창 없이 캡처 경로만 확인).
        if (args.Length == 2 && args[0] == "--selftest")
        {
            using var snap = ScreenGrabber.Grab(includeCursor: true);
            snap.OutputImage.Save(args[1], ImageFormat.Png);
            Console.WriteLine($"{snap.VirtualBounds} windows={snap.Windows.Count} monitors={snap.Monitors.Count}");
            return 0;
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
    public static bool SetImage(Bitmap image)
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.Bitmap, true, image);
                var png = new MemoryStream();
                image.Save(png, ImageFormat.Png);
                png.Position = 0;
                data.SetData("PNG", false, png);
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
}
