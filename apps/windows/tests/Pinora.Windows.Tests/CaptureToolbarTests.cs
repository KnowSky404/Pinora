using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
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
public sealed class CaptureToolbarTests
{
    [Theory]
    [InlineData(290, true, "en-US")]
    [InlineData(900, false, "zh-CN")]
    public Task ShowsPrimaryClusterAndMovesSecondaryCommandsAtNarrowWidths(int width, bool compact, string language) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            using var session = NewSession();
            var selection = session.Interact(Stopwatch.GetTimestamp());
            var overlay = ActiveOverlay();
            overlay.Width = width;
            PumpLayout(overlay);
            SelectTopEdge(session, overlay);
            PumpLayout(overlay);

            var toolbar = Descendants<Border>(overlay).Single(b => AutomationProperties.GetAutomationId(b) == "CaptureToolbar");
            Point origin = toolbar.TranslatePoint(new Point(), overlay);
            var barBounds = new DipRect(origin.X, origin.Y, toolbar.ActualWidth, toolbar.ActualHeight);
            var surface = Descendants<SelectionSurface>(overlay).Single();
            DipRect labelBounds = surface.LabelBounds(VisualTreeHelper.GetDpi(overlay));
            Assert.False(labelBounds.IsEmpty);
            Assert.False(labelBounds.Intersects(barBounds));
            Assert.InRange(barBounds.Right, 0, overlay.ActualWidth + 1);
            Assert.InRange(barBounds.Bottom, 0, overlay.ActualHeight + 1);

            var direct = Descendants<Button>(overlay).Where(button => button.IsVisible).ToArray();
            var ids = direct.Select(AutomationProperties.GetAutomationId).ToArray();
            Assert.Equal(new[] { "CapturePin", "CaptureSave", "CaptureCopy", "CaptureAnnotate", "CaptureOcr", "CaptureMagnifier" },
                ids.Take(6));
            Assert.Equal(ids.Length, ids.Distinct().Count());
            Assert.All(direct, AssertActionHelp);
            foreach (var button in direct.Where(button => AutomationProperties.GetAutomationId(button) != "CaptureMagnifier"))
                AssertIcon(button.Content);
            var copy = FindButton(overlay, "CaptureCopy");
            var annotate = FindButton(overlay, "CaptureAnnotate");
            Assert.Equal(Ui.CopySelectedImageEnter, copy.ToolTip);
            Assert.Equal(Ui.AnnotateE, annotate.ToolTip);
            Assert.NotEqual(AssertIcon(copy.Content), AssertIcon(annotate.Content));

            Assert.Equal(compact, FindButton(overlay, "CaptureMore").IsVisible);
            Assert.Equal(!compact, FindButton(overlay, "CaptureQuickSave").IsVisible);
            Assert.DoesNotContain("CaptureMagnifierOptions", ids);
            Assert.Equal(new Thickness(0), FindButton(overlay, "CaptureMagnifier").BorderThickness);

            if (!compact) return;
            var more = FindButton(overlay, "CaptureMore");
            Assert.Same(FindButton(overlay, "CaptureCopy"), Keyboard.FocusedElement);
            Click(more);
            PumpLayout(overlay);
            Assert.Equal("CaptureMoreMenu", AutomationProperties.GetAutomationId(overlay.MoreMenu));
            Assert.True(overlay.MoreMenu.IsOpen);
            Assert.Equal(new[]
            {
                "CaptureQuickSaveMenuItem", "CaptureScanMenuItem", "CaptureScrollMenuItem",
                "CaptureUploadMenuItem", "CaptureSizeMenuItem"
            }, overlay.MoreMenu.Items.Cast<MenuItem>().Select(AutomationProperties.GetAutomationId));
            var menuItems = overlay.MoreMenu.Items.Cast<MenuItem>().ToArray();
            Assert.All(menuItems, AssertActionHelp);
            Assert.Equal(menuItems.Length, menuItems.Select(item => AssertIcon(item.Header)).Distinct().Count());
            Assert.Equal(Ui.CaptureMoreActions, more.ToolTip);
            Assert.DoesNotContain(menuItems, item => AutomationProperties.GetName(item) == Ui.LoupeOptions);
            Press(overlay.MoreMenu, Key.Escape);
            PumpLayout(overlay);
            Assert.False(overlay.MoreMenu.IsOpen);
            Assert.False(selection.IsCompleted);
            Assert.Same(more, Keyboard.FocusedElement);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EnterDispatchesTheActionNamedInTheToolTip(bool editOnEnter) => StaThread.Run(() =>
    {
        using var session = NewSession(editOnEnter);
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        var box = SelectTopEdge(session, overlay);
        PumpLayout(overlay);
        var copy = FindButton(overlay, "CaptureCopy");
        var annotate = FindButton(overlay, "CaptureAnnotate");
        Assert.Equal(editOnEnter ? Ui.CopySelectedImageC : Ui.CopySelectedImageEnter, copy.ToolTip);
        Assert.Equal(editOnEnter ? Ui.AnnotateEnter : Ui.AnnotateE, annotate.ToolTip);
        var initial = editOnEnter ? annotate : copy;
        Assert.Same(initial, Keyboard.FocusedElement);
        Press(initial, Key.Enter);
        AssertSelection(result, box, editOnEnter ? CaptureAction.Edit : CaptureAction.Copy);
    });

