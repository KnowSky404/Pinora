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
public sealed class SelectionLayoutTests
{
    private static void Layout(Window host)
    {
        host.UpdateLayout();
        host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void CheckSlot(EditorWindow editor, Window host, bool selected)
    {
        Layout(host);
        Assert.Same(host, Window.GetWindow(editor.SelectionSlot));
        Assert.True(editor.SelectionSlot.IsVisible);
        Assert.Equal(!selected, editor.SelectionHint.IsVisible);
        Assert.Equal(selected, editor.SelectionBar.IsVisible);
        Assert.Equal(Visibility.Collapsed, selected ? editor.SelectionHint.Visibility : editor.SelectionBar.Visibility);
        Assert.NotEqual(Ui.EditMark, editor.Status.Text);
    }

    private static void CheckHit(Window host, FrameworkElement element)
    {
        Assert.True(element.IsVisible && element.IsEnabled);
        element.BringIntoView();
        Layout(host);
        var center = element.TranslatePoint(new(element.ActualWidth / 2, element.ActualHeight / 2), host);
        DependencyObject? input = host.InputHitTest(center) as DependencyObject;
        while (input is FrameworkContentElement content) input = content.Parent;
        var hit = Assert.IsAssignableFrom<Visual>(input);
        Assert.True(hit == element || element.IsAncestorOf(hit), $"{element.Name} hit {hit.GetType().Name}");
    }

    private static void ExerciseSelection(EditorWindow editor, Window host, AnnotationSurface view)
    {
        var layer = editor.Layer;
        var text = layer.Create(MarkTool.Text, [new(50, 50)], Brushes.Crimson, 3, "111");
        layer.Add(text.Tool, text);
        layer.Add(MarkTool.Number, layer.Create(MarkTool.Number, [new(280, 60)], Brushes.Blue, 2, "步骤"));
        layer.Add(MarkTool.Line, layer.Create(MarkTool.Line, [new(30, 180), new(350, 180)], Brushes.Red, 4, ""));
        editor.ToolButton(MarkTool.Select).IsChecked = true;
        CheckSlot(editor, host, false);
        double promptHeight = editor.SelectionSlot.ActualHeight;

        // Reproduce dragging an existing label while Text is still the active drawing tool.
        editor.ToolButton(MarkTool.Text).IsChecked = true;
        Layout(host);
        Assert.False(editor.SelectionSlot.IsVisible);
        // Drive the actual capture/preview/release route without moving the user's cursor.
        var canvasHost = Window.GetWindow(view);
        var start = Mouse.GetPosition(canvasHost) - new Vector(18, 10);
        editor.BeginAt(view, new(text.Bounds.Left + 3, text.Bounds.Top + 3), start, 1);
        Assert.True(view.IsMouseCaptured);
        view.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseMoveEvent });
        Assert.NotEqual(default, view.Offset);
        CheckSlot(editor, host, true);
        double dragHeight = editor.SelectionSlot.ActualHeight;
        if (editor.SelectionSlot.ActualWidth >= 700)
            Assert.InRange(Math.Abs(dragHeight - promptHeight), 0, 2);
        if (editor.SelectionSlot.ActualWidth <= 330)
            Assert.True(dragHeight > promptHeight);
        view.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        Assert.False(view.IsMouseCaptured);
        CheckSlot(editor, host, true);
        Assert.Equal(dragHeight, editor.SelectionSlot.ActualHeight, 3);
        Assert.Equal("111", editor.EditText.Text);
        Assert.Equal(Ui.EditMark, editor.SelectionBar.ToolTip);
        Assert.Equal(Ui.EditMark, AutomationProperties.GetHelpText(editor.SelectionBar));
        CheckHit(host, editor.EditText);
        CheckHit(host, editor.EditFontFace);
        CheckHit(host, editor.EditFontPixels);
        CheckHit(host, editor.ApplyEdit);
        editor.EditText.Text = " ";
        CheckSlot(editor, host, true);
        Assert.True(editor.Status.IsVisible);
        Assert.Equal(Ui.EmptyAnnotation, editor.Status.Text);
        Assert.False(editor.ApplyEdit.IsEnabled);
        editor.EditText.Text = "111";
        CheckSlot(editor, host, true);
        Assert.Empty(editor.Status.Text);
        editor.EditColor.Text = "#ZZZZZZ";
        Assert.Equal(Ui.InvalidHexColor, editor.Status.Text);
        Assert.False(editor.ApplyEdit.IsEnabled);
        editor.CancelEdit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        CheckSlot(editor, host, false);

