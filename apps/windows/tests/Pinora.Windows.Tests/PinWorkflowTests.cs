using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinWorkflowTests
{
    [Fact]
    public Task NarrowOverlayScrollsExactFieldsWithoutMovingTheCrop() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var bounds = new PixelRect(work.X, work.Y, 280, 140);
        var overlay = new OverlayWindow(bounds, new Whiteboard(280, 140, false).Create());
        try
        {
            overlay.ShowOnDisplay();
            overlay.ShowActions(bounds);
            overlay.ToggleSize();
            overlay.UpdateLayout();
            var toolbar = (Border)((Canvas)((Grid)overlay.Content).Children[2]).Children[0];
            var scroll = (ScrollViewer)toolbar.Child;
            Assert.True(scroll.ScrollableHeight > 0);
            scroll.ScrollToBottom();
            overlay.UpdateLayout();
            Assert.True(scroll.VerticalOffset > 0);
            Assert.InRange(Canvas.GetTop(toolbar) + toolbar.ActualHeight, 1, overlay.ActualHeight + 1);
            Assert.InRange(Canvas.GetLeft(toolbar) + toolbar.ActualWidth, 1, overlay.ActualWidth + 1);
            PixelRect? submitted = null;
            overlay.Resized += box => { submitted = box; return true; };
            ((RegionFields)((StackPanel)scroll.Content).Children[1]).Apply();
            Assert.Equal(bounds, submitted);
        }
        finally { overlay.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FullResolutionSelectionKeepsOutlineAfterShowingDone(bool edit) => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var bounds = new PixelRect(work.X, work.Y, 640, 360);
        var image = new Whiteboard(640, 360, false).Create();
        var overlay = new OverlayWindow(bounds, image, preferences: new() { SelectionBorderColor = "#FF0000", EditOnDone = edit });
        try
        {
            overlay.ShowOnDisplay();
            var box = new PixelRect(work.X + 60, work.Y + 50, 360, 140);
            overlay.PreviewWindow(bounds);
            overlay.RenderSelection(box);
            overlay.ShowActions(box);
            overlay.UpdateLayout();
            var root = (Grid)overlay.Content;
            var surface = (SelectionSurface)root.Children[0];
            var dpi = VisualTreeHelper.GetDpi(surface);
            Assert.Equal(640, Math.Round(surface.ActualWidth * dpi.DpiScaleX));
            Assert.Equal(360, Math.Round(surface.ActualHeight * dpi.DpiScaleY));
            var output = new RenderTargetBitmap(640, 360, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            output.Render(surface);
            byte[] pixel = new byte[4];
            output.CopyPixels(new Int32Rect(140, 50, 1, 1), pixel, 4, 0);
            Assert.True(pixel[2] > 180 && pixel[1] < 100);
            output.CopyPixels(new Int32Rect(140, 51, 1, 1), pixel, 4, 0);
            Assert.True(pixel[1] > 240);
            var toolbar = (Border)((Canvas)root.Children[2]).Children[0];
            var buttons = (WrapPanel)((StackPanel)((ScrollViewer)toolbar.Child).Content).Children[0];
            var done = (Button)buttons.Children[buttons.Children.Count - 1];
            Assert.Equal("\uE73E", ((TextBlock)done.Content).Text);
            var loupeControls = Assert.Single(buttons.Children.OfType<StackPanel>());
            Assert.Collection(loupeControls.Children.Cast<UIElement>(),
                control =>
                {
                    var toggle = Assert.IsType<Button>(control);
                    var content = Assert.IsType<StackPanel>(toggle.Content);
                    Assert.Collection(content.Children.Cast<UIElement>(),
                        icon => Assert.Equal("\uE721", Assert.IsType<TextBlock>(icon).Text),
                        label => Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<TextBlock>(label).Text)));
                    Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(toggle.ToolTip)));
                    Assert.EndsWith(" (M)", System.Windows.Automation.AutomationProperties.GetName(toggle));
                },
                control => AssertIconButton(Assert.IsType<Button>(control)));
            Assert.All(buttons.Children.Cast<UIElement>().Where(control => control != loupeControls),
                control => AssertIconButton(Assert.IsType<Button>(control)));
            Assert.True(done.Margin.Left > done.Margin.Right);
            Assert.True(toolbar.ActualWidth <= overlay.ActualWidth);
            CaptureAction? result = null;
            overlay.Confirmed += action => result = action;
            done.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(edit ? CaptureAction.Edit : CaptureAction.Copy, result);
        }
        finally { overlay.Close(); }
    });

    private static void AssertIconButton(Button button)
    {
        Assert.Single(Assert.IsType<TextBlock>(button.Content).Text);
        Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(button.ToolTip)));
        Assert.Equal(button.ToolTip, System.Windows.Automation.AutomationProperties.GetName(button));
    }

    [Fact]
    public Task GroupIdentitySurvivesRenameAndTemporaryFocusPreservesHiddenPeers() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            Assert.True(pins.NameGroup(null, "设计"));
            Assert.False(pins.NameGroup(null, " 设计 "));
            int id = pins.Groups[^1].Id;
            pins.Isolate(id);
            var point = NativeDesktop.CursorPosition();
            var image = new Whiteboard(200, 120, false).Create();
            var first = pins.Add(image, point);
            var other = pins.Add(image, point);
            var hidden = pins.Add(image, point);
            hidden.Hide();
            pins.ShiftGroup(id, -1);
            Assert.True(pins.NameGroup(id, "稿件"));
            Assert.Equal(id, first.Group);
            Assert.Equal(id, pins.Groups[^2].Id);
            Assert.False(pins.DeleteGroup(1));
            Assert.False(pins.DeleteGroup(id));
            pins.SelectGroup(id, true);
            Assert.False(hidden.Selected);
            other.Selected = false;
            pins.FocusSelected(id);
            Assert.True(first.IsVisible);
            Assert.False(other.IsVisible);
            pins.RestoreGroup(id);
            Assert.True(other.IsVisible);
            Assert.False(hidden.IsVisible);
            pins.SelectGroup(id, false);
            Assert.False(first.Selected);
            pins.Isolate(1);
            Assert.False(pins.DeleteGroup(id));
            foreach (var pin in new[] { first, other, hidden }) pin.MoveTo(1);
            Assert.True(pins.DeleteGroup(id));
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task PinEditsStayEditableAndCancelledDraftDoesNotChangeTheSource() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var pin = pins.Add(new Whiteboard(240, 160, false).Create(), NativeDesktop.CursorPosition());
            Assert.Equal(WindowStyle.None, pin.WindowStyle);
            Assert.Equal(0, System.Windows.Shell.WindowChrome.GetWindowChrome(pin).CaptionHeight);
            pin.EditPin();
            var editor = Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));
            Assert.Null(editor.Stage.Child);
            Assert.Equal(WindowStyle.None, editor.WindowStyle);
            Assert.IsType<Border>(editor.Content);
            Assert.Same(editor, Window.GetWindow(editor.Tools));
            Assert.True(editor.AllowsTransparency);
            Assert.Equal(Visibility.Collapsed, editor.Zoom.Visibility);
            Assert.Equal(Visibility.Collapsed, editor.ExportButton.Visibility);
            void Press(System.Windows.Input.Key key) => editor.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(editor)!, 0, key)
                { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            Press(System.Windows.Input.Key.E);
            Assert.Equal(Visibility.Collapsed, editor.HeaderScroll.Visibility);
            Press(System.Windows.Input.Key.E);
            Assert.Equal(Visibility.Visible, editor.HeaderScroll.Visibility);
            Assert.Same(editor.PinCommand, editor.Commands.Children.OfType<Button>().Last());
            Assert.Equal(new Thickness(1), editor.PinCommand.BorderThickness);
            Assert.Equal(new Thickness(0), editor.CopyCommand.BorderThickness);
            var hidden = pins.HideForCapture();
            Assert.False(editor.IsVisible);
            pins.RestoreAfterCapture(hidden);
            Assert.True(editor.IsVisible);
            var layer = editor.Layer;
            layer.Add(MarkTool.Redact, layer.Create(MarkTool.Redact, [new(10,10),new(50,50)], Brushes.Black, 2, ""));
            // Dispatch as a WPF input turn so async rendering resumes on this STA.
            Dispatcher.CurrentDispatcher.InvokeAsync(() =>
                Press(System.Windows.Input.Key.Enter));
            var timeout = DateTime.UtcNow.AddSeconds(5);
            while (editor.IsVisible && DateTime.UtcNow < timeout)
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(editor.IsVisible);
            var result = pin.Snapshot().Image;
            Assert.Equal(240, result.PixelWidth);
            pin.EditPin();
            var next = Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));
            Assert.False(next.Layer.CanUndo);
            Assert.False(next.Layer.CanRedo);
            Assert.NotNull(next.Layer.Hit(new(25,25)));
            next.Layer.Erase(new(25,25));
            next.Close();
            Assert.Same(result, pin.Snapshot().Image);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task GifFrameOutputLeavesPlaybackIntactUntilExplicitFreeze() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        var source = new Whiteboard(64, 48, false).Create();
        var frame = new Whiteboard(64, 48, true).Create();
        var step = new GifStep(new(0, 0, 64, 48), 100, 0, false);
        var plan = new GifPlan(64, 48, 0, [step,step], 0, 0, false);
        var pin = new PinWindow(source, pins, new Animation([source, frame], plan, []), 6144);
        try
        {
            var gif = pin.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "GIF"));
            ((MenuItem)gif.Items[4]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var sent = new List<CaptureAction>();
            pins.Output = (action, bitmap) => { Assert.Same(frame, bitmap); sent.Add(action); };
            foreach (var action in new[] { CaptureAction.Save, CaptureAction.QuickSave, CaptureAction.Ocr, CaptureAction.Scan })
                pin.Send(action);
            Assert.Equal(4, sent.Count);
            Assert.NotNull(pin.Snapshot().Animation);
            ((MenuItem)gif.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(pin.Snapshot().Animation);
            Assert.Same(frame, pin.Snapshot().Image);
            Assert.Equal(3072, pin.Pixels);
        }
        finally { pin.Close(); }
    });
}
