using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.Platform.Windows;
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
    public Task PickerPreviewsRgbChangesAndCanRestoreTheDraft() => StaThread.Run(() =>
    {
        var field = new HexColorField { Text = "#123456" };
        var window = new Window { Content = field, Width = 280, Height = 160 };
        try
        {
            window.Show();
            var row = Assert.IsType<StackPanel>(field.Content);
            var swatch = Assert.IsType<Button>(row.Children[1]);
            var popup = Assert.IsType<Popup>(row.Children[2]);
            Click(swatch);
            Assert.True(popup.IsOpen);
            var options = Assert.IsType<StackPanel>(Assert.IsType<Border>(popup.Child).Child);
            var red = options.Children.OfType<Slider>().First();
            red.Value = 255;
            Assert.Equal("#FF3456", field.Text);
            Assert.Equal(Color.FromRgb(255, 0x34, 0x56), field.PreviewColor);
            var actions = Assert.IsType<StackPanel>(options.Children[^1]);
            Click(Assert.IsType<Button>(actions.Children[0]));
            Assert.False(popup.IsOpen);
            Assert.Equal("#123456", field.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task SelectionHonorsBorderWhileEditorStartsUndecorated() => StaThread.Run(() =>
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
            Assert.Equal("0", editor.Radius.Text);
            Assert.Equal("0", editor.Edge.Text);
            Assert.Equal("#FFFFFF", editor.EdgeColor.Text);
            Assert.Equal("0", editor.Shadow.Text);
            Assert.Equal("#000000", editor.ShadowColor.Text);
            Assert.Equal("50", editor.Strength.Text);
            Assert.Empty(editor.Matte.Text);
            Assert.Equal(3, prefs.Export.Border);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task DirectCapturePinKeepsSourceDimensionsWithLegacyPreset() => StaThread.Run(() =>
    {
        var image = new Whiteboard(32, 16, false).Create();
        var pins = new PinWindows();
        var controller = new CaptureController(pins, (_, _) => { });
        controller.Preferences = new() { Export = new(Border: 3, Shadow: 2) };
        controller.Recent.Configure(true, 10);
        var selection = new Selection(new(0, 0, 32, 16), NativeDesktop.CursorPosition(), CaptureAction.Pin);
        try
        {
            controller.Deliver(selection, image, default).GetAwaiter().GetResult();
            Assert.Same(image, Assert.Single(controller.Recent.Entries).Image);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task DeliberateEditorDecorationIsAppliedByTheOutputCommand() => StaThread.Run(() =>
    {
        var source = new Whiteboard(32, 16, false).Create();
        BitmapSource? result = null;
        var editor = new EditorWindow(source, (_, image, _) =>
        {
            result = image;
            return Task.FromResult(true);
        });
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timeout.Tick += (_, _) => editor.Close();
        editor.Loaded += (_, _) => editor.Dispatcher.InvokeAsync(() =>
        {
            editor.Edge.Text = "3";
            editor.EdgeColor.Text = "#123456";
            Click(editor.CopyCommand);
        });
        timeout.Start();
        try { editor.ShowDialog(); }
        finally { timeout.Stop(); }
        Assert.NotNull(result);
        Assert.Equal(38, result.PixelWidth);
        Assert.Equal(22, result.PixelHeight);
    });

    [Fact]
    public Task SavePreservesLegacyPresetAndInvalidBorderStaysWithItsField() => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        bool rejected = false;
        var legacy = new ExportPreset(Border: 6, EdgeColor: "#00FF00");
        var window = new PreferencesWindow(new() { Export = legacy }, value => saved = value);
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
            Assert.Equal(Color.FromRgb(0x12, 0x12, 0x12), window.SelectionColorBox.PreviewColor);
            window.SelectionColorBox.Text = "#12121G";
            Assert.Equal(Color.FromRgb(0x12, 0x12, 0x12), window.SelectionColorBox.PreviewColor);
            window.SystemPage.IsSelected = true;
            Click(window.SaveButton);
            rejected = window.CapturePage.IsSelected && saved == null;
            window.SelectionColorBox.Text = "#121212";
            Click(window.SaveButton);
            if (window.IsVisible) window.Close();
        });
        window.ShowDialog();
        Assert.True(rejected);
        Assert.NotNull(saved);
        Assert.Equal(new LoupePreferences(true, 5, 14, "crosshair", false, false, "hide"), saved.Loupe);
        Assert.Equal(9, saved.SelectionBorderWidth);
        Assert.Equal("#121212", saved.SelectionBorderColor);
        Assert.Equal(legacy, saved.Export);
    });
}
