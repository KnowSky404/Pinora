using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class RecentOcrReturnTests
{
    private sealed record Read(BitmapSource Image, bool Scan, Action<string> Translate, OcrWindow Window,
        TaskCompletionSource<Recognition> Reply, Task Request)
    {
        internal void Complete(string value)
        {
            Reply.SetResult(new(value, null, []));
            StaThread.Until(() => Request.IsCompleted);
            Assert.True(Request.IsCompletedSuccessfully);
            Assert.Equal(value, Window.Output);
        }
    }

    private static CaptureController Controller(PinWindows pins, List<Read> reads,
        AutoHistory? cache = null, Action<string>? notice = null)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        return new CaptureController(pins, (_, error) => throw error, notice, cache: cache)
        {
            CreateOcr = (image, scan, translate) =>
            {
                var reader = new OcrWindow(image, scan, translate);
                var reply = new TaskCompletionSource<Recognition>(TaskCreationOptions.RunContinuationsAsynchronously);
                // Hold this request through Loaded so no real decoder is started.
                var request = reader.Recognize(_ => reply.Task);
                reads.Add(new(image, scan, translate, reader, reply, request));
                return reader;
            }
        };
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static Button Translate(OcrWindow reader) => ((DockPanel)reader.Content)
        .Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Single(b => Equals(b.Content, Ui.TranslateDialog));

    private static void Visit<T>(CaptureController controller, Action open, Action<T> inspect) where T : Window
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        bool expired = false;
        timeout.Tick += (_, _) => { expired = true; controller.Cancel(); };
        var visit = dispatcher.InvokeAsync(() =>
        {
            var window = PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Where(source => source.Dispatcher == dispatcher).Select(source => source.RootVisual)
                .OfType<T>().Single(w => w.IsVisible);
            try { inspect(window); }
            finally { if (window.IsVisible) window.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        timeout.Start();
        try { open(); }
        finally { timeout.Stop(); }
        Assert.False(expired);
        Assert.True(visit.Task.IsCompletedSuccessfully, visit.Task.Exception?.ToString());
    }

    [Fact]
    public Task RepeatedReadsKeepTheSameGalleryAndDoNotShareResults() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        var reads = new List<Read>();
        var controller = Controller(pins, reads);
        var history = controller.Recent;
        history.Configure(true, 10);
        RecentImage Item(bool transparent, bool star) => new(new Whiteboard(1400, 1800, transparent).Create(), DateTime.Today)
            { Name = "sample", Starred = star };
        var first = Item(false, true);
        var second = Item(true, true);
        RecentImage[] original = [first, Item(false, false), second];
        history.Restore(original);
        long revision = history.Revision, pixels = history.Pixels;
        var pin = pins.Add(new Whiteboard(96, 64, false).Create(), NativeDesktop.CursorPosition());
        try
        {
            Visit<RecentWindow>(controller, () => controller.BrowseRecent(), gallery =>
            {
                Assert.False(pin.IsVisible);
                gallery.Width = 640;
                gallery.Height = 510;
                gallery.Query.Text = "sample";
                gallery.Shape.SelectedIndex = (int)RecentShape.Portrait;
                gallery.StarredOnly.IsChecked = true;
                Click(gallery.StarredOnly);
                gallery.Sort.SelectedIndex = (int)RecentSort.Oldest;
                var rows = gallery.List.ItemsSource;
                Assert.Equal(new[] { second, first }, gallery.List.Items.Cast<RecentImage>());
                gallery.List.SelectAll();
                Click(gallery.Ocr);
                Assert.Empty(reads);
                gallery.List.UnselectAll();
                Click(gallery.Ocr);
                Assert.Empty(reads);
                gallery.List.SelectedItem = first;
                gallery.EntryName.Text = "draft name";
                gallery.Actual.IsChecked = true;
                Click(gallery.Actual);
                StaThread.Until(() => gallery.Viewport.ScrollableHeight > 80 && gallery.Viewport.ScrollableWidth > 80);
                gallery.Viewport.ScrollToHorizontalOffset(42);
                gallery.Viewport.ScrollToVerticalOffset(72);
                StaThread.Until(() => gallery.Viewport.VerticalOffset > 0 && gallery.Viewport.HorizontalOffset > 0);
                var offset = (gallery.Viewport.HorizontalOffset, gallery.Viewport.VerticalOffset);
                Assert.True(gallery.EntryName.Focus());
                gallery.EntryName.Select(0, 5);

                void ReadSelected(RecentImage item, Action<Read> inspect)
                {
                    int count = reads.Count;
                    Visit<OcrWindow>(controller, () => Click(gallery.Ocr), reader =>
                    {
                        var current = reads[count];
                        Assert.Same(reader, current.Window);
                        Assert.Same(gallery, reader.Owner);
                        Assert.Same(item.Image, current.Image);
                        Assert.False(current.Scan);
                        Assert.Empty(reader.Output);
                        Assert.False(Translate(reader).IsEnabled);
                        Assert.True(gallery.IsVisible);
                        Assert.False(pin.IsVisible);
                        Click(gallery.Ocr);
                        Assert.Equal(count + 1, reads.Count);
                        inspect(current);
                    });
                    Assert.True(gallery.IsVisible);
                    Assert.Empty(gallery.OwnedWindows.Cast<Window>());
                    Assert.False(pin.IsVisible);
                    Assert.Null(gallery.Choice);
                    Assert.Null(gallery.Batch);
                    Assert.Same(rows, gallery.List.ItemsSource);
                    Assert.Same(item, gallery.List.SelectedItem);
                    Assert.Same(item.Image, gallery.Preview.Source);
                    Assert.Equal(revision, history.Revision);
                }

                ReadSelected(first, read => read.Complete("first"));
                Assert.Same(gallery.EntryName, Keyboard.FocusedElement);
                Assert.Equal("draft name", gallery.EntryName.Text);
                Assert.Equal("draft", gallery.EntryName.SelectedText);
                Assert.True(gallery.Actual.IsChecked);
                Assert.Equal(offset, (gallery.Viewport.HorizontalOffset, gallery.Viewport.VerticalOffset));
                Assert.Equal("sample", gallery.Query.Text);
                Assert.Equal((int)RecentShape.Portrait, gallery.Shape.SelectedIndex);
                Assert.True(gallery.StarredOnly.IsChecked);
                Assert.Equal((int)RecentSort.Oldest, gallery.Sort.SelectedIndex);
                gallery.List.SelectedItem = second;
                Assert.True(gallery.Ocr.Focus());
                ReadSelected(second, read =>
                {
                    read.Complete("");
                    Assert.False(Translate(read.Window).IsEnabled);
                });
                Assert.Same(gallery.Ocr, Keyboard.FocusedElement);
                ReadSelected(second, read =>
                {
                    Click(read.Window.StopRequest);
                    StaThread.Until(() => read.Request.IsCompleted);
                    Assert.Empty(read.Window.Output);
                    Assert.True(read.Window.IsVisible);
                });
                ReadSelected(second, read =>
                {
                    reads[2].Reply.SetResult(new("late", null, []));
                    reads[0].Translate("stale");
                    read.Complete("second");
                    Assert.True(Translate(read.Window).IsEnabled);
                });
                Assert.Equal(4, reads.Select(read => read.Window).Distinct().Count());
            });
            Assert.True(pin.IsVisible);
            Assert.Equal(pixels, history.Pixels);
            Assert.Equal(revision, history.Revision);
            Assert.Equal(original, history.Entries);
            Assert.Equal("sample", first.Name);
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData("close")]
    [InlineData("cancel")]
    [InlineData("stop")]
    public Task TranslationClosesOneLevelOrUnwindsTheWholeSession(string mode) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        var reads = new List<Read>();
        var controller = Controller(pins, reads);
        var image = new Whiteboard(120, 80, false).Create();
        controller.Recent.Configure(true, 1);
        Assert.True(controller.Recent.Remember(image));
        var pin = pins.Add(image, NativeDesktop.CursorPosition());
        try
        {
            Visit<RecentWindow>(controller, () => controller.BrowseRecent(), gallery =>
            {
                Visit<OcrWindow>(controller, () => Click(gallery.Ocr), reader =>
                {
                    Assert.Single(reads).Complete("selected text");
                    Visit<TranslationWindow>(controller, () => Click(Translate(reader)), translation =>
                    {
                        Assert.Same(reader, translation.Owner);
                        Assert.Equal("selected text", translation.Input.Text);
                        Assert.False(pin.IsVisible);
                        if (mode == "stop") controller.Stop();
                        else if (mode == "cancel") controller.Cancel();
                        else translation.Close();
                        Assert.False(translation.IsVisible);
                    });
                    Assert.Equal(mode == "close", reader.IsVisible);
                    Assert.False(pin.IsVisible);
                });
                Assert.Equal(mode == "close", gallery.IsVisible);
                Assert.False(pin.IsVisible);
                Assert.Null(gallery.Choice);
            });
            Assert.Equal(mode != "stop", pin.IsVisible);
            Assert.Equal(mode != "stop", controller.Recent.Enabled);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task TrayExitWaitsForTheRealGallerySessionToEnd() => StaThread.Run(() =>
    {
        // An empty, unique test slot keeps startup independent from the user's history.
        var cache = new AutoHistory(new WindowsSecret("gallery exit test", new Uri($"https://example.invalid/{Guid.NewGuid():N}")));
        Assert.Null(cache.Open(default));
        var pins = new PinWindows();
        var reads = new List<Read>();
        var notices = new List<string>();
        var controller = Controller(pins, reads, cache, notices.Add);
        var image = new Whiteboard(120, 80, false).Create();
        controller.Recent.Configure(true, 1);
        Assert.True(controller.Recent.Remember(image));
        var pin = pins.Add(image, NativeDesktop.CursorPosition());
        bool CanExit()
        {
            var exit = controller.PrepareExit(() => throw new InvalidOperationException());
            Assert.True(exit.IsCompletedSuccessfully);
            return exit.GetAwaiter().GetResult();
        }
        try
        {
            Visit<RecentWindow>(controller, controller.ShowRecent, gallery =>
            {
                Visit<OcrWindow>(controller, () => Click(gallery.Ocr), reader =>
                {
                    Assert.True(controller.IsBusy);
                    Assert.False(CanExit());
                    Assert.Single(notices);
                    Assert.True(gallery.IsVisible && reader.IsVisible);
                    Assert.False(pin.IsVisible);
                    Assert.Single(reads).Complete("local text");
                    controller.Cancel();
                    Assert.False(reader.IsVisible);
                });
                Assert.False(gallery.IsVisible);
            });
            Assert.False(controller.IsBusy);
            Assert.True(pin.IsVisible);
            Assert.Same(image, Assert.Single(controller.Recent.Entries).Image);
            Assert.True(CanExit());
            Assert.Single(notices);
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DirectReadAndScanStillUseTheirOriginalModes(bool scan) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        var reads = new List<Read>();
        var controller = Controller(pins, reads);
        controller.Recent.Configure(true, 1);
        var image = new Whiteboard(120, 80, false).Create();
        var choice = new Selection(new(0, 0, 120, 80), default, scan ? CaptureAction.Scan : CaptureAction.Ocr);
        Task<bool>? operation = null;
        Visit<OcrWindow>(controller, () => operation = controller.Output(choice, image, default), reader =>
        {
            var read = Assert.Single(reads);
            Assert.Same(image, read.Image);
            Assert.Equal(scan, read.Scan);
            Assert.Null(reader.Owner);
            read.Complete("direct");
        });
        Assert.NotNull(operation);
        Assert.True(operation.IsCompletedSuccessfully);
        Assert.False(operation.GetAwaiter().GetResult());
        Assert.Empty(controller.Recent.Entries);
    });

    [Theory]
    [InlineData("Copy")]
    [InlineData("Save")]
    [InlineData("Edit")]
    [InlineData("Pin")]
    public Task OtherSingleImageActionsStillReturnAChoice(string action) => StaThread.Run(() =>
    {
        var reads = new List<Read>();
        var controller = Controller(new PinWindows(), reads);
        controller.Recent.Configure(true, 1);
        var image = new Whiteboard(120, 80, false).Create();
        Assert.True(controller.Recent.Remember(image));
        RecentWindow? gallery = null;
        Visit<RecentWindow>(controller, () => gallery = controller.BrowseRecent(), window =>
            Click(Assert.IsType<Button>(window.FindName(action))));
        Assert.NotNull(gallery);
        Assert.NotNull(gallery.Choice);
        Assert.Equal(Enum.Parse<CaptureAction>(action), gallery.Choice.Value.Action);
        Assert.Same(image, gallery.Choice.Value.Item.Image);
        Assert.Empty(reads);
    });
}
