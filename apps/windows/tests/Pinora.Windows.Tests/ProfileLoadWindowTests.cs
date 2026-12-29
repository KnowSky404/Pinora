using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ProfileLoadWindowTests
{
    private static Button Command(Window window, string id)
    {
        var panel = window is UploadWindow sharing ? sharing.Options : (Panel)((RemoteWindow)window).SampleButton.Parent;
        return panel.Children.OfType<WrapPanel>().SelectMany(row => row.Children.OfType<Button>())
            .Single(button => AutomationProperties.GetAutomationId(button) == id);
    }

    private static Button Choice(ProfilePicker picker, int number) =>
        ((Panel)picker.Content).Children.OfType<Button>()
            .Single(button => AutomationProperties.GetAutomationId(button) == "LoadProfile" + number);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Load(Window window, Action<ProfilePicker>? choose = null)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        Exception? failure = null;
        int dialogs = 0;
        timer.Tick += (_, _) =>
        {
            if (!window.IsVisible || window.OwnedWindows.OfType<ProfilePicker>().FirstOrDefault() is not { IsVisible: true } picker) return;
            dialogs++;
            try { choose?.Invoke(picker); }
            catch (Exception error) { failure = error; }
            finally { if (picker.IsVisible) picker.Close(); }
        };
        timer.Start();
        try
        {
            var start = window.Dispatcher.InvokeAsync(() => Click(Command(window, "LoadProfile")));
            var until = DateTime.UtcNow.AddSeconds(5);
            while ((!start.Task.IsCompleted || !window.IsEnabled) && DateTime.UtcNow < until)
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(start.Task.IsCompletedSuccessfully, start.Task.Exception?.Message);
            Assert.True(window.IsEnabled);
            Assert.Null(failure);
            Assert.Equal(choose == null ? 0 : 1, dialogs);
        }
        finally { timer.Stop(); }
    }

    [Theory]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", false)]
    public Task SharingLoadChecksTheSingleSlotAndResetsPasswordWithoutSubmitting(string locale, bool saved) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            var slots = new LoadSlots();
            var profile = new ServiceProfile(ServiceKind.MicroBin, "https://example.invalid/share/", User: "demo", AutoCopy: true);
            slots.Data[RemoteSlot.Upload] = profile.Encode(ServiceKind.MicroBin);
            var image = new Whiteboard(100, 60, false).Create();
            var window = new UploadWindow(image, slots);
            try
            {
                window.Show();
                Assert.Empty(slots.Reads);
                slots.OnRead = () => Assert.False(window.Dispatcher.CheckAccess());
                if (saved)
                {
                    window.Address.Text = profile.Address;
                    window.User.Text = profile.User;
                    window.Saved.IsChecked = true;
                }
                else window.Secret.Password = "synthetic";
                Load(window);
                Assert.Equal([RemoteSlot.Pending, RemoteSlot.Upload, RemoteSlot.Pending, RemoteSlot.Upload], slots.Reads);
                Assert.Equal(profile.Address, window.Address.Text);
                Assert.Equal(profile.User, window.User.Text);
                Assert.True(window.AutoCopy.IsChecked);
                Assert.False(window.Saved.IsChecked);
                Assert.Empty(window.Secret.Password);
                Assert.Same(image, window.Picture.Source);
                Assert.Empty(window.Link.Text);
                Assert.False(window.Copy.IsEnabled);
                Assert.Empty(slots.Writes);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData("interrupted")]
    [InlineData("damaged")]
    [InlineData("denied")]
    [InlineData("changed")]
    [InlineData("missing")]
    public Task UnavailableShareNeverReplacesTheOpenDraft(string state) => StaThread.Run(() =>
    {
        var slots = new LoadSlots();
        var profile = new ServiceProfile(ServiceKind.MicroBin, "https://example.invalid/share/", User: "private");
        slots.Data[RemoteSlot.Upload] = profile.Encode(ServiceKind.MicroBin);
        if (state == "missing") slots.Data.Clear();
        if (state == "damaged") slots.Data[RemoteSlot.Upload] = "{";
        if (state == "interrupted") slots.Data[RemoteSlot.Pending] = "review";
        if (state == "denied") slots.Denied = RemoteSlot.Upload;
        if (state == "changed") slots.OnRead = () =>
        {
            if (slots.Reads.Count == 3) slots.Data.Remove(RemoteSlot.Upload);
        };
        var window = new UploadWindow(new Whiteboard(80, 48, false).Create(), slots);
        try
        {
            window.Show();
            window.Address.Text = "https://draft.invalid/";
            window.User.Text = "draft";
            window.Secret.Password = "synthetic";
            Load(window);
            Assert.Equal("https://draft.invalid/", window.Address.Text);
            Assert.Equal("draft", window.User.Text);
            Assert.Equal("synthetic", window.Secret.Password);
            Assert.DoesNotContain("example.invalid", window.Status.Text);
            Assert.DoesNotContain("private", window.Status.Text);
            Assert.Empty(slots.Writes);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", false)]
    public Task NamedLoadClearsSavedOrEnteredKeyAndResultsEvenForSameEndpoint(string locale, bool ocr) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            var kind = ocr ? ServiceKind.RemoteOcr : ServiceKind.RemoteTranslation;
            var slots = new LoadSlots();
            slots.Set(kind, 0, "", "default");
            slots.Set(kind, 2, "Private_Test", "alternate");
            var image = ocr ? BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4) : null;
            var window = new RemoteWindow(image, "input", slots: slots);
            try
            {
                window.Show();
                Assert.Empty(slots.Reads);
                slots.OnRead = () => Assert.False(window.Dispatcher.CheckAccess());
                window.Address.Text = "https://example.invalid/v1";
                if (ocr) window.Saved.IsChecked = true;
                else window.Secret.Password = "synthetic";
                window.Result.Text = "previous";
                window.Copy.IsEnabled = true;
                string label = Ui.Chinese ? "默认" : "default";
                Assert.Contains(label, AutomationProperties.GetName(Command(window, "SaveProfile")));
                Assert.Contains(label, AutomationProperties.GetName(Command(window, "DeleteProfile")));
                Load(window, picker =>
                {
                    Assert.True(Choice(picker, 0).IsEnabled);
                    var button = Choice(picker, 2);
                    Assert.Contains("Private_Test", AutomationProperties.GetName(button));
                    Assert.DoesNotContain("example.invalid", AutomationProperties.GetName(button));
                    Click(button);
                });
                Assert.Equal("alternate", window.Model.Text);
                Assert.Equal(ocr ? 0 : 2, window.Target.SelectedIndex);
                if (ocr) Assert.Same(image, window.Picture.Source);
                else Assert.Equal("input", window.Input.Text);
                Assert.Empty(window.Secret.Password);
                Assert.False(window.Saved.IsChecked);
                Assert.Empty(window.Result.Text);
                Assert.False(window.Copy.IsEnabled);
                Assert.Contains(Ui.Chinese ? "尚未发送" : "before sending", window.Status.Text);
                Assert.Empty(slots.Writes);
            }
            finally { window.Close(); }
        });

    [Fact]
    public Task OnlyHealthyDefaultLoadsDirectlyAndBrokenExtrasRequireAnExplicitChoice() => StaThread.Run(() =>
    {
        var slots = new LoadSlots();
        slots.Set(ServiceKind.RemoteTranslation, 0, "", "first");
        var window = new RemoteWindow(null, "input", slots: slots);
        try
        {
            window.Show();
            Load(window);
            Assert.Equal("first", window.Model.Text);
            slots.Data[RemoteSlot.TranslationOne] = "{";
            window.Model.Text = "unsaved";
            Load(window, picker => Assert.False(Choice(picker, 1).IsEnabled));
            Assert.Equal("unsaved", window.Model.Text);
            Load(window, picker => Click(Choice(picker, 0)));
            Assert.Equal("first", window.Model.Text);
            Assert.Empty(slots.Writes);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task DisappearingChoiceAndInterruptedSaveLeaveExistingWorkUntouched() => StaThread.Run(() =>
    {
        var slots = new LoadSlots();
        slots.Set(ServiceKind.RemoteTranslation, 0, "", "default");
        slots.Set(ServiceKind.RemoteTranslation, 1, "backup", "alternate");
        var window = new RemoteWindow(null, "input", slots: slots);
        try
        {
            window.Show();
            window.Model.Text = "unsaved";
            window.Secret.Password = "synthetic";
            window.Result.Text = "prior";
            Load(window, picker =>
            {
                slots.Data.Remove(RemoteSlot.TranslationOne);
                Click(Choice(picker, 1));
            });
            Assert.Equal("unsaved", window.Model.Text);
            slots.Data[RemoteSlot.Pending] = "review";
            Load(window);
            Assert.Equal("unsaved", window.Model.Text);
            Assert.Equal("synthetic", window.Secret.Password);
            Assert.Equal("prior", window.Result.Text);
            Assert.Empty(slots.Writes);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task BusyOrClosedWindowsDoNotApplyProfiles() => StaThread.Run(() =>
    {
        var slots = new LoadSlots();
        slots.Set(ServiceKind.RemoteTranslation, 0, "", "default");
        var window = new RemoteWindow(null, "input", slots: slots);
        try
        {
            window.Show();
            window.Options.IsEnabled = false;
            Click(Command(window, "LoadProfile"));
            Assert.True(window.IsEnabled);
            Assert.Empty(slots.Reads);
            window.Options.IsEnabled = true;
            window.Model.Text = "unsaved";
            slots.OnRead = () =>
            {
                slots.OnRead = null;
                window.Dispatcher.InvokeAsync(window.Close, DispatcherPriority.Send);
            };
            Load(window);
            Assert.False(window.IsVisible);
            Assert.Equal("unsaved", window.Model.Text);
            Assert.Empty(slots.Writes);
        }
        finally { if (window.IsVisible) window.Close(); }
    });
}
