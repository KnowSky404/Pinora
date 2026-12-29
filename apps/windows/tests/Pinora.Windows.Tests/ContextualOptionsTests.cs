using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pinora.App;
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
            Assert.True(editor.WidthLabel.IsVisible);
            Assert.False(editor.FontFace.IsVisible);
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
            Assert.True(editor.FontFace.IsVisible);
            Assert.False(editor.WidthLabel.IsVisible);
            Assert.Equal("Microsoft YaHei", editor.FontFace.SelectedValue);
            Assert.Equal(Ui.Chinese ? "字体" : "Font", AutomationProperties.GetName(editor.FontFace));
            Assert.Contains(Ui.Chinese ? "本次编辑" : "editing session", Assert.IsType<string>(editor.FontFace.ToolTip));
            Assert.Equal(AutomationProperties.GetHelpText(editor.FontFace), editor.FontFace.ToolTip);
            Assert.Equal(Ui.Chinese ? "字号" : "Font size", editor.FontPixels.ToolTip);
            foreach (var key in new[] { Key.Enter, Key.Escape })
            {
                var popupKey = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(host)!, 0, key)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent,
                    Source = new ComboBoxItem { Content = "Arial" }
                };
                if (inline) editor.InlineKey(popupKey);
                else editor.RaiseEvent(popupKey);
                Assert.False(popupKey.Handled);
                Assert.True(host.IsVisible && editor.IsEnabled);
            }
            var icon = Assert.IsType<Grid>(VisualTreeHelper.GetChild(editor.UseCustomColor, 0));
            Assert.Equal(2, icon.Children.Count);
            Assert.All(icon.Children.Cast<UIElement>(), shape => Assert.IsType<System.Windows.Shapes.Ellipse>(shape));
            Choose(MarkTool.Number);
            Assert.True(editor.Series.IsVisible && editor.FontPixels.IsVisible);
            Assert.Equal("17 px", editor.FontPixels.SelectedItem);
            Assert.True(editor.FontFace.IsVisible);
            Assert.False(editor.WidthLabel.IsVisible);
            Assert.Equal(Ui.Chinese ? "编号大小" : "Number size", editor.FontPixels.ToolTip);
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

    [Theory]
    [InlineData("Text")]
    [InlineData("Number")]
    public Task FontChoiceFollowsTheToolAndTheEditedMark(string tool) => StaThread.Run(() =>
    {
        var editor = Create(new() { StartTool = tool });
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            bool step = tool == "Number";
            Assert.Equal("Microsoft YaHei", editor.FontFace.SelectedValue);
            Assert.False(ToolTipService.GetShowsToolTipOnKeyboardFocus(editor.FontFace));
            Assert.False(ToolTipService.GetShowsToolTipOnKeyboardFocus(editor.FontPixels));
            Assert.True(editor.FontFace.Focus());
            void Press(Key key) => editor.FontFace.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(editor)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Press(Key.V);
            Assert.False(editor.ToolButton(MarkTool.Select).IsChecked);
            editor.FontFace.IsDropDownOpen = true;
            Press(Key.Escape);
            Assert.True(editor.IsVisible);
            editor.FontFace.IsDropDownOpen = false;
            editor.FontFace.SelectedValue = "Arial";
            editor.ToolButton(step ? MarkTool.Text : MarkTool.Number).IsChecked = true;
            Assert.Equal("Microsoft YaHei", editor.FontFace.SelectedValue);
            editor.ToolButton(step ? MarkTool.Number : MarkTool.Text).IsChecked = true;
            Assert.Equal("Arial", editor.FontFace.SelectedValue);
            editor.UpdateLayout();
            Point anchor = new(80, 80);
            editor.BeginAt(view, anchor, default, 1);
            var field = Assert.Single(view.Children.OfType<TextBox>());
            Assert.Equal("Arial", field.FontFamily.Source);
            field.Text = "Example";
            editor.FocusDrawing();
            Point probe = step ? anchor : anchor + new Vector(10, 15);
            var mark = editor.Layer.Hit(probe)!;
            CheckGlyphs(mark, "Arial", step);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(probe);
            Assert.False(editor.EditWidthLabel.IsVisible);
            foreach (var picker in new[] { editor.EditFontFace, editor.EditFontPixels })
            {
                Assert.True(picker.IsVisible);
                Assert.Equal(AutomationProperties.GetHelpText(picker), picker.ToolTip);
                Assert.False(ToolTipService.GetShowsToolTipOnKeyboardFocus(picker));
            }
            Assert.Equal(Ui.Chinese ? "字体" : "Font", AutomationProperties.GetName(editor.EditFontFace));
            Assert.Contains(Ui.Chinese ? "所选标注" : "selected annotation", Assert.IsType<string>(editor.EditFontFace.ToolTip));
            Assert.Equal(AutomationProperties.GetName(editor.EditFontPixels), editor.EditFontPixels.ToolTip);
            Assert.Equal("Arial", editor.EditFontFace.SelectedValue);
            editor.EditFontFace.SelectedValue = "Segoe UI";
            Assert.Equal("Segoe UI", editor.EditText.FontFamily.Source);
            CheckGlyphs(view.Draft!, "Segoe UI", step);
            editor.ApplyEdit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CheckGlyphs(editor.Layer.Hit(probe)!, "Segoe UI", step);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(mark, editor.Layer.Hit(probe));
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task SavedStylesRestoreSizeButEachEditorStartsWithTheDefaultFont(string culture) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var preferences = new CapturePreferences { StartTool = "Text", RememberStyles = true };
        string path = Path.GetTempFileName();
        var editor = Create(preferences);
        try
        {
            editor.Show();
            editor.FontFace.SelectedValue = "Arial";
            editor.FontPixels.SelectedItem = "32 px";
            Assert.Equal("Arial", editor.FontFace.SelectedValue);
            Assert.Contains(Ui.Chinese ? "本次编辑" : "editing session", AutomationProperties.GetHelpText(editor.FontFace));
            Assert.Contains(Ui.Chinese ? "字体" : "Font choices", Ui.StyleHint);
            preferences.Save(path);
            preferences.SaveStyles(path, editor.StyleSnapshot());
            Assert.DoesNotContain("Arial", File.ReadAllText(path));
            preferences = CapturePreferences.Read(path);
        }
        finally
        {
            File.Delete(path);
            editor.Close();
        }

        var next = Create(preferences);
        try
        {
            next.Show();
            Assert.Equal(AnnotationLayer.DefaultFont, next.FontFace.SelectedValue);
            Assert.Equal("32 px", next.FontPixels.SelectedItem);
            next.ToolButton(MarkTool.Number).IsChecked = true;
            Assert.Equal(AnnotationLayer.DefaultFont, next.FontFace.SelectedValue);
        }
        finally { next.Close(); }
    });

    private static void CheckGlyphs(AnnotationLayer.Mark mark, string family, bool step)
    {
        static IEnumerable<GlyphRun> Glyphs(Drawing drawing) => drawing switch
        {
            GlyphRunDrawing glyph => [glyph.GlyphRun],
            DrawingGroup group => group.Children.SelectMany(Glyphs),
            _ => []
        };
        Assert.Equal(family, mark.Appearance!.FontName);
        Assert.True(new Typeface(family).TryGetGlyphTypeface(out var face));
        var runs = Glyphs(mark.Drawing).ToArray();
        Assert.NotEmpty(runs);
        Assert.All(runs, glyph => Assert.Equal(face.FontUri, glyph.GlyphTypeface.FontUri));
        if (!step) return;
        Assert.Contains(runs, glyph => glyph.FontRenderingEmSize == AnnotationLayer.NumberSize(mark.Appearance.Width));
        Assert.Contains(runs, glyph => glyph.FontRenderingEmSize == AnnotationLayer.CaptionSize(mark.Appearance.Width));
    }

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
