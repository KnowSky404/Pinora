using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ContextualOptionsTests
{
    private static EditorWindow Create(CapturePreferences? preferences = null) =>
        new(new Whiteboard(540, 240, false).Create(), (_, _, _) => Task.FromResult(false), preferences);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task ToolsReplaceTheOpenPanelWithoutShowingUnrelatedProperties(bool inline, bool pin) => StaThread.Run(() =>
    {
        var editor = Create();
        var host = inline ? new Window { Content = editor.InlineTools(pin) } : editor;
        try
        {
            host.MinWidth = 0;
            host.Width = 294;
            host.Height = 480;
            host.Show();
            void Choose(MarkTool tool)
            {
                editor.ToolButton(tool).IsChecked = true;
                host.UpdateLayout();
                Assert.False(editor.ExportOptions.IsVisible);
                Assert.Equal(!inline, editor.Zoom.IsVisible);
            }
            Choose(MarkTool.Rectangle);
            Assert.True(editor.Stroke.IsVisible && editor.Pattern.IsVisible && editor.Angle.IsVisible);
            Assert.Equal("3 px", editor.WidthValue.Text);
            Assert.False(editor.Series.IsVisible || editor.EffectOptions.IsVisible || editor.FontPixels.IsVisible);
            if (!pin)
            {
                editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(editor.ExportOptions.IsVisible);
                Assert.False(editor.Options.IsVisible);
            }
            Choose(MarkTool.Text);
            Assert.True(editor.FontPixels.IsVisible && editor.Angle.IsVisible && editor.UseCustomColor.IsVisible);
            Assert.False(editor.Pattern.IsVisible || editor.Stroke.IsVisible || editor.Series.IsVisible);
            Assert.Equal("24 px", editor.FontPixels.SelectedItem);
            Choose(MarkTool.Number);
            Assert.True(editor.Series.IsVisible && editor.FontPixels.IsVisible);
            Assert.Equal("17 px", editor.FontPixels.SelectedItem);
            Assert.False(editor.Stroke.IsVisible || editor.Pattern.IsVisible);
            Choose(MarkTool.Highlight);
            Assert.Equal("15 px", editor.WidthValue.Text);
            Assert.True(editor.Stroke.IsVisible && editor.Angle.IsVisible);
            Assert.False(editor.Pattern.IsVisible || editor.Series.IsVisible);
            Choose(MarkTool.AreaBrush);
            Assert.True(editor.UseCustomColor.IsVisible && editor.Angle.IsVisible);
            Assert.False(editor.WidthPanel.IsVisible || editor.Pattern.IsVisible);
            foreach (var tool in new[] { MarkTool.Mosaic, MarkTool.Blur, MarkTool.Magnify })
            {
                Choose(tool);
                Assert.True(editor.EffectSize.IsVisible && editor.EllipseMask.IsVisible);
                Assert.False(editor.UseCustomColor.IsVisible || editor.ColorsList.IsVisible || editor.Angle.IsVisible ||
                    editor.Pattern.IsVisible || editor.WidthPanel.IsVisible);
                Assert.Equal(tool == MarkTool.Magnify ? "8×" : "12 px", editor.EffectValue.Text);
                Assert.True(editor.EffectSize.TranslatePoint(new(editor.EffectSize.ActualWidth, 0), host).X <= host.ActualWidth);
            }
            foreach (var tool in new[] { MarkTool.Eraser, MarkTool.Redact })
            {
                editor.ToolButton(tool).IsChecked = true;
                Assert.False(editor.HeaderScroll.IsVisible);
            }
            Choose(MarkTool.Select);
            Assert.True(editor.SelectionSlot.IsVisible);
            Assert.False(editor.DrawingOptions.IsVisible);
        }
        finally
        {
            editor.Close();
            if (inline) host.Close();
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ManualFoldAndReselectionRespectTheGlobalPreference(bool autoExpand) => StaThread.Run(() =>
    {
        var editor = Create(new() { AutoExpandTools = autoExpand, ShowToolOptions = !autoExpand });
        try
        {
            editor.Show();
            void Toggle()
            {
                editor.FocusDrawing();
                var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(editor)!, 0, Key.E)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                editor.RaiseEvent(key);
                Assert.True(key.Handled);
            }
            Assert.Equal(autoExpand, editor.Options.IsVisible);
            if (autoExpand) Toggle();
            Assert.False(editor.HeaderScroll.IsVisible);
            editor.ToolButton(MarkTool.Arrow).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(autoExpand, editor.Options.IsVisible);
            editor.ToolButton(MarkTool.Number).IsChecked = true;
            Assert.Equal(autoExpand, editor.Series.IsVisible);
            if (!autoExpand) Toggle();
            Assert.Equal(Visibility.Visible, editor.HeaderScroll.Visibility);
            Assert.Equal(Visibility.Visible, editor.ToolStripFrame.Visibility);
            Assert.Equal(Visibility.Visible, editor.Options.Visibility);
            // A ScrollViewer first expanded after Show creates its presenter during layout.
            editor.UpdateLayout();
            Assert.True(editor.Series.IsVisible);
            editor.ToolButton(MarkTool.Text).IsChecked = true;
            Assert.True(editor.FontPixels.IsVisible);
            Assert.False(editor.Series.IsVisible);
            Assert.False(editor.Layer.CanUndo);
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData(30, 180)]
    [InlineData(450, 180)]
    [InlineData(30, 90)]
    public Task RotatingANumberKeepsTheCaptionOnTheImage(int x, int angle) => StaThread.Run(() =>
    {
        var layer = new AnnotationLayer(new Whiteboard(480, 240, false).Create());
        Point center = new(x, 120);
        var mark = layer.Create(MarkTool.Number, [center], Brushes.Crimson, 3, "Example", angle: angle);
        Assert.Equal(center, mark.Points[0]);
        Assert.True(mark.Bounds.Width > 75);
        Assert.InRange(mark.Bounds.Left, 0, 480);
        Assert.InRange(mark.Bounds.Right, 0, 480);
        layer.Add(mark.Tool, mark);
        Assert.Same(mark, layer.Hit(center));
    });

    [Fact]
    public Task PixelSizesUseStoredLevelsAndRestylingAnExistingLabelIsUndoable() => StaThread.Run(() =>
    {
        var editor = Create(new() { StartTool = "Text", RememberStyles = true });
        try
        {
            editor.Show();
            editor.FontPixels.SelectedItem = "32 px";
            Assert.Equal(5, editor.StyleSnapshot()["Text"].Width);
            editor.ToolButton(MarkTool.Number).IsChecked = true;
            editor.FontPixels.SelectedItem = "24 px";
            editor.Series.SelectedIndex = 2;
            editor.ToolButton(MarkTool.Text).IsChecked = true;
            Assert.Equal("32 px", editor.FontPixels.SelectedItem);
            Assert.Equal(new AnnotationPreset(0, 10, Series: 2), editor.StyleSnapshot()["Number"]);
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            editor.UpdateLayout();
            editor.BeginAt(view, new(60, 40), default, 1);
            var field = Assert.Single(view.Children.OfType<TextBox>());
            Assert.Same(field, Keyboard.FocusedElement);
            Assert.Equal(32, field.FontSize);
            field.Text = "文字";
            editor.FocusDrawing();
            var point = new Point(72, 58);
            var mark = editor.Layer.Hit(point)!;
            Assert.Equal(5, mark.Appearance!.Width);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(point);
            Assert.True(editor.EditFontPixels.IsVisible && editor.EditText.IsVisible);
            Assert.False(editor.EditWidth.IsVisible || editor.EditPattern.IsVisible);
            Assert.Equal("32 px", editor.EditFontPixels.SelectedItem);
            editor.EditFontPixels.SelectedItem = "40 px";
            editor.ApplyEdit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(7, editor.Layer.Hit(point)!.Appearance!.Width);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(mark, editor.Layer.Hit(point));
        }
        finally { editor.Close(); }
    });
}
