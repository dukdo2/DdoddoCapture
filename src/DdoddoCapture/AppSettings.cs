using System.Text.Json;
using Microsoft.Win32;

namespace DdoddoCapture;

public enum CaptureMode { Free, Window, Full }

internal sealed class AppSettings
{
    /// <summary>PrtSc 를 눌렀을 때 실행할, 가장 최근에 쓴 캡처 방식.</summary>
    public CaptureMode LastMode { get; set; } = CaptureMode.Free;
    /// <summary>자유 캡처에서 마지막에 쓴 모양(false: 사각형, true: 자유형).</summary>
    public bool LastLasso { get; set; }
    public string SaveFolder { get; set; } = DefaultSaveFolder;
    public string FileNamePattern { get; set; } = "캡처_{0:yyyyMMdd_HHmmss}";
    public bool AutoSave { get; set; } = true;
    public bool CopyToClipboard { get; set; } = true;
    public bool ShowPreview { get; set; } = true;
    public bool IncludeCursor { get; set; } = false;
    public bool ShowMagnifier { get; set; } = true;
    public string ThemeMode { get; set; } = "system";
    public int DelaySeconds { get; set; }
    public bool OpenAnnotatorAfterCapture { get; set; }
    public string RecordingFormat { get; set; } = "Mp4";
    public int RecordingFps { get; set; } = 24;
    /// <summary>보관함에 둘 최근 캡처 개수(1-100).</summary>
    public int MaxHistoryCount { get; set; } = CaptureHistoryStore.DefaultCount;
    /// <summary>편집 창에서 마지막으로 고른 선 굵기(1-24px).</summary>
    public int AnnotationStrokeWidth { get; set; } = AnnotationModel.NormalStroke;
    public HotkeyConfig Hotkeys { get; set; } = new();

    public static int NormalizeMaxHistoryCount(int count) => CaptureHistoryStore.Normalize(count);

    public static int NormalizeStrokeWidth(int width) => AnnotationModel.ClampStroke(width);

    public static string NormalizeThemeMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "light" => "light",
        "dark" => "dark",
        _ => "system",
    };

    public static int NormalizeDelaySeconds(int seconds) => seconds switch
    {
        3 => 3,
        5 => 5,
        _ => 0,
    };

    public static string DefaultSaveFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "또또캡처");

    public static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DdoddoCapture");

    /// <summary>보관함 오래된 항목의 PNG 를 내려 두는 캐시 폴더(PC 마다 다르므로 로밍하지 않는다).</summary>
    public static string HistorySpillDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DdoddoCapture", "history");

    private static string SettingsPath => Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions) ?? new();
                settings.ThemeMode = NormalizeThemeMode(settings.ThemeMode);
                settings.DelaySeconds = NormalizeDelaySeconds(settings.DelaySeconds);
                settings.MaxHistoryCount = NormalizeMaxHistoryCount(settings.MaxHistoryCount);
                settings.AnnotationStrokeWidth = NormalizeStrokeWidth(settings.AnnotationStrokeWidth);
                settings.Hotkeys ??= new HotkeyConfig();
                settings.Hotkeys.Normalize();
                return settings;
            }
        }
        catch
        {
            // 깨진 설정 파일은 기본값으로 시작한다.
        }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(SettingsDir);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, JsonOptions));
    }

    public string MakeFileName(DateTime time)
    {
        string name;
        try { name = string.Format(FileNamePattern, time); }
        catch (FormatException) { name = $"캡처_{time:yyyyMMdd_HHmmss}"; }
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    // ── 윈도우 시작 시 실행 (HKCU Run) ──
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "DdoddoCapture";

    private static string LegacyStartupShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "또또캡처.lnk");

    public static bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            if (key?.GetValue(RunValue) is string s && s.Contains(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                return true;
            return File.Exists(LegacyStartupShortcut);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(RunValue, $"\"{Application.ExecutablePath}\"");
            else key.DeleteValue(RunValue, false);
            try { if (File.Exists(LegacyStartupShortcut)) File.Delete(LegacyStartupShortcut); } catch { }
        }
    }

    /// <summary>윈도우 11 "Print Screen 키로 캡처 도구 열기" 설정이 켜져 있는지.</summary>
    public static bool IsSnippingToolOnPrintScreen()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard");
        return key?.GetValue("PrintScreenKeyForSnippingEnabled") is int v && v != 0;
    }
}
