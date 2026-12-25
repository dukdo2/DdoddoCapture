using System.Drawing.Drawing2D;
using System.Reflection;

namespace DdoddoCapture;

/// <summary>프로그램 정보, 업데이트 확인, 후원 및 공유 링크를 표시한다.</summary>
internal sealed class AboutForm : Form
{
    private const string RepositoryUrl = "https://github.com/dukdo2/DdoddoCapture";
    private readonly Panel _toast;
    private readonly Label _toastIcon;
    private readonly Label _toastText;
    private readonly System.Windows.Forms.Timer _toastTimer;
    private readonly Button _checkButton;
    private readonly string _themeMode;

    internal AboutForm(string themeMode = "system")
    {
        _themeMode = AppSettings.NormalizeThemeMode(themeMode);
        Text = "또또캡처 정보";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(460, 530);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        Font = new Font("맑은 고딕", 10f);
        BackColor = Color.White;

        var header = new Panel { Dock = DockStyle.Top, Height = 112, Padding = new Padding(24, 20, 24, 14), BackColor = Color.White };
        var picture = new PictureBox { Size = new Size(56, 56), Location = new Point(24, 25), SizeMode = PictureBoxSizeMode.Zoom };
        try { picture.Image = (Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application).ToBitmap(); }
        catch { picture.Image = SystemIcons.Application.ToBitmap(); }
        header.Controls.Add(picture);
        header.Controls.Add(new Label { Text = "또또캡처", Font = new Font(Font.FontFamily, 16F, FontStyle.Bold), AutoSize = true, Location = new Point(94, 19) });
        header.Controls.Add(new Label
        {
            Text = GetVersionDescription(), AutoSize = false, Location = new Point(96, 52), Size = new Size(330, 52),
            ForeColor = Color.FromArgb(90, 96, 102)
        });
        Controls.Add(header);

        var updateCard = MakeCard(24, 120, 412, 128);
        updateCard.Controls.Add(new Label
        {
            Text = "업데이트", Font = new Font(Font, FontStyle.Bold), AutoSize = true, Location = new Point(16, 12)
        });
        updateCard.Controls.Add(new Label
        {
            Text = "새 버전을 자동으로 확인하고 바뀐 점을 안내합니다.", AutoSize = false, Location = new Point(16, 40), Size = new Size(370, 24),
            ForeColor = Color.FromArgb(75, 82, 78)
        });
        _checkButton = new Button { Text = "지금 확인", Location = new Point(16, 78), Size = new Size(104, 32) };
        _checkButton.Click += async (_, _) => await CheckForUpdatesAsync();
        updateCard.Controls.Add(_checkButton);
        var notesButton = MakeLinkButton("바뀐 점", async (_, _) => await ShowNotesAsync());
        notesButton.Location = new Point(132, 78);
        updateCard.Controls.Add(notesButton);
        Controls.Add(updateCard);

        var sponsorCard = MakeCard(24, 260, 412, 94);
        sponsorCard.Controls.Add(new Label
        {
            Text = "후원", Font = new Font(Font, FontStyle.Bold), AutoSize = true, Location = new Point(16, 10)
        });
        sponsorCard.Controls.Add(new Label
        {
            Text = "도움이 되셨다면 후원으로 응원해 주세요.", AutoSize = true, Location = new Point(16, 37),
            ForeColor = Color.FromArgb(75, 82, 78)
        });
        var sponsor = new Button { Text = "♥ GitHub Sponsors", Location = new Point(250, 28), Size = new Size(146, 36) };
        sponsor.Click += (_, _) => UpdateChecker.OpenUrl("https://github.com/sponsors/dukdo2");
        sponsorCard.Controls.Add(sponsor);
        Controls.Add(sponsorCard);

        var links = new FlowLayoutPanel
        {
            Location = new Point(20, 370), Size = new Size(420, 42),
            FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
        };
        links.Controls.Add(MakeLinkButton("공유하기", Share));
        links.Controls.Add(MakeLinkButton("GitHub 저장소", (_, _) => UpdateChecker.OpenUrl(RepositoryUrl)));
        links.Controls.Add(MakeLinkButton("문제 신고", (_, _) => UpdateChecker.OpenUrl(RepositoryUrl + "/issues")));
        Controls.Add(links);
        var close = new Button { Text = "닫기", Size = new Size(80, 32), Location = new Point(356, 474), DialogResult = DialogResult.Cancel };
        Controls.Add(close);
        CancelButton = close;

        _toast = new Panel { Visible = false, Size = new Size(230, 44), BackColor = ColorTranslator.FromHtml("#1F2328") };
        _toastIcon = new Label { Location = new Point(14, 0), Size = new Size(24, 44), TextAlign = ContentAlignment.MiddleCenter, ForeColor = ColorTranslator.FromHtml("#54D187"), Font = new Font(Font.FontFamily, 12F, FontStyle.Bold) };
        _toastText = new Label { Location = new Point(42, 0), Size = new Size(176, 44), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.White };
        _toast.Controls.Add(_toastIcon);
        _toast.Controls.Add(_toastText);
        Controls.Add(_toast);
        _toast.BringToFront();
        _toastTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _toastTimer.Tick += (_, _) => HideToast();
        Resize += (_, _) => PositionToast();
        FormClosed += (_, _) => { _toastTimer.Stop(); _toastTimer.Dispose(); _toast.Dispose(); picture.Image?.Dispose(); };
        ThemeHelper.Apply(this, _themeMode);
    }

