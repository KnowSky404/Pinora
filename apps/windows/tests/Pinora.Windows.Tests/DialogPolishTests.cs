using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class DialogPolishTests
{
    [Fact]
    public void ModifiedKeysCannotAccidentallyTriggerSingleLetterActions()
    {
        Assert.False(OverlayWindow.AcceptShortcut(Key.P, ModifierKeys.Control));
        Assert.False(OverlayWindow.AcceptShortcut(Key.S, ModifierKeys.Windows | ModifierKeys.Shift));
        Assert.False(OverlayWindow.AcceptShortcut(Key.F8, ModifierKeys.Alt));
        Assert.True(OverlayWindow.AcceptShortcut(Key.F6, ModifierKeys.Control));
        Assert.True(OverlayWindow.AcceptShortcut(Key.S, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(OverlayWindow.AcceptShortcut(Key.R, ModifierKeys.Shift));
        Assert.True(OverlayWindow.AcceptShortcut(Key.Down, ModifierKeys.Control | ModifierKeys.Shift));
    }

    [Fact]
    public void WorkAreaIncludesNegativeOriginsAndExcludesTaskbar()
    {
        PixelRect work = new(-1920, -400, 1920, 1040);
        Assert.Equal(work, DialogLayout.Fit(new(-2000, -460, 2100, 1200), work));
        Assert.Equal(new PixelRect(-900, 40, 900, 600), DialogLayout.Fit(new(-620, 98, 900, 600), work));
        PixelRect inside = new(-1440, -320, 640, 440);
        Assert.Equal(inside, DialogLayout.Fit(inside, work));
    }

    [Fact]
    public Task ShortWindowsKeepTheirPreviewAndCommands() => StaThread.Run(() =>
    {
        var sample = new Whiteboard(320, 180, false).Create();
        var editor = new EditorWindow(sample, (_, _, _) => Task.FromResult(false)) { Width = 490, Height = 380 };
        try
        {
            editor.Show();
            Assert.True(editor.Options.IsVisible);
            editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.UpdateLayout();
            Assert.True(editor.ExportOptions.IsVisible);
            Assert.True(editor.HeaderScroll.ActualHeight <= editor.HeaderScroll.MaxHeight);
            Assert.True(editor.Viewport.ActualHeight > 40);
            Assert.True(editor.CopyCommand.IsVisible);
        }
        finally { editor.Close(); }

        var upload = new UploadWindow(sample) { Width = 540, Height = 525 };
        try
        {
            upload.Show();
            upload.UpdateLayout();
            Assert.True(upload.Picture.ActualHeight > 0);
            Assert.True(upload.Send.IsVisible);
        }
        finally { upload.Close(); }
    });

    [Fact]
    public Task SettingsPageNavigationWrapsWithoutSaving() => StaThread.Run(() =>
    {
        bool saved = false;
        var window = new PreferencesWindow(new(), _ => saved = true,
            _ => Pinora.Platform.Windows.LoginStartupState.RequiresInstallation) { Height = 375 };
        try
        {
            window.Show();
            window.Delay.Text = "17";
            window.CyclePage(true);
            Assert.True(window.AboutPage.IsSelected);
            window.CyclePage(true);
            Assert.True(window.SystemPage.IsSelected);
            window.CyclePage(false);
            Assert.True(window.AboutPage.IsSelected);
            window.CyclePage(false);
            Assert.True(window.KeysPage.IsSelected);
            window.CyclePage(false);
            Assert.True(window.CapturePage.IsSelected);
            Assert.Equal("17", window.Delay.Text);
        }
        finally { window.Close(); }
        Assert.False(saved);
    });

    [Fact]
    public Task HistoryEscapeCancelsNameAndClearsSearchWithoutClosing() => StaThread.Run(() =>
    {
        var recent = new RecentImages();
        recent.Configure(true, 5);
        recent.Remember(new Whiteboard(48, 32, false).Create());
        var gallery = new RecentWindow(recent);
        try
        {
            gallery.Show();
            gallery.Activate();
            void Press(UIElement target, Key key) => target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(gallery)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            gallery.List.Focus();
            Press(gallery.List, Key.F2);
            Assert.True(gallery.EntryName.IsKeyboardFocusWithin);
            gallery.EntryName.Text = "draft";
            gallery.EntryName.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(gallery)!,
                0, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
            Assert.Empty(gallery.EntryName.Text);
            gallery.Query.Text = "no results";
            gallery.Query.Focus();
            Press(gallery.Query, Key.Escape);
            Assert.Empty(gallery.Query.Text);
            Assert.True(gallery.IsVisible);
            Assert.Single(recent.Entries);
        }
        finally { gallery.Close(); }
    });

    [Fact]
    public Task ContrastUsesPairedSystemColorsAndLoupeFollowsResources() => StaThread.Run(() =>
    {
        Assert.Same(SystemColors.HighlightTextBrush, Appearance.ContrastBrush("OnAccent"));
        Assert.Same(SystemColors.HighlightBrush, Appearance.ContrastBrush("Accent"));
        var loupe = new PixelLoupe();
        loupe.Resources["Surface"] = Brushes.Black;
        Assert.Same(Brushes.Black, loupe.Background);
        loupe.Resources["Surface"] = Brushes.White;
        Assert.Same(Brushes.White, loupe.Background);
    });
}
