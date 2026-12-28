using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class AnnotationToolbarTests
{
    public enum Host { Editor, Inline, Pin }

    [Theory]
    [InlineData(Host.Editor, "en-US")]
    [InlineData(Host.Inline, "zh-CN")]
    [InlineData(Host.Pin, "en-US")]
    public Task ClassifiedToolsPreserveSelectionFocusAndFixedOutputs(Host context, string language) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var layout = ToolbarLayout.Default.Place("rectangle", null).Swap("rectangle", "text")
                .Swap("select", "polyline").Place("undo", "edit").Place("redo", "edit")
                .Place("ellipse", "file").Swap("file", "read");
            int outputs = 0;
            var editor = new EditorWindow(new Whiteboard(100, 100, false).Create(), (_, _, _) =>
            {
                outputs++;
                return Task.FromResult(false);
            }, new() { ToolbarLayout = layout });
            var host = context == Host.Editor ? editor : new Window
            {
                Content = editor.InlineTools(context == Host.Pin)
            };
            try
            {
                host.Width = 900;
                host.Show();
                host.UpdateLayout();
                editor.FitToolbar(900);
                Assert.True(editor.ToolButton(MarkTool.Rectangle).IsVisible);
                Assert.True(editor.Commands.Children.IndexOf(editor.ToolButton(MarkTool.Rectangle)) <
                    editor.Commands.Children.IndexOf(Launcher(editor, "file")));
                Click(Launcher(editor, "file"));
                Choose(editor, "AnnotationToolEllipseMenuItem");
                Assert.True(editor.ToolButton(MarkTool.Ellipse).IsChecked);
                Assert.Equal(0, outputs);
                var drawing = Launcher(editor, "drawing");
                Assert.True(drawing.Focus());
                Press(drawing, Key.Enter);
                Pump();
                var menu = editor.AnnotationMenu;
                Assert.True(menu.IsOpen);
                Assert.Equal(new[] { "AnnotationToolSelectMenuItem", "AnnotationToolPolylineMenuItem" },
                    menu.Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId)
                        .Where(id => id is "AnnotationToolSelectMenuItem" or "AnnotationToolPolylineMenuItem"));
                Press(menu, Key.Escape);
                Pump();
                Assert.False(menu.IsOpen);
                Assert.Same(drawing, Keyboard.FocusedElement);
                Assert.True(host.IsVisible);

                Click(drawing);
                Choose(editor, "AnnotationToolPolylineMenuItem");
                Assert.True(editor.ToolButton(MarkTool.Polyline).IsChecked);
                Assert.False(editor.ToolButton(MarkTool.Arrow).IsChecked);
                editor.Vertex(new(10, 10), false);
                editor.Vertex(new(80, 10), false);
                editor.Vertex(new(80, 10), true);
                var edit = Launcher(editor, "edit");
                Click(edit);
                Choose(editor, "AnnotationAction-undoMenuItem");
                editor.Vertex(new(10, 40), false);
                Click(edit);
                Assert.False(Item(editor, "AnnotationAction-redoMenuItem").IsEnabled);
                Choose(editor, "AnnotationAction-undoMenuItem");
                Click(edit);
                Choose(editor, "AnnotationAction-redoMenuItem");
                Assert.NotNull(editor.Layer.Hit(new(40, 10), 2));

                host.MinWidth = 0;
                host.Width = 290;
                Pump();
                editor.FitToolbar(290);
                host.UpdateLayout();
                Assert.InRange(editor.Commands.ActualWidth, 1, 290);
                Assert.True(editor.CancelCommand.IsVisible && editor.CopyCommand.IsVisible);
                Assert.Same(editor.CopyCommand, editor.Commands.Children.OfType<Button>().Last());
                Assert.True(editor.ExportButton.IsVisible);
                Assert.Equal(context != Host.Pin, editor.ExportButton.IsEnabled);
                Assert.Equal(context == Host.Pin, editor.Commands.Children.OfType<Button>().Any(b =>
                    b.IsVisible && AutomationProperties.GetAutomationId(b) == "AnnotationApplyToPin"));
                Click(Launcher(editor, "rescue"));
                var items = menu.Items.OfType<MenuItem>().ToArray();
                Assert.Equal(ToolbarRegistry.Commands.Count(c => !c.Fixed), items.Length);
                Assert.Equal(items.Length, items.Select(AutomationProperties.GetAutomationId).Distinct().Count());
                Assert.All(items, item =>
                {
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(item)));
                    Assert.True(ToolTipService.GetShowsToolTipOnKeyboardFocus(item));
                    Assert.True(item.Icon is TextBlock { Text.Length: 1 } or System.Windows.Shapes.Path);
                    Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(item.Header)));
                });
                Assert.True(Item(editor, "AnnotationToolPolylineMenuItem").IsChecked);
                Assert.True(Item(editor, "AnnotationAction-saveMenuItem").IsEnabled);
                Assert.False(Item(editor, "AnnotationAction-sizeMenuItem").IsEnabled);
                Assert.True(Item(editor, "AnnotationAction-pinMenuItem").IsEnabled);
                Choose(editor, "AnnotationToolRectangleMenuItem");
                host.Width = 900;
                Pump();
                editor.FitToolbar(900);
                Assert.True(editor.ToolButton(MarkTool.Rectangle).IsChecked);
                Assert.True(editor.ToolButton(MarkTool.Rectangle).IsVisible);
                Assert.Equal(0, outputs);
            }
            finally
            {
                editor.Close();
                if (host != editor) host.Close();
            }
        });

    [Theory]
    [InlineData(Host.Editor)]
    [InlineData(Host.Inline)]
    [InlineData(Host.Pin)]
    public Task HiddenToolsKeepKeyboardSelectionExclusiveAndDoNotReappearInOverflow(Host context) =>
        StaThread.Run(() =>
        {
            var layout = ToolbarLayout.Default.SetHidden("arrow", true).SetHidden("drawing", true)
                .SetHidden("tools-toggle", true).SetHidden("output-options", true)
                .SetHidden("pin", true).SetHidden("upload", true);
            var editor = new EditorWindow(new Whiteboard(100, 100, false).Create(),
                (_, _, _) => Task.FromResult(false), new() { ToolbarLayout = layout });
            var host = context == Host.Editor ? editor : new Window { Content = editor.InlineTools(context == Host.Pin) };
            if (host != editor) host.PreviewKeyDown += (_, e) => editor.InlineKey(e);
            try
            {
                host.Width = 900;
                host.Show();
                editor.FitToolbar(900);
                host.UpdateLayout();
                Assert.True(editor.ToolButton(MarkTool.Arrow).IsChecked);
                Assert.False(editor.ToolButton(MarkTool.Arrow).IsVisible);
                Assert.False(editor.PinCommand.IsVisible || editor.ExportButton.IsVisible);
                Assert.Equal(context == Host.Pin, editor.Commands.Children.OfType<Button>().Any(b =>
                    b.IsVisible && AutomationProperties.GetAutomationId(b) == "AnnotationApplyToPin"));
                for (int i = 0; i < 2; i++)
                {
                    editor.ToolButton(MarkTool.Rectangle).IsChecked = true;
                    Assert.True(editor.ToolButton(MarkTool.Rectangle).IsVisible);
                    Press(host, Key.V);
                    Assert.Same(editor.ToolButton(MarkTool.Select), Assert.Single(
                        editor.Commands.Children.OfType<RadioButton>(), b => b.IsChecked == true));
                    Assert.False(editor.ToolButton(MarkTool.Select).IsVisible);
                }
                editor.FitToolbar(210);
                host.UpdateLayout();
                Click(Launcher(editor, "rescue"));
                var ids = editor.AnnotationMenu.Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId);
                Assert.DoesNotContain("AnnotationToolArrowMenuItem", ids);
                Assert.DoesNotContain("AnnotationToolSelectMenuItem", ids);
                Assert.DoesNotContain("AnnotationAction-uploadMenuItem", ids);
                Choose(editor, "AnnotationToolTextMenuItem");
                Assert.True(editor.ToolButton(MarkTool.Text).IsChecked);
                Assert.False(editor.ToolButton(MarkTool.Select).IsChecked);
            }
            finally
            {
                editor.Close();
                if (host != editor) host.Close();
            }
        });

    [Fact]
    public Task ClassifiedUploadReachesTheSameReviewCallbackWithTheSamePixels() => StaThread.Run(() =>
    {
        static byte[] Render(bool grouped)
        {
            var layout = grouped ? ToolbarLayout.Default : ToolbarLayout.Default.Place("upload", null);
            var calls = new List<CaptureAction>();
            byte[] pixels = [];
            var editor = new EditorWindow(new Whiteboard(64, 48, false).Create(), (action, image, _) =>
            {
                calls.Add(action);
                pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                return Task.FromResult(false);
            }, new() { ToolbarLayout = layout });
            try
            {
                editor.Show();
                editor.Layer.Add(MarkTool.Redact, editor.Layer.Create(MarkTool.Redact,
                    [new(8, 8), new(24, 24)], Brushes.Black, 3, ""));
                editor.Dispatcher.InvokeAsync(() =>
                {
                    if (!grouped) Click(editor.UploadCommand);
                    else
                    {
                        Click(Launcher(editor, "file"));
                        var item = Item(editor, "AnnotationAction-uploadMenuItem");
                        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        editor.AnnotationMenu.IsOpen = false;
                    }
                });
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (calls.Count == 0 && DateTime.UtcNow < deadline) Pump();
                Assert.Equal(CaptureAction.Upload, Assert.Single(calls));
                Assert.Equal(64 * 48 * 4, pixels.Length);
                Assert.Equal(0, pixels[(12 * 64 + 12) * 4]);
                return pixels;
            }
            finally { editor.Close(); }
        }
        Assert.Equal(Render(false), Render(true));
    });

    private static Button Launcher(EditorWindow editor, string id) =>
        editor.Commands.Children.OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == $"AnnotationGroup-{id}");

    private static MenuItem Item(EditorWindow editor, string id) =>
        editor.AnnotationMenu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == id);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Choose(EditorWindow editor, string id)
    {
        var item = Item(editor, id);
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        editor.AnnotationMenu.IsOpen = false;
        Pump();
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

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
}
