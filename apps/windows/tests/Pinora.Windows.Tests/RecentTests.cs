using System.Windows;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class RecentTests
{
    [Fact]
    public Task SessionIsOptInBoundedAndClearedWhenDisabled() => StaThread.Run(() =>
    {
        var recent = new RecentImages();
        var a = new Whiteboard(10, 20, false).Create();
        var b = new Whiteboard(20, 20, false).Create();
        var c = new Whiteboard(30, 20, false).Create();
        Assert.False(recent.Remember(a));
        Assert.Equal(0, recent.Pixels);
        recent.Configure(true, 2);
        Assert.True(recent.Remember(a));
        Assert.True(recent.Remember(b));
        Assert.True(recent.Remember(a));
        Assert.Equal(600, recent.Pixels);
        Assert.True(recent.Remember(c));
        Assert.Equal(800, recent.Pixels);
        Assert.Same(a, recent.Entries[1].Image);
        recent.Configure(true, 1);
        Assert.Same(c, Assert.Single(recent.Entries).Image);
        Assert.Equal(600, recent.Pixels);
        recent.Configure(false, 10);
        Assert.Empty(recent.Entries);
        Assert.Equal(0, recent.Pixels);
    });

    [Fact]
    public Task ReopenAPinAndRemoveHistoryIndependently() => StaThread.Run(() =>
    {
        PinWindows pins = new();
        var controller = new CaptureController(pins, (_, error) => throw error);
        var image = new Whiteboard(20, 10, false).Create();
        var pin = new Selection(new(0, 0, 20, 10), new(0, 0), CaptureAction.Pin);
        try
        {
            controller.Recent.Configure(true, 10);
            var output = controller.Output(pin, image, default);
            Assert.True(output.IsCompletedSuccessfully);
            pins.CloseAll();
            Assert.Same(image, Assert.Single(controller.Recent.Entries).Image);
            var gallery = new RecentWindow(controller.Recent);
            gallery.Loaded += (_, _) => gallery.Dispatcher.InvokeAsync(() =>
                gallery.Pin.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)));
            controller.ShowDialog(gallery);
            Assert.NotNull(gallery.Choice);
            Assert.Same(image, gallery.Choice.Value.Item.Image);
            Assert.Equal(CaptureAction.Pin, gallery.Choice.Value.Action);
            Assert.True(controller.Output(pin, image, default).IsCompletedSuccessfully);
            var remove = new RecentWindow(controller.Recent);
            remove.Show();
            remove.Remove.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Assert.Empty(controller.Recent.Entries);
            Assert.Null(remove.Preview.Source);
            remove.Close();
            Assert.Single(pins.HideForCapture());
            controller.Recent.Remember(image);
            controller.Stop();
            Assert.Empty(controller.Recent.Entries);
            Assert.False(controller.Recent.Enabled);
        }
        finally
        {
            pins.CloseAll();
        }
    });
}
