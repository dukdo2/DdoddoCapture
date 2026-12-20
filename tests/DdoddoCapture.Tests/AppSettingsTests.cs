using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

public sealed class AppSettingsTests
{
    [Theory]
    [InlineData("system", "system")]
    [InlineData("light", "light")]
    [InlineData("dark", "dark")]
    [InlineData(" DARK ", "dark")]
    [InlineData("sepia", "system")]
    [InlineData(null, "system")]
    public void NormalizeThemeMode_UsesSupportedModes(string? input, string expected)
        => Assert.Equal(expected, AppSettings.NormalizeThemeMode(input));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 3)]
    [InlineData(5, 5)]
    [InlineData(1, 0)]
    [InlineData(-3, 0)]
    [InlineData(30, 0)]
    public void NormalizeDelaySeconds_OnlyAllowsSupportedDelays(int input, int expected)
        => Assert.Equal(expected, AppSettings.NormalizeDelaySeconds(input));

    [Fact]
    public void OpenAnnotatorAfterCapture_RoundTripsAndDefaultsToFalse()
    {
        var defaults = new AppSettings();
        Assert.False(defaults.OpenAnnotatorAfterCapture);
        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { OpenAnnotatorAfterCapture = true });
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json);
        Assert.True(loaded?.OpenAnnotatorAfterCapture);
    }
}