        editor.SelectAt(new(280, 60));
        CheckSlot(editor, host, true);
        Assert.Equal(Ui.StepDescription, AutomationProperties.GetName(editor.EditText));
        Assert.Equal("步骤", editor.EditText.Text);
        CheckHit(host, editor.EditText);
        editor.SelectAt(new(120, 180));
        CheckSlot(editor, host, true);
        Assert.False(editor.EditText.IsVisible || editor.EditFontFace.IsVisible);
        CheckHit(host, editor.EditPattern);
        editor.DuplicateMark.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        CheckSlot(editor, host, true);
        editor.DeleteMark.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        CheckSlot(editor, host, false);
        editor.SelectAt(new(120, 180));
        CheckSlot(editor, host, true);
        editor.SelectAt(new(15, 230));
        CheckSlot(editor, host, false);
    }

    [Theory]
    [InlineData(960, 1)]
    [InlineData(960, 1.25)]
    [InlineData(300, 1.25)]
    public Task OverlayMovesWorkspaceAndKeepsSelectionControlsReachable(int width, double scale) => StaThread.Run(() =>
    {
        if (scale == 1.25) CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var display = new PixelRect(work.X, work.Y, 1200, 720);
        var area = display with { Width = 500, Height = 260 };
        var overlay = new OverlayWindow(display, new Whiteboard(display.Width, display.Height, false).Create());
        var editor = new EditorWindow(new Whiteboard(area.Width, area.Height, false).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            overlay.ShowOnDisplay();
            overlay.ShowActions(area);
            overlay.BeginAnnotation(editor, area, true);
            // Synthetic layout scale exercises fractional sizing separately from device DPI.
            editor.Workspace.LayoutTransform = new ScaleTransform(scale, scale);
            editor.Workspace.MaxWidth = width;
            editor.FitToolbar(width);
            var view = Assert.Single(((Grid)overlay.Content).Children.OfType<Canvas>()
                .SelectMany(c => c.Children.OfType<AnnotationSurface>()));
            ExerciseSelection(editor, overlay, view);
        }
        finally
        {
            editor.Close();
            overlay.EndAnnotation();
            overlay.Close();
        }
    });

    [Fact]
    public Task PinKeepsSelectionAndPromptExclusiveInFloatingTools() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var pin = pins.Add(new Whiteboard(500, 260, false).Create(), NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));
            var viewport = (ScrollViewer)((Grid)((Grid)pin.Content).Children[0]).Children[0];
            var view = Assert.IsType<AnnotationSurface>(Assert.IsType<Viewbox>(viewport.Content).Child);
            pin.Activate();
            ExerciseSelection(editor, editor, view);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task EditorKeepsEffectGuidanceSeparateFromSelectionShortcuts() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(500, 260, false).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            ExerciseSelection(editor, editor, Assert.IsType<AnnotationSurface>(editor.Stage.Child));
            var effect = editor.Layer.ApplyEffect(MarkTool.Blur, new Rect(380, 160, 40, 40), 5, false, default);
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (!effect.IsCompleted && DateTime.UtcNow < deadline) Layout(editor);
            Assert.True(effect.IsCompletedSuccessfully, effect.Exception?.Message);
            editor.SelectAt(new(400, 180));
            CheckSlot(editor, editor, true);
            Assert.True(editor.EditEffectPanel.IsVisible);
            Assert.Equal(Ui.FixedEffect, editor.Status.Text);
        }
        finally { editor.Close(); }
    });
}
