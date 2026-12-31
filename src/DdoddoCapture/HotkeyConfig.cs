namespace DdoddoCapture;

public enum HotkeySlot { Trigger, Free, Window, Full, Monitor, ToggleShape, Cancel, History, Recording }

internal enum OverlayAction { None, Free, Window, Full, Monitor, ToggleShape, Cancel, History, Recording }

/// <summary>
/// 호출 키와 캡처 화면에서 쓰는 단축키. 호출 키만 Ctrl/Alt/Shift 와 함께 쓸 수 있다.
/// 값은 <see cref="Keys"/> 조합(키 코드 + 보조 키)이며 설정 파일에는 숫자로 저장된다.
/// </summary>
internal sealed class HotkeyConfig
{
    public Keys Trigger { get; set; } = Keys.PrintScreen;
    public Keys Free { get; set; } = Keys.D1;
    public Keys Window { get; set; } = Keys.D2;
    public Keys Full { get; set; } = Keys.D3;
    public Keys Monitor { get; set; } = Keys.D4;
    public Keys ToggleShape { get; set; } = Keys.Tab;
    public Keys Cancel { get; set; } = Keys.Escape;
    public Keys History { get; set; } = Keys.D5;
    public Keys Recording { get; set; } = Keys.D6;

    public static readonly HotkeySlot[] AllSlots =
        [HotkeySlot.Trigger, HotkeySlot.Free, HotkeySlot.Window, HotkeySlot.Full, HotkeySlot.Monitor, HotkeySlot.ToggleShape, HotkeySlot.Cancel, HotkeySlot.History, HotkeySlot.Recording];

    public static readonly HotkeySlot[] OverlaySlots =
        [HotkeySlot.Free, HotkeySlot.Window, HotkeySlot.Full, HotkeySlot.Monitor, HotkeySlot.ToggleShape, HotkeySlot.Cancel, HotkeySlot.History, HotkeySlot.Recording];

    public static HotkeyConfig CreateDefault() => new();

    public HotkeyConfig Clone() => (HotkeyConfig)MemberwiseClone();

    public Keys Get(HotkeySlot slot) => slot switch
    {
        HotkeySlot.Trigger => Trigger,
        HotkeySlot.Free => Free,
        HotkeySlot.Window => Window,
        HotkeySlot.Full => Full,
        HotkeySlot.Monitor => Monitor,
        HotkeySlot.ToggleShape => ToggleShape,
        HotkeySlot.Cancel => Cancel,
        HotkeySlot.Recording => Recording,
        _ => History,
    };

    public void Set(HotkeySlot slot, Keys keys)
    {
        switch (slot)
        {
            case HotkeySlot.Trigger: Trigger = keys; break;
            case HotkeySlot.Free: Free = keys; break;
            case HotkeySlot.Window: Window = keys; break;
            case HotkeySlot.Full: Full = keys; break;
            case HotkeySlot.Monitor: Monitor = keys; break;
            case HotkeySlot.ToggleShape: ToggleShape = keys; break;
            case HotkeySlot.Cancel: Cancel = keys; break;
            case HotkeySlot.Recording: Recording = keys; break;
            default: History = keys; break;
        }
    }

    public static Keys DefaultFor(HotkeySlot slot) => new HotkeyConfig().Get(slot);

    public void ResetToDefault()
    {
        foreach (var slot in AllSlots) Set(slot, DefaultFor(slot));
    }

    public static string SlotName(HotkeySlot slot) => slot switch
    {
        HotkeySlot.Trigger => "호출 키",
        HotkeySlot.Free => "자유 영역",
        HotkeySlot.Window => "창 선택",
        HotkeySlot.Full => "전체 화면",
        HotkeySlot.Monitor => "현재 모니터",
        HotkeySlot.ToggleShape => "모양 전환",
        HotkeySlot.Cancel => "취소",
        HotkeySlot.Recording => "화면 녹화",
        _ => "보관함",
    };

