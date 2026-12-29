using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class CaptureDialogVisibilityTests(ITestOutputHelper log)
{
    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    private void CheckEditor(EditorWindow editor, nint pin)
    {
        var handle = new WindowInteropHelper(editor).Handle;
        var stack = PinDesktop.Stack();
        var bounds = PinDesktop.Bounds(handle)!.Value;
        var overlap = bounds.Intersect(PinDesktop.Bounds(pin)!.Value).Area;
        bool visible = IsWindowVisible(pin);
        bool enabled = IsWindowEnabled(handle);
        string observation = $"Pin visible={visible}, enabled={IsWindowEnabled(pin)}, z={stack[pin]}. " +
            $"Editor enabled={enabled}, z={stack[handle]}. Overlap={overlap}/{bounds.Area} pixels.";
        log.WriteLine(observation);
        Assert.True(IsWindowVisible(handle) && enabled && editor.IsEnabled && !bounds.IsEmpty, observation);
        Assert.False(editor.Topmost);
        Assert.False(visible && stack[pin] < stack[handle] && overlap > 0, observation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SavePickerSuspendsOnlyVisibleTopmostPins(bool stop) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var point = NativeDesktop.CursorPosition();
            var image = new Whiteboard(96, 64, false).Create();
            var normal = pins.Add(image, point);
            normal.Topmost = false;
            var pin = pins.Add(image, point);
            pin.WindowState = WindowState.Maximized;
            bool visited = false;
            CaptureController? controller = null;
            controller = new CaptureController(pins, (_, error) => throw error)
            {
                ShowSaveDialog = _ =>
                {
                    visited = true;
                    Assert.True(normal.IsVisible);
                    Assert.False(pin.IsVisible);
                    if (stop) controller!.Stop();
                    return false;
                }
            };
            var selection = new Selection(new(0, 0, 96, 64), point, CaptureAction.Save);
            var result = controller.Output(selection, image, default);
            Assert.True(result.IsCompletedSuccessfully, result.Exception?.Message);
            Assert.True(visited);
            Assert.False(result.GetAwaiter().GetResult());
            Assert.True(normal.IsVisible);
            Assert.Equal(!stop, pin.IsVisible);
            Assert.Equal(WindowState.Maximized, pin.WindowState);
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData("edit")]
    [InlineData("active-pin")]
    [InlineData("pin")]
    [InlineData("cancel")]
    [InlineData("error")]
    public Task DeliveryKeepsEditorAccessibleAndRestoresOnlySurvivingPins(string path) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        int saves = 0;
        var field = new TextBox();
        var owner = new Window { Width = 180, Height = 100, Content = field };
        var controller = new CaptureController(pins, (_, error) => throw error)
        {
            ShowSaveDialog = _ =>
            {
                saves++;
                if (path == "error") throw new IOException();
                return false;
            }
        };
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        bool timedOut = false;
        watchdog.Tick += (_, _) => { timedOut = true; controller.Stop(); };
        try
        {
            var point = NativeDesktop.CursorPosition();
            var image = new Whiteboard(96, 64, false).Create();
            var hidden = pins.Add(image, point);
            hidden.Hide();
            var removed = pins.Add(image, point);
            var sibling = pins.Add(image, point);
            var pin = pins.Add(image, point);
            pin.Background = Brushes.Black; // The same opaque background as the pin menu.
            Assert.Equal(1.0, pin.Opacity);
            pin.WindowState = WindowState.Maximized;
            if (path != "active-pin")
            {
                owner.Show();
                Assert.True(owner.Activate());
                Assert.True(field.Focus());
            }
            bool wasActive = pin.IsActive;
            var handle = new WindowInteropHelper(pin).Handle;
            var peer = new WindowInteropHelper(sibling).Handle;
            var stack = PinDesktop.Stack();
            var bounds = PinDesktop.Bounds(handle)!.Value;
            Assert.True(pin.Topmost && IsWindowVisible(handle));

            bool activated = false;
            var dispatcher = pin.Dispatcher;
            var visit = dispatcher.InvokeAsync(() =>
            {
                bool finishing = false;
                try
                {
                    var editor = PresentationSource.CurrentSources.OfType<HwndSource>()
                        .Where(s => s.Dispatcher == dispatcher).Select(s => s.RootVisual)
                        .OfType<EditorWindow>().Single(e => e.IsVisible);
                    CheckEditor(editor, handle);
                    pin.Activated += (_, _) => activated = true;
                    removed.Close();
                    if (path == "pin")
                    {
                        editor.PinCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        finishing = true;
                    }
                    if (path == "edit")
                    {
                        var child = new Window { Owner = editor, Width = 160, Height = 90 };
                        dispatcher.InvokeAsync(child.Close, DispatcherPriority.ApplicationIdle);
                        controller.ShowDialog(child);
                        CheckEditor(editor, handle);
                    }
                }
                finally { if (!finishing) controller.Cancel(); }
            }, DispatcherPriority.ApplicationIdle);

            watchdog.Start();
            var action = path is "cancel" or "error" ? CaptureAction.Save : CaptureAction.Edit;
            var delivery = controller.Deliver(new Selection(new(0, 0, 96, 64), point, action), image, default);
            Assert.False(timedOut);
            Assert.True(visit.Task.IsCompletedSuccessfully, visit.Task.Exception?.Message);
            Assert.True(delivery.IsCompletedSuccessfully, delivery.Exception?.Message);
            Assert.Equal(action == CaptureAction.Edit ? 0 : 1, saves);
            Assert.False(hidden.IsVisible);
            Assert.DoesNotContain(pins.Entries(), item => item.Id == removed.Id);
            Assert.True(pin.IsVisible && sibling.IsVisible && pin.Topmost && IsWindowEnabled(handle));
            Assert.False(pin.ShowActivated);
            log.WriteLine($"Pin active before={wasActive}, after={pin.IsActive}, activated={activated}, owner focused={field.IsKeyboardFocused}.");
            Assert.Equal(WindowState.Maximized, pin.WindowState);
            Assert.Equal(bounds, PinDesktop.Bounds(handle));
            var restored = PinDesktop.Stack();
            Assert.Equal(stack[handle] < stack[peer], restored[handle] < restored[peer]);
            if (path == "pin")
            {
                var added = PresentationSource.CurrentSources.OfType<HwndSource>()
                    .Where(s => s.Dispatcher == dispatcher).Select(s => s.RootVisual)
                    .OfType<PinWindow>().Single(p => p.IsVisible && p != pin && p != sibling);
                int front = restored[new WindowInteropHelper(added).Handle];
                log.WriteLine($"New pin z={front}, maximized z={restored[handle]}, sibling z={restored[peer]}.");
                Assert.True(front < restored[handle] && front < restored[peer]);
            }
            if (owner.IsVisible)
            {
                Assert.False(activated);
                Assert.True(owner.IsActive && field.IsKeyboardFocused);
            }
            else Assert.False(activated && !wasActive);
        }
        finally
        {
            watchdog.Stop();
            pins.CloseAll();
            owner.Close();
        }
    });
}
