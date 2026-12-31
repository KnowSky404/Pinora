using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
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
public sealed class PolylineHandoffTests
{
    private static readonly Point[] Vertices = [new(20, 20), new(110, 20), new(110, 80)];

    [Theory]
    [InlineData("direct")]
    [InlineData("menu")]
    [InlineData("default")]
    [InlineData("keyboard")]
    public Task SwitchingToolsCommitsOnlyClickedVerticesWithTheOriginalStyle(string path) => StaThread.Run(() =>
    {
        int outputs = 0;
        var editor = new EditorWindow(new Whiteboard(320, 180, false).Create(),
            (_, _, _) => { outputs++; return Task.FromResult(false); });
        try
        {
            editor.Show();
            editor.FitToolbar(1000);
            editor.UpdateLayout();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            Draw(editor, view);
            Hover(view);
            Assert.Equal(4, view.Preview!.Points.Length);
            switch (path)
            {
                case "direct":
                    var rectangle = editor.ToolButton(MarkTool.Rectangle);
                    Assert.True(rectangle.IsVisible);
                    rectangle.IsChecked = true;
                    Click(rectangle);
                    AssertActive(editor, MarkTool.Rectangle);
                    break;
                case "menu":
                    Choose(editor, "drawing", "AnnotationToolEllipseMenuItem");
                    AssertActive(editor, MarkTool.Ellipse);
                    break;
                case "default":
                    Choose(editor, "drawing", "AnnotationAction-annotateMenuItem");
                    AssertActive(editor, MarkTool.Arrow);
                    break;
                default:
                    Press(view, Key.V);
                    AssertActive(editor, MarkTool.Select);
                    break;
            }
            CheckHistory(editor, view);
            Assert.Equal(0, outputs);
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData("one", "zh-CN", false)]
    [InlineData("color", "en-US", false)]
    [InlineData("color", "zh-CN", true)]
    [InlineData("limit", "zh-CN", false)]
    public Task RejectedSwitchKeepsTheDraftAndExplainsRecovery(string failure, string language, bool menu) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var editor = new EditorWindow(new Whiteboard(320, 180, false).Create(), (_, _, _) => throw new InvalidOperationException());
        try
        {
            editor.Show();
            editor.FitToolbar(1000);
            editor.UpdateLayout();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            if (failure == "limit")
            {
                var line = editor.Layer.Create(MarkTool.Line, [new(5, 150), new(30, 150)], Brushes.Black, 2, "");
                for (int i = 0; i < 512; i++) editor.Layer.Add(MarkTool.Line, line);
                Assert.False(editor.Layer.CanAdd);
            }
            Draw(editor, view, failure == "one" ? 1 : 3);
            if (failure == "color")
            {
                editor.CustomColor.Text = "#oops";
                Press(view, Key.E);
                Assert.Equal(Visibility.Collapsed, editor.HeaderScroll.Visibility);
            }
            Hover(view);
            if (menu)
            {
                Click(editor.Commands.Children.OfType<Button>().Single(b =>
                    AutomationProperties.GetAutomationId(b) == "AnnotationGroup-drawing"));
                editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var item = editor.AnnotationMenu.Items.OfType<MenuItem>().Single(i =>
                    AutomationProperties.GetAutomationId(i) == "AnnotationToolSelectMenuItem");
                Assert.True(item.Focus());
                var peer = UIElementAutomationPeer.CreatePeerForElement(item)!;
                Assert.IsAssignableFrom<IInvokeProvider>(peer.GetPattern(PatternInterface.Invoke)).Invoke();
                StaThread.Until(() => !editor.AnnotationMenu.IsOpen && editor.Status.Text == Ui.InvalidHexColor);
                editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            else Press(view, Key.V);
            AssertActive(editor, MarkTool.Polyline);
            Assert.True(editor.Undo.IsEnabled);
            Assert.Equal(failure == "limit", editor.Layer.CanUndo);
            Assert.Equal(failure == "one" ? Vertices[..1] : Vertices, view.Preview!.Points);
            Assert.Null(editor.Layer.Hit(new(22, 20), 2));
            if (failure == "limit")
            {
                Assert.Contains(Ui.AnnotationLimitReachedRemoveAMark, editor.Status.Text);
                Assert.Contains("Esc", editor.Status.Text);
                Press(view, Key.Escape);
                Assert.Null(view.Preview);
                Assert.DoesNotContain(Ui.AnnotationLimitReachedRemoveAMark, editor.Status.Text);
                Assert.Empty(editor.CompletionHint.Text);
                Click(editor.Undo);
                Assert.True(editor.Layer.CanAdd);
                editor.ToolButton(MarkTool.Rectangle).IsChecked = true;
                AssertActive(editor, MarkTool.Rectangle);
                return;
            }
            if (failure == "color")
            {
                Assert.Equal(Ui.InvalidHexColor, editor.Status.Text);
                Assert.True(editor.CustomColor.IsKeyboardFocusWithin);
                var field = Assert.IsType<TextBox>(Keyboard.FocusedElement);
                Assert.Equal("#oops", field.SelectedText);
                editor.FocusDrawing();
                Press(view, Key.E);
                Assert.False(editor.CustomColor.IsVisible);
                Hover(view);
                Assert.Equal(4, view.Preview!.Points.Length);
                editor.BeginAt(view, new Point(160, 100), default, 1);
                Assert.True(editor.CustomColor.IsVisible);
                Assert.Same(field, Keyboard.FocusedElement);
                Assert.Equal("#oops", field.SelectedText);
                Assert.Equal(Vertices, view.Preview!.Points);
                editor.CustomColor.Text = "#0177AA";
                Assert.NotEqual(Ui.InvalidHexColor, editor.Status.Text);
            }
            else
            {
                Assert.Contains("Esc", editor.Status.Text);
                foreach (var point in Vertices[1..]) editor.BeginAt(view, point, default, 1);
                Assert.Empty(editor.Status.Text);
                Assert.Contains("Enter", editor.CompletionHint.Text);
            }
            editor.ToolButton(MarkTool.Rectangle).IsChecked = true;
            AssertActive(editor, MarkTool.Rectangle);
            CheckHistory(editor, view);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task ReopeningOptionsAndChangingLayoutDoNotFinishOrDiscardTheDraft() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(320, 180, false).Create(), (_, _, _) => throw new InvalidOperationException());
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            Draw(editor, view);
            Press(view, Key.E);
            Assert.Equal(Visibility.Collapsed, editor.HeaderScroll.Visibility);
            editor.FitToolbar(210);
            editor.UpdateLayout();
            Choose(editor, "rescue", "AnnotationToolPolylineMenuItem");
            Assert.Equal(Visibility.Visible, editor.HeaderScroll.Visibility);
            editor.FitToolbar(1000);
            AssertActive(editor, MarkTool.Polyline);
            Assert.False(editor.Layer.CanUndo);
            Assert.True(view.Focus());
            Press(view, Key.Back);
            Assert.Equal(Vertices[..2], view.Preview!.Points);
            Press(view, Key.Enter);
            AssertActive(editor, MarkTool.Polyline);
            Assert.Null(view.Preview);
            Assert.Equal(Vertices[..2], editor.Layer.Hit(new(22, 20), 2)!.Points);
            Click(editor.Undo);
            Assert.False(editor.Layer.CanUndo);
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task GuidanceTracksClicksAndUndoButNeverTheHoverPoint(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var editor = new EditorWindow(new Whiteboard(480, 320, false).Create(), (_, _, _) => throw new InvalidOperationException());
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            Draw(editor, view, 1);
            string first = editor.CompletionHint.Text;
            Assert.Contains("Esc", first);
            Assert.DoesNotContain("Enter", first);
            editor.BeginAt(view, Vertices[1], default, 1);
            string two = editor.CompletionHint.Text;
            Assert.Contains("2", two);
            Assert.Contains("Enter", two);
            Assert.Contains("Backspace", two);
            Hover(view);
            Assert.Equal(two, editor.CompletionHint.Text);
            editor.BeginAt(view, Vertices[2], default, 1);
            Assert.Contains("3", editor.CompletionHint.Text);
            Press(view, Key.Back);
            Assert.Equal(two, editor.CompletionHint.Text);
            Click(editor.Undo);
            Assert.Equal(first, editor.CompletionHint.Text);
            Press(view, Key.Escape);
            Assert.Empty(editor.CompletionHint.Text);
            Assert.False(editor.Layer.CanUndo || editor.Layer.CanRedo);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task CaptureSelectionShortcutDoesNotCopy() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var display = new PixelRect(work.X, work.Y, 760, 420);
        var source = new Whiteboard(display.Width, display.Height, false).Create();
        var overlay = new OverlayWindow(display, source);
        int outputs = 0;
        var editor = new EditorWindow(source, (_, _, _) => { outputs++; return Task.FromResult(false); });
        try
        {
            overlay.ShowOnDisplay();
            overlay.ShowActions(display);
            overlay.BeginAnnotation(editor, display, true);
            Assert.True(overlay.Activate());
            CheckInline(editor);
            Assert.Equal(0, outputs);
        }
        finally
        {
            editor.Close();
            overlay.EndAnnotation();
            overlay.Close();
        }
    });

    [Fact]
    public Task PinSelectionShortcutDoesNotApplyOrCopy() => StaThread.Run(() =>
    {
        var source = new Whiteboard(320, 180, false).Create();
        int outputs = 0;
        var pins = new PinWindows
        {
            Output = (_, _) => outputs++,
            CopyImage = (_, _) => { outputs++; return Task.CompletedTask; }
        };
        try
        {
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.Single(pin.OwnedWindows.OfType<EditorWindow>());
            Assert.True(pin.Activate());
            CheckInline(editor);
            Assert.Same(source, pin.Snapshot().Image);
            Assert.Equal(0, outputs);
        }
        finally { pins.CloseAll(); }
    });

    private static void CheckInline(EditorWindow editor)
    {
        editor.FocusDrawing();
        var view = Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement);
        Draw(editor, view);
        Assert.Contains("Backspace", editor.CompletionHint.Text);
        Press(view, Key.V);
        Assert.DoesNotContain("Backspace", editor.CompletionHint.Text);
        AssertActive(editor, MarkTool.Select);
        CheckHistory(editor, view);
        Assert.True(editor.IsEnabled);
        Assert.False(editor.Accepted);
    }

    private static void Draw(EditorWindow editor, AnnotationSurface view, int count = 3)
    {
        editor.ToolButton(MarkTool.Polyline).IsChecked = true;
        editor.Stroke.Value = 6;
        editor.Pattern.SelectedItem = LinePattern.Dashed;
        editor.UseCustomColor.IsChecked = true;
        editor.CustomColor.Text = "#0177AA";
        foreach (var point in Vertices[..count]) editor.BeginAt(view, point, default, 1);
        Assert.Same(view, Keyboard.FocusedElement);
    }

    private static void CheckHistory(EditorWindow editor, AnnotationSurface view)
    {
        Assert.Null(view.Preview);
        var mark = editor.Layer.Hit(new(22, 20), 2);
        Assert.NotNull(mark);
        Assert.Equal(MarkTool.Polyline, mark.Tool);
        Assert.Equal(Vertices, mark.Points);
        Assert.Equal(6, mark.Appearance!.Width);
        Assert.Equal(LinePattern.Dashed, mark.Appearance.Pattern);
        Assert.Equal(Color.FromRgb(1, 119, 170), Assert.IsType<SolidColorBrush>(mark.Appearance.Color).Color);
        Click(editor.Undo);
        Assert.False(editor.Layer.CanUndo);
        Assert.True(editor.Redo.IsEnabled);
        Assert.Null(editor.Layer.Hit(new(22, 20), 2));
        Click(editor.Redo);
        Assert.Same(mark, editor.Layer.Hit(new(22, 20), 2));
    }

    private static void AssertActive(EditorWindow editor, MarkTool tool) =>
        Assert.Same(editor.ToolButton(tool), Assert.Single(editor.Commands.Children.OfType<RadioButton>(), b => b.IsChecked == true));

    private static void Choose(EditorWindow editor, string group, string id)
    {
        Click(editor.Commands.Children.OfType<Button>().Single(b =>
            AutomationProperties.GetAutomationId(b) == "AnnotationGroup-" + group));
        var item = editor.AnnotationMenu.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == id);
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        editor.AnnotationMenu.IsOpen = false;
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Hover(AnnotationSurface view) =>
        view.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseMoveEvent });

    private static void Click(UIElement button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Press(AnnotationSurface view, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        view.RaiseEvent(e);
        Assert.True(e.Handled);
    }
}
