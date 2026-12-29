using System.Text.Json;
using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

/// <summary>v1.2.0: 오버레이에서 보관함을 여는 단축키.</summary>
public sealed class Release120Tests
{
    [Fact]
    public void HistoryShortcut_DefaultsToFive_AndIsIncludedInSlotLists()
    {
        var config = HotkeyConfig.CreateDefault();

        Assert.Equal(Keys.D5, config.History);
        Assert.Contains(HotkeySlot.History, HotkeyConfig.AllSlots);
        Assert.Contains(HotkeySlot.History, HotkeyConfig.OverlaySlots);
        Assert.Equal(Keys.D5, config.Get(HotkeySlot.History));
        Assert.Equal("보관함", HotkeyConfig.SlotName(HotkeySlot.History));
    }

    [Fact]
    public void HistoryShortcut_MapsToOverlayAction_AndCanBeChanged()
    {
        var config = HotkeyConfig.CreateDefault();
        Assert.Equal(OverlayAction.History, config.Resolve(Keys.D5));

        config.Set(HotkeySlot.History, Keys.H);
        Assert.Equal(Keys.H, config.Get(HotkeySlot.History));
        Assert.Equal(OverlayAction.History, config.Resolve(Keys.H));
        Assert.Equal(OverlayAction.None, config.Resolve(Keys.D5));
    }

    [Fact]
    public void HistoryShortcut_IsIncludedInConflictAndDuplicateChecks()
    {
        var config = HotkeyConfig.CreateDefault();
        Assert.Equal(HotkeySlot.History, config.FindConflict(HotkeySlot.Free, Keys.D5));

        config.History = Keys.D1;
        Assert.Contains((HotkeySlot.Free, HotkeySlot.History), config.FindDuplicates());
    }

    [Fact]
    public void Normalize_RepairsMissingOrConflictingHistoryKey()
    {
        var missing = JsonSerializer.Deserialize<HotkeyConfig>("{\"Free\":49}")!;
        Assert.Equal(Keys.D5, missing.History); // 기존 JSON 에 History 속성이 없어도 기본값 적용

        var explicitNone = new HotkeyConfig { History = Keys.None };
        explicitNone.Normalize();
        Assert.Equal(Keys.D5, explicitNone.History);

        var conflict = new HotkeyConfig { Free = Keys.D5, History = Keys.D5 };
        conflict.Normalize();
        Assert.NotEqual(Keys.D5, conflict.History);
        Assert.Null(conflict.FindConflict(HotkeySlot.History, conflict.History));
        Assert.Empty(conflict.FindDuplicates());
    }

    [Fact]
    public void ResetToDefault_RestoresHistoryKey()
    {
        var config = new HotkeyConfig { History = Keys.H };
        config.ResetToDefault();
        Assert.Equal(Keys.D5, config.History);
    }
}
