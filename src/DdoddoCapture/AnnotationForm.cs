using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DdoddoCapture;

internal sealed class AnnotationForm : Form
{
    private readonly Bitmap _source;
    private readonly AnnotationModel _model = new();
    private readonly PictureBox _canvas = new() { SizeMode = PictureBoxSizeMode.Normal, TabStop = true };
    private AnnotationTool _tool = AnnotationTool.Arrow;
    private AnnotationColor _color = AnnotationColor.Red;
    private Point _start, _current;
    private bool _dragging;

    internal AnnotationForm(Bitmap image, string themeMode = "system")
    {
        _source = (Bitmap)image.Clone();
        Text = "또또캡처 - 주석 편집";
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(520, 360);
        Size = new Size(Math.Min(1100, _source.Width + 48), Math.Min(850, _source.Height + 110));
        KeyPreview = true;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8), WrapContents = true };
        AddTool(bar, "화살표", AnnotationTool.Arrow);
        AddTool(bar, "사각형", AnnotationTool.Rectangle);
        AddTool(bar, "모자이크", AnnotationTool.Mosaic);
        var colors = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
        colors.Items.AddRange(new object[] { "빨강", "주황", "파랑" }); colors.SelectedIndex = 0;
        colors.SelectedIndexChanged += (_, _) => _color = (AnnotationColor)colors.SelectedIndex;
        bar.Controls.Add(colors);
        AddButton(bar, "실행 취소", () => { _model.Undo(); _canvas.Invalidate(); });
        AddButton(bar, "다시 실행", () => { _model.Redo(); _canvas.Invalidate(); });
        AddButton(bar, "복사", Copy);
        AddButton(bar, "저장", Save);
        _canvas.Dock = DockStyle.Fill;
        _canvas.BackColor = Color.FromArgb(35, 37, 40);
        _canvas.Image = _source;
        _canvas.MouseDown += (_, e) => { if (e.Button != MouseButtons.Left) return; _start = _current = Clamp(e.Location); _dragging = true; _canvas.Invalidate(); };
        _canvas.MouseMove += (_, e) => { if (_dragging) { _current = Clamp(e.Location); _canvas.Invalidate(); } };
        _canvas.MouseUp += (_, e) =>
        {
            if (!_dragging) return; _dragging = false; _current = Clamp(e.Location);
            var bounds = AnnotationModel.Normalize(_start, _current);
            if (_tool == AnnotationTool.Arrow)
            {
                if (_start != _current) _model.Add(new Annotation(_tool, _start, _current, _color));
            }
            else _model.Add(new Annotation(_tool, _start, _current));
            _canvas.Invalidate();
        };
        _canvas.Paint += PaintAnnotations;
        Controls.Add(_canvas); Controls.Add(bar);
        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.Z) { _model.Undo(); _canvas.Invalidate(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.Y) { _model.Redo(); _canvas.Invalidate(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.C) { Copy(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.S) { Save(); e.Handled = true; }
        };
        ThemeHelper.Apply(this, themeMode);
    }

    private Point Clamp(Point p) => new(Math.Clamp(p.X, 0, _source.Width - 1), Math.Clamp(p.Y, 0, _source.Height - 1));
    private void AddTool(Control bar, string text, AnnotationTool tool) => AddButton(bar, text, () => _tool = tool);
    private static void AddButton(Control bar, string text, Action action) { var b = new Button { Text = text, AutoSize = true }; b.Click += (_, _) => action(); bar.Controls.Add(b); }

    private void PaintAnnotations(object? sender, PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var item in _model.Items) Draw(e.Graphics, item);
        if (_dragging) Draw(e.Graphics, new Annotation(_tool, _start, _current, _color));
    }

    private void Draw(Graphics g, Annotation item)
    {
        var color = item.Color switch { AnnotationColor.Orange => Color.Orange, AnnotationColor.Blue => Color.DodgerBlue, _ => Color.Red };
        if (item.Tool == AnnotationTool.Mosaic)
        {
            using var pixelated = (Bitmap)_source.Clone();
            AnnotationModel.Pixelate(pixelated, item.Bounds);
            g.DrawImage(pixelated, item.Bounds, item.Bounds, GraphicsUnit.Pixel);
            using var p = new Pen(Color.White, 1) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(p, item.Bounds);
            return;
        }
        using var pen = new Pen(item.Tool == AnnotationTool.Arrow ? color : Color.DeepSkyBlue, 3) { StartCap = LineCap.Round, EndCap = item.Tool == AnnotationTool.Arrow ? LineCap.ArrowAnchor : LineCap.Round };
        if (item.Tool == AnnotationTool.Rectangle) g.DrawRectangle(pen, item.Bounds);
        else g.DrawLine(pen, item.Start, item.End);
    }

    private Bitmap Render()
    {
        var output = (Bitmap)_source.Clone();
        foreach (var item in _model.Items) if (item.Tool == AnnotationTool.Mosaic) AnnotationModel.Pixelate(output, item.Bounds);
        using var g = Graphics.FromImage(output); g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var item in _model.Items.Where(a => a.Tool != AnnotationTool.Mosaic))
        {
            var color = item.Color switch { AnnotationColor.Orange => Color.Orange, AnnotationColor.Blue => Color.DodgerBlue, _ => Color.Red };
            using var pen = new Pen(item.Tool == AnnotationTool.Arrow ? color : Color.DeepSkyBlue, 3) { StartCap = LineCap.Round, EndCap = item.Tool == AnnotationTool.Arrow ? LineCap.ArrowAnchor : LineCap.Round };
            if (item.Tool == AnnotationTool.Rectangle) g.DrawRectangle(pen, item.Bounds); else g.DrawLine(pen, item.Start, item.End);
        }
        return output;
    }

    private void Copy()
    {
        try
        {
            using var image = Render(); Clipboard.SetImage(image);
            MessageBox.Show(this, "주석이 포함된 이미지를 복사했습니다.", "복사 완료", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "복사 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
    private void Save()
    {
        using var dialog = new SaveFileDialog { Filter = "PNG 이미지|*.png", FileName = "캡처_주석.png", DefaultExt = "png" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { using var image = Render(); image.Save(dialog.FileName, ImageFormat.Png); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "저장 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
    protected override void Dispose(bool disposing) { if (disposing) _source.Dispose(); base.Dispose(disposing); }
}
