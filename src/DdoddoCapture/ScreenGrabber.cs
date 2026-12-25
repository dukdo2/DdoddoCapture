using System.Diagnostics;
using System.Drawing.Imaging;

namespace DdoddoCapture;

/// <summary>캡처 순간의 화면 한 장. 좌표는 모두 가상 화면(모든 모니터) 물리 픽셀 기준.</summary>
internal sealed class ScreenSnapshot : IDisposable
{
    /// <summary>가상 화면 전체 위치(왼쪽 위가 음수일 수 있음).</summary>
    public Rectangle VirtualBounds { get; init; }

    /// <summary>보이는 그대로의 화면(커서 없음). 캡처 화면에 깔아 보여 준다.</summary>
    public required Bitmap Image { get; init; }

    /// <summary>결과물을 잘라낼 화면. 커서 포함 설정이면 커서가 그려져 있다.</summary>
    public required Bitmap OutputImage { get; init; }

    /// <summary>위에서 아래 순서의 창 목록(가상 화면 좌표).</summary>
    public IReadOnlyList<WindowInfo> Windows { get; init; } = [];

    /// <summary>모니터 경계(가상 화면 좌표).</summary>
    public IReadOnlyList<Rectangle> Monitors { get; init; } = [];

    public DateTime Time { get; init; } = DateTime.Now;

    public void Dispose()
    {
        if (!ReferenceEquals(OutputImage, Image)) OutputImage.Dispose();
        Image.Dispose();
    }
}

internal sealed record WindowInfo(IntPtr Handle, Rectangle Bounds, string Title, string ClassName);

internal static class ScreenGrabber
{
    private static readonly HashSet<string> SkipClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", // 바탕 화면: 창 대신 모니터를 고르게 한다.
    };

    public static Rectangle VirtualScreen => SystemInformation.VirtualScreen;

    public static ScreenSnapshot Grab(bool includeCursor)
    {
        var vs = VirtualScreen;
        var windows = EnumerateWindows(); // 화면을 찍기 전에 떠 두면 정지 화면과 어긋날 일이 더 적다.
        var bmp = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(vs.Left, vs.Top, 0, 0, vs.Size, CopyPixelOperation.SourceCopy);
        }

        Bitmap output = bmp;
        if (includeCursor)
        {
            output = (Bitmap)bmp.Clone();
            DrawCursor(output, vs.Location);
        }

        var monitors = Screen.AllScreens.Select(s => s.Bounds).ToList();
        return new ScreenSnapshot
        {
            VirtualBounds = vs,
            Image = bmp,
            OutputImage = output,
            Windows = windows,
            Monitors = monitors,
        };
    }

    /// <summary>보이는 최상위 창을 위에서 아래 순서로 모은다.</summary>
    public static List<WindowInfo> EnumerateWindows()
    {
        var list = new List<WindowInfo>();
        uint myPid = (uint)Environment.ProcessId;
        Native.EnumWindows((hWnd, _) =>
        {
            try
            {
                if (!Native.IsWindowVisible(hWnd) || Native.IsIconic(hWnd) || Native.IsCloaked(hWnd))
                    return true;
                Native.GetWindowThreadProcessId(hWnd, out uint pid);
                int ex = Native.GetWindowLong(hWnd, Native.GWL_EXSTYLE);
                var title = Native.GetWindowText(hWnd);
                if (pid == myPid && ShouldSkipOwnWindow(ex, title, isOverlayOrToast: false)) return true;
                if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
                if ((ex & Native.WS_EX_TRANSPARENT) != 0) return true; // 클릭이 통과하는 덧씌운 창
                var cls = Native.GetClassName(hWnd);
                if (SkipClasses.Contains(cls)) return true;
                var r = Native.GetVisibleBounds(hWnd);
                if (r.Width < 8 || r.Height < 8) return true;
                list.Add(new WindowInfo(hWnd, r, title, cls));
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    internal static bool ShouldSkipOwnWindow(int exStyle, string title, bool isOverlayOrToast)
        => isOverlayOrToast || (exStyle & Native.WS_EX_TOOLWINDOW) != 0 || string.IsNullOrWhiteSpace(title);

    private static void DrawCursor(Bitmap target, Point virtualOrigin)
    {
        var ci = new Native.CURSORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.CURSORINFO>() };
        if (!Native.GetCursorInfo(ref ci) || (ci.flags & Native.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero)
            return;
        var icon = Native.CopyIcon(ci.hCursor);
        if (icon == IntPtr.Zero) return;
        try
        {
            int hx = 0, hy = 0;
            if (Native.GetIconInfo(icon, out var ii))
            {
                hx = ii.xHotspot;
                hy = ii.yHotspot;
                if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
            }
            using var g = Graphics.FromImage(target);
            var hdc = g.GetHdc();
            try
            {
                Native.DrawIconEx(hdc, ci.ptScreenPos.X - hx - virtualOrigin.X, ci.ptScreenPos.Y - hy - virtualOrigin.Y,
                    icon, 0, 0, 0, IntPtr.Zero, Native.DI_NORMAL);
            }
            finally
            {
                g.ReleaseHdc(hdc);
            }
        }
        finally
        {
            Native.DestroyIcon(icon);
        }
    }
}
