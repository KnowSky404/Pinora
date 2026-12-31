using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ReplayOriginTests
{
    [Theory]
    [InlineData("zh-CN", false, false)]
    [InlineData("en-US", false, true)]
    [InlineData("en-US", true, false)]
    [InlineData("zh-CN", true, true)]
    public Task ReplaySurvivesEditingAndWarningsOnEveryDisplay(string locale, bool forget, bool refresh) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
            var left = new PixelRect(work.X, work.Y, 380, 320);
            var right = left with { X = left.Right };
            CapturedFrame[] live = [Frame(left, 10), Frame(right, 20)];
            CapturedFrame[] stored = [Frame(left, 120), Frame(right, 130)];
            var memory = new SelectionMemory();
            using var session = new SelectionSession(live, live.Select(FrameBitmap.Create).ToArray(),
                memory: memory, cursorPosition: () => new(left.X + 20, left.Y + 20));
            var result = session.Interact(Stopwatch.GetTimestamp());
            var windows = Overlays();
            Assert.Equal(2, windows.Length);
            var owner = windows.Single(w => w.Display == left);
            Assert.True(memory.Remember(stored));
            CheckPixels(session.WholeDisplay(left)!, 10);
            Press(owner, Key.F7);
            StaThread.Until(() => session.Frames == stored);
            CheckOrigin();
            Assert.True(session.Resize(left));
            EditAndReturn(session, owner, windows, 120);
            CheckOrigin();

            if (forget)
            {
                Press(owner, Key.F8);
                Assert.Null(memory.Replay);
                CheckOrigin();
                EditAndReturn(session, owner, windows, 120);
                CheckOrigin();
                Press(owner, Key.F7);
                CheckWarning(Ui.NoStoredDesktopForThisLayout);
                Press(owner, Key.Back);
                CheckOrigin();
            }

            Assert.True(session.Resize(left with { Height = 20 }));
            Press(owner, Key.L);
            CheckWarning(Ui.ScrollNeedsLiveCapture);
            Assert.False(result.IsCompleted);
            Assert.True(session.Resize(right));
            CheckOrigin();
            Assert.Same(stored, session.Frames);
            Assert.Equal(forget, memory.Replay == null);
            var other = windows.Single(w => w.Display == right);
            if (forget && !refresh)
            {
                Press(other, Key.F7);
                CheckWarning(Ui.NoStoredDesktopForThisLayout);
            }
            Press(other, refresh ? Key.F5 : Key.C);
            Assert.True(result.IsCompletedSuccessfully);
            Assert.Equal(refresh, session.Refresh);
            var choice = result.GetAwaiter().GetResult();
            if (refresh) Assert.Null(choice);
            else
            {
                Assert.Equal(CaptureAction.Copy, choice!.Value.Action);
                Assert.Equal(right, choice.Value.Bounds);
                CheckPixels(session.WholeDisplay(choice.Value.Bounds)!, 130);
            }

            void CheckWarning(string reason)
            {
                Assert.All(windows, window =>
                {
                    var message = Message(window);
                    Assert.True(message.IsVisible);
                    Assert.StartsWith(reason + "\n", message.Text);
                    Assert.Contains(locale == "zh-CN" ? "仍在回放" : "Replay still active", message.Text);
                    Assert.Contains("F5", message.Text);
                });
                Assert.False(result.IsCompleted);
            }

            void CheckOrigin()
            {
                string expected = memory.Replay == null ? Ui.StoredDesktopRemovedFForLive : Ui.StoredDesktopFForLiveCapture;
                Assert.Contains("F5", expected);
                Assert.Contains(locale == "zh-CN" ? "回放" : "Replay", expected);
                Assert.Equal(memory.Replay == null, expected.Contains(locale == "zh-CN" ? "已清除" : "cleared"));
                Assert.All(windows, window =>
                {
                    var message = Message(window);
                    Assert.True(message.IsVisible);
                    Assert.Equal(expected, message.Text);
                });
                Assert.False(result.IsCompleted);
            }
        });

    [Fact]
    public Task RememberingOrForgettingAnotherFrameDoesNotTurnLiveCaptureIntoReplay() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var area = new PixelRect(work.X, work.Y, 480, 320);
        var live = Frame(area, 25);
        var memory = new SelectionMemory();
        using var session = new SelectionSession([live], [FrameBitmap.Create(live)],
            memory: memory, cursorPosition: () => new(area.X + 10, area.Y + 10));
        var result = session.Interact(Stopwatch.GetTimestamp());
        var windows = Overlays();
        var owner = Assert.Single(windows);
        Assert.True(memory.Remember([Frame(area, 95)]));
        Assert.True(session.Resize(area));
        EditAndReturn(session, owner, windows, 25);
        Assert.False(Message(owner).IsVisible);
        Press(owner, Key.F8);
        Assert.Equal(Ui.StoredDesktopRemoved, Message(owner).Text);
        Assert.True(session.Resize(area with { Height = 20 }));
        Press(owner, Key.L);
        Assert.Equal(Ui.ScrollSelectionSize, Message(owner).Text);
        Assert.True(session.Resize(area));
        Assert.Equal(Ui.StoredDesktopRemoved, Message(owner).Text);
        EditAndReturn(session, owner, windows, 25);
        Assert.False(Message(owner).IsVisible);
        Assert.False(result.IsCompleted);
        Assert.Same(live, Assert.Single(session.Frames));
    });

    private static void EditAndReturn(SelectionSession session, OverlayWindow owner, OverlayWindow[] windows, byte blue)
    {
        EditorWindow? editor = null;
        BitmapSource? source = null;
        int outputs = 0;
        session.CreateEditor = (_, image) =>
        {
            source = image;
            return editor = new EditorWindow(image, (_, _, _) => { outputs++; return Task.FromResult(false); });
        };
        Press(owner, Key.E);
        StaThread.Until(() => editor != null);
        Assert.Same(owner, Window.GetWindow(editor!.Workspace));
        Assert.All(windows, window => Assert.False(Message(window).IsVisible));
        CheckPixels(source!, blue);
        Press(owner, Key.Escape);
        Assert.Null(Window.GetWindow(editor.Workspace));
        Assert.Equal(0, outputs);
    }

    private static CapturedFrame Frame(PixelRect area, byte blue)
    {
        var pixels = new byte[CapturedFrame.ByteCount(area)];
        for (int i = 0; i < pixels.Length; i += 4) pixels[i] = blue;
        return new(area, pixels);
    }

    private static void CheckPixels(BitmapSource image, byte blue)
    {
        var pixels = new int[image.PixelWidth * image.PixelHeight];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        Assert.True(pixels.All(pixel => (pixel & 0xffffff) == blue));
    }

    private static OverlayWindow[] Overlays() => PresentationSource.CurrentSources.Cast<PresentationSource>()
        .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher).Select(s => s.RootVisual).OfType<OverlayWindow>().ToArray();

    private static TextBlock Message(OverlayWindow window) => ((Grid)window.Content).Children.OfType<TextBlock>().Single();

    private static void Press(OverlayWindow window, Key key)
    {
        var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        window.RaiseEvent(input);
        Assert.True(input.Handled);
    }
}
