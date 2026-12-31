using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class DesktopInteractionTests(Xunit.Abstractions.ITestOutputHelper log)
{
    [Fact]
    public Task FullDisplayReuseFollowsF7EvenWhenBoundsAreIdentical() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var bounds = new PixelRect(work.X, work.Y, 480, 320);
        var live = new CapturedFrame(bounds, new byte[CapturedFrame.ByteCount(bounds)]);
        var preview = FrameBitmap.Create(live);
        var memory = new SelectionMemory();
        using var session = new SelectionSession([live], [preview], memory: memory);
        _ = session.Interact(Stopwatch.GetTimestamp());
        PumpDispatcher();
        Assert.Same(preview, session.WholeDisplay(bounds));
        Assert.Null(session.WholeDisplay(bounds with { Width = 200 }));
        var pixels = new byte[CapturedFrame.ByteCount(bounds)];
        pixels[0] = 57;
        var stored = new CapturedFrame(bounds, pixels);
        Assert.True(memory.Remember([stored]));
        var source = PresentationSource.CurrentSources.Cast<PresentationSource>()
            .Single(s => s.Dispatcher == Dispatcher.CurrentDispatcher && s.RootVisual is OverlayWindow);
        Dispatcher.CurrentDispatcher.InvokeAsync(() =>
            ((OverlayWindow)source.RootVisual!).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.F7)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent }));
        var timeout = Stopwatch.StartNew();
        while (session.Frames[0] != stored && timeout.Elapsed < TimeSpan.FromSeconds(5)) PumpDispatcher();
        var replay = session.WholeDisplay(bounds);
        Assert.NotNull(replay);
        Assert.NotSame(preview, replay);
        Assert.True(replay.IsFrozen);
        var sample = new byte[4];
        replay.CopyPixels(new Int32Rect(0, 0, 1, 1), sample, 4, 0);
        Assert.Equal(57, sample[0]);
        var overlay = (OverlayWindow)source.RootVisual!;
        Assert.True(session.Resize(bounds with { Height = 20 }));
        overlay.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.L)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Assert.Contains(((Grid)overlay.Content).Children.OfType<TextBlock>(),
            text => text.IsVisible && text.Text == Ui.ReplayWarning(Ui.ScrollNeedsLiveCapture));
        session.Dispose();
        Assert.Empty(session.Frames);
        Assert.Same(stored, Assert.Single(memory.Replay!));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task OversizeDragAcrossEmptySpaceCanBeCorrectedBeforeOutput(bool switchDisplay) => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var start = new PixelPoint(work.X + 50, work.Y + 50);
        var cursor = start;
        var first = new PixelRect(work.X, work.Y, 340, 260);
        var last = first with { X = first.X + 8000, Y = first.Y + 6000 };
        CapturedFrame[] frames = [new(first, new byte[CapturedFrame.ByteCount(first)]),
            new(last, new byte[CapturedFrame.ByteCount(last)])];
        using var session = new SelectionSession(frames, frames.Select(FrameBitmap.Create).ToArray(),
            cursorPosition: () => cursor);
        var result = session.Interact(Stopwatch.GetTimestamp());
        PumpDispatcher();
        var views = PresentationSource.CurrentSources.Cast<PresentationSource>()
            .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher)
            .Select(s => s.RootVisual).OfType<OverlayWindow>().ToArray();
        var origin = views.Single(w => w.Display == first);
        var target = views.Single(w => w.Display == last);
        static void Press(OverlayWindow view, Key key) => view.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(view)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        static TextBlock Message(OverlayWindow view) => ((Grid)view.Content).Children.OfType<TextBlock>().Single();

        session.Press(origin, false);
        cursor = new(start.X + 8000, start.Y + 6000);
        origin.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 1, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        PumpDispatcher();
        foreach (var key in new[] { Key.C, Key.E, Key.P, Key.S, Key.Q, Key.O, Key.B, Key.Enter })
        {
            // Each shortcut must issue its own warning, even if the selection did not change.
            target.Note("session");
            Press(target, key);
            Assert.False(result.IsCompleted);
            Assert.False(Message(origin).IsVisible);
            Assert.Equal(Ui.SelectionTooLarge, Message(target).Text);
        }

        var limit = new PixelRect(start.X, start.Y, 8000, 6000);
        Assert.Equal(CapturedFrame.MaxPixels, limit.Area);
        if (switchDisplay)
        {
            // Pick up the same selection without moving it. Only the toolbar changes displays.
            cursor = new(start.X + 35, start.Y + 35);
            session.Press(origin, false);
            origin.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 2, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            Press(origin, Key.C);
            Assert.False(result.IsCompleted);
            Assert.Equal("session", Message(target).Text);
            Assert.Equal(Ui.SelectionTooLarge, Message(origin).Text);
            Assert.True(session.Resize(limit));
        }
        else
        {
            // 8001 × 6001 → 8000 × 6001 is still too large. Allow shrinking, never growing.
            Assert.False(session.Resize(limit with { Height = 6001 }));
            session.Adjust(Key.Right, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.Equal("session", Message(target).Text);
            Press(target, Key.C);
            Assert.False(result.IsCompleted);
            Assert.Equal(Ui.SelectionTooLarge, Message(target).Text);
            session.Adjust(Key.Right, ModifierKeys.Control);
            session.Adjust(Key.Down, ModifierKeys.Control | ModifierKeys.Shift);
        }
        Assert.Equal("session", Message(target).Text);
        Assert.False(Message(origin).IsVisible);
        var host = switchDisplay ? origin : target;
        PumpDispatcher();
        Assert.True(host.IsKeyboardFocusWithin);
        Press(host, Key.C);
        Assert.True(result.IsCompletedSuccessfully);
        Assert.Equal(limit, result.GetAwaiter().GetResult()?.Bounds);
    });

    [Fact]
    public Task CaptureCancellationClosesNestedDialogsAndAllowsReopening() => StaThread.Run(() =>
    {
        var controller = new CaptureController(new PinWindows(), (_, error) => throw error);
        for (int i = 0; i < 2; i++)
        {
            Window editor = new() { Width = 240, Height = 160 };
            Window ocr = new() { Width = 180, Height = 100 };
            bool closedBoth = false;
            editor.Loaded += (_, _) => editor.Dispatcher.InvokeAsync(() =>
            {
                ocr.Loaded += (_, _) => ocr.Dispatcher.InvokeAsync(controller.Cancel);
                controller.ShowDialog(ocr);
                closedBoth = !editor.IsVisible && !ocr.IsVisible;
                if (editor.IsVisible)
                    editor.Close();
            });
            controller.ShowDialog(editor);
            Assert.True(closedBoth);
        }
    });

    [Fact]
    public Task RecordingStaysInSettingsAndAcceptsFunctionKeys() => StaThread.Run(() =>
    {
        var shortcut = PreferencesWindow.FromKey(Key.S, ModifierKeys.Control | ModifierKeys.Alt);
        Assert.Equal("Ctrl+Alt+S", shortcut.ToString());
        Assert.Equal(CaptureShortcut.Digit(0), PreferencesWindow.FromKey(Key.D0, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Throws<System.IO.InvalidDataException>(() => PreferencesWindow.FromKey(Key.F12, ModifierKeys.None));
        Assert.Throws<System.IO.InvalidDataException>(() => PreferencesWindow.FromKey(Key.S, ModifierKeys.Windows));
        bool saved = false;
        var settings = new PreferencesWindow(new CapturePreferences().WithShortcut(shortcut), _ => saved = true);
        try
        {
            settings.Show();
            var record = settings.Record;
            void Press(Key key) => record.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(record)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            record.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Press(Key.Escape);
            Press(Key.F23);
            Assert.Equal(shortcut, settings.Shortcut.SelectedItem);
            record.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Press(Key.F23);
            Assert.Equal(CaptureShortcut.Parse("F23"), settings.Shortcut.SelectedItem);
            settings.RecordPin.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Assert.True(settings.RecordRegistered(shortcut));
            Assert.Equal(shortcut, settings.PinKey.SelectedItem);
            Assert.False(settings.RecordRegistered(shortcut));
            Assert.False(saved);
        }
        finally
        {
            settings.Close();
        }
    });

    [Fact]
    public Task RegisteredCapturePreservesTheVisibleSettingsDraftAndScrollPosition() => StaThread.Run(() =>
    {
        var shortcut = CaptureShortcut.Parse("Ctrl+Alt+F23");
        var window = new PreferencesWindow(new CapturePreferences().WithShortcut(shortcut), _ => Assert.Fail("Unexpected save"))
            { Width = 540, Height = 360 };
        var capture = new CaptureController(new PinWindows(), (_, error) => throw error, settingsWindow: () => window);
        int starts = 0;
        nint settings = 0;
        void Start()
        {
            starts++;
            settings = capture.BeginDesktopCapture(default).GetAwaiter().GetResult().Settings;
        }
        using var hotkey = new HotkeyWindow(() => PinoraApplication.RouteCapture(window, shortcut, false, Start),
            () => { }, shortcut);
        try
        {
            Assert.Equal(0, hotkey.RegistrationError);
            window.Show();
            window.CapturePage.IsSelected = true;
            window.AdvancedLoupe.IsExpanded = true;
            window.Delay.Text = "7";
            PumpDispatcher();
            window.PageScroll.ScrollToEnd();
            PumpDispatcher();
            double offset = window.PageScroll.VerticalOffset;
            Assert.True(offset > 0);
            SendMessage(hotkey.Handle, NativeDesktop.HotkeyMessage, 1, 0);
            PumpDispatcher();
            Assert.Equal(1, starts);
            Assert.Equal(new WindowInteropHelper(window).Handle, settings);
            Assert.Contains(ScrollTarget.ForSelection(ScrollTarget.CaptureStack(), settings), t => t.Window == settings);
            Assert.True(window.IsVisible && window.CapturePage.IsSelected && window.Unsaved.IsVisible);
            Assert.Equal("7", window.Delay.Text);
            Assert.Equal(offset, window.PageScroll.VerticalOffset);
            PinoraApplication.RouteCapture(window, shortcut, true, Start, fromTray: true);
            Assert.True(window.IsVisible);
            Assert.Equal(1, starts);
            PinoraApplication.RouteCapture(window, shortcut, false, Start, fromTray: true);
            Assert.False(window.IsVisible);
            Assert.Equal(2, starts);
            Assert.Equal(nint.Zero, settings);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", 0)]
    [InlineData("en-US", 0)]
    [InlineData("zh-CN", 5)]
    [InlineData("en-US", 5)]
    public Task CaptureHelpDescribesSavedTimingAndEachEntryPoint(string locale, int delay) => StaThread.Run(() =>
    {
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(locale);
        var window = new PreferencesWindow(new(DelaySeconds: delay), _ => Assert.Fail("Unexpected save"),
            startCapture: () => { }) { Width = 540, Height = 360 };
        try
        {
            window.Show();
            window.Delay.Text = "17";
            string help = window.CaptureScope.Text;
            Assert.True(window.CaptureScope.IsVisible);
            Assert.Equal(help, AutomationProperties.GetHelpText(window.CaptureNow));
            Assert.Contains(Ui.CaptureRegion, help);
            Assert.Contains(Ui.Chinese ? "可见部分" : "visible parts", help);
            Assert.Contains(Ui.Chinese ? "保留草稿" : "keeps your draft", help);
            Assert.Contains("Esc", help);
            Assert.DoesNotContain("17", help);
            if (delay == 0) Assert.Contains(Ui.Chinese ? "立即" : "immediately", help);
            else
            {
                Assert.Contains("5", help);
                Assert.Contains(Ui.CancelCapture, help);
            }
            window.CapturePage.IsSelected = true;
            Assert.Equal(window.DelayHelp.Text, AutomationProperties.GetHelpText(window.Delay));
            Assert.Contains(Ui.CancelCapture, window.DelayHelp.Text);
            Assert.Contains("F5", window.DelayHelp.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task SettingsCaptureResolvesVisibilityAfterDelayAndOnRefresh() => StaThread.Run(() =>
    {
        CaptureController? capture = null;
        Task<(long RequestedAt, nint Settings)>? request = null;
        var window = new PreferencesWindow(new(DelaySeconds: 1), _ => Assert.Fail("Unexpected save"),
            startCapture: () => request = capture!.BeginDesktopCapture(default));
        capture = new CaptureController(new PinWindows(), (_, error) => throw error, settingsWindow: () => window)
            { Preferences = new(DelaySeconds: 1) };
        try
        {
            window.Show();
            var handle = new WindowInteropHelper(window).Handle;
            window.Dispatcher.InvokeAsync(() =>
            {
                window.CaptureNow.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                window.Hide();
            });
            var timer = Stopwatch.StartNew();
            while (request?.IsCompleted != true && timer.Elapsed < TimeSpan.FromSeconds(5)) PumpDispatcher();
            Assert.NotNull(request);
            Assert.True(request.IsCompletedSuccessfully);
            Assert.Equal(nint.Zero, request.GetAwaiter().GetResult().Settings);
            Assert.DoesNotContain(ScrollTarget.ForSelection(ScrollTarget.CaptureStack(), handle), t => t.Window == handle);
            window.Show();
            var refresh = capture.BeginDesktopCapture(default, refresh: true);
            Assert.True(refresh.IsCompletedSuccessfully);
            Assert.Equal(handle, refresh.GetAwaiter().GetResult().Settings);
            capture.Preferences = new();
            window.CaptureNow.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Assert.True(request.IsCompletedSuccessfully);
            Assert.Equal(handle, request.GetAwaiter().GetResult().Settings);
            window.WindowState = WindowState.Minimized;
            PumpDispatcher();
            Assert.Equal(nint.Zero, capture.BeginDesktopCapture(default, refresh: true).GetAwaiter().GetResult().Settings);
            Assert.DoesNotContain(ScrollTarget.ForSelection(ScrollTarget.CaptureStack(), handle), t => t.Window == handle);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task OnlyVisibleSettingsCanSnapAndNeverReceiveScrollInput() => StaThread.Run(() =>
    {
        var other = new Window { Width = 180, Height = 140 };
        var window = new PreferencesWindow(new(), _ => Assert.Fail("Unexpected save"))
            { Width = 540, Height = 360, Topmost = true };
        try
        {
            other.Show();
            window.Show();
            PumpDispatcher();
            NativeDesktop.WaitForComposition();
            var handle = new WindowInteropHelper(window).Handle;
            Assert.DoesNotContain(ScrollTarget.ForSelection(ScrollTarget.CaptureStack()), t => t.Process == Environment.ProcessId);
            var targets = ScrollTarget.ForSelection(ScrollTarget.CaptureStack(), handle);
            var settings = Assert.Single(targets, t => t.Process == Environment.ProcessId);
            Assert.Equal(handle, settings.Window);
            var box = settings.Bounds;
            var point = new PixelPoint(box.X + box.Width / 2, box.Y + box.Height / 2);
            Assert.Equal(settings, WindowSnap.At(targets, point));
            var desktop = PixelRect.Enclose(NativeDesktop.EnumerateMonitors().Select(m => m.Bounds));
            Assert.Equal(box.Intersect(desktop), WindowSnap.Preview(targets, point, desktop));
            var area = new PixelRect(point.X - 32, point.Y - 24, 64, 48);
            var front = new ScrollTarget(1, 1, area);
            Assert.Equal(area, WindowSnap.Preview([front, settings], point, desktop));
            Assert.Equal(box, WindowSnap.Resolve(settings, point, (_, _) => area).GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => ScrollTarget.Find(area));
            Assert.Throws<InvalidOperationException>(() => settings.Verify(area));
        }
        finally
        {
            window.Close();
            other.Close();
        }
    });

    [Fact]
    public Task CustomHotkeyConflictAndRelease() => StaThread.Run(() =>
    {
        var shortcut = CaptureShortcut.Parse("Ctrl+Alt+F23");
        using var original = new HotkeyWindow(() => { }, () => { });
        Assert.Equal(0, original.RegistrationError);
        using (var first = new HotkeyWindow(() => { }, () => { }, shortcut))
        {
            Assert.Equal(0, first.RegistrationError);
            using var second = new HotkeyWindow(() => { }, () => { }, shortcut);
            Assert.NotEqual(0, second.RegistrationError);
            using var conflict = new HotkeyWindow(() => { }, () => { });
            Assert.NotEqual(0, conflict.RegistrationError);
        }
        using var next = new HotkeyWindow(() => { }, () => { }, shortcut);
        Assert.Equal(0, next.RegistrationError);
    });

    [Fact]
    public Task HotkeyConflictLeavesTrayAvailableAndExitReleasesRegistration() => StaThread.Run(() =>
    {
        int captures = 0;
        int cancellations = 0;
        bool exited = false;
        using (HotkeyWindow owner = new(() => captures++, () => cancellations++))
        {
            Assert.Equal(0, owner.RegistrationError);
            using HotkeyWindow conflict = new(() => captures++, () => cancellations++);
            Assert.NotEqual(0, conflict.RegistrationError);
            using TrayIcon tray = new(() => captures++, () => exited = true, conflict.RegistrationError);
            Assert.False(tray.Menu.Items[1].Enabled);
            Assert.Equal(tray.Menu.Items[0].AccessibleName, tray.Menu.Items[0].Text);
            Assert.Null(tray.Menu.Items[0].Image);
            Assert.Equal(tray.Menu.Items[0].AccessibleName, tray.Menu.Items[0].ToolTipText);

            tray.Menu.Items[0].PerformClick();
            PumpDispatcher();
            Assert.Equal(1, captures);

            SendMessage(owner.Handle, NativeDesktop.HotkeyMessage, 1, 0);
            SendMessage(conflict.Handle, NativeDesktop.HotkeyMessage, 1, 0);
            PumpDispatcher();
            Assert.Equal(2, captures);

            SendMessage(owner.Handle, NativeDesktop.DisplayChangeMessage, 0, 0);
            PumpDispatcher();
            Assert.Equal(1, cancellations);
            tray.Menu.Items[tray.Menu.Items.Count - 1].PerformClick();
            Assert.True(exited);
        }

        using HotkeyWindow next = new(() => captures++, () => cancellations++);
        Assert.Equal(0, next.RegistrationError);
    });

    [Fact]
    public Task EscapeCancelsBothFrozenOverlaysAndReleasesTheirHandles() => StaThread.Run(() =>
    {
        PixelRect work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        CapturedFrame[] frames =
        [
            new(new(work.X, work.Y, 160, 120), new byte[160 * 120 * 4]),
            new(new(work.X + 160, work.Y, 160, 120), new byte[160 * 120 * 4])
        ];

        using var process = Process.GetCurrentProcess();
        CancelOverlays(frames);
        PumpDispatcher();
        LogResources(process);
        for (int round = 1; round <= 3; round++)
        {
            var elapsed = Stopwatch.StartNew();
            for (int i = 0; i < 30; i++)
                CancelOverlays(frames);
            PumpDispatcher();
            log.WriteLine($"Round {round}, 30 two-overlay sessions: {elapsed.Elapsed.TotalMilliseconds:F1} ms.");
            LogResources(process);
        }
    });

    [Fact]
    public Task F2CopiesOnlyTheVisiblePixelEvenWhenTheClipboardIsBusy() => StaThread.Run(() =>
    {
        static CapturedFrame Solid(int left, int top, int channel)
        {
            var rect = new PixelRect(left, top, 240, 180);
            var pixels = new byte[CapturedFrame.ByteCount(rect)];
            for (int i = channel; i < pixels.Length; i += 4) pixels[i] = 255;
            return new(rect, pixels);
        }

        CapturedFrame[] frames = [Solid(-200, 0, 2), Solid(-40, 10, 0), Solid(200, 10, 1)];
        var cursor = new PixelPoint(-40, 40);
        var attempts = new List<string>();
        bool busy = true;
        using var session = new SelectionSession(frames, frames.Select(FrameBitmap.Create).ToArray(),
            cursorPosition: () => cursor, preferences: new() { StartWithLoupe = true })
        {
            CopyColor = value =>
            {
                attempts.Add(value);
                if (busy) throw new ExternalException();
            }
        };
        var result = session.Interact(Stopwatch.GetTimestamp());
        PumpDispatcher();
        var overlays = PresentationSource.CurrentSources.Cast<PresentationSource>()
            .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher)
            .Select(s => s.RootVisual).OfType<OverlayWindow>().ToArray();
        var overlay = overlays.Single(w => w.IsActive);
        Assert.Equal(frames[1].Bounds, overlay.Display);
        void Press(Key key) => overlay.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(overlay)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        int VisibleLoupes() => overlays.SelectMany(w => ((Grid)w.Content).Children.OfType<Canvas>())
            .SelectMany(c => c.Children.OfType<PixelLoupe>()).Count(l => l.IsVisible);
        void Move(PixelPoint point)
        {
            cursor = point;
            overlay.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent });
        }
        void CheckCopy(PixelPoint point)
        {
            Assert.Equal(point, session.ProbePoint);
            Assert.Equal(1, VisibleLoupes());
            Assert.Empty(attempts);
            Press(Key.F2);
            var crop = FrameCrop.Compose(frames, new(point.X, point.Y, 1, 1));
            Assert.Equal(PixelColor.Read(crop, point)!.Value.Format(SampleFormat.Hex), Assert.Single(attempts));
            attempts.Clear();
        }

        Assert.Empty(attempts);
        Press(Key.F2);
        Assert.Equal("#0000FF", Assert.Single(attempts));
        attempts.Clear();
        busy = false;
        CheckCopy(cursor);
        Press(Key.Left);
        CheckCopy(new(-41, 40));
        Move(new(199, 40));
        CheckCopy(cursor);
        Press(Key.Right);
        CheckCopy(new(200, 40));
        Press(Key.F3);
        Assert.Empty(attempts);
        Press(Key.F2);
        Assert.Equal("#00ff00", Assert.Single(attempts));

        attempts.Clear();
        Move(new(180, 4));
        Assert.Equal(0, VisibleLoupes());
        Press(Key.F2);
        Assert.Empty(attempts);
        Assert.Equal(0, VisibleLoupes());
        Assert.False(result.IsCompleted);
    });

    [Fact]
    public Task ExactRegionKeepsLastValidBoxUntilConfirmed() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var bounds = new PixelRect(work.X, work.Y, 480, 240);
        var frame = new CapturedFrame(bounds, new byte[CapturedFrame.ByteCount(bounds)]);
        var cursor = new PixelPoint(bounds.X + 50, bounds.Y + 60);
        using var session = new SelectionSession([frame], [FrameBitmap.Create(frame)],
            targets: [new(1, 1, bounds)], cursorPosition: () => cursor);
        var result = session.Interact(Stopwatch.GetTimestamp());
        PumpDispatcher();
        var overlay = PresentationSource.CurrentSources.Cast<PresentationSource>()
            .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher)
            .Select(s => s.RootVisual).OfType<OverlayWindow>().Single();
        void Press(Key key) => overlay.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(overlay)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

        Press(Key.M);
        var point = Assert.IsType<PixelPoint>(session.ProbePoint);
        Press(Key.Right);
        var adjusted = point with { X = Math.Min(bounds.Right - 1, point.X + 1) };
        Assert.Equal(adjusted, session.ProbePoint);
        Press(Key.F3);
        Assert.Equal(adjusted, session.ProbePoint);
        Press(Key.M);
        Assert.Null(session.ProbePoint);
        var surface = ((System.Windows.Controls.Grid)overlay.Content).Children.OfType<SelectionSurface>().Single();
        surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        overlay.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 1, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        Press(Key.G);
        Assert.True(overlay.EditingSize);
        Press(Key.Escape);
        Press(Key.Back);
        Press(Key.C);
        Assert.False(result.IsCompleted);

        var box = new PixelRect(work.X + 10, work.Y + 10, 1, 1);
        Assert.True(session.Resize(box));
        Assert.False(session.Resize(box with { X = int.MaxValue }));
        Press(Key.G);
        Assert.True(overlay.EditingSize);
        Press(Key.Escape);
        Assert.False(overlay.EditingSize);
        Assert.False(result.IsCompleted);
        Press(Key.D);
        Assert.True(overlay.EditingSize);
        Press(Key.Escape);
        Press(Key.Right);
        session.Adjust(Key.Down, ModifierKeys.Control);
        box = box with { X = box.X + 1, Height = 2 };
        Press(Key.C);
        Assert.True(result.IsCompletedSuccessfully);
        Assert.Equal(box, result.GetAwaiter().GetResult()?.Bounds);
        var loupe = new PixelLoupe();
        loupe.Sample(frame, new(work.X, work.Y), SampleFormat.Rgb, new DpiScale(1.5, 1.5), overlay.RenderSize);
        Assert.Equal(Visibility.Visible, loupe.Visibility);
        loupe.Sample(frame, new(bounds.Right, work.Y), SampleFormat.Hex, new DpiScale(2, 2), overlay.RenderSize);
        Assert.Equal(Visibility.Collapsed, loupe.Visibility);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public Task DisplayMessagesKeepOnlyJoinedScrollResults(int frames) => StaThread.Run(() =>
    {
        static CapturedFrame View(int start, int height = 64)
        {
            var pixels = new byte[height * 4];
            for (int y = 0; y < height; y++) pixels[y * 4] = (byte)(start + y);
            return new(new(0, 0, 1, height), pixels);
        }

        var controller = new CaptureController(new PinWindows(), (_, error) => throw error);
        var capture = controller.BeginScrolling();
        using var messages = new HotkeyWindow(() => { }, controller.LayoutChanged, null);
        var stitcher = new ScrollStitcher(View(0), default);
        for (int i = 1; i < frames; i++)
            Assert.Equal(ScrollStep.Added, stitcher.Append(View(i * 8), default));
        var review = capture.Review(stitcher, FrameBitmap.Create(stitcher.Compose(default)), "", 12, 1);
        var change = review.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                var monitors = NativeDesktop.EnumerateMonitors();
                var handle = new WindowInteropHelper(review).Handle;
                if (frames > 1)
                {
                    var normal = PinDesktop.Bounds(handle)!.Value;
                    NativeDesktop.PlaceWindow(handle, normal with { X = monitors.Max(m => m.Bounds.Right) + 32 });
                    var outside = PinDesktop.Bounds(handle)!.Value;
                    Assert.All(monitors, m => Assert.True(m.Bounds.Intersect(outside).IsEmpty));
                }
                SendMessage(messages.Handle, NativeDesktop.DisplayChangeMessage, 0, 0);
                SendMessage(messages.Handle, NativeDesktop.SettingChangeMessage, 0x2f, 0);
                PumpDispatcher();
                Assert.Equal(frames > 1, review.IsVisible);
                Assert.Equal(frames > 1, capture.LayoutInvalidated);
                if (frames == 1) return;
                var restored = PinDesktop.Bounds(handle)!.Value;
                Assert.Contains(monitors, m => m.WorkArea.Intersect(restored) == restored);
                var controls = ((DockPanel)review.Content).Children.OfType<WrapPanel>().First();
                var undo = controls.Children.OfType<Button>().ElementAt(1);
                undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally { if (review.IsVisible) review.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        controller.ShowDialog(review);
        Assert.True(change.Task.IsCompletedSuccessfully, change.Task.Exception?.ToString());
        Assert.False(review.Resume);
        if (frames == 1) return;

        Assert.True(review.Undo && stitcher.Undo());
        controller.LayoutChanged();
        var result = stitcher.Compose(default);
        Assert.Equal(View(0, 72).Pixels.ToArray(), result.Pixels.ToArray());
        var kept = capture.Review(stitcher, FrameBitmap.Create(result), "", 12, 1);
        var actions = ((DockPanel)kept.Content).Children.OfType<WrapPanel>().First().Children.OfType<Button>().ToArray();
        Assert.False(actions[0].IsEnabled);
        Assert.False(actions[1].IsEnabled);
        Assert.True(actions[2].IsEnabled);
        kept.Dispatcher.InvokeAsync(controller.Cancel, DispatcherPriority.ApplicationIdle);
        controller.ShowDialog(kept);
        Assert.False(kept.IsVisible);
        Assert.Null(kept.Crop);
    });

    [Fact]
    public Task ClosedPinCacheRetainsMixedSourcesButReleasesTheWindows() => StaThread.Run(() =>
    {
        using var process = Process.GetCurrentProcess();
        var pins = new PinWindows { Remember = true, Preferences = new() { RecoverableClosedPins = 10 } };
        var windows = new List<WeakReference>();
        var images = new List<WeakReference>();
        bool stress = Environment.GetEnvironmentVariable("PINORA_PIN_STRESS") == "1";
        try
        {
            for (int i = 0; i <= (stress ? 30 : 0); i++)
            {
                MixedBatch(pins, windows, images);
                PumpDispatcher();
                if (stress && i % 5 == 0)
                {
                    LogResources(process);
                    log.WriteLine($"Mixed pins round {i}: private {process.PrivateMemorySize64 / 1048576d:F1} MiB.");
                }
            }
            if (stress) CheckRetained(10);
            pins.Remember = false;
            Assert.Throws<InvalidOperationException>(pins.Reopen);
            if (stress) CheckRetained(0);
        }
        finally { pins.CloseAll(); }

        void CheckRetained(int expected)
        {
            // Diagnostic only. Collect after the non-inlined batch has returned.
            for (int i = 0; i < 3; i++)
            {
                PumpDispatcher();
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            LogResources(process);
            int held = windows.Count(w => w.IsAlive);
            int saved = images.Count(i => i.IsAlive);
            log.WriteLine($"Mixed pins retained windows {held}/{windows.Count}, first frames {saved}/{images.Count}.");
            Assert.Equal(0, held);
            Assert.Equal(expected, saved);
        }
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MixedBatch(PinWindows pins, List<WeakReference> windows, List<WeakReference> images)
    {
        var step = new GifStep(new(0, 0, 320, 180), 50, 0, false);
        var plan = new GifPlan(320, 180, 0, [step, step], 0, 4, false);
        var point = NativeDesktop.CursorPosition();
        var batch = new List<PinWindow>();
        for (int i = 0; i < 12; i++)
        {
            var source = new Whiteboard(320, 180, false).Create();
            Animation? animation = i % 2 == 0 ? null :
                new([source, new Whiteboard(320, 180, true).Create()], plan, [1, 2, 3, 4]);
            var pin = pins.Add(source, point, animation);
            if (animation == null) pin.ToggleWholeThumbnail();
            batch.Add(pin);
            windows.Add(new(pin));
            images.Add(new(source));
        }
        PumpDispatcher();
        var snapshot = pins.HideForCapture();
        Assert.Equal(12, snapshot.Length);
        Assert.All(batch, pin => Assert.False(pin.IsVisible));
        pins.RestoreAfterCapture(snapshot);
        Assert.All(batch, pin => Assert.True(pin.IsVisible));
        foreach (var pin in batch) pin.Close();
        for (int i = 11; i >= 2; i--)
        {
            pins.Reopen();
            var restored = Assert.IsType<PinWindow>(Assert.Single(pins.HideForCapture()));
            windows.Add(new(restored));
            var original = batch[i].Snapshot();
            Assert.Same(original.Image, restored.Snapshot().Image);
            Assert.Same(original.Animation, restored.Snapshot().Animation);
        }
        Assert.Throws<InvalidOperationException>(pins.Reopen);
        pins.ShowAll();
        var reopened = pins.HideForCapture();
        Assert.Equal(10, reopened.Length);
        foreach (var pin in reopened) pin.Close();
        pins.RestoreAfterCapture(snapshot);
        Assert.All(snapshot.Concat(reopened), pin => Assert.Equal(nint.Zero, new WindowInteropHelper(pin).Handle));
        Assert.Empty(pins.Entries());
    }

    private void LogResources(Process process)
    {
        process.Refresh();
        log.WriteLine($"Process handles {process.HandleCount}, GDI {GetGuiResources(process.Handle, 0)}, " +
            $"USER {GetGuiResources(process.Handle, 1)}.");
    }

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint kind);

    private static void CancelOverlays(CapturedFrame[] frames)
    {
        OverlayWindow[] overlays;
        using (SelectionSession session = new(frames, frames.Select(FrameBitmap.Create).ToArray()))
        {
            var selection = session.Interact(Stopwatch.GetTimestamp());
            PumpDispatcher();
            overlays = PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Where(source => source.Dispatcher == Dispatcher.CurrentDispatcher)
                .Select(source => source.RootVisual).OfType<OverlayWindow>().ToArray();
            Assert.Equal(2, overlays.Length);
            Assert.False(selection.IsCompleted);
            Assert.All(overlays, window => Assert.True(window.IsVisible));
            var source = PresentationSource.FromVisual(overlays[0])!;
            overlays[0].RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            });
            Assert.True(selection.IsCompletedSuccessfully);
        }

        Assert.All(overlays, window => Assert.Equal(nint.Zero, new WindowInteropHelper(window).Handle));
    }

    private static void PumpDispatcher() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint parameter, nint data);
}