    // ── 표시 ──
    public static string Format(Keys keys)
    {
        var code = keys & Keys.KeyCode;
        if (code == Keys.None) return "없음";
        var parts = new List<string>(4);
        if (keys.HasFlag(Keys.Control)) parts.Add("Ctrl");
        if (keys.HasFlag(Keys.Alt)) parts.Add("Alt");
        if (keys.HasFlag(Keys.Shift)) parts.Add("Shift");
        parts.Add(KeyName(code));
        return string.Join("+", parts);
    }

    private static string KeyName(Keys code)
    {
        if (code >= Keys.D0 && code <= Keys.D9) return ((char)('0' + (code - Keys.D0))).ToString();
        if (code >= Keys.NumPad0 && code <= Keys.NumPad9) return "Num" + (char)('0' + (code - Keys.NumPad0));
        return code switch
        {
            Keys.PrintScreen => "PrtSc",
            Keys.Escape => "Esc",
            Keys.Return => "Enter",
            Keys.Back => "Backspace",
            Keys.Next => "PgDn",
            Keys.Prior => "PgUp",
            Keys.Delete => "Del",
            Keys.Insert => "Ins",
            Keys.Scroll => "ScrLk",
            Keys.Oemtilde => "`",
            Keys.OemMinus => "-",
            Keys.Oemplus => "=",
            Keys.OemOpenBrackets => "[",
            Keys.Oem6 => "]",
            Keys.Oem5 => "\\",
            Keys.Oem1 => ";",
            Keys.Oem7 => "'",
            Keys.Oemcomma => ",",
            Keys.OemPeriod => ".",
            Keys.OemQuestion => "/",
            _ => code.ToString(),
        };
    }

    // ── 검증 ──
    public static bool IsModifierKey(Keys code) => code is
        Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LControlKey or Keys.RControlKey or
        Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin;

    /// <summary>보조 키 없이 눌러도 다른 입력과 겹치지 않아 호출 키로 쓸 수 있는 키.</summary>
    public static bool IsPlainTriggerKey(Keys code) =>
        code == Keys.PrintScreen || code == Keys.Pause || code == Keys.Scroll || (code >= Keys.F1 && code <= Keys.F24);

    private static bool IsReservedOverlayKey(Keys code) => code is Keys.Left or Keys.Right or Keys.Up or Keys.Down;

    /// <summary>쓸 수 없는 조합이면 이유를, 괜찮으면 null 을 돌려준다.</summary>
    public static string? Validate(HotkeySlot slot, Keys keys)
    {
        var code = keys & Keys.KeyCode;
        var mods = keys & Keys.Modifiers;
        if (code == Keys.None || IsModifierKey(code)) return "Ctrl, Alt, Shift 말고 다른 키를 하나 눌러 주세요.";
        if (slot == HotkeySlot.Trigger)
        {
            if (!IsPlainTriggerKey(code) && !mods.HasFlag(Keys.Control) && !mods.HasFlag(Keys.Alt))
                return "호출 키는 Ctrl 또는 Alt 와 함께 눌러야 합니다. PrtSc, F1-F24, Pause, ScrLk 는 혼자서도 쓸 수 있습니다.";
            return null;
        }
        if (mods != Keys.None) return "캡처 화면 안의 키는 Ctrl, Alt, Shift 없이 한 키만 쓸 수 있습니다.";
        if (IsReservedOverlayKey(code)) return "방향키는 커서를 한 칸씩 옮기는 데 쓰입니다.";
        return null;
    }

    /// <summary>기본값(1-4)일 때는 숫자패드 키도 같은 동작으로 받는다.</summary>
    public bool Matches(HotkeySlot slot, Keys key)
    {
        key &= Keys.KeyCode;
        var bound = Get(slot);
        if (bound == key) return true;
        return bound == DefaultFor(slot) && slot switch
        {
            HotkeySlot.Free => key == Keys.NumPad1,
            HotkeySlot.Window => key == Keys.NumPad2,
            HotkeySlot.Full => key == Keys.NumPad3,
            HotkeySlot.Monitor => key == Keys.NumPad4,
            HotkeySlot.Recording => key == Keys.NumPad6,
            _ => false,
        };
    }

