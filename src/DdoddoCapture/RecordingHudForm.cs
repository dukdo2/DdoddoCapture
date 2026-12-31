using System.Diagnostics;

namespace DdoddoCapture;

/// <summary>녹화 창들의 배치(화면 좌표). 화면 없이 시험할 수 있는 순수 계산.</summary>
internal static class RecordingLayout
{
    public const int Border = 2;

    /// <summary>
    /// 빨간 테두리 창의 자리. 영역 바깥 <see cref="Border"/>px 이고, 영역이 화면 끝에 닿은 쪽은 안으로 들어온다
    /// (그 부분은 캡처 제외 설정 때문에 녹화에 담기지 않는다).
    /// </summary>
    public static Rectangle FrameBounds(Rectangle region, Rectangle virtualScreen)
    {
        var frame = Rectangle.Inflate(region, Border, Border);
        return Rectangle.Intersect(frame, virtualScreen);
    }

    /// <summary>조작 막대 자리: 영역 아래, 안 되면 위, 그것도 안 되면 영역 안 아래쪽.</summary>
    public static Point BarLocation(Rectangle region, Size bar, Rectangle workingArea, int gap)
    {
        int x = region.X + (region.Width - bar.Width) / 2;
        x = Math.Clamp(x, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - bar.Width));
        int y = region.Bottom + gap;
        if (y + bar.Height > workingArea.Bottom) y = region.Top - gap - bar.Height;
        if (y < workingArea.Top) y = Math.Min(region.Bottom, workingArea.Bottom) - gap - bar.Height;
        return new Point(x, Math.Max(workingArea.Top, y));
    }
}

/// <summary>녹화 범위를 알려 주는 빨간 점선 테두리. 클릭이 통과하고 포커스를 받지 않는다.</summary>
internal sealed class RecordingFrameForm : Form
{
    private readonly Rectangle _bounds;

    public RecordingFrameForm(Rectangle frameBounds)
    {
        _bounds = frameBounds;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(232, 62, 62);
        Bounds = frameBounds;
        Text = "또또캡처 녹화 범위";
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW
                          | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.SetLayeredWindowAttributes(Handle, 0, 255, Native.LWA_ALPHA);
        Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        var old = Region;
        Region = DashedRing(_bounds.Size);
        old?.Dispose();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_DPICHANGED || m.Msg == Native.WM_GETDPISCALEDSIZE)
        {
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>가장자리 2px 에 8px 선, 4px 틈의 점선만 남긴다. 안쪽은 창이 아니다.</summary>
    internal static Region DashedRing(Size size)
    {
        const int dash = 8, step = 12;
        var region = new Region(Rectangle.Empty);
        int b = RecordingLayout.Border;
        for (int x = 0; x < size.Width; x += step)
        {
            region.Union(new Rectangle(x, 0, Math.Min(dash, size.Width - x), b));
            region.Union(new Rectangle(x, size.Height - b, Math.Min(dash, size.Width - x), b));
        }
        for (int y = 0; y < size.Height; y += step)
        {
            region.Union(new Rectangle(0, y, b, Math.Min(dash, size.Height - y)));
            region.Union(new Rectangle(size.Width - b, y, b, Math.Min(dash, size.Height - y)));
        }
        return region;
    }
}

/// <summary>눌러도 포커스를 가져가지 않는 단추. 녹화 중인 프로그램이 계속 활성 상태로 남는다.</summary>
internal sealed class NoFocusButton : Button
{
    public NoFocusButton() => SetStyle(ControlStyles.Selectable, false);
}

/// <summary>녹화 중 조작 막대: 시간, 일시정지/재개, 중지(저장), 취소. 끌어서 옮길 수 있고 녹화에 담기지 않는다.</summary>
internal sealed class RecordingHudForm : Form
{
    private readonly ScreenRecorder _recorder;
    private readonly RecordingFrameForm _frame;
    private readonly Label _dot = new() { Text = "●", AutoSize = true };
    private readonly Label _time = new() { AutoSize = true };
    private readonly NoFocusButton _pause = new() { Text = "일시정지", AutoSize = true };
    private readonly NoFocusButton _stop = new() { Text = "중지", AutoSize = true };
    private readonly NoFocusButton _cancel = new() { Text = "취소", AutoSize = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 200 };
    private readonly ToolTip _tips = new();
    private Point? _dragFrom;
    private bool _closingByApp;

