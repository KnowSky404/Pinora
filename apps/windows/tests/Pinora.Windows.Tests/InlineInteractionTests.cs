using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using Pinora.App;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;
using Forms = System.Windows.Forms;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class InlineInteractionTests
{
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);

    [Fact]
    public Task CancelDuringSplitCropCannotAttachAnEditorAfterDisposal() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        CapturedFrame Screen(int x) => new(new(x, work.Y, 640, 340), new byte[640 * 340 * 4]);
        CapturedFrame[] frames = [Screen(work.X), Screen(work.X + 640)];
        var point = new PixelPoint(work.X + 40, work.Y + 40);
        using var session = new SelectionSession(frames, frames.Select(FrameBitmap.Create).ToArray(), cursorPosition: () => point);
        var result = session.Interact(Stopwatch.GetTimestamp());
        var area = new PixelRect(work.X + 1, work.Y, 800, 340);
        Assert.True(session.Resize(area));
        int editors = 0;
        var start = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
        {
            var task = session.BeginAnnotation(new(area, point, CaptureAction.Edit), (_, _) =>
            {
                editors++;
                throw new InvalidOperationException();
            });
            session.Cancel();
            session.Dispose();
            return task;
        }).Task.Unwrap();
        var timeout = Stopwatch.StartNew();
        while (!start.IsCompleted && timeout.Elapsed.TotalSeconds < 5) Pump();
        Assert.True(start.IsCompletedSuccessfully);
        Assert.True(result.IsCompletedSuccessfully);
        Assert.Null(result.GetAwaiter().GetResult());
        Assert.Equal(0, editors);
        Assert.Empty(session.Frames);
    });

    [Fact]
    public Task OccupiedShortcutRecoversWithoutRestart() => StaThread.Run(() =>
    {
        var key = CaptureShortcut.Parse("Ctrl+Alt+F21");
        using var owner = new HotkeyWindow(() => {}, () => {}, key);
        using var waiting = new HotkeyWindow(() => {}, () => {}, key);
        Assert.Equal(0, owner.RegistrationError);
        Assert.NotEqual(0, waiting.RegistrationError);
        int restored = 0;
        waiting.Restored += () => restored++;
        Assert.False(waiting.TryRegister());
        owner.Dispose();
        Assert.True(waiting.TryRegister());
        Assert.True(waiting.TryRegister());
        Assert.Equal(1, restored);
        Assert.Equal(0, waiting.RegistrationError);
        waiting.Dispose();
        Assert.False(waiting.TryRegister());
    });

    [Fact]
    public Task LargeCapturePinsAtTheSelectionEvenWhenEndpointIsBottomRight() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var area = new PixelRect(work.X + 32, work.Y + 48, work.Width * 4 / 5, 160);
        var pins = new PinWindows();
        try
        {
            var pin = pins.Add(new Whiteboard(area.Width, area.Height, false).Create(),
                new PixelPoint(area.Right - 1, area.Bottom - 1), captureBounds: area);
            Pump();
            Assert.Equal(area, PinDesktop.Bounds(new WindowInteropHelper(pin).Handle));
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EditingStaysOnOverlaysAndCanReturnOrExport(bool split) => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var box = new PixelRect(work.X, work.Y, 640, 340);
        CapturedFrame Frame(int x)
        {
            var pixels = new byte[640 * 340 * 4];
            Array.Fill(pixels, (byte)255);
            return new(new(x, work.Y, 640, 340), pixels);
        }
        CapturedFrame[] frames = split ? [Frame(work.X), Frame(work.X + 640)] : [Frame(work.X)];
        var area = split ? box with { Width = 800 } : box;
        var samplePoint = new PixelPoint(work.X + 40, work.Y + 40);
        using var session = new SelectionSession(frames, frames.Select(FrameBitmap.Create).ToArray(),
            cursorPosition: () => samplePoint, preferences: new() { StartWithLoupe = true });
        EditorWindow? editor = null;
        BitmapSource? result = null;
        session.CreateEditor = (_, image) =>
        {
            editor = new EditorWindow(image, (action, rendered, _) => session.WithoutOverlays(() =>
            {
                if (action != CaptureAction.Copy) return Task.FromResult(false);
                result = rendered;
                return Task.FromResult(true);
            }));
            editor.Commands.Children.Insert(0, new Border { Visibility = Visibility.Collapsed });
            return editor;
        };
        var selected = session.Interact(Stopwatch.GetTimestamp());
        Pump();
        Assert.True(session.Resize(area));
        var dispatcher = Dispatcher.CurrentDispatcher;
        var overlays = PresentationSource.CurrentSources.Cast<PresentationSource>()
            .Where(s => s.Dispatcher == dispatcher).Select(s => s.RootVisual).OfType<OverlayWindow>().ToArray();
        var owner = overlays.Single(w => w.Display == box);
        static IEnumerable<Button> FindButtons(DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                if (child is Button button) yield return button;
                foreach (var nested in FindButtons(child)) yield return nested;
            }
        }
        Button[] toggles = overlays.Select(overlay => FindButtons(overlay)
            .Single(button => AutomationProperties.GetName(button) == $"{Ui.LoupeOn} (M)")).ToArray();
        Assert.Equal(samplePoint, session.ProbePoint);
        void AssertLoupeOff()
        {
            Assert.Null(session.ProbePoint);
            Assert.All(toggles, button => Assert.Equal($"{Ui.LoupeOff} (M)", AutomationProperties.GetName(button)));
        }
        void Until(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition() && !selected.IsFaulted && watch.Elapsed.TotalSeconds < 8) Pump();
            if (selected.IsFaulted) throw selected.Exception!;
            Assert.True(condition());
        }
        void Open()
        {
            editor = null;
            dispatcher.InvokeAsync(() => owner.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(owner)!, 0, Key.E) { RoutedEvent = Keyboard.PreviewKeyDownEvent }));
            Until(() => editor != null);
            Assert.Equal(nint.Zero, new WindowInteropHelper(editor!).Handle);
            Assert.Same(owner, Window.GetWindow(editor!.Commands));
            Assert.Same(owner, Window.GetWindow(editor.CopyCommand));
            Assert.Equal(Visibility.Collapsed, editor.Status.Visibility);
            var polyline = editor.ToolButton(MarkTool.Polyline);
            Assert.Equal("AnnotationToolPolyline", AutomationProperties.GetAutomationId(polyline));
            Assert.Contains('\n', Assert.IsType<string>(polyline.ToolTip));
            Assert.All(overlays, overlay =>
                Assert.Single(((Grid)overlay.Content).Children.OfType<Canvas>()
                    .SelectMany(c => c.Children.OfType<AnnotationSurface>())));
        }
        Open();
        AssertLoupeOff();
        var select = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(owner)!, 0, Key.V)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        owner.RaiseEvent(select);
        Assert.True(select.Handled);
        Assert.True(editor!.ToolButton(MarkTool.Select).IsChecked);
        editor.ToolButton(MarkTool.Text).IsChecked = true;
        Assert.Contains(Ui.PlaceText, Assert.IsType<string>(editor.ToolButton(MarkTool.Text).ToolTip));
        Assert.True(editor.FontPixels.IsVisible);
        Assert.False(editor.Pattern.IsVisible);
        Assert.True(editor.Angle.IsVisible);
        editor.ToolButton(MarkTool.Arrow).IsChecked = true;
        void Toggle() => owner.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(owner)!, 0, Key.E) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Toggle();
        Assert.Equal(Visibility.Collapsed, editor!.HeaderScroll.Visibility);
        Assert.False(editor.ActiveToolHint.IsVisible);
        Toggle();
        Assert.Equal(Visibility.Visible, editor.HeaderScroll.Visibility);
        Assert.Equal(Visibility.Visible, editor.Options.Visibility);
        Assert.False(editor.ActiveToolHint.IsVisible);
        var palette = Assert.IsType<WrapPanel>(editor.DrawingOptions.Children[0]);
        Assert.Equal(6, palette.Children.Count);
        ((Button)palette.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(2, editor.ColorsList.SelectedIndex);
        editor.ToolButton(MarkTool.Blur).IsChecked = true;
        Assert.Equal(Visibility.Collapsed, palette.Visibility);
        editor.ToolButton(MarkTool.Arrow).IsChecked = true;
        Assert.Equal(2, editor.ColorsList.SelectedIndex);
        editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(Visibility.Collapsed, editor.Options.Visibility);
        Assert.Equal(Visibility.Visible, editor.ExportOptions.Visibility);
        Assert.False(session.Resize(area with { Width = 120 }));
        editor.CancelCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(selected.IsCompleted);
        AssertLoupeOff();
        owner.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(owner)!, 0, Key.M)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Assert.Equal(samplePoint, session.ProbePoint);
        Assert.All(toggles, button => Assert.Equal($"{Ui.LoupeOn} (M)", AutomationProperties.GetName(button)));
        Open();
        editor!.ReadCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(owner.IsVisible);
        var layer = editor.Layer;
        layer.Add(MarkTool.Redact, layer.Create(MarkTool.Redact, [new(10,10),new(40,40)], Brushes.Red, 2, ""));
        dispatcher.InvokeAsync(() => editor.CopyCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        Until(() => selected.IsCompleted);
        Assert.True(selected.IsCompletedSuccessfully);
        Assert.Equal(area, session.EditedBounds);
        Assert.NotNull(result);
        Assert.Equal(area.Width, result.PixelWidth);
        var pixel = new byte[4];
        result.CopyPixels(new Int32Rect(20,20,1,1), pixel, 4, 0);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);
        result.CopyPixels(new Int32Rect(50,50,1,1), pixel, 4, 0);
        Assert.Equal(255, pixel[2]);
    });

    [Fact]
    public Task TrayDoubleClickOpensSettingsOnlyForLeftButton() => StaThread.Run(() =>
    {
        int opened = 0, captures = 0;
        using var tray = new TrayIcon(() => captures++, () => {}, 0, settings: () => opened++);
        tray.DoubleClick(Forms.MouseButtons.Right);
        Assert.Equal(0, opened);
        tray.DoubleClick(Forms.MouseButtons.Left);
        Assert.Equal(1, opened);
        Assert.Equal(0, captures);
        tray.SetTheme(true);
        tray.Menu.Show(20, 20);
        Pump();
        Assert.False(tray.Menu.ShowImageMargin);
        Assert.All(tray.Menu.Items.OfType<Forms.ToolStripMenuItem>(), item => Assert.Null(item.Image));
        tray.Menu.Close();
    });

    [Fact]
    public Task OnlyShiftTogglesAWholePinAndNeverRevealsACrop() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var source = new Whiteboard(320, 180, false).Create();
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            Pump();
            Assert.False(pin.ImageDoubleClick(ModifierKeys.Control | ModifierKeys.Shift));
            Assert.True(pin.ImageDoubleClick(ModifierKeys.Shift));
            Assert.Contains(Ui.ThumbnailLabel, pin.Title);
            Assert.True(pin.ImageDoubleClick(ModifierKeys.Shift));
            Assert.DoesNotContain(Ui.ThumbnailLabel, pin.Title);
            var probe = pin.ContextMenu!.Items.OfType<MenuItem>().SelectMany(menu => menu.Items.OfType<MenuItem>())
                .Single(item => Equals(item.Header, Ui.MagnifierM));
            probe.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.False(pin.ImageDoubleClick(ModifierKeys.Shift));
            probe.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            pin.ShowThumbnail(PinRegion.Extract(source, new(0, 0, 40, 30)));
            Assert.False(pin.ImageDoubleClick(ModifierKeys.Shift));
            Assert.Contains(Ui.ThumbnailLabel, pin.Title);
            Assert.True(pin.IsVisible);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task WheelResizesPinAndDoubleClickClosesIt() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var pin = pins.Add(new Whiteboard(240, 140, false).Create(), NativeDesktop.CursorPosition());
            Pump();
            var root = (Grid)pin.Content;
            var viewport = (ScrollViewer)((Grid)root.Children[0]).Children[0];
            var border = (System.Windows.Shapes.Rectangle)root.Children[1];
            double width = border.Width;
            Assert.Equal(1, border.StrokeThickness * VisualTreeHelper.GetDpi(pin).DpiScaleX, 5);
            pin.Wheel(-120, ModifierKeys.None, new Point(20, 20));
            Pump();
            Assert.True(border.Width < width);
            Assert.InRange(Math.Abs(border.Width - pin.ActualWidth), 0, 2);
            viewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Control.PreviewMouseDoubleClickEvent, Source = viewport.Content });
            Assert.Empty(pins.Entries());
        }
        finally { pins.CloseAll(); }
    });
}
