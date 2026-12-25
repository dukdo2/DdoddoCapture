using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DdoddoCapture;

internal static class ThemeHelper
{
    internal readonly record struct Palette(Color Background, Color Surface, Color Foreground, Color Muted,
        Color Input, Color Accent, Color Border,
        Color Button, Color ButtonBorder, Color ButtonHover, Color ButtonDown,
        Color Primary, Color PrimaryHover, Color PrimaryDown,
        Color DisabledBack, Color DisabledText, Color DisabledBorder,
        Color Card, Color CardBorder, Color Selection);

    private static readonly Palette Light = new(
        Background: Color.FromArgb(255, 255, 255), Surface: Color.FromArgb(246, 248, 247),
        Foreground: Color.FromArgb(32, 36, 40), Muted: Color.FromArgb(90, 96, 102),
        Input: Color.White, Accent: Color.FromArgb(38, 111, 68), Border: Color.FromArgb(220, 224, 228),
        Button: Color.FromArgb(244, 246, 248), ButtonBorder: Color.FromArgb(204, 210, 216),
        ButtonHover: Color.FromArgb(232, 236, 240), ButtonDown: Color.FromArgb(220, 225, 230),
        Primary: Color.FromArgb(14, 165, 233), PrimaryHover: Color.FromArgb(56, 189, 248), PrimaryDown: Color.FromArgb(2, 132, 199),
        DisabledBack: Color.FromArgb(234, 236, 239), DisabledText: Color.FromArgb(160, 167, 176), DisabledBorder: Color.FromArgb(222, 226, 230),
        Card: Color.FromArgb(246, 248, 250), CardBorder: Color.FromArgb(218, 223, 229), Selection: Color.FromArgb(200, 232, 246));

    private static readonly Palette Dark = new(
        Background: Color.FromArgb(30, 33, 38), Surface: Color.FromArgb(39, 43, 49),
        Foreground: Color.FromArgb(230, 237, 243), Muted: Color.FromArgb(169, 179, 190),
        Input: Color.FromArgb(36, 40, 48), Accent: Color.FromArgb(118, 210, 155), Border: Color.FromArgb(65, 72, 81),
        Button: Color.FromArgb(0x2B, 0x30, 0x38), ButtonBorder: Color.FromArgb(0x42, 0x4A, 0x56),
        ButtonHover: Color.FromArgb(0x35, 0x3C, 0x47), ButtonDown: Color.FromArgb(0x23, 0x28, 0x30),
        Primary: Color.FromArgb(14, 165, 233), PrimaryHover: Color.FromArgb(56, 189, 248), PrimaryDown: Color.FromArgb(2, 132, 199),
        DisabledBack: Color.FromArgb(0x22, 0x26, 0x2C), DisabledText: Color.FromArgb(0x62, 0x6A, 0x75), DisabledBorder: Color.FromArgb(0x32, 0x38, 0x42),
        Card: Color.FromArgb(0x23, 0x27, 0x2E), CardBorder: Color.FromArgb(0x38, 0x3F, 0x4A), Selection: Color.FromArgb(0, 96, 140));

    // 단추마다 따로 붙는 표시(프라이머리 강조, 마우스 상태). 단추 형식은 그대로 두고 그리기만 바꾼다.
    private sealed class ButtonState
    {
        public bool Primary;
        public bool Hover;
        public bool Down;
        public Palette Palette;
    }

    private static readonly ConditionalWeakTable<Button, ButtonState> ButtonStates = new();

    internal static bool IsDark(string? mode) => AppSettings.NormalizeThemeMode(mode) switch
    {
        "dark" => true,
        "light" => false,
        _ => !IsSystemLight(),
    };

    internal static Palette GetPalette(string? mode) => IsDark(mode) ? Dark : Light;

    internal static void Apply(Form form, string? mode)
    {
        var palette = GetPalette(mode);
        form.BackColor = palette.Background;
        form.ForeColor = palette.Foreground;
        ApplyChildren(form.Controls, palette, palette.Background);
        bool dark = IsDark(mode);
        form.HandleCreated += (_, _) => ApplyDarkTitleBar(form, dark);
        if (form.IsHandleCreated) ApplyDarkTitleBar(form, dark);
    }

    /// <summary>활성 도구·확인 단추처럼 눈에 띄게 그릴 단추로 표시하거나 해제한다.</summary>
    internal static void SetPrimary(Button button, bool primary)
    {
        var state = ButtonStates.GetOrCreateValue(button);
        if (state.Primary == primary) return;
        state.Primary = primary;
        button.Invalidate();
    }

