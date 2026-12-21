using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class WindowsReleaseVersionTests
{
    [Theory]
    [InlineData("01.0.0")]
    [InlineData("1.01.0")]
    [InlineData("1.0.00")]
    [InlineData("1.0.0-pre.01")]
    [InlineData("1.0.0-native.00")]
    [InlineData("65535.0.0")]
    [InlineData("1.65535.0")]
    [InlineData("1.0.65535")]
    [InlineData("1.0.0-pre.2147483648")]
    [InlineData("1.0.0+build")]
    [InlineData("1.0.0\n")]
    public void RejectsUnsupportedWindowsVersions(string text) =>
        Assert.Null(WindowsReleaseVersion.Parse(text));

    [Theory]
    [InlineData("0.8.0-alpha.99", "0.8.0-beta.1")]
    [InlineData("0.8.0-beta.99", "0.8.0-native.1")]
    [InlineData("0.8.0-native.99", "0.8.0-pre.1")]
    [InlineData("0.8.0-pre.99", "0.8.0-rc.1")]
    [InlineData("0.8.0-rc.99", "0.8.0")]
    [InlineData("0.8.0-beta.9", "0.8.0-beta.10")]
    [InlineData("0.8.0-pre.13", "0.8.1-alpha.1")]
    public void OrdersStagesAndIterationsBySemVer(string lower, string higher) =>
        Assert.True(WindowsReleaseVersion.Parse(lower)!.Value.CompareTo(WindowsReleaseVersion.Parse(higher)!.Value) < 0);

    [Theory]
    [InlineData("0.0.0-alpha.0", false, 0, 0)]
    [InlineData("0.8.0-beta.2", false, 1, 2)]
    [InlineData("0.8.0-native.9", false, 2, 9)]
    [InlineData("65534.65534.65534-pre.2147483647", false, 3, int.MaxValue)]
    [InlineData("1.2.3-rc.1", false, 4, 1)]
    [InlineData("1.2.3", true, 0, 0)]
    public void PreservesSupportedVersionOrderingFields(string text, bool isStable, int stage, int iteration)
    {
        var parsed = WindowsReleaseVersion.Parse(text);
        Assert.NotNull(parsed);
        Assert.Equal((Version.Parse(text.Split('-')[0]), isStable, stage, iteration), parsed.Value);
    }
}
