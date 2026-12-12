using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    private readonly Button close = new() { Content = "Cancel", IsCancel = true };
    private readonly TextBlock status = new() { Text = "Recognizing locally…", TextWrapping = TextWrapping.Wrap };

    public OcrWindow(BitmapSource source)
    {
        Title = "Pinora · Windows OCR";
        Width = 500;
        Height = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (Button button in new[] { close, copy })
        {
            button.Margin = new Thickness(4);
            button.Padding = new Thickness(12, 5, 12, 5);
            bar.Children.Add(button);
        }
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(status, Dock.Top);
        status.Margin = new Thickness(0, 0, 0, 8);
        Content = new DockPanel { Margin = new Thickness(12), Children = { bar, status, text } };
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
        Loaded += async (_, _) => await Recognize(source);
    }

    private async Task Recognize(BitmapSource source)
    {
        using var lifetime = new CancellationTokenSource();
        void Cancel(object? sender, EventArgs e) => lifetime.Cancel();
        Closed += Cancel;
        try
        {
            string value = await RunWithTimeout(token =>
            {
                var input = new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
                int stride = checked(input.PixelWidth * 4);
                var pixels = new byte[checked(stride * input.PixelHeight)];
                input.CopyPixels(pixels, stride, 0);
                return LocalOcr.RecognizeAsync(pixels, input.PixelWidth, input.PixelHeight, token);
            }, lifetime.Token, TimeSpan.FromSeconds(15));
            if (!lifetime.IsCancellationRequested)
            {
                text.Text = value;
                copy.IsEnabled = value.Length > 0;
                status.Text = copy.IsEnabled ? "Local recognition complete." : "No text found.";
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (TimeoutException)
        {
            status.Text = "Recognition timed out. Try a smaller selection.";
        }
        catch (Exception)
        {
            status.Text = "Windows OCR unavailable. Check installed OCR languages and image dimensions.";
        }
        finally
        {
            Closed -= Cancel;
            close.Content = "Close";
        }
    }

    internal static async Task<string> RunWithTimeout(Func<CancellationToken, Task<string>> recognize,
        CancellationToken lifetime, TimeSpan timeout)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        request.CancelAfter(timeout);
        try
        {
            var token = request.Token;
            string text = await Task.Run(() => recognize(token), token).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            return text;
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && request.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }
}