    internal string TimeText => _time.Text;
    internal Button PauseButton => _pause;
    internal Button StopButton => _stop;
    internal Button CancelRecordingButton => _cancel;

    public RecordingHudForm(ScreenRecorder recorder, string themeMode)
    {
        _recorder = recorder;
        _frame = new RecordingFrameForm(RecordingLayout.FrameBounds(recorder.Request.Region, SystemInformation.VirtualScreen));

        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "또또캡처 녹화";
        Font = new Font("맑은 고딕", 10f);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(1);

        var panel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Padding = new Padding(10, 6, 6, 6), Location = new Point(1, 1) };
        _dot.Margin = new Padding(0, 8, 2, 0);
        _time.Margin = new Padding(0, 7, 4, 0);
        _time.Font = new Font("맑은 고딕", 11f, FontStyle.Bold);
        _time.Text = "00:00";
        var format = new Label { Text = recorder.Request.Format == RecordingFormat.Gif ? "GIF" : "MP4", AutoSize = true, Margin = new Padding(2, 9, 10, 0), ForeColor = SystemColors.GrayText, Font = new Font("맑은 고딕", 8.5f, FontStyle.Bold) };
        foreach (var button in new[] { _pause, _stop, _cancel })
        {
            button.Margin = new Padding(3, 1, 3, 1);
            button.MinimumSize = new Size(64, 32);
        }
        _pause.MinimumSize = new Size(82, 32);
        panel.Controls.AddRange([_dot, _time, format, _pause, _stop, _cancel]);
        Controls.Add(panel);

        _tips.SetToolTip(_stop, "저장하고 끝냅니다");
        _tips.SetToolTip(_cancel, "저장하지 않고 버립니다");
        _pause.Click += (_, _) => TogglePause();
        _stop.Click += (_, _) => _recorder.Stop();
        _cancel.Click += (_, _) => _recorder.Cancel();
        foreach (Control handle in new Control[] { this, panel, _dot, _time, format })
        {
            handle.MouseDown += OnDragStart;
            handle.MouseMove += OnDragMove;
            handle.MouseUp += (_, _) => _dragFrom = null;
        }

        ThemeHelper.Apply(this, themeMode);
        BackColor = ThemeHelper.GetPalette(themeMode).CardBorder; // 1px 테두리
        panel.BackColor = ThemeHelper.GetPalette(themeMode).Background;
        _dot.ForeColor = Color.FromArgb(232, 62, 62);
        ThemeHelper.SetPrimary(_stop, true);

