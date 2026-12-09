using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DdoddoCapture;

internal enum CaptureKind { Region, Freeform, Window, FullScreen, Monitor }

internal sealed record CaptureResult(Bitmap Image, CaptureKind Kind, DateTime Time)
{
    public string KindName => Kind switch
    {
        CaptureKind.Region => "영역",
        CaptureKind.Freeform => "자유형",
        CaptureKind.Window => "창",
        CaptureKind.FullScreen => "전체",
        CaptureKind.Monitor => "모니터",
        _ => "",
    };
}

/// <summary>
/// PrtSc 를 누르면 뜨는 정지 화면. 모든 모니터를 덮는 창 하나이며 좌표는 물리 픽셀이다
/// (클라이언트 좌표 = 정지 화면 비트맵 좌표 = 가상 화면 좌표 - 가상 화면 원점).
/// </summary>
internal sealed class OverlayForm : Form
{
    private static readonly Color Accent = Color.FromArgb(0, 168, 232);

    private readonly ScreenSnapshot _snap;
    private readonly Bitmap _dim;
    private CaptureMode _mode;
    private bool _pressed;
    private readonly bool _showMagnifier;
    private readonly float _scale;
    private readonly Font _font;
    private readonly Font _smallFont;

    private bool _lasso;
    private bool _dragging;
    private Point _dragStart;
    private Point _mouse;
    private readonly List<Point> _points = [];
    private Rectangle? _hover;
    private string _hoverLabel = "";
    private Rectangle _lastDirty;
    private Rectangle _hintRect;
    private bool _finished;

    /// <summary>캡처가 끝나면 결과, 취소하면 null.</summary>
    public event Action<CaptureResult?>? Completed;

    /// <summary>화면에서 마지막으로 고른 방식(자유 또는 창).</summary>
    public CaptureMode Mode => _mode;
    public bool Lasso => _lasso;

    public OverlayForm(ScreenSnapshot snap, CaptureMode mode, bool lasso, bool showMagnifier)
    {
        _snap = snap;
        _mode = mode;
        _lasso = lasso;
        _showMagnifier = showMagnifier;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Cursor = Cursors.Cross;
        Text = "또또캡처";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        Bounds = snap.VirtualBounds;

        _dim = new Bitmap(snap.Image.Width, snap.Image.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(_dim))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImageUnscaled(snap.Image, 0, 0);
            g.CompositingMode = CompositingMode.SourceOver;
            using var b = new SolidBrush(Color.FromArgb(120, 0, 0, 0));
            g.FillRectangle(b, 0, 0, _dim.Width, _dim.Height);
        }

        var cursorScreen = Screen.FromPoint(Cursor.Position);
        _scale = Math.Max(1f, GetScale(cursorScreen));
        _font = new Font("맑은 고딕", 13f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _smallFont = new Font("맑은 고딕", 12f * _scale, GraphicsUnit.Pixel);
        _mouse = ToClient(Cursor.Position);
        _hintRect = ComputeHintRect(cursorScreen.Bounds);
    }

    private static float GetScale(Screen s)
    {
        try
        {
            var mon = Native.MonitorFromPoint(new Native.POINT { X = s.Bounds.X + 1, Y = s.Bounds.Y + 1 }, 2);
            if (Native.GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 && dpiX > 0) return dpiX / 96f;
        }
        catch { }
        return 1f;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        // 여러 모니터에 걸친 창이라 DPI 가 바뀌어도 크기를 바꾸지 않는다.
        if (m.Msg == Native.WM_DPICHANGED || m.Msg == Native.WM_GETDPISCALEDSIZE)
        {
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var vb = _snap.VirtualBounds;
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, vb.Left, vb.Top, vb.Width, vb.Height, Native.SWP_SHOWWINDOW);
        Activate();
        Native.SetForegroundWindow(Handle);
        UpdateHover();
        InvalidateDecorations();
    }

