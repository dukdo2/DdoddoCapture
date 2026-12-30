using System.Drawing.Drawing2D;

namespace DdoddoCapture;

/// <summary>최근 캡처 N 개를 훑어보고 다시 복사·저장·편집하는 보관함 창. Shift/Ctrl 로 여러 장을 고를 수 있다.</summary>
internal sealed class HistoryForm : Form
{
    private const string SponsorUrl = "https://github.com/sponsors/dukdo2";

    private readonly CaptureHistoryStore _store;
    private readonly AppSettings _settings;
    private readonly bool _dark;
    private readonly DragList _list = new();
    private readonly Action<Bitmap>? _pin;
    private readonly PictureBox _preview = new() { SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill };
    private readonly Label _caption = new() { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "보관된 캡처가 없습니다.\n캡처하면 이곳에 최근 캡처가 쌓입니다." };
    private readonly Label _count = new() { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(12, 8, 6, 0) };
    private readonly Button _copyButton = new() { Text = "복사 (Ctrl+C)", AutoSize = true };
    private readonly Button _copyTextButton = new() { Text = "텍스트 복사", AutoSize = true, MinimumSize = new Size(100, 28) };
    private readonly ContextMenuStrip _itemMenu = new();
    private readonly ToolTip _toolTip = new();
    private readonly Button _saveButton = new() { Text = "저장 (Ctrl+S)", AutoSize = true };
    private readonly Button _editButton = new() { Text = "편집 (Enter)", AutoSize = true };
    private readonly Button _pinButton = new() { Text = "화면에 고정 (P)", AutoSize = true };
    private readonly Button _deleteButton = new() { Text = "삭제 (Delete)", AutoSize = true };
    private readonly Button _clearButton = new() { Text = "비우기", AutoSize = true };
    private readonly PillToast _toast = new();
    private readonly Panel _bottomBar;
    private readonly Color _selectColor;
    private readonly Color _textColor;
    private readonly Color _mutedColor;
    private readonly List<Button> _linkButtons = [];
    private readonly Font _uiFont = new("맑은 고딕", 10f);
    private readonly Font _boldFont;
    private Bitmap? _currentImage;
    private int _shownId = -1;
    private bool _refreshing;
    private Point? _previewDragStart;
    private bool _readingText;

    /// <summary>글자 인식과 클립보드 쓰기. 시험에서는 바꿔 끼운다.</summary>
    internal Func<Bitmap, Task<OcrExtractionResult>> RecognizeText = OcrService.RecognizeAsync;
    internal Func<string, bool> CopyText = ClipboardHelper.SetText;

