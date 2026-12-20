namespace DdoddoCapture;

internal sealed class SettingsForm : Form
{
    private readonly AppSettings _settings;
    private readonly TextBox _folder = new() { Width = 300 };
    private readonly TextBox _pattern = new() { Width = 300 };
    private readonly ComboBox _theme = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly ComboBox _delay = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly CheckBox _autoSave = new() { Text = "캡처하면 바로 파일로 저장", AutoSize = true };
    private readonly CheckBox _clipboard = new() { Text = "클립보드에 복사", AutoSize = true };
    private readonly CheckBox _preview = new() { Text = "캡처 뒤 미리보기 알림 띄우기", AutoSize = true };
    private readonly CheckBox _cursor = new() { Text = "마우스 커서도 찍기", AutoSize = true };
    private readonly CheckBox _magnifier = new() { Text = "캡처 화면에 돋보기 보이기", AutoSize = true };
    private readonly CheckBox _startup = new() { Text = "윈도우 시작할 때 실행", AutoSize = true };
    private readonly CheckBox _annotator = new() { Text = "캡처 후 바로 편집 창 열기", AutoSize = true };

    public SettingsForm(AppSettings settings)
    {
        _settings = settings;
        Text = "또또캡처 설정";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = new Font("맑은 고딕", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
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
        layout.Controls.Add(new Label(), 0, layout.RowCount);
        layout.Controls.Add(patternHelp, 1, layout.RowCount);
        layout.SetColumnSpan(patternHelp, 2);
        layout.RowCount++;

        foreach (var cb in new[] { _autoSave, _clipboard, _preview, _cursor, _magnifier, _annotator, _startup })
        {
            cb.Margin = new Padding(3, 6, 3, 0);
            layout.Controls.Add(cb, 1, layout.RowCount);
            layout.SetColumnSpan(cb, 2);
            layout.RowCount++;
        }

        var keys = new Label
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 12, 3, 0),
            Text = "PrtSc: 마지막에 쓴 방식으로 캡처\n" +
                   "Shift+PrtSc: 자유   Alt+PrtSc: 창   Ctrl+PrtSc: 전체 화면",
        };
        layout.Controls.Add(keys, 0, layout.RowCount);
        layout.SetColumnSpan(keys, 3);
        layout.RowCount++;

        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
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
        _autoSave.Checked = settings.AutoSave;
        _clipboard.Checked = settings.CopyToClipboard;
        _preview.Checked = settings.ShowPreview;
        _cursor.Checked = settings.IncludeCursor;
        _magnifier.Checked = settings.ShowMagnifier;
        _annotator.Checked = settings.OpenAnnotatorAfterCapture;
        ThemeHelper.Apply(this, settings.ThemeMode);
        try { _startup.Checked = AppSettings.StartWithWindows; } catch { _startup.Enabled = false; }

        ok.Click += (_, _) => Apply();
    }

    private static void AddRow(TableLayoutPanel layout, string label, Control field, Control? extra)
    {
        var row = layout.RowCount;
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 8, 3) }, 0, row);
        layout.Controls.Add(field, 1, row);
        if (extra != null) layout.Controls.Add(extra, 2, row);
        layout.RowCount++;
    }

    private void Apply()
    {
        _settings.SaveFolder = string.IsNullOrWhiteSpace(_folder.Text) ? AppSettings.DefaultSaveFolder : _folder.Text.Trim();
        _settings.FileNamePattern = string.IsNullOrWhiteSpace(_pattern.Text) ? "캡처_{0:yyyyMMdd_HHmmss}" : _pattern.Text.Trim();
        _settings.ThemeMode = _theme.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "system" };
        _settings.DelaySeconds = _delay.SelectedIndex switch { 1 => 3, 2 => 5, _ => 0 };
        _settings.AutoSave = _autoSave.Checked;
        _settings.CopyToClipboard = _clipboard.Checked;
        _settings.ShowPreview = _preview.Checked;
        _settings.IncludeCursor = _cursor.Checked;
        _settings.ShowMagnifier = _magnifier.Checked;
        _settings.OpenAnnotatorAfterCapture = _annotator.Checked;
        ThemeHelper.Apply(this, _settings.ThemeMode);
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
    }
}
