using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

public sealed class CaptureTriggerPolicyTests
{
    [Theory]
    [InlineData(CaptureMode.Full, CaptureMode.Free)]
    [InlineData(CaptureMode.Free, CaptureMode.Free)]
    [InlineData(CaptureMode.Window, CaptureMode.Window)]
    public void PlainPrintScreen_AlwaysOpensOverlay(CaptureMode lastMode, CaptureMode expectedMode)
    {
        var result = CaptureTriggerPolicy.ResolvePrintScreen(Keys.None, lastMode);

        Assert.False(result.InstantFull);
        Assert.Equal(expectedMode, result.OverlayMode);
    }

    [Theory]
    [InlineData(Keys.Control, true, CaptureMode.Full)]
    [InlineData(Keys.Alt, false, CaptureMode.Window)]
    [InlineData(Keys.Shift, false, CaptureMode.Free)]
    public void ModifiedPrintScreen_UsesRequestedCaptureMode(Keys modifiers, bool instantFull, CaptureMode expectedMode)
    {
        var result = CaptureTriggerPolicy.ResolvePrintScreen(modifiers, CaptureMode.Full);

        Assert.Equal(instantFull, result.InstantFull);
        Assert.Equal(expectedMode, result.OverlayMode);
    }

    [Theory]
    [InlineData(Keys.Control | Keys.Alt, true, CaptureMode.Full)]
    [InlineData(Keys.Control | Keys.Shift, true, CaptureMode.Full)]
    [InlineData(Keys.Alt | Keys.Shift, false, CaptureMode.Window)]
    public void MultipleModifiers_UsesControlThenAltPrecedence(Keys modifiers, bool instantFull, CaptureMode expectedMode)
    {
        var result = CaptureTriggerPolicy.ResolvePrintScreen(modifiers, CaptureMode.Free);

        Assert.Equal(instantFull, result.InstantFull);
        Assert.Equal(expectedMode, result.OverlayMode);
    }
}