    private Point ToClient(Point screen) => new(screen.X - _snap.VirtualBounds.X, screen.Y - _snap.VirtualBounds.Y);
    private Rectangle ToClient(Rectangle screen) => new(screen.X - _snap.VirtualBounds.X, screen.Y - _snap.VirtualBounds.Y, screen.Width, screen.Height);
    private Rectangle ClientArea => new(0, 0, _snap.Image.Width, _snap.Image.Height);

    // ── 키 (키보드 훅에서 UI 스레드로 넘어옴) ──
    public bool HandleKey(Keys key)
    {
        if (_finished) return false;
        switch (key)
        {
            case Keys.Escape:
                Finish(null);
                return true;
            case Keys.Space:
            case Keys.Enter:
            case Keys.F:
            case Keys.D3:
            case Keys.NumPad3:
                Finish(Make(ClientArea, CaptureKind.FullScreen));
                return true;
            case Keys.D1:
            case Keys.NumPad1:
                SwitchMode(CaptureMode.Free);
                return true;
            case Keys.D2:
            case Keys.NumPad2:
                SwitchMode(CaptureMode.Window);
                return true;
            case Keys.M:
                Finish(Make(MonitorAt(_mouse), CaptureKind.Monitor));
                return true;
            case Keys.W:
                if (_hover is { } h) Finish(Make(h, IsMonitorRect(h) ? CaptureKind.Monitor : CaptureKind.Window));
                return true;
            case Keys.Tab:
                if (!_dragging && _mode == CaptureMode.Free)
                {
                    _lasso = !_lasso;
                    Invalidate(_hintRect);
                }
                return true;
            case Keys.Left: NudgeCursor(-1, 0); return true;
            case Keys.Right: NudgeCursor(1, 0); return true;
            case Keys.Up: NudgeCursor(0, -1); return true;
            case Keys.Down: NudgeCursor(0, 1); return true;
        }
        return false;
    }

    private void SwitchMode(CaptureMode mode)
    {
        if (_dragging || _mode == mode) return;
        _mode = mode;
        _pressed = false;
        var old = _hintRect;
        _hintRect = ComputeHintRect(Screen.FromPoint(Cursor.Position).Bounds);
        Invalidate(old);
        Invalidate(_hintRect);
        UpdateHover();
        InvalidateDecorations();
    }

    private static void NudgeCursor(int dx, int dy)
    {
        var p = Cursor.Position;
        Cursor.Position = new Point(p.X + dx, p.Y + dy);
    }

