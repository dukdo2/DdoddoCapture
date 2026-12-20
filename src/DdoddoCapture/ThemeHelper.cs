using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DdoddoCapture;

internal static class ThemeHelper
{
    internal readonly record struct Palette(Color Background, Color Surface, Color Foreground, Color Muted,
        Color Input, Color Accent, Color Border);

    private static readonly Palette Light = new(Color.FromArgb(255, 255, 255), Color.FromArgb(246, 248, 247),
        Color.FromArgb(32, 36, 40), Color.FromArgb(90, 96, 102), Color.White, Color.FromArgb(38, 111, 68), Color.FromArgb(220, 224, 228));
    private static readonly Palette Dark = new(Color.FromArgb(30, 33, 38), Color.FromArgb(39, 43, 49),
        Color.FromArgb(230, 237, 243), Color.FromArgb(169, 179, 190), Color.FromArgb(24, 27, 32), Color.FromArgb(118, 210, 155), Color.FromArgb(65, 72, 81));

    internal static bool IsDark(string? mode) => AppSettings.NormalizeThemeMode(mode) switch
    {
        "dark" => true,
        "light" => false,
        _ => !IsSystemLight(),
    };

    internal static void Apply(Form form, string? mode)
    {
        var palette = GetPalette(mode);
        form.BackColor = palette.Background;
        form.ForeColor = palette.Foreground;
        ApplyChildren(form.Controls, palette);
        form.HandleCreated += (_, _) => ApplyDarkTitleBar(form, IsDark(mode));
        if (form.IsHandleCreated) ApplyDarkTitleBar(form, IsDark(mode));
    }

    private static Palette GetPalette(string? mode) => IsDark(mode) ? Dark : Light;

    private static void ApplyChildren(Control.ControlCollection controls, Palette palette)
    {
        foreach (Control control in controls)
        {
            control.ForeColor = control is Label label && label.ForeColor == SystemColors.GrayText
                ? palette.Muted : palette.Foreground;

            switch (control)
            {
                case TableLayoutPanel or FlowLayoutPanel:
                    control.BackColor = palette.Background;
                    break;
                case Panel panel:
                    panel.BackColor = panel.BackColor == Color.White || panel.BackColor == SystemColors.Control
                        ? palette.Background : palette.Surface;
                    break;
                case RichTextBox richText:
                    richText.BackColor = palette.Input;
                    richText.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case TextBoxBase textBox:
                    textBox.BackColor = palette.Input;
                    break;
                case ComboBox comboBox:
                    comboBox.BackColor = palette.Input;
                    break;
                case Button button:
                    button.UseVisualStyleBackColor = false;
                    button.BackColor = palette.Surface;
                    button.ForeColor = palette.Foreground;
                    button.FlatAppearance.BorderColor = palette.Border;
                    break;
                case CheckBox checkBox:
                    checkBox.BackColor = palette.Background;
                    break;
                case Label:
                    control.BackColor = Color.Transparent;
                    break;
            }

            ApplyChildren(control.Controls, palette);
        }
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
