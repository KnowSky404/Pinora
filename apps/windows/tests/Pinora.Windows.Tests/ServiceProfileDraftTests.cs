using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ServiceProfileDraftTests
{
    private const string Endpoint = "https://example.invalid/private/v1";

    private sealed class Slots : IRemoteSlots
    {
        internal int Writes { get; private set; }
        public string? Read(RemoteSlot slot) => slot switch
        {
            RemoteSlot.Ocr => "unreadable",
            RemoteSlot.Upload => new ServiceProfile(ServiceKind.MicroBin, Endpoint, User: "private-account",
                AutoCopy: true).Encode(ServiceKind.MicroBin),
            _ => null
        };
        public void Write(RemoteSlot slot, string? value) => Writes++;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static IEnumerable<T> Descendants<T>(DependencyObject element) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void InDialog(Window owner, Button entry, Action<RemoteProfileSettingsWindow> inspect)
    {
        var operation = owner.Dispatcher.InvokeAsync(() =>
        {
            var editor = Assert.Single(owner.OwnedWindows.OfType<RemoteProfileSettingsWindow>());
            try { inspect(editor); }
            finally { if (editor.IsVisible) editor.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        Click(entry);
        Assert.True(operation.Task.IsCompleted);
        operation.Task.GetAwaiter().GetResult();
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task ShortSettingsShowSafeSummariesAndKeepChangesInTheDraft(string locale) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var slots = new Slots();
        int saves = 0;
        var window = new PreferencesWindow(new(), _ => saves++, remoteSlots: slots) { Width = 540, Height = 360 };
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(window.ProfilesTab.IsSelected);
            Assert.False(window.OcrProfile.IsEnabled);
            Assert.True(window.UploadProfile.IsEnabled);
            string upload = window.UploadProfileHint.Text;
            Assert.Contains(Ui.Chinese ? "自动复制" : "Auto-copy", upload);
            Assert.DoesNotContain("example.invalid", upload);
            Assert.DoesNotContain("private-account", upload);
            Assert.Equal(upload, AutomationProperties.GetHelpText(window.UploadProfile));
            Assert.Contains(Ui.RemoteTranslation, AutomationProperties.GetName(window.TranslationProfile));
            Assert.Contains(Ui.Chinese ? "未配置" : "Not configured", window.TranslationProfileHint.Text);
            Assert.True(window.PageScroll.ScrollableHeight > 0);
            Assert.DoesNotContain(Descendants<ScrollViewer>(window.ServiceTabs),
                scroll => scroll.IsVisible && scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible);
            InDialog(window, window.TranslationProfile, editor =>
            {
                Assert.Empty(Descendants<PasswordBox>(editor));
                Assert.True(editor.Target.IsVisible);
                Assert.False(editor.AutoCopy.IsVisible);
                editor.Address.Text = "http://example.invalid";
                editor.ModelOrUser.Text = "text-model";
                Click(editor.ApplyDraft);
                Assert.True(editor.IsVisible);
                Assert.Contains("HTTPS", editor.Status.Text);
                Assert.True(editor.Address.IsKeyboardFocused);
                editor.Address.Text = Endpoint;
                editor.Target.SelectedIndex = 2;
                Click(editor.ApplyDraft);
            });
            Assert.True(window.Unsaved.IsVisible);
            string summary = window.TranslationProfileHint.Text;
            Assert.Contains("text-model", summary);
            Assert.Contains(Ui.English, summary);
            Assert.DoesNotContain("example.invalid", summary);
            window.ProxyTab.IsSelected = true;
            window.UpdateLayout();
            Assert.True(window.ProxyPanel.IsVisible);
            Assert.DoesNotContain(Descendants<ScrollViewer>(window.ServiceTabs),
                scroll => scroll.IsVisible && scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible);
            window.ProfilesTab.IsSelected = true;
            window.UpdateLayout();
            InDialog(window, window.TranslationProfile, editor =>
            {
                Assert.Equal(Endpoint, editor.Address.Text);
                Assert.Equal(2, editor.Target.SelectedIndex);
                editor.ModelOrUser.Text = "discard";
            });
            Assert.Equal(summary, window.TranslationProfileHint.Text);
            Click(window.CancelButton);
            Assert.Equal(0, saves);
            Assert.Equal(0, slots.Writes);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task DeleteRequiresConfirmationAndDoesNotExposeTheAccount() => StaThread.Run(() =>
    {
        var initial = new ServiceProfile(ServiceKind.MicroBin, Endpoint, User: "private-account", AutoCopy: true);
        bool accept = false;
        var prompts = new List<string>();
        var editor = new RemoteProfileSettingsWindow(initial.Kind, initial)
        {
            ConfirmDelete = message => { prompts.Add(message); return accept; }
        };
        var check = editor.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                Assert.True(editor.AutoCopy.IsChecked);
                Assert.Equal(initial.User, editor.ModelOrUser.Text);
                Click(editor.DeleteProfile);
                Assert.True(editor.IsVisible);
                var prompt = Assert.Single(prompts);
                Assert.DoesNotContain(initial.User, prompt);
                Assert.DoesNotContain(initial.Address, prompt);
                Assert.Contains(Ui.Chinese ? "密码" : "passwords", prompt);
                accept = true;
                Click(editor.DeleteProfile);
            }
            finally { if (editor.IsVisible) editor.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        bool? confirmed = editor.ShowDialog();
        Assert.True(check.Task.IsCompleted);
        check.Task.GetAwaiter().GetResult();
        Assert.True(confirmed);
        Assert.Null(editor.Draft);
        Assert.Equal(2, prompts.Count);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ApplyKeepsOnlyTheFieldsForTheSelectedService(bool upload) => StaThread.Run(() =>
    {
        var kind = upload ? ServiceKind.MicroBin : ServiceKind.RemoteOcr;
        var editor = new RemoteProfileSettingsWindow(kind, null) { Height = 280 };
        var check = editor.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                Assert.False(editor.Target.IsVisible);
                Assert.Equal(upload, editor.AutoCopy.IsVisible);
                editor.Address.Text = Endpoint;
                editor.ModelOrUser.Text = upload ? "invalid:name" : "";
                Click(editor.ApplyDraft);
                Assert.True(editor.IsVisible);
                Assert.True(editor.ModelOrUser.IsKeyboardFocused);
                editor.ModelOrUser.Text = upload ? "account" : "vision";
                if (upload) editor.AutoCopy.IsChecked = true;
                Click(editor.ApplyDraft);
            }
            finally { if (editor.IsVisible) editor.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        bool? applied = editor.ShowDialog();
        Assert.True(check.Task.IsCompleted);
        check.Task.GetAwaiter().GetResult();
        Assert.True(applied);
        var expected = upload ? new ServiceProfile(kind, Endpoint, User: "account", AutoCopy: true)
            : new ServiceProfile(kind, Endpoint, "vision");
        Assert.Equal(expected, editor.Draft);
    });
}
