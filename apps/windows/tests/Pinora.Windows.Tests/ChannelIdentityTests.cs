using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ChannelIdentityTests
{
    // Check the compiled identity against the app's actual version, independently of the compiler symbol.
    private static bool Preview => typeof(PinoraApplication).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion
        .Split('+')[0].Split('-').ElementAtOrDefault(1)?.Split('.')[0] is "alpha" or "beta";

    [Fact]
    public void RegistrationAndDataRootsMatchTheInstalledChannel()
    {
        var product = Preview ? "Pinora Preview" : "Pinora";
        var appId = Preview ? "com.knowsky404.pinora.preview" : "com.knowsky404.pinora";
        var startup = Preview ? "Pinora.Native.Preview" : "Pinora.Native";
        var receipt = Preview ? "{BAA57EBF-3B89-4B2A-9670-111C0DCF70CF}" : "{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}";
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Preview ? "Pinora Native Preview" : "Pinora Native");

        Assert.Equal((product, appId, startup, receipt),
            (ShellIdentity.Product, ShellIdentity.AppUserModelId, ShellIdentity.StartupName, ShellIdentity.InstallerId));
        Assert.Equal((@"Local\" + appId + ".setup", @"Local\KnowSky404." + startup),
            (ShellIdentity.SetupGuard, ShellIdentity.InstanceMutex));
        Assert.Equal(Preview ? "Pinora-Native-Preview" : "Pinora-Native", CaptureMetrics.Log.Name);
        Assert.Equal(Path.Combine(data, "capture.json"), PinoraApplication.SettingsPath);
        Assert.Equal(Path.Combine(data, "History"), AutoHistory.DefaultFolder);
        Assert.Contains(@"Downloads\" + product, Ui.ExistingFolderBlankForDownloadsPinora);
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task NotificationWindowHasTheInstallerLookupTitle(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        string expected = Ui.Chinese
            ? (Preview ? "Pinora 预览版通知" : "Pinora 通知")
            : (Preview ? "Pinora Preview notifications" : "Pinora notifications");
        var product = Preview && Ui.Chinese ? "Pinora 预览版" : Preview ? "Pinora Preview" : "Pinora";
        Assert.EndsWith(product, Ui.ExitPinora);
        Assert.StartsWith(product + " · ", Ui.PinoraCaptureSettings);
        using var window = new HotkeyWindow(() => { }, () => { }, null);
        var buffer = new char[80];
        int length = GetWindowTextW(window.Handle, buffer, buffer.Length);
        Assert.Equal(expected, new string(buffer, 0, length));
    });

    [Fact]
    public void CredentialWritesAndDeletesUseOnlyTheCurrentNamespace()
    {
        const string scope = "channel isolation test";
        var uri = new Uri($"https://example.invalid/{Guid.NewGuid():N}");
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope + "\n" + uri.AbsoluteUri)));
        string main = "Pinora.Native.v1." + hash;
        string preview = "Pinora.Native.Preview.v1." + hash;
        var slot = new WindowsSecret(scope, uri);
        try
        {
            slot.Store("synthetic");
            Assert.True(Exists(Preview ? preview : main));
            Assert.False(Exists(Preview ? main : preview));
        }
        finally { slot.Forget(); }
        Assert.False(Exists(Preview ? preview : main));

        static bool Exists(string name)
        {
            if (!CredReadW(name, 1, 0, out nint pointer))
            {
                Assert.Equal(1168, Marshal.GetLastWin32Error());
                return false;
            }
            CredFree(pointer);
            return true;
        }
    }

    [Fact]
    public void CustomCacheFolderPreservesTheOtherChannelsFilesEvenForTheSameId()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var id = Guid.NewGuid();
            var other = Path.Combine(root.FullName, Preview ? $"Pinora-auto-{id:N}.dpapi" : $"Pinora-Preview-auto-{id:N}.dpapi");
            File.WriteAllText(other, "keep");
            File.WriteAllText(other + ".pending", "pending");
            var cache = AutoHistory.Archive(new(root.FullName, id, 5));
            cache.Save([], default);
            Assert.Empty(cache.Load(default));
            cache.Delete();
            Assert.Equal("keep", File.ReadAllText(other));
            Assert.Equal("pending", File.ReadAllText(other + ".pending"));
            Assert.Equal(2, root.GetFiles().Length);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void PinGroupsKeepTheOriginalPurposeForRcAndStableOnly()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var groups = new PinWindows.GroupStore(root.FullName);
            groups.Save(new PinWindows().Layout());
            var file = Assert.Single(root.GetFiles());
            var purpose = Preview ? "Pinora Native Preview/PinGroups/v1" : "Pinora Native/PinGroups/v1";
            var data = ProtectedData.Unprotect(File.ReadAllBytes(file.FullName), Encoding.UTF8.GetBytes(purpose),
                DataProtectionScope.CurrentUser);
            Assert.NotEmpty(data);
        }
        finally { root.Delete(true); }
    }

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint window, [Out] char[] text, int size);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredReadW(string name, uint type, uint flags, out nint pointer);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(nint pointer);
}
