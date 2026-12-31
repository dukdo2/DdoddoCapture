namespace DdoddoCapture;

internal sealed class SettingsForm : Form
{
    private const string SponsorUrl = "https://github.com/sponsors/dukdo2";

    private readonly AppSettings _settings;
    private readonly Action<bool> _pauseHook;
    private readonly HotkeyConfig _edit;
    private readonly Dictionary<HotkeySlot, Button> _keyButtons = [];
    private readonly Label _keyStatus = new() { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(3, 6, 3, 0) };
    private HotkeySlot? _recording;

    private readonly TextBox _folder = new() { Width = 300 };
    private readonly TextBox _pattern = new() { Width = 300 };
    private readonly ThemedComboBox _theme = new() { Width = 180 };
    private readonly ThemedComboBox _delay = new() { Width = 180 };
    private readonly ThemedComboBox _recordFormat = new() { Width = 180 };
    private readonly ThemedComboBox _recordFps = new() { Width = 180 };
    private readonly StepperBox _historyCount = new(CaptureHistoryStore.MinCount, CaptureHistoryStore.MaxCountLimit, CaptureHistoryStore.DefaultCount);
    private readonly List<(int Preset, Button Button)> _presetButtons = [];
    private readonly CheckBox _autoSave = new() { Text = "캡처하면 바로 파일로 저장", AutoSize = true };
    private readonly CheckBox _preview = new() { Text = "캡처 뒤 미리보기 알림 띄우기", AutoSize = true };
    private readonly CheckBox _cursor = new() { Text = "마우스 커서도 찍기", AutoSize = true };
    private readonly CheckBox _magnifier = new() { Text = "캡처 화면에 돋보기 보이기", AutoSize = true };
    private readonly CheckBox _startup = new() { Text = "윈도우 시작할 때 실행", AutoSize = true };
    private readonly CheckBox _annotator = new() { Text = "캡처 후 바로 편집 창 열기", AutoSize = true };

    /// <summary>확인을 눌러 설정을 저장한 뒤 발생한다. 단축키와 보관 개수를 바로 반영할 때 쓴다.</summary>
    public event Action? Applied;