    [Theory]
    [InlineData(290, "en-US")]
    [InlineData(900, "zh-CN")]
    public Task CustomGroupsAndCompactRescueDispatchTheSameSelectionOnce(int width, string language) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var layout = new ToolbarLayout("size,scroll", "upload,quick-save,scan,ocr", "file,read");
            using var session = NewSession(layout: layout);
            var result = session.Interact(Stopwatch.GetTimestamp());
            var overlay = ActiveOverlay();
            overlay.Width = width;
            PumpLayout(overlay);
            var box = SelectTopEdge(session, overlay);
            PumpLayout(overlay);
            var original = FrameCrop.Compose(session.Frames, box).Pixels.ToArray();
            var dispatches = new List<CaptureAction>();
            overlay.Confirmed += dispatches.Add;
            bool compact = width == 290;
            var direct = Descendants<Button>(overlay).Where(button => button.IsVisible).ToArray();
            Assert.Equal(new[] { "CapturePin", "CaptureSave", "CaptureCopy", "CaptureAnnotate",
                "CaptureSize", "CaptureMagnifier" }.Concat(compact
                    ? new[] { "CaptureMore" }
                    : new[] { "CaptureScroll", "CaptureGroup-file", "CaptureGroup-read" }),
                direct.Select(AutomationProperties.GetAutomationId));
            Assert.All(direct, AssertActionHelp);