        _timer.Tick += (_, _) => UpdateTime();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _frame.Show();
        var region = _recorder.Request.Region;
        var area = Screen.FromRectangle(region).WorkingArea;
        // 다른 배율 모니터로 옮기면 크기가 다시 정해지므로 두 번 맞춘다.
        for (int i = 0; i < 2; i++)
            Location = RecordingLayout.BarLocation(region, Size, area, (int)(10 * DeviceDpi / 96f));
        _timer.Start();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE)
        {
            m.Result = Native.MA_NOACTIVATE;
            return;
        }
        base.WndProc(ref m);
    }

    private void TogglePause()
    {
        if (_recorder.IsPaused) _recorder.Resume();
        else _recorder.Pause();
        _pause.Text = _recorder.IsPaused ? "재개" : "일시정지";
        UpdateTime();
    }

    private void UpdateTime()
    {
        var elapsed = _recorder.Elapsed;
        _time.Text = RecordingMath.FormatElapsed(elapsed);
        _dot.ForeColor = _recorder.IsPaused ? Color.FromArgb(160, 167, 176) : Color.FromArgb(232, 62, 62);
    }

    private void OnDragStart(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) _dragFrom = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top);
    }

    private void OnDragMove(object? sender, MouseEventArgs e)
    {
        if (_dragFrom is { } from) Location = new Point(Cursor.Position.X - from.X, Cursor.Position.Y - from.Y);
    }

    public void CloseByApp()
    {
        _closingByApp = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_closingByApp)
        {
            // 윈도우를 끄거나 창이 밖에서 닫히면 파일을 마무리한다.
            _recorder.Stop();
            _recorder.Wait(TimeSpan.FromSeconds(10));
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _tips.Dispose();
            _frame.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>녹화를 저장한 뒤 오른쪽 아래에 뜨는 알림: 폴더 열기, 파일 복사, 닫기.</summary>
internal sealed class RecordingDoneForm : Form
{
    private readonly string _path;
    private readonly bool _dark;
    private readonly PillToast _pill = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 10000 };

    internal Button OpenFolderButton { get; }
    internal Button CopyButton { get; }

    /// <summary>파일 목록 복사. 시험에서는 클립보드를 건드리지 않게 바꿔 끼운다.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<IReadOnlyList<string>, bool> CopyFiles { get; set; } = ClipboardHelper.SetImageFiles;

    public RecordingDoneForm(RecordingResult result, string themeMode)
    {
        _path = result.Path ?? throw new ArgumentException("저장된 파일이 없습니다.", nameof(result));
        _dark = ThemeHelper.IsDark(themeMode);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        Text = "또또캡처";
        Font = new Font("맑은 고딕", 10f);
        ClientSize = new Size(380, 176);

        var title = new Label
        {
            Text = result.Reason switch
            {
                RecordingStopReason.TimeLimit => "최대 시간이 되어 녹화를 저장했습니다",
                RecordingStopReason.DiskFull => "저장 공간이 부족해 녹화를 끝냈습니다",
                RecordingStopReason.Error => "문제가 생겨 그때까지의 녹화를 저장했습니다",
                _ => "녹화를 저장했습니다",
            },
            Location = new Point(14, 12),
            Size = new Size(352, 22),
            AutoEllipsis = true,
            Font = new Font("맑은 고딕", 10.5f, FontStyle.Bold),
        };
        long bytes = 0;
        try { bytes = new FileInfo(_path).Length; } catch (IOException) { }
        var detail = new Label
        {
            Text = $"{Path.GetFileName(_path)}\n{RecordingMath.FormatElapsed(result.Duration)} · {FormatSize(bytes)}",
            Location = new Point(14, 40),
            Size = new Size(352, 40),
            AutoEllipsis = true,
            ForeColor = SystemColors.GrayText,
        };
        OpenFolderButton = new Button { Text = "폴더 열기", Location = new Point(14, 90), Size = new Size(110, 32) };
        CopyButton = new Button { Text = "파일 복사", Location = new Point(132, 90), Size = new Size(110, 32) };
        var close = new Button { Text = "닫기", Location = new Point(276, 90), Size = new Size(90, 32), DialogResult = DialogResult.Cancel };

        OpenFolderButton.Click += (_, _) => OpenFolder();
        CopyButton.Click += (_, _) => Copy();
        close.Click += (_, _) => Close();
        CancelButton = close;
        Controls.AddRange([title, detail, OpenFolderButton, CopyButton, close, _pill]);
        ThemeHelper.Apply(this, themeMode);
        ThemeHelper.SetPrimary(OpenFolderButton, true);

        _timer.Tick += (_, _) =>
        {
            // 마우스가 올라와 있거나 쓰는 중이면 닫지 않는다.
            if (!Bounds.Contains(Cursor.Position) && ActiveForm != this) Close();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        int margin = (int)(16 * DeviceDpi / 96f);
        Location = new Point(area.Right - Width - margin, area.Bottom - Height - margin);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _timer.Start();
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / 1024.0 / 1024.0:0.0} MB" : $"{Math.Max(1, bytes / 1024)} KB";

    private void OpenFolder()
    {
        try
        {
            Process.Start("explorer.exe", $"/select,\"{_path}\"");
        }
        catch (Exception ex)
        {
            Log.Write("폴더 열기 실패: " + ex.Message);
            _pill.Display("폴더를 열지 못했습니다", false, _dark);
        }
    }

    private void Copy()
    {
        bool copied = File.Exists(_path) && CopyFiles([_path]);
        _pill.Display(copied ? "파일을 복사했습니다. 붙여넣으세요" : "파일을 복사하지 못했습니다", copied, _dark);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
