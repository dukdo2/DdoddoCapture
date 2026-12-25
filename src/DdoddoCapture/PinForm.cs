using System.Drawing.Drawing2D;

namespace DdoddoCapture;

/// <summary>
/// 캡처한 이미지를 테두리 없는 항상 위 창으로 화면에 붙여 두고 참고하는 창.
/// 끌어서 옮기고, 휠로 크기를, Ctrl+휠로 투명도를 바꾼다. 우클릭 메뉴, Esc, 더블클릭으로 닫는다.
/// </summary>
internal sealed class PinForm : Form
{
    internal const float MinScale = 0.1f;
    internal const float MaxScale = 8f;
    internal const double MinOpacity = 0.3;
    internal const double MaxOpacity = 1.0;
    internal const double OpacityStep = 0.1;
    internal const float ScaleStep = 1.1f;

    private readonly Bitmap _image;
    private readonly string _saveFolder;
    private readonly Func<DateTime, string> _fileName;
    private float _scale = 1f;
    private bool _dragging;
    private Point _dragCursorStart;
    private Point _dragFormStart;
    private readonly ToolStripMenuItem[] _opacityItems;

    /// <param name="image">고정할 이미지. 이 창이 복사본을 들고 있으므로 넘긴 쪽은 따로 닫아도 된다.</param>
    internal PinForm(Bitmap image, string saveFolder, Func<DateTime, string> fileName, Point? nearScreenPoint = null)
    {
        _image = (Bitmap)image.Clone();
        _saveFolder = saveFolder;
        _fileName = fileName;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(32, 34, 38);
        Cursor = Cursors.SizeAll;
        Text = "또또캡처 - 화면에 고정";
        KeyPreview = true;

        var screen = nearScreenPoint is { } p ? Screen.FromPoint(p) : Screen.FromPoint(Cursor.Position);
        var area = screen.WorkingArea;
        _scale = InitialScale(_image.Size, area.Size);
        Size = ScaledSize(_image.Size, _scale);
        Location = nearScreenPoint is { } at
            ? ClampToArea(new Point(at.X, at.Y), Size, area)
            : new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);