    private static void ApplyChildren(Control.ControlCollection controls, Palette palette, Color parentBack)
    {
        foreach (Control control in controls)
        {
            Color childBack = parentBack;
            control.ForeColor = control is Label label && label.ForeColor == SystemColors.GrayText
                ? palette.Muted : palette.Foreground;

            switch (control)
            {
                case ThemedCard card:
                    card.ApplyPalette(palette);
                    childBack = palette.Card;
                    break;
                case StepperBox stepper:
                    stepper.ApplyPalette(palette);
                    continue; // 안쪽 단추·입력칸은 스스로 꾸민다.
                case TableLayoutPanel or FlowLayoutPanel:
                    control.BackColor = parentBack;
                    break;
                case Panel panel:
                    panel.BackColor = panel.BackColor == Color.White || panel.BackColor == SystemColors.Control
                        ? palette.Background : palette.Surface;
                    childBack = panel.BackColor;
                    break;
                case RichTextBox richText:
                    richText.BackColor = palette.Input;
                    richText.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case TextBoxBase textBox:
                    textBox.BackColor = palette.Input;
                    break;
                case ThemedComboBox combo:
                    combo.ApplyPalette(palette);
                    break;
                case ComboBox comboBox:
                    comboBox.BackColor = palette.Input;
                    break;
                case Button button:
                    StyleButton(button, palette);
                    break;
                case CheckBox checkBox:
                    checkBox.BackColor = parentBack;
                    break;
                case Label:
                    control.BackColor = Color.Transparent;
                    break;
            }

            ApplyChildren(control.Controls, palette, childBack);
        }
    }

    private static void StyleButton(Button button, Palette palette)
    {
        // 글자 단추(테두리 0)는 배경 없이 강조색 글자만 보인다.
        bool link = button.FlatStyle == FlatStyle.Flat && button.FlatAppearance.BorderSize == 0
                    && !(ButtonStates.TryGetValue(button, out var existing) && existing.Primary);
        var state = ButtonStates.GetOrCreateValue(button);
        bool firstTime = state.Palette == default;
        state.Palette = palette;

        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = link ? 0 : 1;
        button.FlatAppearance.BorderColor = palette.ButtonBorder;
        button.BackColor = palette.Button;
        button.ForeColor = link ? palette.Accent : palette.Foreground;
        button.Cursor = Cursors.Hand;
        if (!link && button.Padding == Padding.Empty) button.Padding = new Padding(6, 0, 6, 0);
        if (!link && button.MinimumSize.Height == 0) button.MinimumSize = new Size(0, (int)(28 * button.DeviceDpi / 96f));

        if (!firstTime) { button.Invalidate(); return; }
        button.MouseEnter += (_, _) => { state.Hover = true; button.Invalidate(); };
        button.MouseLeave += (_, _) => { state.Hover = false; state.Down = false; button.Invalidate(); };
        button.MouseDown += (_, _) => { state.Down = true; button.Invalidate(); };
        button.MouseUp += (_, _) => { state.Down = false; button.Invalidate(); };
        button.EnabledChanged += (_, _) => button.Invalidate();
        button.Paint += (_, e) => PaintButton(button, state, e.Graphics, link);
    }

