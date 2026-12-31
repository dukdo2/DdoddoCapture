using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DdoddoCapture;

internal enum CaptureKind { Region, Freeform, Window, FullScreen, Monitor }

internal sealed record CaptureResult(Bitmap Image, CaptureKind Kind, DateTime Time)
{
    public Rectangle ScreenBounds { get; init; }
    public string KindName => NameOf(Kind);

    public static string NameOf(CaptureKind kind) => kind switch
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
    private readonly SolidBrush _dimBrush = new(Color.FromArgb(120, 0, 0, 0)); // 정지 화면 위에 덮는 반투명 막
    private CaptureMode _mode;
    private bool _pressed;
    private readonly bool _showMagnifier;
    private readonly float _scale;
    private readonly Font _font;
    private readonly Font _smallFont;
    private readonly Font _titleFont;
    private readonly Font _hintFont;
    private readonly Font _cardFont;
    private readonly Font _keyFont;

    private bool _lasso;
    private bool _dragging;
    private Point _dragStart;
    private Point _mouse;
    private readonly List<Point> _points = [];
    private Rectangle? _hover;
    private string _hoverLabel = "";
    private Rectangle _lastDirty;
    private Rectangle _hintRect;
    private string? _commandHover;
    private string? _commandPressed;
    private bool _finished;
    private readonly HotkeyConfig _hotkeys;
    private IReadOnlyList<WindowInfo> _hoverWindows = [];
    private int _hoverWindowIndex;

    /// <summary>캡처가 끝나면 결과, 취소하면 null.</summary>
    public event Action<CaptureResult?>? Completed;

    /// <summary>팝업의 보관함 버튼을 눌렀다. 캡처 화면은 이미 취소 처리된 뒤다.</summary>
    public event Action? HistoryRequested;

    /// <summary>팝업의 옵션 버튼을 눌렀다. 캡처 화면은 이미 취소 처리된 뒤다.</summary>
    public event Action? SettingsRequested;
    public event Action? RecordingRequested;

    /// <summary>화면에서 마지막으로 고른 방식(자유 또는 창).</summary>
    public CaptureMode Mode => _mode;
    public bool Lasso => _lasso;