        var menu = new ContextMenuStrip();
        menu.Items.Add("복사", null, (_, _) => CopyImage());
        menu.Items.Add("저장...", null, (_, _) => SaveImage());
        var opacityMenu = new ToolStripMenuItem("투명도");
        var steps = new[] { 1.0, 0.8, 0.6, 0.4, 0.3 };
        _opacityItems = steps.Select(v =>
        {
            var item = new ToolStripMenuItem($"{(int)Math.Round(v * 100)}%", null, (_, _) => Opacity = ClampOpacity(v));
            opacityMenu.DropDownItems.Add(item);
            return item;
        }).ToArray();
        menu.Items.Add(opacityMenu);
        menu.Items.Add("원래 크기 (100%)", null, (_, _) => SetScale(1f, CenterOfForm()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("닫기 (Esc)", null, (_, _) => Close());
        menu.Opening += (_, _) =>
        {
            for (int i = 0; i < _opacityItems.Length; i++)
                _opacityItems[i].Checked = Math.Abs(Opacity - steps[i]) < 0.05;
        };
        ContextMenuStrip = menu;
        MouseDown += OnPinMouseDown;
        MouseMove += OnPinMouseMove;
        MouseUp += (_, _) => _dragging = false;
        MouseWheel += OnPinWheel;
        MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) Close(); };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); }
            else if (e.Control && e.KeyCode == Keys.C) { e.Handled = true; CopyImage(); }
            else if (e.Control && e.KeyCode == Keys.S) { e.Handled = true; SaveImage(); }
        };
    }

    // ── 계산(화면 없이 시험할 수 있게 따로 둔다) ──

    internal static float ClampScale(float scale) => float.IsNaN(scale) ? 1f : Math.Clamp(scale, MinScale, MaxScale);

    internal static double ClampOpacity(double opacity) => double.IsNaN(opacity) ? MaxOpacity : Math.Clamp(opacity, MinOpacity, MaxOpacity);

    /// <summary>휠 한 칸(delta &gt; 0 은 위로)만큼 크기를 바꾼 배율. 범위를 넘지 않는다.</summary>
    internal static float StepScale(float current, int wheelDelta)
        => ClampScale(wheelDelta > 0 ? current * ScaleStep : current / ScaleStep);

    /// <summary>휠 한 칸만큼 투명도를 바꾼다. 위로 굴리면 더 진하게, 아래로 굴리면 더 투명하게. 30-100% 사이.</summary>
    internal static double StepOpacity(double current, int wheelDelta)
        => ClampOpacity(Math.Round(current + (wheelDelta > 0 ? OpacityStep : -OpacityStep), 2));

    /// <summary>처음 보여 줄 배율: 화면의 85%보다 크면 줄이고, 작으면 원래 크기.</summary>
    internal static float InitialScale(Size image, Size area)
    {
        if (image.Width <= 0 || image.Height <= 0 || area.Width <= 0 || area.Height <= 0) return 1f;
        float fit = Math.Min(area.Width * 0.85f / image.Width, area.Height * 0.85f / image.Height);
        return ClampScale(Math.Min(1f, fit));
    }

    internal static Size ScaledSize(Size image, float scale)
    {
        scale = ClampScale(scale);
        return new Size(Math.Max(1, (int)Math.Round(image.Width * scale)), Math.Max(1, (int)Math.Round(image.Height * scale)));
    }

    /// <summary>창이 작업 영역 밖으로 나가 잡을 곳이 없어지지 않게, 최소 40px 이상은 영역 안에 남긴다.</summary>
    internal static Point ClampToArea(Point location, Size size, Rectangle area)
    {
        const int keep = 40;
        int x = Math.Clamp(location.X, area.Left - size.Width + keep, area.Right - keep);
        int y = Math.Clamp(location.Y, area.Top - size.Height + keep, area.Bottom - keep);
        return new Point(x, y);
    }

    // ── 동작 ──

    internal float CurrentScale => _scale;

    private Point CenterOfForm() => new(Width / 2, Height / 2);

    private void OnPinMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        _dragCursorStart = Cursor.Position;
        _dragFormStart = Location;
    }

    private void OnPinMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var now = Cursor.Position;
        Location = new Point(_dragFormStart.X + now.X - _dragCursorStart.X, _dragFormStart.Y + now.Y - _dragCursorStart.Y);
    }

    private void OnPinWheel(object? sender, MouseEventArgs e)
    {
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        if (ModifierKeys.HasFlag(Keys.Control))
        {
            Opacity = StepOpacity(Opacity, e.Delta);
            return;
        }
        SetScale(StepScale(_scale, e.Delta), e.Location);
    }

    /// <summary>배율을 바꾼다. 포인터 아래 지점이 제자리에 남도록 창 위치도 함께 옮긴다.</summary>
    private void SetScale(float scale, Point anchorInForm)
    {
        scale = ClampScale(scale);
        if (Math.Abs(scale - _scale) < 0.0001f) return;
        float ratio = scale / _scale;
        var screenAnchor = new Point(Left + anchorInForm.X, Top + anchorInForm.Y);
        _scale = scale;
        var newSize = ScaledSize(_image.Size, _scale);
        var area = Screen.FromPoint(screenAnchor).WorkingArea;
        var location = new Point(screenAnchor.X - (int)Math.Round(anchorInForm.X * ratio), screenAnchor.Y - (int)Math.Round(anchorInForm.Y * ratio));
        location = ClampToArea(location, newSize, area);
        SetBounds(location.X, location.Y, newSize.Width, newSize.Height);
        Invalidate();
    }

    private void CopyImage()
    {
        if (!ClipboardHelper.SetImage(_image)) Log.Write("고정 창 복사 실패");
    }

    private void SaveImage()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "PNG 이미지|*.png",
            DefaultExt = "png",
            FileName = _fileName(DateTime.Now) + ".png",
            OverwritePrompt = true,
        };
        try { if (Directory.Exists(_saveFolder)) dialog.InitialDirectory = _saveFolder; } catch { }
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { _image.Save(dialog.FileName, System.Drawing.Imaging.ImageFormat.Png); }
        catch (Exception ex)
        {
            Log.Write("고정 창 저장 실패: " + ex.Message);
            MessageBox.Show(this, "저장하지 못했습니다.\n" + ex.Message, "또또캡처", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW: 테두리 없는 창에 은은한 그림자
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = _scale < 1f ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_image, new Rectangle(Point.Empty, ClientSize));
        using var pen = new Pen(Color.FromArgb(0, 168, 232), 1);
        g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _image.Dispose();
            ContextMenuStrip?.Dispose();
        }
        base.Dispose(disposing);
    }
}
