using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

public sealed class UpdateCheckerTests
{
    [Theory]
    [InlineData("v0.2.0", "0.2.0-beta", 1)]
    [InlineData("0.2.0-beta.10", "0.2.0-beta.2", 1)]
    [InlineData("0.2.0-beta", "0.2.0", -1)]
    [InlineData("1.10.0", "1.2.0", 1)]
    [InlineData("0.2", "0.2.0", 0)]
    [InlineData("0.3.0+build.5", "0.3.0+build.2", 0)]
    public void CompareVersions_OrdersSemanticVersions(string left, string right, int expectedSign)
    {
        var actual = UpdateChecker.CompareVersions(left, right);
        Assert.Equal(expectedSign, Math.Sign(actual));
    }

    [Theory]
    [InlineData("https://github.com/dukdo2/DdoddoCapture", true)]
    [InlineData("https://github.com/dukdo2/DdoddoCapture/releases/tag/v0.2.0", true)]
    [InlineData("https://github.com/sponsors/dukdo2", true)]
    [InlineData("http://github.com/dukdo2/DdoddoCapture", false)]
    [InlineData("https://github.com/dukdo2/DdoddoCapture.evil/path", false)]
    [InlineData("https://example.com/dukdo2/DdoddoCapture", false)]
    [InlineData("javascript:alert(1)", false)]
    public void IsAllowedUrl_OnlyAcceptsApprovedHttpsPages(string url, bool expected)
        => Assert.Equal(expected, UpdateChecker.IsAllowedUrl(url));
}
