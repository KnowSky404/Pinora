using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Platform.Windows;
using Xunit;
using Forms = System.Windows.Forms;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class TrayAvailabilityTests
{
    private static Forms.ToolStripMenuItem Find(Forms.ToolStripItemCollection items, string name) =>
        items.OfType<Forms.ToolStripMenuItem>().Single(item => item.AccessibleName == name);

    private static void Drain() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task SettingsVisibilityAndShortcutRecoveryAreIndependent(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException(),
            _ => LoginStartupState.Off, remoteSlots: new RemoteSettingsDraftTests.MemorySlots());
        int captures = 0, tools = 0;
        void Tool() => tools++;
        using var tray = new TrayIcon(() => captures++, () => { }, 1409, settings: () => { }, about: () => { },
            board: Tool, import: _ => Tool(), recent: Tool, translate: Tool, graphics: Tool,
            availability: () => new(TrayAvailability.IsSettingsActive(window), false, false));
        var menu = tray.Menu;
        var capture = Find(menu.Items, Ui.CaptureRegion);
        var clipboard = Find(menu.Items, Ui.PinClipboardImageFileOrText);
        var hint = menu.Items.OfType<Forms.ToolStripMenuItem>()
            .Single(item => item.AccessibleRole == Forms.AccessibleRole.StaticText);
        void Open(bool blocked)
        {
            menu.Show(20, 20);
            Assert.Equal(blocked, hint.Available);
            Assert.True(capture.Enabled);
            Assert.True(Find(menu.Items, Ui.SettingsDialog).Enabled);
            Assert.True(Find(menu.Items, Ui.About).Enabled);
            foreach (string label in new[] { Ui.CaptureViaWindowsGraphicsCapture, Ui.NewWhiteboardDialog,
                Ui.RecentImagesDialog, Ui.TranslateTextLocallyDialog, Ui.PinImageFileDialog, Ui.PinClipboardImageFileOrText })
                Assert.Equal(!blocked, Find(menu.Items, label).Enabled);
        }
        try
        {
            window.Show();
            window.Delay.Text = "17";
            tray.UpdatePinShortcut("Ctrl+Alt+F20", 1409);
            Open(true);
            Assert.False(hint.Enabled);
            Assert.Equal(hint.Text, hint.AccessibleName);
            Assert.Contains(Ui.Chinese ? "最小化或关闭" : "Minimize or close Settings", hint.Text);
            Assert.Contains("Ctrl+Shift+9", menu.Items[1].Text);
            Assert.Contains("Ctrl+Alt+F20", clipboard.ShortcutKeyDisplayString);
            clipboard.PerformClick();
            capture.PerformClick();
            Drain();
            Assert.Equal(1, captures);
            Assert.Equal(0, tools);

            tray.CaptureShortcutRestored("Ctrl+Shift+9");
            tray.UpdatePinShortcut("Ctrl+Alt+F20", 0);
            window.WindowState = WindowState.Minimized;
            Open(false);
            Assert.Equal("Ctrl+Shift+9", capture.ShortcutKeyDisplayString);
            Assert.Equal("Ctrl+Alt+F20", clipboard.ShortcutKeyDisplayString);
            clipboard.PerformClick();
            menu.Close();
            Drain();
            Assert.Equal(1, tools);

            window.WindowState = WindowState.Normal;
            Open(true);
            menu.Close();
            window.Hide();
            Open(false);
            menu.Close();
            Assert.Equal("17", window.Delay.Text);
        }
        finally { window.Close(); }
        Open(false);
        menu.Close();
    });

    [Theory]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", false)]
    public Task BusyStateLeavesRecoveryAndCancellationReachable(string language, bool dark) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        int count = 2, calls = 0;
        var state = default(TrayAvailability);
        void Call() => calls++;
        using var tray = new TrayIcon(Call, Call, 0, settings: Call, cancel: Call, about: Call, import: _ => Call(),
            hidePins: Call, showPins: Call, gather: Call, groups: Call, recover: Call, clickThroughCount: () => count,
            retain: () => true, toggleRetain: Call, reopen: Call, entries: () => [(1, "A&B", Guid.Empty)],
            recoverPin: _ => Call(), hasQuickSave: () => true, revealQuickSave: Call, availability: () => state);
        tray.SetTheme(dark);
        var menu = tray.Menu;
        var pins = Find(menu.Items, Ui.Pins);
        void Check(bool idle, bool manage)
        {
            menu.Show(20, 20);
            foreach (string name in new[] { Ui.CaptureRegion, Ui.SettingsDialog, Ui.About })
                Assert.Equal(idle, Find(menu.Items, name).Enabled);
            Assert.Equal(idle && manage, Find(menu.Items, Ui.PinImageFileDialog).Enabled);
            if (!idle)
                Assert.Contains(menu.Items.OfType<Forms.ToolStripMenuItem>(), item => item.Available &&
                    !item.Enabled && item.AccessibleName!.Contains(Ui.Chinese ? "完成或取消" : "Finish or cancel"));
            string cancel = state.ImportBusy && !state.CaptureBusy
                ? (Ui.Chinese ? "取消导入" : "Cancel import") : Ui.CancelCapture;
            var cancelAction = Find(menu.Items, cancel);
            Assert.True(cancelAction.Enabled);
            Assert.Equal(cancel, cancelAction.Text);
            Assert.Equal(cancel, cancelAction.ToolTipText);
            Assert.True(Find(menu.Items, Ui.ExitPinora).Enabled);
            Assert.True(Find(menu.Items, Ui.Chinese ? "定位上次快存文件" : "Show last quick save in folder").Enabled);
            var restore = menu.Items.OfType<Forms.ToolStripMenuItem>().Single(item =>
                item.AccessibleName?.StartsWith(Ui.RestoreMouseInteraction, StringComparison.Ordinal) == true);
            Assert.Equal(count > 0, restore.Available);
            Assert.Contains(count.ToString(CultureInfo.InvariantCulture), restore.AccessibleName);
            Assert.True(restore.Enabled);
            Assert.All(menu.Items.OfType<Forms.ToolStripMenuItem>(), item => Assert.Null(item.Image));
            Assert.True(pins.Enabled);
            pins.ShowDropDown();
            Assert.True(Find(pins.DropDownItems, Ui.KeepLastClosedPinUntilExit).Checked);
            Assert.Equal("A&&B", Find(pins.DropDownItems, "A&B").Text);
            foreach (var item in pins.DropDownItems.OfType<Forms.ToolStripMenuItem>())
                Assert.Equal(manage || item.AccessibleName == Ui.RestoreMouseInteraction, item.Enabled);
            Find(pins.DropDownItems, Ui.RestoreMouseInteraction).PerformClick();
            menu.Close();
        }

        state = new(false, true, false);
        Check(false, false);
        count = 0;
        state = new(false, false, true);
        Check(false, true);
        state = new(true, false, true);
        Check(false, false);
        state = new(true, false, false);
        Check(true, false);
        state = default;
        Check(true, true);
        Assert.Equal(5, calls);
    });

    [Fact]
    public Task ClickWhileBusyCannotRunAfterReturningToIdle() => StaThread.Run(() =>
    {
        int captures = 0, imports = 0;
        var state = default(TrayAvailability);
        using var tray = new TrayIcon(() => captures++, () => { }, 0, import: _ => imports++, availability: () => state);
        var menu = tray.Menu;
        menu.Show(20, 20);
        var open = Find(menu.Items, Ui.PinImageFileDialog);
        Assert.True(open.Enabled);
        state = new(false, true, false);
        open.PerformClick();
        state = default;
        menu.Close();
        Drain();
        Assert.Equal(0, imports);

        menu.Show(20, 20);
        var capture = Find(menu.Items, Ui.CaptureRegion);
        Assert.True(capture.Enabled);
        state = new(false, false, true);
        capture.PerformClick();
        state = default;
        Drain();
        Assert.Equal(0, captures);
        menu.Show(20, 20);
        open.PerformClick();
        menu.Close();
        Drain();
        Assert.Equal(1, imports);
    });

    [Fact]
    public Task QueuedCommandsCheckAgainWhenInvoked() => StaThread.Run(() =>
    {
        int calls = 0;
        var state = default(TrayAvailability);
        using var tray = new TrayIcon(() => calls++, () => { }, 0, import: _ => calls++, availability: () => state);
        var menu = tray.Menu;
        menu.Show(20, 20);
        Find(menu.Items, Ui.PinImageFileDialog).PerformClick();
        state = new(true, false, false);
        menu.Close();
        Drain();
        Assert.Equal(0, calls);

        menu.Show(20, 20);
        Find(menu.Items, Ui.CaptureRegion).PerformClick();
        state = new(false, false, true);
        Drain();
        Assert.Equal(0, calls);
    });
}
