using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ToolbarLayoutTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public Task SettingsCaptureKeepsDraftAndToolbarChangesRoundTrip() => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        int requests = 0;
        var window = new PreferencesWindow(new(), value => saved = value, () => requests++);
        try
        {
            window.Show();
            window.Delay.Text = "4";
            Click(window.CaptureNow);
            Assert.Equal(1, requests);
            Assert.Null(saved);
            Assert.Equal("4", window.Delay.Text);
            window.ToolbarPage.IsSelected = true;
            window.UpdateLayout();
            Assert.True(window.ToolbarSettings.IsVisible);
            var levels = window.ToolbarSettings.Children.OfType<WrapPanel>()
                .SelectMany(group => group.Children.OfType<CheckBox>()).ToDictionary(check => (string)check.Tag);
            Assert.All(Enum.GetValues<MarkTool>(), tool => Assert.Contains(tool.ToString(), levels.Keys));
            Assert.False(levels["Ocr"].IsChecked);
            Assert.True(levels["Pin"].IsChecked);
            levels["Ocr"].IsChecked = true;
            levels["Pin"].IsChecked = false;
            levels["Pencil"].IsChecked = true;
            Click(window.SaveButton);
            Assert.NotNull(saved);
            Assert.True(ToolbarLayout.Primary("Pencil", saved.ToolbarOverrides));
            Assert.False(ToolbarLayout.Primary("Pin", saved.ToolbarOverrides));
            Assert.True(ToolbarLayout.Primary("Ocr", saved.ToolbarOverrides));
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Theory]
    [InlineData(null)]
    [InlineData("Ocr,Scan,Pin,Pencil,Done")]
    public Task CaptureGroupsMoveRealCommandsAndNeverLeaveEmptyGroups(string? changes) => StaThread.Run(() =>
    {
        var display = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var area = display with { Width = 720, Height = 400 };
        var overlay = new OverlayWindow(area, new Whiteboard(720,400,false).Create(),
            preferences: new() { ToolbarOverrides = changes });
        try
        {
            overlay.ShowOnDisplay();
            overlay.ShowActions(new(area.X + 25, area.Y + 20, 430, 120));
            Dispatcher.CurrentDispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
            Assert.Equal(area, PinDesktop.Bounds(new WindowInteropHelper(overlay).Handle));
            var toolbar = (Border)((Canvas)((Grid)overlay.Content).Children[2]).Children[0];
            var rows = (StackPanel)((ScrollViewer)toolbar.Child).Content;
            var first = ((WrapPanel)rows.Children[0]).Children.OfType<Button>().ToArray();
            var second = (Border)rows.Children[2];
            CaptureAction? result = null;
            overlay.Confirmed += action => result = action;
            Assert.Contains(first, b => Equals(b.Tag, "Copy"));
            Assert.Contains(first, b => Equals(b.Tag, "Edit"));
            if (changes == null)
            {
                Assert.DoesNotContain(first, b => Equals(b.Tag,"Ocr") || Equals(b.Tag,"Scan"));
                Click(first.Single(b => Equals(b.Tag, "Read")));
                Assert.Equal(Visibility.Visible, second.Visibility);
                var choices = ((WrapPanel)second.Child).Children.OfType<Button>().ToArray();
                Assert.Equal(2, choices.Length);
                Click(choices.Single(b => Equals(b.Tag, "Scan")));
                Assert.Equal(CaptureAction.Scan, result);
                Assert.Equal(Visibility.Collapsed, second.Visibility);
            }
            else
            {
                Assert.DoesNotContain(first, b => Equals(b.Tag, "Read") || Equals(b.Tag, "Pin"));
                Click(first.Single(b => Equals(b.Tag, "Ocr")));
                Assert.Equal(CaptureAction.Ocr, result);
                MarkTool? tool = null;
                overlay.DrawRequested += value => tool = value;
                Click(first.Single(b => Equals(b.Tag, MarkTool.Pencil)));
                Assert.Equal(MarkTool.Pencil, tool);
                Click(first.Single(b => Equals(b.Tag, "More")));
                Click(((WrapPanel)second.Child).Children.OfType<Button>().Single(b => Equals(b.Tag, "Done")));
                Assert.Equal(CaptureAction.Copy, result);
            }
        }
        finally { overlay.Close(); }
    });

    [Fact]
    public Task PinSharesLevelsWithCaptureAndHonorsStyleOptOut() => StaThread.Run(() =>
    {
        var pins = new PinWindows { Preferences = new() { ToolbarOverrides = "Pencil,Undo,Ocr", CollapseInlineStyle = true } };
        try
        {
            var pin = pins.Add(new Whiteboard(320,180,false).Create(), NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.IsType<EditorWindow>(pin.OwnedWindows[0]);
            Assert.Equal(Visibility.Collapsed, editor.Options.Visibility);
            Assert.False(editor.Commands.Children.Contains(editor.Undo));
            Assert.True(editor.Commands.Children.Contains(editor.ReadCommand));
            Click(editor.Commands.Children.OfType<Button>().Single(b => Equals(b.Tag, MarkTool.Pencil)));
            Assert.True(((RadioButton)editor.Tools.Children[(int)MarkTool.Pencil]).IsChecked);
            Click(editor.OptionsButton);
            Assert.Equal(Visibility.Visible, editor.Options.Visibility);
        }
        finally { pins.CloseAll(); }
    });
}
