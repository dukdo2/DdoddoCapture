namespace DdoddoCapture;

/// <summary>현재 또는 최신 릴리스의 변경 사항을 표시한다.</summary>
internal sealed class NotesForm : Form
{
    private readonly string _pageUrl;

    internal NotesForm(ReleaseInfo? release = null, string themeMode = "system")
    {
        var version = release?.Version ?? UpdateChecker.CurrentVersion;
        _pageUrl = release?.PageUrl ?? "https://github.com/dukdo2/DdoddoCapture/releases";
        Text = $"또또캡처 {version} 바뀐 점";
        ClientSize = new Size(600, 470);
        MinimumSize = new Size(480, 360);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("맑은 고딕", 9F);
        BackColor = Color.White;

        var header = new Label
        {
            Text = $"버전 {version}의 바뀐 점",
            Dock = DockStyle.Top,
            Height = 52,
            Padding = new Padding(20, 15, 20, 8),
            Font = new Font("맑은 고딕", 13F, FontStyle.Bold),
        };
        var notes = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(249, 250, 249),
            DetectUrls = false,
            WordWrap = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            Text = string.IsNullOrWhiteSpace(release?.Notes)
                ? $"또또캡처 {UpdateChecker.CurrentVersion}\n\nv0.4.0 변경 사항\n• 화살표, 사각형, 모자이크 주석 편집\n• 편집 결과 복사와 PNG 저장\n• 캡처 후 바로 편집 창 열기 설정\n• 설치 파일 패키징 지원\n\n화면 테마와 캡처 지연을 설정할 수 있습니다."
                : release.Notes.Trim(),
            Margin = new Padding(20, 0, 20, 0),
        };
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 58,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 10, 16, 8),
        };
        var close = new Button { Text = "닫기", Width = 86, Height = 30, DialogResult = DialogResult.Cancel };
        var download = new Button { Text = "다운로드 페이지 열기", AutoSize = true, Height = 30 };
        download.Click += (_, _) => UpdateChecker.OpenUrl(_pageUrl);
        footer.Controls.Add(close);
        footer.Controls.Add(download);
        Controls.Add(notes);
        Controls.Add(footer);
        Controls.Add(header);
        CancelButton = close;
        ThemeHelper.Apply(this, themeMode);
    }
}
