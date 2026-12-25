using System.Drawing.Drawing2D;

namespace DdoddoCapture;

internal sealed class AnnotationForm : Form
{
    private readonly Bitmap _source;
    private readonly AnnotationModel _model = new();
    private readonly AnnotationRenderer.MosaicCache _mosaics = new();
    private readonly AnnotationCanvas _canvas = new();
    private readonly ScrollPanel _viewport = new();
    private readonly Label _zoomLabel = new() { AutoSize = true, TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(6, 6, 3, 0) };
    private readonly Dictionary<AnnotationTool, Button> _toolButtons = [];
    private readonly List<Button> _widthButtons = [];
    private readonly List<ColorSwatch> _swatches = [];
    private readonly Button _undoButton;
    private readonly Button _resetButton;
    private readonly string _themeMode;
    private AnnotationTool _tool = AnnotationTool.Arrow;
    private Color _color = AnnotationModel.Palette[0];
    private bool _colorChosen;
    private int _widthLevel = 1; // 0 얇게, 1 보통, 2 굵게
    private Point _start, _current;
    private bool _dragging;
    private bool _spaceDown, _panning;
    private Point _panStart, _panScrollStart;
    private float _zoom = 1f;
    private Rectangle _view; // 지금 보이는 영역(원본 이미지 좌표). 자르기를 하면 줄어든다.

    /// <summary>편집 저장을 누르면 합성된 이미지를 넘긴다. 원본은 그대로 두고 보관함에 새 항목으로 넣을 때 쓴다.</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<Bitmap>? SavedToHistory { get; set; }

    /// <summary>`화면에 고정` 을 누르면 지금 편집 결과를 넘긴다. 받는 쪽은 복사해서 쓰고, 넘긴 이미지는 이 창이 정리한다.</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<Bitmap>? PinRequested { get; set; }

    internal AnnotationForm(Bitmap image, string themeMode = "system")
    {
        _source = (Bitmap)image.Clone();
        _themeMode = themeMode;
        _view = new Rectangle(Point.Empty, _source.Size);
        Text = "또또캡처 - 주석 편집";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = new Font("맑은 고딕", 10f);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1000, 480);
        Size = new Size(Math.Min(1180, Math.Max(1000, _source.Width + 48)), Math.Min(880, Math.Max(560, _source.Height + 190)));
        KeyPreview = true;
        var palette = ThemeHelper.GetPalette(themeMode);

