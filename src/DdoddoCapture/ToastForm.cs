using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace DdoddoCapture;

/// <summary>캡처 뒤 오른쪽 아래에 잠깐 뜨는 미리보기. 포커스를 빼앗지 않는다.</summary>
internal sealed class ToastForm : Form
{
    private readonly Bitmap _thumb;
    private readonly string _title;
    private readonly string _detail;
    private readonly string? _filePath;
    private readonly Action? _edit;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3500 };

    public ToastForm(Bitmap image, string title, string detail, string? filePath, Action? edit = null)
    {
        _title = title;
        _detail = detail;
        _filePath = filePath;
        _edit = edit;

        AutoScaleMode = AutoScaleMode.None; // 크기는 아래에서 DPI 를 보고 직접 정한다.
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(32, 34, 38);
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        var scale = DeviceDpi / 96f;
        Size = new Size((int)(340 * scale), (int)(96 * scale));
        int thumbH = Height - (int)(16 * scale);
        int thumbW = (int)(thumbH * 1.5);
        _thumb = MakeThumb(image, thumbW, thumbH);

        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(wa.Right - Width - (int)(16 * scale), wa.Bottom - Height - (int)(16 * scale));

        _timer.Tick += (_, _) => Close();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => _timer.Start();
        MouseUp += OnClick;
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

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _timer.Start();
    }

    private void OnClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _edit != null) { Close(); _edit(); return; }
        try
        {
            if (_filePath != null && File.Exists(_filePath))
            {
                if (e.Button == MouseButtons.Right)
                    Process.Start("explorer.exe", $"/select,\"{_filePath}\"");
                else
                    Process.Start(new ProcessStartInfo(_filePath) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        Close();
    }

    private static Bitmap MakeThumb(Bitmap src, int maxW, int maxH)
    {
        double s = Math.Min((double)maxW / src.Width, (double)maxH / src.Height);
        s = Math.Min(s, 1.0);
        int w = Math.Max(1, (int)(src.Width * s)), h = Math.Max(1, (int)(src.Height * s));
        var bmp = new Bitmap(maxW, maxH);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(24, 26, 30));
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(src, (maxW - w) / 2, (maxH - h) / 2, w, h);
        return bmp;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var scale = DeviceDpi / 96f;
        int pad = (int)(8 * scale);
        g.DrawImage(_thumb, pad, pad);
        using (var pen = new Pen(Color.FromArgb(0, 168, 232), 1)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

        int x = pad * 2 + _thumb.Width;
        var titleRect = new Rectangle(x, pad, Width - x - pad, (Height - pad * 2) / 2);
        var detailRect = new Rectangle(x, pad + titleRect.Height, titleRect.Width, titleRect.Height);
        using var titleFont = new Font("맑은 고딕", 10f, FontStyle.Bold);
        using var detailFont = new Font("맑은 고딕", 8.5f);
        TextRenderer.DrawText(g, _title, titleFont, titleRect, Color.White, TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, _detail, detailFont, detailRect, Color.FromArgb(180, 186, 194), TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _thumb.Dispose();
        }
        base.Dispose(disposing);
    }
}
