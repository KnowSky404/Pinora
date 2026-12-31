using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ShortcutRegistrationTests
{
    private static void Save(PreferencesWindow window)
    {
        Assert.True(window.SaveButton.IsEnabled);
        window.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("en-US", false)]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", true)]
    public Task FailedRegistrationFocusesItsOwnFieldAndAllowsRetry(string locale, bool pin) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var original = new CapturePreferences(PinBinding: "Ctrl+Alt+KeyP");
        var active = original;
        int attempts = 0;
        var window = new PreferencesWindow(original, draft =>
        {
            if (++attempts == 1)
                throw new ShortcutRegistrationException(pin ? ShortcutTarget.PinClipboard : ShortcutTarget.Capture,
                    (pin ? draft.PinShortcut : draft.Shortcut)!.ToString());
            active = draft;
        });
        try
        {
            window.Show();
            var capture = CaptureShortcut.Digit(3);
            var clipboard = CaptureShortcut.Parse("Ctrl+Alt+KeyP");
            window.Shortcut.SelectedItem = capture;
            window.Delay.Text = "7";
            window.OutputPage.IsSelected = true;
            Save(window);

            var field = pin ? window.PinKey : window.Shortcut;
            Assert.Same(original, active);
            Assert.Equal(1, attempts);
            Assert.True(window.IsVisible && window.KeysPage.IsSelected && window.Unsaved.IsVisible);
            Assert.Same(field, Keyboard.FocusedElement);
            Assert.Equal(capture, window.Shortcut.SelectedItem);
            Assert.Equal(clipboard, window.PinKey.SelectedItem);
            Assert.Equal("7", window.Delay.Text);
            string message = window.Status.Text;
            Assert.Contains(pin ? Ui.PinClipboardShortcut : Ui.Chinese ? "截图快捷键" : "Capture shortcut", message);
            Assert.Contains(pin ? "Ctrl+Alt+P" : "Ctrl+Shift+3", message);
            Assert.DoesNotContain(pin ? "Ctrl+Shift+3" : "Ctrl+Alt+P", message);
            Assert.Contains(Ui.Chinese ? "更换" : "Choose another", message);
            Assert.Contains(Ui.Disabled, message);
            Assert.DoesNotContain(Ui.Chinese ? "占用" : "in use", message);

            field.SelectedItem = pin ? Ui.Disabled : CaptureShortcut.Digit(5);
            Assert.Empty(window.Status.Text);
            Save(window);
            Assert.False(window.IsVisible);
            Assert.Equal(2, attempts);
            Assert.Equal(pin ? capture : CaptureShortcut.Digit(5), active.Shortcut);
            Assert.Equal(pin ? null : clipboard, active.PinShortcut);
            Assert.Equal(7, active.DelaySeconds);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task DuplicateBindingsStopBeforeRegistration() => StaThread.Run(() =>
    {
        var window = new PreferencesWindow(new(), _ => Assert.Fail());
        try
        {
            window.Show();
            window.PinKey.SelectedItem = window.Shortcut.SelectedItem;
            window.OutputPage.IsSelected = true;
            Save(window);
            Assert.True(window.KeysPage.IsSelected && window.Conflict.IsVisible);
            Assert.Same(window.PinKey, Keyboard.FocusedElement);
            Assert.Equal(Ui.UseDifferentShortcutsForCaptureAnd, window.Status.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task UnrelatedInvalidOperationStaysOnTheCurrentPageAndAllowsRetry() => StaThread.Run(() =>
    {
        int attempts = 0;
        var window = new PreferencesWindow(new(), _ =>
        {
            if (++attempts == 1) throw new InvalidOperationException("private details");
        });
        try
        {
            window.Show();
            window.OutputPage.IsSelected = true;
            window.Quality.Text = "76";
            Save(window);
            Assert.Equal(1, attempts);
            Assert.True(window.OutputPage.IsSelected && window.Unsaved.IsVisible);
            Assert.Equal("76", window.Quality.Text);
            Assert.True(window.Status.IsVisible);
            Assert.Equal(Ui.CouldNotApplySettings, window.Status.Text);
            Save(window);
            Assert.Equal(2, attempts);
            Assert.False(window.IsVisible);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ANewRegistrationFailureReplacesTheEarlierSaveMessage(bool fileError) => StaThread.Run(() =>
    {
        int attempts = 0;
        var window = new PreferencesWindow(new(), draft =>
        {
            if (++attempts == 1)
            {
                if (fileError) throw new System.IO.IOException();
                throw new InvalidOperationException();
            }
            if (attempts == 2)
                throw new ShortcutRegistrationException(ShortcutTarget.PinClipboard, draft.PinShortcut!.ToString());
        });
        try
        {
            window.Show();
            window.PinKey.SelectedItem = CaptureShortcut.Digit(6);
            window.OutputPage.IsSelected = true;
            Save(window);
            if (fileError)
            {
                Assert.True(window.Notice.IsVisible);
                Assert.Equal(Ui.UnableToSaveCheckPermissionsAnd, window.NoticeText.Text);
            }
            else Assert.Equal(Ui.CouldNotApplySettings, window.Status.Text);
            Save(window);
            Assert.Same(window.PinKey, Keyboard.FocusedElement);
            Assert.Contains("Ctrl+Shift+6", window.Status.Text);
            Assert.DoesNotContain(Ui.CouldNotApplySettings, window.Status.Text);
            Assert.False(window.Notice.IsVisible);
            Assert.Empty(window.NoticeText.Text);
            Save(window);
            Assert.Equal(3, attempts);
            Assert.False(window.IsVisible);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RegistrationFailureAfterServiceEditsRespectsRollback(bool failRollback) => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots
        {
            FailWrite = (slot, value) => failRollback && slot == RemoteSlot.Proxy && value == null
        };
        var window = new PreferencesWindow(new(), draft =>
            throw new ShortcutRegistrationException(ShortcutTarget.PinClipboard, draft.PinShortcut!.ToString()),
            remoteSlots: slots);
        try
        {
            window.Show();
            window.PinKey.SelectedItem = CaptureShortcut.Digit(6);
            window.ServicesPage.IsSelected = true;
            SettingsCenterTests.WaitForServices(window);
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            panel.Updates.SelectedIndex = (int)ProxyOverride.Direct;
            Assert.True(panel.Changed);
            Save(window);
            Assert.True(window.IsVisible && window.Unsaved.IsVisible);
            if (failRollback)
            {
                Assert.True(window.ServicesPage.IsSelected);
                Assert.Contains(Ui.Chinese ? "远程发送已暂停" : "Sending paused", window.NoticeText.Text);
                Assert.True(slots.Values.ContainsKey(RemoteSlot.Pending));
                Assert.Empty(window.Status.Text);
                string warning = window.NoticeText.Text;
                Save(window);
                Assert.Equal(warning, window.NoticeText.Text);
                Assert.True(window.Notice.IsVisible && window.ServicesPage.IsSelected);
                Assert.True(slots.Values.ContainsKey(RemoteSlot.Pending));
                Assert.Empty(window.Status.Text);
                window.PinKey.SelectedItem = window.Shortcut.SelectedItem;
                Save(window);
                Assert.Equal(Ui.UseDifferentShortcutsForCaptureAnd, window.Status.Text);
                Assert.True(window.Notice.IsVisible);
                Assert.Equal(warning, window.NoticeText.Text);
            }
            else
            {
                Assert.Empty(slots.Values);
                Assert.True(window.KeysPage.IsSelected);
                Assert.Same(window.PinKey, Keyboard.FocusedElement);
                Assert.Contains("Ctrl+Shift+6", window.Status.Text);
            }
        }
        finally { window.Close(); }
    });
}