    public SettingsForm(AppSettings settings, Action<bool> pauseHook, Action showNotes, Action showAbout)
    {
        _settings = settings;
        _pauseHook = pauseHook;
        _edit = settings.Hotkeys.Clone();
        Text = "또또캡처 옵션";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = new Font("맑은 고딕", 10f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        KeyPreview = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var layout = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var browse = new Button { Text = "찾아보기…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { SelectedPath = _folder.Text, UseDescriptionForTitle = true, Description = "저장 폴더" };
            if (dlg.ShowDialog(this) == DialogResult.OK) _folder.Text = dlg.SelectedPath;
        };
        AddRow(layout, "저장 폴더", _folder, browse);

        var patternHelp = new Label
        {
            Text = "{0:yyyyMMdd_HHmmss} 자리에 캡처 시각이 들어갑니다. 확장자(.png)는 자동.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
        };
        AddRow(layout, "파일 이름", _pattern, null);
        _theme.Items.AddRange(new object[] { "시스템 설정 따르기", "밝게", "어둡게" });
        AddRow(layout, "화면 모드", _theme, null);
        _delay.Items.AddRange(new object[] { "바로 캡처", "3초 지연", "5초 지연" });
        AddRow(layout, "캡처 지연", _delay, null);
        _recordFormat.Items.AddRange(new object[] { "MP4 (권장)", "GIF" });
        AddRow(layout, "녹화 형식", _recordFormat, null);
        _recordFps.Items.AddRange(new object[] { "15 fps", "24 fps", "30 fps" });
        AddRow(layout, "MP4 프레임", _recordFps, null);
        layout.Controls.Add(new Label(), 0, layout.RowCount);
        layout.Controls.Add(patternHelp, 1, layout.RowCount);
        layout.SetColumnSpan(patternHelp, 2);
        layout.RowCount++;

        foreach (var cb in new[] { _autoSave, _preview, _cursor, _magnifier, _annotator, _startup })
        {
            cb.Margin = new Padding(3, 6, 3, 0);
            layout.Controls.Add(cb, 1, layout.RowCount);
            layout.SetColumnSpan(cb, 2);
            layout.RowCount++;
        }

        // 보관함 개수
        var historyPanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        historyPanel.Controls.Add(_historyCount);
        historyPanel.Controls.Add(new Label { Text = "장", AutoSize = true, Margin = new Padding(2, 7, 10, 0) });
        foreach (var preset in new[] { 5, 10, 20, 30, 50 })
        {
            var b = new Button { Text = preset.ToString(), Width = 44, Height = 34, MinimumSize = new Size(44, 34), Margin = new Padding(2, 0, 2, 0) };
            b.Click += (_, _) => _historyCount.Value = preset;
            _presetButtons.Add((preset, b));
            historyPanel.Controls.Add(b);
        }
        _historyCount.ValueChanged += (_, _) => HighlightPreset();
        AddRow(layout, "보관함 개수", historyPanel, null);
        var historyHelp = new Label
        {
            Text = "최근 캡처를 이 개수만큼 보관함에 둡니다(1-100장). 개수가 클수록 메모리를 더 사용합니다.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
        };
        layout.Controls.Add(new Label(), 0, layout.RowCount);
        layout.Controls.Add(historyHelp, 1, layout.RowCount);
        layout.SetColumnSpan(historyHelp, 2);
        layout.RowCount++;

        // 단축키
        var keyGroup = new ThemedCard("단축키 (버튼을 누른 뒤 바꿀 키를 누르세요)") { Margin = new Padding(3, 12, 3, 0) };
        var keyGrid = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Dock = DockStyle.Fill };
        HotkeySlot[] order =
        [
            HotkeySlot.Trigger, HotkeySlot.Free,
            HotkeySlot.Window, HotkeySlot.Full,
            HotkeySlot.Monitor, HotkeySlot.ToggleShape,
            HotkeySlot.Cancel, HotkeySlot.History, HotkeySlot.Recording,
        ];
        for (int i = 0; i < order.Length; i++)
        {
            var slot = order[i];
            int row = i / 2, col = (i % 2) * 2;
            var label = new Label { Text = HotkeyConfig.SlotName(slot), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 8, 3) };
            var button = new Button { Width = 138, Height = 34, MinimumSize = new Size(138, 34), Margin = new Padding(3, 3, 18, 3), Tag = slot };
            button.Click += (_, _) => BeginRecording(slot);
            button.LostFocus += (_, _) => { if (_recording == slot) EndRecording(); };
            _keyButtons[slot] = button;
            keyGrid.Controls.Add(label, col, row);
            keyGrid.Controls.Add(button, col + 1, row);
        }
        var reset = new Button { Text = "기본값 복원", AutoSize = true, Margin = new Padding(3, 3, 3, 3) };
        reset.Click += (_, _) =>
        {
            EndRecording();
            _edit.ResetToDefault();
            RefreshKeyButtons();
            SetStatus("단축키를 기본값(PrtSc, 1, 2, 3, 4, Tab, Esc, 5)으로 되돌렸습니다. 확인을 눌러야 저장됩니다.", false);
        };
        keyGrid.Controls.Add(reset, 3, 3);
        keyGroup.Controls.Add(keyGrid);
        layout.Controls.Add(keyGroup, 0, layout.RowCount);
        layout.SetColumnSpan(keyGroup, 3);
        layout.RowCount++;
        layout.Controls.Add(_keyStatus, 0, layout.RowCount);
        layout.SetColumnSpan(_keyStatus, 3);
        layout.RowCount++;

