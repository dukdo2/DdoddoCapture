using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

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
    private readonly StepperBox _widthBox;
    private readonly StrokePreview _widthPreview;
    private readonly List<ColorSwatch> _swatches = [];
    private readonly Font _uiFont = new("맑은 고딕", 10f);
    private readonly ToolTip _toolTip = new();
    private readonly System.Windows.Forms.Timer _settleTimer = new() { Interval = 160 };
    private readonly ImageAttributes _edgeClamp = new();
    private bool _fastRender; // 끌기·이동·확대 중에는 빠른 보간으로 그린다.
    private readonly Button _undoButton;
    private readonly Button _resetButton;
    private readonly string _themeMode;
    private AnnotationTool _tool = AnnotationTool.Arrow;
    private Color _color = AnnotationModel.Palette[0];
    private bool _colorChosen;
    private int _strokeWidth = AnnotationModel.NormalStroke; // 1-24px. 3단 단추(2/4/7)와 숫자 입력이 같은 값을 쓴다.
    private Point _start, _current;
    private bool _dragging;
    private bool _spaceDown, _panning;
    private Point _panStart, _panScrollStart;
    private float _zoom = 1f;
    private Rectangle _view; // 지금 보이는 영역(원본 이미지 좌표). 자르기를 하면 줄어든다.

    // 글자 복사. 인식 결과와 선택 영역의 좌표는 지금 보이는 영역(_view) 기준이다.
    private readonly PillToast _toast = new();
    private readonly Button _copyTextButton;
    private Task<OcrExtractionResult>? _ocrTask; // 주석·자르기가 바뀌기 전까지 다시 쓴다.
    private OcrExtractionResult? _textResult;    // 텍스트 선택 도구가 화면에 보여 주는 결과.
    private RectangleF? _textSelection;
    private AnnotationTool _toolBeforeText = AnnotationTool.Arrow;
    private bool _closed;

    /// <summary>글자 인식과 클립보드 쓰기. 시험에서는 바꿔 끼운다.</summary>
    internal Func<Bitmap, Task<OcrExtractionResult>> RecognizeText = OcrService.RecognizeAsync;
    internal Func<string, bool> CopyText = ClipboardHelper.SetText;

    /// <summary>편집 저장을 누르면 합성된 이미지를 넘긴다. 원본은 그대로 두고 보관함에 새 항목으로 넣을 때 쓴다.</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<Bitmap, byte[]>? SavedToHistory { get; set; }

    /// <summary>`화면에 고정` 을 누르면 지금 편집 결과를 넘긴다. 받는 쪽은 복사해서 쓰고, 넘긴 이미지는 이 창이 정리한다.</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<Bitmap>? PinRequested { get; set; }

    /// <summary>선 굵기가 바뀔 때마다 새 굵기(1-24px)를 넘긴다. 설정에 저장해 다음 편집 창에서 이어 쓴다.</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<int>? StrokeWidthChanged { get; set; }

    internal AnnotationForm(Bitmap image, string themeMode = "system", int strokeWidth = AnnotationModel.NormalStroke)
    {
        _strokeWidth = AnnotationModel.ClampStroke(strokeWidth);
        _source = (Bitmap)image.Clone();
        _themeMode = themeMode;
        _view = new Rectangle(Point.Empty, _source.Size);
        Text = "또또캡처 - 주석 편집";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = _uiFont;
        _edgeClamp.SetWrapMode(WrapMode.TileFlipXY);
        _settleTimer.Tick += (_, _) => { _settleTimer.Stop(); _fastRender = false; _canvas.Invalidate(); };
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
        AddTool(toolRow, "텍스트 선택 (8)", AnnotationTool.TextSelect);
        _copyTextButton = AddButton(toolRow, "텍스트 복사", CopyAllText);
        _toolTip.SetToolTip(_toolButtons[AnnotationTool.TextSelect], "이미지 속 글자를 끌어서 골라 복사");
        _toolTip.SetToolTip(_copyTextButton, "이미지 속 글자 전체 복사 (Ctrl+Shift+C)");
        toolRow.Controls.Add(new Label { Width = 10, Height = 28, Margin = new Padding(0) });
        toolRow.Controls.Add(new Label { Text = "굵기", AutoSize = true, Margin = new Padding(4, 7, 4, 0) });
        for (int i = 0; i < AnnotationModel.StrokeWidths.Count; i++)
        {
            int level = i;
            var b = AddButton(toolRow, AnnotationModel.StrokeNames[i], () => SelectWidth(level));
            _widthButtons.Add(b);
            _toolTip.SetToolTip(b, $"{AnnotationModel.StrokeWidths[i]}px");
        }
        _widthBox = new StepperBox(AnnotationModel.MinStroke, AnnotationModel.MaxStroke, _strokeWidth) { Margin = new Padding(6, 0, 0, 0) };
        _widthBox.ValueChanged += (_, _) => SetStrokeWidth(_widthBox.Value);
        _toolTip.SetToolTip(_widthBox, "선 굵기 1-24px  ( [ 가늘게  ] 굵게 )");
        // 숫자 칸·미리보기는 한 덩어리로 묶어, 줄이 넘어가도 따로 떨어지지 않게 한다.
        var widthGroup = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Padding = new Padding(0) };
        widthGroup.Controls.Add(_widthBox);
        widthGroup.Controls.Add(new Label { Text = "px", AutoSize = true, Margin = new Padding(3, 7, 6, 0) });
        _widthPreview = new StrokePreview(palette) { Margin = new Padding(0, 0, 0, 0) };
        _widthPreview.Thickness = _strokeWidth;
        _widthPreview.LineColor = _color;
        _toolTip.SetToolTip(_widthPreview, "지금 색과 굵기 미리보기");
        widthGroup.Controls.Add(_widthPreview);
        widthGroup.Controls.Add(new Label { Text = "[ ] 키", AutoSize = true, Margin = new Padding(6, 7, 0, 0), ForeColor = SystemColors.GrayText });
        toolRow.Controls.Add(widthGroup);

        var actionRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 2, 8, 6), WrapContents = true };
        for (int i = 0; i < AnnotationModel.Palette.Count; i++)
        {
            var swatch = new ColorSwatch(AnnotationModel.Palette[i], AnnotationModel.PaletteNames[i], palette.Foreground) { Selected = i == 0 };
            _toolTip.SetToolTip(swatch, AnnotationModel.PaletteNames[i]);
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
        Controls.Add(_toast);
        _toast.BringToFront();
        Resize += (_, _) => _toast.Reposition();
        KeyDown += OnEditorKeyDown;
        KeyUp += (_, e) => { if (e.KeyCode == Keys.Space) { _spaceDown = false; UpdateCanvasCursor(); } };
        Shown += (_, _) => Fit();
        _viewport.Scroll += (_, _) => MarkInteractive();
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
        Keys.D8 or Keys.NumPad8 => AnnotationTool.TextSelect,
        _ => null,
    };

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        bool bracket = e.KeyCode is Keys.OemOpenBrackets or Keys.Oem6;
        if (_widthBox.ContainsFocus && !bracket)
        {
            // 굵기 숫자를 입력하는 중에는 숫자·글자 단축키(1-7, R, P …)가 도구를 바꾸지 않게 한다.
            if (e.KeyCode is Keys.Enter or Keys.Escape)
            {
                _canvas.Focus();
                e.Handled = true; e.SuppressKeyPress = true;
            }
            return;
        }
        bool handled = true;
        if (e.KeyCode == Keys.Space) { _spaceDown = true; UpdateCanvasCursor(); }
        if (e.Control && e.Shift && e.KeyCode == Keys.C) CopyAllText();
        else if (e.Control && e.KeyCode == Keys.C && _tool == AnnotationTool.TextSelect) CopySelectedText();
        else if (e.Control && e.KeyCode == Keys.Z) Undo();
        else if (e.Control && e.KeyCode == Keys.S) SaveEdited();
        else if (e.Control && (e.KeyCode is Keys.Oemplus or Keys.Add)) ZoomAt(_zoom * 1.15f, CenterAnchor());
        else if (e.Control && (e.KeyCode is Keys.OemMinus or Keys.Subtract)) ZoomAt(_zoom / 1.15f, CenterAnchor());
        else if (e.KeyCode == Keys.D0 || (e.Control && e.KeyCode == Keys.NumPad0)) Fit();
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Left) ScrollBy(-60, 0);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Right) ScrollBy(60, 0);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Up) ScrollBy(0, -60);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Down) ScrollBy(0, 60);
        else if (e.Modifiers == Keys.None && ToolForKey(e.KeyCode) is { } tool) SelectTool(tool);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.OemOpenBrackets) SetStrokeWidth(_strokeWidth - 1);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Oem6) SetStrokeWidth(_strokeWidth + 1);
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.R) Reset();
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.P) PinCurrent();
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Escape)
        {
            // 그리던 중이면 그리기만 취소한다. 텍스트 선택 도구에서는 선택 해제, 도구 끝내기 순서. 그 밖에는 창을 닫는다.
            if (_dragging)
            {
                _dragging = false; _canvas.Capture = false;
                if (_tool == AnnotationTool.TextSelect) _textSelection = null;
                _canvas.Invalidate();
            }
            else if (_tool == AnnotationTool.TextSelect)
            {
                if (_textSelection != null) { _textSelection = null; _canvas.Invalidate(); }
                else SelectTool(_toolBeforeText);
            }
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
        MarkInteractive();
        _canvas.Invalidate();
    }

    private void ScrollBy(int dx, int dy)
    {
        var p = _viewport.AutoScrollPosition;
        MarkInteractive();
        _viewport.AutoScrollPosition = new Point(Math.Max(0, -p.X + dx), Math.Max(0, -p.Y + dy));
    }

    private void HandleWheel(MouseEventArgs e, Keys modifiers)
    {
        if (modifiers.HasFlag(Keys.Control)) ZoomAt(_zoom * (e.Delta > 0 ? 1.15f : 1f / 1.15f), _viewport.PointToClient(Cursor.Position));
        else if (modifiers.HasFlag(Keys.Shift)) ScrollBy(-Math.Sign(e.Delta) * 80, 0);
        else ScrollBy(0, -e.Delta);
    }

    /// <summary>이동·확대가 이어지는 동안 빠른 보간을 쓰고, 잠시 멈추면 고품질로 다시 그린다.</summary>
    private void MarkInteractive()
    {
        _fastRender = true;
        _settleTimer.Stop();
        _settleTimer.Start();
    }

    private int CurrentWidth => _strokeWidth;

    private void CanvasMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _spaceDown))
        {
            _panning = true; _panStart = e.Location;
            _panScrollStart = new Point(-_viewport.AutoScrollPosition.X, -_viewport.AutoScrollPosition.Y);
            _canvas.Cursor = Cursors.SizeAll; _canvas.Capture = true; return;
        }
        if (e.Button != MouseButtons.Left) return;
        _canvas.Focus(); _start = _current = ToImage(e.Location); _dragging = true;
        if (_tool == AnnotationTool.TextSelect) _textSelection = null;
        _canvas.Invalidate();
    }

    private void CanvasMouseMove(object? sender, MouseEventArgs e)
    {
        if (_panning) { MarkInteractive(); _viewport.AutoScrollPosition = new Point(Math.Max(0, _panScrollStart.X - (e.X - _panStart.X)), Math.Max(0, _panScrollStart.Y - (e.Y - _panStart.Y))); return; }
        if (!_dragging) return;
        _current = ToImage(e.Location);
        if (_tool == AnnotationTool.TextSelect) _textSelection = DragSelection();
        _canvas.Invalidate();
    }

    private void CanvasMouseUp(object? sender, MouseEventArgs e)
    {
        if (_panning) { _panning = false; _canvas.Capture = false; UpdateCanvasCursor(); return; }
        if (!_dragging || e.Button != MouseButtons.Left) return;
        _dragging = false;
        _current = ToImage(e.Location);
        if (_tool == AnnotationTool.TextSelect) { FinishTextSelection(); return; }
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
        AnnotationTool.TextSelect => null,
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

    private void UpdateCanvasCursor()
        => _canvas.Cursor = _spaceDown ? Cursors.SizeAll : _tool == AnnotationTool.TextSelect ? Cursors.IBeam : Cursors.Cross;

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
        if (tool == AnnotationTool.TextSelect && _tool != AnnotationTool.TextSelect) _toolBeforeText = _tool;
        _tool = tool;
        _textSelection = null;
        // 색을 직접 고르지 않았다면 형광펜은 노랑, 나머지는 빨강으로 맞춘다.
        if (!_colorChosen) SelectColor(AnnotationModel.Palette[tool == AnnotationTool.Highlighter ? 2 : 0]);
        UpdateToolHighlight();
        UpdateWidthHighlight();
        UpdateCanvasCursor();
        _canvas.Invalidate();
        if (tool == AnnotationTool.TextSelect) ShowTextBoxes();
    }

    private void SelectWidth(int level) => SetStrokeWidth(AnnotationModel.StrokeForLevel(level));

    /// <summary>선 굵기를 1-24px 로 맞춰 단추·숫자 칸·미리보기에 반영하고 바뀌었으면 알린다.</summary>
    private void SetStrokeWidth(int width)
    {
        // 0 이하는 ClampStroke 가 "지정 안 함(4px)"으로 보므로, 키로 내리다 1px 에서 4px 로 튀지 않게 직접 맞춘다.
        int next = Math.Clamp(width, AnnotationModel.MinStroke, AnnotationModel.MaxStroke);
        if (_widthBox.Value != next) _widthBox.Value = next; // 값이 바뀌면 ValueChanged 로 다시 들어온다.
        if (next == _strokeWidth) { UpdateWidthHighlight(); return; }
        _strokeWidth = next;
        _widthPreview.Thickness = next;
        UpdateWidthHighlight();
        StrokeWidthChanged?.Invoke(next);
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
            ThemeHelper.SetPrimary(_widthButtons[i], usable && AnnotationModel.StrokeWidths[i] == _strokeWidth);
        }
        _widthBox.Enabled = usable;
        _widthPreview.Enabled = usable;
    }

    private void SelectColor(Color color)
    {
        _color = color;
        _widthPreview.LineColor = color;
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
        // 이미지가 달라졌으니 읽어 둔 글자를 버린다(모자이크로 가린 글자가 남아 복사되지 않게).
        _ocrTask = null;
        _textResult = null;
        _textSelection = null;
        if (cropChanged)
        {
            _view = _model.CropBounds(_source.Size) ?? new Rectangle(Point.Empty, _source.Size);
            Fit();
        }
        _canvas.Invalidate();
        if (_tool == AnnotationTool.TextSelect) ShowTextBoxes();
    }

    private void PaintAnnotations(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = AnnotationViewport.PickInterpolation(_fastRender || _dragging || _panning, _zoom);
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        // 다시 그리는 영역에 해당하는 원본 부분만 확대해서 그린다(큰 이미지도 프레임이 떨어지지 않는다).
        var src = AnnotationViewport.VisibleSource(e.ClipRectangle, _zoom, _view);
        if (!src.IsEmpty)
        {
            float dx = (src.X - _view.X) * _zoom, dy = (src.Y - _view.Y) * _zoom;
            float dw = src.Width * _zoom, dh = src.Height * _zoom;
            PointF[] dest = [new(dx, dy), new(dx + dw, dy), new(dx, dy + dh)];
            g.DrawImage(_source, dest, src, GraphicsUnit.Pixel, _edgeClamp);
        }

        g.ScaleTransform(_zoom, _zoom);
        g.TranslateTransform(-_view.X, -_view.Y);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var item in _model.Items) AnnotationRenderer.Draw(g, item, _source, _mosaics);
        if (_tool == AnnotationTool.TextSelect) DrawTextBoxes(g);
        if (_dragging) DrawPreview(g);
    }

    private void DrawPreview(Graphics g)
    {
        switch (_tool)
        {
            case AnnotationTool.TextSelect:
                {
                    using var dash = new Pen(Color.FromArgb(37, 99, 235), 1f / Math.Max(_zoom, 0.25f)) { DashStyle = DashStyle.Dash };
                    g.DrawRectangle(dash, AnnotationModel.Normalize(_start, _current));
                    break;
                }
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

    // ── 글자 복사 ──

    private void Notify(string message, bool? success) => _toast.Display(message, success, ThemeHelper.IsDark(_themeMode));

    /// <summary>지금 저장될 모습(주석·자르기 반영)의 글자를 읽는다. 바뀐 것이 없으면 읽어 둔 결과를 쓴다.</summary>
    private Task<OcrExtractionResult> ReadTextAsync()
    {
        // 읽는 중이거나 제대로 읽은 결과는 다시 쓰고, 실패한 결과는 다시 시도한다.
        if (_ocrTask is { } cached && (!cached.IsCompleted || (cached.IsCompletedSuccessfully && cached.Result.ErrorMessage == null)))
            return cached;
        using var image = Render();
        return _ocrTask = RecognizeText(image);
    }

    /// <summary>이미지의 글자를 모두 클립보드에 복사한다.</summary>
    private async void CopyAllText()
    {
        if (!_copyTextButton.Enabled) return;
        _copyTextButton.Enabled = false;
        try
        {
            var reading = ReadTextAsync();
            if (!reading.IsCompleted) Notify("글자를 읽는 중…", null);
            var result = await reading;
            if (_closed || IsDisposed) return; // 그사이 닫았으면 클립보드를 건드리지 않는다.
            var (message, success) = OcrService.CopyNotice(result);
            if (success && !CopyText(result.FullText)) (message, success) = ("복사하지 못했습니다.", false);
            Notify(message, success);
        }
        catch (Exception ex)
        {
            Log.Write("글자 복사 실패: " + ex.Message);
            if (!_closed && !IsDisposed) Notify(OcrService.FailedMessage, false);
        }
        finally { if (!IsDisposed) _copyTextButton.Enabled = true; }
    }

    /// <summary>텍스트 선택 도구를 켰을 때 인식한 글자 자리를 보여 준다.</summary>
    private async void ShowTextBoxes()
    {
        try
        {
            var reading = ReadTextAsync();
            if (!reading.IsCompleted) Notify("글자를 읽는 중…", null);
            var result = await reading;
            if (_closed || IsDisposed || _tool != AnnotationTool.TextSelect || reading != _ocrTask) return;
            _textResult = result;
            if (result.ErrorMessage != null) Notify(result.ErrorMessage, false);
            else if (!result.HasText) Notify(OcrService.NoTextMessage, false);
            else Notify("복사할 글자를 끌어서 선택하세요", null);
            _canvas.Invalidate();
        }
        catch (Exception ex)
        {
            Log.Write("글자 인식 표시 실패: " + ex.Message);
            if (!_closed && !IsDisposed) Notify(OcrService.FailedMessage, false);
        }
    }

    private RectangleF DragSelection()
    {
        var r = AnnotationModel.Normalize(_start, _current);
        return new RectangleF(r.X - _view.X, r.Y - _view.Y, r.Width, r.Height);
    }

    /// <summary>끌기를 마치면 걸친 글자를 바로 복사한다. 그냥 누른 것(화면에서 3px 미만)은 선택 해제.</summary>
    private void FinishTextSelection()
    {
        var area = DragSelection();
        bool click = area.Width * _zoom < 3 && area.Height * _zoom < 3;
        _textSelection = click ? null : area;
        _canvas.Invalidate();
        if (!click) CopySelectedText();
    }

    private void CopySelectedText()
    {
        if (_textResult is not { HasText: true } result)
        {
            if (_textResult == null) Notify("글자를 읽는 중…", null);
            else Notify(_textResult.ErrorMessage ?? OcrService.NoTextMessage, false);
            return;
        }
        if (_textSelection is not { } area) { Notify("복사할 글자를 먼저 끌어서 선택하세요", false); return; }
        var text = OcrService.ExtractTextInRect(result, area);
        if (text.Length == 0) { Notify("선택한 곳에 글자가 없습니다.", false); return; }
        bool copied = CopyText(text);
        Notify(copied ? "선택한 글자를 복사했습니다" : "복사하지 못했습니다.", copied);
    }

    private void DrawTextBoxes(Graphics g)
    {
        if (_textResult is not { } result) return;
        var selected = _textSelection is { } area ? OcrService.WordsInRect(result, area).ToHashSet() : [];
        float line = 1f / Math.Max(_zoom, 0.25f);
        // 밝은 이미지와 어두운 이미지 모두에서 보이는 파랑을 반투명하게 얹는다.
        using var idleFill = new SolidBrush(Color.FromArgb(38, 14, 165, 233));
        using var idleEdge = new Pen(Color.FromArgb(170, 14, 165, 233), line);
        using var pickedFill = new SolidBrush(Color.FromArgb(120, 37, 99, 235));
        using var pickedEdge = new Pen(Color.FromArgb(240, 37, 99, 235), line * 1.5f);
        foreach (var word in result.Words)
        {
            var box = word.Bounds;
            box.Offset(_view.X, _view.Y);
            box.Inflate(1, 1);
            bool picked = selected.Contains(word);
            g.FillRectangle(picked ? pickedFill : idleFill, box);
            g.DrawRectangle(picked ? pickedEdge : idleEdge, box.X, box.Y, box.Width, box.Height);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closed = true;
        base.OnFormClosed(e);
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
            var png = PngCodec.Encode(image); // 클립보드와 보관함이 같은 바이트를 쓴다.
            ClipboardHelper.SetImage(image, png);
            SavedToHistory?.Invoke(image, png);
            Close();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "편집 저장 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _settleTimer.Stop();
            _settleTimer.Dispose();
            _mosaics.Dispose();
            _source.Dispose();
            _edgeClamp.Dispose();
        }
        base.Dispose(disposing);
        if (!disposing) return;
        _toolTip.Dispose();
        _uiFont.Dispose();
    }

    /// <summary>지금 색과 굵기로 그은 짧은 선을 보여 준다. 바탕은 선 색과 잘 구분되는 쪽으로 고른다.</summary>
    private sealed class StrokePreview : Control
    {
        private readonly ThemeHelper.Palette _p;
        private Color _line = AnnotationModel.Palette[0];
        private int _width = AnnotationModel.NormalStroke;

        public StrokePreview(ThemeHelper.Palette palette)
        {
            _p = palette;
            Size = new Size(76, 32);
            DoubleBuffered = true;
            TabStop = false;
        }

        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Color LineColor { get => _line; set { _line = value; Invalidate(); } }

        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int Thickness
        {
            get => _width;
            set { _width = AnnotationModel.ClampStroke(value); Invalidate(); }
        }

        /// <summary>선 색이 밝으면 어두운 바탕, 아주 어두우면 밝은 바탕, 그 외에는 입력칸 색.</summary>
        internal static Color BackgroundFor(Color line, Color input)
        {
            double lum = (0.299 * line.R + 0.587 * line.G + 0.114 * line.B) / 255.0;
            if (lum > 0.62) return Color.FromArgb(0x2B, 0x30, 0x38);
            if (lum < 0.2) return Color.FromArgb(0xF0, 0xF2, 0xF4);
            return input;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? _p.Background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var box = new Rectangle(0, 0, base.Width - 1, base.Height - 1);
            using (var bg = new SolidBrush(BackgroundFor(_line, _p.Input))) g.FillRectangle(bg, box);
            using (var border = new Pen(_p.ButtonBorder, 1)) g.DrawRectangle(border, box);
            float thickness = Math.Min(_width, base.Height - 6);
            var color = Enabled ? _line : Color.FromArgb(90, _line);
            using var pen = new Pen(color, thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float pad = 6 + thickness / 2f;
            g.DrawLine(pen, pad, base.Height / 2f, base.Width - pad, base.Height / 2f);
        }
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
