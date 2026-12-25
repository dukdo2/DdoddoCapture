namespace DdoddoCapture;

internal readonly record struct CaptureTriggerDecision(bool InstantFull, CaptureMode OverlayMode);

/// <summary>PrtSc 수정자 키에 따른 캡처 방식을 정한다.</summary>
internal static class CaptureTriggerPolicy
{
    /// <summary>
    /// 설정된 호출 키 기준. 기본 PrtSc 만 Ctrl/Alt/Shift 와 함께 누른 빠른 캡처를 쓰고,
    /// 사용자가 지정한 호출 키는 누르면 항상 방식 선택 팝업을 연다.
    /// </summary>
    public static CaptureTriggerDecision ResolveTrigger(Keys trigger, Keys heldModifiers, CaptureMode lastMode)
        => ResolvePrintScreen(trigger == Keys.PrintScreen ? heldModifiers : Keys.None, lastMode);

    public static CaptureTriggerDecision ResolvePrintScreen(Keys mods, CaptureMode lastMode)
    {
        if (mods.HasFlag(Keys.Control)) return new(true, CaptureMode.Full);
        if (mods.HasFlag(Keys.Alt)) return new(false, CaptureMode.Window);
        if (mods.HasFlag(Keys.Shift)) return new(false, CaptureMode.Free);
        return new(false, lastMode == CaptureMode.Window ? CaptureMode.Window : CaptureMode.Free);
    }
}
