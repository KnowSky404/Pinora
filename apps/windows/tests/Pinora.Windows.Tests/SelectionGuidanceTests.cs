using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class SelectionGuidanceTests
{
    private static CapturedFrame Frame(PixelRect bounds) => new(bounds, new byte[CapturedFrame.ByteCount(bounds)]);

    private static OverlayWindow[] Overlays() => PresentationSource.CurrentSources.Cast<PresentationSource>()
        .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher)
        .Select(s => s.RootVisual).OfType<OverlayWindow>().ToArray();

    private static SelectionSurface Surface(OverlayWindow overlay) =>
        ((Grid)overlay.Content).Children.OfType<SelectionSurface>().Single();

    private static string Label(OverlayWindow overlay) => Surface(overlay).LabelText(VisualTreeHelper.GetDpi(overlay));

    private static void Press(UIElement target, Key key) =>
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    private static void Release(OverlayWindow target) =>
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 1, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

    private static void Pump(OverlayWindow window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", false)]
    [InlineData("en-US", true)]
    public Task SameBoxFollowsTheActualEnterTargetEvenInOverflow(string language, bool edit) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var frame = Frame(new(work.X, work.Y, 900, 520));
        var box = new PixelRect(work.X + 12, work.Y, 240, 80);
        var settings = new CapturePreferences(null, CustomShortcut: "Ctrl+Enter", PinBinding: "Ctrl+KeyC") { EditOnDone = edit };
        using var session = new SelectionSession([frame], [FrameBitmap.Create(frame)], preferences: settings,
            targets: [new(1, 1, box)], cursorPosition: () => new(box.X + 20, box.Y + 30));
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = Assert.Single(Overlays());
        overlay.Width = 430;
        Pump(overlay);
        const string size = "240 × 80 px";
        string hover = Ui.Chinese ? "单击选窗口 · 拖动框选" : "Click to select window · Drag for a region";
        Assert.StartsWith(size, Label(overlay));
        Assert.EndsWith(hover, Label(overlay));
        var peer = Assert.IsAssignableFrom<WindowAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(overlay));
        Assert.Equal(hover, peer.GetHelpText());
        // Every monitor sees the same physical box. A monitor with no visible part has no window action.
        overlay.PreviewWindow(box with { X = overlay.Display.Right });
        Assert.Empty(Label(overlay));
        Assert.Empty(peer.GetHelpText());
        overlay.PreviewWindow(box);
        Assert.Equal(hover, peer.GetHelpText());
        session.Press(overlay, false);
        Assert.DoesNotContain(hover, Label(overlay));
        Assert.Empty(peer.GetHelpText());
        Release(overlay);
        Pump(overlay);
        string hint = edit
            ? (Ui.Chinese ? "Enter 标注 · C 复制" : "Enter to annotate · C to copy")
            : (Ui.Chinese ? "Enter 复制 · E 标注" : "Enter to copy · E to annotate");
        string selected = Label(overlay);
        Assert.StartsWith(size, selected);
        Assert.EndsWith(hint, selected);
        Assert.Equal(hint, peer.GetHelpText());
        var initial = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
        var toolbar = ((Grid)overlay.Content).Children.OfType<Canvas>()
            .SelectMany(panel => panel.Children.OfType<Border>()).Single();
        var strip = ((StackPanel)((ScrollViewer)toolbar.Child).Content).Children.OfType<ToolbarStrip>().Single();
        if (edit) Assert.Same(strip, initial);
        else Assert.Equal("CaptureCopy", AutomationProperties.GetAutomationId(initial));
        var position = toolbar.TranslatePoint(new Point(), overlay);
        Assert.False(Surface(overlay).LabelBounds(VisualTreeHelper.GetDpi(overlay))
            .Intersects(new(position.X, position.Y, toolbar.ActualWidth, toolbar.ActualHeight)));

        var more = strip.Children.OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "CaptureMore");
        if (!edit)
        {
            Assert.True(initial.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Assert.Equal(size, Label(overlay));
            Assert.True(initial.Focus());
        }
        more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(overlay);
        Assert.True(overlay.MoreMenu.IsOpen);
        Assert.Equal(size, Label(overlay));
        Assert.Empty(peer.GetHelpText());
        overlay.CaptureEscape(false);
        Pump(overlay);
        Assert.Equal(size, Label(overlay));
        Assert.True(initial.Focus());
        Assert.Equal(selected, Label(overlay));
        Assert.Equal(hint, peer.GetHelpText());
        Press(overlay, Key.G);
        Assert.True(overlay.EditingSize);
        Assert.Equal(size, Label(overlay));
        Press(overlay, Key.Escape);
        Pump(overlay);
        Assert.Equal(selected, Label(overlay));
        Assert.False(result.IsCompleted);
        Press(overlay, Key.Enter);
        Assert.True(result.IsCompletedSuccessfully);
        var selection = result.GetAwaiter().GetResult();
        Assert.Equal(box, selection?.Bounds);
        Assert.Equal(edit ? CaptureAction.Edit : CaptureAction.Copy, selection?.Action);
    });

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task HoverRequiresAnAvailableLiveWindow(bool smart, bool target) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var box = new PixelRect(work.X, work.Y, 820, 420);
        var live = Frame(box);
        var memory = new SelectionMemory();
        using var session = new SelectionSession([live], [FrameBitmap.Create(live)], memory: memory,
            preferences: new() { SmartWindowSelection = smart }, targets: target ? [new(1, 1, box)] : [],
            cursorPosition: () => new(box.X + 25, box.Y + 25));
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = Assert.Single(Overlays());
        string initial = Label(overlay);
        if (smart && target) Assert.Contains(Ui.Chinese ? "单击选窗口" : "Click to select window", initial);
        else Assert.Empty(initial);
        Press(overlay, Key.M);
        Assert.Empty(Label(overlay));
        Press(overlay, Key.M);
        Assert.Equal(initial, Label(overlay));
        CapturedFrame[] replay = [Frame(box)];
        Assert.True(memory.Remember(replay));
        Press(overlay, Key.F7);
        Assert.DoesNotContain(Ui.Chinese ? "单击" : "Click", Label(overlay));
        StaThread.Until(() => session.Frames == replay);
        Assert.Empty(Label(overlay));
        Assert.False(result.IsCompleted);
    });

    [Fact]
    public Task OnlyTheActionDisplayOffersKeysAndAnnotationSuspendsThem() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var left = new PixelRect(work.X, work.Y, 650, 420);
        var right = left with { X = left.Right };
        CapturedFrame[] frames = [Frame(left), Frame(right)];
        var cursor = new PixelPoint(left.Right - 80, left.Y + 100);
        using var session = new SelectionSession(frames, frames.Select(FrameBitmap.Create).ToArray(),
            cursorPosition: () => cursor);
        var result = session.Interact(Stopwatch.GetTimestamp());
        var windows = Overlays();
        var first = windows.Single(w => w.Display == left);
        var host = windows.Single(w => w.Display == right);
        session.Press(first, false);
        cursor = new(right.X + 79, right.Y + 199);
        Release(first);
        Pump(host);
        Assert.Equal("160 × 100 px", Label(first));
        Assert.Contains("Enter", Label(host));
        Assert.Empty(AutomationProperties.GetHelpText(first));
        Assert.Contains("Enter", AutomationProperties.GetHelpText(host));
        EditorWindow? editor = null;
        var pixels = new uint[160 * 100];
        session.CreateEditor = (_, image) =>
        {
            image.CopyPixels(pixels, 160 * 4, 0);
            return editor = new EditorWindow(image, (_, _, _) => throw new InvalidOperationException());
        };
        Press(host, Key.E);
        Assert.DoesNotContain("Enter", Label(host));
        Assert.Empty(AutomationProperties.GetHelpText(host));
        StaThread.Until(() => editor != null);
        Assert.DoesNotContain(pixels, pixel => (pixel & 0xffffff) != 0);
        Assert.Equal(Label(first), Label(host));
        Press(host, Key.Escape);
        Pump(host);
        Assert.Contains("Enter", Label(host));
        Assert.Equal("160 × 100 px", Label(first));
        session.Press(host, false);
        Assert.DoesNotContain("Enter", Label(host));
        Release(host);
        Assert.Contains("Enter", Label(host));

        Assert.True(session.Resize(left with { Height = 10 }));
        Press(first, Key.L);
        var note = ((Grid)first.Content).Children.OfType<TextBlock>().Single();
        Assert.Equal(Ui.ScrollSelectionSize, note.Text);
        Assert.True(note.IsVisible);
        Assert.False(result.IsCompleted);
        first.ShowActions(left with { Width = 10000, Height = 5000 });
        Assert.Equal("10000 × 5000 px", Label(first));
        Assert.Equal(Ui.ScrollSelectionSize, note.Text);
    });

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public Task MeasuredLabelReservesToolbarAndFallsBackToFullDimensions(double scale) => StaThread.Run(() =>
    {
        var dpi = new DpiScale(scale, scale);
        var display = new PixelRect(-1200, -40, 1120, 600);
        var box = new PixelRect(display.X - 90, display.Y, 700, 105);
        var image = FrameBitmap.Create(Frame(display));
        var surface = new SelectionSurface(image, display);
        surface.Update(box, true);
        const string size = "700 × 105 px";
        var small = surface.LabelBounds(dpi);
        surface.SetGuidance("Click to select window · Drag for a region");
        var toolbar = new DipRect(0, box.Height / scale + CaptureChromeLayout.Gap, 430, 72);
        surface.ReserveToolbar(toolbar);
        var label = surface.LabelBounds(dpi);
        Assert.True(label.Width > small.Width);
        Assert.False(label.Intersects(toolbar));
        Assert.InRange(label.Right, 0, display.Width / scale);
        Assert.InRange(label.Bottom, 0, display.Height / scale);
        string text = surface.LabelText(dpi);
        Assert.StartsWith(size, text);
        Assert.Same(text, surface.LabelText(dpi));
        var narrow = new SelectionSurface(image, display with { Width = (int)(160 * scale) });
        narrow.Update(box, true);
        narrow.SetGuidance("Click to select window · Drag for a region");
        Assert.Equal(size, narrow.LabelText(dpi));
        Assert.InRange(narrow.LabelBounds(dpi).Width, 1, 160);
        surface.SetGuidance(null);
        Assert.Equal(size, surface.LabelText(dpi));
        Assert.Equal(small.Width, surface.LabelBounds(dpi).Width);
    });
}