            var trigger = FindButton(overlay, compact ? "CaptureMore" : "CaptureGroup-file");
            var previous = FindButton(overlay, compact ? "CaptureMagnifier" : "CaptureScroll");
            Assert.True(previous.Focus());
            Assert.True(previous.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Assert.Same(trigger, Keyboard.FocusedElement);
            Press(trigger, Key.F12);
            Assert.False(result.IsCompleted);
            Assert.False(overlay.MoreMenu.IsOpen);
            Press(trigger, Key.Enter);
            PumpLayout(overlay);
            Assert.True(overlay.MoreMenu.IsOpen);
            Assert.Same(trigger, overlay.MoreMenu.PlacementTarget);
            var items = overlay.MoreMenu.Items.Cast<MenuItem>().ToArray();
            Assert.Equal(compact
                ? new[] { "CaptureScrollMenuItem", "CaptureUploadMenuItem", "CaptureQuickSaveMenuItem",
                    "CaptureScanMenuItem", "CaptureOcrMenuItem" }
                : new[] { "CaptureUploadMenuItem", "CaptureQuickSaveMenuItem" },
                items.Select(AutomationProperties.GetAutomationId));
            Assert.All(items, AssertActionHelp);
            foreach (var item in items) AssertIcon(item.Header);
            if (compact) Assert.Contains(ToolbarLabels.Group("region"), AutomationProperties.GetHelpText(items[0]));
            Assert.True(items[0].Focus());
            Press(items[0], Key.Escape);
            PumpLayout(overlay);
            Assert.Same(trigger, Keyboard.FocusedElement);
            Assert.Empty(dispatches);
            Assert.False(result.IsCompleted);
            Press(trigger, Key.Enter);
            PumpLayout(overlay);
            var upload = overlay.MoreMenu.Items.Cast<MenuItem>()
                .Single(item => AutomationProperties.GetAutomationId(item) == "CaptureUploadMenuItem");
            Assert.True(upload.Focus());
            Press(upload, Key.Enter);
            PumpLayout(overlay);
            Assert.Equal(CaptureAction.Upload, Assert.Single(dispatches));
            AssertSelection(result, box, CaptureAction.Upload);
            Assert.Equal(original, FrameCrop.Compose(session.Frames, result.GetAwaiter().GetResult()!.Value.Bounds).Pixels.ToArray());
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ReorderedPrimaryAndDemotedShortcutKeepOcrDispatch(bool direct) => StaThread.Run(() =>
    {
        var layout = new ToolbarLayout("scan,ocr");
        using var session = NewSession(layout: direct ? layout : layout.Toggle("ocr"));
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        overlay.Width = 900;
        PumpLayout(overlay);
        var box = SelectTopEdge(session, overlay);
        PumpLayout(overlay);
        if (direct) Click(FindButton(overlay, "CaptureOcr"));
        else Press(overlay, Key.O);
        AssertSelection(result, box, CaptureAction.Ocr);
    });

    [Fact]
    public Task EnterAfterTabTraversalActivatesTheFocusedAction() => StaThread.Run(() =>
    {
        using var session = NewSession();
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        var box = SelectTopEdge(session, overlay);
        PumpLayout(overlay);
        var copy = FindButton(overlay, "CaptureCopy");
        var annotate = FindButton(overlay, "CaptureAnnotate");
        Assert.Same(copy, Keyboard.FocusedElement);
        Assert.True(copy.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
        Assert.Same(annotate, Keyboard.FocusedElement);
        Press(annotate, Key.Enter);
        AssertSelection(result, box, CaptureAction.Edit);
    });

    [Theory]
    [InlineData(Key.C, nameof(CaptureAction.Copy))]
    [InlineData(Key.E, nameof(CaptureAction.Edit))]
    [InlineData(Key.P, nameof(CaptureAction.Pin))]
    [InlineData(Key.S, nameof(CaptureAction.Save))]
    [InlineData(Key.Q, nameof(CaptureAction.QuickSave))]
    [InlineData(Key.O, nameof(CaptureAction.Ocr))]
    [InlineData(Key.B, nameof(CaptureAction.Scan))]
    [InlineData(Key.L, nameof(CaptureAction.Scroll))]
    public Task CaptureShortcutDispatchPreservesThePhysicalSelection(Key key, string expected) => StaThread.Run(() =>
    {
        using var session = NewSession(editOnEnter: true);
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        var box = SelectTopEdge(session, overlay);
        Press(overlay, key);
        AssertSelection(result, box, Enum.Parse<CaptureAction>(expected));
    });

    [Fact]
    public Task MoreDispatchesUploadReviewWithTheSameSelection() => StaThread.Run(() =>
    {
        using var session = NewSession();
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        var box = SelectTopEdge(session, overlay);
        PumpLayout(overlay);
        Click(FindButton(overlay, "CaptureMore"));
        PumpLayout(overlay);
        var upload = overlay.MoreMenu.Items.Cast<MenuItem>()
            .Single(item => AutomationProperties.GetAutomationId(item) == "CaptureUploadMenuItem");
        upload.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        overlay.MoreMenu.IsOpen = false;
        AssertSelection(result, box, CaptureAction.Upload);
    });

    [Fact]
    public Task MagnifierToggleKeepsToolbarBoundsAndEscapeFirstDismissesExactRegion() => StaThread.Run(() =>
    {
        using var session = NewSession();
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        SelectTopEdge(session, overlay);
        PumpLayout(overlay);
        var toggle = FindButton(overlay, "CaptureMagnifier");
        var toolbar = Descendants<Border>(overlay).Single(b => AutomationProperties.GetAutomationId(b) == "CaptureToolbar");
        var before = new Rect(toolbar.TranslatePoint(new Point(), overlay), toolbar.RenderSize);
        double width = toggle.ActualWidth;
        var magnifier = Assert.IsType<Grid>(toggle.Content);
        var indicator = magnifier.Children.OfType<TextBlock>().Single(icon => icon.Visibility == Visibility.Hidden);
        AssertIcon(indicator);
        AssertActionHelp(toggle);
        Assert.Equal($"{Ui.LoupeOff} (M)", AutomationProperties.GetName(toggle));
        Assert.Contains(Ui.LoupeOff, Assert.IsType<string>(toggle.ToolTip));

        Press(overlay, Key.M);
        PumpLayout(overlay);
        Assert.NotNull(session.ProbePoint);
        Assert.Equal($"{Ui.LoupeOn} (M)", AutomationProperties.GetName(toggle));
        Assert.Equal(Ui.LoupeOn, AutomationProperties.GetItemStatus(toggle));
        Assert.Contains(Ui.LoupeOn, Assert.IsType<string>(toggle.ToolTip));
        Assert.Equal(Visibility.Visible, indicator.Visibility);
        Assert.Equal(width, toggle.ActualWidth);
        Assert.Equal(before, new Rect(toolbar.TranslatePoint(new Point(), overlay), toolbar.RenderSize));

        Press(overlay, Key.M);
        Assert.Null(session.ProbePoint);
        Press(overlay, Key.G);
        Assert.True(overlay.EditingSize);
        Press(overlay, Key.Escape);
        Assert.False(overlay.EditingSize);
        Assert.False(result.IsCompleted);
        Assert.Same(FindButton(overlay, "CaptureCopy"), Keyboard.FocusedElement);
        Press(overlay, Key.Escape);
        Assert.True(result.IsCompletedSuccessfully);
        Assert.Null(result.GetAwaiter().GetResult());
    });

    [Theory]
    [InlineData(290)]
    [InlineData(900)]
    public Task MagnifierMenuIsAnchoredAndEscapeOnlyDismissesMenu(int width) => StaThread.Run(() =>
    {
        using var session = NewSession();
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        overlay.Width = width;
        PumpLayout(overlay);
        SelectTopEdge(session, overlay);
        PumpLayout(overlay);
        var toggle = FindButton(overlay, "CaptureMagnifier");
        Click(toggle);
        PumpLayout(overlay);
        Assert.True(overlay.LoupeMenu.IsOpen);
        Assert.Same(toggle, overlay.LoupeMenu.PlacementTarget);
        Assert.NotNull(session.ProbePoint);
        Assert.False(overlay.MoreMenu.IsOpen);
        var zoom = Assert.IsType<MenuItem>(overlay.LoupeMenu.Items[0]);
        zoom.IsSubmenuOpen = true;
        PumpLayout(overlay);
        var choice = Assert.IsType<MenuItem>(zoom.Items[0]);
        Assert.True(choice.Focus());
        Press(choice, Key.Escape);
        PumpLayout(overlay);
        overlay.CaptureEscape(repeat: true);
        Assert.False(zoom.IsSubmenuOpen);
        Assert.True(overlay.LoupeMenu.IsOpen);
        Assert.Same(zoom, Keyboard.FocusedElement);
        Assert.NotNull(session.ProbePoint);
        Assert.False(result.IsCompleted);
        Press(overlay.LoupeMenu, Key.Escape);
        PumpLayout(overlay);
        overlay.CaptureEscape(repeat: true);
        Assert.False(overlay.LoupeMenu.IsOpen);
        Assert.NotNull(session.ProbePoint);
        Assert.Same(toggle, Keyboard.FocusedElement);
        Assert.False(result.IsCompleted);
        Press(overlay, Key.M);
        Assert.Null(session.ProbePoint);
        Assert.False(overlay.LoupeMenu.IsOpen);
        Click(toggle);
        PumpLayout(overlay);
        Assert.True(overlay.LoupeMenu.IsOpen);
        Click(toggle);
        Assert.Null(session.ProbePoint);
        Assert.False(overlay.LoupeMenu.IsOpen);
    });

    private static SelectionSession NewSession(bool editOnEnter = false, ToolbarLayout? layout = null)
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var bounds = new PixelRect(work.X, work.Y, 300, 380);
        var pixels = new byte[CapturedFrame.ByteCount(bounds)];
        new Random(23).NextBytes(pixels);
        var frame = new CapturedFrame(bounds, pixels);
        return new SelectionSession([frame], [FrameBitmap.Create(frame)],
            cursorPosition: () => new PixelPoint(bounds.X + 25, bounds.Y + 8),
            preferences: new CapturePreferences { EditOnDone = editOnEnter, ToolbarLayout = layout });
    }

    private static OverlayWindow ActiveOverlay() => PresentationSource.CurrentSources.Cast<PresentationSource>()
        .Where(source => source.Dispatcher == Dispatcher.CurrentDispatcher)
        .Select(source => source.RootVisual).OfType<OverlayWindow>().Single();

    private static PixelRect SelectTopEdge(SelectionSession session, OverlayWindow overlay)
    {
        var box = new PixelRect(overlay.Display.X + 8, overlay.Display.Y, 230, 63);
        Assert.True(session.Resize(box));
        return box;
    }

    private static void AssertSelection(Task<Selection?> result, PixelRect bounds, CaptureAction action)
    {
        Assert.True(result.IsCompletedSuccessfully);
        var selection = result.GetAwaiter().GetResult();
        Assert.Equal(bounds, selection?.Bounds);
        Assert.Equal(action, selection?.Action);
    }

    private static void Press(UIElement target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        if (args.Handled) return;
        args.RoutedEvent = Keyboard.KeyDownEvent;
        target.RaiseEvent(args);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static Button FindButton(OverlayWindow overlay, string id) =>
        Descendants<Button>(overlay).Single(button => AutomationProperties.GetAutomationId(button) == id);

    private static void AssertActionHelp(FrameworkElement control)
    {
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)));
        Assert.True(ToolTipService.GetShowsToolTipOnKeyboardFocus(control));
        string help = Assert.IsType<string>(control.ToolTip);
        Assert.False(string.IsNullOrWhiteSpace(help));
        Assert.Equal(help, AutomationProperties.GetHelpText(control));
    }

    private static char AssertIcon(object content) =>
        Assert.Single(Assert.IsType<TextBlock>(content).Text);

    private static void PumpLayout(OverlayWindow overlay)
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        overlay.UpdateLayout();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var found in Descendants<T>(child)) yield return found;
        }
    }
}