    // 기본 그리기 위에 한 번 더 그려 3D 테두리·시스템 비활성 글자색을 완전히 덮는다.
    private static void PaintButton(Button button, ButtonState state, Graphics g, bool link)
    {
        var p = state.Palette;
        var rect = button.ClientRectangle;
        Color back, border, text;
        if (!button.Enabled)
        {
            back = link ? button.Parent?.BackColor ?? p.Background : p.DisabledBack;
            border = link ? back : p.DisabledBorder;
            text = p.DisabledText;
        }
        else if (state.Primary)
        {
            back = state.Down ? p.PrimaryDown : state.Hover ? p.PrimaryHover : p.Primary;
            border = back;
            text = Color.White;
        }
        else if (link)
        {
            back = state.Hover ? p.ButtonHover : button.Parent?.BackColor ?? p.Background;
            border = back;
            text = button.ForeColor;
        }
        else
        {
            back = state.Down ? p.ButtonDown : state.Hover ? p.ButtonHover : p.Button;
            border = state.Hover ? p.Primary : p.ButtonBorder;
            text = p.Foreground;
        }
        if (button.Focused && button.Enabled && !state.Primary && !link) border = p.Primary;

        // 둥근 모서리 바깥은 부모 배경색으로 먼저 채워 기본 단추 바탕이 비치지 않게 한다.
        g.Clear(button.Parent?.BackColor is { A: 255 } parentBack ? parentBack : p.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = RoundedRect(new RectangleF(0.5f, 0.5f, rect.Width - 1.5f, rect.Height - 1.5f), 5))
        {
            using var fill = new SolidBrush(back);
            g.FillPath(fill, path);
            if (!link || !state.Primary)
            {
                using var pen = new Pen(border, 1);
                if (!(link && border == back)) g.DrawPath(pen, path);
            }
        }
        var textRect = Rectangle.Inflate(rect, -button.Padding.Horizontal / 2, 0);
        TextRenderer.DrawText(g, button.Text, button.Font, textRect, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    internal static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static bool IsSystemLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch { return true; }
    }

    private static void ApplyDarkTitleBar(Form form, bool dark)
    {
        try
        {
            int value = dark ? 1 : 0;
            int result = DwmSetWindowAttribute(form.Handle, 20, ref value, sizeof(int));
            if (result != 0) DwmSetWindowAttribute(form.Handle, 19, ref value, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);
}

/// <summary>은은한 배경과 부드러운 테두리를 가진 설정 묶음 칸. 거친 선의 GroupBox 대신 쓴다.</summary>
internal sealed class ThemedCard : Panel
{
    private Color _border = Color.Gray;
    private readonly Label _title = new() { AutoSize = true, Location = new Point(12, 8), Font = new Font("맑은 고딕", 9f, FontStyle.Bold) };

    public ThemedCard(string title)
    {
        DoubleBuffered = true;
        Padding = new Padding(12, 32, 12, 10);
        _title.Text = title;
        Controls.Add(_title);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
    }

    internal void ApplyPalette(ThemeHelper.Palette p)
    {
        BackColor = p.Card;
        _border = p.CardBorder;
        _title.ForeColor = p.Foreground;
        _title.BackColor = Color.Transparent;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = ThemeHelper.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 6);
        using var pen = new Pen(_border, 1);
        e.Graphics.DrawPath(pen, path);
    }
}

/// <summary>다크 화면에서도 하얗게 튀지 않는 목록 상자. 닫힌 상태와 펼친 목록을 모두 직접 그린다.</summary>
internal sealed class ThemedComboBox : ComboBox
{
    private ThemeHelper.Palette _p = ThemeHelper.GetPalette("light");
    private bool _hover;

    public ThemedComboBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        ItemHeight = 22;
    }

    internal void ApplyPalette(ThemeHelper.Palette p)
    {
        _p = p;
        BackColor = p.Input;
        ForeColor = p.Foreground;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var rect = ClientRectangle;
        g.Clear(_p.Input);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = ThemeHelper.RoundedRect(new RectangleF(0.5f, 0.5f, rect.Width - 1.5f, rect.Height - 1.5f), 4))
        {
            using var pen = new Pen(Focused || _hover ? _p.Primary : _p.ButtonBorder, 1);
            g.DrawPath(pen, path);
        }
        var textRect = new Rectangle(8, 0, rect.Width - 30, rect.Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? _p.Foreground : _p.DisabledText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        int cx = rect.Right - 14, cy = rect.Height / 2;
        using var arrow = new Pen(_p.Muted, 1.6f);
        g.DrawLines(arrow, [new Point(cx - 4, cy - 2), new Point(cx, cy + 2), new Point(cx + 4, cy - 2)]);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var bg = new SolidBrush(selected ? _p.Primary : _p.Input)) e.Graphics.FillRectangle(bg, e.Bounds);
        var text = GetItemText(Items[e.Index]);
        var bounds = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, text, Font, bounds, selected ? Color.White : _p.Foreground,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
}

/// <summary>다크 화면과 어울리는 [-] [값] [+] 숫자 입력. 값은 Min-Max 안으로 맞춘다.</summary>
internal sealed class StepperBox : Panel
{
    private readonly Button _minus = new() { Text = "−", Size = new Size(30, 28), TabStop = false, Margin = new Padding(0) };
    private readonly Button _plus = new() { Text = "+", Size = new Size(30, 28), TabStop = false, Margin = new Padding(0) };
    private readonly TextBox _input = new() { BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Center, MaxLength = 3 };
    private ThemeHelper.Palette _p = ThemeHelper.GetPalette("light");
    private int _value;

    public StepperBox(int min, int max, int value)
    {
        Minimum = min;
        Maximum = max;
        Size = new Size(124, 30);
        Margin = new Padding(3, 3, 3, 3);
        _value = Math.Clamp(value, min, max);
        Controls.Add(_minus);
        Controls.Add(_input);
        Controls.Add(_plus);
        _input.Text = _value.ToString();
        _minus.Click += (_, _) => Value -= 1;
        _plus.Click += (_, _) => Value += 1;
        _input.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
        _input.Leave += (_, _) => CommitText();
        _input.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { CommitText(); e.SuppressKeyPress = true; } };
        LayoutParts();
    }

    public int Minimum { get; }
    public int Maximum { get; }
    public event EventHandler? ValueChanged;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            int clamped = Math.Clamp(value, Minimum, Maximum);
            _input.Text = clamped.ToString();
            if (clamped == _value) return;
            _value = clamped;
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void CommitText() => Value = int.TryParse(_input.Text, out var v) ? v : _value;

    internal void ApplyPalette(ThemeHelper.Palette p)
    {
        _p = p;
        BackColor = p.Input;
        _input.BackColor = p.Input;
        _input.ForeColor = p.Foreground;
        foreach (var b in new[] { _minus, _plus })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = p.Button;
            b.ForeColor = p.Foreground;
            b.FlatAppearance.MouseOverBackColor = p.ButtonHover;
            b.FlatAppearance.MouseDownBackColor = p.ButtonDown;
            b.Cursor = Cursors.Hand;
        }
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs levent) { base.OnLayout(levent); LayoutParts(); }

    private void LayoutParts()
    {
        int h = Height - 2;
        _minus.SetBounds(1, 1, 30, h);
        _plus.SetBounds(Width - 31, 1, 30, h);
        _input.Width = Width - 70;
        _input.Location = new Point(35, (Height - _input.Height) / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(_p.ButtonBorder, 1);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}