    // ── 마우스 ──
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_finished) return;
        if (e.Button == MouseButtons.Right)
        {
            if (_dragging)
            {
                _dragging = false;
                _points.Clear();
                Capture = false;
                Invalidate();
            }
            else
            {
                Finish(null);
            }
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        _pressed = true;
        if (_mode == CaptureMode.Window) return;
        _dragging = true;
        _dragStart = e.Location;
        _mouse = e.Location;
        _points.Clear();
        _points.Add(e.Location);
        Capture = true;
        Invalidate(_hintRect);
        InvalidateDecorations();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_finished) return;
        _mouse = e.Location;
        if (_dragging)
        {
            if (_lasso)
            {
                var last = _points[^1];
                if (Math.Abs(last.X - e.X) + Math.Abs(last.Y - e.Y) >= 2) _points.Add(e.Location);
            }
        }
        else
        {
            UpdateHover();
        }
        InvalidateDecorations();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_finished || e.Button != MouseButtons.Left || !_pressed) return;
        _pressed = false;
        if (_mode == CaptureMode.Window)
        {
            _mouse = e.Location;
            UpdateHover();
            if (_hover is { } h)
                Finish(Make(h, IsMonitorRect(h) ? CaptureKind.Monitor : CaptureKind.Window));
            return;
        }
        if (!_dragging) return;
        _dragging = false;
        Capture = false;
        _mouse = e.Location;

        var drag = DragRect();
        bool isClick = drag.Width < 4 && drag.Height < 4;
        if (isClick)
        {
            _points.Clear();
            Invalidate();
            return;
        }

        if (_lasso && _points.Count >= 3)
            Finish(MakeFreeform(_points));
        else
            Finish(Make(drag, CaptureKind.Region));
    }

    private Rectangle DragRect()
    {
        if (_lasso && _points.Count > 0)
        {
            int l = _points.Min(p => p.X), t = _points.Min(p => p.Y);
            int r = _points.Max(p => p.X), b = _points.Max(p => p.Y);
            return Rectangle.FromLTRB(l, t, r + 1, b + 1);
        }
        int x1 = Math.Min(_dragStart.X, _mouse.X), y1 = Math.Min(_dragStart.Y, _mouse.Y);
        int x2 = Math.Max(_dragStart.X, _mouse.X), y2 = Math.Max(_dragStart.Y, _mouse.Y);
        return Rectangle.Intersect(Rectangle.FromLTRB(x1, y1, x2 + 1, y2 + 1), ClientArea);
    }

    private void UpdateHover()
    {
        if (_mode != CaptureMode.Window)
        {
            _hover = null;
            return;
        }
        var screen = new Point(_mouse.X + _snap.VirtualBounds.X, _mouse.Y + _snap.VirtualBounds.Y);
        foreach (var w in _snap.Windows)
        {
            if (!w.Bounds.Contains(screen)) continue;
            var r = Rectangle.Intersect(ToClient(w.Bounds), ClientArea);
            if (r.Width <= 0 || r.Height <= 0) continue;
            _hover = r;
            _hoverLabel = string.IsNullOrWhiteSpace(w.Title) ? $"{r.Width} × {r.Height}" : $"{Shorten(w.Title, 40)}  {r.Width} × {r.Height}";
            return;
        }
        var m = MonitorAt(_mouse);
        _hover = m;
        _hoverLabel = $"모니터  {m.Width} × {m.Height}";
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private Rectangle MonitorAt(Point client)
    {
        foreach (var m in _snap.Monitors)
        {
            var r = ToClient(m);
            if (r.Contains(client)) return Rectangle.Intersect(r, ClientArea);
        }
        return _snap.Monitors.Count > 0 ? Rectangle.Intersect(ToClient(_snap.Monitors[0]), ClientArea) : ClientArea;
    }

    private bool IsMonitorRect(Rectangle r) => _snap.Monitors.Any(m => Rectangle.Intersect(ToClient(m), ClientArea) == r);

    // ── 결과 만들기 ──
    private CaptureResult? Make(Rectangle r, CaptureKind kind)
    {
        r = Rectangle.Intersect(r, ClientArea);
        if (r.Width <= 0 || r.Height <= 0) return null;
        var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(_snap.OutputImage, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
        }
        return new CaptureResult(bmp, kind, _snap.Time);
    }

    private CaptureResult? MakeFreeform(List<Point> points)
    {
        var bounds = Rectangle.Intersect(DragRect(), ClientArea);
        if (bounds.Width < 2 || bounds.Height < 2) return null;
        var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using var path = new GraphicsPath();
        path.AddPolygon(points.Select(p => new Point(p.X - bounds.X, p.Y - bounds.Y)).ToArray());
        using var brush = new TextureBrush(_snap.OutputImage, WrapMode.Clamp);
        brush.TranslateTransform(-bounds.X, -bounds.Y);
        g.FillPath(brush, path);
        return new CaptureResult(bmp, CaptureKind.Freeform, _snap.Time);
    }

    private void Finish(CaptureResult? result)
    {
        if (_finished) return;
        _finished = true;
        Capture = false;
        Completed?.Invoke(result);
    }

    // ── 그리기 ──
    protected override void OnPaintBackground(PaintEventArgs e) { }

    private void InvalidateDecorations()
    {
        var cur = DecorationBounds();
        var dirty = _lastDirty.IsEmpty ? cur : (cur.IsEmpty ? _lastDirty : Rectangle.Union(_lastDirty, cur));
        _lastDirty = cur;
        if (!dirty.IsEmpty) Invalidate(dirty);
    }

    private Rectangle DecorationBounds()
    {
        var pad = (int)(6 * _scale);
        Rectangle r = Rectangle.Empty;
        void Add(Rectangle x)
        {
            if (x.IsEmpty) return;
            r = r.IsEmpty ? x : Rectangle.Union(r, x);
        }

        if (_dragging)
        {
            var d = DragRect();
            d.Inflate(pad, pad);
            Add(d);
            Add(LabelRect(d, SelectionLabel()));
        }
        else if (_hover is { } h)
        {
            var hh = h;
            hh.Inflate(pad, pad);
            Add(hh);
            Add(LabelRect(h, _hoverLabel));
        }
        if (_showMagnifier) Add(MagnifierRect());
        if (!r.IsEmpty) r.Inflate(2, 2);
        return r;
    }

    private string SelectionLabel()
    {
        var d = DragRect();
        return $"{d.Width} × {d.Height}";
    }

    private Rectangle LabelRect(Rectangle anchor, string text)
    {
        var size = TextRenderer.MeasureText(text, _font);
        int padX = (int)(8 * _scale), padY = (int)(4 * _scale);
        var w = size.Width + padX * 2;
        var h = size.Height + padY * 2;
        int x = anchor.X;
        int y = anchor.Y - h - (int)(4 * _scale);
        if (y < 0) y = anchor.Y + (int)(4 * _scale);
        x = Math.Clamp(x, 0, Math.Max(0, ClientArea.Width - w));
        return new Rectangle(x, y, w, h);
    }

    private const int MagPixels = 15;

    private Rectangle MagnifierRect()
    {
        int zoom = (int)Math.Round(8 * _scale);
        int size = MagPixels * zoom;
        int infoH = (int)(22 * _scale);
        int off = (int)(24 * _scale);
        var mon = MonitorAt(_mouse);
        int x = _mouse.X + off, y = _mouse.Y + off;
        if (x + size > mon.Right) x = _mouse.X - off - size;
        if (y + size + infoH > mon.Bottom) y = _mouse.Y - off - size - infoH;
        return new Rectangle(x, y, size, size + infoH);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var clip = e.ClipRectangle;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(_dim, clip, clip, GraphicsUnit.Pixel);

        if (_dragging && _lasso)
        {
            if (_points.Count >= 3)
            {
                using var path = new GraphicsPath();
                path.AddPolygon(_points.ToArray());
                var state = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                g.DrawImage(_snap.Image, clip, clip, GraphicsUnit.Pixel);
                g.Restore(state);
            }
            g.CompositingMode = CompositingMode.SourceOver;
            if (_points.Count >= 2)
            {
                using var pen = new Pen(Accent, Math.Max(1.5f, 2f * _scale));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawLines(pen, _points.ToArray());
                using var dash = new Pen(Color.FromArgb(160, Accent), 1f) { DashStyle = DashStyle.Dash };
                g.DrawLine(dash, _points[^1], _points[0]);
                g.SmoothingMode = SmoothingMode.None;
            }
            DrawLabel(g, DragRect(), SelectionLabel());
        }
        else if (_dragging)
        {
            var d = DragRect();
            var bright = Rectangle.Intersect(d, clip);
            if (!bright.IsEmpty) g.DrawImage(_snap.Image, bright, bright, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;
            DrawFrame(g, d);
            DrawLabel(g, d, SelectionLabel());
        }
        else if (_hover is { } h)
        {
            var bright = Rectangle.Intersect(h, clip);
            if (!bright.IsEmpty) g.DrawImage(_snap.Image, bright, bright, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;
            DrawFrame(g, h);
            DrawLabel(g, h, _hoverLabel);
        }

        g.CompositingMode = CompositingMode.SourceOver;
        if (!_dragging && clip.IntersectsWith(_hintRect)) DrawHint(g);
        if (_showMagnifier) DrawMagnifier(g);
    }

    private void DrawFrame(Graphics g, Rectangle r)
    {
        float w = Math.Max(2f, 2f * _scale);
        using var pen = new Pen(Accent, w) { Alignment = PenAlignment.Center };
        g.DrawRectangle(pen, r.X - w / 2, r.Y - w / 2, r.Width + w, r.Height + w);
    }

    private void DrawLabel(Graphics g, Rectangle anchor, string text)
    {
        var lr = LabelRect(anchor, text);
        using var bg = new SolidBrush(Color.FromArgb(220, 20, 24, 28));
        g.FillRectangle(bg, lr);
        TextRenderer.DrawText(g, text, _font, lr, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private Rectangle ComputeHintRect(Rectangle monitorScreen)
    {
        var mon = ToClient(monitorScreen);
        var text = HintText();
        var size = TextRenderer.MeasureText(text, _smallFont);
        int padX = (int)(14 * _scale), padY = (int)(8 * _scale);
        // 자유형/사각형 글자 길이가 달라도 같은 크기를 쓰도록 넉넉히 잡는다.
        int w = size.Width + padX * 2 + (int)(40 * _scale);
        int h = size.Height + padY * 2;
        return new Rectangle(mon.X + (mon.Width - w) / 2, mon.Y + (int)(16 * _scale), w, h);
    }

    private string HintText()
    {
        var how = _mode == CaptureMode.Window
            ? "창 캡처: 창을 클릭"
            : $"자유 캡처: {(_lasso ? "모양을 그리기" : "영역을 드래그")}  ·  Tab: {(_lasso ? "사각형" : "자유형")}";
        return $"{how}  ·  1: 자유  2: 창  3: 전체  ·  M: 모니터  ·  Esc: 취소";
    }

    private void DrawHint(Graphics g)
    {
        using var bg = new SolidBrush(Color.FromArgb(230, 20, 24, 28));
        using var path = RoundRect(_hintRect, (int)(8 * _scale));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.FillPath(bg, path);
        g.SmoothingMode = SmoothingMode.None;
        TextRenderer.DrawText(g, HintText(), _smallFont, _hintRect, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private void DrawMagnifier(Graphics g)
    {
        var r = MagnifierRect();
        int zoom = (int)Math.Round(8 * _scale);
        int size = MagPixels * zoom;
        var view = new Rectangle(r.X, r.Y, size, size);
        var src = new Rectangle(_mouse.X - MagPixels / 2, _mouse.Y - MagPixels / 2, MagPixels, MagPixels);

        using (var bgb = new SolidBrush(Color.Black)) g.FillRectangle(bgb, view);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_snap.Image, view, src, GraphicsUnit.Pixel);

        using (var cross = new SolidBrush(Color.FromArgb(70, Accent)))
        {
            int c = MagPixels / 2 * zoom;
            g.FillRectangle(cross, view.X, view.Y + c, size, zoom);
            g.FillRectangle(cross, view.X + c, view.Y, zoom, size);
        }
        using (var pen = new Pen(Color.White, 1))
        {
            int c = MagPixels / 2 * zoom;
            g.DrawRectangle(pen, view.X + c, view.Y + c, zoom - 1, zoom - 1);
        }
        using (var border = new Pen(Accent, 2)) g.DrawRectangle(border, view);

        var info = new Rectangle(r.X, r.Y + size, size, r.Height - size);
        using (var bg = new SolidBrush(Color.FromArgb(230, 20, 24, 28))) g.FillRectangle(bg, info);
        var px = _snap.Image.GetPixel(Math.Clamp(_mouse.X, 0, _snap.Image.Width - 1), Math.Clamp(_mouse.Y, 0, _snap.Image.Height - 1));
        var text = $"{_mouse.X + _snap.VirtualBounds.X}, {_mouse.Y + _snap.VirtualBounds.Y}  #{px.R:X2}{px.G:X2}{px.B:X2}";
        TextRenderer.DrawText(g, text, _smallFont, info, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dim.Dispose();
            _font.Dispose();
            _smallFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
