using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class CaptureAppearanceTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public Task SavedLoupeControlsGridMarkerCoordinatesAndTips() => StaThread.Run(() =>
    {
        var loupe = new PixelLoupe(new(false, 15, 7, "hidden", false, false));
        var frame = new CapturedFrame(new(-6, 0, 8, 8), new byte[256]);
        void Sample() => loupe.Sample(frame, new(-2, 3), SampleFormat.Hex, new DpiScale(1, 1), new Size(480, 320));
        Sample();
        var body = Assert.IsType<StackPanel>(loupe.Child);
        var grid = Assert.IsType<Grid>(body.Children[0]);
        Assert.Equal(105, grid.Width);
        Assert.Single(grid.Children.Cast<UIElement>());
        Assert.Equal("#000000", Assert.IsType<TextBlock>(body.Children[1]).Text);
        Assert.Equal(Visibility.Collapsed, body.Children[2].Visibility);
        loupe.StyleKey(Key.F10);
        loupe.StyleKey(Key.Add);
        Sample();
        Assert.Equal(120, grid.Width);
        Assert.Equal(2, grid.Children.Count);
        Assert.Equal(Visibility.Visible, body.Children[2].Visibility);
    });

    [Fact]
    public Task SelectionAndEditorUseIndependentDefaults() => StaThread.Run(() =>
    {
        var source = new Whiteboard(64, 48, false).Create();
        var prefs = new CapturePreferences { SelectionBorderWidth = 11, SelectionBorderColor = "#FFFFFF",
            Export = new(8, 3, "#123456", 5, "#654321", 45, "#ABCDEF") };
        var surface = new SelectionSurface(source, new(0, 0, 64, 48), prefs);
        Assert.Equal(11, surface.Outline.Thickness);
        Assert.Equal("#FFFFFFFF", surface.Outline.Brush.ToString());
        var editor = new EditorWindow(source, (_, _, _) => Task.FromResult(false), prefs);
        try
        {
            Assert.Equal("8", editor.Radius.Text);
            Assert.Equal("3", editor.Edge.Text);
            Assert.Equal("#123456", editor.EdgeColor.Text);
            Assert.Equal("5", editor.Shadow.Text);
            Assert.Equal("#654321", editor.ShadowColor.Text);
            Assert.Equal("45", editor.Strength.Text);
            Assert.Equal("#ABCDEF", editor.Matte.Text);
            editor.Edge.Text = "0";
            Assert.Equal(3, prefs.Export.Border);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public async Task OnlyFreshLocalOutputsReceivePadding()
    {
        var source = new Whiteboard(32, 16, false).Create();
        var preset = new ExportPreset(Border: 3, Shadow: 2);
        foreach (var action in new[] { CaptureAction.Edit, CaptureAction.Scan, CaptureAction.Ocr, CaptureAction.Upload })
            Assert.Same(source, await CaptureController.StyleCapture(action, source, preset, default));
        foreach (var action in new[] { CaptureAction.Save, CaptureAction.QuickSave, CaptureAction.Copy, CaptureAction.Pin })
        {
            Assert.Same(source, await CaptureController.StyleCapture(action, source, new(), default));
            var rendered = await CaptureController.StyleCapture(action, source, preset, default);
            Assert.Equal(42, rendered.PixelWidth);
            Assert.Equal(26, rendered.PixelHeight);
            Assert.True(rendered.IsFrozen);
        }
    }

    [Fact]
    public Task SaveRoundTripsAndInvalidColorSelectsExportPage() => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        bool rejected = false;
        var window = new PreferencesWindow(new(), value => saved = value);
        window.Loaded += (_, _) => window.Dispatcher.InvokeAsync(() =>
        {
            window.LoupeMode.SelectedIndex = 2;
            window.GridSize.SelectedIndex = 0;
            window.LoupeScale.Value = 14;
            window.CenterMarker.SelectedIndex = 1;
            window.Guides.IsChecked = window.Coordinates.IsChecked = false;
            window.TipMode.SelectedIndex = 2;
            window.SelectionWidthBox.Text = "9";
            window.SelectionColorBox.Text = "#121212";
            window.EdgeTint.Text = "bad";
            Click(window.SaveButton);
            rejected = window.ExportPage.IsSelected && saved == null;
            window.EdgeTint.Text = "#00FF00";
            window.EdgeSize.Text = "6";
            Click(window.SaveButton);
            if (window.IsVisible) window.Close();
        });
        window.ShowDialog();
        Assert.True(rejected);
        Assert.NotNull(saved);
        Assert.Equal(new LoupePreferences(true, 5, 14, "crosshair", false, false, "hide"), saved.Loupe);
        Assert.Equal(9, saved.SelectionBorderWidth);
        Assert.Equal("#121212", saved.SelectionBorderColor);
        Assert.Equal(new ExportPreset(Border: 6, EdgeColor: "#00FF00"), saved.Export);
    });
}