    private static string GetVersionDescription()
        => $"버전 {UpdateChecker.CurrentVersion} · PrtSc 키 하나로 바로 캡처하는 화면 캡처 도구";

    private static Panel MakeCard(int x, int y, int width, int height)
        => new() { Location = new Point(x, y), Size = new Size(width, height), Padding = new Padding(16), BackColor = Color.FromArgb(246, 248, 247) };

    private static Button MakeLinkButton(string text, EventHandler click)
    {
        var button = new Button { Text = text, AutoSize = true, Height = 32, FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(38, 111, 68), Margin = new Padding(0, 0, 8, 0) };
        button.FlatAppearance.BorderSize = 0;
        button.Click += click;
        return button;
    }

    private async Task CheckForUpdatesAsync()
    {
        _checkButton.Enabled = false;
        _checkButton.Text = "확인 중...";
        try
        {
            var latest = await UpdateChecker.GetLatestAsync();
            if (IsDisposed) return;
            if (latest == null)
            {
                MessageBox.Show(this, "업데이트 정보를 가져오지 못했습니다. 인터넷 연결을 확인한 뒤 다시 시도해 주세요.", "업데이트 확인", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else if (UpdateChecker.CompareVersions(latest.Version, UpdateChecker.CurrentVersion) <= 0)
            {
                MessageBox.Show(this, $"현재 최신 버전({UpdateChecker.CurrentVersion})을 사용하고 있습니다.", "업데이트 확인", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                var answer = MessageBox.Show(this, $"새 버전 {latest.Version}을(를) 찾았습니다.\n바뀐 점과 다운로드 안내를 볼까요?", "업데이트 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (answer == DialogResult.Yes) ShowNotes(latest);
            }
        }
        finally
        {
            if (!IsDisposed) { _checkButton.Enabled = true; _checkButton.Text = "지금 확인"; }
        }
    }

    private async Task ShowNotesAsync()
    {
        var latest = await UpdateChecker.GetLatestAsync();
        if (!IsDisposed) ShowNotes(latest);
    }

    private void ShowNotes(ReleaseInfo? release)
    {
        using var notes = new NotesForm(release, _themeMode);
        notes.ShowDialog(this);
    }

    private void Share(object? sender, EventArgs e)
    {
        try { Clipboard.SetText(RepositoryUrl); ShowToast(true); }
        catch (Exception) { ShowToast(false); }
    }

    private void ShowToast(bool success)
    {
        bool dark = ThemeHelper.IsDark(_themeMode);
        _toast.BackColor = success && dark ? ColorTranslator.FromHtml("#E6EDF3")
            : ColorTranslator.FromHtml(success ? "#1F2328" : "#9A1B24");
        _toastIcon.Text = success ? "✓" : "✕";
        _toastIcon.ForeColor = success && dark ? Color.FromArgb(30, 90, 55) : ColorTranslator.FromHtml("#54D187");
        _toastText.Text = success ? "링크를 복사했어요" : "복사하지 못했어요";
        _toastText.ForeColor = success && dark ? Color.FromArgb(32, 36, 40) : Color.White;
        PositionToast();
        _toast.Visible = true;
        _toast.BringToFront();
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void PositionToast()
    {
        _toast.Left = (ClientSize.Width - _toast.Width) / 2;
        _toast.Top = ClientSize.Height - _toast.Height - 18;
        using var path = new GraphicsPath();
        const int r = 22;
        path.AddArc(0, 0, r, r, 180, 90);
        path.AddArc(_toast.Width - r, 0, r, r, 270, 90);
        path.AddArc(_toast.Width - r, _toast.Height - r, r, r, 0, 90);
        path.AddArc(0, _toast.Height - r, r, r, 90, 90);
        path.CloseFigure();
        _toast.Region?.Dispose();
        _toast.Region = new Region(path);
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        _toast.Visible = false;
    }
}
