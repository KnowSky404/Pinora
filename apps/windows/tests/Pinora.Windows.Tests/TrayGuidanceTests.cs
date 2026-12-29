using System.Globalization;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;
using Forms = System.Windows.Forms;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class TrayGuidanceTests
{
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task OnlyUnavailableShortcutsAreListedTogether(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var captureKey = CaptureShortcut.Parse("Ctrl+Alt+F20");
        var pinKey = CaptureShortcut.Parse("Ctrl+Alt+F22");
        using var owner = new HotkeyWindow(() => { }, () => { }, captureKey);
        using var other = new HotkeyWindow(() => { }, () => { }, pinKey);
        Assert.Null(Ui.ShortcutWarning(owner.UnavailableShortcut, other.UnavailableShortcut));
        using var capture = new HotkeyWindow(() => { }, () => { }, captureKey);
        using var pin = new HotkeyWindow(() => { }, () => { }, pinKey);
        using var tray = new TrayIcon(() => { }, () => { }, capture.RegistrationError, captureKey.ToString());
        capture.Restored += () => tray.CaptureShortcutRestored(captureKey.ToString());
        Assert.DoesNotContain(captureKey.ToString(), tray.Hint);

        string Warning(HotkeyWindow a, HotkeyWindow b) =>
            Assert.IsType<string>(Ui.ShortcutWarning(a.UnavailableShortcut, b.UnavailableShortcut));
        string both = Warning(capture, pin);
        Assert.Contains(captureKey.ToString(), both);
        Assert.Contains(pinKey.ToString(), both);
        Assert.Contains(Ui.Chinese ? "右键" : "Right-click", both);
        Assert.Contains(Ui.Chinese ? "双击" : "double-click", both);
        Assert.DoesNotContain(pinKey.ToString(), Warning(capture, other));
        Assert.DoesNotContain(captureKey.ToString(), Warning(owner, pin));
        owner.Dispose();
        other.Dispose();
        Assert.True(capture.TryRegister());
        Assert.True(pin.TryRegister());
        Assert.Contains(captureKey.ToString(), tray.Hint);
        Assert.Null(Ui.ShortcutWarning(capture.UnavailableShortcut, pin.UnavailableShortcut));
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task HoverShowsAvailableCaptureOptionsAndTracksRecovery(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        string shortcut = CaptureShortcut.Parse("Win+Ctrl+Alt+Shift+BracketRight").ToString();
        void Check(TrayIcon tray, string status)
        {
            Assert.True(tray.Hint.Length < 128);
            Assert.StartsWith(Ui.ProductName, tray.Hint);
            Assert.Contains(status, tray.Hint);
            Assert.Contains(Ui.Chinese ? "右键 → 区域截图" : "Right-click → Capture region", tray.Hint);
            Assert.Contains(Ui.Chinese ? "左键双击打开设置" : "Double-click (left) → Settings", tray.Hint);
        }

        using var active = new TrayIcon(() => { }, () => { }, 0, shortcut, () => { });
        Check(active, Ui.Chinese ? $"按 {shortcut} 截图" : $"Capture with {shortcut}");

        using var disabled = new TrayIcon(() => { }, () => { }, 0, null, () => { });
        Check(disabled, Ui.Chinese ? "截图快捷键已禁用" : "Capture shortcut disabled");
        Assert.DoesNotContain("Ctrl+Shift+9", disabled.Hint);

        using var conflict = new TrayIcon(() => { }, () => { }, 1409, shortcut, () => { });
        Check(conflict, Ui.Chinese ? "截图快捷键不可用" : "Capture shortcut unavailable");
        Assert.DoesNotContain(shortcut, conflict.Hint);
        var command = Assert.IsType<Forms.ToolStripMenuItem>(conflict.Menu.Items[0]);
        Assert.True(command.Enabled);
        Assert.True(string.IsNullOrEmpty(command.ShortcutKeyDisplayString));
        Assert.False(conflict.Menu.Items[1].Enabled);

        conflict.CaptureShortcutRestored(shortcut);
        Assert.Equal(active.Hint, conflict.Hint);
        Assert.Equal(active.Menu.Items.Count, conflict.Menu.Items.Count);
        Assert.Equal(shortcut, command.ShortcutKeyDisplayString);
    });
}
