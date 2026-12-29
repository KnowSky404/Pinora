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
            SettingsCenterTests.WaitForServices(window);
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
        var draft = new RemoteSettingsDraft(new RemoteSettingsDraftTests.MemorySlots());
        draft.Stage(draft.Selected(initial.Kind), new("", initial));
        var editor = new RemoteProfileSettingsWindow(draft.Selected(initial.Kind), draft)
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
        var draft = new RemoteSettingsDraft(new RemoteSettingsDraftTests.MemorySlots());
        var editor = new RemoteProfileSettingsWindow(draft.Selected(kind), draft) { Height = 280 };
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
        Assert.Equal(new ProfileEntry("", expected), editor.Draft);
    });

    private static string Label(ComboBox picker) =>
        Assert.IsType<string>(Assert.IsType<ComboBoxItem>(picker.SelectedItem).Content);

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task SelectingAnAlternateOnlyChangesTheEditorAndProbe(string locale) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var slot = ProfileSlot.For(ServiceKind.RemoteOcr).Single(s => s.Number == 1);
        var entry = new ProfileEntry("Daily", new ServiceProfile(slot.Kind, Endpoint, "vision"));
        slots.Values[slot.Key] = slot.Encode(entry)!;
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots) { Width = 540, Height = 360 };
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            SettingsCenterTests.WaitForServices(window);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            Assert.Same(window.OcrProfileTitle, AutomationProperties.GetLabeledBy(window.OcrSlot));
            Assert.Same(window.TranslationProfileTitle, AutomationProperties.GetLabeledBy(window.TranslationSlot));
            Assert.Equal(3, window.OcrSlot.Items.Count);
            Assert.Equal(3, window.TranslationSlot.Items.Count);
            Assert.Contains(Ui.Chinese ? "默认" : "Default", Label(window.OcrSlot));
            panel.ProbeService.SelectedIndex = 0;
            panel.ProbeStatus.Text = "old result";
            window.OcrSlot.SelectedIndex = 1;
            Assert.NotEqual("old result", panel.ProbeStatus.Text);
            Assert.True(panel.ProbeButton.IsEnabled);
            Assert.Contains(entry.Name, Label(window.OcrSlot));
            Assert.Contains(entry.Name, AutomationProperties.GetName(window.OcrProfile));
            Assert.Contains("vision", window.OcrProfileHint.Text);
            Assert.DoesNotContain("example.invalid", window.OcrProfileHint.Text);
            Assert.Equal(0, window.TranslationSlot.SelectedIndex);
            InDialog(window, window.OcrProfile, editor =>
            {
                Assert.Equal(entry.Name, editor.ProfileName!.Text);
                Assert.Equal(Endpoint, editor.Address.Text);
                editor.ProfileName.Text = "discard";
            });
            Assert.Contains(entry.Name, Label(window.OcrSlot));
            window.OcrSlot.SelectedIndex = 2;
            Assert.Contains(Ui.Chinese ? "空" : "Empty", Label(window.OcrSlot));
            Assert.False(panel.ProbeButton.IsEnabled);
            Assert.False(window.Unsaved.IsVisible);
            Click(window.CancelButton);
            Assert.Equal(slot.Encode(entry), Assert.Single(slots.Values).Value);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task NamedProfilesValidateAndSaveOnlyTheEditedSlots() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var kind = ServiceKind.RemoteTranslation;
        var first = ProfileSlot.For(kind).Single(s => s.Number == 1);
        var second = ProfileSlot.For(kind).Single(s => s.Number == 2);
        slots.Values[RemoteSlot.Translation] = new ServiceProfile(kind, Endpoint, "default-model").Encode(kind);
        var original = slots.Values[RemoteSlot.Translation];
        var window = new PreferencesWindow(new(), _ => { }, remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            SettingsCenterTests.WaitForServices(window);
            window.TranslationSlot.SelectedIndex = 1;
            InDialog(window, window.TranslationProfile, editor =>
            {
                Assert.Equal("ProfileName", AutomationProperties.GetAutomationId(editor.ProfileName!));
                editor.Address.Text = Endpoint;
                editor.ModelOrUser.Text = "text-model";
                foreach (var invalid in new[] { " ", " DEFAULT ", "默认", new string('x', 33) })
                {
                    editor.ProfileName!.Text = invalid;
                    Click(editor.ApplyDraft);
                    Assert.True(editor.ProfileName.IsKeyboardFocused);
                    Assert.NotEmpty(editor.Status.Text);
                }
                editor.ProfileName!.Text = " Daily ";
                Click(editor.ApplyDraft);
            });
            Assert.True(window.Unsaved.IsVisible);
            Assert.Contains("Daily", Label(window.TranslationSlot));
            window.TranslationSlot.SelectedIndex = 2;
            InDialog(window, window.TranslationProfile, editor =>
            {
                editor.ProfileName!.Text = "daily";
                editor.Address.Text = Endpoint;
                editor.ModelOrUser.Text = "backup";
                Click(editor.ApplyDraft);
                Assert.True(editor.ProfileName.IsKeyboardFocused);
                editor.ProfileName.Text = "Spare";
                Click(editor.ApplyDraft);
            });
            InDialog(window, window.TranslationProfile, editor =>
            {
                editor.ProfileName!.Text = "Backup";
                Click(editor.ApplyDraft);
            });
            window.TranslationSlot.SelectedIndex = 1;
            InDialog(window, window.TranslationProfile, editor =>
            {
                editor.ConfirmDelete = _ => true;
                Click(editor.DeleteProfile);
            });
            Assert.Single(slots.Values);
            Click(window.SaveButton);
            Assert.Equal(original, slots.Values[RemoteSlot.Translation]);
            Assert.False(slots.Values.ContainsKey(first.Key));
            Assert.Equal(new ProfileEntry("Backup", new ServiceProfile(kind, Endpoint, "backup")),
                second.Decode(slots.Values[second.Key]));
            Assert.Equal(0, new RemoteSettingsDraft(slots).Selected(kind).Number);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DamagedSlotsRequireConfirmationAndUnreadableSlotsCannotBeReset(bool save) => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots { FailRead = slot => slot == RemoteSlot.OcrTwo };
        slots.Values[RemoteSlot.OcrOne] = "private-damaged";
        slots.Values[RemoteSlot.OcrTwo] = "protected";
        var prompts = new List<string>();
        var window = new PreferencesWindow(new(), _ => { }, remoteSlots: slots)
        {
            ConfirmProfileReset = text => { prompts.Add(text); return prompts.Count == 2; }
        };
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            SettingsCenterTests.WaitForServices(window);
            window.OcrSlot.SelectedIndex = 2;
            Assert.False(window.OcrProfile.IsEnabled);
            Click(window.OcrProfile);
            Assert.Empty(prompts);
            window.OcrSlot.SelectedIndex = 1;
            Assert.True(window.OcrProfile.IsEnabled);
            Assert.Contains(Ui.Chinese ? "已损坏" : "Damaged", Label(window.OcrSlot));
            Click(window.OcrProfile);
            Assert.DoesNotContain("private-damaged", Assert.Single(prompts));
            Assert.False(window.Unsaved.IsVisible);
            Click(window.OcrProfile);
            Assert.True(window.Unsaved.IsVisible);
            Assert.Contains(Ui.Chinese ? "空" : "Empty", Label(window.OcrSlot));
            Assert.Equal("private-damaged", slots.Values[RemoteSlot.OcrOne]);
            Click(save ? window.SaveButton : window.CancelButton);
            Assert.Equal(!save, slots.Values.ContainsKey(RemoteSlot.OcrOne));
            Assert.Equal("protected", slots.Values[RemoteSlot.OcrTwo]);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task PermissionErrorsNeverOfferDefaultDeletionOrUncheckedNames() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots
        {
            FailRead = key => key is RemoteSlot.Ocr or RemoteSlot.OcrOne
        };
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            SettingsCenterTests.WaitForServices(window);
            Assert.False(window.OcrProfile.IsEnabled);
            Assert.Contains(Ui.Chinese ? "凭据管理器" : "Credential Manager", window.OcrProfileHint.Text);
            Assert.DoesNotContain(Ui.Chinese ? "删除" : "delete", window.OcrProfileHint.Text);
            window.OcrSlot.SelectedIndex = 2;
            InDialog(window, window.OcrProfile, editor =>
            {
                editor.ProfileName!.Text = "Daily";
                editor.Address.Text = Endpoint;
                editor.ModelOrUser.Text = "model";
                Click(editor.ApplyDraft);
                Assert.True(editor.ProfileName.IsKeyboardFocused);
                Assert.Contains(Ui.Chinese ? "凭据管理器" : "Credential Manager", editor.Status.Text);
            });
            Assert.False(window.Unsaved.IsVisible);
            Assert.Empty(slots.Values);
        }
        finally { if (window.IsVisible) window.Close(); }
    });
}
