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
        "EdgeUiInputTopWndClass", "DummyDwmListenerWindow", // 화면에 보이지 않는 시스템 고스트 창
    };

    public static Rectangle VirtualScreen => SystemInformation.VirtualScreen;

    public static ScreenSnapshot Grab(bool includeCursor)
    {
        var vs = VirtualScreen;
        var windows = EnumerateWindows(); // 화면을 찍기 전에 떠 두면 정지 화면과 어긋날 일이 더 적다.
        var bmp = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(vs.Left, vs.Top, 0, 0, vs.Size, CopyPixelOperation.SourceCopy | CopyPixelOperation.CaptureBlt);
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
        var virtualBounds = VirtualScreen;
        var transient = TransientOwnWindows();
        Native.EnumWindows((hWnd, _) =>
        {
            try
            {
                if (!Native.IsWindowVisible(hWnd) || Native.IsIconic(hWnd) || Native.IsCloaked(hWnd))
                    return true;
                int ex = Native.GetWindowLong(hWnd, Native.GWL_EXSTYLE);
                byte? alpha = null;
                if ((ex & Native.WS_EX_LAYERED) != 0
                    && Native.GetLayeredWindowAttributes(hWnd, out uint colorKey, out byte a, out uint flags)
                    && (flags & Native.LWA_ALPHA) != 0)
                    alpha = a;
                Native.GetWindowThreadProcessId(hWnd, out uint pid);
                bool isTransient = pid == myPid && transient.Contains(hWnd);
                var cls = Native.GetClassName(hWnd);
                var r = Native.GetVisibleBounds(hWnd);
                if (!ShouldIncludeWindow(true, false, false, ex, alpha, cls, r, virtualBounds, isTransient)) return true;
                list.Add(new WindowInfo(hWnd, r, Native.GetWindowText(hWnd), cls));
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>캡처 화면(OverlayForm)과 미리보기 알림(ToastForm) 핸들. 이 둘만 창 목록에서 뺀다.</summary>
    private static HashSet<IntPtr> TransientOwnWindows()
    {
        var set = new HashSet<IntPtr>();
        foreach (Form f in Application.OpenForms)
        {
            if (f is OverlayForm or ToastForm && f.IsHandleCreated) set.Add(f.Handle);
        }
        return set;
    }

    /// <summary>
    /// 창 캡처에서 고를 수 있는 창인지. 도구 창·작업 표시줄·위젯·고정 창도 보이면 모두 포함하고,
    /// 사라진 창·클릭이 통과하는 투명 덮개·완전 투명 창·바탕 화면·시스템 고스트·너무 작은 창·화면 밖 창,
    /// 그리고 캡처 화면/알림 자신만 뺀다.
    /// </summary>
    /// <param name="layeredAlpha">LWA_ALPHA 가 걸린 레이어드 창의 알파값. 해당 없으면 null.</param>
    internal static bool ShouldIncludeWindow(bool visible, bool iconic, bool cloaked, int exStyle, byte? layeredAlpha,
        string className, Rectangle bounds, Rectangle virtualBounds, bool isOwnOverlayOrToast)
    {
        if (!visible || iconic || cloaked || isOwnOverlayOrToast) return false;
        const int clickThroughLayer = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT;
        if ((exStyle & clickThroughLayer) == clickThroughLayer) return false;
        if ((exStyle & Native.WS_EX_LAYERED) != 0 && layeredAlpha == 0) return false;
        if (SkipClasses.Contains(className ?? "")) return false;
        if (bounds.Width < 8 || bounds.Height < 8) return false;
        return bounds.IntersectsWith(virtualBounds);
    }

    internal static void DrawCursor(IntPtr targetDc, Point virtualOrigin)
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
            Native.DrawIconEx(targetDc, ci.ptScreenPos.X - hx - virtualOrigin.X, ci.ptScreenPos.Y - hy - virtualOrigin.Y,
                icon, 0, 0, 0, IntPtr.Zero, Native.DI_NORMAL);
        }
        finally
        {
            Native.DestroyIcon(icon);
        }
    }

    private static void DrawCursor(Bitmap target, Point virtualOrigin)
    {
        using var g = Graphics.FromImage(target);
        var hdc = g.GetHdc();
        try { DrawCursor(hdc, virtualOrigin); }
        finally { g.ReleaseHdc(hdc); }
    }

    /// <summary>작업 표시줄과 겹친 창도 포함해 커서 아래 창들을 Z-order 우선순위로 반환한다.</summary>
    internal static IReadOnlyList<WindowInfo> PickWindowsAt(IReadOnlyList<WindowInfo> windows, Point screenPoint)
    {
        var hits = windows.Where(w => w.Bounds.Contains(screenPoint)).ToList();
        if (hits.Count < 2) return hits;
        int overlayIndex = hits.FindIndex(w => w.ClassName is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
        if (overlayIndex < 0) return hits;
        var bar = hits[overlayIndex];
        var widgets = hits.Where((w, i) => i != overlayIndex && w.Bounds.Width < bar.Bounds.Width * 2 && w.Bounds.Height <= 256)
            .OrderBy(w => (long)w.Bounds.Width * w.Bounds.Height).ToList();
        if (widgets.Count == 0) return hits;
        return widgets.Concat(hits.Where((_, i) => i != overlayIndex && !widgets.Contains(hits[i]))).Append(bar).ToList();
    }
}
