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
    private readonly System.Windows.Forms.Timer _laterTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _memoryTrimTimer = new() { Interval = 4000 };
    private readonly Queue<Action> _laterActions = new();
    private readonly ContextMenuStrip _menu = new();
    private Font? _menuBoldFont;
    private OverlayForm? _overlay;
    private ToastForm? _toast;
    private SettingsForm? _settingsForm;
    private AboutForm? _aboutForm;
    private HistoryForm? _historyForm;
    private readonly List<PinForm> _pins = [];
    private readonly CaptureHistoryStore _history;
    private ReleaseInfo? _availableRelease;
    private bool _busy;
    private bool _annotationOpen;
    private bool _exiting;
    private bool _recordingSelection;
    private ScreenRecorder? _recorder;
    private RecordingHudForm? _recordingHud;
    private int _delayRemaining;
    private CaptureMode _delayedMode;

    public TrayContext()
    {
        _invoker.CreateControl();
        _ = _invoker.Handle;
        CaptureHistoryStore.CleanSpillDirectory(); // 이전 실행이 남긴 캐시 파일 정리
        _history = new CaptureHistoryStore(_settings.MaxHistoryCount);
        _laterTimer.Tick += (_, _) =>
        {
            _laterTimer.Stop();
            while (_laterActions.Count > 0) _laterActions.Dequeue()();
        };
        _memoryTrimTimer.Tick += (_, _) =>
        {
            _memoryTrimTimer.Stop();
            if (_busy || _annotationOpen || _overlay is { IsDisposed: false } ||
                _historyForm is { IsDisposed: false } || _settingsForm is { IsDisposed: false } ||
                _aboutForm is { IsDisposed: false } || _pins.Count > 0)
                return;

            _history.ReleaseThumbnails();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
            Native.TrimProcessMemory();
        };

        _icon = LoadIcon();
        var menu = _menu;
        _menuBoldFont = new Font(SystemFonts.MenuFont ?? SystemFonts.DefaultFont, FontStyle.Bold);
        var modes = new[]
        {
            (Mode: CaptureMode.Free, Item: new ToolStripMenuItem("자유 캡처")),
            (Mode: CaptureMode.Window, Item: new ToolStripMenuItem("창 캡처")),
            (Mode: CaptureMode.Full, Item: new ToolStripMenuItem("전체 화면 캡처")),
        };
        menu.Items.Add(new ToolStripMenuItem("보관함 열기", null, (_, _) => Later(ShowHistory)) { Font = _menuBoldFont });
        menu.Items.Add(new ToolStripSeparator());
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
            bool plainPrtSc = _settings.Hotkeys.Trigger == Keys.PrintScreen;
            modes[0].Item.Text = plainPrtSc ? "자유 캡처 (Shift+PrtSc)" : "자유 캡처";
            modes[1].Item.Text = plainPrtSc ? "창 캡처 (Alt+PrtSc)" : "창 캡처";
            modes[2].Item.Text = plainPrtSc ? "전체 화면 캡처 (Ctrl+PrtSc)" : "전체 화면 캡처";
        };
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("화면 녹화…", null, (_, _) => Later(BeginRecordingSelection));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("저장 폴더 열기", null, (_, _) => OpenSaveFolder());
        menu.Items.Add("옵션…", null, (_, _) => ShowSettings());
        menu.Items.Add("또또캡처 정보...", null, (_, _) => ShowAbout());
        menu.Items.Add("바뀐 점...", null, (_, _) => Later(() => _ = ShowNotesAsync()));
        menu.Items.Add("업데이트 확인", null, (_, _) => Later(() => _ = CheckForUpdatesManuallyAsync()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("종료", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = _icon,
            Text = IdleTip(),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Later(() => RunOverlay(_settings.LastMode));
        };

        _hook = new KeyboardHook(_invoker) { Hotkeys = _settings.Hotkeys };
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
            _tray.Text = IdleTip();
            RunNow(_delayedMode);
        };
        _hook.TriggerPressed += OnTrigger;
        if (!_hook.Install())
        {
            _tray.ShowBalloonTip(5000, "또또캡처", "호출 키를 가로채지 못했습니다. 트레이 메뉴로 캡처할 수 있습니다.", ToolTipIcon.Warning);
        }
        else if (_settings.Hotkeys.Trigger == Keys.PrintScreen && AppSettings.IsSnippingToolOnPrintScreen())
        {
            _tray.ShowBalloonTip(6000, "또또캡처",
                "윈도우 설정의 'Print Screen 키로 화면 캡처 열기'가 켜져 있습니다. 겹치면 설정 > 접근성 > 키보드에서 꺼 주세요.",
                ToolTipIcon.Info);
        }
        else
        {
            _tray.ShowBalloonTip(2500, "또또캡처", $"실행 중입니다. {HotkeyConfig.Format(_settings.Hotkeys.Trigger)} 를 누르면 캡처합니다.", ToolTipIcon.None);
        }
        Log.Write("시작");
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (_availableRelease != null) ShowNotes(_availableRelease);
        };
        _ = CheckForUpdatesInBackgroundAsync();
    }

    private string IdleTip() => $"또또캡처 - {HotkeyConfig.Format(_settings.Hotkeys.Trigger)} 로 방식 선택";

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
        _laterActions.Enqueue(action);
        _laterTimer.Stop();
        _laterTimer.Start();
    }

    private void OnTrigger(Keys mods)
    {
        if (_busy) return;
        var decision = CaptureTriggerPolicy.ResolveTrigger(_settings.Hotkeys.Trigger, mods, _settings.LastMode);
        if (decision.InstantFull) Run(CaptureMode.Full);
        else RunOverlay(decision.OverlayMode);
    }

    private void RunOverlay(CaptureMode mode) => ScheduleCapture(mode == CaptureMode.Full ? CaptureMode.Free : mode, _settings.DelaySeconds);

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
        if (mode == CaptureMode.Full) return;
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
            var overlay = new OverlayForm(snap, mode, _recordingSelection ? false : _settings.LastLasso, _settings.ShowMagnifier, _settings.Hotkeys);
            overlay.HistoryRequested += () => _invoker.BeginInvoke(ShowHistory);
            overlay.SettingsRequested += () => _invoker.BeginInvoke(ShowSettings);
            overlay.RecordingRequested += () =>
            {
                _recordingSelection = true;
                try { _invoker.BeginInvoke(() => RunNow(CaptureMode.Free)); } catch (InvalidOperationException) { }
            };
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
                Remember(overlay.Mode, overlay.Lasso);
                if (_recordingSelection)
                {
                    _recordingSelection = false;
                    if (result?.ScreenBounds is { Width: >= RecordingMath.MinSide, Height: >= RecordingMath.MinSide } bounds)
                        StartRecording(bounds);
                    else if (result != null)
                    {
                        result.Image.Dispose();
                        _tray.ShowBalloonTip(3500, "또또캡처", "녹화 영역은 가로와 세로가 각각 64픽셀 이상이어야 합니다.", ToolTipIcon.Info);
                    }
                }
                else if (result != null) Deliver(result);
                ScheduleMemoryTrim();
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

    private void BeginRecordingSelection()
    {
        if (_busy) return;
        _recordingSelection = true;
        RunNow(CaptureMode.Free);
    }

    private void StartRecording(Rectangle bounds)
    {
        try
        {
            Directory.CreateDirectory(_settings.SaveFolder);
            var region = RecordingMath.EvenRegion(bounds, ScreenGrabber.VirtualScreen);
            var format = string.Equals(_settings.RecordingFormat, "Gif", StringComparison.OrdinalIgnoreCase) ? RecordingFormat.Gif : RecordingFormat.Mp4;
            var fps = format == RecordingFormat.Gif ? 12 : Math.Clamp(_settings.RecordingFps, 15, 30);
            var path = RecordingMath.UniquePath(_settings.SaveFolder, DateTime.Now, format);
            var recorder = new ScreenRecorder(new RecordingRequest(region, format, fps, path, _settings.IncludeCursor));
            var hud = new RecordingHudForm(recorder, _settings.ThemeMode);
            _recorder = recorder;
            _recordingHud = hud;
            recorder.Finished += result =>
            {
                if (_invoker.IsDisposed || !_invoker.IsHandleCreated) return;
                try { _invoker.BeginInvoke(() =>
                {
                    hud.CloseByApp();
                    hud.Dispose();
                    recorder.Dispose();
                    _recordingHud = null;
                    _recorder = null;
                    if (result.Path != null) new RecordingDoneForm(result, _settings.ThemeMode).Show();
                    else if (result.Reason == RecordingStopReason.Error) Fail(new InvalidOperationException(result.Error ?? "녹화를 저장하지 못했습니다."));
                }); }
                catch (InvalidOperationException) { }
            };
            recorder.Start();
            hud.Show();
            _tray.Text = "또또캡처 - 녹화 중";
        }
        catch (Exception ex) { _busy = false; _recorder?.Dispose(); _recorder = null; Fail(ex); }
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
            // PNG 는 한 번만 인코딩하고 파일·클립보드·보관함이 같은 바이트를 쓴다.
            var png = PngCodec.Encode(result.Image);
            if (_settings.AutoSave)
            {
                savedPath = Save(result, png);
                notes.Add("파일로 저장됨");
            }
            // 클립보드 복사는 항상 한다(바로 Ctrl+V). 보관함에도 함께 넣는다.
            bool copied = ClipboardHelper.SetImage(result.Image, png);
            notes.Add(copied ? "클립보드에 복사됨" : "클립보드 복사 실패");
            var stored = _history.Add(result.Image, result.Kind, result.Time, savedPath, png);
            Log.Write($"{result.KindName} 캡처 {result.Image.Width}x{result.Image.Height} {savedPath}");
            if (_settings.ShowPreview)
            {
                notes.Add("눌러서 보관함 열기");
                _toast = new ToastForm(result.Image, $"{result.KindName} 캡처  {result.Image.Width} × {result.Image.Height}",
                    string.Join("\n", notes), savedPath, ShowHistory,
                    () =>
                    {
                        // 토스트가 닫힌 뒤에도 쓸 수 있게 보관함 항목에서 이미지를 다시 꺼낸다.
                        using var image = stored.LoadImage();
                        PinImage(image);
                    });
                _toast.FormClosed += (s, _) => { if (ReferenceEquals(_toast, s)) _toast = null; ((Form)s!).Dispose(); };
                _toast.Show();
            }
            if (_settings.OpenAnnotatorAfterCapture) OpenAnnotator(result.Image, result.Kind);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            result.Image.Dispose();
            ScheduleMemoryTrim();
        }
    }

    private void OpenAnnotator(Bitmap image, CaptureKind kind)
    {
        using var editor = new AnnotationForm(image, _settings.ThemeMode, AppSettings.NormalizeStrokeWidth(_settings.AnnotationStrokeWidth))
        {
            // 마지막으로 고른 굵기를 기억해 다음 편집 창에서 이어 쓴다.
            StrokeWidthChanged = width =>
            {
                _settings.AnnotationStrokeWidth = AppSettings.NormalizeStrokeWidth(width);
                try { _settings.Save(); } catch (Exception ex) { Log.Write($"굵기 설정 저장 실패: {ex.Message}"); }
            },
            // 원본은 보관함에 그대로 두고, 편집본을 맨 앞에 새 항목으로 넣는다.
            SavedToHistory = (edited, png) =>
            {
                _history.Add(edited, kind, DateTime.Now, null, png);
                if (_historyForm != null && !_historyForm.IsDisposed) _historyForm.ShowMessage("편집한 이미지를 보관함에 저장했습니다");
            },
            PinRequested = PinImage,
        };
        _annotationOpen = true;
        try { editor.ShowDialog(); }
        finally
        {
            _annotationOpen = false;
            ScheduleMemoryTrim();
        }
    }

    /// <summary>이미지를 항상 위 창으로 화면에 고정한다. 창이 복사본을 들고 있어 넘긴 이미지는 바로 닫아도 된다.</summary>
    private void PinImage(Bitmap image)
    {
        try
        {
            var pin = new PinForm(image, _settings.SaveFolder, _settings.MakeFileName);
            _pins.Add(pin);
            pin.FormClosed += (_, _) => { _pins.Remove(pin); pin.Dispose(); ScheduleMemoryTrim(); };
            pin.Show();
            pin.Activate();
        }
        catch (Exception ex) { Fail(ex); }
    }

    private string Save(CaptureResult result, byte[] png)
    {
        Directory.CreateDirectory(_settings.SaveFolder);
        var baseName = _settings.MakeFileName(result.Time);
        var path = Path.Combine(_settings.SaveFolder, baseName + ".png");
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(_settings.SaveFolder, $"{baseName}_{i}.png");
        File.WriteAllBytes(path, png);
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
        _settingsForm = new SettingsForm(_settings, paused => _hook.SuspendCapture = paused,
            () => _ = ShowNotesAsync(), ShowAbout);
        _settingsForm.Applied += OnSettingsApplied;
        _settingsForm.FormClosed += (_, _) =>
        {
            _hook.SuspendCapture = false;
            _settingsForm?.Dispose();
            _settingsForm = null;
            ScheduleMemoryTrim();
        };
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    private void OnSettingsApplied()
    {
        _hook.Hotkeys = _settings.Hotkeys;
        _tray.Text = IdleTip();
        _history.Resize(_settings.MaxHistoryCount);
        _historyForm?.RefreshList();
    }

    private void ShowHistory()
    {
        CloseToast();
        if (_historyForm != null && !_historyForm.IsDisposed)
        {
            if (_historyForm.WindowState == FormWindowState.Minimized) _historyForm.WindowState = FormWindowState.Normal;
            _historyForm.RefreshList();
            _historyForm.SelectLatest();
            _historyForm.Activate();
            return;
        }
        _historyForm = new HistoryForm(_history, _settings, ShowSettings, () => _ = ShowNotesAsync(), ShowAbout, PinImage);
        _historyForm.FormClosed += (_, _) =>
        {
            _historyForm?.Dispose();
            _historyForm = null;
            ScheduleMemoryTrim();
        };
        _historyForm.Show();
        _historyForm.SelectLatest();
        _historyForm.Activate();
    }

    private void ScheduleMemoryTrim()
    {
        if (_exiting) return;
        _memoryTrimTimer.Stop();
        _memoryTrimTimer.Start();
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
            ScheduleMemoryTrim();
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
        _exiting = true;
        Log.Write("종료");
        _hook.Dispose();
        _delayTimer.Stop();
        _delayTimer.Dispose();
        _laterTimer.Stop();
        _laterTimer.Dispose();
        _memoryTrimTimer.Stop();
        _memoryTrimTimer.Dispose();
        _laterActions.Clear();
        _overlay?.Close();
        _recorder?.Cancel();
        _recorder?.Wait(TimeSpan.FromSeconds(10));
        _recordingHud?.CloseByApp();
        CloseToast();
        _settingsForm?.Close();
        _aboutForm?.Close();
        _historyForm?.Close();
        foreach (var pin in _pins.ToList()) pin.Close();
        _history.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _menuBoldFont?.Dispose();
        _icon.Dispose();
        _invoker.Dispose();
        base.ExitThreadCore();
    }
}
