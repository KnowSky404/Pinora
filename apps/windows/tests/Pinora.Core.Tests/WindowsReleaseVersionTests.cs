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
    [InlineData("0.0.0-pre.0", 0, 0)]
    [InlineData("0.8.0-native.9", 0, 9)]
    [InlineData("65534.65534.65534-pre.2147483647", 0, int.MaxValue)]
    [InlineData("1.2.3", 1, 0)]
    public void PreservesSupportedVersionOrderingFields(string text, int channel, int iteration)
    {
        var parsed = WindowsReleaseVersion.Parse(text);
        Assert.NotNull(parsed);
        Assert.Equal((Version.Parse(text.Split('-')[0]), channel, iteration), parsed.Value);
    }
}
