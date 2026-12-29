using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class ReleaseChannelTests
{
    [Theory]
    [InlineData("1.0.0", "Stable")]
    [InlineData("1.0.0-rc.1", "Stable,Rc")]
    [InlineData("1.0.0-beta.1", "Stable,Rc,Beta")]
    [InlineData("1.0.0-alpha.1", "Stable,Rc,Beta,Alpha")]
    [InlineData("1.0.0-native.1", "Stable,Legacy")]
    [InlineData("1.0.0-pre.1", "Stable,Legacy")]
    public void PreferencesCanOnlyNarrowTheInstalledChannel(string version, string expected)
    {
        var installed = ReleaseChannels.Stage(WindowsReleaseVersion.Parse(version)!.Value);
        var choices = ReleaseChannels.Choices(installed);
        Assert.Equal(expected, string.Join(",", choices));
        Assert.Equal(installed, ReleaseChannels.Effective(installed, UpdateChannel.Installed));
        foreach (var preference in Enum.GetValues<UpdateChannel>())
        {
            var effective = ReleaseChannels.Effective(installed, preference);
            Assert.All(ReleaseChannels.Choices(effective), channel => Assert.Contains(channel, choices));
        }
    }
}
