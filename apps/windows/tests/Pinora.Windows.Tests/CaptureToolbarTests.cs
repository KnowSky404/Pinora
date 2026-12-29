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
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task AdjustingAcrossASeamKeepsTheToolbarOnTheReleaseDisplayUntilItLeaves(bool reverse, bool overlap) =>
        StaThread.Run(() =>
        {
            var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
            var left = new PixelRect(work.X, work.Y + (overlap ? 100 : 0), 340, 300);
            var right = left with { X = left.Right - (overlap ? 140 : 0), Y = work.Y };
            CapturedFrame[] frames = [new(left, new byte[CapturedFrame.ByteCount(left)]),
                new(right, new byte[CapturedFrame.ByteCount(right)])];
            // Each endpoint belongs to one display. The bottom right can belong to both.
            PixelPoint a = new(right.X - 5, work.Y + 148), b = new(right.X + 4, work.Y + 90);
            var cursor = reverse ? b : a;
            using var session = new SelectionSession(frames, frames.Select(FrameBitmap.Create).ToArray(),
                cursorPosition: () => cursor);
            var result = session.Interact(Stopwatch.GetTimestamp());
            var overlays = PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher)
                .Select(s => s.RootVisual).OfType<OverlayWindow>().ToArray();
            var start = overlays.Single(w => w.Display.Contains(cursor));
            PumpLayout(start);
            session.Press(start, false);
            cursor = reverse ? a : b;
            var end = overlays.Single(w => w.Display.Contains(cursor));
            start.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 1, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

            void AssertHost(OverlayWindow host)
            {
                PumpLayout(host);
                var button = FindButton(host, "CaptureCopy");
                Assert.True(button.IsVisible);
                Assert.Same(button, Keyboard.FocusedElement);
                Assert.False(result.IsCompleted);
            }

            AssertHost(end);
            session.Adjust(Key.Right, ModifierKeys.None);
            AssertHost(end);
            session.Adjust(Key.Up, ModifierKeys.Control);
            AssertHost(end);
            session.Adjust(reverse ? Key.Right : Key.Left, ModifierKeys.Shift);
            AssertHost(start);
            Press(start, Key.C);
            AssertSelection(result, new(a.X + 1 + (reverse ? 10 : -10), b.Y - 1, 10, 60), CaptureAction.Copy);
        });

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
            Assert.Equal(compact
                ? new[] { "CaptureCancel", "CaptureToolsToggle", "CaptureMore", "CaptureMagnifier", "CaptureOutputOptions", "CaptureCopy" }
                : new[] { "CaptureCancel", "CaptureToolsToggle", "CaptureUndo", "CaptureRedo", "CaptureToolArrow",
                    "CaptureToolRectangle", "CaptureGroup-drawing", "CaptureToolText", "CaptureToolNumber", "CaptureToolMosaic",
                    "CaptureGroup-edit", "CaptureGroup-read", "CaptureGroup-file", "CapturePin", "CaptureGroup-more",
                    "CaptureMagnifier", "CaptureOutputOptions", "CaptureCopy" }, ids);
            Assert.Equal(ids.Length, ids.Distinct().Count());
            Assert.All(direct, AssertActionHelp);
            foreach (var button in direct)
                Assert.True(button.Content is TextBlock or Grid or System.Windows.Shapes.Path);
            var copy = FindButton(overlay, "CaptureCopy");
            Assert.Equal(Ui.CopySelectedImageEnter, copy.ToolTip);
            Assert.DoesNotContain("CaptureMagnifierOptions", ids);
            Assert.Equal(new Thickness(0), FindButton(overlay, "CaptureMagnifier").BorderThickness);

            Assert.False(FindButton(overlay, "CaptureOutputOptions").IsEnabled);
            if (!compact)
            {
                Assert.False(FindButton(overlay, "CaptureUndo").IsEnabled);
                Assert.False(FindButton(overlay, "CaptureRedo").IsEnabled);
                return;
            }
            var more = FindButton(overlay, "CaptureMore");
            Assert.Same(FindButton(overlay, "CaptureCopy"), Keyboard.FocusedElement);
            Click(more);
            PumpLayout(overlay);
            Assert.Equal("CaptureMoreMenu", AutomationProperties.GetAutomationId(overlay.MoreMenu));
            Assert.True(overlay.MoreMenu.IsOpen);
            var menuItems = overlay.MoreMenu.Items.Cast<MenuItem>().ToArray();
            Assert.Equal(ToolbarRegistry.Commands.Count(c => !c.Fixed), menuItems.Length);
            Assert.Equal(menuItems.Length, menuItems.Select(AutomationProperties.GetAutomationId).Distinct().Count());
            Assert.All(menuItems, AssertActionHelp);
            Assert.False(menuItems.Single(item => AutomationProperties.GetAutomationId(item) == "CaptureHistoryMenuItem").IsEnabled);
            Assert.All(menuItems, item =>
            {
                Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(item.Header)));
                Assert.NotNull(item.Icon);
            });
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
        Assert.Equal(editOnEnter ? Ui.CopySelectedImageC : Ui.CopySelectedImageEnter, copy.ToolTip);
        var initial = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
        Assert.Equal(editOnEnter ? Ui.AnnotateEnter : Ui.CopySelectedImageEnter, AutomationProperties.GetName(initial));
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
            var layout = ToolbarLayout.Default.Place("size", null).Swap("size", "pin")
                .Swap("file", "drawing").Swap("upload", "save");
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
            Assert.Equal(compact
                ? new[] { "CaptureCancel", "CaptureToolsToggle", "CaptureMore", "CaptureMagnifier", "CaptureOutputOptions", "CaptureCopy" }
                : new[] { "CaptureCancel", "CaptureToolsToggle", "CaptureUndo", "CaptureRedo", "CaptureToolArrow",
                    "CaptureToolRectangle", "CaptureGroup-file", "CaptureToolText", "CaptureToolNumber", "CaptureToolMosaic",
                    "CaptureGroup-edit", "CaptureGroup-read", "CaptureGroup-drawing", "CaptureSize", "CaptureGroup-more",
                    "CapturePin", "CaptureMagnifier", "CaptureOutputOptions", "CaptureCopy" }, direct.Select(AutomationProperties.GetAutomationId));
            Assert.All(direct, AssertActionHelp);

            var trigger = FindButton(overlay, compact ? "CaptureMore" : "CaptureGroup-file");
            var previous = FindButton(overlay, compact ? "CaptureToolsToggle" : "CaptureToolRectangle");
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
            Assert.Equal(new[] { "CaptureUploadMenuItem", "CaptureQuickSaveMenuItem", "CaptureSaveMenuItem" },
                items.Skip(compact ? 4 : 0).Take(3).Select(AutomationProperties.GetAutomationId));
            Assert.All(items, AssertActionHelp);
            Assert.All(items, item => Assert.NotNull(item.Icon));
            if (compact) Assert.Contains(ToolbarLabels.Group("edit"), AutomationProperties.GetHelpText(items[0]));
            var first = items.First(item => item.IsEnabled);
            Assert.True(first.Focus());
            Press(first, Key.Escape);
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
        var layout = ToolbarLayout.Default.Place("ocr", null).Swap("ocr", "pin");
        using var session = NewSession(layout: direct ? layout : layout.Place("ocr", "read"));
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

    [Theory]
    [InlineData(900, false)]
    [InlineData(900, true)]
    [InlineData(290, false)]
    public Task EllipseFromFileOrPrimaryEntersInlineWithoutSaving(int width, bool promote) => StaThread.Run(() =>
    {
        var layout = ToolbarLayout.Default.Place("ellipse", promote ? null : "file");
        using var session = NewSession(layout: layout);
        EditorWindow? editor = null;
        int opened = 0;
        session.CreateEditor = (choice, image) =>
        {
            opened++;
            Assert.Equal(CaptureAction.Edit, choice.Action);
            return editor = new EditorWindow(image, (_, _, _) => throw new InvalidOperationException("Unexpected output"),
                new() { ToolbarLayout = layout });
        };
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        overlay.Width = width;
        PumpLayout(overlay);
        var box = SelectTopEdge(session, overlay);
        PumpLayout(overlay);
        // Dispatch like a real WPF click so the asynchronous crop resumes on the overlay's UI thread.
        if (promote) overlay.Dispatcher.Invoke(() => Click(FindButton(overlay, "CaptureToolEllipse")), DispatcherPriority.Normal);
        else
        {
            Click(FindButton(overlay, width == 290 ? "CaptureMore" : "CaptureGroup-file"));
            PumpLayout(overlay);
            var item = overlay.MoreMenu.Items.OfType<MenuItem>().Single(i =>
                AutomationProperties.GetAutomationId(i) == "CaptureToolEllipseMenuItem");
            Assert.IsType<System.Windows.Shapes.Path>(item.Icon);
            overlay.Dispatcher.Invoke(() => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)), DispatcherPriority.Normal);
            overlay.MoreMenu.IsOpen = false;
        }
        var deadline = Stopwatch.StartNew();
        while (editor == null && !result.IsCompleted && deadline.Elapsed.TotalSeconds < 5) PumpLayout(overlay);
        if (result.IsFaulted) result.GetAwaiter().GetResult();
        Assert.False(result.IsCompleted);
        Assert.Equal(1, opened);
        Assert.NotNull(editor);
        Assert.True(editor.ToolButton(MarkTool.Ellipse).IsChecked);
        Assert.False(editor.Layer.CanUndo);
        Click(editor.CancelCommand);
        Assert.False(result.IsCompleted);
        Press(overlay, Key.C);
        AssertSelection(result, box, CaptureAction.Copy);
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
        var more = FindButton(overlay, "CaptureMore");
        Assert.Same(copy, Keyboard.FocusedElement);
        Assert.True(copy.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
        var cancel = FindButton(overlay, "CaptureCancel");
        Assert.Same(cancel, Keyboard.FocusedElement);
        Assert.True(cancel.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
        var tools = FindButton(overlay, "CaptureToolsToggle");
        Assert.Same(tools, Keyboard.FocusedElement);
        Assert.True(tools.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
        Assert.Same(more, Keyboard.FocusedElement);
        Press(more, Key.Enter);
        PumpLayout(overlay);
        Assert.True(overlay.MoreMenu.IsOpen);
        Assert.False(result.IsCompleted);
        var item = overlay.MoreMenu.Items.OfType<MenuItem>().Single(i =>
            AutomationProperties.GetAutomationId(i) == "CaptureAnnotateMenuItem");
        Assert.True(item.Focus());
        Press(item, Key.Enter);
        PumpLayout(overlay);
        AssertSelection(result, box, CaptureAction.Edit);
    });

    [Theory]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", false)]
    public Task ShortScrollSelectionCanBeExtendedOrCopiedWithoutRecapture(string language, bool extend) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            using var session = NewSession();
            var result = session.Interact(Stopwatch.GetTimestamp());
            var overlay = ActiveOverlay();
            var box = new PixelRect(overlay.Display.X + 8, overlay.Display.Y, 230, 31);
            Assert.True(session.Resize(box));
            PumpLayout(overlay);
            var more = FindButton(overlay, "CaptureMore");
            Assert.True(more.Focus());
            if (extend) Press(more, Key.L);
            else
            {
                Press(more, Key.Enter);
                PumpLayout(overlay);
                var scroll = overlay.MoreMenu.Items.OfType<MenuItem>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "CaptureScrollMenuItem");
                Assert.True(scroll.Focus());
                Press(scroll, Key.Enter);
            }
            PumpLayout(overlay);
            Assert.False(result.IsCompleted);
            Assert.Same(more, Keyboard.FocusedElement);
            var warning = Assert.Single(Descendants<TextBlock>(overlay), t => t.IsVisible && t.Text == Ui.ScrollSelectionSize);
            Assert.Equal(TextWrapping.Wrap, warning.TextWrapping);

            if (!extend)
            {
                Press(more, Key.C);
                AssertSelection(result, box, CaptureAction.Copy);
                return;
            }

            session.Adjust(Key.Down, ModifierKeys.Control);
            PumpLayout(overlay);
            Assert.False(result.IsCompleted);
            Assert.DoesNotContain(Descendants<TextBlock>(overlay), t => t.IsVisible && t.Text == Ui.ScrollSelectionSize);
            Press(FindButton(overlay, "CaptureCopy"), Key.L);
            AssertSelection(result, box with { Height = 32 }, CaptureAction.Scroll);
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

    [Theory]
    [InlineData(290)]
    [InlineData(900)]
    public Task HiddenGroupsStayOutOfMenusButKeyboardActionsRemainAvailable(int width) => StaThread.Run(() =>
    {
        var layout = ToolbarLayout.Default.SetHidden("drawing", true).SetHidden("upload", true)
            .SetHidden("magnifier", true).SetHidden("tools-toggle", true).SetHidden("arrow", true);
        using var session = NewSession(layout: layout);
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        overlay.Width = width;
        PumpLayout(overlay);
        var box = SelectTopEdge(session, overlay);
        PumpLayout(overlay);
        var ids = Descendants<Button>(overlay).Where(b => b.IsVisible).Select(AutomationProperties.GetAutomationId);
        Assert.Empty(ids.Intersect(["CaptureToolArrow", "CaptureGroup-drawing", "CaptureMagnifier", "CaptureToolsToggle"]));
        Click(FindButton(overlay, width == 290 ? "CaptureMore" : "CaptureGroup-file"));
        PumpLayout(overlay);
        var items = overlay.MoreMenu.Items.Cast<MenuItem>().Select(AutomationProperties.GetAutomationId);
        Assert.Contains("CaptureSaveMenuItem", items);
        Assert.Empty(items.Intersect(["CaptureToolArrowMenuItem", "CaptureToolEllipseMenuItem", "CaptureUploadMenuItem"]));
        Press(overlay.MoreMenu, Key.Escape);
        PumpLayout(overlay);
        Press(overlay, Key.M);
        Assert.NotNull(session.ProbePoint);
        Press(overlay, Key.M);
        Press(overlay, Key.E);
        AssertSelection(result, box, CaptureAction.Edit);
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
    [InlineData(Key.Escape)]
    [InlineData(Key.Enter)]
    public Task PresetKeysLeaveTheExactSizeDraftAlone(Key dropdownKey) => StaThread.Run(() =>
    {
        using var session = NewSession();
        var result = session.Interact(Stopwatch.GetTimestamp());
        var overlay = ActiveOverlay();
        PumpLayout(overlay);
        var original = SelectTopEdge(session, overlay);
        Press(overlay, Key.D);
        PumpLayout(overlay);
        var fields = Assert.Single(Descendants<RegionFields>(overlay));
        var width = Descendants<TextBox>(fields).Single(box => AutomationProperties.GetName(box) == Ui.Width);
        var presets = Assert.Single(Descendants<ComboBox>(fields));
        presets.Text = "Sample";
        Click(Descendants<Button>(fields).Single(button => Equals(button.Content, Ui.Store)));
        Assert.Single(presets.Items);
        width.Text = "127";
        var name = Assert.IsType<TextBox>(presets.Template.FindName("PART_EditableTextBox", presets));
        Assert.True(name.Focus());
        if (dropdownKey == Key.Enter) Press(name, Key.Enter);
        Assert.True(overlay.EditingSize);
        presets.IsDropDownOpen = true;
        PumpLayout(overlay);
        Assert.True(presets.IsDropDownOpen);
        Press(name, dropdownKey);
        PumpLayout(overlay);
        Assert.False(presets.IsDropDownOpen);
        Assert.True(overlay.EditingSize);
        Assert.Equal("127", width.Text);
        Assert.False(result.IsCompleted);

        if (dropdownKey == Key.Enter)
        {
            Assert.True(width.Focus());
            Press(width, Key.Enter);
        }
        else Press(name, Key.Escape);
        Assert.False(overlay.EditingSize);
        Press(overlay, Key.C);
        AssertSelection(result, dropdownKey == Key.Enter ? original with { Width = 127 } : original, CaptureAction.Copy);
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