        // 아래쪽 공통 링크 + 버튼
        var common = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 10, 0, 0) };
        common.Controls.Add(new Label { Text = $"버전 {UpdateChecker.CurrentVersion}", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 8, 14, 0) });
        common.Controls.Add(MakeLink("♥ 후원", () => UpdateChecker.OpenUrl(SponsorUrl)));
        common.Controls.Add(MakeLink("바뀐 점", showNotes));
        common.Controls.Add(MakeLink("정보", showAbout));
        layout.Controls.Add(common, 0, layout.RowCount);
        layout.SetColumnSpan(common, 3);
        layout.RowCount++;

        // 옵션 창은 Show() 로 여는 비모달 창이라 DialogResult 만으로는 닫히지 않는다. 직접 Close() 한다.
        var ok = new Button { Text = "확인", AutoSize = true, MinimumSize = new Size(84, 32) };
        var cancel = new Button { Text = "취소", AutoSize = true, MinimumSize = new Size(84, 32) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        layout.Controls.Add(buttons, 0, layout.RowCount);
        layout.SetColumnSpan(buttons, 3);
        layout.RowCount++;

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;

        _folder.Text = settings.SaveFolder;
        _pattern.Text = settings.FileNamePattern;
        _theme.SelectedIndex = AppSettings.NormalizeThemeMode(settings.ThemeMode) switch { "light" => 1, "dark" => 2, _ => 0 };
        _delay.SelectedIndex = AppSettings.NormalizeDelaySeconds(settings.DelaySeconds) switch { 3 => 1, 5 => 2, _ => 0 };
        _recordFormat.SelectedIndex = string.Equals(settings.RecordingFormat, "Gif", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        _recordFps.SelectedIndex = settings.RecordingFps switch { <= 15 => 0, >= 30 => 2, _ => 1 };
        _historyCount.Value = AppSettings.NormalizeMaxHistoryCount(settings.MaxHistoryCount);
        _autoSave.Checked = settings.AutoSave;
        _preview.Checked = settings.ShowPreview;
        _cursor.Checked = settings.IncludeCursor;
        _magnifier.Checked = settings.ShowMagnifier;
        _annotator.Checked = settings.OpenAnnotatorAfterCapture;
        RefreshKeyButtons();
        ThemeHelper.Apply(this, settings.ThemeMode);
        ThemeHelper.SetPrimary(ok, true);
        HighlightPreset();
        foreach (var link in common.Controls.OfType<Button>())
            link.ForeColor = ThemeHelper.IsDark(settings.ThemeMode) ? Color.FromArgb(118, 210, 155) : Color.FromArgb(38, 111, 68);
        try { _startup.Checked = AppSettings.StartWithWindows; } catch { _startup.Enabled = false; }

        ok.Click += (_, _) => { Apply(); Close(); };
        cancel.Click += (_, _) => { EndRecording(); Close(); };
        FormClosed += (_, _) => EndRecording();
    }

    private void HighlightPreset()
    {
        foreach (var (preset, button) in _presetButtons) ThemeHelper.SetPrimary(button, _historyCount.Value == preset);
    }

    private static Button MakeLink(string text, Action click)
    {
        var button = new Button { Text = text, AutoSize = true, Height = 34, MinimumSize = new Size(64, 34), FlatStyle = FlatStyle.Flat, Margin = new Padding(3, 0, 3, 0), Padding = new Padding(6, 2, 6, 2) };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => click();
        return button;
    }

    private static void AddRow(TableLayoutPanel layout, string label, Control field, Control? extra)
    {
        var row = layout.RowCount;
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 8, 3) }, 0, row);
        layout.Controls.Add(field, 1, row);
        if (extra != null) layout.Controls.Add(extra, 2, row);
        layout.RowCount++;
    }

    // ── 단축키 입력 ──
    private void RefreshKeyButtons()
    {
        foreach (var (slot, button) in _keyButtons)
            button.Text = _recording == slot ? "키를 누르세요…" : HotkeyConfig.Format(_edit.Get(slot));
    }

    private void SetStatus(string text, bool error)
    {
        _keyStatus.Text = text;
        _keyStatus.ForeColor = error ? Color.FromArgb(214, 69, 65) : SystemColors.GrayText;
    }

    private void BeginRecording(HotkeySlot slot)
    {
        _recording = slot;
        _pauseHook(true); // 입력 중에는 호출 키와 캡처 화면 키 가로채기를 멈춘다.
        RefreshKeyButtons();
        SetStatus(slot == HotkeySlot.Trigger
            ? "호출 키를 누르세요. Ctrl, Alt, Shift 와 함께 눌러도 됩니다. 다른 곳을 누르면 취소됩니다."
            : $"'{HotkeyConfig.SlotName(slot)}' 에 쓸 키를 누르세요. 다른 곳을 누르면 취소됩니다.", false);
    }

    private void EndRecording()
    {
        if (_recording == null) return;
        _recording = null;
        _pauseHook(false);
        if (!IsDisposed) RefreshKeyButtons();
    }

    private void AcceptKey(HotkeySlot slot, Keys keys)
    {
        var error = HotkeyConfig.Validate(slot, keys);
        if (error != null)
        {
            SetStatus(error, true);
            return; // 계속 입력받는다.
        }
        var conflict = _edit.FindConflict(slot, keys);
        if (conflict != null)
        {
            SetStatus($"'{HotkeyConfig.Format(keys)}' 은(는) '{HotkeyConfig.SlotName(conflict.Value)}' 에 이미 쓰고 있습니다. 다른 키를 눌러 주세요.", true);
            return;
        }
        _edit.Set(slot, keys);
        EndRecording();
        SetStatus($"'{HotkeyConfig.SlotName(slot)}' 을(를) {HotkeyConfig.Format(keys)} 으로 바꿨습니다. 확인을 눌러야 저장됩니다.", false);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_recording is { } slot)
        {
            var code = keyData & Keys.KeyCode;
            if (HotkeyConfig.IsModifierKey(code)) return true; // 보조 키만 눌린 상태는 기다린다.
            if (code == Keys.PrintScreen) return true;          // PrtSc 는 키를 뗄 때 받는다.
            if (code == Keys.Escape && slot != HotkeySlot.Cancel && (keyData & Keys.Modifiers) == Keys.None)
            {
                EndRecording();
                SetStatus("입력을 취소했습니다.", false);
                return true;
            }
            AcceptKey(slot, keyData);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        // PrtSc 는 눌렀을 때 키 이벤트가 오지 않는 경우가 있어 뗄 때 받는다.
        if (_recording is { } slot && e.KeyCode == Keys.PrintScreen)
        {
            AcceptKey(slot, Keys.PrintScreen | (e.Modifiers & Keys.Modifiers));
            e.Handled = true;
            return;
        }
        base.OnKeyUp(e);
    }

    private void Apply()
    {
        EndRecording();
        _settings.SaveFolder = string.IsNullOrWhiteSpace(_folder.Text) ? AppSettings.DefaultSaveFolder : _folder.Text.Trim();
        _settings.FileNamePattern = string.IsNullOrWhiteSpace(_pattern.Text) ? "캡처_{0:yyyyMMdd_HHmmss}" : _pattern.Text.Trim();
        _settings.ThemeMode = _theme.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "system" };
        _settings.DelaySeconds = _delay.SelectedIndex switch { 1 => 3, 2 => 5, _ => 0 };
        _settings.RecordingFormat = _recordFormat.SelectedIndex == 1 ? "Gif" : "Mp4";
        _settings.RecordingFps = _recordFps.SelectedIndex switch { 0 => 15, 2 => 30, _ => 24 };
        _settings.MaxHistoryCount = AppSettings.NormalizeMaxHistoryCount(_historyCount.Value);
        _settings.AutoSave = _autoSave.Checked;
        _settings.ShowPreview = _preview.Checked;
        _settings.IncludeCursor = _cursor.Checked;
        _settings.ShowMagnifier = _magnifier.Checked;
        _settings.OpenAnnotatorAfterCapture = _annotator.Checked;
        _settings.Hotkeys = _edit.Clone();
        _settings.Save();
        if (_startup.Enabled)
        {
            try
            {
                if (AppSettings.StartWithWindows != _startup.Checked) AppSettings.StartWithWindows = _startup.Checked;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "시작 프로그램 등록에 실패했습니다.\n" + ex.Message, "또또캡처");
            }
        }
        Applied?.Invoke();
    }
}
