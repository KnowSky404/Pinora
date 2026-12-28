using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal sealed class OcrWindow : Window
{
    private readonly TextBox text = new()
    {
        IsReadOnly = true, IsInactiveSelectionHighlightEnabled = true, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12)
    };
    private readonly Button copy = new() { Content = Ui.CopyText, IsEnabled = false };
    internal readonly Button StopRequest = new() { Content = Ui.CancelRequest, Visibility = Visibility.Collapsed };
    private readonly Button retry = new() { IsEnabled = false };
    private readonly ComboBox languages = new() { Width = 138, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = new() { Text = Ui.RecognizingLocallyDialog, TextWrapping = TextWrapping.Wrap };
    private readonly BitmapSource source;
    private readonly bool scan;
    internal readonly WordPreview Preview;
    internal readonly ComboBox LayoutMode = new() { MinWidth = 106, IsEnabled = false };
    private readonly Button reset = new() { Content = Ui.Chinese ? "恢复全文" : "Show all", IsEnabled = false };
    private Recognition? result;
    internal string Output => text.SelectionLength == 0 ? text.Text : text.SelectedText;
    private CancellationTokenSource? request;
    private bool closed;
    // A synchronous decoder can outlive WaitAsync. Do not stack additional images behind it.
    private static int decoding;

    public OcrWindow(BitmapSource source, bool scan, Action<string> translate)
    {
        this.source = source;
        this.scan = scan;
        SetResourceReference(StyleProperty, "Dialog");
        DialogLayout.Track(this);
        Title = scan ? Ui.PinoraOfflineBarcodeScan : Ui.PinoraWindowsOCR;
        Width = 760;
        Height = scan ? 360 : 640;
        MinWidth = 360;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var bar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = Ui.Close, IsCancel = true };
        retry.Content = scan ? Ui.ScanAgain : Ui.Recognize;
        languages.Items.Add(Ui.UserLanguages);
        languages.SelectedIndex = 0;
        if (!scan)
        {
            System.Windows.Automation.AutomationProperties.SetName(languages, Ui.WindowsOCRLanguage);
            bar.Children.Add(languages);
            var remote = new Button { Content = Ui.Chinese ? "远程识别整图…" : "Remote OCR · Full image…", Margin = new Thickness(4), Padding = new Thickness(8, 5, 8, 5) };
            remote.Click += (_, _) => new RemoteWindow(source, "") { Owner = this }.ShowDialog();
            remote.ToolTip = Ui.Chinese ? "远程 OCR 使用整张原图，需另行确认" : "Remote OCR uses the entire image and requires confirmation";
            bar.Children.Add(remote);
        }
        var translateButton = new Button { Content = Ui.TranslateDialog, IsEnabled = false };
        translateButton.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(Output))
                translate(Output);
        };
        void UpdateActions()
        {
            translateButton.IsEnabled = copy.IsEnabled = !string.IsNullOrWhiteSpace(Output);
            copy.Content = text.SelectionLength > 0 ? (Ui.Chinese ? "复制选中" : "Copy selection") : Ui.CopyText;
        }
        text.TextChanged += (_, _) => UpdateActions();
        text.SelectionChanged += (_, _) => UpdateActions();
        foreach (Button button in new[] { retry, StopRequest, translateButton, copy, close })
        {
            button.Margin = new Thickness(4);
            button.Padding = new Thickness(12, 5, 12, 5);
            bar.Children.Add(button);
        }
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(status, Dock.Top);
        status.Margin = new Thickness(0, 0, 0, 8);
        Preview = new WordPreview(source) { Width = source.PixelWidth, Height = source.PixelHeight };
        var view = new Viewbox { Child = Preview, Stretch = Stretch.Uniform };
        var grid = new Grid();
        if (!scan)
        {
            var scroll = new ScrollViewer { Content = view, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var zoom = new CheckBox { Content = Ui.Chinese ? "原图大小" : "Actual size", Margin = new Thickness(8),
                VerticalAlignment = VerticalAlignment.Center };
            zoom.Checked += (_, _) =>
            {
                view.Stretch = Stretch.None;
                scroll.HorizontalScrollBarVisibility = scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            };
            zoom.Unchecked += (_, _) =>
            {
                view.Stretch = Stretch.Uniform;
                scroll.HorizontalScrollBarVisibility = scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            };
            LayoutMode.Items.Add(Ui.Chinese ? "原始分行" : "Original lines");
            LayoutMode.Items.Add(Ui.Chinese ? "合并段落" : "Join lines");
            LayoutMode.Items.Add(Ui.Chinese ? "按位置分列" : "Spatial columns");
            LayoutMode.SelectedIndex = 0;
            System.Windows.Automation.AutomationProperties.SetName(LayoutMode, Ui.Chinese ? "文字排版" : "Text layout");
            LayoutMode.SelectionChanged += (_, _) => RenderText();
            Preview.SelectionChanged += RenderText;
            reset.Click += (_, _) => Preview.Select(null);
            var modes = new WrapPanel { Margin = new Thickness(0, 6, 0, 6), Children = { LayoutMode, zoom, reset } };
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.Children.Add(scroll);
            Grid.SetRow(modes, 1);
            grid.Children.Add(modes);
            Grid.SetRow(text, 2);
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && !LayoutMode.IsDropDownOpen && !languages.IsDropDownOpen &&
                    (Preview.Selection != null || Preview.IsMouseCaptured))
                {
                    Preview.Select(null);
                    e.Handled = true;
                }
                else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && copy.IsEnabled)
                {
                    e.Handled = true;
                    CopyOutput();
                }
            };
        }
        grid.Children.Add(text);
        Content = new DockPanel { Margin = new Thickness(12), Children = { bar, status, grid } };
        copy.Click += (_, _) => CopyOutput();
        StopRequest.Click += (_, _) => request?.Cancel();
        retry.Click += async (_, _) => await Recognize();
        Closed += (_, _) =>
        {
            closed = true;
            request?.Cancel();
        };
        Loaded += async (_, _) =>
        {
            if (!scan)
                LoadLanguages();
            await Recognize();
        };
    }

    private void CopyOutput()
    {
        if (!copy.IsEnabled) return;
        try
        {
            Clipboard.SetText(Output);
            status.Text = Ui.Copied;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            status.Text = Ui.ClipboardUnavailableTryAgain;
        }
    }

    internal void ShowResult(Recognition recognition)
    {
        result = recognition;
        if (scan)
        {
            text.Text = recognition.Text;
            status.Text = copy.IsEnabled ? Ui.ScannedLocallyCheckTheTextBefore : Ui.NoCodeFound;
            return;
        }
        LayoutMode.IsEnabled = recognition.Words.Count > 0;
        if (!LayoutMode.IsEnabled)
            LayoutMode.SelectedIndex = 0;
        Preview.SetWords(recognition.Words);
    }

    private void RenderText()
    {
        if (result == null) return;
        var area = Preview.Selection;
        reset.IsEnabled = area.HasValue;
        var layout = (RecognitionLayout)LayoutMode.SelectedIndex;
        text.TextWrapping = layout == RecognitionLayout.Columns ? TextWrapping.NoWrap : TextWrapping.Wrap;
        text.HorizontalScrollBarVisibility = layout == RecognitionLayout.Columns
            ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        text.Text = RecognitionText.Format(result, area, layout);
        text.Select(0, 0);
        text.ScrollToHome();
        int count = area.HasValue ? result.Words.Count(w => RecognitionText.Includes(area.Value, w.Bounds)) : result.Words.Count;
        status.Text = area.HasValue
            ? (Ui.Chinese ? $"已选 {count} 个词框 · Esc 恢复全文" : $"{count} selected · Esc to show all")
            : string.IsNullOrEmpty(text.Text) ? Ui.NoTextFound
            : (Ui.Chinese ? $"{result.Language} · {count} 个词框 · 单击或拖框选词，Ctrl+C 复制" :
                $"{result.Language} · {count} boxes · Click or drag to select, Ctrl+C to copy");
    }

    private async void LoadLanguages()
    {
        try
        {
            var tags = await Task.Run(LocalOcr.Languages);
            if (!closed)
                foreach (string tag in tags)
                    languages.Items.Add(tag);
        }
        catch (Exception)
        {
            // The default recognition attempt reports unavailable Windows components.
        }
    }

    private async Task Recognize()
    {
        if (closed || request != null)
            return;
        if (!Recognition.Fits(source.PixelWidth, source.PixelHeight))
        {
            status.Text = Ui.SelectASmallerImageUpTo;
            return;
        }
        using var lifetime = new CancellationTokenSource();
        request = lifetime;
        StopRequest.Visibility = Visibility.Visible;
        retry.IsEnabled = languages.IsEnabled = copy.IsEnabled = false;
        text.Clear();
        result = null;
        reset.IsEnabled = LayoutMode.IsEnabled = false;
        Preview.SetWords([]);
        status.Text = scan ? Ui.ScanningLocallyDialog : Ui.RecognizingLocallyDialog;
        string? tag = languages.SelectedIndex > 0 ? (string)languages.SelectedItem : null;
        try
        {
            var result = await RunWithTimeout(token => Decode(source, scan, tag, token), lifetime.Token,
                TimeSpan.FromSeconds(15));
            lifetime.Token.ThrowIfCancellationRequested();
            if (!closed) ShowResult(result);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            if (!closed) status.Text = Ui.Cancelled;
        }
        catch (TimeoutException)
        {
            if (!closed)
                status.Text = Ui.RecognitionTimedOutTryASmaller;
        }
        catch (InvalidDataException)
        {
            if (!closed)
                status.Text = Ui.TooManyResultsSelectASmaller;
        }
        catch (Exception)
        {
            if (!closed)
                status.Text = scan ? Ui.ScannerBusyOrUnavailableRetryWith
                    : Ui.WindowsOCRUnavailableCheckInstalledOCR;
        }
        finally
        {
            request = null;
            StopRequest.Visibility = Visibility.Collapsed;
            if (!closed)
                retry.IsEnabled = languages.IsEnabled = true;
        }
    }

    internal static async Task<Recognition> Decode(BitmapSource bitmap, bool scan, string? language, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Recognition.Fits(bitmap.PixelWidth, bitmap.PixelHeight))
            throw new ArgumentException(Ui.InvalidImageDimensions, nameof(bitmap));
        if (scan && Interlocked.CompareExchange(ref decoding, 1, 0) != 0)
            throw new InvalidOperationException(Ui.APreviousScanIsStillFinishing);
        try
        {
            var pixels = FrameBitmap.WhitePixels(bitmap, token);
            token.ThrowIfCancellationRequested();
            return scan ? OfflineCodes.Scan(pixels, bitmap.PixelWidth, bitmap.PixelHeight, token) :
                await LocalOcr.ReadAsync(pixels, bitmap.PixelWidth, bitmap.PixelHeight, language, token).ConfigureAwait(false);
        }
        finally
        {
            if (scan)
                Interlocked.Exchange(ref decoding, 0);
        }
    }

    internal static async Task<T> RunWithTimeout<T>(Func<CancellationToken, Task<T>> recognize,
        CancellationToken lifetime, TimeSpan timeout)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        request.CancelAfter(timeout);
        try
        {
            var token = request.Token;
            T result = await Task.Run(() => recognize(token), token).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && request.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }
}
