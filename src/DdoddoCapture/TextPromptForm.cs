namespace DdoddoCapture;

/// <summary>글자 주석에 넣을 문구를 한 줄로 입력받는 작은 창. Enter 로 확인, Esc 로 취소한다.</summary>
internal sealed class TextPromptForm : Form
{
    private readonly TextBox _input = new() { Dock = DockStyle.Top, MaxLength = 80 };
    private readonly Button _ok = new() { Text = "확인 (Enter)", AutoSize = true, DialogResult = DialogResult.OK };
    private readonly Button _cancel = new() { Text = "취소 (Esc)", AutoSize = true, DialogResult = DialogResult.Cancel };

    internal TextPromptForm(string themeMode, string title = "글자 넣기")
    {
        Text = title;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = new Font("맑은 고딕", 10f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(380, 112);
        var hint = new Label { Text = "이미지에 넣을 글자를 입력하세요", Dock = DockStyle.Top, Height = 30, TextAlign = ContentAlignment.MiddleLeft };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 6, 8, 6) };
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_ok);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 0) };
        body.Controls.Add(_input);
        body.Controls.Add(hint);
        Controls.Add(body);
        Controls.Add(buttons);
        AcceptButton = _ok;
        CancelButton = _cancel;
        ThemeHelper.Apply(this, themeMode);
        ThemeHelper.SetPrimary(_ok, true);
        Shown += (_, _) => _input.Focus();
    }

    /// <summary>입력한 문구(앞뒤 공백 제거). 비어 있으면 빈 문자열.</summary>
    internal string Value => _input.Text.Trim();

    /// <summary>창을 띄워 문구를 받는다. 취소하거나 비워 두면 null.</summary>
    internal static string? Ask(IWin32Window owner, string themeMode)
    {
        using var form = new TextPromptForm(themeMode);
        if (form.ShowDialog(owner) != DialogResult.OK) return null;
        return form.Value.Length == 0 ? null : form.Value;
    }
}
