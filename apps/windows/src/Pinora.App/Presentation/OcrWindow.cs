using System;
using System.Collections.Generic;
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
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12)
    };
    private readonly Button copy = new() { Content = "Copy text", IsEnabled = false };
    private readonly Button retry = new() { IsEnabled = false };
    private readonly ComboBox languages = new() { Width = 138, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = new() { Text = "Recognizing locally…", TextWrapping = TextWrapping.Wrap };
    private readonly BitmapSource source;
    private readonly bool scan;
    private readonly WordPreview preview;
    private CancellationTokenSource? request;
    private bool closed;
    // A synchronous decoder can outlive WaitAsync. Do not stack additional images behind it.
    private static int decoding;

    public OcrWindow(BitmapSource source, bool scan, Action<string> translate)
    {
        this.source = source;
        this.scan = scan;
        Title = scan ? "Pinora · Offline barcode scan" : "Pinora · Windows OCR";
        Width = 640;
        Height = scan ? 360 : 560;
        MinWidth = 360;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var bar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = "Close", IsCancel = true };
        retry.Content = scan ? "Scan again" : "Recognize";
        languages.Items.Add("User languages");
        languages.SelectedIndex = 0;
        if (!scan)
        {
            System.Windows.Automation.AutomationProperties.SetName(languages, "Windows OCR language");
            bar.Children.Add(languages);
            var remote = new Button { Content = "Remote OCR…", Margin = new Thickness(4), Padding = new Thickness(8, 5, 8, 5) };
            remote.Click += (_, _) => new RemoteWindow(source, "") { Owner = this }.ShowDialog();
            bar.Children.Add(remote);
        }
        var translateButton = new Button { Content = "Translate…", IsEnabled = false };
        translateButton.Click += (_, _) => translate(text.SelectionLength == 0 ? text.Text : text.SelectedText);
        text.TextChanged += (_, _) => translateButton.IsEnabled = !string.IsNullOrWhiteSpace(text.Text);
        foreach (Button button in new[] { retry, translateButton, copy, close })
        {
            button.Margin = new Thickness(4);
            button.Padding = new Thickness(12, 5, 12, 5);
            bar.Children.Add(button);
        }
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(status, Dock.Top);
        status.Margin = new Thickness(0, 0, 0, 8);
        preview = new WordPreview(source) { Width = source.PixelWidth, Height = source.PixelHeight };
        var view = new Viewbox { Child = preview, Stretch = Stretch.Uniform };
        var grid = new Grid();
        if (!scan)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
            grid.Children.Add(view);
            Grid.SetRow(text, 1);
        }
        grid.Children.Add(text);
        Content = new DockPanel { Margin = new Thickness(12), Children = { bar, status, grid } };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(text.Text);
                status.Text = "Copied.";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                status.Text = "Clipboard unavailable. Try again.";
            }
        };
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
            status.Text = "Select a smaller image (up to 8192 pixels per side and 16 MP total).";
            return;
        }
        using var lifetime = new CancellationTokenSource();
        request = lifetime;
        retry.IsEnabled = languages.IsEnabled = copy.IsEnabled = false;
        text.Clear();
        preview.SetWords([]);
        status.Text = scan ? "Scanning locally…" : "Recognizing locally…";
        string? tag = languages.SelectedIndex > 0 ? (string)languages.SelectedItem : null;
        try
        {
            var result = await RunWithTimeout(token => Decode(source, scan, tag, token), lifetime.Token,
                TimeSpan.FromSeconds(15));
            if (closed)
                return;
            text.Text = result.Text;
            preview.SetWords(result.Words);
            copy.IsEnabled = result.Text.Length > 0;
            status.Text = scan
                ? copy.IsEnabled ? "Scanned locally. Check the text before using it." : "No code found."
                : copy.IsEnabled ? $"{result.Language} · {result.Words.Count} word boxes · Hover to inspect." : "No text found.";
        }
        catch (OperationCanceledException) when (closed) { }
        catch (TimeoutException)
        {
            if (!closed)
                status.Text = "Recognition timed out. Try a smaller selection.";
        }
        catch (InvalidDataException)
        {
            if (!closed)
                status.Text = "Too many results. Select a smaller area.";
        }
        catch (Exception)
        {
            if (!closed)
                status.Text = scan ? "Scanner busy or unavailable. Retry with a smaller area."
                    : "Windows OCR unavailable. Check installed OCR languages and image dimensions.";
        }
        finally
        {
            request = null;
            if (!closed)
                retry.IsEnabled = languages.IsEnabled = true;
        }
    }

    internal static async Task<Recognition> Decode(BitmapSource bitmap, bool scan, string? language, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Recognition.Fits(bitmap.PixelWidth, bitmap.PixelHeight))
            throw new ArgumentException("Invalid image dimensions.", nameof(bitmap));
        if (scan && Interlocked.CompareExchange(ref decoding, 1, 0) != 0)
            throw new InvalidOperationException("A previous scan is still finishing.");
        try
        {
            var input = FrameBitmap.OnWhite(bitmap);
            int stride = checked(input.PixelWidth * 4);
            var pixels = new byte[checked(stride * input.PixelHeight)];
            input.CopyPixels(pixels, stride, 0);
            return scan ? OfflineCodes.Scan(pixels, input.PixelWidth, input.PixelHeight, token) :
                await LocalOcr.ReadAsync(pixels, input.PixelWidth, input.PixelHeight, language, token).ConfigureAwait(false);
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

internal sealed class WordPreview(BitmapSource image) : FrameworkElement
{
    private IReadOnlyList<TextFragment> words = [];

    public void SetWords(IReadOnlyList<TextFragment> result)
    {
        words = result;
        ToolTip = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        context.DrawImage(image, new Rect(RenderSize));
        var pen = new Pen(Brushes.DeepSkyBlue, Math.Max(1, image.PixelWidth / 700d));
        foreach (var word in words)
        {
            var r = word.Bounds;
            context.DrawRectangle(null, pen, new Rect(r.X, r.Y, r.Width, r.Height));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var point = e.GetPosition(this);
        var pixel = new PixelPoint((int)point.X, (int)point.Y);
        foreach (var word in words)
            if (word.Bounds.Contains(pixel))
            {
                ToolTip = word.Text;
                return;
            }
        ToolTip = null;
    }
}
