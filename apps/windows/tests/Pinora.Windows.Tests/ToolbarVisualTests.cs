using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ToolbarVisualTests
{
    [Theory]
    [InlineData("zh-CN", 870, false)]
    [InlineData("en-US", 870, false)]
    [InlineData("zh-CN", 470, true)]
    [InlineData("en-US", 470, true)]
    public Task WindowAndSelectionGuidanceRenderInTheOverlay(string language, int width, bool edit) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        bool zh = language == "zh-CN";
        string sample = $"{language}-{width}";
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var area = new PixelRect(work.X, work.Y, width, 340);
        var box = new PixelRect(work.X + 36, work.Y + 60, width - 72, 160);
        // A synthetic light-to-dark ramp exercises both sides of the frame without reading the desktop.
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(234, 246, 245), Color.FromRgb(55, 81, 108), 18),
                null, new Rect(0, 0, area.Width, area.Height));
        var image = new RenderTargetBitmap(area.Width, area.Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        var overlay = new OverlayWindow(area, image, preferences: new() { EditOnDone = edit, SmartWindowSelection = true });
        try
        {
            ApplyTheme(overlay, false);
            overlay.ShowOnDisplay();
            var content = Assert.IsType<Grid>(overlay.Content);
            var surface = content.Children.OfType<SelectionSurface>().Single();
            var dpi = VisualTreeHelper.GetDpi(surface);
            var note = content.Children.OfType<TextBlock>().Single();
            void CheckNotice()
            {
                overlay.UpdateLayout();
                var start = note.TranslatePoint(default, surface);
                Assert.True(note.IsVisible && note.ActualWidth > 0 && note.ActualHeight > 0);
                var bounds = surface.LabelBounds(dpi);
                Assert.False(bounds.IsEmpty);
                Assert.False(bounds.Intersects(new(start.X, start.Y, note.ActualWidth, note.ActualHeight)));
            }

            overlay.PreviewWindow(area);
            overlay.UpdateLayout();
            var initial = surface.LabelBounds(dpi);
            overlay.Note(Pinora.App.Ui.FullDesktopRetainedInMemoryF);
            CheckNotice();
            SaveSample(content, $"window-notice-{sample}", false, 1.25);
            overlay.Note("");
            overlay.UpdateLayout();
            Assert.Equal(initial, surface.LabelBounds(dpi));
            overlay.PreviewWindow(box);
            overlay.UpdateLayout();
            string preview = surface.LabelText(dpi);
            var dimensions = $"{box.Width} × {box.Height} px";
            Assert.StartsWith(dimensions, preview);
            if (content.ActualWidth >= 410)
                Assert.Contains(zh ? "选窗口" : "select window", preview);
            SaveSample(content, $"window-hint-{sample}", false, 1.25);
            overlay.ShowActions(box);
            overlay.UpdateLayout();
            string selected = surface.LabelText(dpi);
            Assert.StartsWith(dimensions, selected);
            if (content.ActualWidth >= 410)
            {
                Assert.NotEqual(preview, selected);
                string enter = edit ? zh ? "Enter 标注" : "Enter to annotate" : zh ? "Enter 复制" : "Enter to copy";
                Assert.Contains(enter, selected);
            }
            else Assert.DoesNotContain(zh ? "选窗口" : "select window", selected);
            Assert.InRange(surface.LabelBounds(dpi).Right, 0, content.ActualWidth);
            SaveSample(content, $"selection-hint-{sample}", false, 1.25);
            overlay.Note(Pinora.App.Ui.StoredDesktopFForLiveCapture);
            CheckNotice();
            SaveSample(content, $"replay-{sample}", false, 1.25);
            overlay.ShowActions(area);
            CheckNotice();
            SaveSample(content, $"selection-notice-{sample}", false, 1.25);
            overlay.Note(Pinora.App.Ui.StoredDesktopRemovedFForLive);
            CheckNotice();
            SaveSample(content, $"replay-cleared-{sample}", false, 1.25);
            overlay.WarnSelection(Pinora.App.Ui.ReplayWarning(Pinora.App.Ui.NoStoredDesktopForThisLayout));
            CheckNotice();
            SaveSample(content, $"replay-warning-{sample}", false, 1.25);
        }
        finally { overlay.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("en-US", false)]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", true)]
    public Task CacheWarningStaysVisibleWithASelection(string language, bool pending) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var slot = new WindowsSecret("recent warning test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var history = new RecentImages();
            history.Configure(true, 3);
            history.Restore([
                new(new Whiteboard(480, 280, false).Create(), new(2026, 12, 30, 9, 31, 0)) { Name = "Sample A" },
                new(new Whiteboard(280, 480, true).Create(), new(2026, 12, 30, 9, 30, 0)) { Name = "Sample B" }
            ]);
            var cache = new AutoHistory(slot);
            if (pending)
            {
                cache.EnableOrMove(folder.FullName, history.Entries.ToArray(), history.Limit, default);
                Assert.Throws<OperationCanceledException>(() => cache.Save([], history.Limit, new(true)));
            }
            else
            {
                slot.Store("{");
                Assert.ThrowsAny<System.Text.Json.JsonException>(() => cache.Open(default));
            }

            var gallery = new RecentWindow(history, automatic: cache)
            {
                Width = 540, Height = 480, UseLayoutRounding = true, ConfirmAction = _ => true,
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 14
            };
            try
            {
                bool dark = pending == (language == "zh-CN");
                ApplyTheme(gallery, dark);
                ApplyDialogStyles(gallery);
                gallery.SetResourceReference(Control.ForegroundProperty, "Ink");
                gallery.Panel.SetResourceReference(Panel.BackgroundProperty, "CanvasBrush");
                gallery.Show();
                gallery.UpdateLayout();
                Assert.False(gallery.StorageState.IsVisible);
                SaveBitmap(GalleryFrame(gallery.Panel, 1.25), $"history-{(pending ? "pending" : "failed")}-{language}-540", dark);

                string expected = pending ? Pinora.App.Ui.CacheUnsaved : Pinora.App.Ui.AutoHistoryFailure;
                void CheckSelection()
                {
                    gallery.UpdateLayout();
                    var warning = Assert.Single(Labels(gallery.Panel), label => label.IsVisible && label.Text == expected);
                    Assert.False(gallery.HeaderScroll.IsAncestorOf(warning));
                    Assert.False(warning.Focusable);
                    Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(warning));
                    Assert.Equal(expected, AutomationProperties.GetHelpText(gallery.Keep));
                    Assert.Equal(expected, gallery.Limit.ToolTip);
                    Assert.Equal(TextWrapping.Wrap, warning.TextWrapping);
                    var start = warning.TranslatePoint(default, gallery.Panel);
                    double edge = gallery.HeaderScroll.TranslatePoint(default, gallery.Panel).Y;
                    Assert.InRange(start.X, -1, gallery.Panel.ActualWidth - warning.ActualWidth + 1);
                    Assert.InRange(start.Y, -1, edge - warning.ActualHeight + 1);
                    Assert.True(warning.ActualHeight >= warning.FontSize && gallery.HeaderScroll.ActualHeight >= 40);
                    Assert.False(gallery.EmptyState.IsVisible);
                    Assert.True(gallery.Viewport.ActualHeight >= 40 && gallery.UseSelection.IsVisible);
                    Assert.Same(Assert.IsType<RecentImage>(gallery.List.SelectedItem).Image, gallery.Preview.Source);
                }

                void CheckInHeader(FrameworkElement item)
                {
                    var scroll = gallery.HeaderScroll;
                    var start = item.TranslatePoint(default, scroll);
                    Assert.InRange(start.Y, -1, scroll.ViewportHeight - item.ActualHeight + 1);
                }

                void CheckCompact()
                {
                    CheckSelection();
                    CheckInHeader(gallery.Filters);
                    Assert.True(gallery.StorageRow.TranslatePoint(default, gallery.HeaderScroll).Y >=
                        gallery.HeaderScroll.ViewportHeight - 1);
                    Assert.True(gallery.EntryName.ActualWidth >= 80);
                }

                CheckCompact();
                gallery.EntryName.Text = "Draft";
                Assert.True(gallery.Limit.Focus());
                gallery.UpdateLayout();
                CheckInHeader(gallery.Limit);
                Assert.True(gallery.Limit.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                Assert.Same(gallery.Clear, Keyboard.FocusedElement);
                CheckSelection();
                CheckInHeader(gallery.Clear);
                Assert.True(gallery.Clear.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
                Assert.Same(gallery.Limit, Keyboard.FocusedElement);
                Assert.True(gallery.EntryName.Focus());
                gallery.HeaderScroll.ScrollToBottom();
                CheckSelection();
                Assert.True(gallery.HeaderScroll.VerticalOffset > 0);
                Assert.Same(gallery.EntryName, Keyboard.FocusedElement);
                Assert.Equal("Draft", gallery.EntryName.Text);
                gallery.Width = 960;
                gallery.Height = 650;
                gallery.UpdateLayout();
                gallery.HeaderScroll.ScrollToTop();
                CheckSelection();
                CheckInHeader(gallery.Filters);
                CheckInHeader(gallery.StorageRow);
                Assert.Equal("Draft", gallery.EntryName.Text);
                Assert.Same(gallery.EntryName, Keyboard.FocusedElement);
                gallery.Width = 540;
                gallery.Height = 480;
                CheckCompact();
                gallery.List.SelectAll();
                Assert.Equal(2, gallery.List.SelectedItems.Count);
                CheckSelection();
                gallery.List.UnselectAll();
                Assert.True(gallery.EmptyState.IsVisible);
                Assert.DoesNotContain(Labels(gallery.Panel), label => label.IsVisible && label.Text == expected);
                gallery.Query.Text = "no match";
                gallery.UpdateLayout();
                Assert.True(gallery.ResetEmpty.IsVisible);
                Assert.Contains(Pinora.App.Ui.Chinese ? "暂存目录" : "cache folder", gallery.EmptyHint.Text);
                if (!pending) Assert.Contains(Pinora.App.Ui.Chinese ? "重启 Pinora" : "restart Pinora", gallery.EmptyHint.Text);
                Assert.False(gallery.StorageState.IsVisible);
                SaveBitmap(GalleryFrame(gallery.Panel, 1.25), $"history-empty-{(pending ? "pending" : "failed")}-{language}-540", dark);
                var host = Assert.IsType<Grid>(gallery.EmptyState.Parent);
                var reset = gallery.ResetEmpty.TranslatePoint(default, host);
                Assert.InRange(reset.Y, 0, host.ActualHeight - gallery.ResetEmpty.ActualHeight + 1);
                Assert.True(gallery.Empty.TranslatePoint(default, host).Y >= -1);
                gallery.ResetEmpty.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckSelection();
                gallery.ToggleAuto.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                StaThread.Until(() => gallery.Panel.IsEnabled);
                gallery.UpdateLayout();
                Assert.False(cache.PendingSave || cache.Failed || cache.Enabled);
                Assert.Equal(double.PositiveInfinity, gallery.HeaderScroll.MaxHeight);
                Assert.True(gallery.StorageNotice.IsVisible);
                Assert.True(gallery.Status.IsVisible);
                Assert.Equal(pending ? Pinora.App.Ui.Done : Pinora.App.Ui.Chinese ? "旧暂存文件可能仍在原目录。" :
                    "The previous cache may remain in its old folder.", gallery.Status.Text);
                Assert.DoesNotContain(Labels(gallery.Panel), label => label.IsVisible && label.Text == expected);
                Assert.Equal(2, history.Entries.Count);
            }
            finally { gallery.Close(); }
        }
        finally
        {
            try { slot.Forget(); }
            finally { folder.Delete(true); }
        }
    });

    [Theory]
    [InlineData("zh-CN", 540, false)]
    [InlineData("en-US", 540, true)]
    [InlineData("zh-CN", 960, true)]
    [InlineData("en-US", 960, false)]
    public Task GalleryEmptyMessagesStayInsideThePreview(string language, int width, bool dark) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var history = new RecentImages();
        var gallery = new RecentWindow(history)
        {
            Width = width, Height = width == 540 ? 480 : 650, UseLayoutRounding = true,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 14
        };
        try
        {
            ApplyTheme(gallery, dark);
            ApplyDialogStyles(gallery);
            gallery.SetResourceReference(Control.ForegroundProperty, "Ink");
            gallery.Panel.SetResourceReference(Panel.BackgroundProperty, "CanvasBrush");
            gallery.Show();
            void Check(string state, bool hint = false, bool reset = false)
            {
                gallery.UpdateLayout();
                Assert.False(gallery.Organize.IsVisible || gallery.UseSelection.IsVisible);
                Assert.Null(gallery.Preview.Source);
                Assert.Equal(hint, gallery.EmptyHint.IsVisible);
                Assert.Equal(reset, gallery.ResetEmpty.IsVisible);
                // The image viewport is collapsed when its sibling empty message is displayed.
                Assert.False(gallery.Viewport.IsVisible);
                var preview = Assert.IsType<Grid>(gallery.EmptyState.Parent);
                foreach (var child in gallery.EmptyState.Children.OfType<FrameworkElement>().Where(e => e.IsVisible))
                {
                    Assert.True(child.ActualWidth > 0 && child.ActualHeight > 0);
                    foreach (var host in new FrameworkElement[] { preview, gallery.Panel })
                    {
                        var start = child.TranslatePoint(default, host);
                        Assert.InRange(start.X, -1, host.ActualWidth - child.ActualWidth + 1);
                        Assert.InRange(start.Y, -1, host.ActualHeight - child.ActualHeight + 1);
                    }
                }
                var frame = GalleryFrame(gallery.Panel, width == 540 ? 1.25 : 1);
                SaveBitmap(frame, $"recent-{state}-{width}", dark);
            }

            Check("off", hint: true);
            gallery.Keep.IsChecked = true;
            gallery.Keep.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("ready", hint: true);
            history.Restore([new(new Whiteboard(480, 280, false).Create(), new(2026, 12, 30, 9, 30, 0))]);
            gallery.Query.Text = "100x100";
            Check("none", reset: true);
            gallery.ResetEmpty.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(gallery.List.SelectedIndex >= 0);
            gallery.List.UnselectAll();
            Check("unselected");
        }
        finally { gallery.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", 780, false)]
    [InlineData("en-US", 540, true)]
    public Task CaptureGuideFitsThePageAndUsesTheCurrentTheme(string language, int width, bool dark) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var window = new PreferencesWindow(new() { EditOnDone = dark, DoubleClickCopy = !dark }, _ => Assert.Fail(),
            startCapture: () => Assert.Fail())
        {
            Width = width, Height = 610, UseLayoutRounding = true,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 14
        };
        try
        {
            ApplyTheme(window, dark);
            window.SetResourceReference(Control.ForegroundProperty, "Ink");
            window.Show();
            window.CaptureGuide.IsExpanded = true;
            window.UpdateLayout();
            Assert.True(window.CaptureGuide.IsVisible && window.CanvasKeys.IsVisible);
            Assert.InRange(window.CaptureGuide.ActualWidth, 190, window.PageScroll.ViewportWidth);
            Assert.True(window.PageScroll.ScrollableHeight > 0);
            // The expander carries its offset down the scroll page. Its template root starts at (0, 0).
            var frame = Assert.IsType<Border>(VisualTreeHelper.GetChild(window.CaptureGuide, 0));
            Assert.Equal(window.CaptureGuide.RenderSize, frame.RenderSize);
            var sample = Render(frame, 1.25);
            SaveBitmap(sample, $"capture-guide-{width}", dark);
            var background = ((SolidColorBrush)window.Resources["Surface"]).Color;
            var hover = ((SolidColorBrush)window.Resources["Hover"]).Color;
            Assert.Contains(Pixel(10), new[] { background, hover });
            Assert.Equal(background, Pixel(sample.PixelHeight - 10));
            Color Pixel(int y)
            {
                byte[] pixel = new byte[4];
                sample.CopyPixels(new Int32Rect(10, y, 1, 1), pixel, 4, 0);
                return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
            }
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SettingsSidebarRendersSelectedToolbarPage(bool dark) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
        var host = new PreferencesWindow(new(), _ => Assert.Fail("Unexpected save"))
        {
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 14, UseLayoutRounding = true
        };
        try
        {
            ApplyTheme(host, dark);
            host.SetResourceReference(Control.ForegroundProperty, "Ink");
            host.ToolbarPage.IsSelected = true;
            host.Show();
            host.UpdateLayout();
            var content = Assert.IsType<DockPanel>(host.Content);
            var sidebar = Assert.IsType<Border>(content.Children[0]);
            Assert.True(host.ToolbarPage.IsVisible);
            Assert.True(host.AboutPage.TranslatePoint(new Point(0, host.AboutPage.ActualHeight), sidebar).Y <= sidebar.ActualHeight);
            SaveSample(sidebar, "sidebar", dark, 1.25);
        }
        finally { host.Close(); }
    });

    internal static void ApplyTheme(Window host, bool dark)
    {
#pragma warning disable WPF0001
        host.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        foreach (var (key, value) in Appearance.Palette(dark))
            host.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
    }

    internal static void ApplyDialogStyles(Window host)
    {
        // Each test owns an STA, so do not create a process-wide Application. Use only
        // styles embedded from the app at build time, with the test window's own palette.
        using var stream = typeof(ToolbarVisualTests).Assembly.GetManifestResourceStream("Pinora.App.xaml");
        Assert.NotNull(stream);
        var app = XElement.Load(stream);
        XNamespace ns = app.Name.Namespace;
        var styles = new XElement(ns + "ResourceDictionary", app.Attributes().Where(a => a.IsNamespaceDeclaration),
            app.Element(ns + "Application.Resources")!.Elements(ns + "Style"));
        using var reader = styles.CreateReader();
        host.Resources.MergedDictionaries.Add(
            Assert.IsType<ResourceDictionary>(System.Windows.Markup.XamlReader.Load(reader)));
    }

    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("en-US", true)]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", false)]
    public Task PrimaryFocusOnCaptureAndSaveHasContrast(string language, bool dark) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), _ => LoginStartupState.Off,
            startCapture: () => Assert.Fail(), remoteSlots: new RemoteSettingsDraftTests.MemorySlots())
        {
            Width = 540, Height = 360, FontSize = 14, UseLayoutRounding = true,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI")
        };
        try
        {
            ApplyTheme(window, dark);
            ApplyDialogStyles(window);
            window.SetResourceReference(Control.ForegroundProperty, "Ink");
            var root = Assert.IsType<DockPanel>(window.Content);
            root.IsHitTestVisible = false; // Keep the real pointer out of keyboard-only samples.
            window.Show();
            foreach (var button in new[] { window.CaptureNow, window.SaveButton })
            {
                Assert.True(button.Focus());
                window.UpdateLayout();
                string name = button == window.CaptureNow ? "start" : "save";
                SaveSample(root, $"focus-{name}-{language}-540", dark, 1.25);
                AssertPrimaryFocus(button);
                var host = button == window.CaptureNow ? (FrameworkElement)window.PageScroll : root;
                var p = button.TranslatePoint(default, host);
                Assert.InRange(p.X, -1, host.ActualWidth - button.ActualWidth + 1);
                Assert.InRange(p.Y, -1, host.ActualHeight - button.ActualHeight + 1);
            }
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("en-US", true)]
    public Task PrimaryFocusOnEditUsesTheSamePalette(string language, bool dark) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var history = new RecentImages();
        history.Configure(true, 3);
        history.Restore([new(new Whiteboard(480, 280, false).Create(), new(2026, 12, 30, 9, 30, 0))]);
        var gallery = new RecentWindow(history)
        {
            Width = 540, Height = 480, FontSize = 14, UseLayoutRounding = true,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI")
        };
        try
        {
            ApplyTheme(gallery, dark);
            ApplyDialogStyles(gallery);
            gallery.SetResourceReference(Control.ForegroundProperty, "Ink");
            gallery.Panel.SetResourceReference(Panel.BackgroundProperty, "CanvasBrush");
            gallery.Panel.IsHitTestVisible = false;
            gallery.Show();
            Assert.True(gallery.Edit.Focus());
            gallery.UpdateLayout();
            SaveBitmap(GalleryFrame(gallery.Panel, 1.25), $"focus-edit-{language}-540", dark);
            AssertPrimaryFocus(gallery.Edit);
        }
        finally { gallery.Close(); }
    });

    private sealed class TestPrimaryButton : Button
    {
        public void SetPressed(bool pressed) => IsPressed = pressed;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PrimaryFocusRemainsLegibleDuringKeyboardPress(bool dark) => StaThread.Run(() =>
    {
        var button = new TestPrimaryButton { Content = "Save", MinWidth = 84, IsHitTestVisible = false };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
        var host = new Window { Content = button, SizeToContent = SizeToContent.WidthAndHeight, FontSize = 14 };
        try
        {
            ApplyTheme(host, dark);
            ApplyDialogStyles(host);
            host.Show();
            Assert.True(button.Focus());
            // Exercise the real template state without injecting input or invoking the command.
            button.SetPressed(true);
            host.UpdateLayout();
            Assert.True(button.IsPressed);
            var face = Assert.IsType<Border>(button.Template.FindName("Face", button));
            Assert.Same(host.Resources["Selected"], face.Background);
            AssertPrimaryFocus(button);
            foreach (var key in Appearance.Palette(false).Keys)
                host.Resources[key] = Appearance.ContrastBrush(key);
            host.UpdateLayout();
            Assert.Same(SystemColors.WindowBrush, face.Background);
            Assert.Same(SystemColors.WindowTextBrush, button.Foreground);
            Assert.Same(SystemColors.WindowTextBrush, FocusRing(button).BorderBrush);
            button.SetPressed(false);
            host.UpdateLayout();
            Assert.Same(SystemColors.HighlightBrush, face.Background);
            Assert.Same(SystemColors.HighlightTextBrush, FocusRing(button).BorderBrush);
        }
        finally { host.Close(); }
    });

    private static Border FocusRing(Button button) => Assert.IsType<Border>(button.Template.FindName("FocusRing", button));

    private static void AssertPrimaryFocus(Button button)
    {
        Assert.True(button.IsKeyboardFocused && !button.IsMouseOver);
        var ring = FocusRing(button);
        var face = Assert.IsType<Border>(button.Template.FindName("Face", button));
        Assert.True(ring.IsVisible && !ring.IsHitTestVisible);
        Assert.True(ring.BorderThickness.Top >= 2);
        // WPF's ScRGB components are linear. Check the rendered state's adjacent colors,
        // including the pressed background, rather than the style's default resources.
        static double Light(Brush brush)
        {
            var c = Assert.IsType<SolidColorBrush>(brush).Color;
            Assert.Equal(255, c.A);
            return .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB + .05;
        }
        double surface = Light(face.Background);
        double Ratio(Brush brush) => Math.Max(surface, Light(brush)) / Math.Min(surface, Light(brush));
        Assert.True(Ratio(ring.BorderBrush) >= 3, $"Ring contrast {Ratio(ring.BorderBrush):F2}");
        Assert.True(Ratio(button.Foreground) >= 4.5, $"Label contrast {Ratio(button.Foreground):F2}");
        var start = ring.TranslatePoint(default, button);
        Assert.True(start.X >= 1 && start.Y >= 1);
        Assert.True(start.X + ring.ActualWidth <= button.ActualWidth - 1);
        Assert.True(start.Y + ring.ActualHeight <= button.ActualHeight - 1);
    }

    [Theory]
    [InlineData("zh-CN", 0)]
    [InlineData("en-US", 0)]
    [InlineData("zh-CN", 5)]
    [InlineData("en-US", 5)]
    public Task StartCaptureAndItsDisclosureFitBeforeScrolling(string language, int delay) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var window = new PreferencesWindow(new(DelaySeconds: delay), _ => Assert.Fail(), _ => LoginStartupState.Off,
            startCapture: () => Assert.Fail(), remoteSlots: new RemoteSettingsDraftTests.MemorySlots())
        {
            Width = 540, Height = 360, UseLayoutRounding = true,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 14
        };
        try
        {
            ApplyTheme(window, delay > 0);
            ApplyDialogStyles(window);
            window.SetResourceReference(Control.ForegroundProperty, "Ink");
            window.Show();
            window.UpdateLayout();
            var page = window.PageScroll;
            Assert.Equal(0, page.VerticalOffset);
            Assert.Equal(0, page.ScrollableWidth);
            Assert.Contains(Pinora.App.Ui.CaptureRegion, window.CaptureScope.Text);
            if (delay > 0)
                SaveSample((DockPanel)window.Content, $"capture-delay-{language}-540", true, 1.25);
            foreach (var element in new FrameworkElement[] { window.CaptureNow, window.CaptureScope })
            {
                Assert.True(element.IsVisible && element.ActualWidth > 0 && element.ActualHeight > 0);
                var start = element.TranslatePoint(default, page);
                Assert.InRange(start.X, -1, page.ViewportWidth - element.ActualWidth + 1);
                Assert.InRange(start.Y, -1, page.ViewportHeight - element.ActualHeight + 1);
            }
            var button = window.CaptureNow;
            var ring = Assert.IsType<Border>(button.Template.FindName("FocusRing", button));
            Assert.True(button.Focus());
            Assert.True(ring.IsVisible);
            Control[] sequence = [button, window.Shortcut, window.Record, window.PinKey, window.RecordPin];
            for (var i = 1; i < sequence.Length; i++)
            {
                Assert.True(sequence[i - 1].MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                Assert.Same(sequence[i], Keyboard.FocusedElement);
                Assert.False(ring.IsVisible);
            }
            foreach (var key in Appearance.Palette(false).Keys)
                window.Resources[key] = Appearance.ContrastBrush(key);
            window.UpdateLayout();
            Assert.Same(SystemColors.WindowTextBrush, window.CaptureScope.Foreground);
            Assert.Same(SystemColors.HighlightBrush, button.Background);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", 780, 610, false)]
    [InlineData("en-US", 780, 610, true)]
    [InlineData("zh-CN", 540, 360, true)]
    [InlineData("en-US", 540, 360, false)]
    public Task SettingsEditionStaysVisibleWhenFilteringUpdates(
        string language, int width, int height, bool dark) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        bool preview = ShellIdentity.Preview;
        bool zh = language == "zh-CN";
        int requests = 0;
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), _ => LoginStartupState.Off, startCapture: () => Assert.Fail(),
            checkRelease: (_, _, _, _) =>
            {
                requests++;
                return Task.FromResult<Pinora.App.Workflows.ReleaseCheck.Match?>(null);
            },
            remoteSlots: new RemoteSettingsDraftTests.MemorySlots())
        {
            Width = width, Height = height, UseLayoutRounding = true,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 14
        };
        try
        {
            ApplyTheme(window, dark);
            ApplyDialogStyles(window);
            window.SetResourceReference(Control.ForegroundProperty, "Ink");
            window.Show();
            window.UpdateLayout();
            var content = Assert.IsType<DockPanel>(window.Content);
            var sidebar = Assert.IsType<Border>(content.Children[0]);
            Assert.True(window.KeysPage.IsSelected && window.CaptureNow.IsVisible);
            Assert.Equal("Pinora", window.BrandTitle.Text);
            Assert.Equal(preview, window.PreviewEdition.IsVisible);
            Assert.False(window.PreviewEdition.Focusable);
            if (preview)
            {
                Assert.Equal(zh ? "预览版" : "Preview", window.PreviewEdition.Text);
                Assert.Contains(window.PreviewEdition.Text, window.Title);
                var label = window.PreviewEdition;
                Assert.True(label.TranslatePoint(new(label.ActualWidth, 0), sidebar).X < sidebar.ActualWidth);
                Assert.True(label.TranslatePoint(new(0, label.ActualHeight), window.Navigation).Y <= 0);
                Assert.True(window.BrandTitle.TranslatePoint(default, sidebar).Y >= 0);
            }
            Assert.Equal(10, window.Navigation.Items.Count);
            foreach (ListBoxItem item in window.Navigation.Items)
            {
                Assert.True(item.IsVisible && item.ActualHeight > 0);
                var position = item.TranslatePoint(default, window.Navigation);
                Assert.InRange(position.Y, -1, window.Navigation.ActualHeight - item.ActualHeight + 1);
            }
            var shortcutTitle = Assert.Single(Labels(window.PageScroll), item => item.IsVisible && item.Text == Pinora.App.Ui.GlobalShortcut);
            Assert.Same(window.Resources["Ink"], shortcutTitle.Foreground);
            SaveSample(content, $"settings-{language}-{width}", dark, 1.25);
            Assert.Equal(zh ? "开始截图" : "Start capture",
                UIElementAutomationPeer.CreatePeerForElement(window.CaptureNow).GetName());
            Assert.Equal(window.CaptureScope.Text, AutomationProperties.GetHelpText(window.CaptureNow));
            Assert.Equal(0, window.PageScroll.HorizontalOffset);
            Assert.Equal(0, window.PageScroll.VerticalOffset);
            Assert.True(window.CaptureScope.TranslatePoint(new(0, window.CaptureScope.ActualHeight),
                window.PageScroll).Y <= window.PageScroll.ViewportHeight + 1);
            foreach (var button in new[] { window.CaptureNow, window.SaveButton })
            {
                var face = Assert.IsType<Border>(button.Template.FindName("Face", button));
                Assert.IsType<Border>(button.Template.FindName("FocusRing", button));
                Assert.Same(window.Resources["Accent"], button.Background);
                Assert.Same(window.Resources[button.IsMouseOver ? "Emphasis" : "OnAccent"], button.Foreground);
                Assert.Same(window.Resources[button.IsMouseOver ? "Hover" : "Accent"], face.Background);
            }
            window.ShowAbout();
            StaThread.Until(() => window.CheckUpdate.IsEnabled);
            window.ChannelChoice.SelectedValue = UpdateChannel.Stable;
            window.UpdateLayout();
            Assert.Equal(UpdateChannel.Stable, window.ChannelChoice.SelectedValue);
            Assert.Equal(0, requests);
            Assert.Equal(preview, window.PreviewEdition.IsVisible);
            Assert.Equal(window.ChannelHint.Text, AutomationProperties.GetHelpText(window.ChannelChoice));
            if (preview)
                Assert.StartsWith(zh ? "选「仅正式版」后仍在使用 Pinora 预览版。" : "“Stable only” keeps you on Pinora Preview.",
                    window.ChannelHint.Text);
            var channelTitle = Assert.Single(Labels(window.ChannelCaption), item => item.Text == (string)window.ChannelCaption.Content);
            var logTitle = Assert.Single(Labels(window.RecordLog), item => item.Text == (string)window.RecordLog.Content);
            Assert.Same(window.Resources["Ink"], channelTitle.Foreground);
            Assert.Same(window.Resources["Ink"], logTitle.Foreground);
            Assert.Equal(0, window.PageScroll.ScrollableWidth);
            Assert.Empty(window.UpdateStatus.Text);
            SaveSample(content, $"updates-{language}-{width}", dark, 1.25);
            window.ChannelHint.BringIntoView();
            window.UpdateLayout();
            double y = window.ChannelHint.TranslatePoint(default, window.PageScroll).Y;
            Assert.InRange(y, -1, window.PageScroll.ActualHeight - window.ChannelHint.ActualHeight + 1);
            window.Resources["Ink"] = Appearance.ContrastBrush("Ink");
            Assert.Same(SystemColors.WindowTextBrush, channelTitle.Foreground);
            Assert.Same(SystemColors.WindowTextBrush, logTitle.Foreground);
            window.Resources["Muted"] = Appearance.ContrastBrush("Muted");
            Assert.Same(SystemColors.WindowTextBrush, window.PreviewEdition.Foreground);
            Assert.Same(SystemColors.WindowTextBrush, window.ChannelHint.Foreground);
        }
        finally { window.Close(); }
    });

    private static RenderTargetBitmap Render(FrameworkElement mat, double scale)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(mat.ActualWidth * scale),
            (int)Math.Ceiling(mat.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(mat);
        return bitmap;
    }

    internal static void SaveMenuSample(ContextMenu menu, string name)
    {
        menu.UpdateLayout();
        Assert.True(menu.IsVisible);
        Assert.InRange(menu.ActualWidth, 90, 540);
        var root = Assert.IsAssignableFrom<FrameworkElement>(VisualTreeHelper.GetChild(menu, 0));
        Assert.True(root.ActualHeight >= 3 * 32);
        SaveSample(root, name, false, 1.25);
        foreach (var command in menu.Items.OfType<MenuItem>().Where(item => item.InputGestureText.Length > 0))
        {
            var labels = Labels(command).Where(label => label.IsVisible).ToArray();
            var title = Assert.Single(labels, label => label.Text == (string)command.Header);
            var keys = Assert.Single(labels, label => label.Text == command.InputGestureText);
            double right = title.TranslatePoint(new Point(title.ActualWidth, 0), command).X;
            double left = keys.TranslatePoint(new Point(), command).X;
            Assert.True(title.ActualWidth > 0 && keys.ActualWidth > 0);
            Assert.InRange(right, 0, left + 0.5);
            Assert.InRange(left + keys.ActualWidth, 1, command.ActualWidth + 1);
        }
    }

    private static IEnumerable<TextBlock> Labels(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is TextBlock block) yield return block;
            else foreach (var label in Labels(child)) yield return label;
        }
    }

    private static BitmapSource GalleryFrame(DockPanel panel, double scale)
    {
        // RenderTargetBitmap includes the layout offset. Capture the margin too, then
        // crop to the panel bounds so the right and bottom controls stay in the sample.
        var offset = VisualTreeHelper.GetOffset(panel);
        var bounds = new Int32Rect((int)Math.Round(offset.X * scale), (int)Math.Round(offset.Y * scale),
            (int)Math.Round(panel.ActualWidth * scale), (int)Math.Round(panel.ActualHeight * scale));
        var bitmap = new RenderTargetBitmap(bounds.X + bounds.Width, bounds.Y + bounds.Height,
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(panel);
        var frame = new CroppedBitmap(bitmap, bounds);
        var pixel = new byte[4];
        foreach (var x in new[] { 1, bounds.Width - 2 })
        foreach (var y in new[] { 1, bounds.Height - 2 })
        {
            frame.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            Assert.Equal(255, pixel[3]);
        }
        return frame;
    }

    private static void SaveSample(FrameworkElement mat, string name, bool dark, double scale)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PINORA_TOOLBAR_SAMPLES")))
            SaveBitmap(Render(mat, scale), name, dark);
    }

    private static void SaveBitmap(BitmapSource bitmap, string name, bool dark)
    {
        var directory = Environment.GetEnvironmentVariable("PINORA_TOOLBAR_SAMPLES");
        if (string.IsNullOrEmpty(directory)) return;
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(directory);
        using var stream = File.Create(Path.Combine(directory, $"toolbar-{name}-{(dark ? "dark" : "light")}.png"));
        png.Save(stream);
    }

    // Render only our WPF tree using a synthetic whiteboard. No desktop, clipboard or user preferences.
    [Theory]
    [InlineData(810, false, 1.25)]
    [InlineData(810, true, 1.0)]
    [InlineData(320, false, 2.0)]
    [InlineData(320, true, 1.0)]
    public Task ActualToolbarControlsStayWithinTheFrame(int width, bool dark, double scale) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(width == 320 && dark ? "en-US" : "zh-CN");
        var editor = new EditorWindow(new Whiteboard(500, 260, false).Create(), (_, _, _) => Task.FromResult(false));
        var frame = OverlayWindow.ToolbarFrame(editor.InlineTools());
        editor.AddToolbarGrip();
        frame.MaxWidth = width;
        var mat = new Border { Padding = new Thickness(18), Child = frame, Background = Brushes.LightGray };
        var host = new Window { Content = mat, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, UseLayoutRounding = true };
        try
        {
            ApplyTheme(host, dark);
            host.Show();
            editor.FitToolbar(width);
            void Check(string name)
            {
                host.UpdateLayout();
                Assert.InRange(frame.ActualWidth, 1, width);
                Assert.InRange(editor.Commands.ActualWidth, 1, frame.ActualWidth);
                Assert.True(editor.CopyCommand.IsVisible);
                Assert.True(editor.CopyCommand.ActualWidth >= 32);
                SaveSample(mat, $"{name}-{width}", dark, scale);
            }
            Check("arrow");
            editor.ToolButton(MarkTool.Text).IsChecked = true;
            Check("text");
            Assert.InRange(editor.UseCustomColor.ActualWidth, 29, 31);
            editor.UseCustomColor.IsChecked = true;
            host.UpdateLayout();
            Assert.True(editor.CustomColor.IsVisible);
            editor.ToolButton(MarkTool.Mosaic).IsChecked = true;
            host.UpdateLayout();
            Assert.False(editor.CustomColor.IsVisible);
            editor.UseCustomColor.IsChecked = false;
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            var mark = editor.Layer.Create(MarkTool.Text, [new(42, 42)], Brushes.Crimson, 2, "111");
            editor.Layer.Add(mark.Tool, mark);
            editor.SelectAt(new(mark.Bounds.Left + 2, mark.Bounds.Top + 2));
            Check("selection");
            Assert.False(editor.SelectionHint.IsVisible);
            Assert.True(editor.EditText.IsVisible && editor.EditFontPixels.IsVisible && editor.ApplyEdit.IsVisible);
            Assert.True(editor.EditText.TranslatePoint(new(0, 0), frame).Y >=
                editor.Commands.TranslatePoint(new(0, editor.Commands.ActualHeight), frame).Y);
            editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.Edge.Text = "2";
            editor.Shadow.Text = "3";
            Check("export");
            Assert.True(editor.ExportSummary.IsVisible);
            Assert.Contains("510 × 270 px", editor.ExportSummary.Text);
            var corner = editor.ExportSummary.TranslatePoint(
                new(editor.ExportSummary.ActualWidth, editor.ExportSummary.ActualHeight), frame);
            Assert.InRange(corner.X, 1, frame.ActualWidth);
            Assert.InRange(corner.Y, 1, frame.ActualHeight);
            foreach (FrameworkElement field in new FrameworkElement[] { editor.Radius, editor.Edge, editor.Shadow, editor.Strength, editor.Matte })
            {
                var group = Assert.IsType<DockPanel>(field.Parent);
                var label = Assert.Single(group.Children.OfType<Label>());
                Assert.Same(field, label.Target);
                Assert.InRange(Math.Abs(label.TranslatePoint(new(0, label.ActualHeight / 2), field).Y - field.ActualHeight / 2), 0, 1);
                Assert.InRange(group.TranslatePoint(new(group.ActualWidth, 0), frame).X, 1, frame.ActualWidth);
            }
        }
        finally
        {
            host.Close();
            editor.Close();
        }
    });
}