    public OverlayForm(ScreenSnapshot snap, CaptureMode mode, bool lasso, bool showMagnifier, HotkeyConfig hotkeys)
    {
        _hotkeys = hotkeys;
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

        var cursorScreen = Screen.FromPoint(Cursor.Position);
        _scale = Math.Max(1f, GetScale(cursorScreen));
        _font = new Font("맑은 고딕", 15f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _smallFont = new Font("맑은 고딕", 12f * _scale, GraphicsUnit.Pixel);
        _titleFont = new Font("맑은 고딕", 14f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _hintFont = new Font("맑은 고딕", 11.5f * _scale, GraphicsUnit.Pixel);
        _cardFont = new Font("맑은 고딕", 12.5f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _keyFont = new Font("맑은 고딕", 14f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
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
        _commandHover = CommandAt(_mouse);
        Cursor = _commandHover == null ? Cursors.Cross : Cursors.Hand;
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
        if (_mode == CaptureMode.Window && key == Keys.Tab) { CycleWindow(1); return true; }
        switch (_hotkeys.Resolve(key))
        {
            case OverlayAction.Cancel:
                Finish(null);
                return true;
            case OverlayAction.History:
                Finish(null);
                HistoryRequested?.Invoke();
                return true;
            case OverlayAction.Free:
                SwitchMode(CaptureMode.Free);
                return true;
            case OverlayAction.Window:
                SwitchMode(CaptureMode.Window);
                return true;
            case OverlayAction.Full:
                Finish(Make(ClientArea, CaptureKind.FullScreen));
                return true;
            case OverlayAction.Monitor:
                Finish(Make(MonitorAt(_mouse), CaptureKind.Monitor));
                return true;
            case OverlayAction.Recording:
                Finish(null);
                RecordingRequested?.Invoke();
                return true;
            case OverlayAction.ToggleShape:
                SetShape(!_lasso);
                return true;
        }
        switch (key)
        {
            case Keys.Left: NudgeCursor(-1, 0); return true;
            case Keys.Right: NudgeCursor(1, 0); return true;
            case Keys.Up: NudgeCursor(0, -1); return true;
            case Keys.Down: NudgeCursor(0, 1); return true;
        }
        return false;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!_finished && _mode == CaptureMode.Window) CycleWindow(e.Delta < 0 ? 1 : -1);
    }

    private void CycleWindow(int direction)
    {
        if (_hoverWindows.Count < 2) return;
        _hoverWindowIndex = (_hoverWindowIndex + direction + _hoverWindows.Count) % _hoverWindows.Count;
        UpdateWindowHover();
        InvalidateDecorations();
    }

    /// <summary>자유 영역에서 사각형(false)과 자유형(true)을 바꾼다. 드래그 중이거나 창 선택 중에는 무시한다.</summary>
    private void SetShape(bool lasso)
    {
        if (_dragging || _mode != CaptureMode.Free || _lasso == lasso) return;
        _lasso = lasso;
        Invalidate(_hintRect);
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
        var command = CommandAt(e.Location);
        if (command != null)
        {
            _commandPressed = command;
            Invalidate(_hintRect);
            return;
        }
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
        var command = CommandAt(e.Location);
        if (_commandHover != command)
        {
            _commandHover = command;
            Cursor = command == null ? Cursors.Cross : Cursors.Hand;
            Invalidate(_hintRect);
        }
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
        if (!_finished && e.Button == MouseButtons.Left && _commandPressed is { } command)
        {
            _commandPressed = null;
            Invalidate(_hintRect);
            if (CommandAt(e.Location) == command) ActivateCommand(command);
            return;
        }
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
        if (CommandAt(_mouse) != null)
        {
            _hover = null;
            return;
        }
        if (_mode != CaptureMode.Window)
        {
            _hover = null;
            return;
        }
        var screen = new Point(_mouse.X + _snap.VirtualBounds.X, _mouse.Y + _snap.VirtualBounds.Y);
        _hoverWindows = ScreenGrabber.PickWindowsAt(_snap.Windows, screen);
        _hoverWindowIndex = Math.Clamp(_hoverWindowIndex, 0, Math.Max(0, _hoverWindows.Count - 1));
        UpdateWindowHover();
    }

    private void UpdateWindowHover()
    {
        if (_hoverWindows.Count > 0)
        {
            var w = _hoverWindows[_hoverWindowIndex];
            var r = Rectangle.Intersect(ToClient(w.Bounds), ClientArea);
            if (r.Width <= 0 || r.Height <= 0) { _hover = null; return; }
            _hover = r;
            var count = _hoverWindows.Count > 1 ? $"  ({_hoverWindowIndex + 1}/{_hoverWindows.Count} · Tab/휠로 전환)" : "";
            _hoverLabel = WindowLabel(w.Title, w.ClassName, r.Width, r.Height) + count;
            return;
        }
        var m = MonitorAt(_mouse);
        _hover = m;
        _hoverLabel = $"모니터  {m.Width} × {m.Height}";
    }

    /// <summary>창 위에 띄우는 라벨. 제목이 없으면 작업 표시줄 같은 알려진 창 이름, 없으면 크기만 보여 준다.</summary>
    internal static string WindowLabel(string? title, string? className, int width, int height)
    {
        string size = $"{width} × {height}";
        if (!string.IsNullOrWhiteSpace(title)) return $"{Shorten(title.Trim(), 40)}  {size}";
        string? name = className switch
        {
            "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" => "작업 표시줄",
            _ => null,
        };
        return name == null ? size : $"{name}  {size}";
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
        return new CaptureResult(bmp, kind, _snap.Time) { ScreenBounds = new Rectangle(r.X + _snap.VirtualBounds.X, r.Y + _snap.VirtualBounds.Y, r.Width, r.Height) };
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
        // 정지 화면을 그대로 옮긴 뒤 반투명 검은 막을 덮는다(전체 화면 크기의 어두운 사본을 따로 만들지 않는다).
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(_snap.Image, clip, clip, GraphicsUnit.Pixel);
        g.CompositingMode = CompositingMode.SourceOver;
        g.FillRectangle(_dimBrush, clip);
        g.CompositingMode = CompositingMode.SourceCopy;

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
        if (_showMagnifier) DrawMagnifier(g);
        if (!_dragging && clip.IntersectsWith(_hintRect)) DrawHint(g);
    }

    private void DrawFrame(Graphics g, Rectangle r)
    {
        float w = Math.Max(2f, 2f * _scale);
        using var pen = new Pen(Accent, w) { Alignment = PenAlignment.Center };
        g.DrawRectangle(pen, r.X - w / 2, r.Y - w / 2, r.Width + w, r.Height + w);
    }

    private void DrawLabel(Graphics g, Rectangle anchor, string text)
    {
        // 크기 배지: 거의 불투명한 어두운 바탕에 굵은 흰 글자와 시안 테두리로 어떤 화면 위에서도 또렷하게 보인다.
        var lr = LabelRect(anchor, text);
        using var bg = new SolidBrush(Color.FromArgb(245, 14, 18, 22));
        g.FillRectangle(bg, lr);
        using (var border = new Pen(Accent, Math.Max(1f, _scale))) g.DrawRectangle(border, lr.X, lr.Y, lr.Width - 1, lr.Height - 1);
        TextRenderer.DrawText(g, text, _font, lr, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private Rectangle ComputeHintRect(Rectangle monitorScreen)
    {
        var mon = ToClient(monitorScreen);
        int w = Math.Min((int)(600 * _scale), Math.Max(1, mon.Width - (int)(24 * _scale)));
        int h = (int)(136 * _scale);
        return new Rectangle(mon.X + (mon.Width - w) / 2, mon.Y + (int)(18 * _scale), w, h);
    }

    private Dictionary<string, Rectangle> CommandRects()
    {
        int gap = (int)(8 * _scale), side = (int)(14 * _scale);
        int rowY = _hintRect.Y + (int)(31 * _scale), rowH = (int)(61 * _scale);
        int cellW = (_hintRect.Width - side * 2 - gap * 4) / 5;
        var result = new Dictionary<string, Rectangle>();
        string[] ids = ["free", "window", "full", "monitor", "record"];
        for (int i = 0; i < ids.Length; i++)
            result[ids[i]] = new Rectangle(_hintRect.X + side + i * (cellW + gap), rowY, cellW, rowH);

        // 머리줄 오른쪽: 보관함, 옵션 버튼
        int headY = _hintRect.Y + (int)(6 * _scale), headH = (int)(22 * _scale);
        int optionsW = (int)(66 * _scale), historyW = (int)(112 * _scale);
        var options = new Rectangle(_hintRect.Right - side - optionsW, headY, optionsW, headH);
        result["options"] = options;
        result["history"] = new Rectangle(options.X - gap / 2 - historyW, headY, historyW, headH);

        // 아랫줄: [Tab] [사각형 | 자유형] ... [Esc] 취소
        int footerY = _hintRect.Y + (int)(101 * _scale), footerH = (int)(26 * _scale);
        int tabLabelW = (int)(40 * _scale), segW = (int)(78 * _scale);
        int x = _hintRect.X + side;
        result["tab"] = new Rectangle(x, footerY, tabLabelW, footerH);
        result["shapeRect"] = new Rectangle(x + tabLabelW, footerY, segW, footerH);
        result["shapeLasso"] = new Rectangle(x + tabLabelW + segW, footerY, segW, footerH);
        int escW = (int)(80 * _scale);
        result["escape"] = new Rectangle(_hintRect.Right - side - escW, footerY, escW, footerH);
        return result;
    }

    private string? CommandAt(Point point) => CommandRects().FirstOrDefault(x => x.Value.Contains(point)).Key;

    private void ActivateCommand(string command)
    {
        switch (command)
        {
            case "free": SwitchMode(CaptureMode.Free); break;
            case "window": SwitchMode(CaptureMode.Window); break;
            case "full": Finish(Make(ClientArea, CaptureKind.FullScreen)); break;
            case "monitor": Finish(Make(MonitorAt(_mouse), CaptureKind.Monitor)); break;
            case "record": Finish(null); RecordingRequested?.Invoke(); break;
            case "tab": SetShape(!_lasso); break;
            case "shapeRect": SetShape(false); break;
            case "shapeLasso": SetShape(true); break;
            case "escape": Finish(null); break;
            case "history":
                Finish(null);
                HistoryRequested?.Invoke();
                break;
            case "options":
                Finish(null);
                SettingsRequested?.Invoke();
                break;
        }
    }

    private static string KeyLabel(Keys keys) => HotkeyConfig.Format(keys);

    private void DrawHint(Graphics g)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var shadow = _hintRect; shadow.Offset(0, (int)(3 * _scale));
        using (var shadowBrush = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
        using (var shadowPath = RoundRect(shadow, (int)(14 * _scale))) g.FillPath(shadowBrush, shadowPath);
        using var bg = new SolidBrush(Color.FromArgb(242, 20, 25, 32));
        using var path = RoundRect(_hintRect, (int)(14 * _scale));
        g.FillPath(bg, path);
        using (var border = new Pen(Color.FromArgb(150, Accent), Math.Max(1f, _scale))) g.DrawPath(border, path);
        g.SmoothingMode = SmoothingMode.None;
        var titleFont = _titleFont;
        var hintFont = _hintFont;
        var cardFont = _cardFont;
        var keyFont = _keyFont;
        const TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        try
        {
            var rects = CommandRects();
            var header = new Rectangle(_hintRect.X + (int)(14 * _scale), _hintRect.Y + (int)(7 * _scale), _hintRect.Width - (int)(28 * _scale), (int)(21 * _scale));
            using var dot = new SolidBrush(Accent);
            g.FillEllipse(dot, header.X, header.Y + (int)(6 * _scale), (int)(7 * _scale), (int)(7 * _scale));
            var titleW = Math.Max(1, rects["history"].X - header.X - (int)(16 * _scale));
            TextRenderer.DrawText(g, "또또캡처 · 캡처 방식 선택", titleFont, new Rectangle(header.X + (int)(12 * _scale), header.Y, titleW, header.Height), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            DrawHeaderButton(g, rects["history"], $"보관함 ({HotkeyConfig.Format(_hotkeys.History)})", "history", hintFont);
            DrawHeaderButton(g, rects["options"], "⚙ 옵션", "options", hintFont);

            string[] ids = ["free", "window", "full", "monitor", "record"];
            string[] keys =
            [
                KeyLabel(_hotkeys.Free), KeyLabel(_hotkeys.Window), KeyLabel(_hotkeys.Full), KeyLabel(_hotkeys.Monitor), KeyLabel(_hotkeys.Recording),
            ];
            string[] titles = ["자유 영역", "창 선택", "전체 화면", "현재 모니터", "화면 녹화"];
            string[] subtitles = [_lasso ? "모양을 그려 캡처" : "드래그해서 캡처", "창을 눌러 캡처", "누르면 바로 캡처", "커서 있는 화면", "드래그해서 시작"];
            for (int i = 0; i < ids.Length; i++)
            {
                var r = rects[ids[i]];
                bool selected = (i == 0 && _mode == CaptureMode.Free) || (i == 1 && _mode == CaptureMode.Window);
                bool hot = _commandHover == ids[i] || _commandPressed == ids[i];
                var fill = selected || hot ? Color.FromArgb(255, 27, 58, 75) : Color.FromArgb(255, 35, 41, 50);
                using (var b = new SolidBrush(fill)) using (var p = RoundRect(r, (int)(9 * _scale))) g.FillPath(b, p);
                int keyW = Math.Max((int)(30 * _scale), TextRenderer.MeasureText(g, keys[i], keyFont, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(14 * _scale));
                var key = new Rectangle(r.X + (int)(7 * _scale), r.Y + (int)(7 * _scale), keyW, (int)(29 * _scale));
                using (var kb = new SolidBrush(selected || hot ? Color.FromArgb(0, 112, 163) : Color.FromArgb(58, 66, 77)))
                using (var kp = RoundRect(new Rectangle(key.X, key.Y + (int)(2 * _scale), key.Width, key.Height), (int)(5 * _scale))) g.FillPath(kb, kp);
                using (var face = new SolidBrush(selected || hot ? Accent : Color.FromArgb(96, 107, 120)))
                using (var fp = RoundRect(key, (int)(5 * _scale))) g.FillPath(face, fp);
                TextRenderer.DrawText(g, keys[i], keyFont, key, Color.White, center);
                TextRenderer.DrawText(g, titles[i], cardFont, new Rectangle(key.Right + (int)(5 * _scale), r.Y + (int)(6 * _scale), Math.Max(1, r.Right - key.Right - (int)(8 * _scale)), (int)(22 * _scale)), Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, subtitles[i], hintFont, new Rectangle(r.X + (int)(8 * _scale), r.Y + (int)(39 * _scale), r.Width - (int)(16 * _scale), (int)(17 * _scale)), Color.FromArgb(181, 194, 205), center);
                if (selected || hot)
                    using (var outline = new Pen(Color.FromArgb(220, Accent), Math.Max(1f, _scale))) using (var op = RoundRect(r, (int)(9 * _scale))) g.DrawPath(outline, op);
            }

            // [Tab]  [ ▭ 사각형 | ✎ 자유형 ] 세그먼트 토글: 지금 쓰는 모양이 시안색으로 채워진다.
            bool shapeEnabled = _mode == CaptureMode.Free;
            var tab = rects["tab"];
            TextRenderer.DrawText(g, $"[{KeyLabel(_hotkeys.ToggleShape)}]", hintFont, tab, shapeEnabled && _commandHover == "tab" ? Color.White : Color.FromArgb(201, 215, 225), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            DrawSegment(g, rects["shapeRect"], "▭ 사각형", !_lasso, shapeEnabled, "shapeRect", true, hintFont);
            DrawSegment(g, rects["shapeLasso"], "✎ 자유형", _lasso, shapeEnabled, "shapeLasso", false, hintFont);

            var shapeRight = rects["shapeLasso"].Right;
            var esc = rects["escape"];
            var quick = new Rectangle(shapeRight + (int)(8 * _scale), esc.Y, esc.X - shapeRight - (int)(16 * _scale), esc.Height);
            var quickText = _hotkeys.Trigger == Keys.PrintScreen ? "Ctrl+PrtSc 전체  ·  Alt+PrtSc 창" : $"{KeyLabel(_hotkeys.Trigger)} 로 이 창 열기";
            TextRenderer.DrawText(g, quickText, hintFont, quick, Color.FromArgb(155, 176, 190), center);
            TextRenderer.DrawText(g, $"[{KeyLabel(_hotkeys.Cancel)}] 취소", hintFont, esc, _commandHover == "escape" ? Color.White : Color.FromArgb(201, 215, 225), TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        finally
        {
            g.Restore(state);
        }
    }

    private void DrawHeaderButton(Graphics g, Rectangle r, string text, string id, Font font)
    {
        bool hot = _commandHover == id || _commandPressed == id;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(hot ? Color.FromArgb(255, 27, 58, 75) : Color.FromArgb(255, 35, 41, 50)))
        using (var p = RoundRect(r, (int)(8 * _scale))) g.FillPath(b, p);
        if (hot)
            using (var outline = new Pen(Color.FromArgb(220, Accent), Math.Max(1f, _scale)))
            using (var op = RoundRect(r, (int)(8 * _scale))) g.DrawPath(outline, op);
        g.SmoothingMode = SmoothingMode.None;
        TextRenderer.DrawText(g, text, font, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }

    private void DrawSegment(Graphics g, Rectangle r, string text, bool on, bool enabled, string id, bool left, Font font)
    {
        int rad = (int)(7 * _scale);
        bool hot = enabled && (_commandHover == id || _commandPressed == id);
        Color fill = on
            ? (enabled ? Accent : Color.FromArgb(255, 62, 86, 99))
            : (hot ? Color.FromArgb(255, 48, 58, 70) : Color.FromArgb(255, 35, 41, 50));
        Color fore = on ? Color.White : (enabled ? Color.FromArgb(201, 215, 225) : Color.FromArgb(120, 132, 144));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = SegmentPath(r, rad, left))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            using (var pen = new Pen(on && enabled ? Accent : Color.FromArgb(255, 70, 80, 92), Math.Max(1f, _scale))) g.DrawPath(pen, path);
        }
        g.SmoothingMode = SmoothingMode.None;
        TextRenderer.DrawText(g, text, font, r, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    /// <summary>한쪽 끝만 둥근 세그먼트 모양.</summary>
    private static GraphicsPath SegmentPath(Rectangle r, int radius, bool roundLeft)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        if (roundLeft)
        {
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddLine(r.X + radius, r.Y, r.Right, r.Y);
            p.AddLine(r.Right, r.Y, r.Right, r.Bottom);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        }
        else
        {
            p.AddLine(r.X, r.Y, r.Right - radius, r.Y);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddLine(r.Right - radius, r.Bottom, r.X, r.Bottom);
        }
        p.CloseFigure();
        return p;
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
        var px = ReadPixel(_snap.Image, _mouse.X, _mouse.Y);
        var text = $"{_mouse.X + _snap.VirtualBounds.X}, {_mouse.Y + _snap.VirtualBounds.Y}  #{px.R:X2}{px.G:X2}{px.B:X2}";
        TextRenderer.DrawText(g, text, _smallFont, info, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    /// <summary>한 픽셀을 LockBits 로 읽는다(GetPixel 보다 가볍다). 좌표는 이미지 안으로 맞춘다.</summary>
    internal static Color ReadPixel(Bitmap image, int x, int y)
    {
        x = Math.Clamp(x, 0, image.Width - 1);
        y = Math.Clamp(y, 0, image.Height - 1);
        var data = image.LockBits(new Rectangle(x, y, 1, 1), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { return Color.FromArgb(System.Runtime.InteropServices.Marshal.ReadInt32(data.Scan0)); }
        finally { image.UnlockBits(data); }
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
            _dimBrush.Dispose();
            _font.Dispose();
            _smallFont.Dispose();
            _titleFont.Dispose();
            _hintFont.Dispose();
            _cardFont.Dispose();
            _keyFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
