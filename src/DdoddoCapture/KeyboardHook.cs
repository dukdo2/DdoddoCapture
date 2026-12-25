using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DdoddoCapture;

/// <summary>
/// 저수준 키보드 훅. 설정된 호출 키(기본 PrtSc)만 가로채고 나머지 키는 그대로 보낸다.
/// 캡처 화면이 떠 있는 동안에는 <see cref="OverlayKeyFilter"/> 가 받는 키(설정한 캡처 단축키, 방향키)도 가로챈다.
/// 훅 콜백에서는 무거운 일을 하지 않고 UI 스레드로 넘긴다(윈도우는 오래 걸리는 훅을 끊는다).
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private readonly Native.LowLevelKeyboardProc _proc;
    private readonly Control _invoker;
    private IntPtr _hook;
    private bool _triggerDown;

    /// <summary>호출 키를 눌렀을 때. 인자는 그때 눌려 있던 보조 키.</summary>
    public event Action<Keys>? TriggerPressed;

    /// <summary>캡처 화면이 떠 있을 때만 설정. true 를 돌려주면 그 키는 다른 프로그램에 가지 않는다.</summary>
    public Func<Keys, bool>? OverlayKeyFilter { get; set; }

    /// <summary>호출 키와 캡처 화면 단축키 설정. 옵션을 바꾸면 새 값을 넣는다.</summary>
    public HotkeyConfig Hotkeys { get; set; } = new();

    /// <summary>옵션 창에서 키를 입력받는 동안 true 로 두면 모든 키를 그대로 통과시킨다.</summary>
    public volatile bool SuspendCapture;

    public KeyboardHook(Control invoker)
    {
        _invoker = invoker;
        _proc = HookProc; // 대리자가 GC 되지 않게 붙잡아 둔다.
    }

    public bool Install()
    {
        if (_hook != IntPtr.Zero) return true;
        _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            Debug.WriteLine($"SetWindowsHookEx 실패: {Marshal.GetLastWin32Error()}");
            return false;
        }
        return true;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !SuspendCapture)
        {
            var msg = (int)wParam;
            var data = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            var key = (Keys)(int)data.vkCode;
            bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
            bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
            var config = Hotkeys;
            var trigger = config.Trigger;

            if ((trigger & Keys.KeyCode) == key)
            {
                bool plainPrtSc = trigger == Keys.PrintScreen;
                if (down)
                {
                    var mods = HeldModifiers();
                    if (HotkeyConfig.MatchesTrigger(trigger, key, mods))
                    {
                        if (!_triggerDown)
                        {
                            _triggerDown = true;
                            // Alt/Win 만 눌렀다 뗀 것으로 보이면 앱 메뉴나 시작 메뉴가 열린다. 빈 키를 하나 끼워 막는다.
                            if (mods.HasFlag(Keys.Alt) || Native.IsKeyDown(Native.VK_LWIN) || Native.IsKeyDown(Native.VK_RWIN))
                            {
                                Native.keybd_event(0xE8, 0, 0, UIntPtr.Zero);
                                Native.keybd_event(0xE8, 0, 2, UIntPtr.Zero);
                            }
                            var handler = TriggerPressed;
                            if (handler != null && _invoker.IsHandleCreated)
                                _invoker.BeginInvoke(() => handler(mods));
                        }
                        return 1; // 삼킨다.
                    }
                    if (plainPrtSc) return 1;
                }
                else if (up)
                {
                    if (_triggerDown || plainPrtSc)
                    {
                        _triggerDown = false;
                        return 1;
                    }
                }
            }

            var filter = OverlayKeyFilter;
            if (filter != null && (down || up) && IsOverlayKey(config, key))
            {
                if (down && _invoker.IsHandleCreated)
                    _invoker.BeginInvoke(() => filter(key));
                return 1;
            }
        }
        return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static Keys HeldModifiers()
    {
        var mods = Keys.None;
        if (Native.IsKeyDown(Native.VK_CONTROL)) mods |= Keys.Control;
        if (Native.IsKeyDown(Native.VK_SHIFT)) mods |= Keys.Shift;
        if (Native.IsKeyDown(Native.VK_MENU)) mods |= Keys.Alt;
        return mods;
    }

    private static bool IsOverlayKey(HotkeyConfig config, Keys key) =>
        config.IsOverlayKey(key) || key is Keys.Left or Keys.Right or Keys.Up or Keys.Down;

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