    /// <summary><paramref name="slot"/> 에 <paramref name="keys"/> 를 지정하면 겹치는 다른 항목. 없으면 null.</summary>
    public HotkeySlot? FindConflict(HotkeySlot slot, Keys keys)
    {
        foreach (var other in AllSlots)
        {
            if (other == slot) continue;
            if (slot == HotkeySlot.Trigger)
            {
                if (other != HotkeySlot.Trigger && Matches(other, keys)) return other;
            }
            else if (other == HotkeySlot.Trigger)
            {
                if (Get(HotkeySlot.Trigger) == keys) return other;
            }
            else if (Matches(other, keys) || Get(other) == (keys & Keys.KeyCode))
            {
                return other;
            }
        }
        return null;
    }

    /// <summary>겹치는 항목들(이름 쌍)을 모두 돌려준다. 비어 있으면 겹침이 없다.</summary>
    public List<(HotkeySlot A, HotkeySlot B)> FindDuplicates()
    {
        var result = new List<(HotkeySlot, HotkeySlot)>();
        var all = AllSlots;
        for (int i = 0; i < all.Length; i++)
            for (int j = i + 1; j < all.Length; j++)
            {
                var a = all[i];
                var b = all[j];
                bool same = a == HotkeySlot.Trigger || b == HotkeySlot.Trigger
                    ? Get(a) == Get(b)
                    : Matches(a, Get(b)) || Matches(b, Get(a));
                if (same) result.Add((a, b));
            }
        return result;
    }

    /// <summary>설정 파일에서 읽은 값을 다듬는다. 쓸 수 없거나 겹치는 항목은 기본값으로 되돌린다.</summary>
    public void Normalize()
    {
        foreach (var slot in AllSlots)
            if (Validate(slot, Get(slot)) != null) Set(slot, DefaultFor(slot));
        // 구버전 설정에는 History가 없고, 일부 설정에는 None 또는 D5를 쓰는 슬롯이 있을 수 있다.
        // 보관함 기본 키를 우선 사용하고, 충돌 시 첫 사용 가능한 F키로 복구한다.
        if (FindConflict(HotkeySlot.History, History) != null)
        {
            var fallback = Enumerable.Range((int)Keys.F1, (int)Keys.F24 - (int)Keys.F1 + 1)
                .Select(value => (Keys)value)
                .FirstOrDefault(key => FindConflict(HotkeySlot.History, key) == null);
            if (fallback != Keys.None) History = fallback;
        }
        if (FindDuplicates().Count == 0) return;
        foreach (var slot in OverlaySlots)
        {
            if (FindDuplicates().Any(d => d.B == slot)) Set(slot, DefaultFor(slot));
        }
        if (FindDuplicates().Count > 0) ResetToDefault();
    }

    // ── 캡처 화면 ──
    public OverlayAction Resolve(Keys key)
    {
        foreach (var slot in OverlaySlots)
        {
            if (!Matches(slot, key)) continue;
            return slot switch
            {
                HotkeySlot.Free => OverlayAction.Free,
                HotkeySlot.Window => OverlayAction.Window,
                HotkeySlot.Full => OverlayAction.Full,
                HotkeySlot.Monitor => OverlayAction.Monitor,
                HotkeySlot.Recording => OverlayAction.Recording,
                HotkeySlot.ToggleShape => OverlayAction.ToggleShape,
                HotkeySlot.Cancel => OverlayAction.Cancel,
                _ => OverlayAction.History,
            };
        }
        return OverlayAction.None;
    }

    public bool IsOverlayKey(Keys key) => Resolve(key) != OverlayAction.None;

    /// <summary>눌린 키가 호출 키인지. 기본 PrtSc 는 Ctrl/Alt/Shift 와 함께 눌러도 호출 키로 본다.</summary>
    public static bool MatchesTrigger(Keys trigger, Keys pressedKey, Keys heldModifiers)
    {
        var code = trigger & Keys.KeyCode;
        if ((pressedKey & Keys.KeyCode) != code) return false;
        var need = trigger & Keys.Modifiers;
        if (need == Keys.None && code == Keys.PrintScreen) return true;
        return (heldModifiers & Keys.Modifiers) == need;
    }
}