    internal HistoryForm(CaptureHistoryStore store, AppSettings settings, Action showOptions, Action showNotes, Action showAbout,
        Action<Bitmap>? pin = null)
    {
        _store = store;
        _settings = settings;
        _pin = pin;
        _dark = ThemeHelper.IsDark(settings.ThemeMode);
        _selectColor = ThemeHelper.GetPalette(settings.ThemeMode).Selection;
        _textColor = _dark ? Color.FromArgb(230, 237, 243) : Color.FromArgb(32, 36, 40);
        _mutedColor = _dark ? Color.FromArgb(169, 179, 190) : Color.FromArgb(90, 96, 102);

        Text = "또또캡처 보관함";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = _uiFont;
        _boldFont = new Font(_uiFont, FontStyle.Bold);
        ClientSize = new Size(960, 580);
        MinimumSize = new Size(860, 500);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        // 가운데: 큰 미리보기. 마우스를 올리고 휠을 굴리면 위·아래 사진으로 선택이 옮겨 간다.
        _empty.ForeColor = SystemColors.GrayText;
        _caption.ForeColor = SystemColors.GrayText;
        var center = new WheelPanel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        center.Controls.Add(_preview);
        center.Controls.Add(_empty);
        center.Controls.Add(_caption);
        foreach (Control wheelTarget in new Control[] { center, _preview, _caption, _empty })
        {
            wheelTarget.MouseWheel += OnPreviewWheel;
            wheelTarget.MouseEnter += (_, _) => center.Focus();
        }

        // 왼쪽: 최근 캡처 목록 (일반 클릭 단일, Shift+클릭 범위, Ctrl+클릭 토글, Ctrl+A 전체)
        _list.Dock = DockStyle.Left;
        _list.Width = 250;
        _list.DrawMode = DrawMode.OwnerDrawFixed;
        _list.ItemHeight = (int)(94 * DeviceDpi / 96f);
        _list.IntegralHeight = false;
        _list.BorderStyle = BorderStyle.None;
        _list.SelectionMode = SelectionMode.MultiExtended;
        _list.DrawItem += DrawListItem;
        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        _list.DoubleClickItem += EditCurrent;
        _list.DragRequested += StartDragOut;

        // 미리보기를 끌어 내보내기, 더블클릭으로 편집
        _preview.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) _previewDragStart = e.Location; };
        _preview.MouseUp += (_, _) => _previewDragStart = null;
        _preview.MouseMove += (_, e) =>
        {
            if (_previewDragStart is not { } from || e.Button != MouseButtons.Left) return;
            if (Math.Abs(e.X - from.X) < SystemInformation.DragSize.Width && Math.Abs(e.Y - from.Y) < SystemInformation.DragSize.Height) return;
            _previewDragStart = null;
            StartDragOut();
        };
        _preview.DoubleClick += (_, _) => EditCurrent();

        // 오른쪽 클릭 메뉴: 고르지 않은 항목을 누르면 그 항목만 고른 뒤 띄운다.
        var menuCopy = new ToolStripMenuItem("복사", null, (_, _) => CopySelected()) { ShortcutKeyDisplayString = "Ctrl+C" };
        var menuCopyText = new ToolStripMenuItem("텍스트 복사", null, (_, _) => CopySelectedText()) { ShortcutKeyDisplayString = "Ctrl+Shift+C" };
        _itemMenu.Items.Add(menuCopy);
        _itemMenu.Items.Add(menuCopyText);
        _itemMenu.Opening += (_, e) =>
        {
            int selected = _list.SelectedIndices.Count;
            menuCopy.Enabled = selected >= 1;
            menuCopyText.Enabled = selected == 1 && !_readingText;
            e.Cancel = selected == 0;
        };
        _list.ContextMenuStrip = _itemMenu;
        _preview.ContextMenuStrip = _itemMenu;
        _list.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            int index = _list.IndexFromPoint(e.Location);
            if (index >= 0 && !_list.GetSelected(index)) SelectOnly(index);
        };

        // 위: 작업 버튼
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 6), WrapContents = true };
        foreach (var b in new[] { _copyButton, _copyTextButton, _saveButton, _editButton, _pinButton, _deleteButton, _clearButton }) toolbar.Controls.Add(b);
        _toolTip.SetToolTip(_copyTextButton, "고른 캡처 1장의 글자 복사 (Ctrl+Shift+C)");
        toolbar.Controls.Add(_count);
        _copyButton.Click += (_, _) => CopySelected();
        _copyTextButton.Click += (_, _) => CopySelectedText();
        _saveButton.Click += (_, _) => SaveSelected();
        _editButton.Click += (_, _) => EditCurrent();
        _pinButton.Click += (_, _) => PinSelected();
        _deleteButton.Click += (_, _) => DeleteSelected();
        _clearButton.Click += (_, _) => ClearAll();

        // 아래: 또또 PC 프로그램 공통 바 (버전 · 후원 · 옵션 · 바뀐 점 · 정보)
        _bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(12, 4, 12, 4), BackColor = SystemColors.ControlLight };
        var version = new Label { Text = $"버전 {UpdateChecker.CurrentVersion}", AutoSize = true, Location = new Point(14, 12), ForeColor = SystemColors.GrayText };
        var links = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(0, 2, 0, 0) };
        links.Controls.Add(MakeLink("♥ 후원", () => UpdateChecker.OpenUrl(SponsorUrl)));
        links.Controls.Add(MakeLink("옵션", showOptions));
        links.Controls.Add(MakeLink("바뀐 점", showNotes));
        links.Controls.Add(MakeLink("정보", showAbout));
        _bottomBar.Controls.Add(version);
        _bottomBar.Controls.Add(links);

        Controls.Add(center);
        Controls.Add(_list);
        Controls.Add(toolbar);
        Controls.Add(_bottomBar);

        // 복사 알림: 창 아래쪽 가운데에 잠깐 뜨는 알약 모양 안내
        Controls.Add(_toast);
        _toast.BringToFront();
        Resize += (_, _) => _toast.Reposition();

        ThemeHelper.Apply(this, settings.ThemeMode);
        ThemeHelper.SetPrimary(_copyButton, true);
        _list.BackColor = _dark ? Color.FromArgb(24, 27, 32) : Color.White;
        _list.ForeColor = _textColor;
        _preview.BackColor = _dark ? Color.FromArgb(24, 27, 32) : Color.FromArgb(240, 242, 244);
        _bottomBar.BackColor = _dark ? Color.FromArgb(39, 43, 49) : Color.FromArgb(246, 248, 247);
        _empty.ForeColor = _mutedColor;
        _caption.ForeColor = _mutedColor;
        version.ForeColor = _mutedColor;
        // 테마 적용이 글자색을 덮어쓰므로 링크 버튼은 적용 뒤에 강조색을 준다.
        foreach (var link in _linkButtons) link.ForeColor = _dark ? Color.FromArgb(118, 210, 155) : Color.FromArgb(38, 111, 68);

        KeyDown += OnFormKeyDown;
        _store.Changed += OnStoreChanged;
        FormClosed += (_, _) =>
        {
            _store.Changed -= OnStoreChanged;
            _preview.Image = null;
            _currentImage?.Dispose();
            _currentImage = null;
            _store.ReleaseThumbnails();
        };
        Shown += (_, _) => _list.Focus();

        RefreshList();
    }

    private Button MakeLink(string text, Action click)
    {
        var button = new Button { Text = text, AutoSize = true, Height = 34, MinimumSize = new Size(64, 34), FlatStyle = FlatStyle.Flat, Margin = new Padding(3, 0, 3, 0), Padding = new Padding(6, 2, 6, 2) };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => click();
        _linkButtons.Add(button);
        return button;
    }

    /// <summary>가장 최근 캡처를 고른다. 토스트나 트레이에서 보관함으로 들어올 때 쓴다.</summary>
    public void SelectLatest()
    {
        if (_list.Items.Count > 0) SelectOnly(0);
        _list.Focus();
    }

    /// <summary>목록을 보관함 내용에 맞게 다시 채운다. 보관 개수 설정이 바뀐 뒤에도 부른다.</summary>
    public void RefreshList()
    {
        var keepIds = SelectedItems().Select(i => i.Id).ToHashSet();
        _refreshing = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var item in _store.Items) _list.Items.Add(item);
        for (int i = 0; i < _list.Items.Count; i++)
            if (_list.Items[i] is CaptureHistoryItem it && keepIds.Contains(it.Id)) _list.SetSelected(i, true);
        if (_list.SelectedIndices.Count == 0 && _list.Items.Count > 0) _list.SetSelected(0, true);
        _list.EndUpdate();
        _refreshing = false;
        _shownId = -1; // 목록이 바뀌었으니 미리보기를 다시 읽는다.
        ShowSelected();
    }

    private void OnStoreChanged()
    {
        if (IsDisposed) return;
        // 새 캡처가 들어오면 그 캡처를 바로 보여 준다.
        var newest = _store.Items.FirstOrDefault();
        var before = (_list.Items.Count > 0 ? _list.Items[0] as CaptureHistoryItem : null)?.Id;
        RefreshList();
        if (newest != null && newest.Id != before && _list.Items.Count > 0) SelectOnly(0);
    }

    /// <summary>미리보기에 보이는 항목(가장 최근에 누른·포커스된 선택 항목).</summary>
    private CaptureHistoryItem? Current => _list.SelectedItem as CaptureHistoryItem;

    /// <summary>선택된 항목 전체(목록 위쪽부터).</summary>
    private List<CaptureHistoryItem> SelectedItems()
        => _list.SelectedItems.OfType<CaptureHistoryItem>().ToList();

    private void SelectOnly(int index)
    {
        if (index < 0 || index >= _list.Items.Count) return;
        _list.BeginUpdate();
        _list.ClearSelected();
        _list.SetSelected(index, true);
        _list.EndUpdate();
        ShowSelected();
    }

    private void SelectAll()
    {
        if (_list.Items.Count == 0) return;
        _list.BeginUpdate();
        for (int i = 0; i < _list.Items.Count; i++) _list.SetSelected(i, true);
        _list.EndUpdate();
        ShowSelected();
    }

    private void OnPreviewWheel(object? sender, MouseEventArgs e)
    {
        if (_list.Items.Count == 0) return;
        int current = _list.SelectedIndex;
        int target = BatchFiles.WheelTarget(current, _list.Items.Count, e.Delta);
        if (target >= 0 && !(target == current && _list.SelectedIndices.Count == 1)) SelectOnly(target);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
    }

    private void UpdateLabels()
    {
        int selected = _list.SelectedIndices.Count;
        _count.Text = selected >= 2 ? $"{selected}장 선택됨  ·  {_store.Count} / {_store.MaxCount}장" : $"{_store.Count} / {_store.MaxCount}장";
        Text = selected >= 2
            ? $"또또캡처 보관함 ({_store.Count}/{_store.MaxCount}) · {selected}장 선택됨"
            : $"또또캡처 보관함 ({_store.Count}/{_store.MaxCount})";
        bool has = selected >= 1;
        foreach (var b in new[] { _copyButton, _saveButton, _deleteButton }) b.Enabled = has;
        _editButton.Enabled = selected == 1; // 여러 장은 한꺼번에 편집할 수 없다.
        _pinButton.Enabled = has && _pin != null;
        _clearButton.Enabled = _store.Count > 0;
        _copyTextButton.Enabled = selected == 1 && !_readingText; // 글자 복사는 한 장씩.
        _copyTextButton.Text = _readingText ? "읽는 중…" : "텍스트 복사";
        _empty.Visible = _store.Count == 0;
        _preview.Visible = _store.Count > 0;
        _caption.Visible = _store.Count > 0;
    }

    private void ShowSelected()
    {
        if (_refreshing) return;
        var item = Current;
        int id = item?.Id ?? -1;
        if (id != _shownId)
        {
            var old = _currentImage;
            _currentImage = null;
            _preview.Image = null;
            old?.Dispose();
            _shownId = id;
            if (item != null)
            {
                try
                {
                    _currentImage = item.LoadImage();
                    _preview.Image = _currentImage;
                }
                catch (Exception ex) { Log.Write("보관함 미리보기 실패: " + ex.Message); }
                _caption.Text = item.Caption + (item.SavedPath != null ? "  ·  저장됨: " + Path.GetFileName(item.SavedPath) : "");
            }
            else
            {
                _caption.Text = "";
            }
        }
        UpdateLabels();
        _list.Invalidate();
    }

    private void DrawListItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _list.Items.Count || _list.Items[e.Index] is not CaptureHistoryItem item) return;
        var g = e.Graphics;
        bool selected = _list.GetSelected(e.Index);
        using (var bg = new SolidBrush(selected ? _selectColor : _list.BackColor)) g.FillRectangle(bg, e.Bounds);
        if (selected)
        {
            using var edge = new Pen(Color.FromArgb(14, 165, 233), 2);
            g.DrawRectangle(edge, e.Bounds.X + 1, e.Bounds.Y + 1, e.Bounds.Width - 3, e.Bounds.Height - 3);
        }
        float s = DeviceDpi / 96f;
        int pad = (int)(8 * s);
        var thumbBox = new Rectangle(e.Bounds.X + pad, e.Bounds.Y + pad, (int)(104 * s), e.Bounds.Height - pad * 2);
        var thumbnail = item.Thumbnail;
        double scale = Math.Min((double)thumbBox.Width / thumbnail.Width, (double)thumbBox.Height / thumbnail.Height);
        int w = Math.Max(1, (int)(thumbnail.Width * scale)), h = Math.Max(1, (int)(thumbnail.Height * scale));
        var dest = new Rectangle(thumbBox.X + (thumbBox.Width - w) / 2, thumbBox.Y + (thumbBox.Height - h) / 2, w, h);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(thumbnail, dest);
        using (var pen = new Pen(_dark ? Color.FromArgb(70, 78, 88) : Color.FromArgb(205, 210, 215))) g.DrawRectangle(pen, dest.X, dest.Y, dest.Width - 1, dest.Height - 1);

        int tx = thumbBox.Right + pad;
        var textBounds = new Rectangle(tx, e.Bounds.Y + pad, e.Bounds.Right - tx - pad, e.Bounds.Height - pad * 2);
        var bold = _boldFont;
        var top = new Rectangle(textBounds.X, textBounds.Y, textBounds.Width, textBounds.Height / 3);
        var mid = new Rectangle(textBounds.X, top.Bottom, textBounds.Width, textBounds.Height / 3);
        var low = new Rectangle(textBounds.X, mid.Bottom, textBounds.Width, textBounds.Height / 3);
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, $"{item.Time:HH:mm:ss}", bold, top, _textColor, flags);
        TextRenderer.DrawText(g, $"{item.KindName} · {item.Width}×{item.Height}", Font, mid, _mutedColor, flags);
        TextRenderer.DrawText(g, item.SavedPath != null ? $"{item.SizeText} · 저장됨" : item.SizeText, Font, low, _mutedColor, flags);
    }

    // ── 동작 ──
    private void OnFormKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.Shift && e.KeyCode == Keys.C) { CopySelectedText(); Handled(e); }
        else if (e.Control && e.KeyCode == Keys.C) { CopySelected(); Handled(e); }
        else if (e.Control && e.KeyCode == Keys.S) { SaveSelected(); Handled(e); }
        else if (e.Control && e.KeyCode == Keys.A) { SelectAll(); Handled(e); }
        else if (e.KeyCode == Keys.Delete) { DeleteSelected(); Handled(e); }
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.Return && ActiveControl is not Button)
        {
            EditCurrent();
            Handled(e);
        }
        else if (e.Modifiers == Keys.None && e.KeyCode == Keys.P) { PinSelected(); Handled(e); }
        else if ((e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) && !ReferenceEquals(ActiveControl, _list))
        {
            int target = BatchFiles.WheelTarget(_list.SelectedIndex, _list.Items.Count, e.KeyCode == Keys.Down ? -1 : 1);
            if (target >= 0) SelectOnly(target);
            Handled(e);
        }
    }

    private static void Handled(KeyEventArgs e)
    {
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private void CopySelected()
    {
        var items = SelectedItems();
        if (items.Count == 0) return;
        try
        {
            if (items.Count == 1)
            {
                using var image = items[0].LoadImage();
                bool ok = ClipboardHelper.SetImage(image);
                ShowToast(ok ? "클립보드에 복사했습니다" : "복사하지 못했습니다", ok);
                return;
            }
            // 여러 장은 파일 목록으로 복사해 카카오톡·탐색기·슬랙에 한 번에 붙여넣게 한다.
            var paths = BatchFiles.WriteForClipboard(items, BatchFiles.ClipboardBatchDirectory, _settings.MakeFileName);
            bool copied = ClipboardHelper.SetImageFiles(paths);
            ShowToast(copied ? $"{items.Count}장을 클립보드에 복사했습니다" : "복사하지 못했습니다", copied);
        }
        catch (Exception ex)
        {
            Log.Write("보관함 복사 실패: " + ex.Message);
            ShowToast("복사하지 못했습니다", false);
        }
    }

    /// <summary>고른 캡처 1장의 글자를 읽어 클립보드에 복사한다. 읽는 동안 단추를 잠근다.</summary>
    private async void CopySelectedText()
    {
        if (_readingText || _list.SelectedIndices.Count != 1 || Current is not { } item) return;
        _readingText = true;
        UpdateLabels();
        try
        {
            ShowToast("글자를 읽는 중…", null);
            Task<OcrExtractionResult> reading;
            using (var image = item.LoadImage()) reading = RecognizeText(image); // 픽셀은 바로 복사해 간다.
            var result = await reading;
            if (IsDisposed) return; // 그사이 닫았으면 클립보드를 건드리지 않는다.
            var (message, success) = OcrService.CopyNotice(result);
            if (success && !CopyText(result.FullText)) (message, success) = ("복사하지 못했습니다.", false);
            ShowToast(message, success);
        }
        catch (Exception ex)
        {
            Log.Write("보관함 글자 복사 실패: " + ex.Message);
            if (!IsDisposed) ShowToast(OcrService.FailedMessage, false);
        }
        finally
        {
            _readingText = false;
            if (!IsDisposed) UpdateLabels();
        }
    }

    private void SaveSelected()
    {
        var items = SelectedItems();
        if (items.Count == 0) return;
        if (items.Count == 1) { SaveOne(items[0]); return; }
        using var dialog = new FolderBrowserDialog { Description = $"{items.Count}장을 저장할 폴더를 고르세요", UseDescriptionForTitle = true };
        try { if (Directory.Exists(_settings.SaveFolder)) dialog.SelectedPath = _settings.SaveFolder; } catch { }
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var saved = BatchFiles.SaveAll(items, dialog.SelectedPath, _settings.MakeFileName);
            ShowToast($"{saved.Count}장을 폴더에 저장했습니다", true);
        }
        catch (Exception ex)
        {
            Log.Write("보관함 일괄 저장 실패: " + ex.Message);
            MessageBox.Show(this, "저장하지 못했습니다.\n" + ex.Message, "또또캡처", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveOne(CaptureHistoryItem item)
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "PNG 이미지|*.png",
            DefaultExt = "png",
            FileName = _settings.MakeFileName(item.Time) + ".png",
            OverwritePrompt = true,
        };
        try { if (Directory.Exists(_settings.SaveFolder)) dialog.InitialDirectory = _settings.SaveFolder; } catch { }
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            item.SaveTo(dialog.FileName);
            ShowToast("파일로 저장했습니다", true);
        }
        catch (Exception ex)
        {
            Log.Write("보관함 저장 실패: " + ex.Message);
            MessageBox.Show(this, "저장하지 못했습니다.\n" + ex.Message, "또또캡처", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void EditCurrent()
    {
        if (_list.SelectedIndices.Count != 1) return;
        var item = Current;
        if (item == null) return;
        try
        {
            using var image = item.LoadImage();
            using var editor = new AnnotationForm(image, _settings.ThemeMode, AppSettings.NormalizeStrokeWidth(_settings.AnnotationStrokeWidth))
            {
                StrokeWidthChanged = width =>
                {
                    _settings.AnnotationStrokeWidth = AppSettings.NormalizeStrokeWidth(width);
                    try { _settings.Save(); } catch (Exception ex) { Log.Write("굵기 설정 저장 실패: " + ex.Message); }
                },
                // 원본은 그대로 두고 편집본을 보관함 맨 앞에 새 항목으로 넣는다(목록은 Changed 가 갱신한다).
                SavedToHistory = (edited, png) =>
                {
                    _store.AddEdited(edited, item, png);
                    ShowToast("편집한 이미지를 보관함에 저장했습니다", true);
                },
                PinRequested = _pin,
            };
            editor.ShowDialog(this);
        }
        catch (Exception ex)
        {
            Log.Write("보관함 편집 실패: " + ex.Message);
            MessageBox.Show(this, "편집 창을 열지 못했습니다.\n" + ex.Message, "또또캡처", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>고른 캡처를 화면에 고정한다. 여러 장이면 각각 따로 띄우되 한꺼번에 5장까지만 연다.</summary>
    private void PinSelected()
    {
        if (_pin == null) return;
        var items = SelectedItems().Take(5).ToList();
        if (items.Count == 0) return;
        try
        {
            foreach (var item in items)
            {
                using var image = item.LoadImage();
                _pin(image);
            }
            ShowToast(items.Count == 1 ? "화면에 고정했습니다" : $"{items.Count}장을 화면에 고정했습니다", true);
        }
        catch (Exception ex)
        {
            Log.Write("보관함 고정 실패: " + ex.Message);
            ShowToast("고정하지 못했습니다", false);
        }
    }

    /// <summary>고른 캡처를 탐색기·메신저·슬랙으로 끌어 놓을 수 있게 파일로 내보낸다.</summary>
    private void StartDragOut()
    {
        var items = SelectedItems();
        if (items.Count == 0 && Current != null) items = [Current];
        if (items.Count == 0) return;
        try
        {
            var dir = Path.Combine(AppSettings.SettingsDir, "drag-export");
            var paths = BatchFiles.WriteForClipboard(items, dir, _settings.MakeFileName);
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, paths.ToArray());
            DoDragDrop(data, DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            Log.Write("보관함 끌어 내보내기 실패: " + ex.Message);
            ShowToast("끌어 내보내지 못했습니다", false);
        }
    }

    /// <summary>
    /// 여러 장을 고른 채로 끌 수 있는 목록. 이미 고른 항목을 누르면 선택을 바꾸지 않고 기다렸다가,
    /// 끌면 내보내기를 시작하고 그냥 떼면 일반 클릭으로 처리한다. 더블클릭은 편집 신호로 알린다.
    /// </summary>
    private sealed class DragList : ListBox
    {
        private const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDBLCLK = 0x0203;
        private bool _pending;
        private Message _pendingDown;
        private Point _pendingPoint;

        internal event Action? DragRequested;
        internal event Action? DoubleClickItem;

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_LBUTTONDOWN:
                    {
                        var p = PointFromLParam(m.LParam);
                        int index = IndexFromPoint(p);
                        bool plain = (ModifierKeys & (Keys.Control | Keys.Shift)) == Keys.None;
                        if (plain && index >= 0 && GetSelected(index) && SelectedIndices.Count > 1)
                        {
                            _pending = true;
                            _pendingDown = Message.Create(m.HWnd, m.Msg, m.WParam, m.LParam);
                            _pendingPoint = p;
                            Capture = true;
                            Focus();
                            return;
                        }
                        break;
                    }
                case WM_MOUSEMOVE when _pending:
                    {
                        var p = PointFromLParam(m.LParam);
                        if (Math.Abs(p.X - _pendingPoint.X) >= SystemInformation.DragSize.Width || Math.Abs(p.Y - _pendingPoint.Y) >= SystemInformation.DragSize.Height)
                        {
                            _pending = false;
                            Capture = false;
                            DragRequested?.Invoke();
                        }
                        return;
                    }
                case WM_LBUTTONUP when _pending:
                    {
                        _pending = false;
                        Capture = false;
                        var down = _pendingDown;
                        base.WndProc(ref down); // 끌지 않았으면 원래 클릭(단일 선택)으로 처리한다.
                        break;
                    }
                case WM_LBUTTONDBLCLK:
                    DoubleClickItem?.Invoke();
                    break;
                case WM_MOUSEMOVE when (Control.MouseButtons & MouseButtons.Left) != 0 && SelectedIndices.Count == 1:
                    {
                        // 한 장만 골라 둔 상태에서 목록 밖으로 끌어내면 내보낸다(목록 안에서 끄는 것은 범위 선택이다).
                        var p = PointFromLParam(m.LParam);
                        if (_singleDown is { } from && IndexFromPoint(from) >= 0 && !ClientRectangle.Contains(p))
                        {
                            Capture = false;
                            _singleDown = null;
                            DragRequested?.Invoke();
                            return;
                        }
                        break;
                    }
            }
            base.WndProc(ref m);
        }

        private Point? _singleDown;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _singleDown = e.Button == MouseButtons.Left ? e.Location : null;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _singleDown = null;
        }

        private static Point PointFromLParam(IntPtr lParam)
        {
            long v = lParam.ToInt64();
            return new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF));
        }
    }

    /// <summary>다른 곳(편집 창 등)에서 보관함 알림을 띄울 때 쓴다.</summary>
    public void ShowMessage(string text) => ShowToast(text, true);

    private void DeleteSelected()
    {
        var items = SelectedItems();
        if (items.Count == 0) return;
        int first = _list.SelectedIndices[0];
        _store.RemoveRange(items); // Changed 가 목록을 다시 채운다.
        int next = BatchFiles.SelectionAfterRemoval(first, _list.Items.Count);
        if (next >= 0) SelectOnly(next);
    }

    private void ClearAll()
    {
        if (_store.Count == 0) return;
        var answer = MessageBox.Show(this, $"보관된 캡처 {_store.Count}장을 모두 지울까요?\n저장된 파일은 지워지지 않습니다.", "보관함 비우기", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer == DialogResult.Yes) _store.Clear();
    }

    // ── 알림 ──
    private void ShowToast(string text, bool? success) => _toast.Display(text, success, _dark, _bottomBar.Height);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        // 컨트롤이 정리된 뒤에 글꼴을 놓는다.
        _boldFont.Dispose();
        _itemMenu.Dispose();
        _toolTip.Dispose();
        _uiFont.Dispose();
    }

    /// <summary>마우스를 올리면 포커스를 받아 휠 신호를 받는 가운데 패널.</summary>
    private sealed class WheelPanel : Panel
    {
        public WheelPanel() => SetStyle(ControlStyles.Selectable, true);
    }
}
