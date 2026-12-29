using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ProfileFillWindowTests
{
    private const string Endpoint = "https://example.invalid/private/v1";
    private static readonly ProfileSlot Source = ProfileSlot.For(ServiceKind.RemoteTranslation).Single(s => s.Number == 1);
    private static readonly ProfileEntry Entry = new("Test_A", new(Source.Kind, Endpoint, "model_v2", Target: 1));

    private static RemoteSettingsDraft Draft()
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots { FailWrite = (_, _) => throw new InvalidOperationException() };
        slots.Values[Source.Key] = Source.Encode(Entry)!;
        var draft = new RemoteSettingsDraft(slots);
        slots.FailRead = _ => throw new InvalidOperationException();
        return draft;
    }

    private static MenuItem Open(RemoteProfileSettingsWindow editor)
    {
        editor.FillProfile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(editor.FillMenu.IsOpen);
        return Assert.Single(editor.FillMenu.Items.Cast<MenuItem>());
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task FillIsExplicitAndCancelLeavesTheSourceAndDraftUntouched(string locale) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var draft = Draft();
        var target = ProfileSlot.For(Source.Kind).Single(s => s.Number == 2);
        var editor = new RemoteProfileSettingsWindow(target, draft) { Width = 340, Height = 280 };
        try
        {
            editor.Show();
            editor.ProfileName!.Text = "Backup";
            editor.Target.SelectedIndex = 2;
            Assert.True(editor.FillProfile.IsTabStop);
            var item = Open(editor);
            var label = Assert.IsType<TextBlock>(item.Header).Text;
            Assert.Equal(label, AutomationProperties.GetName(item));
            Assert.Contains(Ui.RemoteTranslation, label);
            Assert.Contains("1 · Test_A", label);
            Assert.Contains("model_v2", label);
            Assert.DoesNotContain("example.invalid", label);
            Assert.Empty(editor.Address.Text);
            Assert.Empty(editor.ModelOrUser.Text);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(Endpoint, editor.Address.Text);
            Assert.Equal(Entry.Profile.Model, editor.ModelOrUser.Text);
            Assert.Equal("Backup", editor.ProfileName.Text);
            Assert.Equal(2, editor.Target.SelectedIndex);
            Assert.False(editor.FillProfile.IsEnabled);
            editor.ModelOrUser.Text = "edited";
        }
        finally { editor.Close(); }
        Assert.Null(editor.Draft);
        Assert.Null(draft.Entry(target));
        Assert.Equal(Entry, draft.Entry(Source));
        Assert.False(draft.Changed);
    });

    [Fact]
    public Task CrossServiceFillCopiesOnlyTheAddressFromTheCurrentDraft() => StaThread.Run(() =>
    {
        var draft = Draft();
        var updated = Entry with { Profile = Entry.Profile with { Address = Endpoint + "/other" } };
        draft.Stage(Source, updated);
        var editor = new RemoteProfileSettingsWindow(draft.Selected(ServiceKind.RemoteOcr), draft);
        try
        {
            editor.Show();
            editor.ModelOrUser.Text = "manual";
            var item = Open(editor);
            Assert.DoesNotContain(Entry.Profile.Model, AutomationProperties.GetName(item));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            draft.Stage(Source, Entry);
            Assert.Equal(updated.Profile.Address, editor.Address.Text);
            Assert.Equal("manual", editor.ModelOrUser.Text);
            Assert.False(draft.Changed);
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OpenMenuCannotOverwriteNewInputOrFillAMismatchedModel(bool matching) => StaThread.Run(() =>
    {
        var draft = Draft();
        var editor = new RemoteProfileSettingsWindow(draft.Selected(Source.Kind), draft);
        try
        {
            editor.Show();
            editor.Address.Text = Endpoint + "/";
            var item = Open(editor);
            if (matching) editor.ModelOrUser.Text = "manual";
            else editor.Address.Text = Endpoint + "/different";
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(matching ? "manual" : "", editor.ModelOrUser.Text);
            Assert.Equal(matching ? Endpoint + "/" : Endpoint + "/different", editor.Address.Text);
            Assert.False(draft.Changed);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task ChangedOrDeletedSourceInvalidatesAnOpenChoice() => StaThread.Run(() =>
    {
        var draft = Draft();
        var editor = new RemoteProfileSettingsWindow(draft.Selected(Source.Kind), draft);
        try
        {
            editor.Show();
            var item = Open(editor);
            draft.Stage(Source, Entry with { Profile = Entry.Profile with { Model = "replacement" } });
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Empty(editor.Address.Text);
            Assert.Empty(editor.ModelOrUser.Text);
            editor.FillMenu.IsOpen = false;
            var replacement = Open(editor);
            Assert.Contains("replacement", AutomationProperties.GetName(replacement));
            draft.Stage(Source, null);
            replacement.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Empty(editor.Address.Text);
            Assert.Empty(editor.ModelOrUser.Text);
            Assert.Null(editor.Draft);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task NoEntryPointForExistingProfilesUploadOrEmptyDraft() => StaThread.Run(() =>
    {
        var draft = Draft();
        foreach (var slot in new[] { Source, draft.Selected(ServiceKind.MicroBin), draft.Selected(ServiceKind.RemoteOcr) })
        {
            if (slot.Kind == ServiceKind.RemoteOcr) draft.Stage(Source, null);
            var editor = new RemoteProfileSettingsWindow(slot, draft);
            try
            {
                editor.Show();
                Assert.False(editor.FillProfile.IsVisible);
            }
            finally { editor.Close(); }
        }
    });
}
