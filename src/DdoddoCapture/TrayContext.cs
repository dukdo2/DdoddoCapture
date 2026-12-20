using System.Diagnostics;
using System.Drawing.Imaging;

namespace DdoddoCapture;

/// <summary>트레이에 상주하며 PrtSc 를 받아 캡처를 진행한다.</summary>
internal sealed class TrayContext : ApplicationContext
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly NotifyIcon _tray;
    private readonly Control _invoker = new();
    private readonly KeyboardHook _hook;
    private readonly Icon _icon;
    private readonly System.Windows.Forms.Timer _delayTimer = new() { Interval = 1000 };
    private OverlayForm? _overlay;
    private ToastForm? _toast;
    private SettingsForm? _settingsForm;
    private AboutForm? _aboutForm;
    private ReleaseInfo? _availableRelease;
    private Bitmap? _lastCapture;
    private bool _busy;
    private int _delayRemaining;
    private CaptureMode _delayedMode;

    public TrayContext()
    {
        _invoker.CreateControl();
        _ = _invoker.Handle;

        _icon = LoadIcon();
        var menu = new ContextMenuStrip();
        var modes = new[]
        {
            (Mode: CaptureMode.Free, Item: new ToolStripMenuItem("자유 캡처 (Shift+PrtSc)")),
            (Mode: CaptureMode.Window, Item: new ToolStripMenuItem("창 캡처 (Alt+PrtSc)")),
            (Mode: CaptureMode.Full, Item: new ToolStripMenuItem("전체 화면 캡처 (Ctrl+PrtSc)")),
        };
        foreach (var (mode, item) in modes)
        {
            item.Click += (_, _) => Later(() => Run(mode));
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("지연 캡처 (3초)", null, (_, _) => Later(() => ScheduleCapture(_settings.LastMode, 3)));
        menu.Items.Add("지연 캡처 (5초)", null, (_, _) => Later(() => ScheduleCapture(_settings.LastMode, 5)));
        menu.Opening += (_, _) =>
        {
            foreach (var (mode, item) in modes) item.Checked = mode == _settings.LastMode;
        };
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("저장 폴더 열기", null, (_, _) => OpenSaveFolder());
        menu.Items.Add("설정…", null, (_, _) => ShowSettings());
        menu.Items.Add("또또캡처 정보...", null, (_, _) => ShowAbout());
        menu.Items.Add("바뀐 점...", null, (_, _) => Later(() => _ = ShowNotesAsync()));
        menu.Items.Add("업데이트 확인", null, (_, _) => Later(() => _ = CheckForUpdatesManuallyAsync()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("종료", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = _icon,
            Text = "또또캡처 - PrtSc 로 캡처",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Later(() => Run(_settings.LastMode));
        };

        _hook = new KeyboardHook(_invoker);
        _delayTimer.Tick += (_, _) =>
        {
            _delayRemaining--;
            if (_delayRemaining > 0)
            {
                _tray.Text = $"또또캡처 - {_delayRemaining}초 뒤 캡처";
                return;
            }
            _delayTimer.Stop();
            _busy = false;
            _tray.Text = "또또캡처 - PrtSc 로 캡처";
            RunNow(_delayedMode);
        };
        _hook.PrintScreenPressed += OnPrintScreen;
        if (!_hook.Install())
        {
            _tray.ShowBalloonTip(5000, "또또캡처", "PrtSc 키를 가로채지 못했습니다. 트레이 메뉴로 캡처할 수 있습니다.", ToolTipIcon.Warning);
        }
        else if (AppSettings.IsSnippingToolOnPrintScreen())
        {
            _tray.ShowBalloonTip(6000, "또또캡처",
                "윈도우 설정의 'Print Screen 키로 화면 캡처 열기'가 켜져 있습니다. 겹치면 설정 > 접근성 > 키보드에서 꺼 주세요.",
                ToolTipIcon.Info);
        }
        else
        {
            _tray.ShowBalloonTip(2500, "또또캡처", "실행 중입니다. PrtSc 를 누르면 캡처합니다.", ToolTipIcon.None);
        }
        Log.Write("시작");
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (_availableRelease != null) ShowNotes(_availableRelease);
        };
        _ = CheckForUpdatesInBackgroundAsync();
    }

    private static Icon LoadIcon()
    {
        try
        {
            var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (icon != null) return icon;
        }
        catch { }
        return (Icon)SystemIcons.Application.Clone();
    }

    /// <summary>트레이 메뉴가 닫힌 뒤에 찍히도록 조금 늦춘다.</summary>
    private void Later(Action action)
    {
        var t = new System.Windows.Forms.Timer { Interval = 250 };
        t.Tick += (_, _) =>
        {
            t.Stop();
            t.Dispose();
            action();
        };
        t.Start();
    }

    private void OnPrintScreen(Keys mods)
    {
        if (_busy) return;
        if (mods.HasFlag(Keys.Control)) Run(CaptureMode.Full);
        else if (mods.HasFlag(Keys.Alt)) Run(CaptureMode.Window);
        else if (mods.HasFlag(Keys.Shift)) Run(CaptureMode.Free);
        else Run(_settings.LastMode);
    }

    private void Run(CaptureMode mode)
    {
        ScheduleCapture(mode, _settings.DelaySeconds);
    }

    private void ScheduleCapture(CaptureMode mode, int delaySeconds)
    {
        if (_busy) return;
        delaySeconds = AppSettings.NormalizeDelaySeconds(delaySeconds);
        if (delaySeconds > 0)
        {
            _busy = true;
            _delayedMode = mode;
            _delayRemaining = delaySeconds;
            _tray.Text = $"또또캡처 - {delaySeconds}초 뒤 캡처";
            _delayTimer.Start();
            return;
        }
        RunNow(mode);
    }

    private void RunNow(CaptureMode mode)
    {
        if (_busy) return;
        Remember(mode, _settings.LastLasso);
        if (mode == CaptureMode.Full) CaptureFullNow();
        else StartOverlay(mode);
    }

    private void Remember(CaptureMode mode, bool lasso)
    {
        if (_settings.LastMode == mode && _settings.LastLasso == lasso) return;
        _settings.LastMode = mode;
        _settings.LastLasso = lasso;
        try { _settings.Save(); }
        catch (Exception ex) { Log.Write("설정 저장 실패: " + ex.Message); }
    }

    private void StartOverlay(CaptureMode mode)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            CloseToast();
            var sw = Stopwatch.StartNew();
            var snap = ScreenGrabber.Grab(_settings.IncludeCursor);
            var overlay = new OverlayForm(snap, mode, _settings.LastLasso, _settings.ShowMagnifier);
            overlay.Completed += result =>
            {
                _hook.OverlayKeyFilter = null;
                overlay.Hide();
                _overlay = null;
                // 결과 비트맵은 따로 복사돼 있으므로 정지 화면은 닫으면서 버린다.
                overlay.BeginInvoke(() =>
                {
                    overlay.Close();
                    overlay.Dispose();
                    snap.Dispose();
                });
                _busy = false;
                Remember(result?.Kind == CaptureKind.FullScreen ? CaptureMode.Full : overlay.Mode, overlay.Lasso);
                if (result != null) Deliver(result);
            };
            _overlay = overlay;
            _hook.OverlayKeyFilter = k => _overlay?.HandleKey(k) ?? false;
            overlay.Show();
            Log.Write($"캡처 화면 표시({mode}) {snap.VirtualBounds} 창 {snap.Windows.Count}개, {sw.ElapsedMilliseconds}ms");
        }
        catch (Exception ex)
        {
            _busy = false;
            _hook.OverlayKeyFilter = null;
            Fail(ex);
        }
    }

    private void CaptureFullNow()
    {
        if (_busy) return;
        try
        {
            CloseToast();
            using var snap = ScreenGrabber.Grab(_settings.IncludeCursor);
            var bmp = snap.OutputImage.Clone(new Rectangle(Point.Empty, snap.OutputImage.Size), PixelFormat.Format32bppArgb);
            Deliver(new CaptureResult(bmp, CaptureKind.FullScreen, snap.Time));
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void Deliver(CaptureResult result)
    {
        string? savedPath = null;
        var notes = new List<string>();
        try
        {
            if (_settings.AutoSave)
            {
                savedPath = Save(result);
                notes.Add("저장: " + Path.GetFileName(savedPath));
            }
            if (_settings.CopyToClipboard)
            {
                if (ClipboardHelper.SetImage(result.Image)) notes.Add("클립보드에 복사됨");
                else notes.Add("클립보드 복사 실패");
            }
            _lastCapture?.Dispose();
            _lastCapture = (Bitmap)result.Image.Clone();
            Log.Write($"{result.KindName} 캡처 {result.Image.Width}x{result.Image.Height} {savedPath}");
            if (_settings.ShowPreview)
            {
                _toast = new ToastForm(result.Image, $"{result.KindName} 캡처  {result.Image.Width} × {result.Image.Height}",
                    string.Join("\n", notes), savedPath, OpenAnnotator);
                _toast.FormClosed += (s, _) => { if (ReferenceEquals(_toast, s)) _toast = null; ((Form)s!).Dispose(); };
                _toast.Show();
            }
            if (_settings.OpenAnnotatorAfterCapture) OpenAnnotator();
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            result.Image.Dispose();
        }
    }

    private void OpenAnnotator()
    {
        if (_lastCapture == null) return;
        using var editor = new AnnotationForm(_lastCapture, _settings.ThemeMode);
        editor.ShowDialog();
    }

    private string Save(CaptureResult result)
    {
        Directory.CreateDirectory(_settings.SaveFolder);
        var baseName = _settings.MakeFileName(result.Time);
        var path = Path.Combine(_settings.SaveFolder, baseName + ".png");
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(_settings.SaveFolder, $"{baseName}_{i}.png");
        result.Image.Save(path, ImageFormat.Png);
        return path;
    }

    private void CloseToast()
    {
        if (_toast != null && !_toast.IsDisposed) _toast.Close();
        _toast = null;
    }

    private void OpenSaveFolder()
    {
        try
        {
            Directory.CreateDirectory(_settings.SaveFolder);
            Process.Start(new ProcessStartInfo(_settings.SaveFolder) { UseShellExecute = true });
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void ShowSettings()
    {
        if (_settingsForm != null && !_settingsForm.IsDisposed)
        {
            _settingsForm.Activate();
            return;
        }
        _settingsForm = new SettingsForm(_settings);
        _settingsForm.FormClosed += (_, _) => { _settingsForm?.Dispose(); _settingsForm = null; };
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    private void ShowAbout()
    {
        if (_aboutForm != null && !_aboutForm.IsDisposed)
        {
            if (_aboutForm.WindowState == FormWindowState.Minimized) _aboutForm.WindowState = FormWindowState.Normal;
            _aboutForm.Activate();
            return;
        }
        _aboutForm = new AboutForm(_settings.ThemeMode);
        _aboutForm.FormClosed += (_, _) =>
        {
            _aboutForm?.Dispose();
            _aboutForm = null;
        };
        _aboutForm.Show();
        _aboutForm.Activate();
    }

    private async Task CheckForUpdatesInBackgroundAsync()
    {
        var release = await UpdateChecker.GetUpdateAsync().ConfigureAwait(false);
        if (release == null || _invoker.IsDisposed || !_invoker.IsHandleCreated) return;
        try
        {
            _invoker.BeginInvoke(() =>
            {
                _availableRelease = release;
                _tray.ShowBalloonTip(8000, "또또캡처 업데이트", $"새 버전 {release.Version}이 있습니다. 눌러서 다운로드 안내를 확인하세요.", ToolTipIcon.Info);
            });
        }
        catch (InvalidOperationException) { }
    }

    private async Task CheckForUpdatesManuallyAsync()
    {
        var latest = await UpdateChecker.GetLatestAsync();
        if (_tray == null) return;
        if (latest == null)
        {
            MessageBox.Show("업데이트 정보를 가져오지 못했습니다. 인터넷 연결을 확인한 뒤 다시 시도해 주세요.", "업데이트 확인", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else if (UpdateChecker.CompareVersions(latest.Version, UpdateChecker.CurrentVersion) <= 0)
        {
            MessageBox.Show($"현재 최신 버전({UpdateChecker.CurrentVersion})을 사용하고 있습니다.", "업데이트 확인", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            var answer = MessageBox.Show($"새 버전 {latest.Version}을(를) 찾았습니다.\n바뀐 점과 다운로드 안내를 볼까요?", "업데이트 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer == DialogResult.Yes) ShowNotes(latest);
        }
    }

    private async Task ShowNotesAsync()
    {
        var release = await UpdateChecker.GetLatestAsync();
        ShowNotes(release);
    }

    private void ShowNotes(ReleaseInfo? release)
    {
        using var notes = new NotesForm(release, _settings.ThemeMode);
        notes.ShowDialog();
    }

    private void Fail(Exception ex)
    {
        Log.Write("오류: " + ex);
        _tray.ShowBalloonTip(5000, "또또캡처", "캡처 중 문제가 생겼습니다: " + ex.Message, ToolTipIcon.Error);
    }

    protected override void ExitThreadCore()
    {
        Log.Write("종료");
        _hook.Dispose();
        _delayTimer.Stop();
        _delayTimer.Dispose();
        _overlay?.Close();
        CloseToast();
        _settingsForm?.Close();
        _aboutForm?.Close();
        _lastCapture?.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _icon.Dispose();
        _invoker.Dispose();
        base.ExitThreadCore();
    }
}
