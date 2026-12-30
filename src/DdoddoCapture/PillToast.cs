using System.Drawing.Drawing2D;

namespace DdoddoCapture;

/// <summary>창 아래쪽 가운데에 잠깐 뜨는 알약 모양 안내. 레이아웃을 밀지 않고 내용 위에 겹쳐 보인다.</summary>
internal sealed class PillToast : Panel
{
    private readonly Label _icon = new() { TextAlign = ContentAlignment.MiddleCenter };
    private readonly Label _text = new() { TextAlign = ContentAlignment.MiddleLeft };
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly Font _iconFont = new("맑은 고딕", 12f, FontStyle.Bold);
    private int _bottomInset;

    internal PillToast()
    {
        Visible = false;
        BackColor = ColorTranslator.FromHtml("#1F2328");
        Controls.Add(_icon);
        Controls.Add(_text);
        _icon.Font = _iconFont;
        _timer.Tick += (_, _) => { _timer.Stop(); Visible = false; };
    }

    /// <summary>지금 안내 문구(시험에서 확인할 때 쓴다).</summary>
    internal string Message => _text.Text;

    /// <param name="success">true 성공(✓), false 실패(✕), null 진행·설명.</param>
    /// <param name="bottomInset">창 아래 고정 영역의 높이. 그 위에 띄운다.</param>
    internal void Display(string message, bool? success, bool dark, int bottomInset = 0)
    {
        bool light = success != false && dark; // 어두운 화면에서는 밝은 알약이 눈에 띈다(실패는 언제나 빨강).
        BackColor = light ? ColorTranslator.FromHtml("#E6EDF3") : ColorTranslator.FromHtml(success == false ? "#9A1B24" : "#1F2328");
        _icon.Text = success switch { true => "✓", false => "✕", null => "…" };
        _icon.ForeColor = light ? Color.FromArgb(30, 90, 55) : success == false ? Color.White : ColorTranslator.FromHtml("#54D187");
        _text.ForeColor = light ? Color.FromArgb(32, 36, 40) : Color.White;
        _icon.BackColor = _text.BackColor = BackColor;
        _text.Text = message;
        _bottomInset = bottomInset;
        Reposition();
        Visible = true;
        BringToFront();
        _timer.Stop();
        _timer.Interval = message.Length > 30 ? 4500 : 2000; // 긴 안내는 읽을 시간을 더 준다.
        _timer.Start();
    }

    /// <summary>글 길이에 맞춰 크기를 정하고 부모 창 아래 가운데에 둔다.</summary>
    internal void Reposition()
    {
        if (Parent is not { } host) return;
        float s = DeviceDpi / 96f;
        int left = (int)(14 * s), iconWidth = (int)(24 * s), gap = (int)(4 * s), right = (int)(18 * s);
        int chrome = left + iconWidth + gap + right;
        int maxText = Math.Max((int)(120 * s), host.ClientSize.Width - chrome - (int)(40 * s));
        var measured = TextRenderer.MeasureText(_text.Text, _text.Font, new Size(maxText, int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        int textWidth = Math.Min(maxText, measured.Width + (int)(8 * s));
        int height = Math.Max((int)(44 * s), measured.Height + (int)(16 * s));

        Size = new Size(chrome + textWidth, height);
        _icon.SetBounds(left, 0, iconWidth, height);
        _text.SetBounds(left + iconWidth + gap, 0, textWidth, height);
        Location = new Point((host.ClientSize.Width - Width) / 2, host.ClientSize.Height - _bottomInset - Height - (int)(18 * s));

        int d = Math.Min((int)(36 * s), height);
        using var path = new GraphicsPath();
        path.AddArc(0, 0, d, d, 180, 90);
        path.AddArc(Width - d, 0, d, d, 270, 90);
        path.AddArc(Width - d, Height - d, d, d, 0, 90);
        path.AddArc(0, Height - d, d, d, 90, 90);
        path.CloseFigure();
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
        }
        base.Dispose(disposing);
        if (disposing) _iconFont.Dispose();
    }
}
