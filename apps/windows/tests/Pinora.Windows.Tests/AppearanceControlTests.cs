using System.Windows;
using System.Windows.Controls;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class AppearanceControlTests
{
    [Fact]
    public void ExplicitThemesIgnoreSystemChanges()
    {
        Assert.True(Appearance.IsDark("dark", 255));
        Assert.False(Appearance.IsDark("light", 0));
        Assert.True(Appearance.IsDark("system", 0));
        Assert.False(Appearance.IsDark("system", 255));
        Assert.Equal(Appearance.Palette(false).Keys, Appearance.Palette(true).Keys);
    }

    [Fact]
    public Task NewPinDefaultsLeaveExistingWindowsAlone() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var point = NativeDesktop.CursorPosition();
            var image = new Whiteboard(64, 48, false).Create();
            var first = pins.Add(image, point);
            pins.Preferences = new() { PinTopmost = false, PinLocked = true, PinSnap = true,
                PinActualSize = true, PinOpacity = 55 };
            var second = pins.Add(image, point);
            Assert.True(first.Topmost);
            Assert.False(first.PositionLocked);
            Assert.Equal(1d, first.Opacity);
            Assert.False(second.Topmost);
            Assert.True(second.PositionLocked);
            Assert.Contains(Ui.Snap, second.Title);
            Assert.Equal(.55, second.Opacity);
            second.ToggleLock();
            Assert.False(second.PositionLocked);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task SwitchingToolsRestoresIndependentStyles() => StaThread.Run(() =>
    {
        var prefs = new CapturePreferences { DefaultStyle = new(1, 4), RememberStyles = true,
            ToolStyles = new() { ["Arrow"] = new(2, 6, 1) } };
        var editor = new EditorWindow(new Whiteboard(64, 48, false).Create(), (_, _, _) => Task.FromResult(false), prefs);
        try
        {
            editor.Show();
            Assert.Equal(2, editor.ColorsList.SelectedIndex);
            editor.Stroke.Value = 9;
            ((RadioButton)editor.Tools.Children[(int)MarkTool.Rectangle]).IsChecked = true;
            Assert.Equal(4, editor.Stroke.Value);
            editor.ColorsList.SelectedIndex = 3;
            ((RadioButton)editor.Tools.Children[(int)MarkTool.Arrow]).IsChecked = true;
            Assert.Equal(9, editor.Stroke.Value);
            Assert.Equal(1, editor.Pattern.SelectedIndex);
            Assert.Equal(new AnnotationPreset(3, 4), editor.StyleSnapshot()["Rectangle"]);
            Assert.Equal(6, prefs.ToolStyles["Arrow"].Width);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task SettingsSaveNewPagesAndClearRememberedTools() => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        var window = new PreferencesWindow(new() { RememberStyles = true,
            ToolStyles = new() { ["Text"] = new(3) } }, value => saved = value);
        window.Loaded += (_, _) => window.Dispatcher.InvokeAsync(() =>
        {
            window.ThemePage.IsSelected = true;
            window.ThemeChoice.SelectedIndex = 2;
            window.PinsPage.IsSelected = true;
            window.Alpha.Value = 65;
            window.HistoryCount.Text = "7";
            window.ThumbSize.Text = "240";
            window.FrameColor.Text = "#AABBCC";
            window.FrameWidthBox.Text = "3";
            window.DashFrame.IsChecked = true;
            window.AlignmentChoice.SelectedIndex = 1;
            window.FreezePin.IsChecked = true;
            window.StylesPage.IsSelected = true;
            window.ClearStylesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (window.IsVisible) window.Close();
        });
        window.ShowDialog();
        Assert.NotNull(saved);
        Assert.Equal("system", saved.Theme);
        Assert.True(saved.PinLocked);
        Assert.Equal(65, saved.PinOpacity);
        Assert.Equal(7, saved.RecoverableClosedPins);
        Assert.Equal(240, saved.PinThumbnailSize);
        Assert.Equal("#AABBCC", saved.PinBorderColor);
        Assert.Equal(3, saved.PinBorderWidth);
        Assert.True(saved.PinBorderDashed);
        Assert.Equal("left", saved.ToolbarAlignment);
        Assert.True(saved.RememberStyles);
        Assert.Null(saved.ToolStyles);
    });
}