        // 윗줄: 도구와 선 굵기. 아랫줄: 색과 동작. 좁은 창에서는 줄이 알아서 넘어가 잘리지 않는다.
        var toolRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 2), WrapContents = true };
        AddTool(toolRow, "화살표 (1)", AnnotationTool.Arrow);
        AddTool(toolRow, "사각형 (2)", AnnotationTool.Rectangle);
        AddTool(toolRow, "형광펜 (3)", AnnotationTool.Highlighter);
        AddTool(toolRow, "모자이크 (4)", AnnotationTool.Mosaic);
        AddTool(toolRow, "번호 (5)", AnnotationTool.StepNumber);
        AddTool(toolRow, "글자 (6)", AnnotationTool.Text);
        AddTool(toolRow, "자르기 (7)", AnnotationTool.Crop);
        toolRow.Controls.Add(new Label { Width = 10, Height = 28, Margin = new Padding(0) });
        toolRow.Controls.Add(new Label { Text = "굵기", AutoSize = true, Margin = new Padding(4, 7, 4, 0) });
        for (int i = 0; i < AnnotationModel.StrokeWidths.Count; i++)
        {
            int level = i;
            var b = AddButton(toolRow, AnnotationModel.StrokeNames[i], () => SelectWidth(level));
            _widthButtons.Add(b);
        }

        var actionRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 2, 8, 6), WrapContents = true };
        for (int i = 0; i < AnnotationModel.Palette.Count; i++)
        {
            var swatch = new ColorSwatch(AnnotationModel.Palette[i], AnnotationModel.PaletteNames[i], palette.Foreground) { Selected = i == 0 };
            swatch.Click += (_, _) => { _colorChosen = true; SelectColor(swatch.SwatchColor); };
            _swatches.Add(swatch);
            actionRow.Controls.Add(swatch);
        }
        actionRow.Controls.Add(new Label { Width = 10, Height = 28, Margin = new Padding(0) });
        _undoButton = AddButton(actionRow, "되돌리기 (Ctrl+Z)", Undo);
        _resetButton = AddButton(actionRow, "초기화 (R)", Reset);
        AddButton(actionRow, "−", () => ZoomAt(_zoom / 1.15f, CenterAnchor()));
        actionRow.Controls.Add(_zoomLabel);
        AddButton(actionRow, "+", () => ZoomAt(_zoom * 1.15f, CenterAnchor()));
        AddButton(actionRow, "100%", () => ZoomAt(1f, CenterAnchor()));
        AddButton(actionRow, "맞춤 (0)", Fit);
        AddButton(actionRow, "화면에 고정 (P)", PinCurrent);
        var save = AddButton(actionRow, "편집 저장 (Ctrl+S)", SaveEdited);
        AddButton(actionRow, "닫기 (Esc)", Close);

        _canvas.BackColor = Color.FromArgb(35, 37, 40);
        _canvas.Owner = this;
        _canvas.Cursor = Cursors.Cross;
        _canvas.MouseDown += CanvasMouseDown;
        _canvas.MouseMove += CanvasMouseMove;
        _canvas.MouseUp += CanvasMouseUp;
        _canvas.Paint += PaintAnnotations;
        _viewport.Dock = DockStyle.Fill;
        _viewport.AutoScroll = true;
        _viewport.Controls.Add(_canvas);
        Controls.Add(_viewport); Controls.Add(actionRow); Controls.Add(toolRow);
        KeyDown += OnEditorKeyDown;
        KeyUp += (_, e) => { if (e.KeyCode == Keys.Space) { _spaceDown = false; UpdateCanvasCursor(); } };
        Shown += (_, _) => Fit();
        _viewport.ViewportWheel += HandleWheel;
        _viewport.ViewportHorizontalWheel += delta => ScrollBy(-Math.Sign(delta) * 80, 0);
        ThemeHelper.Apply(this, themeMode);
        ThemeHelper.SetPrimary(save, true);
        UpdateToolHighlight();
        UpdateWidthHighlight();
        UpdateHistoryButtons();
    }

    private static AnnotationTool? ToolForKey(Keys key) => key switch
    {
        Keys.D1 or Keys.NumPad1 => AnnotationTool.Arrow,
        Keys.D2 or Keys.NumPad2 => AnnotationTool.Rectangle,
        Keys.D3 or Keys.NumPad3 => AnnotationTool.Highlighter,
        Keys.D4 or Keys.NumPad4 => AnnotationTool.Mosaic,
        Keys.D5 or Keys.NumPad5 => AnnotationTool.StepNumber,
        Keys.D6 or Keys.NumPad6 => AnnotationTool.Text,
        Keys.D7 or Keys.NumPad7 => AnnotationTool.Crop,
        _ => null,
    };

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        bool handled = true;
        if (e.KeyCode == Keys.Space) { _spaceDown = true; UpdateCanvasCursor(); }
        if (e.Control && e.KeyCode == Keys.Z) Undo();
        else if (e.Control && e.KeyCode == Keys.S) SaveEdited();
        else if (e.Control && (e.KeyCode is Keys.Oemplus or Keys.Add)) ZoomAt(_zoom * 1.15f, CenterAnchor());
        else if (e.Control && (e.KeyCode is Keys.OemMinus or Keys.Subtract)) ZoomAt(_zoom / 1.15f, CenterAnchor());
        else if (e.KeyCode == Keys.D0 || (e.Control && e.KeyCode == Keys.NumPad0)) Fit();
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Left) ScrollBy(-60, 0);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Right) ScrollBy(60, 0);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Up) ScrollBy(0, -60);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Down) ScrollBy(0, 60);
        else if (e.Modifiers == Keys.None && ToolForKey(e.KeyCode) is { } tool) SelectTool(tool);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.R) Reset();
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.P) PinCurrent();
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Escape)
        {
            // 그리던 중이면 그리기만 취소하고, 아니면 창을 닫는다.
            if (_dragging) { _dragging = false; _canvas.Capture = false; _canvas.Invalidate(); }
            else Close();
        }
        else handled = false;
        if (handled) { e.Handled = true; e.SuppressKeyPress = true; }
    }

    private Point ToImage(Point p)
    {
        var local = AnnotationViewport.CanvasToImage(p, _zoom, _view.Size);
        return new Point(local.X + _view.X, local.Y + _view.Y);
    }

    private Point CenterAnchor() => new(_viewport.ClientSize.Width / 2, _viewport.ClientSize.Height / 2);

    private void Fit()
    {
        if (_viewport.ClientSize.Width <= 0 || _viewport.ClientSize.Height <= 0) return;
        SetZoom(AnnotationViewport.FitZoom(_view.Size, _viewport.ClientSize), Point.Empty);
        _viewport.AutoScrollPosition = Point.Empty;
    }

    private void ZoomAt(float zoom, Point anchor)
    {
        var next = AnnotationViewport.ClampZoom(zoom);
        var oldScroll = new Point(-_viewport.AutoScrollPosition.X, -_viewport.AutoScrollPosition.Y);
        var nextScroll = AnnotationViewport.AnchorScroll(anchor, oldScroll, _zoom, next);
        SetZoom(next, nextScroll);
    }

    private void SetZoom(float zoom, Point scroll)
    {
        _zoom = AnnotationViewport.ClampZoom(zoom);
        _canvas.Size = new Size(Math.Max(1, (int)Math.Ceiling(_view.Width * _zoom)), Math.Max(1, (int)Math.Ceiling(_view.Height * _zoom)));
        _viewport.AutoScrollMinSize = _canvas.Size;
        _viewport.AutoScrollPosition = scroll;
        _zoomLabel.Text = $"{_zoom:P0}";
        _canvas.Invalidate();
    }

    private void ScrollBy(int dx, int dy)
    {
        var p = _viewport.AutoScrollPosition;
        _viewport.AutoScrollPosition = new Point(Math.Max(0, -p.X + dx), Math.Max(0, -p.Y + dy));
    }

    private void HandleWheel(MouseEventArgs e, Keys modifiers)
    {
        if (modifiers.HasFlag(Keys.Control)) ZoomAt(_zoom * (e.Delta > 0 ? 1.15f : 1f / 1.15f), _viewport.PointToClient(Cursor.Position));
        else if (modifiers.HasFlag(Keys.Shift)) ScrollBy(-Math.Sign(e.Delta) * 80, 0);
        else ScrollBy(0, -e.Delta);
    }

    private int CurrentWidth => AnnotationModel.StrokeForLevel(_widthLevel);

    private void CanvasMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _spaceDown))
        {
            _panning = true; _panStart = e.Location;
            _panScrollStart = new Point(-_viewport.AutoScrollPosition.X, -_viewport.AutoScrollPosition.Y);
            _canvas.Cursor = Cursors.SizeAll; _canvas.Capture = true; return;
        }
        if (e.Button != MouseButtons.Left) return;
        _canvas.Focus(); _start = _current = ToImage(e.Location); _dragging = true; _canvas.Invalidate();
    }

    private void CanvasMouseMove(object? sender, MouseEventArgs e)
    {
        if (_panning) { _viewport.AutoScrollPosition = new Point(Math.Max(0, _panScrollStart.X - (e.X - _panStart.X)), Math.Max(0, _panScrollStart.Y - (e.Y - _panStart.Y))); return; }
        if (_dragging) { _current = ToImage(e.Location); _canvas.Invalidate(); }
    }

    private void CanvasMouseUp(object? sender, MouseEventArgs e)
    {
        if (_panning) { _panning = false; _canvas.Capture = false; UpdateCanvasCursor(); return; }
        if (!_dragging || e.Button != MouseButtons.Left) return;
        _dragging = false;
        _current = ToImage(e.Location);
        var item = BuildAnnotation();
        if (item == null) { _canvas.Invalidate(); return; }
        if (item.Tool == AnnotationTool.Text)
        {
            var text = TextPromptForm.Ask(this, _themeMode);
            if (text == null) { _canvas.Invalidate(); return; }
            item = item with { Text = text };
        }
        if (_model.Add(item)) AfterModelChanged(item.Tool == AnnotationTool.Crop);
        else _canvas.Invalidate();
    }

    /// <summary>지금 도구와 드래그로 주석 하나를 만든다. 자르기는 끝점 픽셀까지 포함한다.</summary>
    private Annotation? BuildAnnotation() => _tool switch
    {
        AnnotationTool.Crop => new Annotation(AnnotationTool.Crop, DragCrop().Location, new Point(DragCrop().Right, DragCrop().Bottom), _color),
        AnnotationTool.StepNumber => new Annotation(_tool, _current, _current, _color, CurrentWidth, null, _model.NextStepNumber),
        AnnotationTool.Text => new Annotation(_tool, _current, _current, _color, CurrentWidth, "-"),
        AnnotationTool.Highlighter or AnnotationTool.Mosaic => new Annotation(_tool, _start, _current, _color),
        _ => new Annotation(_tool, _start, _current, _color, CurrentWidth),
    };

    /// <summary>드래그 중인 자르기 영역. 마지막 픽셀까지 포함하도록 오른쪽·아래를 1씩 늘린다(보이는 영역 안으로 제한).</summary>
    private Rectangle DragCrop()
    {
        var r = AnnotationModel.Normalize(_start, _current);
        return Rectangle.Intersect(Rectangle.FromLTRB(r.Left, r.Top, r.Right + 1, r.Bottom + 1), _view);
    }

    private void UpdateCanvasCursor() => _canvas.Cursor = _spaceDown ? Cursors.SizeAll : Cursors.Cross;

    private void AddTool(Control bar, string text, AnnotationTool tool)
        => _toolButtons[tool] = AddButton(bar, text, () => SelectTool(tool));

    private static Button AddButton(Control bar, string text, Action action)
    {
        var b = new Button { Text = text, AutoSize = true, TabStop = false };
        b.Click += (_, _) => action();
        bar.Controls.Add(b);
        return b;
    }

    private void SelectTool(AnnotationTool tool)
    {
        _tool = tool;
        // 색을 직접 고르지 않았다면 형광펜은 노랑, 나머지는 빨강으로 맞춘다.
        if (!_colorChosen) SelectColor(AnnotationModel.Palette[tool == AnnotationTool.Highlighter ? 2 : 0]);
        UpdateToolHighlight();
        UpdateWidthHighlight();
    }

    private void SelectWidth(int level)
    {
        _widthLevel = Math.Clamp(level, 0, AnnotationModel.StrokeWidths.Count - 1);
        UpdateWidthHighlight();
    }

    private void UpdateToolHighlight()
    {
        foreach (var (tool, button) in _toolButtons) ThemeHelper.SetPrimary(button, tool == _tool);
    }

    /// <summary>굵기는 화살표·사각형·번호·글자에만 쓴다. 다른 도구에서는 단추를 흐리게 보여 준다.</summary>
    private void UpdateWidthHighlight()
    {
        bool usable = _tool is AnnotationTool.Arrow or AnnotationTool.Rectangle or AnnotationTool.StepNumber or AnnotationTool.Text;
        for (int i = 0; i < _widthButtons.Count; i++)
        {
            _widthButtons[i].Enabled = usable;
            ThemeHelper.SetPrimary(_widthButtons[i], usable && i == _widthLevel);
        }
    }

    private void SelectColor(Color color)
    {
        _color = color;
        foreach (var swatch in _swatches) swatch.Selected = swatch.SwatchColor == color;
    }

    private void UpdateHistoryButtons()
    {
        _undoButton.Enabled = _model.CanUndo;
        _resetButton.Enabled = _model.CanUndo;
    }

    private void Undo()
    {
        if (!_model.CanUndo) return;
        bool wasCrop = _model.Items[^1].Tool == AnnotationTool.Crop;
        _model.Undo();
        AfterModelChanged(wasCrop);
    }

    private void Reset()
    {
        if (!_model.CanUndo) return;
        bool hadCrop = _model.Items.Any(i => i.Tool == AnnotationTool.Crop);
        _model.Clear();
        AfterModelChanged(hadCrop);
    }

    /// <summary>주석이 바뀐 뒤 캐시·보이는 영역·단추 상태를 맞춘다. 자르기가 바뀌었으면 화면에 맞춰 다시 보여 준다.</summary>
    private void AfterModelChanged(bool cropChanged)
    {
        _mosaics.Retain(_model.Items);
        UpdateHistoryButtons();
        if (cropChanged)
        {
            _view = _model.CropBounds(_source.Size) ?? new Rectangle(Point.Empty, _source.Size);
            Fit();
        }
        _canvas.Invalidate();
    }

    private void PaintAnnotations(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = _zoom > 2f ? InterpolationMode.HighQualityBilinear : InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(_zoom, _zoom);
        g.TranslateTransform(-_view.X, -_view.Y);
        g.DrawImage(_source, new Rectangle(0, 0, _source.Width, _source.Height), 0, 0, _source.Width, _source.Height, GraphicsUnit.Pixel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var item in _model.Items) AnnotationRenderer.Draw(g, item, _source, _mosaics);
        if (_dragging) DrawPreview(g);
    }

    private void DrawPreview(Graphics g)
    {
        switch (_tool)
        {
            case AnnotationTool.Crop:
                DrawCropPreview(g);
                break;
            case AnnotationTool.Mosaic:
                {
                    using var tint = new SolidBrush(Color.FromArgb(70, 255, 255, 255));
                    using var dash = new Pen(Color.White, 1f / Math.Max(_zoom, 0.25f)) { DashStyle = DashStyle.Dash };
                    var r = AnnotationModel.Normalize(_start, _current);
                    g.FillRectangle(tint, r);
                    g.DrawRectangle(dash, r);
                    break;
                }
            case AnnotationTool.Text:
                AnnotationRenderer.Draw(g, new Annotation(_tool, _current, _current, _color, CurrentWidth, "Aa"), _source);
                break;
            default:
                if (BuildAnnotation() is { } preview) AnnotationRenderer.Draw(g, preview, _source);
                break;
        }
    }

    /// <summary>자르기 미리보기: 남길 영역 밖을 어둡게 하고 크기를 보여 준다.</summary>
    private void DrawCropPreview(Graphics g)
    {
        var keep = DragCrop();
        var state = g.Save();
        g.ExcludeClip(keep);
        using (var dim = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRectangle(dim, _view);
        g.Restore(state);
        float line = 1.5f / Math.Max(_zoom, 0.25f);
        using (var edge = new Pen(Color.White, line)) g.DrawRectangle(edge, keep);
        using (var dash = new Pen(Color.FromArgb(0, 168, 232), line) { DashStyle = DashStyle.Dash }) g.DrawRectangle(dash, keep);
        string label = $"{keep.Width} × {keep.Height}";
        using var font = new Font("맑은 고딕", 12f / Math.Max(_zoom, 0.25f), FontStyle.Bold, GraphicsUnit.Pixel);
        var size = g.MeasureString(label, font);
        var tag = new RectangleF(keep.X, Math.Max(_view.Y, keep.Y - size.Height - 4f / Math.Max(_zoom, 0.25f)), size.Width + 8f / Math.Max(_zoom, 0.25f), size.Height + 2f / Math.Max(_zoom, 0.25f));
        using (var bg = new SolidBrush(Color.FromArgb(230, 20, 24, 28))) g.FillRectangle(bg, tag);
        g.DrawString(label, font, Brushes.White, tag.X + 4f / Math.Max(_zoom, 0.25f), tag.Y + 1f / Math.Max(_zoom, 0.25f));
    }

    private sealed class AnnotationCanvas : Control
    {
        internal AnnotationForm? Owner;
        internal AnnotationCanvas() { DoubleBuffered = true; TabStop = true; }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Owner?.HandleWheel(e, ModifierKeys);
        }
    }

    private sealed class ScrollPanel : Panel
    {
        internal event Action<MouseEventArgs, Keys>? ViewportWheel;
        internal event Action<int>? ViewportHorizontalWheel;
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ViewportWheel?.Invoke(e, ModifierKeys);
            base.OnMouseWheel(e);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020E)
            {
                ViewportHorizontalWheel?.Invoke((short)((long)m.WParam >> 16));
                return;
            }
            base.WndProc(ref m);
        }
    }

    /// <summary>주석과 자르기를 모두 적용한 결과 이미지. 호출한 쪽에서 Dispose 한다.</summary>
    private Bitmap Render() => AnnotationRenderer.Render(_source, _model.Items, _model.CropBounds(_source.Size));

    private void PinCurrent()
    {
        if (PinRequested == null) return;
        try
        {
            using var image = Render();
            PinRequested(image); // 고정 창이 복사본을 들고 있으므로 여기서 바로 닫아도 된다.
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "화면에 고정 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    /// <summary>편집본을 클립보드에 복사하고 콜백으로 넘긴 뒤 창을 닫는다. 원본은 건드리지 않는다.</summary>
    private void SaveEdited()
    {
        try
        {
            using var image = Render();
            ClipboardHelper.SetImage(image);
            SavedToHistory?.Invoke(image);
            Close();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "편집 저장 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _mosaics.Dispose();
            _source.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>색 견본 단추. 지금 고른 색은 굵은 테두리로 표시한다.</summary>
    private sealed class ColorSwatch : Control
    {
        private readonly Color _ring;
        private bool _selected;

        public ColorSwatch(Color color, string name, Color ring)
        {
            SwatchColor = color;
            _ring = ring;
            Size = new Size(28, 28);
            Margin = new Padding(3, 0, 3, 0);
            Cursor = Cursors.Hand;
            TabStop = false;
            DoubleBuffered = true;
            AccessibleName = name;
            new ToolTip().SetToolTip(this, name);
        }

        public Color SwatchColor { get; }

        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Selected
        {
            get => _selected;
            set { _selected = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var fillRect = new RectangleF(5, 5, Width - 10, Height - 10);
            using (var brush = new SolidBrush(SwatchColor)) g.FillEllipse(brush, fillRect);
            // 흰색·검정은 배경과 섞이므로 옅은 테두리를 둔다.
            using (var edge = new Pen(Color.FromArgb(110, 128, 128, 128), 1)) g.DrawEllipse(edge, fillRect);
            if (_selected)
            {
                using var ring = new Pen(_ring, 2.5f);
                g.DrawEllipse(ring, new RectangleF(1.5f, 1.5f, Width - 4, Height - 4));
            }
        }
    }
}
